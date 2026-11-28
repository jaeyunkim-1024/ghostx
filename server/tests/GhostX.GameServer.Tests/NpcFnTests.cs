using Dapper;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;

namespace GhostX.GameServer.Tests;

/// <summary>
/// NPC 기능 — 교환 · 소마 결합/분리 · 증폭옥 생성 · 아이템 강화(리매) · 치유 · 창고 (01.Rebuild/03.원작_동작_분석/25-NPC_기능.md).
/// 121 화이트오로라 기지: X-1(18) (−17, −15) · 랲어랲어(13) (−75, −15) · 트위너(12) (−46.25, −59.38) / 120 쇼핑타운: 히파히파(14) (−115.73, −11.24).
/// 아이템 표에 아직 없는 원작 재료(아이템 변환기 대기)는 테스트에서만 서버 GameData 에 테스트용 정의를 넣음.
/// </summary>
[Collection("game")]
public class NpcFnTests
{
    readonly GameServerFixture _f;
    public NpcFnTests(GameServerFixture f) => _f = f;

    GameData Data => _f.Host.Services.GetRequiredService<GameData>();

    void EnsureItem(int id, int stack)
    {
        if (!Data.Items.ContainsKey(id)) Data.Items[id] = new ItemDef { Id = id, Name = $"테스트 {id}", Type = ItemType.Material, Stack = stack };
    }

    static Func<long, Task> At(int map, float x, float z, long gold = 0, int level = 1, params (int Item, short Slot, int Count)[] items) => async ch =>
    {
        await using var c = new MySqlConnection(GameServerFixture.TestDb);
        await c.ExecuteAsync("UPDATE `character` SET map_id = @map, pos_x = @x, pos_z = @z, gold = @gold, level = @level WHERE char_id = @ch", new { ch, map, x, z, gold, level });
        foreach (var (item, slot, count) in items)
            await c.ExecuteAsync("INSERT INTO character_item (char_id, item_id, container, slot, count) VALUES (@ch, @item, 0, @slot, @count)", new { ch, item, slot, count });
    };

    static async Task<T> Db<T>(string sql, object args)
    {
        await using var c = new MySqlConnection(GameServerFixture.TestDb);
        return (await c.ExecuteScalarAsync<T>(sql, args))!;
    }

    static Task<long> Uid(long ch, int item) => Db<long>("SELECT item_uid FROM character_item WHERE char_id = @ch AND item_id = @item ORDER BY item_uid LIMIT 1", new { ch, item });
    static Task<int> Count(long ch, int item) => Db<int>("SELECT COALESCE(SUM(count), 0) FROM character_item WHERE char_id = @ch AND item_id = @item AND container = 0", new { ch, item });

    const int X1 = 18, Rapper = 13, Tweener = 12, Heepah = 14;
    const int RedStone = 220000001, Burger = 100010003, Jacket = 20013001, SomaJin1 = 190000001, SomaJin4 = 190000004, SomaIn1 = 200000001, Ring = 60010006;

