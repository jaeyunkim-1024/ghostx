using Dapper;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// 마켓 (원작 NPC 히파히파·꾼상 [마켓]·[마켓등록], market · market_buy · market_sell · market_mypage). 근거 26 문서 §6
/// - [마켓등록] = 마켓 시스템 계약 3000원 (원작 9734, s_02022). 계약해야 올리기·판매 가능.
/// - 판매 현황 창: [올리기] 가방 → 판매 칸 (9712) · 판매 시작 (개당 값, 수수료 5% 차감 · 돌려주지 않음 s_00279) · [판매취소] 칸 → 가방 (9716) · [인출] 판매수익 (9724).
/// - 구입 (9722): 살 개수 고름(나눠 사기) · 본 값과 다르면 −12 (s_01364) · 자기 물건 −13 · 대금은 판매자 판매수익에 쌓임 (9740 알림).
/// - 판매 칸 3 (추정: 현황 창 10칸 − 특혜 마켓 +7). 기간·필터 분류는 원작 값 없음 → 내릴 때까지 · 검색·가격 정렬만.
/// item_log.reason 42 올리기(−) · 43 구입(+) · 44 내리기(+) (ref = listing_id)
/// </summary>
public sealed partial class GameWorld
{
    const int MarketPushLogReason = 42, MarketBuyLogReason = 43, MarketPopLogReason = 44;

    static void MarketResult(Player p, MarketOp op, MarketCode code, long amount = 0) =>
        p.Session.Send(new S2C_MarketResult { Op = op, Code = code, Gold = p.Gold, Amount = amount });

    void OnMarketContract(Player p)
    {
        var s = Social(p);
        if (s.MarketContract) { MarketResult(p, MarketOp.Contract, MarketCode.AlreadyContracted); return; }   // s_02023
        if (p.InvBusy) { MarketResult(p, MarketOp.Contract, MarketCode.Busy); return; }
        if (p.Gold < SocialRules.MarketContractFee) { MarketResult(p, MarketOp.Contract, MarketCode.NoGold); return; }   // s_02081
        p.Gold -= SocialRules.MarketContractFee;
        long gold = p.Gold, charId = p.CharId;
        RunDb(p, "market_contract", async (c, tx) =>
        {
            int n = await c.ExecuteAsync("UPDATE `character` SET gold = @gold, market_contract = 1 WHERE char_id = @charId AND market_contract = 0", new { gold, charId }, tx);
            if (n != 1) throw new InvalidOperationException("이미 계약됨");
            return null;
        },
        (ok, _) =>
        {
            if (!ok) { p.Gold += SocialRules.MarketContractFee; MarketResult(p, MarketOp.Contract, MarketCode.AlreadyContracted); return; }
            s.MarketContract = true;
            p.Session.Send(new S2C_GoldDelta { Delta = -SocialRules.MarketContractFee, Gold = p.Gold });
            MarketResult(p, MarketOp.Contract, MarketCode.Ok);   // s_02024 마켓 시스템과 계약되었습니다.
        });
    }

    sealed class ListingRow
    {
        public long listing_id { get; set; }
        public long seller_id { get; set; }
        public string seller_name { get; set; } = "";
        public int item_id { get; set; }
        public int count { get; set; }
        public sbyte enhance { get; set; }
        public int soul { get; set; }
        public long price { get; set; }
        public sbyte selling { get; set; }

        public MarketEntryInfo ToInfo() => new()
        {
            ListingId = listing_id, SellerName = seller_name, ItemId = item_id, Count = count, Enhance = (byte)enhance, Price = price, Selling = selling != 0,
        };
    }

    const string ListingSelect =
        "SELECT l.listing_id, l.seller_id, ch.name AS seller_name, l.item_id, l.count, l.enhance, l.soul, l.price, l.selling FROM market_listing l JOIN `character` ch ON ch.char_id = l.seller_id ";

