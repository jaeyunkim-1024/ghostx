using Dapper;
using GhostX.Shared.Net;
using MySqlConnector;

namespace GhostX.GameServer.Tests;

/// <summary>
/// 요괴병기 메뉴 (원작 pet_menu.xml 생성·합성·관리 + 제노바 [요괴병기창고] + GX-Seed 도감 등록 — 01.Rebuild/03.원작_동작_분석/18-요괴병기_메뉴.md).
/// 제노바 = NPC 10, 루나 연구소(124). 요괴병기 창고 = container 3 (처음 2칸, 1500 / 2만 / 10만 원으로 5칸까지).
/// 결과 코드 = 원작 결과 패킷 값 (ArmCode 주석).
/// </summary>
[Collection("game")]
public class ArmMenuTests
{
    readonly GameServerFixture _f;
    public ArmMenuTests(GameServerFixture f) => _f = f;

    const int Genova = 10;
    const int Biryu = 10002, BiryuSeed = 160000001, TigerShark = 30002, Biryong = 50009, Lorelei = 10001;
    const int Soul1 = 130000001, Soul100 = 130010000;
    static readonly (int Item, int Count)[] BiryuMats = { (170021002, 5), (170031001, 2), (170013005, 1), (Soul1, 3) };

    /// <summary>제노바 곁(124)에서 레벨·돈으로 시작 + 가방(칸 1부터)·창고(칸 0부터) 아이템</summary>
    static Func<long, Task> Setup(int level = 20, long gold = 0, (int Item, int Count)[]? bag = null, int[]? bank = null, bool near = true) => async ch =>
    {
        await using var c = new MySqlConnection(GameServerFixture.TestDb);
        float x = near ? -18.27f : -5f, z = near ? -18.0f : -10f;
        await c.ExecuteAsync("UPDATE `character` SET map_id = 124, pos_x = @x, pos_z = @z, level = @level, gold = @gold WHERE char_id = @ch", new { ch, x, z, level, gold });
        short s = 1;
        foreach (var (item, count) in bag ?? Array.Empty<(int, int)>())
            await c.ExecuteAsync("INSERT INTO character_item (char_id, item_id, container, slot, count) VALUES (@ch, @item, 0, @s, @count)", new { ch, item, s = s++, count });
        short b = 0;
        foreach (var item in bank ?? Array.Empty<int>())
            await c.ExecuteAsync("INSERT INTO character_item (char_id, item_id, container, slot, count) VALUES (@ch, @item, 3, @b, 1)", new { ch, item, b = b++ });
    };

    static async Task<T> Db<T>(string sql, object args)
    {
        await using var c = new MySqlConnection(GameServerFixture.TestDb);
        return (await c.ExecuteScalarAsync<T>(sql, args))!;
    }

    static long Uid(GameServerFixture.Joined j, int itemId, int container) => j.Auth.Items.First(i => i.ItemId == itemId && i.Container == container).ItemUid;

    static async Task<S2C_ArmInfo> Open(TestClient c)
    {
        await c.SendAsync(new C2S_ArmMenuOpen { NpcId = Genova });
        return await c.ReceiveUntilAsync<S2C_ArmInfo>();
    }

    static async Task<S2C_ArmResult> Result(TestClient c, ArmAction a) => await c.ReceiveUntilAsync<S2C_ArmResult>(r => r.Action == a);