    [DbFact]
    public async Task Exchange_takes_materials_gives_reward_and_checks_level_items_distance()
    {
        // 원작 교환 key 1: X-1 Lv8~11 붉은 천연석 1 → 햄버거 1
        var j = await _f.JoinAsync(beforeJoin: At(121, -17f, -13f, level: 8, items: (RedStone, 1, 1)));
        await using var c = j.Client;
        await c.SendAsync(new C2S_NpcExchange { NpcId = X1, Key = 1 });
        var d = await c.ReceiveUntilAsync<S2C_InventoryDelta>(x => x.Reason == InventoryReason.NpcFn);
        Assert.Contains(d.Changed, x => x.ItemId == Burger && x.Count == 1);
        Assert.Equal(NpcFnCode.Ok, (await c.ReceiveUntilAsync<S2C_NpcExchangeResult>()).Code);
        Assert.Equal(0, await Count(j.CharId, RedStone));
        Assert.Equal(1, await Count(j.CharId, Burger));
        Assert.Equal(2, await Db<int>("SELECT COUNT(*) FROM item_log WHERE char_id = @ch AND reason = 60 AND ref = 1", new { ch = j.CharId }));

        // 재료가 없으면 원작 −2, 레벨 밖(key 2 는 Lv9~11) · 다른 NPC 번호 · 없는 key
        await c.SendAsync(new C2S_NpcExchange { NpcId = X1, Key = 1 });
        Assert.Equal(S2C_NpcExchangeResult.NoItem, (await c.ReceiveUntilAsync<S2C_NpcExchangeResult>()).Code);
        await c.SendAsync(new C2S_NpcExchange { NpcId = X1, Key = 2 });
        Assert.Equal(NpcFnCode.Level, (await c.ReceiveUntilAsync<S2C_NpcExchangeResult>()).Code);
        await c.SendAsync(new C2S_NpcExchange { NpcId = Rapper, Key = 1 });
        Assert.Equal(NpcFnCode.NoFunction, (await c.ReceiveUntilAsync<S2C_NpcExchangeResult>()).Code);
        await c.SendAsync(new C2S_NpcExchange { NpcId = X1, Key = 99999 });
        Assert.Equal(NpcFnCode.NoFunction, (await c.ReceiveUntilAsync<S2C_NpcExchangeResult>()).Code);

        // 멀리서 (같은 맵 30 m)
        var k = await _f.JoinAsync(beforeJoin: At(121, -47f, -10f, level: 8, items: (RedStone, 1, 1)));
        await using var c2 = k.Client;
        await c2.SendAsync(new C2S_NpcExchange { NpcId = X1, Key = 1 });
        Assert.Equal(NpcFnCode.TooFar, (await c2.ReceiveUntilAsync<S2C_NpcExchangeResult>()).Code);
    }

    [DbFact]
    public async Task Soma_attach_from_bag_then_detach_at_x1_costs_quarter_price()
    {
        var j = await _f.JoinAsync(beforeJoin: At(121, -17f, -13f, gold: 100, level: 1, items: new[] { (Jacket, (short)1, 1), (SomaJin1, (short)2, 1), (SomaIn1, (short)3, 1), (SomaJin4, (short)4, 1) }));
        await using var c = j.Client;
        long jacket = await Uid(j.CharId, Jacket);

        // 소마의 인 → 상의 = 안 붙음 · Lv4 소마 → Lv1 캐릭터 = 원작 −13
        await c.SendAsync(new C2S_SomaAttach { SomaUid = await Uid(j.CharId, SomaIn1), ClothUid = jacket });
        Assert.Equal(NpcFnCode.BadRequest, (await c.ReceiveUntilAsync<S2C_SomaResult>()).Code);
        await c.SendAsync(new C2S_SomaAttach { SomaUid = await Uid(j.CharId, SomaJin4), ClothUid = jacket });
        Assert.Equal(S2C_SomaResult.LevelHigh, (await c.ReceiveUntilAsync<S2C_SomaResult>()).Code);

        // 소마의 진 Lv1 → 상의
        await c.SendAsync(new C2S_SomaAttach { SomaUid = await Uid(j.CharId, SomaJin1), ClothUid = jacket });
        var a = await c.ReceiveUntilAsync<S2C_SomaResult>();
        Assert.Equal((NpcFnCode.Ok, false, SomaJin1), (a.Code, a.Detach, a.SomaItemId));
        Assert.Equal(0, await Count(j.CharId, SomaJin1));
        Assert.Equal(SomaJin1, await Db<int>("SELECT soma_item_id FROM character_item_soma WHERE item_uid = @jacket", new { jacket }));

        // 분리 창 문의: 비용 = 소마 값 84 ÷ 4 = 21원
        await c.SendAsync(new C2S_SomaQuery { NpcId = X1, ItemUid = jacket });
        var q = await c.ReceiveUntilAsync<S2C_SomaInfo>();
        Assert.Equal((SomaJin1, 21L), (q.SomaItemId, q.Cost));

        // [소마분리] (X-1 선택지 1) → 소마가 가방으로, 21원
        await c.SendAsync(new C2S_SomaDetach { NpcId = X1, Code = 1, ItemUid = jacket });
        var r = await c.ReceiveUntilAsync<S2C_SomaResult>(x => x.Detach);
        Assert.Equal((NpcFnCode.Ok, 79L), (r.Code, r.Gold));
        Assert.Equal(1, await Count(j.CharId, SomaJin1));
        Assert.Equal(79L, await Db<long>("SELECT gold FROM `character` WHERE char_id = @ch", new { ch = j.CharId }));
        Assert.Equal(0, await Db<int>("SELECT COUNT(*) FROM character_item_soma WHERE item_uid = @jacket", new { jacket }));
        Assert.Equal(1, await Db<int>("SELECT COUNT(*) FROM item_log WHERE char_id = @ch AND reason = 62", new { ch = j.CharId }));

        // 소마 없는 옷 분리 · 다른 NPC(랲어랲어엔 [소마분리] 없음 — 너무 멂도 같이)
        await c.SendAsync(new C2S_SomaDetach { NpcId = X1, Code = 1, ItemUid = jacket });
        Assert.Equal(NpcFnCode.BadRequest, (await c.ReceiveUntilAsync<S2C_SomaResult>(x => x.Detach)).Code);
        await c.SendAsync(new C2S_SomaDetach { NpcId = Rapper, Code = 1, ItemUid = jacket });
        Assert.Equal(NpcFnCode.TooFar, (await c.ReceiveUntilAsync<S2C_SomaResult>(x => x.Detach)).Code);
    }