    void OnMarketMine(Player p)
    {
        var s = Social(p);
        var charId = p.CharId;
        RunDb(p, "market_mine", async (c, tx) =>
            (await c.QueryAsync<ListingRow>(ListingSelect + "WHERE l.seller_id = @charId ORDER BY l.listing_id", new { charId }, tx)).ToList(),
        (ok, result) =>
        {
            if (Online(charId) != p || !ok) return;
            var msg = new S2C_MarketMine { Contracted = s.MarketContract, Slots = SocialRules.MarketSlots, Gains = s.MarketGains, FeePercent = SocialRules.MarketFeePercent };
            foreach (var r in (List<ListingRow>)result!) msg.Entries.Add(r.ToInfo());
            p.Session.Send(msg);
        });
    }

    void OnMarketSearch(Player p, C2S_MarketSearch m)
    {
        var q = (m.Query ?? "").Trim();
        var ids = q.Length == 0 ? null : _data.Items.Values.Where(i => i.Name.Contains(q, StringComparison.OrdinalIgnoreCase)).Select(i => i.Id).ToList();
        var page = Math.Max(0, m.Page);
        var order = m.Sort == 1 ? "l.price ASC, l.listing_id" : m.Sort == 2 ? "l.price DESC, l.listing_id" : "l.listing_id DESC";
        var charId = p.CharId;
        RunDb(p, "market_search", async (c, tx) =>
        {
            if (ids != null && ids.Count == 0) return (0, new List<ListingRow>());
            var where = "WHERE l.selling = 1" + (ids != null ? " AND l.item_id IN @ids" : "");
            var total = await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM market_listing l " + where, new { ids }, tx);
            var rows = (await c.QueryAsync<ListingRow>(ListingSelect + where + $" ORDER BY {order} LIMIT @skip, @take",
                new { ids, skip = page * SocialRules.MarketPageSize, take = SocialRules.MarketPageSize }, tx)).ToList();
            return (total, rows);
        },
        (ok, result) =>
        {
            if (Online(charId) != p || !ok) return;
            var (total, rows) = ((int, List<ListingRow>))result!;
            var msg = new S2C_MarketList { Page = page, Total = total };
            foreach (var r in rows) msg.Entries.Add(r.ToInfo());
            p.Session.Send(msg);   // 빈 목록 = s_01354 검색된 아이템이 없습니다.
        });
    }

    sealed class MarketDone
    {
        public MarketCode Code;
        public int Left;
        public long ListingId;
        public List<ItemSlotInfo> Changed = new();
        public long SellerId;
        public int ItemId;
        public bool AllSold;
        public long Fee;
    }

    void OnMarketPush(Player p, long uid, int count)
    {
        var s = Social(p);
        if (!s.MarketContract) { MarketResult(p, MarketOp.Push, MarketCode.NotContracted); return; }
        if (p.InvBusy) { MarketResult(p, MarketOp.Push, MarketCode.Busy); return; }
        if (!p.Items.TryGetValue(uid, out var it) || it.Container != 0 || count < 1 || count > it.Count) { MarketResult(p, MarketOp.Push, MarketCode.BadSlot); return; }   // s_01351
        if (!SocialRules.Tradeable(_data.Items.TryGetValue(it.ItemId, out var d) ? d : null) || it.JewelUsed > 0) { MarketResult(p, MarketOp.Push, MarketCode.Untradeable); return; }   // s_01353
        long charId = p.CharId; int itemId = it.ItemId, have = it.Count; byte enhance = it.Enhance; int soul = it.Soul;
        p.InvBusy = true;
        RunDb(p, "market_push", async (c, tx) =>
        {
            var r = new MarketDone();
            var used = await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM market_listing WHERE seller_id = @charId FOR UPDATE", new { charId }, tx);
            if (used >= SocialRules.MarketSlots) { r.Code = MarketCode.SlotsFull; return r; }        // s_01352
            r.ListingId = await c.ExecuteScalarAsync<long>(
                "INSERT INTO market_listing (seller_id, item_id, count, enhance, soul) VALUES (@charId, @itemId, @count, @enhance, @soul); SELECT LAST_INSERT_ID();",
                new { charId, itemId, count, enhance, soul }, tx);
            r.Left = await TakeFromBag(c, tx, charId, uid, itemId, have, count, MarketPushLogReason, r.ListingId);
            r.Code = MarketCode.Ok;
            return r;
        },
        (ok, result) =>
        {
            p.InvBusy = false;
            if (Online(charId) != p) return;
            var r = result as MarketDone;
            if (!ok || r == null) { MarketResult(p, MarketOp.Push, MarketCode.DbError); return; }
            if (r.Code == MarketCode.Ok)
            {
                var delta = new S2C_InventoryDelta { Reason = InventoryReason.Market };
                ApplyTakeMemory(p, uid, r.Left, delta);
                p.Session.Send(delta);
            }
            MarketResult(p, MarketOp.Push, r.Code);
            if (r.Code == MarketCode.Ok) OnMarketMine(p);
        });
    }