    [DbFact]
    public async Task Seed_registers_dogam_then_create_uses_materials_and_goes_to_bank()
    {
        var j = await _f.JoinAsync(beforeJoin: Setup(bag: BiryuMats.Append((BiryuSeed, 2)).ToArray()));
        await using var c = j.Client;
        Assert.Empty((await Open(c)).Dogam);

        // 도감 미등록 → −14 "도감에 등록되지 않은 요괴병기 입니다.."
        await c.SendAsync(new C2S_ArmCreate { NpcId = Genova, WeaponItemId = Biryu });
        Assert.Equal(ArmCode.NotRegistered, (await Result(c, ArmAction.Create)).Code);

        // 시드 오른쪽 클릭 → 도감 등록 (시드 1개 소모 — 추정), 두 번째는 "이미 등록된 GX-Seed입니다." (시드 그대로)
        long seed = Uid(j, BiryuSeed, 0);
        await c.SendAsync(new C2S_SeedRegister { ItemUid = seed });
        var d = await c.ReceiveUntilAsync<S2C_InventoryDelta>(x => x.Reason == InventoryReason.Use);
        Assert.Contains(d.Changed, x => x.ItemUid == seed && x.Count == 1);
        var sr = await Result(c, ArmAction.Seed);
        Assert.Equal((ArmCode.Ok, Biryu), (sr.Code, sr.Registered));
        await c.SendAsync(new C2S_SeedRegister { ItemUid = seed });
        Assert.Equal(ArmCode.AlreadyRegistered, (await Result(c, ArmAction.Seed)).Code);
        Assert.Equal(1, await Db<int>("SELECT count FROM character_item WHERE item_uid = @u", new { u = seed }));
        // 물약은 시드가 아님 (s_01560)
        await c.SendAsync(new C2S_SeedRegister { ItemUid = Uid(j, 2001, 0) });
        Assert.Equal(ArmCode.NotSeed, (await Result(c, ArmAction.Seed)).Code);

        // 생성: 재료 전부 소모 → 창고 칸 0
        await c.SendAsync(new C2S_ArmCreate { NpcId = Genova, WeaponItemId = Biryu });
        d = await c.ReceiveUntilAsync<S2C_InventoryDelta>(x => x.Reason == InventoryReason.Use);
        var made = d.Changed.Single(x => x.ItemId == Biryu);
        Assert.Equal((3, 0), (made.Container, made.Slot));
        Assert.Equal(4, d.Removed.Count);   // 재료 네 칸 모두 정확히 다 씀
        Assert.Equal((ArmCode.Ok, Biryu), (await Result(c, ArmAction.Create)) is var r ? (r.Code, r.WeaponItemId) : default);
        Assert.Equal(1, await Db<int>("SELECT COUNT(*) FROM character_arm_dogam WHERE char_id = @ch AND weapon_id = @w", new { ch = j.CharId, w = Biryu }));
        Assert.Equal(5, await Db<int>("SELECT COUNT(*) FROM item_log WHERE char_id = @ch AND reason = 11", new { ch = j.CharId }));

        // 재료가 없으면 −15 "요괴병기 재료에 문제가 있습니다."
        await c.SendAsync(new C2S_ArmCreate { NpcId = Genova, WeaponItemId = Biryu });
        Assert.Equal(ArmCode.Material, (await Result(c, ArmAction.Create)).Code);
    }

    [DbFact]
    public async Task Create_needs_level_and_free_bank_slot()
    {
        // 블라디미르(10007) 생성 레벨 30 > 20 → s_00506
        var j = await _f.JoinAsync(beforeJoin: async ch =>
        {
            await Setup(bag: BiryuMats, bank: new[] { TigerShark, Biryong })(ch);
            await using var c2 = new MySqlConnection(GameServerFixture.TestDb);
            await c2.ExecuteAsync("INSERT INTO character_arm_dogam (char_id, weapon_id) VALUES (@ch, 10007), (@ch, @b)", new { ch, b = Biryu });
        });
        await using var c = j.Client;
        var info = await Open(c);
        Assert.Equal(new[] { Biryu, 10007 }, info.Dogam);
        await c.SendAsync(new C2S_ArmCreate { NpcId = Genova, WeaponItemId = 10007 });
        Assert.Equal(ArmCode.Level, (await Result(c, ArmAction.Create)).Code);
        // 창고 2칸이 다 참 → −8 "요괴병기 창고 슬롯이 가득차 있습니다." · 재료 그대로
        await c.SendAsync(new C2S_ArmCreate { NpcId = Genova, WeaponItemId = Biryu });
        Assert.Equal(ArmCode.BankFull, (await Result(c, ArmAction.Create)).Code);
        Assert.Equal(3, await Db<int>("SELECT count FROM character_item WHERE char_id = @ch AND item_id = @i", new { ch = j.CharId, i = Soul1 }));
    }

