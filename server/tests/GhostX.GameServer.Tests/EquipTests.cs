using Dapper;
using GhostX.GameServer.World;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;

namespace GhostX.GameServer.Tests;

/// <summary>
/// 장비 10칸 · 세트 · 스탯 포인트 · 명예칭호 (01.Rebuild/03.원작_동작_분석/28-장비_능력치_평판_도감.md, migration 010).
/// 스탯 계수 · 레벨당 포인트는 char_stats.csv (원작 숫자 없음 — 결정 필요) 를 읽어 기대값을 만듦
/// </summary>
[Collection("game")]
public class EquipTests
{
    readonly GameServerFixture _f;
    public EquipTests(GameServerFixture f) => _f = f;
    GameWorld World => _f.Host.Services.GetRequiredService<GameWorld>();
    GhostX.Shared.Data.GameData Data => _f.Host.Services.GetRequiredService<GhostX.Shared.Data.GameData>();

    static Func<long, Task> Seed(int level, string extraSql = "", params (int Item, short Slot)[] bag) => async ch =>
    {
        await using var c = new MySqlConnection(GameServerFixture.TestDb);
        await c.ExecuteAsync("UPDATE `character` SET level = @level WHERE char_id = @ch", new { ch, level });
        foreach (var (item, slot) in bag)
            await c.ExecuteAsync("INSERT INTO character_item (char_id, item_id, container, slot, count) VALUES (@ch, @item, 0, @slot, 1)", new { ch, item, slot });
        if (extraSql.Length > 0) await c.ExecuteAsync(extraSql, new { ch });
    };

    static async Task<T> Db<T>(string sql, object args)
    {
        await using var c = new MySqlConnection(GameServerFixture.TestDb);
        return (await c.ExecuteScalarAsync<T>(sql, args))!;
    }

    /// <summary>DB 값이 기대값이 될 때까지 최대 5초 (저장은 DB 큐 뒤)</summary>
    static async Task<T> DbUntil<T>(string sql, object args, T want)
    {
        var end = DateTime.UtcNow.AddSeconds(5);
        T v = default!;
        while (DateTime.UtcNow < end)
        {
            v = await Db<T>(sql, args);
            if (Equals(v, want)) break;
            await Task.Delay(100);
        }
        return v;
    }

    [DbFact]
    public async Task Gear_goes_to_original_slots_and_set_bonus_counts()
    {
        // 지저분한 반지 60110101(Lv6) · 지저분한 목걸이 70110102(Lv6) = 세트 1 하수도의 보물 (2개 → 인 +1), 광기의 눈동자 반지 60110102(Lv9)
        var j = await _f.JoinAsync(beforeJoin: Seed(20, "", (60110101, 1), (70110102, 2), (60110102, 3)));
        await using var c = j.Client;
        var sheet0 = await c.ReceiveUntilAsync<S2C_CharSheet>();
        Assert.Equal(new short[] { 10, 10, 10, 10, 10 }, sheet0.Base);
        var uid = (int id) => j.Auth.Items.Single(i => i.ItemId == id).ItemUid;

        // 종류로 칸: 반지 → 반지A(19)
        await c.SendAsync(new C2S_Equip { ItemUid = uid(60110101) });
        var d1 = await c.ReceiveUntilAsync<S2C_InventoryDelta>(d => d.Reason == InventoryReason.Equip);
        Assert.Contains(d1.Changed, x => x.ItemUid == uid(60110101) && x.Container == 1 && x.Slot == EquipRules.SlotRingA);
        await c.ReceiveUntilAsync<S2C_CharSheet>();

        // 칸 지정: 목걸이는 반지 칸에 못 감 → BadRequest, 목걸이 칸(18) 은 됨 → 세트 2개 = 인 +1
        await c.SendAsync(new C2S_EquipTo { ItemUid = uid(70110102), Slot = EquipRules.SlotRingB });
        Assert.Equal(ItemResultCode.BadRequest, (await c.ReceiveUntilAsync<S2C_ItemResult>()).Code);
        await c.SendAsync(new C2S_EquipTo { ItemUid = uid(70110102), Slot = EquipRules.SlotNecklace });
        var d2 = await c.ReceiveUntilAsync<S2C_InventoryDelta>(d => d.Reason == InventoryReason.Equip);
        Assert.Contains(d2.Changed, x => x.Slot == EquipRules.SlotNecklace);
        var sheet2 = await c.ReceiveUntilAsync<S2C_CharSheet>();
        Assert.Equal(11, sheet2.Total[4]);   // 인 10 + 세트 1
        Assert.True(sheet2.PhysDef > sheet0.PhysDef);   // 반지 물방 19
        Assert.Equal(sheet0.MagDef + 80, sheet2.MagDef);   // 목걸이 요방 80

        // 두 번째 반지 → 반지B(20), DB 칸도 같음
        await c.SendAsync(new C2S_Equip { ItemUid = uid(60110102) });
        var d3 = await c.ReceiveUntilAsync<S2C_InventoryDelta>(d => d.Reason == InventoryReason.Equip);
        Assert.Contains(d3.Changed, x => x.ItemUid == uid(60110102) && x.Slot == EquipRules.SlotRingB);
        Assert.Equal(20L, await DbUntil("SELECT slot FROM character_item WHERE item_uid = @u", new { u = uid(60110102) }, 20L));

        // 벗기 (예전 C2S_Unequip 칸 번호 그대로)
        await c.SendAsync(new C2S_Unequip { EquipSlot = EquipRules.SlotRingB });
        var d4 = await c.ReceiveUntilAsync<S2C_InventoryDelta>(d => d.Reason == InventoryReason.Equip);
        Assert.Contains(d4.Changed, x => x.ItemUid == uid(60110102) && x.Container == 0);
    }

