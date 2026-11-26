using Dapper;
using GhostX.GameServer.World;
using GhostX.Shared.Net;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;

namespace GhostX.GameServer.Tests;

/// <summary>
/// 큐브·요혼 연성 (원작 petMake 연성 창 — 01.Rebuild/03.원작_동작_분석/14-큐브_요혼.md).
/// 부서진 큐브 120000001 soulmax 267, 요혼 1% = 1 · 10% = 100 · 100% = 10000.
/// </summary>
[Collection("game")]
public class CubeTests
{
    readonly GameServerFixture _f;
    public CubeTests(GameServerFixture f) => _f = f;

    GameWorld World => _f.Host.Services.GetRequiredService<GameWorld>();

    const int BrokenCube = 120000001, Soul1 = 130000001, Soul10 = 130000100, Soul100 = 130010000;
    static readonly int[] BrokenCubeArms = { 10009, 30002, 50009, 10003, 10005 };

    /// <summary>가방 칸 1부터 (아이템, 개수, 충전량) 넣기 — 칸 0 은 시작 물약</summary>
    static Func<long, Task> Give(params (int Item, int Count, int Soul)[] items) => async ch =>
    {
        await using var c = new MySqlConnection(GameServerFixture.TestDb);
        short slot = 1;
        foreach (var (item, count, soul) in items)
            await c.ExecuteAsync("INSERT INTO character_item (char_id, item_id, container, slot, count, soul) VALUES (@ch, @item, 0, @slot, @count, @soul)",
                new { ch, item, slot = slot++, count, soul });
    };

    static async Task<T> Db<T>(string sql, object args)
    {
        await using var c = new MySqlConnection(GameServerFixture.TestDb);
        return (await c.ExecuteScalarAsync<T>(sql, args))!;
    }

    static long Uid(GameServerFixture.Joined j, int itemId) => j.Auth.Items.Single(i => i.ItemId == itemId).ItemUid;

    [DbFact]
    public async Task Charge_fills_cube_without_overflow_and_rejects_too_pure_soul()
    {
        // 1% ×100, 10% ×5, 100% ×1 — 큐브 267 = 10% 2개(200) + 1% 67개
        var j = await _f.JoinAsync(beforeJoin: Give((BrokenCube, 1, 0), (Soul1, 100, 0), (Soul10, 5, 0), (Soul100, 1, 0)));
        await using var c = j.Client;
        long cube = Uid(j, BrokenCube), s1 = Uid(j, Soul1), s10 = Uid(j, Soul10), s100 = Uid(j, Soul100);
        Assert.Equal(0, j.Auth.Items.Single(i => i.ItemUid == cube).Soul);

        // 100% (10000) 는 남은 267 보다 커서 거절 — 원작 "요혼 농도를 낮춰주세요."
        await c.SendAsync(new C2S_CubeCharge { CubeUid = cube, SoulUid = s100 });
        var r = await c.ReceiveUntilAsync<S2C_CubeResult>();
        Assert.Equal((CubeAction.Charge, CubeResultCode.TooPure), (r.Action, r.Code));

        // 10% ×5 → 2개만 들어감 (200), 3개 남음
        await c.SendAsync(new C2S_CubeCharge { CubeUid = cube, SoulUid = s10 });
        var d = await c.ReceiveUntilAsync<S2C_InventoryDelta>(x => x.Reason == InventoryReason.Use);
        Assert.Contains(d.Changed, x => x.ItemUid == cube && x.Soul == 200);
        Assert.Contains(d.Changed, x => x.ItemUid == s10 && x.Count == 3);
        r = await c.ReceiveUntilAsync<S2C_CubeResult>();
        Assert.Equal((CubeResultCode.Ok, 200, false), (r.Code, r.Soul, r.Full));

        // 아직 안 찼으면 연성 거절
        await c.SendAsync(new C2S_CubeMake { CubeUid = cube });
        Assert.Equal(CubeResultCode.NotFull, (await c.ReceiveUntilAsync<S2C_CubeResult>()).Code);

        // 1% ×100 → 67개만 (가득 267), 33개 남음
        await c.SendAsync(new C2S_CubeCharge { CubeUid = cube, SoulUid = s1 });
        d = await c.ReceiveUntilAsync<S2C_InventoryDelta>(x => x.Reason == InventoryReason.Use);
        Assert.Contains(d.Changed, x => x.ItemUid == s1 && x.Count == 33);
        r = await c.ReceiveUntilAsync<S2C_CubeResult>();
        Assert.Equal((CubeResultCode.Ok, 267, true), (r.Code, r.Soul, r.Full));
        Assert.Equal(267, await Db<int>("SELECT soul FROM character_item WHERE item_uid = @u", new { u = cube }));
        Assert.Equal(33, await Db<int>("SELECT count FROM character_item WHERE item_uid = @u", new { u = s1 }));

        // 가득이면 더 못 넣음
        await c.SendAsync(new C2S_CubeCharge { CubeUid = cube, SoulUid = s1 });
        Assert.Equal(CubeResultCode.Full, (await c.ReceiveUntilAsync<S2C_CubeResult>()).Code);

        // 요혼이 아닌 것(물약)은 거절
        await c.SendAsync(new C2S_CubeCharge { CubeUid = cube, SoulUid = Uid(j, 2001) });
        Assert.Equal(CubeResultCode.NotSoul, (await c.ReceiveUntilAsync<S2C_CubeResult>()).Code);
    }

