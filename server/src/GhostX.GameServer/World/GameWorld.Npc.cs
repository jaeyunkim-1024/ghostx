using Dapper;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// NPC 상점 구입 (원작 제노바 [상점]·[BP상점] — shop.xml). 근거 01.Rebuild/03.원작_동작_분석/15-NPC_제노바.md
/// - NPC 배치·대사는 정적 데이터(npcs.csv·npc_dialogs.csv): 클라가 그리고, 서버는 구입 때 같은 맵·거리(talk_range + 여유)·품목을 확인.
/// - 결과 코드 = 원작 (중국판 exe 0x5a7990): 0 성공 · −6 가방 칸 부족 · −10 소지금 부족 · −11 BP 부족.
/// - 돈·BP 는 요청 때 메모리에서 먼저 빼고(그 사이 주기 저장이 옛 값을 쓰지 않게), DB 트랜잭션(돈·BP·아이템·item_log)이 실패하면 되돌림.
/// item_log.reason 10 = NPC 상점 구입 (ref = NPC id)
/// </summary>
public sealed partial class GameWorld
{
    /// <summary>말 거는 거리 여유 (m) — 출구 판정 여유(ExitSlack)와 같은 규칙. 클라 위치 지연 대비</summary>
    public const float NpcTalkSlack = 1.5f;
    /// <summary>item_log.reason 5 = 상점 (001_init.sql 설계값. 10 은 요괴병기 진화가 씀 — 2026-11-26 충돌 정리)</summary>
    const int ShopLogReason = 5;

    static void ShopResult(Player p, ShopResultCode code, C2S_ShopBuy b) =>
        p.Session.Send(new S2C_ShopResult { Code = code, NpcId = b.NpcId, ItemId = b.ItemId, Count = b.Count, Gold = p.Gold, Bp = p.Bp });

    /// <summary>이 NPC 에게 말 걸 수 있는 자리인지 (같은 마을 맵 · 수평 거리 ≤ talk_range + 여유)</summary>
    bool NearNpc(Player p, NpcDef n)
    {
        // 미션 맵 NPC(원작 번호 ≥ 10000, mission_npcs.csv — QUEST)는 그 미션 맵 인스턴스 룸에 섬 → 인스턴스도 허용
        if ((p.Room.IsInstance && n.Id < 10000) || p.Room.MapId != n.MapId) return false;
        var dx = p.X - n.X; var dz = p.Z - n.Z;
        var r = n.TalkRange + NpcTalkSlack;
        return dx * dx + dz * dz <= r * r;
    }