    [DbFact]
    public async Task Jewel_make_uses_recipe_materials_and_catalyst_floor_grade()
    {
        // 원작 list_jewel 180004011 물공옥(Lv20~24): 170022016 ×5 · 170012025 ×5 · 순도 1% 요혼 ×50. 트위너 [증폭옥생성] Lv20~
        var recipe = Data.JewelRecipes[180004011];
        foreach (var (item, _) in recipe.Req) EnsureItem(item, 99);
        EnsureItem(250000101, 250);
        for (int g = 1; g <= 5; g++) EnsureItem(180004010 + g, 1);
        var j = await _f.JoinAsync(beforeJoin: At(121, -46.25f, -57.5f, level: 20,
            items: new[] { (170022016, (short)1, 10), (170012025, (short)2, 10), (130000001, (short)3, 100), (250000101, (short)4, 1) }));
        await using var c = j.Client;
        // 등급 = data/tuning.csv jewel.grade_pct 굴림 (2026-11-28 PROPOSE 추천안 — 원작 숫자 없음), 비용 0원, 실패 없음
        await c.SendAsync(new C2S_JewelMake { NpcId = Tweener, Code = 1, JewelId = 180004011 });
        var r = await c.ReceiveUntilAsync<S2C_JewelResult>();
        Assert.Equal(NpcFnCode.Ok, r.Code);
        Assert.InRange(r.ResultItemId, 180004011, 180004015);   // 촉매 없음 = 하급 ~ 최상급
        Assert.Equal((5, 5, 50), (await Count(j.CharId, 170022016), await Count(j.CharId, 170012025), await Count(j.CharId, 130000001)));
        Assert.Equal(1, await Count(j.CharId, r.ResultItemId));

        await c.SendAsync(new C2S_JewelMake { NpcId = Tweener, Code = 1, JewelId = 180004011, CatalystItemId = 250000101 });
        var r2 = await c.ReceiveUntilAsync<S2C_JewelResult>();
        Assert.Equal(NpcFnCode.Ok, r2.Code);
        Assert.InRange(r2.ResultItemId, 180004012, 180004015);   // 증폭옥 촉매 = 중급 이상 (원작 설명)
        Assert.Equal(0, await Count(j.CharId, 250000101));
        Assert.Equal(r2.ResultItemId == r.ResultItemId ? 2 : 1, await Count(j.CharId, r2.ResultItemId));
        Assert.Equal(0L, await Db<long>("SELECT gold FROM `character` WHERE char_id = @ch", new { ch = j.CharId }));

        // 재료가 떨어짐 → −2 · 촉매 아닌 아이템 · Lv19 이하는 선택지가 안 보임
        await c.SendAsync(new C2S_JewelMake { NpcId = Tweener, Code = 1, JewelId = 180004011 });
        Assert.Equal(S2C_NpcExchangeResult.NoItem, (await c.ReceiveUntilAsync<S2C_JewelResult>()).Code);
        await c.SendAsync(new C2S_JewelMake { NpcId = Tweener, Code = 1, JewelId = 180004011, CatalystItemId = Burger });
        Assert.Equal(NpcFnCode.BadRequest, (await c.ReceiveUntilAsync<S2C_JewelResult>()).Code);
        var k = await _f.JoinAsync(beforeJoin: At(121, -46.25f, -57.5f, level: 19));
        await using var c2 = k.Client;
        await c2.SendAsync(new C2S_JewelMake { NpcId = Tweener, Code = 1, JewelId = 180004011 });
        Assert.Equal(NpcFnCode.NoFunction, (await c2.ReceiveUntilAsync<S2C_JewelResult>()).Code);
    }