    [DbFact]
    public async Task Full_cube_makes_one_of_its_weapons_into_the_arm_bank()
    {
        // 원작: "연성에 성공하였습니다. 관리창에서 확인해주십시오" — 결과는 요괴병기 창고(관리창) 빈 칸, 창고 가득이면 −8 (18-요괴병기_메뉴.md)
        // 연성 창은 제노바 [요괴병기] 메뉴 안이라 제노바 곁(루나 연구소 124)에서 메뉴를 먼저 엶
        var j = await _f.JoinAsync(beforeJoin: async ch =>
        {
            await Give((BrokenCube, 1, 267), (BrokenCube, 1, 267), (BrokenCube, 1, 267))(ch);
            await using var db = new MySqlConnection(GameServerFixture.TestDb);
            await db.ExecuteAsync("UPDATE `character` SET map_id = 124, pos_x = -18.27, pos_z = -18.0, level = 20 WHERE char_id = @ch", new { ch });
        });
        await using var c = j.Client;
        var cubes = j.Auth.Items.Where(i => i.ItemId == BrokenCube).Select(i => i.ItemUid).ToList();

        // 메뉴를 거치지 않으면 거절 (창고 칸 정보 없음)
        await c.SendAsync(new C2S_CubeMake { CubeUid = cubes[0] });
        Assert.Equal(CubeResultCode.NoMenu, (await c.ReceiveUntilAsync<S2C_CubeResult>()).Code);

        await c.SendAsync(new C2S_ArmMenuOpen { NpcId = 10 });
        Assert.Equal(2, (await c.ReceiveUntilAsync<S2C_ArmInfo>()).BankSlots);

        await c.SendAsync(new C2S_CubeMake { CubeUid = cubes[0] });
        var d = await c.ReceiveUntilAsync<S2C_InventoryDelta>(x => x.Reason == InventoryReason.Use);
        Assert.Contains(cubes[0], d.Removed);
        var made = d.Changed.Single();
        Assert.Contains(made.ItemId, BrokenCubeArms);
        Assert.Equal((3, 0), (made.Container, made.Slot));
        var r = await c.ReceiveUntilAsync<S2C_CubeResult>();
        Assert.Equal((CubeAction.Make, CubeResultCode.Ok, made.ItemId), (r.Action, r.Code, r.WeaponItemId));

        Assert.Equal(0, await Db<int>("SELECT COUNT(*) FROM character_item WHERE item_uid = @u", new { u = cubes[0] }));
        Assert.Equal((made.ItemId, 3), (await Db<int>("SELECT item_id FROM character_item WHERE item_uid = @u", new { u = made.ItemUid }),
                                        await Db<int>("SELECT container FROM character_item WHERE item_uid = @u", new { u = made.ItemUid })));
        Assert.Equal(2, await Db<int>("SELECT COUNT(*) FROM item_log WHERE char_id = @c AND reason = 7", new { c = j.CharId }));

        // 둘째는 창고 칸 1, 셋째는 창고(처음 2칸)가 가득 → −8 "요괴병기 창고가 가득 차 있습니다." · 큐브는 그대로
        await c.SendAsync(new C2S_CubeMake { CubeUid = cubes[1] });
        d = await c.ReceiveUntilAsync<S2C_InventoryDelta>(x => x.Reason == InventoryReason.Use);
        Assert.Equal((3, 1), (d.Changed.Single().Container, d.Changed.Single().Slot));
        Assert.Equal(CubeResultCode.Ok, (await c.ReceiveUntilAsync<S2C_CubeResult>()).Code);
        await c.SendAsync(new C2S_CubeMake { CubeUid = cubes[2] });
        Assert.Equal(CubeResultCode.BankFull, (await c.ReceiveUntilAsync<S2C_CubeResult>()).Code);
        Assert.Equal(1, await Db<int>("SELECT COUNT(*) FROM character_item WHERE item_uid = @u", new { u = cubes[2] }));

        // 창고의 요괴병기를 관리 창에서 대기 칸으로 옮기면 Space 교체로 쓸 수 있음
        await c.SendAsync(new C2S_ArmMove { NpcId = 10, ItemUid = made.ItemUid, ToContainer = 1, ToSlot = -1 });
        var mv = await c.ReceiveUntilAsync<S2C_InventoryDelta>(x => x.Reason == InventoryReason.Equip);
        Assert.Contains(mv.Changed, x => x.ItemUid == made.ItemUid && x.Container == 1);
        Assert.Equal(ArmCode.Ok, (await c.ReceiveUntilAsync<S2C_ArmResult>()).Code);
    }