    void OnMarketSell(Player p, long listingId, long price)
    {
        var s = Social(p);
        if (!s.MarketContract) { MarketResult(p, MarketOp.Sell, MarketCode.NotContracted); return; }
        if (price <= 0 || price > SocialRules.MarketPriceMax) { MarketResult(p, MarketOp.Sell, MarketCode.BadPrice); return; }   // s_00276
        if (p.InvBusy) { MarketResult(p, MarketOp.Sell, MarketCode.Busy); return; }
        long charId = p.CharId;
        p.InvBusy = true;
        // 수수료는 개수를 알아야 하므로 DB 에서 칸을 읽은 뒤 계산 — 돈은 그동안 잠금(InvBusy)이라 다른 데서 줄지 않음
        long goldNow = p.Gold;
        RunDb(p, "market_sell", async (c, tx) =>
        {
            var r = new MarketDone();
            var row = await c.QuerySingleOrDefaultAsync<(int, sbyte)?>(
                "SELECT count, selling FROM market_listing WHERE listing_id = @listingId AND seller_id = @charId FOR UPDATE", new { listingId, charId }, tx);
            if (row == null || row.Value.Item2 != 0) { r.Code = MarketCode.BadSlot; return r; }
            long fee = SocialRules.MarketFee(price, row.Value.Item1);
            if (goldNow < fee) { r.Code = MarketCode.NoGold; return r; }                             // s_00344 수수료가 부족합니다.
            await c.ExecuteAsync("UPDATE market_listing SET price = @price, selling = 1 WHERE listing_id = @listingId", new { price, listingId }, tx);
            await c.ExecuteAsync("UPDATE `character` SET gold = @gold WHERE char_id = @charId", new { gold = goldNow - fee, charId }, tx);
            r.Code = MarketCode.Ok; r.Fee = fee;
            return r;
        },
        (ok, result) =>
        {
            p.InvBusy = false;
            var r = result as MarketDone;
            if (!ok || r == null) { MarketResult(p, MarketOp.Sell, MarketCode.DbError); return; }
            if (r.Code == MarketCode.Ok)
            {
                long fee = r.Fee;
                p.Gold -= fee;
                if (fee != 0) p.Session.Send(new S2C_GoldDelta { Delta = -fee, Gold = p.Gold });
                MarketResult(p, MarketOp.Sell, MarketCode.Ok, fee);   // s_00279 수수료 차감
                OnMarketMine(p);
                return;
            }
            MarketResult(p, MarketOp.Sell, r.Code);
        });
    }