    [DbFact]
    public async Task Enchant_extracts_option_into_rimae_then_enhance_rolls_tuning_rate()
    {
        var j = await _f.JoinAsync(beforeJoin: At(121, -75f, -13f, gold: 1000, level: 8, items: new[] { (Ring, (short)1, 1), (NpcFnRules.Rimae, (short)2, 1) }));
        await using var c = j.Client;
        long ring = await Uid(j.CharId, Ring), rimae = await Uid(j.CharId, NpcFnRules.Rimae);
        await using (var db = new MySqlConnection(GameServerFixture.TestDb))
            await db.ExecuteAsync("INSERT INTO character_item_option (item_uid, char_id, grade, opt1_type, opt1_value, opt2_type, opt2_value) VALUES (@ring, @ch, 2, 9, 20, 9, 5)", new { ring, ch = j.CharId });

        await c.SendAsync(new C2S_ItemOptionQuery { ItemUid = ring });
        var o = await c.ReceiveUntilAsync<S2C_ItemOptions>();
        Assert.Equal((2, 9, 20), ((int)o.Grade, (int)o.Lines[0].Type, (int)o.Lines[0].Value));

        // 추출 (모드 0, 줄 1): 비용 = round(2·6² + 16·2^(6/9)) = 97원 (여행자의 반지 레벨 6)
        long cost = NpcFnRules.EnchantCost(6);
        Assert.Equal(97L, cost);
        await c.SendAsync(new C2S_Enchant { NpcId = Rapper, Code = 1, Mode = 0, ItemUid = ring, RimaeUid = rimae, Line = 0 });
        var r = await c.ReceiveUntilAsync<S2C_EnchantResult>();
        Assert.Equal((NpcFnCode.Ok, 1000L - cost), (r.Code, r.Gold));
        Assert.Equal(20, await Db<int>("SELECT opt1_value FROM character_item_option WHERE item_uid = @rimae", new { rimae }));
        Assert.Equal(0, await Db<int>("SELECT opt1_type FROM character_item_option WHERE item_uid = @ring", new { ring }));

        // 같은 리매로 다시 추출 = 쓴 리매 (원작 s_00259) · 빈 줄 추출 = −29
        await c.SendAsync(new C2S_Enchant { NpcId = Rapper, Code = 1, Mode = 0, ItemUid = ring, RimaeUid = rimae, Line = 1 });
        Assert.Equal(S2C_EnchantResult.BadType, (await c.ReceiveUntilAsync<S2C_EnchantResult>()).Code);

        // 강화 (모드 1, 같은 종류 9 줄 2 = +5) — data/tuning.csv 추천안 (2026-11-28 PROPOSE): 1번째 시도 90%, 성공 + 리매 20 × 50% = +10 → 15 / 실패 − 20 × 25% = −5 → 0 (원작 1 s_02077)
        await c.SendAsync(new C2S_Enchant { NpcId = Rapper, Code = 1, Mode = 1, ItemUid = ring, RimaeUid = rimae, Line = 1 });
        r = await c.ReceiveUntilAsync<S2C_EnchantResult>();
        Assert.Contains(r.Code, new[] { NpcFnCode.Ok, S2C_EnchantResult.Fail });
        Assert.Equal(1000L - 2 * cost, r.Gold);   // 성공 · 실패 모두 비용
        Assert.Equal(r.Code == NpcFnCode.Ok ? 15 : 0, await Db<int>("SELECT opt2_value FROM character_item_option WHERE item_uid = @ring", new { ring }));
        Assert.Equal(1, await Db<int>("SELECT enchant_used FROM character_item_option WHERE item_uid = @ring", new { ring }));
        Assert.Equal(0, await Count(j.CharId, NpcFnRules.Rimae));   // 리매 소모 (성공 · 실패 모두)
        Assert.Equal(0, await Db<int>("SELECT COUNT(*) FROM character_item_option WHERE item_uid = @rimae", new { rimae }));
        // 강화 대상이 아닌 아이템(없어진 리매) · 줄 번호 3
        await c.SendAsync(new C2S_Enchant { NpcId = Rapper, Code = 1, Mode = 0, ItemUid = rimae, RimaeUid = rimae, Line = 0 });
        Assert.Equal(S2C_EnchantResult.BadType, (await c.ReceiveUntilAsync<S2C_EnchantResult>()).Code);
        await c.SendAsync(new C2S_Enchant { NpcId = Rapper, Code = 1, Mode = 0, ItemUid = ring, RimaeUid = rimae, Line = 3 });
        Assert.Equal(S2C_EnchantResult.BadLine, (await c.ReceiveUntilAsync<S2C_EnchantResult>()).Code);
        Assert.Equal(1000L - 2 * cost, await Db<long>("SELECT gold FROM `character` WHERE char_id = @ch", new { ch = j.CharId }));
    }

