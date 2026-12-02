using Dapper;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// NPC [창고] · [창고확장] · [가방확장] (히파히파 14 · 꾼상 20 · X-S 32 · 앨런 45). 근거 01.Rebuild/03.원작_동작_분석/25-NPC_기능.md §창고
/// - 캐릭터 창고 = character_item container 2, 열린 칸 = character.storage_slots — 사용자 결정(2026-11-28 N1): 처음부터 90칸 (migration 019).
///   혹시 0 이면 원작 흐름대로 150원 계약(s_01988) → 즉시 90칸.
/// - 넣기·빼기 = 묶음째 (원작 0x23a1 — 개수 필드 없음), 같은 묶음에 다 들어가면 합치고 아니면 빈 칸 (원작 오른쪽 클릭 자동 자리). 창고를 연 NPC 옆에서만.
/// - 확장 없음: 창고 = 원작 −2 "더 이상 확장이 불가능 합니다."(s_01992), 가방(처음부터 90칸, N2) = 원작 −2 "더이상 확장이 불가능합니다."(s_01557)
/// </summary>
public sealed partial class GameWorld
{
    /// <summary>캐릭터 → 열린 창고 칸 (처음 열 때 DB 에서 읽음)</summary>
    readonly Dictionary<long, int> _storageSlots = new();
    /// <summary>캐릭터 → 창고를 연 NPC (넣기·빼기는 그 NPC 옆에서만)</summary>
    readonly Dictionary<long, int> _storageNpc = new();
    const int LogStorage = 65;

    IEnumerable<InvItem> Storage(Player p) => p.Items.Values.Where(i => i.Container == NpcFnRules.StorageContainer);

    void WithStorageSlots(Player p, Action<int> act)
    {
        if (_storageSlots.TryGetValue(p.CharId, out var s)) { act(s); return; }
        var charId = p.CharId;
        RunDb(p, "storage_slots", async (c, tx) => (object)await c.ExecuteScalarAsync<int>("SELECT storage_slots FROM `character` WHERE char_id = @charId", new { charId }, tx),
            (ok, result) =>
            {
                if (!ok) { _log.LogError("창고 칸 DB 읽기 실패: 캐릭터 {Char}", charId); p.Session.Send(new S2C_StorageInfo { Code = NpcFnCode.DbError }); return; }
                var v = _storageSlots.TryGetValue(charId, out var had) ? had : (int)result!;
                _storageSlots[charId] = v;
                act(v);
            });
    }

    void OnStorageOpen(Player p, C2S_StorageOpen m)
    {
        var chk = CheckNpcFn(p, m.NpcId, m.Code, "storage", out _);
        if (chk != NpcFnCode.Ok) { p.Session.Send(new S2C_StorageInfo { Code = chk, NpcId = m.NpcId }); return; }
        WithStorageSlots(p, slots =>
        {
            if (slots <= 0) { p.Session.Send(new S2C_StorageInfo { Code = S2C_StorageInfo.NoContract, NpcId = m.NpcId }); return; }   // 원작 −3 → 계약 확인 s_01988
            _storageNpc[p.CharId] = m.NpcId;
            p.Session.Send(new S2C_StorageInfo { Code = NpcFnCode.Ok, NpcId = m.NpcId, Slots = (byte)slots, Items = Storage(p).Select(i => i.ToInfo()).ToList() });
        });
    }

    void StorageResult(Player p, byte op, sbyte code, int slots, List<ItemSlotInfo>? changed = null, List<long>? removed = null) =>
        p.Session.Send(new S2C_StorageResult { Op = op, Code = code, Slots = (byte)Math.Max(0, slots), Gold = p.Gold, Changed = changed ?? new(), Removed = removed ?? new() });

    void OnStorageContract(Player p, C2S_StorageContract m)
    {
        var chk = CheckNpcFn(p, m.NpcId, m.Code, "storage", out _);
        if (chk != NpcFnCode.Ok) { StorageResult(p, S2C_StorageResult.OpContract, chk, 0); return; }
        WithStorageSlots(p, slots =>
        {
            if (slots > 0) { StorageResult(p, S2C_StorageResult.OpContract, NpcFnCode.BadRequest, slots); return; }
            long cost = NpcFnRules.StorageContractCost;
            if (p.Gold < cost) { StorageResult(p, S2C_StorageResult.OpContract, S2C_StorageResult.NoContractGold, 0); return; }   // 원작 −4 s_01589
            BuySlots(p, S2C_StorageResult.OpContract, cost, NpcFnRules.StorageBaseSlots, "창고 계약");
        });
    }

