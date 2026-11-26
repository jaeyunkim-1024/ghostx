using Dapper;
using GhostX.Shared;
using GhostX.Shared.Net;
using MySqlConnector;

namespace GhostX.GameServer.Tests;

/// <summary>W6: 마을 룸 입장·서로 보이기·이동 동기화·이동 검증·채팅·퇴장 저장</summary>
[Collection("game")]
public class WorldTests
{
    readonly GameServerFixture _f;
    public WorldTests(GameServerFixture f) => _f = f;

    sealed record Joined(TestClient Client, long CharId, S2C_EnterMap Enter);

    async Task<Joined> JoinAsync(bool ready = true)
    {
        var (acc, ch) = await _f.SeedAsync();
        var c = await _f.ConnectAsync();
        await c.SendAsync(new C2S_Hello { ProtocolVersion = GxVersion.Protocol, DataVersion = _f.DataVersion });
        await c.ReceiveAsync<S2C_HelloAck>();
        await c.SendAsync(new C2S_Auth { Ticket = _f.Tokens.IssueTicket(acc, ch) });
        await c.ReceiveAsync<S2C_AuthResult>();
        var enter = await c.ReceiveUntilAsync<S2C_EnterMap>();
        if (ready) await c.SendAsync(new C2S_MapReady { MapId = enter.MapId });
        return new Joined(c, ch, enter);
    }

    [DbFact]
    public async Task Two_players_see_each_other_and_movement_syncs()
    {
        var j0 = await JoinAsync();
        await using var a = j0.Client;
        var aId = j0.CharId;
        var ja = await JoinAsync(ready: false);
        await using var b = ja.Client;

        // A 는 먼저 준비 → B 의 EnterMap 목록에 있어야 함
        Assert.Equal(GameServerFixture.TownId, ja.Enter.MapId);
        Assert.Equal(GhostX.Shared.Net.EntityKind.Player, ja.Enter.Self.Kind);
        Assert.Equal(1, ja.Enter.Self.FamilyId);
        Assert.Equal(10001, ja.Enter.Self.WeaponItemId);
        var aInfo = ja.Enter.Entities.Single(e => e.EntityId == aId);

        // B 가 준비하면 A 에게 B 가 Spawn
        await b.SendAsync(new C2S_MapReady { MapId = GameServerFixture.TownId });
        var spawn = await a.ReceiveUntilAsync<S2C_EntitySpawn>(s => s.Entity.EntityId == ja.CharId);
        Assert.StartsWith("게임", spawn.Entity.Name);

        // A 가 0.4초 뒤 1m 이동 → B 가 MoveBatch 로 받음
        await Task.Delay(400);
        await a.SendAsync(new C2S_Move { Seq = 1, X = aInfo.X + 1f, Z = aInfo.Z, Dir = 90, State = MoveState.Run });
        var batch = await b.ReceiveUntilAsync<S2C_EntityMoveBatch>(m => m.Moves.Any(x => x.EntityId == aId));
        var mv = batch.Moves.Single(x => x.EntityId == aId);
        Assert.Equal(aInfo.X + 1f, mv.X, 3);
        Assert.Equal(90, mv.Dir);
        Assert.Equal(MoveState.Run, mv.State);

        // 순간이동(50m) → A 는 MoveCorrect 로 제자리, B 에게는 안 보임
        await a.SendAsync(new C2S_Move { Seq = 2, X = aInfo.X + 51f, Z = aInfo.Z, Dir = 90, State = MoveState.Run });
        var corr = await a.ReceiveUntilAsync<S2C_MoveCorrect>();
        Assert.Equal(2u, corr.Seq);
        Assert.Equal(aInfo.X + 1f, corr.X, 3);
        await b.ExpectNoneAsync<S2C_EntityMoveBatch>(m => m.Moves.Any(x => x.EntityId == aId && x.X > aInfo.X + 10f));

        // A 퇴장 → B 에게 Despawn, 위치 저장
        await a.DisposeAsync();
        await b.ReceiveUntilAsync<S2C_EntityDespawn>(d => d.EntityId == aId);
        var end = DateTime.UtcNow.AddSeconds(5);
        float savedX = float.NaN;
        while (DateTime.UtcNow < end)
        {
            await using var conn = new MySqlConnection(GameServerFixture.TestDb);
            savedX = await conn.ExecuteScalarAsync<float>("SELECT pos_x FROM `character` WHERE char_id = @aId", new { aId });
            if (Math.Abs(savedX - (aInfo.X + 1f)) < 0.001f) break;
            await Task.Delay(100);
        }
        Assert.Equal(aInfo.X + 1f, savedX, 3);
    }

    [DbFact]
    public async Task Not_ready_player_is_invisible_and_cannot_move()
    {
        await using var watcher = (await JoinAsync()).Client;
        var j = await JoinAsync(ready: false);
        await using var ghost = j.Client;

        await Task.Delay(300);
        await ghost.SendAsync(new C2S_Move { Seq = 1, X = j.Enter.Self.X + 0.5f, Z = j.Enter.Self.Z });
        await watcher.ExpectNoneAsync<S2C_EntitySpawn>(s => s.Entity.EntityId == j.CharId);
        await watcher.ExpectNoneAsync<S2C_EntityMoveBatch>(m => m.Moves.Any(x => x.EntityId == j.CharId));
    }

