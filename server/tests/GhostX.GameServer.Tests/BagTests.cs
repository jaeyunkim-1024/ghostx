using Dapper;
using GhostX.GameServer.World;
using GhostX.Shared.Net;
using MySqlConnector;

namespace GhostX.GameServer.Tests;

/// <summary>
/// 가방 창 끌어 옮기기 · 개수 나누기 · 합치기 · 바꾸기 (원작 0x2397 · 도움말 s_01475 — 01.Rebuild/03.원작_동작_분석/31-가방_창.md §4)
/// </summary>
[Collection("game")]
public class BagTests
{
    readonly GameServerFixture _f;
    public BagTests(GameServerFixture f) => _f = f;

    const int Hp = 2001, Mp = 2002;

    static async Task<T> Db<T>(string sql, object args)
    {
        await using var c = new MySqlConnection(GameServerFixture.TestDb);
        return (await c.ExecuteScalarAsync<T>(sql, args))!;
    }

    static Func<long, Task> Items(params (int Item, short Slot, int Count)[] items) => async ch =>
    {
        await using var c = new MySqlConnection(GameServerFixture.TestDb);
        await c.ExecuteAsync("DELETE FROM character_item WHERE char_id = @ch AND container = 0", new { ch });   // 시작 지급품 치우고 칸을 정해 둠
        foreach (var (item, slot, count) in items)
            await c.ExecuteAsync("INSERT INTO character_item (char_id, item_id, container, slot, count) VALUES (@ch, @item, 0, @slot, @count)", new { ch, item, slot, count });
    };

    static Task<long> UidAt(long ch, short slot) => Db<long>("SELECT COALESCE(MAX(item_uid), 0) FROM character_item WHERE char_id = @ch AND container = 0 AND slot = @slot", new { ch, slot });
    static Task<int> CountAt(long ch, short slot) => Db<int>("SELECT COALESCE(SUM(count), 0) FROM character_item WHERE char_id = @ch AND container = 0 AND slot = @slot", new { ch, slot });
    static Task<int> ItemAt(long ch, short slot) => Db<int>("SELECT COALESCE(MAX(item_id), 0) FROM character_item WHERE char_id = @ch AND container = 0 AND slot = @slot", new { ch, slot });

    [DbFact]
    public async Task Drag_moves_splits_merges_and_swaps_bag_slots()
    {
        var j = await _f.JoinAsync(beforeJoin: Items((Hp, 0, 10), (Mp, 1, 3)));
        await using var c = j.Client;
        long hp = await UidAt(j.CharId, 0), mp = await UidAt(j.CharId, 1);

        // 1) 빈 칸으로 묶음째 옮기기: 0 → 20
        await c.SendAsync(new C2S_BagMove { ItemUid = hp, ToSlot = 20 });
        var d = await c.ReceiveUntilAsync<S2C_InventoryDelta>(x => x.Reason == InventoryReason.Move);
        Assert.Contains(d.Changed, x => x.ItemUid == hp && x.Slot == 20 && x.Count == 10);
        Assert.Equal(10, await CountAt(j.CharId, 20));
        Assert.Equal(0, await CountAt(j.CharId, 0));

        // 2) 개수 나누기 (Ctrl + 끌기): 20 의 4개 → 빈 칸 21 (새 줄)
        await c.SendAsync(new C2S_BagMove { ItemUid = hp, ToSlot = 21, Count = 4 });
        d = await c.ReceiveUntilAsync<S2C_InventoryDelta>(x => x.Reason == InventoryReason.Move);
        Assert.Contains(d.Changed, x => x.ItemUid == hp && x.Slot == 20 && x.Count == 6);
        Assert.Contains(d.Changed, x => x.ItemUid != hp && x.ItemId == Hp && x.Slot == 21 && x.Count == 4);
        Assert.Equal((6, 4), (await CountAt(j.CharId, 20), await CountAt(j.CharId, 21)));
        long split = await UidAt(j.CharId, 21);

        // 3) 나누기는 빈 칸에만 (원작 s_02061)
        await c.SendAsync(new C2S_BagMove { ItemUid = hp, ToSlot = 1, Count = 2 });
        Assert.Equal(GameWorld.BagSplitNeedsEmptyText, (await c.ReceiveUntilAsync<S2C_ItemResult>()).Message);

        // 4) 같은 묶음 위에 놓기 = 합치기: 21(4) → 20(6) = 10, 21 은 지워짐
        await c.SendAsync(new C2S_BagMove { ItemUid = split, ToSlot = 20 });
        d = await c.ReceiveUntilAsync<S2C_InventoryDelta>(x => x.Reason == InventoryReason.Move);
        Assert.Contains(split, d.Removed);
        Assert.Contains(d.Changed, x => x.ItemUid == hp && x.Count == 10);
        Assert.Equal((10, 0), (await CountAt(j.CharId, 20), await CountAt(j.CharId, 21)));

        // 5) 다른 아이템 위에 놓기 = 서로 바꿈: 20(체력) ↔ 1(마력)
        await c.SendAsync(new C2S_BagMove { ItemUid = hp, ToSlot = 1 });
        d = await c.ReceiveUntilAsync<S2C_InventoryDelta>(x => x.Reason == InventoryReason.Move);
        Assert.Contains(d.Changed, x => x.ItemUid == hp && x.Slot == 1);
        Assert.Contains(d.Changed, x => x.ItemUid == mp && x.Slot == 20);
        Assert.Equal((Hp, Mp), (await ItemAt(j.CharId, 1), await ItemAt(j.CharId, 20)));

        // 6) 탭 Ⅲ 칸(89, 가방 90칸 = 한 쪽 30 × 3 — 2026-11-28 결정)으로 옮김 · 가방 밖 칸 번호(90)는 거절
        await c.SendAsync(new C2S_BagMove { ItemUid = hp, ToSlot = 89 });
        d = await c.ReceiveUntilAsync<S2C_InventoryDelta>(x => x.Reason == InventoryReason.Move);
        Assert.Contains(d.Changed, x => x.ItemUid == hp && x.Slot == 89);
        await c.SendAsync(new C2S_BagMove { ItemUid = hp, ToSlot = (short)GhostX.Shared.Rules.BagPlanner.BagSlots });
        Assert.Equal(ItemResultCode.BadRequest, (await c.ReceiveUntilAsync<S2C_ItemResult>()).Code);
    }
}