    /// <summary>돈을 내고 창고 칸 수를 바꿈 (계약·확장)</summary>
    void BuySlots(Player p, byte op, long cost, int newSlots, string what)
    {
        if (p.InvBusy) { StorageResult(p, op, NpcFnCode.Busy, _storageSlots.GetValueOrDefault(p.CharId)); return; }
        p.Gold -= cost;
        long gold = p.Gold; var charId = p.CharId; int prev = _storageSlots.GetValueOrDefault(charId);
        _storageSlots[charId] = newSlots;
        p.InvBusy = true;
        RunDb(p, "storage_slots_buy", async (c, tx) =>
        {
            await c.ExecuteAsync("UPDATE `character` SET gold = @gold, storage_slots = @newSlots WHERE char_id = @charId", new { gold, newSlots, charId }, tx);
            return null;
        },
        (ok, _) =>
        {
            p.InvBusy = false;
            if (!ok)
            {
                p.Gold += cost; _storageSlots[charId] = prev;
                _log.LogError("{What} DB 실패: 캐릭터 {Char} — 돈·칸 되돌림", what, charId);
                StorageResult(p, op, NpcFnCode.DbError, prev);
                return;
            }
            p.Session.Send(new S2C_GoldDelta { Delta = -cost, Gold = p.Gold });
            StorageResult(p, op, NpcFnCode.Ok, newSlots);
            _log.LogInformation("{What}: 캐릭터 {Char} 창고 {Prev} → {Slots}칸 · {Cost}원", what, charId, prev, newSlots, cost);
        });
    }

    void OnNpcExpand(Player p, C2S_NpcExpand m)
    {
        byte op = m.Bag ? S2C_StorageResult.OpBagExpand : S2C_StorageResult.OpExpand;
        var chk = CheckNpcFn(p, m.NpcId, m.Code, m.Bag ? "bagexpand" : "storageexpand", out _);
        if (chk != NpcFnCode.Ok) { StorageResult(p, op, chk, 0); return; }
        if (m.Bag)
        {
            // 리메이크 가방은 처음부터 최대 90칸(결정 N2) → 원작 "더이상 확장이 불가능합니다."(s_01557, 코드 −2)
            if (!NpcFnRules.BagExpandable(BagPlanner.BagSlots)) { StorageResult(p, op, S2C_StorageResult.Max, 0); return; }
            StorageResult(p, op, NpcFnCode.Decision, 0);
            return;
        }
        WithStorageSlots(p, slots =>
        {
            if (slots <= 0) { StorageResult(p, op, S2C_StorageInfo.NoContract, 0); return; }   // 계약 먼저 ("창고 확장에러 #-3")
            long cost = NpcFnRules.NextStorageExpandCost(slots);
            if (cost < 0) { StorageResult(p, op, S2C_StorageResult.Max, slots); return; }        // 원작 −2 s_01992
            if (p.Gold < cost) { StorageResult(p, op, S2C_StorageResult.NoGold, slots); return; } // 원작 −1 s_02081
            BuySlots(p, op, cost, slots + NpcFnRules.StorageStep, "창고 확장");
        });
    }

