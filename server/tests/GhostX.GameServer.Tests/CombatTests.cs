using Dapper;
using GhostX.GameServer.World;
using GhostX.Shared.Net;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;

namespace GhostX.GameServer.Tests;

/// <summary>W9: 몬스터 스폰·AI·전투 판정·사망/부활·경험치·보스 클리어 (실제 서버·소켓)</summary>
[Collection("game")]
public class CombatTests
{
    readonly GameServerFixture _f;
    public CombatTests(GameServerFixture f) => _f = f;

    GameWorld World => _f.Host.Services.GetRequiredService<GameWorld>();

    /// <summary>혼자 던전 입장 → MapReady 까지</summary>
    async Task<(GameServerFixture.Joined J, S2C_EnterMap Dungeon)> EnterDungeonAsync()
    {
        var j = await _f.JoinAsync();
        await j.Client.SendAsync(new C2S_DungeonEnterReq { MapId = 101 });
        await j.Client.ReceiveUntilAsync<S2C_DungeonEnterResult>(r => r.Code == DungeonResultCode.Ok);
        var enter = await j.Client.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 101);
        await j.Client.SendAsync(new C2S_MapReady { MapId = 101 });
        return (j, enter);
    }

    /// <summary>던전 몬스터를 치우고 (x,z) 에 하나만 → id</summary>
    async Task<long> OnlyMonsterAsync(long charId, int monsterId, float x, float z, int? hp = null)
    {
        await World.InvokeAsync(() => { World.DebugClearMonsters(charId); return 0; });
        return await World.InvokeAsync(() => World.DebugSpawn(charId, monsterId, x, z, hp));
    }

    /// <summary>
    /// 쿨타임마다 기본 공격을 보내며 대상이 죽을 때까지. 그동안 받은 메시지를 모두 돌려줌
    /// (TestClient 는 한 번에 한 곳에서만 읽어야 하므로 여기서 다 모은다). EntityDie 뒤 0.3초분도 포함.
    /// </summary>
    static async Task<List<object>> AttackUntilDeadAsync(TestClient c, long targetId, int maxSwings = 12)
    {
        uint seq = 100;
        var got = new List<object>();
        bool dead = false;
        for (int i = 0; i < maxSwings && !dead; i++)
        {
            await c.SendAsync(new C2S_UseSkill { Seq = seq++, SkillId = 3001, TargetId = targetId });
            dead = await CollectAsync(c, got, 850, m => m is S2C_EntityDie d && d.EntityId == targetId);
        }
        Assert.True(dead, "대상이 죽지 않음");
        await CollectAsync(c, got, 300, _ => false);
        return got;
    }

    static async Task<bool> CollectAsync(TestClient c, List<object> into, int ms, Func<object, bool> stopWhen)
    {
        var end = DateTime.UtcNow.AddMilliseconds(ms);
        while (true)
        {
            var left = (int)(end - DateTime.UtcNow).TotalMilliseconds;
            if (left <= 0) return false;
            object? m;
            try { m = await c.ReceiveAsync(left); } catch (OperationCanceledException) { return false; }
            if (m == null) return false;
            into.Add(m);
            if (stopWhen(m)) return true;
        }
    }

    [DbFact]
    public async Task Dungeon_spawns_all_monsters_from_spawns_csv()
    {
        var (j, enter) = await EnterDungeonAsync();
        await using var _ = j.Client;
        var mobs = enter.Entities.Where(e => e.Kind == EntityKind.Monster).ToList();
        Assert.Equal(52, mobs.Count);
        Assert.Equal(30, mobs.Count(m => m.MonsterId == 1001));
        Assert.Equal(15, mobs.Count(m => m.MonsterId == 1002));
        Assert.Equal(6, mobs.Count(m => m.MonsterId == 1003));
        var boss = mobs.Single(m => m.MonsterId == 1004);
        Assert.Equal(1800, boss.MaxHp);                 // 솔로: × (1 + 0.6×0)
        Assert.Equal("m00072", boss.Model);
        Assert.All(mobs, m => Assert.True(m.EntityId >= Monster.IdBase));
    }

    [DbFact]
    public async Task Basic_attack_kills_monster_a_with_cooldown_range_and_exp()
    {
        var (j, _) = await EnterDungeonAsync();
        await using var c = j.Client;

        // 사거리 밖 (aggro 8m 보다도 멀리) → 거부
        var far = await OnlyMonsterAsync(j.CharId, 1001, 30, 30);
        await c.SendAsync(new C2S_UseSkill { Seq = 1, SkillId = 3001, TargetId = far });
        Assert.Equal(SkillFailReason.OutOfRange, (await c.ReceiveUntilAsync<S2C_SkillFail>(f => f.Seq == 1)).Reason);

        // 바로 옆 몬스터 A: 첫 타 → 데미지 13~24 (편차·치명), 곧바로 두 번째 → 쿨타임 거부
        var a = await OnlyMonsterAsync(j.CharId, 1001, 0, 1.5f);
        await c.SendAsync(new C2S_UseSkill { Seq = 2, SkillId = 3001, TargetId = a });
        await c.SendAsync(new C2S_UseSkill { Seq = 3, SkillId = 3001, TargetId = a });
        var dmg = await c.ReceiveUntilAsync<S2C_DamageBatch>(b => b.SourceId == j.CharId);
        Assert.InRange(dmg.Hits.Single().Damage, 13, 24);
        Assert.Equal(SkillFailReason.Cooldown, (await c.ReceiveUntilAsync<S2C_SkillFail>(f => f.Seq == 3)).Reason);

        // 끝까지 → EntityDie + ExpGain 12 (솔로·같은 레벨)
        var got = await AttackUntilDeadAsync(c, a);
        var die = got.OfType<S2C_EntityDie>().Single(d => d.EntityId == a);
        Assert.Equal(j.CharId, die.KillerId);
        var exp = got.OfType<S2C_ExpGain>().Single();
        Assert.Equal(12, exp.Gained);
        Assert.Equal(12, exp.Exp);
        Assert.Equal(50, exp.Need);

        // 이미 죽은 대상 → NoTarget (검사 순서가 쿨타임 → MP → 대상이라 쿨타임이 끝난 뒤에)
        await Task.Delay(900);
        await c.SendAsync(new C2S_UseSkill { Seq = 99, SkillId = 3001, TargetId = a });
        Assert.Equal(SkillFailReason.NoTarget, (await c.ReceiveUntilAsync<S2C_SkillFail>(f => f.Seq == 99)).Reason);
    }

    [DbFact]
    public async Task Monster_aggroes_and_hits_player_then_player_dies_and_revives_at_half_hp()
    {
        var (j, enter) = await EnterDungeonAsync();
        await using var c = j.Client;
        await OnlyMonsterAsync(j.CharId, 1001, 1f, 0);

        // 몬스터 A(ATK 8) → Lv1 DEF 5 : 7~8 (치명 시 ~12)
        var hit = await c.ReceiveUntilAsync<S2C_DamageBatch>(b => b.Hits.Any(h => h.TargetId == j.CharId), timeoutMs: 5000);
        var h = hit.Hits.Single(x => x.TargetId == j.CharId);
        Assert.InRange(h.Damage, 6, 13);
        Assert.Equal(100 - h.Damage, h.Hp);

        // HP 1 로 만들고 다음 공격에 사망
        await World.InvokeAsync(() => { World.DebugSetPlayer(j.CharId, hp: 1); return 0; });
        await c.ReceiveUntilAsync<S2C_EntityDie>(d => d.EntityId == j.CharId, timeoutMs: 5000);

        // 죽은 동안 공격·이동 무시
        await c.SendAsync(new C2S_UseSkill { Seq = 5, SkillId = 3001, TargetId = 1 });
        Assert.Equal(SkillFailReason.Dead, (await c.ReceiveUntilAsync<S2C_SkillFail>(f => f.Seq == 5)).Reason);

        // 던전 입구 부활 → HP 50%
        await c.SendAsync(new C2S_Revive { ToTown = false });
        var rs = await c.ReceiveUntilAsync<S2C_Respawn>(r => r.EntityId == j.CharId);
        Assert.Equal(50, rs.Hp);
        Assert.Equal(enter.Self.X, rs.X, 3);
    }

    [DbFact]
    public async Task Revive_to_town_moves_back_to_town()
    {
        var (j, _) = await EnterDungeonAsync();
        await using var c = j.Client;
        await World.InvokeAsync(() => { World.DebugClearMonsters(j.CharId); return 0; });
        await World.InvokeAsync(() => { World.DebugSetPlayer(j.CharId, hp: 1); return 0; });
        await World.InvokeAsync(() => World.DebugSpawn(j.CharId, 1001, 0.8f, 0));
        await c.ReceiveUntilAsync<S2C_EntityDie>(d => d.EntityId == j.CharId, timeoutMs: 5000);
        await c.SendAsync(new C2S_Revive { ToTown = true });
        var town = await c.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == GameServerFixture.TownId);
        Assert.Equal(50, town.Self.Hp);
        Assert.False(town.Self.Dead);
    }

    [DbFact]
    public async Task Kill_with_pending_exp_levels_up_and_saves()
    {
        var (j, _) = await EnterDungeonAsync();
        await using var c = j.Client;
        await World.InvokeAsync(() => { World.DebugSetPlayer(j.CharId, exp: 45); return 0; });
        var a = await OnlyMonsterAsync(j.CharId, 1001, 0, 1.5f, hp: 1);

        var got = await AttackUntilDeadAsync(c, a);
        var lv = got.OfType<S2C_LevelUp>().Single(l => l.EntityId == j.CharId);
        Assert.Equal(2, lv.Level);
        Assert.Equal(120, lv.MaxHp);                  // 100 + 20
        Assert.Equal(lv.MaxHp, lv.Hp);
        var exp = got.OfType<S2C_ExpGain>().Single();
        Assert.Equal(7, exp.Exp);                     // 45 + 12 − 50

        await c.DisposeAsync();
        var end = DateTime.UtcNow.AddSeconds(5);
        (int Level, long Exp) row = default;
        while (DateTime.UtcNow < end)
        {
            await using var conn = new MySqlConnection(GameServerFixture.TestDb);
            row = await conn.QuerySingleAsync<(int, long)>("SELECT level, exp FROM `character` WHERE char_id = @id", new { id = j.CharId });
            if (row.Level == 2) break;
            await Task.Delay(100);
        }
        Assert.Equal((2, 7L), row);
    }

    [DbFact]
    public async Task Party_shares_exp_with_bonus()
    {
        var a = await _f.JoinAsync();
        var b = await _f.JoinAsync();
        await using var ca = a.Client; await using var cb = b.Client;
        await ca.SendAsync(new C2S_PartyInvite { TargetId = b.CharId });
        await cb.ReceiveUntilAsync<S2C_PartyInvited>();
        await cb.SendAsync(new C2S_PartyAnswer { InviterId = a.CharId, Accept = true });
        await ca.ReceiveUntilAsync<S2C_PartyState>(s => s.Members.Count == 2);
        await ca.SendAsync(new C2S_DungeonEnterReq { MapId = 101 });
        await ca.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 101);
        var be = await cb.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 101);
        var boss = be.Entities.Single(e => e.MonsterId == 1004);
        Assert.Equal(2880, boss.MaxHp);               // 1800 × 1.6
        await ca.SendAsync(new C2S_MapReady { MapId = 101 });
        await cb.SendAsync(new C2S_MapReady { MapId = 101 });

        var m = await OnlyMonsterAsync(a.CharId, 1001, 0, 1.5f, hp: 1);
        var got = await AttackUntilDeadAsync(ca, m);
        Assert.Equal(7, got.OfType<S2C_ExpGain>().Single().Gained);        // 12 × 1.1 / 2 = 6.6 → 7
        Assert.Equal(7, (await cb.ReceiveUntilAsync<S2C_ExpGain>(timeoutMs: 5000)).Gained);
    }

    [DbFact]
    public async Task Boss_pattern_warns_then_hits_and_boss_kill_clears_dungeon()
    {
        var (j, _) = await EnterDungeonAsync();
        await using var c = j.Client;
        // 보스 기본 공격(ATK 30, Lv7) + 내려찍기에 죽지 않게 HP 를 크게
        await World.InvokeAsync(() => { World.DebugSetPlayer(j.CharId, hp: 100000); return 0; });
        var boss = await OnlyMonsterAsync(j.CharId, 1004, 0, 2.5f);

        await World.InvokeAsync(() => { World.DebugBossPatternNow(boss, j.CharId); return 0; });
        var warn = await c.ReceiveUntilAsync<S2C_SkillWarning>(w => w.CasterId == boss);
        Assert.Equal(3901, warn.SkillId);
        Assert.Equal(5f, warn.Radius);
        Assert.Equal(1500, warn.DelayMs);
        var t0 = DateTime.UtcNow;
        var slam = await c.ReceiveUntilAsync<S2C_DamageBatch>(b => b.SourceId == boss && b.SkillId == 3901, timeoutMs: 4000);
        Assert.True((DateTime.UtcNow - t0).TotalMilliseconds >= 1200);
        Assert.Contains(slam.Hits, x => x.TargetId == j.CharId);

        // HP 1 짜리 보스 처치 → DungeonClear
        var weak = await OnlyMonsterAsync(j.CharId, 1004, 0, 1.5f, hp: 1);
        var got = await AttackUntilDeadAsync(c, weak);
        Assert.Equal(101, got.OfType<S2C_DungeonClear>().Single().MapId);
    }
}