    void OnMarketPop(Player p, long listingId)
    {
        if (p.InvBusy) { MarketResult(p, MarketOp.Pop, MarketCode.Busy); return; }
        long charId = p.CharId;
        var bag = BagNoMergeView(p);   // 옵션 있는 칸은 안 겹침 (피드백 14)
        p.InvBusy = true;
        RunDb(p, "market_pop", async (c, tx) =>
        {
            var r = new MarketDone();
            var row = await c.QuerySingleOrDefaultAsync<(int, int, sbyte, int)?>(
                "SELECT item_id, count, enhance, soul FROM market_listing WHERE listing_id = @listingId AND seller_id = @charId FOR UPDATE", new { listingId, charId }, tx);
            if (row == null) { r.Code = MarketCode.BadSlot; return r; }
            var (iid, cnt, enh, soul) = row.Value;
            var plan = PlanReceive(bag, iid, cnt, (byte)enh, soul);
            if (plan == null) { r.Code = MarketCode.BagFull; return r; }
            await c.ExecuteAsync("DELETE FROM market_listing WHERE listing_id = @listingId", new { listingId }, tx);
            r.Changed = await ApplyReceive(c, tx, charId, iid, (byte)enh, soul, plan, MarketPopLogReason, listingId);
            r.Code = MarketCode.Ok;
            return r;
        },
        (ok, result) =>
        {
            p.InvBusy = false;
            if (Online(charId) != p) return;
            var r = result as MarketDone;
            if (!ok || r == null) { MarketResult(p, MarketOp.Pop, MarketCode.DbError); return; }
            if (r.Code == MarketCode.Ok)
            {
                foreach (var it in r.Changed) p.Items[it.ItemUid] = InvItem.From(it);
                p.Session.Send(new S2C_InventoryDelta { Reason = InventoryReason.Market, Changed = r.Changed });
            }
            MarketResult(p, MarketOp.Pop, r.Code);
            if (r.Code == MarketCode.Ok) OnMarketMine(p);
        });
    }

