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
}
