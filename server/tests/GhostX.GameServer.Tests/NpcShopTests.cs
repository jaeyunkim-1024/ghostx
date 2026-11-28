using Dapper;
using GhostX.Shared.Net;
using MySqlConnector;

namespace GhostX.GameServer.Tests;

/// <summary>
/// NPC 상점 (원작 제노바 [상점]·[BP상점] — 01.Rebuild/03.원작_동작_분석/15-NPC_제노바.md).
/// 제노바 = NPC 10, 루나 연구소(맵 124) (−18.27, −19.6), 말 거는 거리 3 m (+ 서버 여유 1.5 m).
/// [상점] code 2: 요혼 1% 12원 · 10% 1,200원 · 100% 120,000원. [BP상점] code 10: 슈퍼큐브 1 = 600 BP …
/// 결과 코드 = 원작 (중국판 exe 0x5a7990): 0 · −6 가방 칸 부족 · −10 소지금 부족 · −11 BP 부족.
/// </summary>
[Collection("game")]
public class NpcShopTests
{
    readonly GameServerFixture _f;
    public NpcShopTests(GameServerFixture f) => _f = f;

    const int Genova = 10, Shop = 2, BpShop = 10, Soul1 = 130000001, Soul100 = 130010000, SuperCube1 = 122000101;
    const float NearX = -18.27f, NearZ = -18.0f;   // 걷는 칸 끝, 제노바와 1.6 m
    const float FarX = -5f, FarZ = -10f;            // 같은 맵, 약 16 m

    /// <summary>루나 연구소(124)의 (x, z) 에서 돈·BP 를 갖고 시작. fillBag = 가방 90칸을 다 채움 (칸 0 = 시작 물약, 1~89 = 요괴병기)</summary>
    static Func<long, Task> At(float x, float z, long gold, long bp = 0, bool fillBag = false) => async ch =>
    {
        await using var c = new MySqlConnection(GameServerFixture.TestDb);
        await c.ExecuteAsync("UPDATE `character` SET map_id = 124, pos_x = @x, pos_z = @z, gold = @gold, bp = @bp WHERE char_id = @ch", new { ch, x, z, gold, bp });
        if (fillBag)
            for (short s = 1; s < GhostX.Shared.Rules.BagPlanner.BagSlots; s++)
                await c.ExecuteAsync("INSERT INTO character_item (char_id, item_id, container, slot, count) VALUES (@ch, 10002, 0, @s, 1)", new { ch, s });
    };

    static async Task<T> Db<T>(string sql, object args)
    {
        await using var c = new MySqlConnection(GameServerFixture.TestDb);
        return (await c.ExecuteScalarAsync<T>(sql, args))!;
    }

    [DbFact]
    public async Task Buy_soul_with_gold_deducts_money_and_puts_item_in_bag()
    {
        var j = await _f.JoinAsync(beforeJoin: At(NearX, NearZ, gold: 1000));
        await using var c = j.Client;
        Assert.Equal(124, j.Enter.MapId);

        // 1% 요혼 50개 = 600원
        await c.SendAsync(new C2S_ShopBuy { NpcId = Genova, Code = Shop, ItemId = Soul1, Count = 50 });
        var d = await c.ReceiveUntilAsync<S2C_InventoryDelta>(x => x.Reason == InventoryReason.Buy);
        Assert.Contains(d.Changed, x => x.ItemId == Soul1 && x.Count == 50);
        var g = await c.ReceiveUntilAsync<S2C_GoldDelta>();
        Assert.Equal((-600L, 400L), (g.Delta, g.Gold));
        var r = await c.ReceiveUntilAsync<S2C_ShopResult>();
        Assert.Equal((ShopResultCode.Ok, 400L), (r.Code, r.Gold));
        Assert.Equal(400L, await Db<long>("SELECT gold FROM `character` WHERE char_id = @ch", new { ch = j.CharId }));
        Assert.Equal(50, await Db<int>("SELECT COALESCE(SUM(count),0) FROM character_item WHERE char_id = @ch AND item_id = @it", new { ch = j.CharId, it = Soul1 }));
        Assert.Equal(1, await Db<int>("SELECT COUNT(*) FROM item_log WHERE char_id = @ch AND item_id = @it AND reason = 5 AND ref = 10", new { ch = j.CharId, it = Soul1 }));

        // 같은 요혼은 같은 칸에 겹침 (50 → 60)
        await c.SendAsync(new C2S_ShopBuy { NpcId = Genova, Code = Shop, ItemId = Soul1, Count = 10 });
        d = await c.ReceiveUntilAsync<S2C_InventoryDelta>(x => x.Reason == InventoryReason.Buy);
        Assert.Contains(d.Changed, x => x.ItemId == Soul1 && x.Count == 60);
        Assert.Equal(ShopResultCode.Ok, (await c.ReceiveUntilAsync<S2C_ShopResult>()).Code);
    }