    void OnMarketBuy(Player p, C2S_MarketBuy m)
    {
        if (m.Count < 1 || m.Price <= 0) { MarketResult(p, MarketOp.Buy, MarketCode.NotEnough); return; }
        if (p.InvBusy) { MarketResult(p, MarketOp.Buy, MarketCode.Busy); return; }
        long total;
        try { total = checked(m.Price * m.Count); } catch (OverflowException) { MarketResult(p, MarketOp.Buy, MarketCode.NoGold); return; }
        if (p.Gold < total) { MarketResult(p, MarketOp.Buy, MarketCode.NoGold); return; }             // s_01362
        // 돈은 메모리에서 먼저 (값이 바뀌었거나 실패면 되돌림)
        p.Gold -= total;
        long gold = p.Gold, charId = p.CharId, listingId = m.ListingId, price = m.Price; int count = m.Count;
        var bag = BagNoMergeView(p);   // 옵션 있는 칸은 안 겹침 (피드백 14)
        p.InvBusy = true;
        RunDb(p, "market_buy", async (c, tx) =>
        {
            var r = new MarketDone();
            var row = await c.QuerySingleOrDefaultAsync<(long, int, int, sbyte, int, long, sbyte)?>(
                "SELECT seller_id, item_id, count, enhance, soul, price, selling FROM market_listing WHERE listing_id = @listingId FOR UPDATE", new { listingId }, tx);
            if (row == null) { r.Code = MarketCode.Gone; return r; }                                   // s_01358
            var (seller, iid, have, enh, soul, nowPrice, selling) = row.Value;
            if (selling == 0) { r.Code = MarketCode.NotSelling; return r; }                            // s_01359
            if (seller == charId) { r.Code = MarketCode.OwnItem; return r; }                           // s_01365
            if (nowPrice != price) { r.Code = MarketCode.PriceChanged; return r; }                     // s_01364
            if (count > have) { r.Code = MarketCode.NotEnough; return r; }                             // s_01360
            var plan = PlanReceive(bag, iid, count, (byte)enh, soul);
            if (plan == null) { r.Code = MarketCode.BagFull; return r; }                               // s_01361
            if (count == have) await c.ExecuteAsync("DELETE FROM market_listing WHERE listing_id = @listingId", new { listingId }, tx);
            else await c.ExecuteAsync("UPDATE market_listing SET count = count - @count WHERE listing_id = @listingId AND count = @have", new { count, listingId, have }, tx);
            await c.ExecuteAsync("UPDATE `character` SET market_gains = market_gains + @total WHERE char_id = @seller", new { total, seller }, tx);
            await c.ExecuteAsync("UPDATE `character` SET gold = @gold WHERE char_id = @charId", new { gold, charId }, tx);
            r.Changed = await ApplyReceive(c, tx, charId, iid, (byte)enh, soul, plan, MarketBuyLogReason, listingId);
            r.SellerId = seller; r.ItemId = iid; r.AllSold = count == have;
            // 판매자의 판매 중 칸이 모두 비었는지 (s_02028 "%d개 판매목록이 모두 팔렸습니다")
            if (r.AllSold) r.AllSold = await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM market_listing WHERE seller_id = @seller AND selling = 1", new { seller }, tx) == 0;
            r.Code = MarketCode.Ok;
            return r;
        },
        (ok, result) =>
        {
            p.InvBusy = false;
            var r = result as MarketDone;
            if (!ok || r == null || r.Code != MarketCode.Ok)
            {
                p.Gold += total;
                if (Online(charId) == p) MarketResult(p, MarketOp.Buy, ok && r != null ? r.Code : MarketCode.DbError);
                return;
            }
            if (Online(charId) == p)
            {
                foreach (var it in r.Changed) p.Items[it.ItemUid] = InvItem.From(it);
                p.Session.Send(new S2C_InventoryDelta { Reason = InventoryReason.Market, Changed = r.Changed });
                p.Session.Send(new S2C_GoldDelta { Delta = -total, Gold = p.Gold });
                MarketResult(p, MarketOp.Buy, MarketCode.Ok, total);   // s_01355 아이템을 구매하였습니다.
            }
            if (Online(r.SellerId) is { } seller && _social.TryGetValue(seller.CharId, out var ss))
            {
                ss.MarketGains += total;
                seller.Session.Send(new S2C_MarketSold { ItemId = r.ItemId, Count = count, Gains = ss.MarketGains, AllSold = r.AllSold });   // s_02026 · s_02027 · s_02028
            }
            _log.LogInformation("마켓 구입: 캐릭터 {Buyer} ← 판매 {Listing} (판매자 {Seller}) 아이템 {Item}×{Count} = {Total}원", charId, listingId, r.SellerId, r.ItemId, count, total);
        });
    }

    void OnMarketWithdraw(Player p)
    {
        var s = Social(p);
        if (s.MarketGains <= 0) { MarketResult(p, MarketOp.Withdraw, MarketCode.NoGains); return; }
        if (p.InvBusy) { MarketResult(p, MarketOp.Withdraw, MarketCode.Busy); return; }
        long amount = s.MarketGains;
        p.Gold += amount; s.MarketGains = 0;
        long gold = p.Gold, charId = p.CharId;
        RunDb(p, "market_withdraw", async (c, tx) =>
        {
            int n = await c.ExecuteAsync("UPDATE `character` SET gold = @gold, market_gains = market_gains - @amount WHERE char_id = @charId AND market_gains >= @amount",
                new { gold, amount, charId }, tx);
            if (n != 1) throw new InvalidOperationException("판매수익이 메모리와 다름");
            return null;
        },
        (ok, _) =>
        {
            if (!ok) { p.Gold -= amount; s.MarketGains += amount; MarketResult(p, MarketOp.Withdraw, MarketCode.DbError); return; }
            p.Session.Send(new S2C_GoldDelta { Delta = amount, Gold = p.Gold });
            MarketResult(p, MarketOp.Withdraw, MarketCode.Ok, amount);   // s_02020 %s을 인출하였습니다.
        });
    }
}