    [DbFact]
    public async Task Manage_moves_between_carried_and_bank_with_original_rules()
    {
        // 창고: 비류(Lv1) · 블라디미르(Lv30), 활성 = 로렐라이(시작 장비), 캐릭터 Lv5 ([요괴병기] 선택지가 보이는 첫 레벨)
        var j = await _f.JoinAsync(beforeJoin: Setup(level: 5, bank: new[] { Biryu, 10007 }));
        await using var c = j.Client;
        await Open(c);
        long active = Uid(j, Lorelei, 1), biryu = Uid(j, Biryu, 3), vlad = Uid(j, 10007, 3);

        // 활성 요괴병기는 옮길 수 없음 (−7 s_01897)
        await c.SendAsync(new C2S_ArmMove { NpcId = Genova, ItemUid = active, ToContainer = 3, ToSlot = 1 });
        Assert.Equal(ArmCode.Equipped, (await Result(c, ArmAction.Move)).Code);
        // 잠긴 창고 칸 (처음 2칸) → s_01900
        await c.SendAsync(new C2S_ArmMove { NpcId = Genova, ItemUid = biryu, ToContainer = 3, ToSlot = 4 });
        Assert.Equal(ArmCode.Locked, (await Result(c, ArmAction.Move)).Code);
        // 블라디미르 Lv30 ≥ 캐릭터 Lv5 + 5 → 못 데리고 다님 (−16 s_01898)
        await c.SendAsync(new C2S_ArmMove { NpcId = Genova, ItemUid = vlad, ToContainer = 1, ToSlot = 3 });
        Assert.Equal(ArmCode.Level, (await Result(c, ArmAction.Move)).Code);

        // 비류 → 대기 칸 1, 다시 창고 칸 1 의 블라디미르와 맞바꾸기는 레벨 때문에 거절, 빈 대기 칸 2 로 회수
        await c.SendAsync(new C2S_ArmMove { NpcId = Genova, ItemUid = biryu, ToContainer = 1, ToSlot = 3 });
        var d = await c.ReceiveUntilAsync<S2C_InventoryDelta>(x => x.Reason == InventoryReason.Equip);
        Assert.Contains(d.Changed, x => x.ItemUid == biryu && x.Container == 1 && x.Slot == 3);
        Assert.Equal(ArmCode.Ok, (await Result(c, ArmAction.Move)).Code);
        Assert.Equal((1, 3), (await Db<int>("SELECT container FROM character_item WHERE item_uid = @u", new { u = biryu }),
                              await Db<int>("SELECT slot FROM character_item WHERE item_uid = @u", new { u = biryu })));

        // 대기 칸의 비류 → 창고 칸 0 (빈 칸)
        await c.SendAsync(new C2S_ArmMove { NpcId = Genova, ItemUid = biryu, ToContainer = 3, ToSlot = 0 });
        d = await c.ReceiveUntilAsync<S2C_InventoryDelta>(x => x.Reason == InventoryReason.Equip);
        Assert.Contains(d.Changed, x => x.ItemUid == biryu && x.Container == 3 && x.Slot == 0);
        Assert.Equal(ArmCode.Ok, (await Result(c, ArmAction.Move)).Code);

        // 창고 ↔ 창고 맞바꿈
        await c.SendAsync(new C2S_ArmMove { NpcId = Genova, ItemUid = biryu, ToContainer = 3, ToSlot = 1 });
        d = await c.ReceiveUntilAsync<S2C_InventoryDelta>();
        Assert.Contains(d.Changed, x => x.ItemUid == biryu && x.Slot == 1);
        Assert.Contains(d.Changed, x => x.ItemUid == vlad && x.Slot == 0);
        Assert.Equal(ArmCode.Ok, (await Result(c, ArmAction.Move)).Code);
    }