    [DbFact]
    public async Task Level_requirement_blocks_wearing()
    {
        var j = await _f.JoinAsync(beforeJoin: Seed(5, "", (60110102, 1)));   // 반지 Lv9
        await using var c = j.Client;
        await c.SendAsync(new C2S_Equip { ItemUid = j.Auth.Items.Single(i => i.ItemId == 60110102).ItemUid });
        var r = await c.ReceiveUntilAsync<S2C_ItemResult>();
        Assert.Equal(ItemResultCode.NotEquipment, r.Code);
        Assert.Equal(EquipRules.Text(EquipCode.LowLevel), r.Message);
    }

    [DbFact]
    public async Task New_character_has_stats_10_points_5_and_level_up_adds_5()
    {
        // 사용자 결정 2026-11-28: 첫 생성 = 다섯 스탯 10 + 포인트 5, 레벨업마다 +5 (테스트 캐릭터 = API 생성과 같은 Lv1, 스탯 열 기본값)
        var j = await _f.JoinAsync();
        await using var c = j.Client;
        Assert.Equal(new short[] { 10, 10, 10, 10, 10 }, j.Auth.Equip.Stats);
        var s0 = await c.ReceiveUntilAsync<S2C_CharSheet>();
        Assert.Equal(new short[] { 10, 10, 10, 10, 10 }, s0.Base);
        Assert.Equal(5, s0.Points);
        await World.InvokeAsync(() => { World.DebugAddExp(j.CharId, Data.ExpToNext(1)); return 0; });
        var s1 = await c.ReceiveUntilAsync<S2C_CharSheet>(x => x.Points != 5);
        Assert.Equal(10, s1.Points);
    }

    [DbFact]
    public async Task Stat_points_up_and_reset_are_saved()
    {
        var cs = Data.CharStats;
        var j = await _f.JoinAsync(beforeJoin: Seed(3));
        await using var c = j.Client;
        var s0 = await c.ReceiveUntilAsync<S2C_CharSheet>();
        int total = EquipRules.PointsTotal(cs, 3);   // 사용자 결정: 5 + 5 × 2 = 15
        Assert.Equal((15, 1), (total, s0.ResetCount));   // 사용자 결정 S2: 처음 1회 (Lv3 은 구간 추가 없음)
        Assert.Equal(total, s0.Points);

        // 힘 +1 → 공격력 + str_atk, DB stat_str 11
        await c.SendAsync(new C2S_StatUp { Stat = 0 });
        // (다른 테스트의 운영값 다시 읽기가 정보창을 한 번 더 보낼 수 있어 조건으로 기다림)
        var s1 = await c.ReceiveUntilAsync<S2C_CharSheet>(x => x.Base[0] == 11);
        Assert.Equal(total - 1, s1.Points);
        Assert.Equal(s0.PhysAtk + (int)cs.StrAtk, s1.PhysAtk);
        Assert.Equal((byte)EquipCode.Ok, (await c.ReceiveUntilAsync<S2C_EquipResult>(r => r.Op == (byte)EquipOp.StatUp)).Code);
        Assert.Equal(11L, await DbUntil("SELECT CAST(stat_str AS SIGNED) FROM `character` WHERE char_id = @ch", new { ch = j.CharId }, 11L));

        // 초기화 → 모두 10, 횟수 0 → 다시 하면 막힘
        await c.SendAsync(new C2S_StatReset());
        var s2 = await c.ReceiveUntilAsync<S2C_CharSheet>(x => x.Base[0] == 10);
        Assert.Equal((total, 0), (s2.Points, s2.ResetCount));   // 쓴 포인트 전부 돌아옴
        await c.SendAsync(new C2S_StatUp { Stat = 4 });
        await c.ReceiveUntilAsync<S2C_CharSheet>(x => x.Base[4] == 11);
        await c.SendAsync(new C2S_StatReset());
        Assert.Equal((byte)EquipCode.NoResetCount, (await c.ReceiveUntilAsync<S2C_EquipResult>(r => r.Op == (byte)EquipOp.StatReset && r.Code != 0)).Code);
        Assert.Equal(1L, await DbUntil("SELECT stat_reset_used FROM `character` WHERE char_id = @ch", new { ch = j.CharId }, 1L));
    }