    [DbFact]
    public async Task Heal_fills_hp_and_gp_near_heal_npc_only()
    {
        // 오버귀(9) 는 아직 조립 안 된 의료실 123 → 테스트에서만 121 기지 X-1 옆 자리로 옮겨 확인
        var npc = Data.Npcs[9];
        var (map, x, z) = (npc.MapId, npc.X, npc.Z);
        var j = await _f.JoinAsync(beforeJoin: async ch =>
        {
            await At(121, -30f, -13f)(ch);
            await using var c0 = new MySqlConnection(GameServerFixture.TestDb);
            await c0.ExecuteAsync("UPDATE `character` SET hp = 10, mp = 5 WHERE char_id = @ch", new { ch });
        });
        await using var c = j.Client;
        await c.SendAsync(new C2S_NpcHeal { NpcId = 9, Code = 1 });
        Assert.Equal(NpcFnCode.TooFar, (await c.ReceiveUntilAsync<S2C_NpcHealResult>()).Code);   // 다른 맵(123)
        try
        {
            npc.MapId = 121; npc.X = -30f; npc.Z = -15f;
            await c.SendAsync(new C2S_NpcHeal { NpcId = 9, Code = 1 });
            // 자연 회복 틱의 SelfStats(HP 10 → 35 등)가 먼저 올 수 있어 가득 찬 것을 기다림 (전체 실행에서 가끔 실패하던 원인)
            var s = await c.ReceiveUntilAsync<S2C_SelfStats>(x => x.Hp == x.MaxHp && x.Mp == x.MaxMp);
            Assert.Equal((s.MaxHp, s.MaxMp), (s.Hp, s.Mp));
            Assert.Equal(NpcFnCode.Ok, (await c.ReceiveUntilAsync<S2C_NpcHealResult>()).Code);
            await c.SendAsync(new C2S_NpcHeal { NpcId = 9, Code = 2 });   // [대화] 선택지 번호
            Assert.Equal(NpcFnCode.NoFunction, (await c.ReceiveUntilAsync<S2C_NpcHealResult>()).Code);
        }
        finally { npc.MapId = map; npc.X = x; npc.Z = z; }
    }

