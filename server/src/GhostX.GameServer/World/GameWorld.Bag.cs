using Dapper;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// 가방 창 끌어 옮기기 · 나누기 · 합치기 (BAG 2026-11-28). 근거 01.Rebuild/03.원작_동작_분석/31-가방_창.md §4
/// 원작: 칸을 끌어 다른 칸에 놓으면 패킷 0x2397 {보낸 칸, 개수, 받는 칸} (중국판 exe 0x712ae0 ← 0x716010 ← 가방 놓기 0x477298),
/// 같은 아이템 묶음이면 합치기(0x712900), Ctrl + 끌기 = 개수 분리 → 빈 칸에만 (도움말 s_01475). 버리기(창 밖으로 끌기)는 기존 C2S_DiscardItem.
/// 가방 내용이 바뀌는 일은 다른 아이템 처리와 같게 DB 트랜잭션 성공 뒤에만 메모리·클라에 반영.
/// </summary>
public sealed partial class GameWorld
{
    /// <summary>원작 s_02061 (빈 칸이 아닌 곳에 나누기)</summary>
    public const string BagSplitNeedsEmptyText = "빈 슬롯에만 넣을 수 있습니다.";

    /// <summary>GameWorld.OnMessage 가 부름 — 가방 창 메시지면 처리하고 true</summary>
    bool OnBagMessage(Player p, object msg)
    {
        switch (msg)
        {
            case C2S_BagMove m: OnBagMove(p, m); return true;
            case C2S_BagSort s: OnBagSort(p, s); return true;
            case C2S_JewelEquip j: OnJewelEquip(p, j); return true;       // #17 증폭옥 (GameWorld.Jewel.cs)
            case C2S_JewelUnequip u: OnJewelUnequip(p, u); return true;
        }
        return false;
    }

    /// <summary>
    /// 가방 정렬 (게시판 #54 · GitHub #15). 원작 중국판 [정리] 0x241f 처럼 가방 전체를 한 번에 재배치 — 규칙은 Shared BagSortRules(종류별 · 수량).
    /// DB = 한 트랜잭션 두 문장: 옮길 칸을 겹치지 않는 임시 음수 칸(−새 칸 −1)으로 → 부호를 되돌려 새 칸으로 (UNIQUE(char_id, container, slot) 충돌 없음).
    /// 옮긴 줄 수가 다르면(그 사이 칸이 바뀜) 예외 → 되돌림. 성공 뒤에만 메모리 · 클라(S2C_InventoryDelta Sort, 바뀐 칸만)
    /// </summary>
    void OnBagSort(Player p, C2S_BagSort m)
    {
        if (!BagSortRules.IsValidMode(m.Mode)) { ItemResult(p, ItemResultCode.BadRequest, "잘못된 정렬 방식입니다."); return; }
        if (p.InvBusy) { ItemResult(p, ItemResultCode.Busy, "잠시 후 다시 시도해 주세요."); return; }
        SortContainer(p, 0, (BagSortMode)m.Mode, (ok, changed) =>
        {
            if (!ok) { ItemResult(p, ItemResultCode.DbError, "가방을 정렬하지 못했습니다."); return; }
            if (changed.Count > 0) p.Session.Send(new S2C_InventoryDelta { Reason = InventoryReason.Sort, Changed = changed, Removed = new List<long>() });
        });
    }

