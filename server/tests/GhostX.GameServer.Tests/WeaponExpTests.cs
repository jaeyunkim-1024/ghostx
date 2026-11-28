using Dapper;
using GhostX.GameServer.World;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;

namespace GhostX.GameServer.Tests;

/// <summary>
/// 요괴병기 경험치·레벨 (01.Rebuild/03.원작_동작_분석/16-요괴병기_경험치_레벨.md).
/// 시작 요괴병기 = 로렐라이 10001 (원작 list_arm level 8 → weapon_levels.csv base_level 8, Lv8 → 9 필요 2110).
/// 미글 1001 exp 17.
/// </summary>
[Collection("game")]
public class WeaponExpTests
{
    readonly GameServerFixture _f;
    public WeaponExpTests(GameServerFixture f) => _f = f;

    GameWorld World => _f.Host.Services.GetRequiredService<GameWorld>();
    /// <summary>경험치 기대값은 표에서 계산 (monsters.csv exp · data/tuning.csv exp.k)</summary>
    GhostX.Shared.Data.GameData Data => _f.Host.Services.GetRequiredService<GhostX.Shared.Data.GameData>();

    async Task<GameServerFixture.Joined> EnterDungeonAsync(Func<long, Task>? beforeJoin = null)
    {
        var j = await _f.JoinAsync(beforeJoin: beforeJoin);
        await j.Client.SendAsync(new C2S_DungeonEnterReq { MapId = 10010004 });
        await j.Client.ReceiveUntilAsync<S2C_DungeonEnterResult>(r => r.Code == DungeonResultCode.Ok);
        await j.Client.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 10010004);
        await j.Client.SendAsync(new C2S_MapReady { MapId = 10010004 });
        await j.Client.SendAsync(new C2S_SetArmed { Armed = true });
        return j;
    }

    async Task<long> OnlyMonsterAsync(long charId, int monsterId, float x, float z, int? hp = null)
    {
        await World.InvokeAsync(() => { World.DebugClearMonsters(charId); return 0; });
        return await World.InvokeAsync(() => World.DebugSpawn(charId, monsterId, x, z, hp));
    }

    /// <summary>쿨타임마다 기본 공격 → 대상이 죽고 S2C_WeaponExp 가 올 때까지 받은 메시지</summary>
    static async Task<List<object>> KillAsync(TestClient c, long targetId)
    {
        uint seq = 500;
        var got = new List<object>();
        for (int i = 0; i < 12; i++)
        {
            await c.SendAsync(new C2S_UseSkill { Seq = seq++, SkillId = 3001, TargetId = targetId });
            var end = DateTime.UtcNow.AddMilliseconds(850);
            while (DateTime.UtcNow < end)
            {
                object? m;
                try { m = await c.ReceiveAsync((int)Math.Max(1, (end - DateTime.UtcNow).TotalMilliseconds)); } catch (OperationCanceledException) { break; }
                if (m == null) break;
                got.Add(m);
                if (m is S2C_EntityDie d && d.EntityId == targetId)
                {
                    var end2 = DateTime.UtcNow.AddMilliseconds(400);
                    while (DateTime.UtcNow < end2)
                    {
                        try { m = await c.ReceiveAsync((int)Math.Max(1, (end2 - DateTime.UtcNow).TotalMilliseconds)); } catch (OperationCanceledException) { break; }
                        if (m == null) break;
                        got.Add(m);
                    }
                    return got;
                }
            }
        }
        Assert.Fail("대상이 죽지 않음");
        return got;
    }

    static async Task<(int Level, long Exp)> DbArmAsync(long uid, Func<(int, long), bool>? until = null)
    {
        var end = DateTime.UtcNow.AddSeconds(5);
        (int, long) row = default;
        while (DateTime.UtcNow < end)
        {
            await using var c = new MySqlConnection(GameServerFixture.TestDb);
            row = await c.QuerySingleAsync<(int, long)>("SELECT arm_level, arm_exp FROM character_item WHERE item_uid = @uid", new { uid });
            if (until == null || until(row)) break;
            await Task.Delay(100);
        }
        return row;
    }

    static Func<long, Task> Sql(string sql) => async ch =>
    {
        await using var c = new MySqlConnection(GameServerFixture.TestDb);
        await c.ExecuteAsync(sql, new { ch });
    };

    [DbFact]
    public async Task Kill_gives_exp_to_active_weapon_only_and_saves()
    {
        // 대기 칸 1(장비 칸 3)에 비류 — 경험치를 받으면 안 됨
        var j = await EnterDungeonAsync(Sql("INSERT INTO character_item (char_id, item_id, container, slot, count) VALUES (@ch, 10002, 1, 3, 1)"));
        await using var c = j.Client;
        var active = j.Auth.Items.Single(i => i.Container == 1 && i.Slot == 0);
        var wait = j.Auth.Items.Single(i => i.Container == 1 && i.Slot == 3);
        Assert.Equal((10001, (short)0), (active.ItemId, active.ArmLevel));   // 새 요괴병기 = 아직 안 정함 → base_level
        Assert.Equal((8, 0L), await World.InvokeAsync(() => World.DebugWeaponExp(j.CharId)));

        var m = await OnlyMonsterAsync(j.CharId, 1001, 0, 1.5f, hp: 1);
        var got = await KillAsync(c, m);
        var w = got.OfType<S2C_WeaponExp>().Single();
        // 캐릭터 = 미글 exp(표 17 × k) · 요괴병기 = 캐릭터 몫 ÷ k = 예전 그대로 17 (2026-11-28 PROPOSE k = 15, 요괴병기 성장 속도 유지)
        int charExp = Data.Monsters[1001].Exp, armExp = (int)Math.Round((double)charExp / Data.Tuning.ExpK, MidpointRounding.AwayFromZero);
        Assert.Equal(17, armExp);
        Assert.Equal((active.ItemUid, 10001, armExp, m), (w.ItemUid, w.WeaponItemId, w.Amount, w.MonsterEntityId));
        Assert.Equal(((short)8, 0L, 2110L), (w.FromLevel, w.FromExp, w.FromNeed));
        Assert.Equal(((short)8, (long)armExp, 2110L), (w.Level, w.Exp, w.Need));
        Assert.Equal(charExp, got.OfType<S2C_ExpGain>().Single().Gained);

        Assert.Equal((8, (long)armExp), await DbArmAsync(active.ItemUid, r => r.Item2 == armExp));
        Assert.Equal((0, 0L), await DbArmAsync(wait.ItemUid));
    }

    [DbFact]
    public async Task Weapon_levels_up_raises_attack_by_original_formula()
    {
        var j = await EnterDungeonAsync(Sql("UPDATE character_item SET arm_level = 8, arm_exp = 2100 WHERE char_id = @ch AND container = 1 AND slot = 0"));
        await using var c = j.Client;
        var uid = j.Auth.Items.Single(i => i.Container == 1 && i.Slot == 0).ItemUid;
        float before = await World.InvokeAsync(() => World.DebugAtk(j.CharId));
        Assert.Equal(10f + 79f * (14f * 8 + 86f) / 100f, before, 2);   // Lv1 캐릭터 ATK 10 + 로렐라이 79 × (14L+86)/100

        var m = await OnlyMonsterAsync(j.CharId, 1001, 0, 1.5f, hp: 1);
        var got = await KillAsync(c, m);
        var w = got.OfType<S2C_WeaponExp>().Single();
        Assert.Equal(((short)8, 2100L, 2110L), (w.FromLevel, w.FromExp, w.FromNeed));
        Assert.Equal(((short)9, 7L, 2610L), (w.Level, w.Exp, w.Need));   // 2100 + 17 − 2110
        float after = await World.InvokeAsync(() => World.DebugAtk(j.CharId));
        Assert.Equal(10f + 79f * (14f * 9 + 86f) / 100f, after, 2);
        Assert.Equal((9, 7L), await DbArmAsync(uid, r => r.Item1 == 9));
    }

    [DbFact]
    public async Task Saved_level_loads_back_and_max_level_does_not_gain()
    {
        var j = await EnterDungeonAsync(Sql("UPDATE character_item SET arm_level = 59, arm_exp = 0 WHERE char_id = @ch AND container = 1 AND slot = 0"));
        await using var c = j.Client;
        var active = j.Auth.Items.Single(i => i.Container == 1 && i.Slot == 0);
        Assert.Equal(((short)59, 0L), (active.ArmLevel, active.ArmExp));
        Assert.Equal((59, 0L), await World.InvokeAsync(() => World.DebugWeaponExp(j.CharId)));

        var m = await OnlyMonsterAsync(j.CharId, 1001, 0, 1.5f, hp: 1);
        var got = await KillAsync(c, m);
        Assert.Empty(got.OfType<S2C_WeaponExp>());   // 최고 레벨 59 (중국판 얼티밋 — 2026-11-27, 52 는 NEXT "-" 표시 규칙)
        Assert.Single(got.OfType<S2C_ExpGain>());     // 캐릭터 경험치는 그대로 받음
    }

    [DbFact]
    public async Task No_active_weapon_means_no_weapon_exp()
    {
        var j = await _f.JoinAsync(beforeJoin: Sql("DELETE FROM character_item WHERE char_id = @ch AND container = 1"));
        await using var c = j.Client;
        await c.SendAsync(new C2S_DungeonEnterReq { MapId = 10010004 });
        await c.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 10010004);
        await c.SendAsync(new C2S_MapReady { MapId = 10010004 });
        Assert.Equal((0, 0L), await World.InvokeAsync(() => World.DebugWeaponExp(j.CharId)));
    }

    [DbFact]
    public async Task Party_members_each_weapon_gets_own_share()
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
        await cb.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 10010004);
        await ca.SendAsync(new C2S_MapReady { MapId = 10010004 });
        await cb.SendAsync(new C2S_MapReady { MapId = 10010004 });
        await ca.SendAsync(new C2S_SetArmed { Armed = true });

        var m = await OnlyMonsterAsync(a.CharId, 1001, 0, 1.5f, hp: 1);
        var got = await KillAsync(ca, m);
        var wa = got.OfType<S2C_WeaponExp>().Single();
        var wb = await cb.ReceiveUntilAsync<S2C_WeaponExp>(timeoutMs: 5000);
        Assert.Equal((9, 9), (wa.Amount, wb.Amount));   // 캐릭터 몫과 같음: 17 × 1.1 / 2 → 9
        Assert.Equal(m, wb.MonsterEntityId);
        Assert.NotEqual(wa.ItemUid, wb.ItemUid);
    }

    [DbFact]
    public async Task Evolve_at_original_level_changes_weapon_and_keeps_level()
    {
        // 로렐라이 10001 → 옥토퍼스 10005 Lv13 (원작 진화 표). Lv12 면 거절
        var j = await _f.JoinAsync(beforeJoin: Sql("UPDATE character_item SET arm_level = 12, arm_exp = 5 WHERE char_id = @ch AND container = 1 AND slot = 0"));
        await using var c = j.Client;
        var uid = j.Auth.Items.Single(i => i.Container == 1 && i.Slot == 0).ItemUid;
        await c.SendAsync(new C2S_EvolveWeapon());
        Assert.Equal(EvolveResult.NotEvolvable, (await c.ReceiveUntilAsync<S2C_EvolveResult>()).Result);

        await using (var conn = new MySqlConnection(GameServerFixture.TestDb))
            await conn.ExecuteAsync("UPDATE character_item SET arm_level = 13 WHERE item_uid = @uid", new { uid });
        // 메모리에도 (접속 중 레벨업과 같게)
        await World.InvokeAsync(() => { World.DebugSetWeaponLevel(j.CharId, 13, 5); return 0; });

        await c.SendAsync(new C2S_EvolveWeapon());
        var d = await c.ReceiveUntilAsync<S2C_InventoryDelta>(x => x.Reason == InventoryReason.Equip);
        var it = d.Changed.Single();
        Assert.Equal((uid, 10005, (short)13, 5L), (it.ItemUid, it.ItemId, it.ArmLevel, it.ArmExp));
        await c.ReceiveUntilAsync<S2C_EquipChanged>(e => e.EntityId == j.CharId && e.WeaponItemId == 10005);
        var r = await c.ReceiveUntilAsync<S2C_EvolveResult>();
        Assert.Equal((EvolveResult.Ok, 10001, 10005), (r.Result, r.FromItemId, r.ToItemId));
        await using (var conn = new MySqlConnection(GameServerFixture.TestDb))
        {
            Assert.Equal(10005, await conn.ExecuteScalarAsync<int>("SELECT item_id FROM character_item WHERE item_uid = @uid", new { uid }));
            Assert.Equal(2, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM item_log WHERE char_id = @c AND reason = 10", new { c = j.CharId }));
        }
        // 옥토퍼스는 진화 표가 없음 → 다시 누르면 거절
        await c.SendAsync(new C2S_EvolveWeapon());
        Assert.Equal(EvolveResult.NotEvolvable, (await c.ReceiveUntilAsync<S2C_EvolveResult>()).Result);
    }

    [Fact]
    public void Orb_split_matches_original_rule()
    {
        // 원작 0x447980 — 기본 테스트는 GhostX.Shared.Tests 에. 여기선 서버가 보내는 양으로 나눠 보는 대표 값만
        Assert.Single(WeaponExpRules.Split(17, 2110));
    }
}