    [DbFact]
    public async Task Storage_contract_move_and_expand_at_heepah()
    {
        // 히파히파 [창고] = 선택지 1, [창고확장] = 4, [가방확장] = 5
        // 결정 N1(2026-11-28): 새 캐릭터도 처음부터 90칸 (migration 019 기본값) — 계약 없이 바로 열림
        var k = await _f.JoinAsync(beforeJoin: At(120, -113.5f, -11.2f, gold: 100000));
        await using var c2 = k.Client;
        await c2.SendAsync(new C2S_StorageOpen { NpcId = Heepah, Code = 1 });
        var info = await c2.ReceiveUntilAsync<S2C_StorageInfo>();
        Assert.Equal((NpcFnCode.Ok, (byte)90, 0), (info.Code, info.Slots, info.Items.Count));
        S2C_StorageResult r;

        // 시작 물약(가방 칸 0, ×10) → 창고 → 다시 가방
        long potion = await Uid(k.CharId, 2001);
        await c2.SendAsync(new C2S_StorageMove { NpcId = Heepah, ItemUid = potion, ToStorage = true });
        r = await c2.ReceiveUntilAsync<S2C_StorageResult>(x => x.Op == S2C_StorageResult.OpMove);
        Assert.Equal(NpcFnCode.Ok, r.Code);
        Assert.Contains(r.Changed, x => x.ItemUid == potion && x.Container == 2 && x.Slot == 0 && x.Count == 10);
        Assert.Equal(2, await Db<int>("SELECT container FROM character_item WHERE item_uid = @potion", new { potion }));
        await c2.SendAsync(new C2S_StorageMove { NpcId = Heepah, ItemUid = potion, ToStorage = false });
        r = await c2.ReceiveUntilAsync<S2C_StorageResult>(x => x.Op == S2C_StorageResult.OpMove);
        Assert.Contains(r.Changed, x => x.ItemUid == potion && x.Container == 0);

        // 창고 · 가방 모두 처음부터 최대 90칸 → 확장 = 원작 −2 (s_01992 · s_01557), 돈 그대로
        await c2.SendAsync(new C2S_NpcExpand { NpcId = Heepah, Code = 4 });
        r = await c2.ReceiveUntilAsync<S2C_StorageResult>(x => x.Op == S2C_StorageResult.OpExpand);
        Assert.Equal((S2C_StorageResult.Max, 100000L), (r.Code, r.Gold));
        await c2.SendAsync(new C2S_NpcExpand { NpcId = Heepah, Code = 5, Bag = true });
        Assert.Equal(S2C_StorageResult.Max, (await c2.ReceiveUntilAsync<S2C_StorageResult>(x => x.Op == S2C_StorageResult.OpBagExpand)).Code);
        Assert.Equal(90, await Db<int>("SELECT storage_slots FROM `character` WHERE char_id = @ch", new { ch = k.CharId }));

        // 혹시 storage_slots 0 인 캐릭터 = 원작 흐름: −3 → 150원 계약 → 즉시 90칸
        var z = await _f.JoinAsync(beforeJoin: async ch =>
        {
            await At(120, -113.5f, -11.2f, gold: 1000)(ch);
            await using var db = new MySqlConnection(GameServerFixture.TestDb);
            await db.ExecuteAsync("UPDATE `character` SET storage_slots = 0 WHERE char_id = @ch", new { ch });
        });
        await using var c3 = z.Client;
        await c3.SendAsync(new C2S_StorageOpen { NpcId = Heepah, Code = 1 });
        Assert.Equal(S2C_StorageInfo.NoContract, (await c3.ReceiveUntilAsync<S2C_StorageInfo>()).Code);
        await c3.SendAsync(new C2S_StorageContract { NpcId = Heepah, Code = 1 });
        r = await c3.ReceiveUntilAsync<S2C_StorageResult>(x => x.Op == S2C_StorageResult.OpContract);
        Assert.Equal((NpcFnCode.Ok, (byte)90, 1000L - 150), (r.Code, r.Slots, r.Gold));
    }
}