    /// <summary>
    /// 한 컨테이너(0 가방 · 2 창고 — #18) 전체 정렬 공용. 규칙 BagSortRules, DB 는 위 두 문장 트랜잭션.
    /// 이미 정렬됐으면 바로 done(true, 빈 목록). 성공 뒤에만 메모리 반영 → done(true, 바뀐 칸). 실패 = Error 로그 + done(false, 빈 목록)
    /// </summary>
    void SortContainer(Player p, byte container, BagSortMode mode, Action<bool, List<ItemSlotInfo>> done)
    {
        var rows = p.Items.Values.Where(i => i.Container == container).ToList();
        var plan = BagSortRules.Plan(_data, mode, rows.Select(i => new BagSortRules.Entry { Uid = i.Uid, ItemId = i.ItemId, Slot = i.Slot, Count = i.Count, ArmLevel = i.ArmLevel }));
        if (plan.Count == 0) { done(true, new List<ItemSlotInfo>()); return; }   // 이미 정렬됨 — 아무 일 없음
        var charId = p.CharId;
        var uids = plan.Select(x => x.Uid).ToList();
        // CASE 안 값은 서버가 만든 정수(uid · 칸)뿐 — 사용자 글자 없음
        var toTemp = "UPDATE character_item SET slot = CASE item_uid "
            + string.Concat(plan.Select(x => $"WHEN {x.Uid} THEN {-(x.Slot + 1)} "))
            + "END WHERE char_id = @charId AND container = @container AND item_uid IN @uids";
        string modeName = mode == BagSortMode.Kind ? "종류별" : "수량순";
        string what = container == 0 ? "가방" : "창고";
        p.InvBusy = true;
        RunDb(p, container == 0 ? "bag_sort" : "storage_sort", async (c, tx) =>
        {
            int a = await c.ExecuteAsync(toTemp, new { charId, container, uids }, tx);
            int b = await c.ExecuteAsync("UPDATE character_item SET slot = -slot - 1 WHERE char_id = @charId AND container = @container AND item_uid IN @uids", new { charId, container, uids }, tx);
            if (a != uids.Count || b != uids.Count)
                throw new InvalidOperationException($"{what} 정렬 칸 수 불일치 (계획 {uids.Count} · 임시 {a} · 새 칸 {b})");
            return null;
        },
        (ok, _) =>
        {
            p.InvBusy = false;
            if (!ok) { _log.LogError("{What} 정렬 DB 실패 ({Mode}): 캐릭터 {Char}", what, modeName, charId); done(false, new List<ItemSlotInfo>()); return; }
            var changed = new List<ItemSlotInfo>();
            foreach (var (uid, slot) in plan)
                if (p.Items.TryGetValue(uid, out var it)) { it.Slot = (short)slot; changed.Add(it.ToInfo()); }
            _log.LogInformation("{What} 정렬 ({Mode}): 캐릭터 {Char} 칸 {N}개 옮김", what, modeName, charId, changed.Count);
            done(true, changed);
        });
    }