    void OnShopBuy(Player p, C2S_ShopBuy b)
    {
        if (p.Dead) { ShopResult(p, ShopResultCode.Dead, b); return; }
        if (p.InvBusy) { ShopResult(p, ShopResultCode.Busy, b); return; }
        if (!_data.Npcs.TryGetValue(b.NpcId, out var npc)) { ShopResult(p, ShopResultCode.NotSold, b); return; }
        if (!NearNpc(p, npc))
        {
            _log.LogInformation("상점 거절(너무 멂): {Name} (캐릭터 {Char}) 맵 {Map} ({X:0.0}, {Z:0.0}) → NPC {Npc} {NpcName} 맵 {NpcMap} ({NX:0.0}, {NZ:0.0})",
                p.Name, p.CharId, p.Room.MapId, p.X, p.Z, npc.Id, npc.Name, npc.MapId, npc.X, npc.Z);
            ShopResult(p, ShopResultCode.TooFar, b);
            return;
        }
        // 그 NPC 의 그 선택지가 상점이고, 지금 레벨에 보이는 선택지여야 함 (원작 reqlv·dellv)
        var dlg = npc.Dialogs.FirstOrDefault(d => d.Code == b.Code);
        if (dlg == null || (dlg.Kind != "shop" && dlg.Kind != "bpshop") || !dlg.VisibleAt(p.Level)
            || !npc.Shops.TryGetValue(b.Code, out var list))
        { ShopResult(p, ShopResultCode.NotSold, b); return; }
        var entry = list.FirstOrDefault(x => x.ItemId == b.ItemId);
        if (entry == null || !_data.Items.TryGetValue(b.ItemId, out var def)) { ShopResult(p, ShopResultCode.NotSold, b); return; }
        if (b.Count < 1 || b.Count > Math.Max(1, def.Stack)) { ShopResult(p, ShopResultCode.BadCount, b); return; }

        long cost = entry.Price * b.Count;
        bool bp = entry.Currency == ShopCurrency.Bp;
        if (bp ? p.Bp < cost : p.Gold < cost) { ShopResult(p, bp ? ShopResultCode.NoBp : ShopResultCode.NoGold, b); return; }
        var plan = BagPlanner.PlanAdd(BagSlots(p), def, b.Count);
        if (plan == null) { ShopResult(p, ShopResultCode.BagFull, b); return; }

        // 메모리에서 먼저 뺌 (DB 실패면 되돌림)
        if (bp) p.Bp -= cost; else p.Gold -= cost;
        long gold = p.Gold, bpLeft = p.Bp;
        var charId = p.CharId; var npcId = (long)npc.Id;
        p.InvBusy = true;
        RunDb(p, "shop_buy", async (c, tx) =>
        {
            await c.ExecuteAsync("UPDATE `character` SET gold = @gold, bp = @bpLeft WHERE char_id = @charId", new { gold, bpLeft, charId }, tx);
            var changed = new List<ItemSlotInfo>();
            foreach (var op in plan)
            {
                long uid = op.ItemUid;
                if (uid == 0)
                    uid = await c.ExecuteScalarAsync<long>(
                        "INSERT INTO character_item (char_id, item_id, container, slot, count) VALUES (@charId, @itemId, 0, @slot, @count); SELECT LAST_INSERT_ID();",
                        new { charId, itemId = op.ItemId, slot = op.SlotIndex, count = op.NewCount }, tx);
                else
                    await c.ExecuteAsync("UPDATE character_item SET count = @count WHERE item_uid = @uid AND char_id = @charId",
                        new { count = op.NewCount, uid, charId }, tx);
                await InsertLog(c, tx, charId, uid, op.ItemId, op.Added, ShopLogReason, npcId);
                changed.Add(new ItemSlotInfo { ItemUid = uid, ItemId = op.ItemId, Container = 0, Slot = (short)op.SlotIndex, Count = op.NewCount });
            }
            return changed;
        },
        (ok, result) =>
        {
            p.InvBusy = false;
            if (!ok)
            {
                if (bp) p.Bp += cost; else p.Gold += cost;
                _log.LogError("상점 구입 DB 실패: 캐릭터 {Char} NPC {Npc} 아이템 {Item} ×{Count} — 돈·BP 되돌림", charId, npcId, b.ItemId, b.Count);
                ShopResult(p, ShopResultCode.DbError, b);
                return;
            }
            var changed = (List<ItemSlotInfo>)result!;
            foreach (var it in changed) p.Items[it.ItemUid] = InvItem.From(it);
            p.Session.Send(new S2C_InventoryDelta { Reason = InventoryReason.Buy, Changed = changed });
            if (bp) p.Session.Send(new S2C_BpDelta { Delta = -cost, Bp = p.Bp });
            else p.Session.Send(new S2C_GoldDelta { Delta = -cost, Gold = p.Gold });
            ShopResult(p, ShopResultCode.Ok, b);
            _log.LogInformation("상점 구입: 캐릭터 {Char} NPC {Npc} 아이템 {Item} ×{Count} = {Cost} {Unit}", charId, npcId, b.ItemId, b.Count, cost, bp ? "BP" : "원");
        });
    }

    const int ShopSellLogReason = 50;   // item_log reason 50 = 상점에 팔기 (피드백 14 — 5 상점 구입 · 7 큐브 · 11~14 요괴병기 메뉴와 구분)