    [DbFact]
    public async Task World_chat_reaches_everyone_with_limits()
    {
        var ja = await JoinAsync();
        var jb = await JoinAsync();
        await using var a = ja.Client;
        await using var b = jb.Client;

        await a.SendAsync(new C2S_Chat { Channel = ChatChannel.World, Text = "  안녕하세요\u0007  " });
        var toB = await b.ReceiveUntilAsync<S2C_ChatBroadcast>(c => c.SenderId == ja.CharId);
        Assert.Equal("안녕하세요", toB.Text);   // 제어 문자·앞뒤 공백 제거
        Assert.StartsWith("게임", toB.SenderName);
        await a.ReceiveUntilAsync<S2C_ChatBroadcast>(c => c.SenderId == ja.CharId);   // 보낸 사람도 받음

        // 101자 → 안내만
        await a.SendAsync(new C2S_Chat { Channel = ChatChannel.World, Text = new string('가', 101) });
        await a.ReceiveUntilAsync<S2C_SystemNotice>(n => n.Text.Contains("100자"));

        // 연속 5개 → 버킷(3개 중 1개는 위에서 씀)만큼만 나가고 안내
        for (int i = 0; i < 5; i++) await a.SendAsync(new C2S_Chat { Channel = ChatChannel.World, Text = $"도배{i}" });
        await a.ReceiveUntilAsync<S2C_SystemNotice>(n => n.Text.Contains("너무 빨리"));

        // 파티 채팅은 W8
        await b.SendAsync(new C2S_Chat { Channel = ChatChannel.Party, Text = "파티?" });
        await b.ReceiveUntilAsync<S2C_SystemNotice>(n => n.Text.Contains("파티"));
    }

    [DbFact]
    public async Task Summon_toggle_broadcasts_and_attack_without_target_swings()
    {
        var ja = await JoinAsync();
        var jb = await JoinAsync();
        await using var a = ja.Client;
        await using var b = jb.Client;
        Assert.False(ja.Enter.Self.Armed);   // 접속하면 합체 전 상태

        // Tab 소환 → 룸 모두에게
        await a.SendAsync(new C2S_SetArmed { Armed = true });
        var on = await b.ReceiveUntilAsync<S2C_ArmedChanged>(x => x.EntityId == ja.CharId);
        Assert.True(on.Armed);
        await a.SendAsync(new C2S_SetArmed { Armed = false });
        Assert.False((await b.ReceiveUntilAsync<S2C_ArmedChanged>(x => x.EntityId == ja.CharId)).Armed);

        // 합체 전 상태에서 공격 → 거부 (합체 전에는 아무 동작 없음)
        await a.SendAsync(new C2S_UseSkill { Seq = 1, SkillId = 3001, TargetId = 0, Dir = 90 });
        Assert.Equal(SkillFailReason.NotArmed, (await a.ReceiveUntilAsync<S2C_SkillFail>(f => f.Seq == 1)).Reason);

        // 합체 후 대상 없이 공격 → 헛손질도 휘두름이 보임
        await a.SendAsync(new C2S_SetArmed { Armed = true });
        Assert.True((await b.ReceiveUntilAsync<S2C_ArmedChanged>(x => x.EntityId == ja.CharId)).Armed);
        await a.SendAsync(new C2S_UseSkill { Seq = 2, SkillId = 3001, TargetId = 0, Dir = 90 });
        var cast = await b.ReceiveUntilAsync<S2C_SkillCast>(x => x.CasterId == ja.CharId);
        Assert.Equal(3001, cast.SkillId);
        await a.ExpectNoneAsync<S2C_SkillFail>(f => f.Seq == 2);
    }

    [DbFact]
    public async Task Duplicate_login_keeps_position_and_replaces_entity()
    {
        var (acc, ch) = await _f.SeedAsync();
        await using var watcher = (await JoinAsync()).Client;

        async Task<(TestClient, S2C_EnterMap)> Enter()
        {
            var c = await _f.ConnectAsync();
            await c.SendAsync(new C2S_Hello { ProtocolVersion = GxVersion.Protocol, DataVersion = _f.DataVersion });
            await c.ReceiveAsync<S2C_HelloAck>();
            await c.SendAsync(new C2S_Auth { Ticket = _f.Tokens.IssueTicket(acc, ch) });
            var e = await c.ReceiveUntilAsync<S2C_EnterMap>();
            await c.SendAsync(new C2S_MapReady { MapId = e.MapId });
            return (c, e);
        }

        var (first, e1) = await Enter();
        await Task.Delay(400);
        await first.SendAsync(new C2S_Move { Seq = 1, X = e1.Self.X + 1.5f, Z = e1.Self.Z, State = MoveState.Idle });
        await watcher.ReceiveUntilAsync<S2C_EntityMoveBatch>(m => m.Moves.Any(x => x.EntityId == ch));

        var (second, e2) = await Enter();
        await using var _ = second;
        Assert.Equal(e1.Self.X + 1.5f, e2.Self.X, 3);   // 메모리의 최신 위치를 이어받음
        await watcher.ReceiveUntilAsync<S2C_EntityDespawn>(d => d.EntityId == ch);
        await watcher.ReceiveUntilAsync<S2C_EntitySpawn>(s => s.Entity.EntityId == ch);
        await first.DisposeAsync();
    }
}