    void OnBagMove(Player p, C2S_BagMove m)
    {
        if (p.InvBusy) { ItemResult(p, ItemResultCode.Busy, "잠시 후 다시 시도해 주세요."); return; }
        if (!p.Items.TryGetValue(m.ItemUid, out var it) || it.Container != 0) { ItemResult(p, ItemResultCode.NotFound, "가방에 없는 아이템입니다."); return; }
        if (m.ToSlot < 0 || m.ToSlot >= BagPlanner.BagSlots || m.Count < 0) { ItemResult(p, ItemResultCode.BadRequest, "잘못된 칸입니다."); return; }
        if (m.ToSlot == it.Slot) return;   // 제자리에 놓음 — 원작도 아무 일 없음
        int n = m.Count == 0 || m.Count >= it.Count ? it.Count : m.Count;
        int stack = _data.Items.TryGetValue(it.ItemId, out var def) ? Math.Max(1, def.Stack) : 1;
        var at = p.Bag.FirstOrDefault(i => i.Slot == m.ToSlot);
        var charId = p.CharId; long uid = it.Uid; short from = it.Slot, to = m.ToSlot;

        // 받는 칸이 빔: 옮기기 (묶음 일부면 나누기 — 새 줄)
        if (at == null)
        {
            if (n == it.Count) { RunBagMove(p, "bag_move", (c, tx) => c.ExecuteAsync("UPDATE character_item SET slot = @to WHERE item_uid = @uid AND char_id = @charId", new { to, uid, charId }, tx),
                () => { it.Slot = to; return (new List<ItemSlotInfo> { it.ToInfo() }, new List<long>()); }); return; }
            if (stack <= 1) { ItemResult(p, ItemResultCode.BadRequest, "나눌 수 없는 아이템입니다."); return; }
            int left = it.Count - n; int itemId = it.ItemId;
            long newUid = 0;
            RunBagMove(p, "bag_split", async (c, tx) =>
            {
                await c.ExecuteAsync("UPDATE character_item SET count = @left WHERE item_uid = @uid AND char_id = @charId", new { left, uid, charId }, tx);
                newUid = await c.ExecuteScalarAsync<long>(
                    "INSERT INTO character_item (char_id, item_id, container, slot, count) VALUES (@charId, @itemId, 0, @to, @n); SELECT LAST_INSERT_ID();",
                    new { charId, itemId, to, n }, tx);
            },
            () =>
            {
                it.Count = left;
                var made = new InvItem { Uid = newUid, ItemId = itemId, Container = 0, Slot = to, Count = n };
                p.Items[newUid] = made;
                return (new List<ItemSlotInfo> { it.ToInfo(), made.ToInfo() }, new List<long>());
            });
            return;
        }

        // 같은 아이템 묶음: 합치기 (넘치는 만큼은 제자리)
        if (at.ItemId == it.ItemId && stack > 1 && at.Count < stack && !NoMerge(p, at) && !NoMerge(p, it))   // 강화 · 옵션 칸끼리는 안 합침 (피드백 14)
        {
            int add = Math.Min(n, stack - at.Count);
            int left = it.Count - add, total = at.Count + add; long atUid = at.Uid;
            RunBagMove(p, "bag_merge", async (c, tx) =>
            {
                await c.ExecuteAsync("UPDATE character_item SET count = @total WHERE item_uid = @atUid AND char_id = @charId", new { total, atUid, charId }, tx);
                if (left <= 0) await c.ExecuteAsync("DELETE FROM character_item WHERE item_uid = @uid AND char_id = @charId", new { uid, charId }, tx);
                else await c.ExecuteAsync("UPDATE character_item SET count = @left WHERE item_uid = @uid AND char_id = @charId", new { left, uid, charId }, tx);
            },
            () =>
            {
                at.Count = total;
                var changed = new List<ItemSlotInfo> { at.ToInfo() }; var removed = new List<long>();
                if (left <= 0) { p.Items.Remove(uid); removed.Add(uid); }
                else { it.Count = left; changed.Add(it.ToInfo()); }
                return (changed, removed);
            });
            return;
        }

        // 다른 아이템(또는 가득 찬 같은 묶음): 서로 바꿈. 나누기는 빈 칸에만 (원작 s_02061)
        if (n < it.Count) { ItemResult(p, ItemResultCode.BadRequest, BagSplitNeedsEmptyText); return; }
        long otherUid = at.Uid;
        RunBagMove(p, "bag_swap", async (c, tx) =>
        {
            // UNIQUE(char_id, container, slot) 때문에 한쪽을 잠시 빈 자리(-1)로
            await c.ExecuteAsync("UPDATE character_item SET slot = -1 WHERE item_uid = @uid AND char_id = @charId", new { uid, charId }, tx);
            await c.ExecuteAsync("UPDATE character_item SET slot = @from WHERE item_uid = @otherUid AND char_id = @charId", new { from, otherUid, charId }, tx);
            await c.ExecuteAsync("UPDATE character_item SET slot = @to WHERE item_uid = @uid AND char_id = @charId", new { to, uid, charId }, tx);
        },
        () =>
        {
            it.Slot = to; at.Slot = from;
            return (new List<ItemSlotInfo> { it.ToInfo(), at.ToInfo() }, new List<long>());
        });
    }

    /// <summary>DB 트랜잭션 → 성공하면 메모리 반영(apply) 후 S2C_InventoryDelta(Move), 실패하면 Error 로그 + 안내</summary>
    void RunBagMove(Player p, string job, Func<MySqlConnector.MySqlConnection, MySqlConnector.MySqlTransaction, Task> work, Func<(List<ItemSlotInfo> Changed, List<long> Removed)> apply,
        InventoryReason reason = InventoryReason.Move)
    {
        var charId = p.CharId;
        p.InvBusy = true;
        RunDb(p, job, async (c, tx) => { await work(c, tx); return null; },
            (ok, _) =>
            {
                p.InvBusy = false;
                if (!ok) { _log.LogError("가방 칸 옮기기 DB 실패 ({Job}): 캐릭터 {Char}", job, charId); ItemResult(p, ItemResultCode.DbError, reason == InventoryReason.Sort ? "가방을 정렬하지 못했습니다." : "아이템을 옮기지 못했습니다."); return; }
                var (changed, removed) = apply();
                p.Session.Send(new S2C_InventoryDelta { Reason = reason, Changed = changed, Removed = removed });
            });
    }
}
