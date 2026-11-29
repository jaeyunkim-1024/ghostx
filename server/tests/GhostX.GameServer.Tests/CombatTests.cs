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
    /// <summary>경험치 기대값은 표에서 계산 (exp.csv · monsters.csv — 경험치 배수 k, data/tuning.csv exp.k)</summary>
    GhostX.Shared.Data.GameData Data => _f.Host.Services.GetRequiredService<GhostX.Shared.Data.GameData>();

    /// <summary>혼자 던전 입장 → MapReady 까지</summary>
    async Task<(GameServerFixture.Joined J, S2C_EnterMap Dungeon)> EnterDungeonAsync(Func<long, Task>? beforeJoin = null)
    {
        var j = await _f.JoinAsync(beforeJoin: beforeJoin);
        await j.Client.SendAsync(new C2S_DungeonEnterReq { MapId = 10010004 });
        await j.Client.ReceiveUntilAsync<S2C_DungeonEnterResult>(r => r.Code == DungeonResultCode.Ok);
        var enter = await j.Client.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 10010004);
        await j.Client.SendAsync(new C2S_MapReady { MapId = 10010004 });
        await j.Client.SendAsync(new C2S_SetArmed { Armed = true });   // 합체해야 공격 가능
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

    /// <summary>
    /// HP 1 로 만든 캐릭터가 몬스터에게 쓰러질 때까지 (MISSION 재개 2026-11-28 — 부활·후송 테스트가 가끔 실패하던 원인).
    /// ① 테스트 서버 무응답 끊김은 3초(GameServerFixture IdleTimeoutSeconds) — 진짜 클라는 핑을 보내지만 이 테스트는 보낼 게 없어서,
    ///    죽기까지 3초가 넘으면 세션이 끊겨 EntityDie 가 안 왔음 → 2초마다 핑.
    /// ② 자연 회복(player.csv regen 2%/초 = Lv1 1220 기준 +25)이 미글 예비 동작(~1초) 동안 1~2번 끼면 HP 26~51 → 미글 한 대 29~35 로 한 번에 안 죽고
    ///    다음 공격(예비+공격 2.2~2.3초 뒤)까지 감 → 그래서 3초를 넘기는 경우가 생겼음. 쓰러지는지 자체는 그대로 검사.
    /// </summary>
    static async Task WaitOwnDeathAsync(TestClient c, long charId, int rounds = 4)
    {
        var got = new List<object>();
        for (int i = 0; i < rounds; i++)
        {
            await c.SendAsync(new C2S_Ping { ClientTime = i + 1 });
            if (await CollectAsync(c, got, 2000, m => m is S2C_EntityDie d && d.EntityId == charId)) return;
        }
        Assert.Fail("몬스터에게 쓰러지지 않음");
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
        // 원작 악마의 발톱3(10010004) 배치: 미글 9 · 앨리오 4 · 드라크 6 · 모스키 1 · 아스타로 1 (메인 결정 2, C2 2026-11-29)
        Assert.Equal(21, mobs.Count);
        Assert.Equal(1, mobs.Count(m => m.MonsterId == 10010065));
        Assert.Equal(9, mobs.Count(m => m.MonsterId == 1001));
        Assert.Equal(4, mobs.Count(m => m.MonsterId == 1002));
        Assert.Equal(6, mobs.Count(m => m.MonsterId == 1003));
        var boss = mobs.Single(m => m.MonsterId == 1004);
        Assert.Equal(2000, boss.MaxHp);                 // 솔로: × (1 + 0.6×0)
        Assert.Equal("m00060", boss.Model);   // 원작 모스키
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

        // 바로 옆 미글(원작 Lv10, DEF 10, HP 130 그대로). 공격 = 원작 그대로 (사용자 결정 2026-11-26: 다시 맞추지 않음):
        //   ATK = (캐릭터 Lv1 10 + 로렐라이 원작 공격 79 × 요괴병기 Lv8 배율 (14×8+86)/100 = 1.98) × 세검 계열 1.0 = 166.42
        //   기대값 = 166.42 × 100/110 × 레벨차 0.55 = 83.21 → 편차 0.9~1.1 → 75~92, 치명 ×1.5 → 112~137 (CombatFormula 로 계산)
        //   곧바로 두 번째 → 쿨타임 거부. 근거 16-요괴병기_경험치_레벨.md (exe 0x6fbeb5)
        var a = await OnlyMonsterAsync(j.CharId, 1001, 0, 1.5f, hp: 130);
        await c.SendAsync(new C2S_UseSkill { Seq = 2, SkillId = 3001, TargetId = a });
        await c.SendAsync(new C2S_UseSkill { Seq = 3, SkillId = 3001, TargetId = a });
        var dmg = await c.ReceiveUntilAsync<S2C_DamageBatch>(b => b.SourceId == j.CharId);
        var d0 = dmg.Hits.Single().Damage;
        double exp0 = GhostX.Shared.Rules.CombatFormula.Expected((10 + 79 * GhostX.Shared.Rules.WeaponExpRules.AtkMul(8)) * 1.0, 1.0, 0, 10, 1, 10);
        int lo = (int)Math.Round(exp0 * 0.9, MidpointRounding.AwayFromZero), hi = (int)Math.Round(exp0 * 1.1, MidpointRounding.AwayFromZero);
        int clo = (int)Math.Round(exp0 * 0.9 * 1.5, MidpointRounding.AwayFromZero), chi = (int)Math.Round(exp0 * 1.1 * 1.5, MidpointRounding.AwayFromZero);
        Assert.Equal((75, 92, 112, 137), (lo, hi, clo, chi));
        Assert.True(d0 >= lo && d0 <= hi || d0 >= clo && d0 <= chi, $"데미지 {d0} (보통 {lo}~{hi} · 치명 {clo}~{chi})");
        Assert.Equal(SkillFailReason.Cooldown, (await c.ReceiveUntilAsync<S2C_SkillFail>(f => f.Seq == 3)).Reason);

        // 끝까지 → EntityDie + ExpGain = 미글 exp (솔로 — 몬스터가 더 높으면 감쇄 없음, 표 값 = 17 × k)
        int migExp = Data.Monsters[1001].Exp;
        var got = await AttackUntilDeadAsync(c, a);
        var die = got.OfType<S2C_EntityDie>().Single(d => d.EntityId == a);
        Assert.Equal(j.CharId, die.KillerId);
        var exp = got.OfType<S2C_ExpGain>().Single();
        Assert.Equal(migExp, exp.Gained);
        Assert.Equal(migExp, exp.Exp);
        Assert.Equal(Data.ExpToNext(1), exp.Need);

        // 이미 죽은 대상 → NoTarget (검사 순서가 쿨타임 → MP → 대상이라 쿨타임이 끝난 뒤에)
        await Task.Delay(900);
        await c.SendAsync(new C2S_UseSkill { Seq = 99, SkillId = 3001, TargetId = a });
        Assert.Equal(SkillFailReason.NoTarget, (await c.ReceiveUntilAsync<S2C_SkillFail>(f => f.Seq == 99)).Reason);
    }

    /// <summary>
    /// 몬스터 리스폰 = 같은 id 로 S2C_EntitySpawn (살아 있음·HP 가득). 클라는 이 id 가 이미 있으면(죽어 숨긴 모델) 지우고 새로 만든다
    /// (2026-11-26 리스폰 몬스터 안 보임 수정). 원작 시간 45초는 테스트에서 운영값 respawn.1001 = 1초로 줄여 확인
    /// </summary>
    [DbFact]
    public async Task Killed_monster_respawns_with_same_id_alive_and_full_hp()
    {
        var (j, _) = await EnterDungeonAsync();
        await using var c = j.Client;
        var data = _f.Host.Services.GetRequiredService<GhostX.Shared.Data.GameData>();
        Assert.All(new[] { 1001, 1002, 1003 }, id => Assert.Equal(45f, data.Monsters[id].Respawn));   // 원작 mobregentime 45초
        Assert.Equal(0f, data.Monsters[1004].Respawn);                                                // 보스는 다시 안 나옴
        await World.InvokeAsync(() => World.Settings.Apply("respawn.1001", 1));
        try
        {
            var a = await OnlyMonsterAsync(j.CharId, 1001, 0, 1.5f, hp: 1);
            await AttackUntilDeadAsync(c, a);
            var sp = await c.ReceiveUntilAsync<S2C_EntitySpawn>(s => s.Entity.EntityId == a, timeoutMs: 5000);
            Assert.Equal(EntityKind.Monster, sp.Entity.Kind);
            Assert.False(sp.Entity.Dead);
            Assert.Equal(sp.Entity.MaxHp, sp.Entity.Hp);
            Assert.Equal(1001, sp.Entity.MonsterId);
        }
        finally
        {
            await World.InvokeAsync(() => World.Settings.RespawnSeconds.Remove(1001));
        }
    }

    [DbFact]
    public async Task Monster_aggroes_and_hits_player_then_player_dies_and_revives_at_half_hp()
    {
        var (j, enter) = await EnterDungeonAsync();
        await using var c = j.Client;
        await OnlyMonsterAsync(j.CharId, 1001, 1f, 0);

        // 미글(원작 Lv10, ATK 26) → Lv1 DEF 5 : 26×100/105×레벨차 1.3(상한) ≈ 32 → 29~35 (치명 ~44~53, 2타 공격이면 절반)
        var hit = await c.ReceiveUntilAsync<S2C_DamageBatch>(b => b.Hits.Any(h => h.TargetId == j.CharId), timeoutMs: 5000);
        var h = hit.Hits.Single(x => x.TargetId == j.CharId);
        Assert.InRange(h.Damage, 14, 54);
        Assert.Equal(1220 - h.Damage, h.Hp);          // 테스트 캐릭터 = Lv1 가득 1220 (원작 HUD 직선)

        // HP 1 로 만들고 다음 공격에 사망
        await World.InvokeAsync(() => { World.DebugSetPlayer(j.CharId, hp: 1); return 0; });
        // 다음 공격까지 (공격 간격 1.6초 + 예비 동작 ~1초) 테스트 서버 무응답 끊김(3초)에 걸리지 않게 핑 (WaitOwnDeathAsync)
        await WaitOwnDeathAsync(c, j.CharId);

        // 죽은 동안 공격·이동 무시
        await c.SendAsync(new C2S_UseSkill { Seq = 5, SkillId = 3001, TargetId = 1 });
        Assert.Equal(SkillFailReason.Dead, (await c.ReceiveUntilAsync<S2C_SkillFail>(f => f.Seq == 5)).Reason);

        // 부활 아이템이 없는데 [예] → 거절, 쓰러진 채 (원작: 아이템이 없으면 이 물음 자체가 안 뜸)
        await c.SendAsync(new C2S_Revive { UseItem = true });
        Assert.Equal(ItemResultCode.NotFound, (await c.ReceiveUntilAsync<S2C_ItemResult>()).Code);

        // 후송 → 마을에서 HP 50%
        await c.SendAsync(new C2S_Revive { UseItem = false });
        var town = await c.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == GameServerFixture.TownId);
        Assert.Equal(610, town.Self.Hp);              // Lv1 최대 1220 × 50%
        Assert.False(town.Self.Dead);
    }

    /// <summary>원작 사망 창 [예]: 가방의 부활의 생령 1개를 쓰고 쓰러진 자리에서 일어남 (03-몬스터_전투_UI.md §7)</summary>
    [DbFact]
    public async Task Revive_item_stands_up_in_place_and_consumes_one()
    {
        var (j, _) = await EnterDungeonAsync(async ch =>
        {
            await using var conn = new MySqlConnection(GameServerFixture.TestDb);
            await conn.ExecuteAsync("INSERT INTO character_item (char_id, item_id, container, slot, count) VALUES (@ch, 150000001, 0, 5, 2)", new { ch });
        });
        await using var c = j.Client;
        await World.InvokeAsync(() => { World.DebugClearMonsters(j.CharId); return 0; });
        await World.InvokeAsync(() => { World.DebugSetPlayer(j.CharId, hp: 1); return 0; });
        await World.InvokeAsync(() => World.DebugSpawn(j.CharId, 1001, 0.8f, 0));
        await WaitOwnDeathAsync(c, j.CharId);
        await World.InvokeAsync(() => { World.DebugClearMonsters(j.CharId); return 0; });

        await c.SendAsync(new C2S_Revive { UseItem = true });
        var delta = await c.ReceiveUntilAsync<S2C_InventoryDelta>();
        var left = delta.Changed.Single();
        Assert.Equal(150000001, left.ItemId);
        Assert.Equal(1, left.Count);
        var rs = await c.ReceiveUntilAsync<S2C_Respawn>(r => r.EntityId == j.CharId);
        Assert.Equal(610, rs.Hp);                     // Lv1 최대 1220 × 50%
        await using var db = new MySqlConnection(GameServerFixture.TestDb);
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT count FROM character_item WHERE item_uid = @u", new { u = left.ItemUid }));
    }

    /// <summary>원작 순서 (monster_attacks.csv): 대상을 잡으면 WARMODE → 예비 동작 SIGN → 공격 동작 ATK → atk 시각에 데미지</summary>
    [DbFact]
    public async Task Monster_attack_follows_original_sign_then_attack_then_delayed_hit()
    {
        var (j, _) = await EnterDungeonAsync();
        await using var c = j.Client;
        var mob = await OnlyMonsterAsync(j.CharId, 1001, 1f, 0);   // 미글 m00008: SIGN 0.97~1.03초, ATK 안 0.07~0.13초에 타격

        Assert.Equal(MonsterActionKind.WarMode, (await c.ReceiveUntilAsync<S2C_MonsterAction>(a => a.EntityId == mob)).Kind);
        var sign = await c.ReceiveUntilAsync<S2C_MonsterAction>(a => a.EntityId == mob && a.Kind == MonsterActionKind.Sign);
        var signAt = DateTime.UtcNow;
        Assert.InRange(sign.No, 1, 2);
        Assert.Equal(j.CharId, sign.TargetId);
        var atk = await c.ReceiveUntilAsync<S2C_MonsterAction>(a => a.EntityId == mob && a.Kind == MonsterActionKind.Attack);
        Assert.Equal(sign.No, atk.No);
        await c.ReceiveUntilAsync<S2C_DamageBatch>(b => b.SourceId == mob && b.Hits.Any(h => h.TargetId == j.CharId));
        // 예비 동작(약 1초) 동안은 맞지 않음 — 틱(50ms)·전송 지연 여유
        Assert.True((DateTime.UtcNow - signAt).TotalSeconds >= 0.8, "SIGN 뒤 너무 빨리 맞음");
    }

    [DbFact]
    public async Task Evacuate_moves_back_to_town()
    {
        var (j, _) = await EnterDungeonAsync();
        await using var c = j.Client;
        await World.InvokeAsync(() => { World.DebugClearMonsters(j.CharId); return 0; });
        await World.InvokeAsync(() => { World.DebugSetPlayer(j.CharId, hp: 1); return 0; });
        await World.InvokeAsync(() => World.DebugSpawn(j.CharId, 1001, 0.8f, 0));
        await WaitOwnDeathAsync(c, j.CharId);
        await c.SendAsync(new C2S_Revive { UseItem = false });   // 원작 후송
        var town = await c.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == GameServerFixture.TownId);
        Assert.Equal(610, town.Self.Hp);              // Lv1 최대 1220 × 50%
        Assert.False(town.Self.Dead);
    }

    [DbFact]
    public async Task Kill_with_pending_exp_levels_up_and_saves()
    {
        var (j, _) = await EnterDungeonAsync();
        await using var c = j.Client;
        long need1 = Data.ExpToNext(1), start = need1 - 5;   // Lv1 → 2 까지 5 남김
        int migExp = Data.Monsters[1001].Exp;
        await World.InvokeAsync(() => { World.DebugSetPlayer(j.CharId, exp: start); return 0; });
        var a = await OnlyMonsterAsync(j.CharId, 1001, 0, 1.5f, hp: 1);

        var got = await AttackUntilDeadAsync(c, a);
        var lv = got.OfType<S2C_LevelUp>().Single(l => l.EntityId == j.CharId);
        Assert.Equal(2, lv.Level);
        Assert.Equal(1255, lv.MaxHp);                 // 1220 + 35 (원작 HUD 레벨당 35)
        Assert.Equal(lv.MaxHp, lv.Hp);
        var exp = got.OfType<S2C_ExpGain>().Single();
        Assert.Equal(start + migExp - need1, exp.Exp);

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
        Assert.Equal((2, start + migExp - need1), row);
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
        await ca.SendAsync(new C2S_DungeonEnterReq { MapId = 10010004 });
        await ca.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 10010004);
        var be = await cb.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 10010004);
        var boss = be.Entities.Single(e => e.MonsterId == 1004);
        Assert.Equal(3200, boss.MaxHp);               // 2000 × 1.6
        await ca.SendAsync(new C2S_MapReady { MapId = 10010004 });
        await cb.SendAsync(new C2S_MapReady { MapId = 10010004 });
        await ca.SendAsync(new C2S_SetArmed { Armed = true });

        var m = await OnlyMonsterAsync(a.CharId, 1001, 0, 1.5f, hp: 1);
        var got = await AttackUntilDeadAsync(ca, m);
        int share = GhostX.Shared.Rules.ExpRules.ForMember(Data.Monsters[1001].Exp, 2, 1, Data.Monsters[1001].Level);   // 미글 exp × 1.1 / 2 (표 값 17 × k)
        Assert.Equal(share, got.OfType<S2C_ExpGain>().Single().Gained);
        Assert.Equal(share, (await cb.ReceiveUntilAsync<S2C_ExpGain>(timeoutMs: 5000)).Gained);
        // BP 는 나누지 않고 각자 굴림: 1001 = 1~2 를 둘 다 받음
        Assert.InRange(got.OfType<S2C_BpDelta>().Single().Delta, 1, 2);
        Assert.InRange((await cb.ReceiveUntilAsync<S2C_BpDelta>(timeoutMs: 5000)).Delta, 1, 2);
    }

    [DbFact]
    public async Task Boss_pattern_warns_then_hits_and_boss_kill_clears_dungeon()
    {
        var (j, _) = await EnterDungeonAsync();
        await using var c = j.Client;
        // 보스 기본 공격(ATK 60, Lv12) + 내려찍기에 죽지 않게 HP 를 크게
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
        Assert.Equal(10010004, got.OfType<S2C_DungeonClear>().Single().MapId);
    }

    [DbFact]
    public async Task Weapon_skill_hits_at_original_timing_and_other_weapon_skill_is_rejected()
    {
        var (j, _) = await EnterDungeonAsync();   // 합체까지 함
        await using var c = j.Client;
        await World.InvokeAsync(() => { World.DebugSetPlayer(j.CharId, level: 20); return 0; });
        var m = await OnlyMonsterAsync(j.CharId, 1001, 0, 1.5f);

        // 로렐라이(10001) 슬롯 1 = 탄검음 110030009 (전방 직선 3m, 원작 타격 0.83초) → 바로 보이는 건 시전, 데미지는 늦게
        var sent = DateTime.UtcNow;
        await c.SendAsync(new C2S_UseSkill { Seq = 1, SkillId = 110030009, TargetId = 0, Dir = 0 });
        Assert.Equal(110030009, (await c.ReceiveUntilAsync<S2C_SkillCast>(x => x.CasterId == j.CharId)).SkillId);
        var dmg = await c.ReceiveUntilAsync<S2C_DamageBatch>(b => b.SkillId == 110030009, timeoutMs: 3000);
        Assert.Contains(dmg.Hits, h => h.TargetId == m);
        Assert.True((DateTime.UtcNow - sent).TotalSeconds >= 0.6, "원작 타격 시각보다 일찍 맞음");

        // 다른 요괴병기(이도 무사시) 스킬은 못 씀
        await c.SendAsync(new C2S_UseSkill { Seq = 2, SkillId = 210030003, TargetId = 0, Dir = 0 });
        Assert.Equal(SkillFailReason.NoSkill, (await c.ReceiveUntilAsync<S2C_SkillFail>(f => f.Seq == 2)).Reason);
    }

    [DbFact]
    public async Task Lift_skill_knocks_monster_up_and_it_cannot_act_while_airborne()
    {
        // 단마류(310030015, 동작 B_LIFT) = skill_knock.csv 높이 1 · 800ms (영상 xcsyicgiPtw 3:09.3 기준 추정, 사용자 결정 2026-11-26)
        var (j, _) = await EnterDungeonAsync();
        await using var c = j.Client;
        await World.InvokeAsync(() => { World.DebugSetPlayer(j.CharId, level: 20); World.DebugSetWeapon(j.CharId, 30001); return 0; });
        var m = await OnlyMonsterAsync(j.CharId, 1001, 0, 1.5f, hp: 100000);

        await c.SendAsync(new C2S_UseSkill { Seq = 1, SkillId = 310030015, TargetId = 0, Dir = 0 });
        var dmg = await c.ReceiveUntilAsync<S2C_DamageBatch>(b => b.SkillId == 310030015, timeoutMs: 3000);
        var hit = dmg.Hits.Single(h => h.TargetId == m);
        Assert.Equal(1, hit.KnockHeight);
        Assert.Equal(800, hit.KnockMs);
        var air = await World.InvokeAsync(() => World.DebugAirborneLeft(j.CharId, m));
        Assert.InRange(air, 0.5, 0.81);

        // 기본 공격은 띄우지 않음
        await Task.Delay(900);
        await c.SendAsync(new C2S_UseSkill { Seq = 2, SkillId = 3001, TargetId = m });
        var basic = await c.ReceiveUntilAsync<S2C_DamageBatch>(b => b.SourceId == j.CharId && b.SkillId == 3001, timeoutMs: 2000);
        Assert.Equal(0, basic.Hits.Single(h => h.TargetId == m).KnockHeight);
    }

    [DbFact]
    public async Task Basic_attack_with_hit_delay_casts_now_and_damages_at_atk_time()
    {
        var (j, _) = await EnterDungeonAsync();
        await using var c = j.Client;
        var m = await OnlyMonsterAsync(j.CharId, 1001, 0, 1.5f, hp: 500);

        // 세검 1타 원작 atk 0.167초 → 동작(SkillCast)은 바로, 데미지는 그 뒤 (13-타격_연출_영상분석.md)
        var sent = DateTime.UtcNow;
        await c.SendAsync(new C2S_UseSkill { Seq = 1, SkillId = 3001, TargetId = m, HitDelayMs = 300 });
        await c.ReceiveUntilAsync<S2C_SkillCast>(x => x.CasterId == j.CharId);
        var castAt = (DateTime.UtcNow - sent).TotalSeconds;
        var dmg = await c.ReceiveUntilAsync<S2C_DamageBatch>(b => b.SourceId == j.CharId, timeoutMs: 2000);
        var hitAt = (DateTime.UtcNow - sent).TotalSeconds;
        Assert.Contains(dmg.Hits, h => h.TargetId == m);
        Assert.True(castAt < 0.25, $"시전이 늦음 {castAt:0.000}초");
        Assert.True(hitAt >= 0.27, $"타격 시각보다 일찍 맞음 {hitAt:0.000}초");

        // 대상 없이(0) 눌러도 타격 순간 사거리 안 가장 가까운 몬스터를 맞힘
        await Task.Delay(900);
        await c.SendAsync(new C2S_UseSkill { Seq = 2, SkillId = 3001, TargetId = 0, HitDelayMs = 200 });
        var dmg2 = await c.ReceiveUntilAsync<S2C_DamageBatch>(b => b.SourceId == j.CharId, timeoutMs: 2000);
        Assert.Contains(dmg2.Hits, h => h.TargetId == m);

        // 사거리 밖 대상은 지연이 있어도 바로 거부
        var far = await OnlyMonsterAsync(j.CharId, 1001, 30, 30);
        await Task.Delay(900);
        await c.SendAsync(new C2S_UseSkill { Seq = 3, SkillId = 3001, TargetId = far, HitDelayMs = 200 });
        Assert.Equal(SkillFailReason.OutOfRange, (await c.ReceiveUntilAsync<S2C_SkillFail>(f => f.Seq == 3)).Reason);
    }

    /// <summary>
    /// QA #19: 콤보 마지막 타의 휘두르기가 끝나자마자(세검 4타 Restart 0.30초) 보낸 다음 1타도 서버가 받아들임 —
    /// 클라 간격(세검 combo 0.20 · 0.20 · 0.267 → 마지막 0.30) 이 서버 최소 간격(families.csv 세검 0.20)보다 짧지 않음
    /// </summary>
    [DbFact]
    public async Task Basic_attack_next_combo_is_accepted_right_after_last_hit()
    {
        var (j, _) = await EnterDungeonAsync();
        await using var c = j.Client;
        var m = await OnlyMonsterAsync(j.CharId, 1001, 0, 1.5f, hp: 100000);

        var got = new List<object>();
        int[] gapMs = { 200, 200, 267, 300 };   // 1→2 · 2→3 · 3→4 (combo 지점), 4→다음 1타 (마지막 타 Restart)
        uint seq = 10;
        await c.SendAsync(new C2S_UseSkill { Seq = seq++, SkillId = 3001, TargetId = m, HitDelayMs = 167 });
        foreach (var gap in gapMs)
        {
            await CollectAsync(c, got, gap, _ => false);
            await c.SendAsync(new C2S_UseSkill { Seq = seq++, SkillId = 3001, TargetId = m, HitDelayMs = 167 });
        }
        await CollectAsync(c, got, 600, _ => false);
        Assert.DoesNotContain(got, x => x is S2C_SkillFail);
        Assert.Equal(5, got.OfType<S2C_SkillCast>().Count(x => x.CasterId == j.CharId));
    }
}