    [DbFact]
    public async Task Soul_convert_splits_one_into_hundred_lower_and_lowest_cannot_convert()
    {
        var j = await _f.JoinAsync(beforeJoin: Give((Soul100, 2, 0), (Soul1, 1, 0)));
        await using var c = j.Client;
        long s100 = Uid(j, Soul100), s1 = Uid(j, Soul1);

        await c.SendAsync(new C2S_SoulConvert { SoulUid = s100 });
        var d = await c.ReceiveUntilAsync<S2C_InventoryDelta>(x => x.Reason == InventoryReason.Use);
        Assert.Contains(d.Changed, x => x.ItemUid == s100 && x.Count == 1);
        Assert.Contains(d.Changed, x => x.ItemId == Soul10 && x.Count == 100);
        Assert.Equal(CubeResultCode.Ok, (await c.ReceiveUntilAsync<S2C_CubeResult>()).Code);

        // 1% 는 더 낮출 수 없음 — 원작 "요혼농도를 변환할 수 없습니다."
        await c.SendAsync(new C2S_SoulConvert { SoulUid = s1 });
        Assert.Equal(CubeResultCode.CannotConvert, (await c.ReceiveUntilAsync<S2C_CubeResult>()).Code);
    }

    [DbFact]
    public async Task Cube_is_personal_and_hunting_does_not_fill_it_even_in_party()
    {
        // 원작: 요혼은 상점 아이템, 처치 구슬은 요괴병기 경험치 (14-큐브_요혼.md §0) → 사냥·파티원 처치로 큐브가 차지 않음
        var a = await _f.JoinAsync(beforeJoin: Give((BrokenCube, 1, 10), (Soul1, 5, 0)));
        var b = await _f.JoinAsync(beforeJoin: Give((BrokenCube, 1, 10)));
        await using var ca = a.Client;
        await using var cb = b.Client;
        await ca.SendAsync(new C2S_PartyInvite { TargetId = b.CharId });
        await cb.ReceiveUntilAsync<S2C_PartyInvited>();
        await cb.SendAsync(new C2S_PartyAnswer { InviterId = a.CharId, Accept = true });
        await cb.ReceiveUntilAsync<S2C_PartyState>(s => s.Members.Any(x => x.CharId == b.CharId));

        long cubeA = Uid(a, BrokenCube), cubeB = Uid(b, BrokenCube);
        await ca.SendAsync(new C2S_CubeCharge { CubeUid = cubeA, SoulUid = Uid(a, Soul1) });
        Assert.Equal((CubeResultCode.Ok, 15), ((await ca.ReceiveUntilAsync<S2C_CubeResult>()) is var r ? (r.Code, r.Soul) : default));
        Assert.Equal(10, await Db<int>("SELECT soul FROM character_item WHERE item_uid = @u", new { u = cubeB }));

        // 남의 큐브는 못 건드림
        await cb.SendAsync(new C2S_CubeMake { CubeUid = cubeA });
        Assert.Equal(CubeResultCode.NotFound, (await cb.ReceiveUntilAsync<S2C_CubeResult>()).Code);

        // 몬스터를 잡아도 큐브는 그대로
        await ca.SendAsync(new C2S_DungeonEnterReq { MapId = 10010004 });
        await ca.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 10010004);
        await ca.SendAsync(new C2S_MapReady { MapId = 10010004 });
        await World.InvokeAsync(() => { World.DebugClearMonsters(a.CharId); return 0; });
        var mob = await World.InvokeAsync(() => World.DebugSpawn(a.CharId, 1001, 0, 1.0f, 1));
        await ca.SendAsync(new C2S_SetArmed { Armed = true });
        uint seq = 900;
        bool killed = false;
        for (int i = 0; i < 8 && !killed; i++)
        {
            await ca.SendAsync(new C2S_UseSkill { Seq = seq++, SkillId = 3001, TargetId = mob });
            try { await ca.ReceiveUntilAsync<S2C_EntityDie>(x => x.EntityId == mob, 900); killed = true; }
            catch (Exception) { /* 쿨타임 — 다시 */ }
        }
        Assert.True(killed, "몬스터를 잡지 못함");
        await Task.Delay(300);
        Assert.Equal(15, await World.InvokeAsync(() => World.DebugItemSoul(a.CharId, cubeA)));
        Assert.Equal(15, await Db<int>("SELECT soul FROM character_item WHERE item_uid = @u", new { u = cubeA }));
    }
}