    [DbFact]
    public async Task Reset_count_grows_every_10_levels_and_live_override_applies_without_restart()
    {
        // Lv9 = 처음 1회 → Lv10 이 되면 +1 (사용자 결정 S2, reset_every_levels 10)
        var j = await _f.JoinAsync(beforeJoin: Seed(9));
        await using var c = j.Client;
        var s0 = await c.ReceiveUntilAsync<S2C_CharSheet>();
        Assert.Equal(1, s0.ResetCount);
        await World.InvokeAsync(() => { World.DebugAddExp(j.CharId, Data.ExpToNext(9)); return 0; });
        var s1 = await c.ReceiveUntilAsync<S2C_CharSheet>(x => x.ResetCount != 1);
        Assert.Equal(2, s1.ResetCount);

        // 운영값 stat.reset_every_levels = 5 · stat.str_atk = 4 (관리자 대시보드 → live_override + SETTINGS_RELOAD) → 재시작 없이 정보창이 바뀜
        await using (var db = new MySqlConnection(GameServerFixture.TestDb))
        {
            await db.ExecuteAsync("INSERT INTO live_override (setting_key, value) VALUES ('stat.reset_every_levels', 5), ('stat.str_atk', 4) ON DUPLICATE KEY UPDATE value = VALUES(value)");
            await db.ExecuteAsync("INSERT INTO server_command (type) VALUES ('SETTINGS_RELOAD')");
        }
        try
        {
            var s2 = await c.ReceiveUntilAsync<S2C_CharSheet>(x => x.ResetCount == 3, 15000);   // 1 + ⌊10 ÷ 5⌋
            Assert.Equal(3, s2.ResetCount);
        }
        finally
        {
            await using var db = new MySqlConnection(GameServerFixture.TestDb);
            await db.ExecuteAsync("DELETE FROM live_override WHERE setting_key LIKE 'stat.%'");
            long cmd = await db.ExecuteScalarAsync<long>("INSERT INTO server_command (type) VALUES ('SETTINGS_RELOAD'); SELECT LAST_INSERT_ID();");
            // 다시 읽기가 끝날 때까지 기다림 — 안 기다리면 다음 테스트가 str_atk 4 를 봄 (전체 실행에서 Stat_points_up_and_reset_are_saved 가 169 ≠ 170 으로 실패하던 원인)
            var until = DateTime.UtcNow.AddSeconds(15);
            while (DateTime.UtcNow < until && await db.ExecuteScalarAsync<int>("SELECT status FROM server_command WHERE cmd_id = @cmd", new { cmd }) == 0)
                await Task.Delay(100);
        }
    }