    [DbFact]
    public async Task Combine_needs_bank_pair_from_table_and_level()
    {
        // 타이거샤크 + 비룡 → 로렐라이 (Lv8, 원작 조합표). 캐릭터 Lv5 = 8 − 3 → 불가 (s_01904), Lv6 부터
        var j = await _f.JoinAsync(beforeJoin: Setup(level: 5, bank: new[] { TigerShark, Biryong }));
        await using var c = j.Client;
        await Open(c);
        long a = Uid(j, TigerShark, 3), b = Uid(j, Biryong, 3), active = Uid(j, Lorelei, 1);

        await c.SendAsync(new C2S_ArmCombinePreview { NpcId = Genova, UidA = a, UidB = b });
        Assert.Equal(Lorelei, (await c.ReceiveUntilAsync<S2C_ArmCombinePreview>()).ResultItemId);
        // 활성(데리고 다니는) 요괴병기는 재료가 될 수 없음 → 미리보기 0, 합성 −7
        await c.SendAsync(new C2S_ArmCombinePreview { NpcId = Genova, UidA = a, UidB = active });
        Assert.Equal(0, (await c.ReceiveUntilAsync<S2C_ArmCombinePreview>()).ResultItemId);
        await c.SendAsync(new C2S_ArmCombine { NpcId = Genova, UidA = a, UidB = active });
        Assert.Equal(ArmCode.Equipped, (await Result(c, ArmAction.Combine)).Code);

        await c.SendAsync(new C2S_ArmCombine { NpcId = Genova, UidA = a, UidB = b });
        Assert.Equal(ArmCode.Level, (await Result(c, ArmAction.Combine)).Code);
        Assert.Equal(2, await Db<int>("SELECT COUNT(*) FROM character_item WHERE char_id = @ch AND container = 3", new { ch = j.CharId }));
    }

    [DbFact]
    public async Task Combine_consumes_both_and_result_takes_first_slot()
    {
        var j = await _f.JoinAsync(beforeJoin: Setup(level: 6, bank: new[] { TigerShark, Biryong }));
        await using var c = j.Client;
        await Open(c);
        long a = Uid(j, TigerShark, 3), b = Uid(j, Biryong, 3);
        await c.SendAsync(new C2S_ArmCombine { NpcId = Genova, UidA = a, UidB = b });
        var d = await c.ReceiveUntilAsync<S2C_InventoryDelta>(x => x.Reason == InventoryReason.Use);
        Assert.Equal(new[] { a, b }, d.Removed.OrderBy(x => x).ToArray());
        var made = d.Changed.Single();
        Assert.Equal((Lorelei, 3, 0), (made.ItemId, made.Container, made.Slot));
        Assert.Equal((ArmCode.Ok, Lorelei), (await Result(c, ArmAction.Combine)) is var r ? (r.Code, r.WeaponItemId) : default);
        Assert.Equal(3, await Db<int>("SELECT COUNT(*) FROM item_log WHERE char_id = @ch AND reason = 12", new { ch = j.CharId }));
    }

    [DbFact]
    public async Task Release_only_from_bank_and_gives_souls()
    {
        var j = await _f.JoinAsync(beforeJoin: Setup(bank: new[] { Biryu }));
        await using var c = j.Client;
        await Open(c);
        long biryu = Uid(j, Biryu, 3), active = Uid(j, Lorelei, 1);

        // 창고에 있는 요괴병기만 (s_00478)
        await c.SendAsync(new C2S_ArmRelease { NpcId = Genova, ItemUid = active });
        Assert.Equal(ArmCode.NotInBank, (await Result(c, ArmAction.Release)).Code);
        // 비류 생성 재료의 요혼 = 1% ×3 → 보상 1% ×3 (추정 규칙)
        await c.SendAsync(new C2S_ArmRelease { NpcId = Genova, ItemUid = biryu });
        var d = await c.ReceiveUntilAsync<S2C_InventoryDelta>(x => x.Reason == InventoryReason.Use);
        Assert.Contains(biryu, d.Removed);
        Assert.Contains(d.Changed, x => x.ItemId == Soul1 && x.Count == 3 && x.Container == 0);
        var r = await Result(c, ArmAction.Release);
        Assert.Equal((ArmCode.Ok, 0, 0, 3), (r.Code, r.Soul100, r.Soul10, r.Soul1));
        // 이제 요괴병기가 하나뿐 (s_00479) — 활성 칸 하나만 남음 → 창고에 없으니 NotInBank 이전에 OnlyOne 확인은 창고 것으로
        Assert.Equal(0, await Db<int>("SELECT COUNT(*) FROM character_item WHERE char_id = @ch AND container = 3", new { ch = j.CharId }));
    }