    [DbFact]
    public async Task Not_enough_gold_or_bp_is_refused_with_original_codes()
    {
        var j = await _f.JoinAsync(beforeJoin: At(NearX, NearZ, gold: 100000, bp: 500));
        await using var c = j.Client;

        // 100% 요혼 120,000원 > 100,000원 → −10 "소지금이 부족합니다."
        await c.SendAsync(new C2S_ShopBuy { NpcId = Genova, Code = Shop, ItemId = Soul100, Count = 1 });
        var r = await c.ReceiveUntilAsync<S2C_ShopResult>();
        Assert.Equal((ShopResultCode.NoGold, 100000L), (r.Code, r.Gold));

        // 슈퍼큐브 1 = 600 BP > 500 → −11 "BP가 모자랍니다."
        await c.SendAsync(new C2S_ShopBuy { NpcId = Genova, Code = BpShop, ItemId = SuperCube1, Count = 1 });
        r = await c.ReceiveUntilAsync<S2C_ShopResult>();
        Assert.Equal((ShopResultCode.NoBp, 500L), (r.Code, r.Bp));
        Assert.Equal(100000L, await Db<long>("SELECT gold FROM `character` WHERE char_id = @ch", new { ch = j.CharId }));
        Assert.Equal(0, await Db<int>("SELECT COUNT(*) FROM character_item WHERE char_id = @ch AND item_id IN (@a, @b)", new { ch = j.CharId, a = Soul100, b = SuperCube1 }));
    }

    [DbFact]
    public async Task Buy_with_bp_from_bp_shop()
    {
        var j = await _f.JoinAsync(beforeJoin: At(NearX, NearZ, gold: 0, bp: 700));
        await using var c = j.Client;
        await c.SendAsync(new C2S_ShopBuy { NpcId = Genova, Code = BpShop, ItemId = SuperCube1, Count = 1 });
        var d = await c.ReceiveUntilAsync<S2C_InventoryDelta>(x => x.Reason == InventoryReason.Buy);
        Assert.Contains(d.Changed, x => x.ItemId == SuperCube1 && x.Count == 1);
        var b = await c.ReceiveUntilAsync<S2C_BpDelta>();
        Assert.Equal((-600L, 100L), (b.Delta, b.Bp));
        Assert.Equal(ShopResultCode.Ok, (await c.ReceiveUntilAsync<S2C_ShopResult>()).Code);
        Assert.Equal(100L, await Db<long>("SELECT bp FROM `character` WHERE char_id = @ch", new { ch = j.CharId }));
    }

    [DbFact]
    public async Task Full_bag_is_refused_and_money_kept()
    {
        var j = await _f.JoinAsync(beforeJoin: At(NearX, NearZ, gold: 1000, fillBag: true));
        await using var c = j.Client;
        await c.SendAsync(new C2S_ShopBuy { NpcId = Genova, Code = Shop, ItemId = Soul1, Count = 1 });
        var r = await c.ReceiveUntilAsync<S2C_ShopResult>();
        Assert.Equal((ShopResultCode.BagFull, 1000L), (r.Code, r.Gold));   // 원작 −6 "빈 슬롯에만 넣을 수 있습니다."
        Assert.Equal(1000L, await Db<long>("SELECT gold FROM `character` WHERE char_id = @ch", new { ch = j.CharId }));
    }