    [DbFact]
    public async Task Dogam_title_is_granted_and_can_be_worn()
    {
        // 40001 초보 요괴병기 헌터 = "5레벨에 요괴병기 5개 등록" → 접속 때 검사해서 줌
        var j = await _f.JoinAsync(beforeJoin: Seed(5,
            "INSERT INTO character_arm_dogam (char_id, weapon_id) VALUES (@ch, 10001), (@ch, 10002), (@ch, 10003), (@ch, 10004), (@ch, 10005)"));
        await using var c = j.Client;
        var before = await c.ReceiveUntilAsync<S2C_CharSheet>();   // 접속 정보창 → 그 뒤 칭호 검사 (DB 뒤)
        var g = await c.ReceiveUntilAsync<S2C_TitleGained>();
        Assert.Equal((GameWorld.TitleGainOk, 40001, false), (g.Result, g.TitleId, g.Standby));
        Assert.Equal(1L, await DbUntil("SELECT COUNT(*) FROM character_title WHERE char_id = @ch AND title_id = 40001", new { ch = j.CharId }, 1L));

        // 대기열 아닌 칭호만 장착 · 칭호 능력치(요공 13) 가 정보창에 들어감
        await c.SendAsync(new C2S_TitleSet { TitleId = 40001 });
        var after = await c.ReceiveUntilAsync<S2C_CharSheet>(x => x.TitleId == 40001);
        Assert.Equal(before.MagAtk + 13, after.MagAtk);
        Assert.Equal(40001L, await DbUntil("SELECT title_id FROM `character` WHERE char_id = @ch", new { ch = j.CharId }, 40001L));

        // 이미 있음 = 원작 0xf8, 없는 칭호 장착 = NoTitle, 해제
        await World.InvokeAsync(() => { World.DebugGrantTitle(j.CharId, 40001); return 0; });
        Assert.Equal(GameWorld.TitleGainAlready, (await c.ReceiveUntilAsync<S2C_TitleGained>()).Result);
        await c.SendAsync(new C2S_TitleSet { TitleId = 20001 });
        Assert.Equal((byte)EquipCode.NoTitle, (await c.ReceiveUntilAsync<S2C_EquipResult>(r => r.Op == (byte)EquipOp.TitleSet && r.Code != 0)).Code);
        await c.SendAsync(new C2S_TitleSet { TitleId = 0 });
        await c.ReceiveUntilAsync<S2C_CharSheet>(x => x.TitleId == 0);
        Assert.Equal(0L, await DbUntil("SELECT title_id FROM `character` WHERE char_id = @ch", new { ch = j.CharId }, 0L));
    }

    [DbFact]
    public async Task Mission_perfect_gives_original_reward_title_and_full_list_goes_to_standby()
    {
        // 원작 list_mission 5 rewardTitle "루나구출의 일등공신" = 칭호 20001 (미션 5 퍼펙트), 미궁 1001 = 20005
        // 목록 10개(char_stats title_max)를 미리 채워 두면 → 대기열로
        var fill = string.Join(", ", Enumerable.Range(0, 10).Select(i => $"(@ch, {40001 + i}, 0)"));
        var j = await _f.JoinAsync(beforeJoin: Seed(1, $"INSERT INTO character_title (char_id, title_id, standby) VALUES {fill}"));
        await using var c = j.Client;
        var list0 = await c.ReceiveUntilAsync<S2C_TitleList>();
        Assert.Equal(10, list0.Titles.Count);
        await World.InvokeAsync(() => { World.DebugMissionPerfectTitle(j.CharId, 5); return 0; });
        var g = await c.ReceiveUntilAsync<S2C_TitleGained>();
        Assert.Equal((GameWorld.TitleGainOk, 20001, true, 0), (g.Result, g.TitleId, g.Standby, g.Dropped));
        // 대기열이 차 있으면 먼저 들어온 대기 칭호를 지우고 넣음 (추정)
        await World.InvokeAsync(() => { World.DebugMissionPerfectTitle(j.CharId, 1001); return 0; });
        var g2 = await c.ReceiveUntilAsync<S2C_TitleGained>();
        Assert.Equal((20005, true, 20001), (g2.TitleId, g2.Standby, g2.Dropped));
        Assert.Equal(1L, await DbUntil("SELECT COUNT(*) FROM character_title WHERE char_id = @ch AND standby = 1", new { ch = j.CharId }, 1L));
        // 정식: 목록이 가득이면 s_01838
        await c.SendAsync(new C2S_TitlePromote { TitleId = 20005 });
        Assert.Equal((byte)EquipCode.TitleFull, (await c.ReceiveUntilAsync<S2C_EquipResult>(r => r.Op == (byte)EquipOp.TitlePromote)).Code);
        // 하나 지우면 정식으로 옮겨짐
        await c.SendAsync(new C2S_TitleDelete { TitleId = 40001 });
        await c.ReceiveUntilAsync<S2C_EquipResult>(r => r.Op == (byte)EquipOp.TitleDelete);
        await c.SendAsync(new C2S_TitlePromote { TitleId = 20005 });
        Assert.Equal((byte)EquipCode.Ok, (await c.ReceiveUntilAsync<S2C_EquipResult>(r => r.Op == (byte)EquipOp.TitlePromote)).Code);
        Assert.Equal(0L, await DbUntil("SELECT COUNT(*) FROM character_title WHERE char_id = @ch AND standby = 1", new { ch = j.CharId }, 0L));
    }
}