    /// <summary>
    /// 상점에 팔기 (피드백 14, 2026-11-30). 그 NPC 의 보이는 [상점]/[BP상점] 선택지 곁에서 가방 칸(container 0) 아이템을 팖.
    /// 판매가 = ShopRules.SellPrice(원작 상점가 ÷ 2, 사용자 결정) × 개수, 받는 돈 = 원. 값 0 · 요괴병기는 못 팖. 다 팔면 그 칸의 노란 옵션 · 결합 소마 기록도 지움
    /// </summary>
    void OnShopSell(Player p, C2S_ShopSell m)
    {
        var echo = new C2S_ShopBuy { NpcId = m.NpcId, Code = m.Code, ItemId = 0, Count = m.Count };
        void R(ShopResultCode code, int itemId = 0) => p.Session.Send(new S2C_ShopResult { Code = code, NpcId = m.NpcId, ItemId = itemId, Count = m.Count, Gold = p.Gold, Bp = p.Bp, Sell = true });
        if (p.Dead) { R(ShopResultCode.Dead); return; }
        if (p.InvBusy) { R(ShopResultCode.Busy); return; }
        if (!_data.Npcs.TryGetValue(m.NpcId, out var npc)) { R(ShopResultCode.NotSold); return; }
        if (!NearNpc(p, npc)) { R(ShopResultCode.TooFar); return; }
        var dlg = npc.Dialogs.FirstOrDefault(d => d.Code == m.Code);
        if (dlg == null || (dlg.Kind != "shop" && dlg.Kind != "bpshop") || !dlg.VisibleAt(p.Level)) { R(ShopResultCode.NotSold); return; }
        if (!p.Items.TryGetValue(m.ItemUid, out var it) || it.Container != 0) { R(ShopResultCode.NotSold); return; }
        if (!_data.Items.TryGetValue(it.ItemId, out var def)) { R(ShopResultCode.CantSell, it.ItemId); return; }
        long unit = ShopRules.SellPrice(def);
        if (unit <= 0) { R(ShopResultCode.CantSell, it.ItemId); return; }
        if (m.Count < 1 || m.Count > it.Count) { R(ShopResultCode.BadCount, it.ItemId); return; }
        int n = m.Count, left = it.Count - n, itemId = it.ItemId;
        long gain = unit * n;
        var charId = p.CharId; long uid = it.Uid, npcId = npc.Id;
        p.InvBusy = true;
        RunDb(p, "shop_sell", async (c, tx) =>
        {
            if (left <= 0)
            {
                await c.ExecuteAsync("DELETE FROM character_item_option WHERE item_uid = @uid AND char_id = @charId", new { uid, charId }, tx);
                await c.ExecuteAsync("DELETE FROM character_item_soma WHERE item_uid = @uid AND char_id = @charId", new { uid, charId }, tx);
                await c.ExecuteAsync("DELETE FROM character_item WHERE item_uid = @uid AND char_id = @charId", new { uid, charId }, tx);
            }
            else await c.ExecuteAsync("UPDATE character_item SET count = @left WHERE item_uid = @uid AND char_id = @charId", new { left, uid, charId }, tx);
            await c.ExecuteAsync("UPDATE `character` SET gold = gold + @gain WHERE char_id = @charId", new { gain, charId }, tx);
            await InsertLog(c, tx, charId, uid, itemId, -n, ShopSellLogReason, npcId);
            return null;
        },
        (ok, _) =>
        {
            p.InvBusy = false;
            if (!ok)
            {
                _log.LogError("상점 팔기 DB 실패: 캐릭터 {Char} NPC {Npc} 아이템 {Item} ×{Count}", charId, npcId, itemId, n);
                R(ShopResultCode.DbError, itemId);
                return;
            }
            p.Gold += gain;
            var delta = new S2C_InventoryDelta { Reason = InventoryReason.Sell };
            if (left <= 0) { p.Items.Remove(uid); p.Equip.ItemOptions.Remove(uid); p.Equip.Somas.Remove(uid); delta.Removed.Add(uid); }
            else { it.Count = left; delta.Changed.Add(it.ToInfo()); }
            p.Session.Send(delta);
            p.Session.Send(new S2C_GoldDelta { Delta = gain, Gold = p.Gold });
            R(ShopResultCode.Ok, itemId);
            _log.LogInformation("상점 팔기: 캐릭터 {Char} NPC {Npc} 아이템 {Item} ×{Count} = {Gain} 원", charId, npcId, itemId, n, gain);
        });
    }
}