    void OnStorageMove(Player p, C2S_StorageMove m)
    {
        const byte op = S2C_StorageResult.OpMove;
        if (p.Dead) { StorageResult(p, op, NpcFnCode.Dead, 0); return; }
        if (p.InvBusy) { StorageResult(p, op, NpcFnCode.Busy, 0); return; }
        if (!_storageNpc.TryGetValue(p.CharId, out var npcId) || npcId != m.NpcId || !_data.Npcs.TryGetValue(npcId, out var npc)) { StorageResult(p, op, NpcFnCode.NoFunction, 0); return; }
        if (!NearNpc(p, npc)) { StorageResult(p, op, NpcFnCode.TooFar, 0); return; }
        if (!_storageSlots.TryGetValue(p.CharId, out var slots) || slots <= 0) { StorageResult(p, op, S2C_StorageInfo.NoContract, 0); return; }
        byte from = m.ToStorage ? (byte)0 : NpcFnRules.StorageContainer, to = m.ToStorage ? NpcFnRules.StorageContainer : (byte)0;
        if (!p.Items.TryGetValue(m.ItemUid, out var it) || it.Container != from) { StorageResult(p, op, NpcFnCode.BadRequest, slots); return; }
        int cap = m.ToStorage ? slots : BagPlanner.BagSlots;
        var dest = p.Items.Values.Where(i => i.Container == to).ToList();
        int stack = _data.Items.TryGetValue(it.ItemId, out var def) ? Math.Max(1, def.Stack) : 1;
        InvItem? merge = null; short slot = -1;
        if (m.ToSlot >= 0)
        {
            if (m.ToSlot >= cap) { StorageResult(p, op, NpcFnCode.BadRequest, slots); return; }
            var at = dest.FirstOrDefault(i => i.Slot == m.ToSlot);
            if (at == null) slot = m.ToSlot;
            else if (at.ItemId == it.ItemId && at.Count + it.Count <= stack && !NoMerge(p, at) && !NoMerge(p, it)) merge = at;   // 강화 · 옵션 칸끼리는 안 합침 (피드백 14)
            else { StorageResult(p, op, S2C_StorageResult.NoRoom, slots); return; }   // 원작 "옮길 공간이 부족합니다." s_01407
        }
        else
        {
            merge = stack > 1 && !NoMerge(p, it) ? dest.Where(i => i.ItemId == it.ItemId && i.Count + it.Count <= stack && !NoMerge(p, i)).OrderBy(i => i.Slot).FirstOrDefault() : null;
            if (merge == null)
            {
                var used = dest.Select(i => (int)i.Slot).ToHashSet();
                for (short s = 0; s < cap; s++) if (!used.Contains(s)) { slot = s; break; }
                if (slot < 0) { StorageResult(p, op, S2C_StorageResult.NoRoom, slots); return; }
            }
        }
        var charId = p.CharId; long uid = it.Uid; int itemId = it.ItemId, count = it.Count;
        long mergeUid = merge?.Uid ?? 0; int mergeCount = (merge?.Count ?? 0) + count;
        p.InvBusy = true;
        RunDb(p, "storage_move", async (c, tx) =>
        {
            if (mergeUid != 0)
            {
                await c.ExecuteAsync("UPDATE character_item SET count = @mergeCount WHERE item_uid = @mergeUid AND char_id = @charId", new { mergeCount, mergeUid, charId }, tx);
                await c.ExecuteAsync("DELETE FROM character_item WHERE item_uid = @uid AND char_id = @charId", new { uid, charId }, tx);
            }
            else
                await c.ExecuteAsync("UPDATE character_item SET container = @to, slot = @slot WHERE item_uid = @uid AND char_id = @charId", new { to, slot, uid, charId }, tx);
            if (to == NpcFnRules.StorageContainer) await InsertLog(c, tx, charId, mergeUid != 0 ? mergeUid : uid, itemId, 0, LogStorage, slot);
            return null;
        },
        (ok, _) =>
        {
            p.InvBusy = false;
            if (!ok) { _log.LogError("창고 넣기·빼기 DB 실패: 캐릭터 {Char} 아이템 {Uid}", charId, uid); StorageResult(p, op, NpcFnCode.DbError, slots); return; }
            var changed = new List<ItemSlotInfo>(); var removed = new List<long>();
            if (mergeUid != 0 && p.Items.TryGetValue(mergeUid, out var mi))
            {
                mi.Count = mergeCount; p.Items.Remove(uid);
                changed.Add(mi.ToInfo()); removed.Add(uid);
            }
            else { it.Container = to; it.Slot = slot; changed.Add(it.ToInfo()); }
            StorageResult(p, op, NpcFnCode.Ok, slots, changed, removed);
            _log.LogInformation("창고 {Dir}: 캐릭터 {Char} 아이템 {Item} ×{Count}", m.ToStorage ? "넣기" : "빼기", charId, itemId, count);
        });
    }

    /// <summary>
    /// 창고 정렬 (GitHub #18 · 게시판 #56). 가방 정렬과 같은 규칙 · 같은 DB 방식(GameWorld.Bag.cs SortContainer, container 2).
    /// 창고를 연 NPC 옆에서만 (넣기 · 빼기와 같은 검사). 결과 = S2C_StorageResult Op 5 (Changed = 자리가 바뀐 창고 칸, 이미 정렬됐으면 빈 목록)
    /// </summary>
    void OnStorageSort(Player p, C2S_StorageSort m)
    {
        const byte op = S2C_StorageResult.OpSort;
        if (p.Dead) { StorageResult(p, op, NpcFnCode.Dead, 0); return; }
        if (p.InvBusy) { StorageResult(p, op, NpcFnCode.Busy, 0); return; }
        if (!BagSortRules.IsValidMode(m.Mode)) { StorageResult(p, op, NpcFnCode.BadRequest, 0); return; }
        if (!_storageNpc.TryGetValue(p.CharId, out var npcId) || npcId != m.NpcId || !_data.Npcs.TryGetValue(npcId, out var npc)) { StorageResult(p, op, NpcFnCode.NoFunction, 0); return; }
        if (!NearNpc(p, npc)) { StorageResult(p, op, NpcFnCode.TooFar, 0); return; }
        if (!_storageSlots.TryGetValue(p.CharId, out var slots) || slots <= 0) { StorageResult(p, op, S2C_StorageInfo.NoContract, 0); return; }
        SortContainer(p, NpcFnRules.StorageContainer, (BagSortMode)m.Mode, (ok, changed) =>
            StorageResult(p, op, ok ? NpcFnCode.Ok : NpcFnCode.DbError, slots, changed, new List<long>()));
    }
}