    [DbFact]
    public async Task Item_not_sold_wrong_code_or_bad_count_is_refused()
    {
        var j = await _f.JoinAsync(beforeJoin: At(NearX, NearZ, gold: 1000000, bp: 100000));
        await using var c = j.Client;

        // 제노바가 안 파는 물약
        await c.SendAsync(new C2S_ShopBuy { NpcId = Genova, Code = Shop, ItemId = 2001, Count = 1 });
        Assert.Equal(ShopResultCode.NotSold, (await c.ReceiveUntilAsync<S2C_ShopResult>()).Code);
        // 요혼을 BP상점 번호로 (BP상점엔 요혼 없음) · 대화 선택지 번호(4) 로
        await c.SendAsync(new C2S_ShopBuy { NpcId = Genova, Code = BpShop, ItemId = Soul1, Count = 1 });
        Assert.Equal(ShopResultCode.NotSold, (await c.ReceiveUntilAsync<S2C_ShopResult>()).Code);
        await c.SendAsync(new C2S_ShopBuy { NpcId = Genova, Code = 4, ItemId = Soul1, Count = 1 });
        Assert.Equal(ShopResultCode.NotSold, (await c.ReceiveUntilAsync<S2C_ShopResult>()).Code);
        // 없는 NPC
        await c.SendAsync(new C2S_ShopBuy { NpcId = 9999, Code = Shop, ItemId = Soul1, Count = 1 });
        Assert.Equal(ShopResultCode.NotSold, (await c.ReceiveUntilAsync<S2C_ShopResult>()).Code);
        // 개수: 0 · 묶음(100) 초과 · 큐브(묶음 1) 2개
        await c.SendAsync(new C2S_ShopBuy { NpcId = Genova, Code = Shop, ItemId = Soul1, Count = 0 });
        Assert.Equal(ShopResultCode.BadCount, (await c.ReceiveUntilAsync<S2C_ShopResult>()).Code);
        await c.SendAsync(new C2S_ShopBuy { NpcId = Genova, Code = Shop, ItemId = Soul1, Count = 101 });
        Assert.Equal(ShopResultCode.BadCount, (await c.ReceiveUntilAsync<S2C_ShopResult>()).Code);
        await c.SendAsync(new C2S_ShopBuy { NpcId = Genova, Code = BpShop, ItemId = SuperCube1, Count = 2 });
        Assert.Equal(ShopResultCode.BadCount, (await c.ReceiveUntilAsync<S2C_ShopResult>()).Code);
        Assert.Equal(1000000L, await Db<long>("SELECT gold FROM `character` WHERE char_id = @ch", new { ch = j.CharId }));
    }

    [DbFact]
    public async Task Far_from_npc_or_other_map_is_refused()
    {
        // 같은 맵 16 m
        var j = await _f.JoinAsync(beforeJoin: At(FarX, FarZ, gold: 1000));
        await using (var c = j.Client)
        {
            await c.SendAsync(new C2S_ShopBuy { NpcId = Genova, Code = Shop, ItemId = Soul1, Count = 1 });
            Assert.Equal(ShopResultCode.TooFar, (await c.ReceiveUntilAsync<S2C_ShopResult>()).Code);
        }
        // 다른 맵(쇼핑타운)에서 제노바 좌표에 서도 안 됨
        var k = await _f.JoinAsync(posX: GameServerFixture.SpawnX, posZ: GameServerFixture.SpawnZ);
        await using (var c = k.Client)
        {
            Assert.Equal(120, k.Enter.MapId);
            await c.SendAsync(new C2S_ShopBuy { NpcId = Genova, Code = Shop, ItemId = Soul1, Count = 1 });
            Assert.Equal(ShopResultCode.TooFar, (await c.ReceiveUntilAsync<S2C_ShopResult>()).Code);
        }
    }
}