    [DbFact]
    public async Task Release_refused_when_only_one_arm()
    {
        var j = await _f.JoinAsync(beforeJoin: async ch =>
        {
            await Setup(bank: new[] { Biryu })(ch);
            await using var c2 = new MySqlConnection(GameServerFixture.TestDb);
            await c2.ExecuteAsync("DELETE FROM character_item WHERE char_id = @ch AND container = 1", new { ch });
        });
        await using var c = j.Client;
        await Open(c);
        await c.SendAsync(new C2S_ArmRelease { NpcId = Genova, ItemUid = Uid(j, Biryu, 3) });
        Assert.Equal(ArmCode.OnlyOne, (await Result(c, ArmAction.Release)).Code);
    }

    [DbFact]
    public async Task Bank_expand_costs_original_gold_up_to_five()
    {
        var j = await _f.JoinAsync(beforeJoin: Setup(gold: 121500));
        await using var c = j.Client;
        foreach (var (slots, cost) in new[] { (3, 1500L), (4, 20000L), (5, 100000L) })
        {
            await c.SendAsync(new C2S_ArmBankExpand { NpcId = Genova });
            var g = await c.ReceiveUntilAsync<S2C_GoldDelta>();
            Assert.Equal(-cost, g.Delta);
            var r = await Result(c, ArmAction.Expand);
            Assert.Equal((ArmCode.Expanded, slots), (r.Code, r.BankSlots));
        }
        Assert.Equal(0L, await Db<long>("SELECT gold FROM `character` WHERE char_id = @ch", new { ch = j.CharId }));
        Assert.Equal(5, await Db<int>("SELECT arm_bank_slots FROM `character` WHERE char_id = @ch", new { ch = j.CharId }));
        // 5칸이면 더 못 늘림 (−2 s_01557)
        await c.SendAsync(new C2S_ArmBankExpand { NpcId = Genova });
        Assert.Equal(ArmCode.MaxSlots, (await Result(c, ArmAction.Expand)).Code);
    }

    [DbFact]
    public async Task Bank_expand_needs_gold_and_npc()
    {
        var far = await _f.JoinAsync(beforeJoin: Setup(gold: 100000, near: false));
        await using (var c = far.Client)
        {
            await c.SendAsync(new C2S_ArmBankExpand { NpcId = Genova });
            Assert.Equal(ArmCode.TooFar, (await Result(c, ArmAction.Expand)).Code);
        }
        var poor = await _f.JoinAsync(beforeJoin: Setup(gold: 1499));
        await using var c2 = poor.Client;
        await c2.SendAsync(new C2S_ArmBankExpand { NpcId = Genova });
        Assert.Equal(ArmCode.NoGold, (await Result(c2, ArmAction.Expand)).Code);   // −1 "돈이 모자랍니다."
        Assert.Equal(2, await Db<int>("SELECT arm_bank_slots FROM `character` WHERE char_id = @ch", new { ch = poor.CharId }));
    }

    [DbFact]
    public async Task Rename_checks_original_name_rules()
    {
        var j = await _f.JoinAsync(beforeJoin: Setup(bank: new[] { Biryu }));
        await using var c = j.Client;
        await Open(c);
        long biryu = Uid(j, Biryu, 3);
        foreach (var bad in new[] { "", "a", "두 글자", "여덟글자이름이요", "이름!" })
        {
            await c.SendAsync(new C2S_ArmRename { NpcId = Genova, ItemUid = biryu, Name = bad });
            Assert.Equal(ArmCode.BadName, (await Result(c, ArmAction.Rename)).Code);
        }
        await c.SendAsync(new C2S_ArmRename { NpcId = Genova, ItemUid = biryu, Name = "번개돌이7" });
        var d = await c.ReceiveUntilAsync<S2C_InventoryDelta>(x => x.Changed.Any(i => i.ItemUid == biryu));
        Assert.Equal("번개돌이7", d.Changed.Single().ArmName);
        Assert.Equal(ArmCode.Ok, (await Result(c, ArmAction.Rename)).Code);
        Assert.Equal("번개돌이7", await Db<string>("SELECT arm_name FROM character_item WHERE item_uid = @u", new { u = biryu }));
    }
}
