using Dapper;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// 플레이어 거래 (원작 deal.xml · 게임 서버 패킷 9402~9412 · 9272). 근거 26-거래_친구_마켓_크루.md §2
/// 흐름: 대상 메뉴 [거래] → 거리 20 이하면 신청(s_00655) → 상대 수락(s_00793) → 창 (한쪽 6칸 + 돈, 100억 상한)
///       → 양쪽 [대기](s_00148) → 양쪽 [확인](s_00149) → 한 DB 트랜잭션으로 교환 → s_02068 / 실패 코드(9408: −21 가방 · −22 돈 · −23 거래 불가).
/// 중복·복제 방지: 창이 열린 동안 두 사람 인벤토리를 잠금(InvBusy — 원작도 거래 중 버리기·사용·퀘스트 완료 불가),
///                 교환 때 메모리 기준 계획(TradePlanner) + DB 빼기에 개수 조건(count = 예상) → 하나라도 어긋나면 전체 롤백.
/// 끊김·거리 20 초과·창 닫기 → 취소(−13 · −15). item_log.reason 6 = 거래 (ref = 상대 char_id).
/// </summary>
public sealed partial class GameWorld
{
    const int TradeLogReason = 6;

    sealed class TradeSide
    {
        /// <summary>칸 0~5 → (가방 uid, 개수)</summary>
        public Dictionary<byte, (long Uid, int Count)> Items = new();
        public long Gold;
        public bool Ready, Confirmed;
    }

    sealed class TradeSession
    {
        public long A, B;
        public TradeSide SA = new(), SB = new();
        public bool Committing;
        public TradeSide Side(long id) => id == A ? SA : SB;
        public TradeSide OtherSide(long id) => id == A ? SB : SA;
        public long Partner(long id) => id == A ? B : A;
    }

    /// <summary>charId → 진행 중 거래 (두 사람이 같은 객체)</summary>
    readonly Dictionary<long, TradeSession> _trades = new();
    /// <summary>신청 받은 사람 → (신청한 사람, 만료)</summary>
    readonly Dictionary<long, (long From, DateTime Expires)> _tradeRequests = new();

    static void TradeResult(Player p, TradeCode code, string name = "", bool closed = false) =>
        p.Session.Send(new S2C_TradeResult { Code = code, Name = name, Closed = closed });

    static float Dist2(Player a, Player b) => (a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z);
    static bool TradeNear(Player a, Player b) => a.Room == b.Room && Dist2(a, b) <= SocialRules.TradeRange * SocialRules.TradeRange;

    /// <summary>테스트용: 진행 중 거래 수</summary>
    internal int TradeCount => _trades.Values.Distinct().Count();

    void OnTradeRequest(Player p, long targetId)
    {
        var target = Online(targetId);
        if (target == null || target == p) { TradeResult(p, TradeCode.NotFound); return; }
        if (_trades.ContainsKey(p.CharId)) { TradeResult(p, TradeCode.AlreadyRequesting); return; }
        if (!TradeNear(p, target)) { TradeResult(p, TradeCode.TooFar, target.Name); return; }   // s_00652 (원작 거리 20)
        if (_tradeRequests.Values.Any(r => r.From == p.CharId)) { TradeResult(p, TradeCode.AlreadyRequesting, target.Name); return; }   // s_00653
        if (_trades.ContainsKey(target.CharId) || _tradeRequests.ContainsKey(target.CharId)) { TradeResult(p, TradeCode.PartnerBusy, target.Name); return; }   // s_01561
        if (p.InvBusy || p.Dead) { TradeResult(p, TradeCode.Busy); return; }
        _tradeRequests[target.CharId] = (p.CharId, DateTime.UtcNow + AnswerLifetime);
        target.Session.Send(new S2C_TradeRequested { FromId = p.CharId, FromName = p.Name });
        TradeResult(p, TradeCode.Requesting, target.Name);   // s_00655 %s님께 거래를 신청중입니다.
    }

    void OnTradeAnswer(Player p, long fromId, bool accept)
    {
        if (!_tradeRequests.TryGetValue(p.CharId, out var req) || req.From != fromId) { TradeResult(p, TradeCode.NotFound); return; }
        _tradeRequests.Remove(p.CharId);
        var from = Online(fromId);
        if (from == null) { TradeResult(p, TradeCode.NotFound); return; }
        if (!accept) { TradeResult(from, TradeCode.Cancelled, p.Name, closed: true); return; }   // s_01562 %s님이 거래를 취소하였습니다.
        if (!TradeNear(p, from)) { TradeResult(p, TradeCode.TooFar, from.Name); TradeResult(from, TradeCode.TooFar, p.Name); return; }
        if (_trades.ContainsKey(p.CharId) || _trades.ContainsKey(from.CharId)) { TradeResult(p, TradeCode.PartnerBusy, from.Name); return; }
        if (p.InvBusy || from.InvBusy) { TradeResult(p, TradeCode.Busy); TradeResult(from, TradeCode.Busy); return; }

        var t = new TradeSession { A = from.CharId, B = p.CharId };
        _trades[t.A] = t; _trades[t.B] = t;
        // 창이 열린 동안 인벤토리 잠금 (원작: 거래 중 버리기 s_01986 · 사용 s_02046 · 쪽지 받기 s_02016 불가)
        from.InvBusy = true; p.InvBusy = true;
        from.Session.Send(new S2C_TradeOpen { PartnerId = p.CharId, PartnerName = p.Name });
        p.Session.Send(new S2C_TradeOpen { PartnerId = from.CharId, PartnerName = from.Name });
        SendTradeState(t);
        _log.LogInformation("거래 시작: {A} ↔ {B}", from.Name, p.Name);
    }

    TradeSideInfo SideInfo(Player owner, TradeSide s)
    {
        var info = new TradeSideInfo { Gold = s.Gold, Ready = s.Ready, Confirmed = s.Confirmed };
        foreach (var (slot, (uid, count)) in s.Items.OrderBy(kv => kv.Key))
            if (owner.Items.TryGetValue(uid, out var it))
                info.Items.Add(new TradeItemInfo { Slot = slot, ItemUid = uid, ItemId = it.ItemId, Count = count, Enhance = it.Enhance });
        return info;
    }

    void SendTradeState(TradeSession t)
    {
        var a = Online(t.A); var b = Online(t.B);
        if (a == null || b == null) return;
        var ia = SideInfo(a, t.SA); var ib = SideInfo(b, t.SB);
        a.Session.Send(new S2C_TradeState { Mine = ia, Other = ib });
        b.Session.Send(new S2C_TradeState { Mine = ib, Other = ia });
    }

    /// <summary>내용이 바뀌면 상대의 대기·확인을 풀어 다시 보게 함 (추정 — 26 문서 §2-2 "바뀌면 다시 대기")</summary>
    static void ResetPartnerAgree(TradeSession t, long changer)
    {
        var o = t.OtherSide(changer);
        o.Ready = false; o.Confirmed = false;
    }

    void OnTradeOffer(Player p, C2S_TradeOffer m)
    {
        if (!_trades.TryGetValue(p.CharId, out var t) || t.Committing) return;
        var s = t.Side(p.CharId);
        if (s.Ready || s.Confirmed) { TradeResult(p, TradeCode.Locked); return; }   // s_00151 · 대기 뒤엔 먼저 풀기 (s_00152)
        if (m.Slot >= SocialRules.TradeSlots) return;
        if (m.ItemUid == 0) s.Items.Remove(m.Slot);
        else
        {
            if (!p.Items.TryGetValue(m.ItemUid, out var it) || it.Container != 0 || m.Count < 1 || m.Count > it.Count)
            { TradeResult(p, TradeCode.Untradeable); return; }
            if (!SocialRules.Tradeable(_data.Items.TryGetValue(it.ItemId, out var d) ? d : null) || it.JewelUsed > 0) { TradeResult(p, TradeCode.Untradeable); return; }   // s_00147
            if (s.Items.Any(kv => kv.Key != m.Slot && kv.Value.Uid == m.ItemUid)) { TradeResult(p, TradeCode.Untradeable); return; }   // 같은 칸 두 번 (복제 방지)
            s.Items[m.Slot] = (m.ItemUid, m.Count);
        }
        ResetPartnerAgree(t, p.CharId);
        SendTradeState(t);
    }

    void OnTradeGold(Player p, long gold)
    {
        if (!_trades.TryGetValue(p.CharId, out var t) || t.Committing) return;
        var s = t.Side(p.CharId);
        if (s.Ready || s.Confirmed) { TradeResult(p, TradeCode.Locked); return; }
        if (gold < 0 || gold > SocialRules.TradeGoldMax) { TradeResult(p, TradeCode.GoldLimit); return; }   // s_00154
        if (gold > p.Gold) { TradeResult(p, TradeCode.NoGold); return; }
        s.Gold = gold;
        ResetPartnerAgree(t, p.CharId);
        SendTradeState(t);
    }

    void OnTradeReady(Player p, bool ready)
    {
        if (!_trades.TryGetValue(p.CharId, out var t) || t.Committing) return;
        var s = t.Side(p.CharId);
        if (!ready && s.Confirmed) { TradeResult(p, TradeCode.Locked); return; }   // s_00151 확인 뒤엔 못 바꿈
        s.Ready = ready;
        if (!ready) t.OtherSide(p.CharId).Confirmed = false;
        SendTradeState(t);
    }

    void OnTradeConfirm(Player p)
    {
        if (!_trades.TryGetValue(p.CharId, out var t) || t.Committing) return;
        var s = t.Side(p.CharId); var o = t.OtherSide(p.CharId);
        if (!s.Ready || !o.Ready) return;   // 원작: [확인] 은 양쪽 대기 뒤에만 보임
        s.Confirmed = true;
        SendTradeState(t);
        if (s.Confirmed && o.Confirmed) CommitTrade(t);
    }

    /// <summary>거래 끝 (취소·실패). 창 닫힘 + 잠금 풀기</summary>
    void EndTrade(TradeSession t)
    {
        _trades.Remove(t.A); _trades.Remove(t.B);
        if (Online(t.A) is { } a) a.InvBusy = false;
        if (Online(t.B) is { } b) b.InvBusy = false;
    }

    /// <summary>p 쪽에서 취소 (창 닫기 · 끊김 · 중복 접속). 상대에게 s_01562, 나에게 s_01563</summary>
    void CancelTrade(Player p, TradeCode code)
    {
        if (!_trades.TryGetValue(p.CharId, out var t) || t.Committing) return;
        EndTrade(t);
        TradeResult(p, code, "", closed: true);
        if (Online(t.Partner(p.CharId)) is { } partner && partner != p) TradeResult(partner, code, p.Name, closed: true);
    }

    void TradeTick(DateTime now)
    {
        foreach (var (target, req) in _tradeRequests.Where(kv => kv.Value.Expires < now).ToList())
        {
            _tradeRequests.Remove(target);
            if (Online(req.From) is { } from) TradeResult(from, TradeCode.NoAnswer, Online(target)?.Name ?? "", closed: true);   // s_01579
        }
        foreach (var t in _trades.Values.Distinct().ToList())
        {
            if (t.Committing) continue;
            var a = Online(t.A); var b = Online(t.B);
            if (a == null || b == null) continue;
            if (!TradeNear(a, b))
            {
                EndTrade(t);
                TradeResult(a, TradeCode.TooFarCancel, b.Name, closed: true);   // s_01580
                TradeResult(b, TradeCode.TooFarCancel, a.Name, closed: true);
            }
        }
    }

    static List<TradePlanner.Row> BagRows(Player p) =>
        p.Bag.Select(i => new TradePlanner.Row { Uid = i.Uid, ItemId = i.ItemId, Slot = i.Slot, Count = i.Count, Enhance = i.Enhance, Soul = i.Soul }).ToList();

    static List<TradePlanner.Offer> Offers(TradeSide s) => s.Items.Values.Select(v => new TradePlanner.Offer { Uid = v.Uid, Count = v.Count }).ToList();

    sealed class TradeDone
    {
        public List<ItemSlotInfo> ChangedA = new(), ChangedB = new();
    }

    void CommitTrade(TradeSession t)
    {
        var a = Online(t.A); var b = Online(t.B);
        if (a == null || b == null) { EndTrade(t); return; }
        void Fail(TradeCode forA, TradeCode forB)
        {
            EndTrade(t);
            TradeResult(a, forA, b.Name, closed: true);
            TradeResult(b, forB, a.Name, closed: true);
            _log.LogInformation("거래 실패: {A} ↔ {B} ({CodeA} / {CodeB})", a.Name, b.Name, forA, forB);
        }
        if (!TradeNear(a, b)) { Fail(TradeCode.TooFarCancel, TradeCode.TooFarCancel); return; }
        if (t.SA.Gold > a.Gold) { Fail(TradeCode.NoGold, TradeCode.PartnerNoGold); return; }   // −22 (s_01362 / s_01583)
        if (t.SB.Gold > b.Gold) { Fail(TradeCode.PartnerNoGold, TradeCode.NoGold); return; }
        // 올린 아이템이 지금도 그대로 있는지 + 받을 칸 (메모리 기준 계획 — DB 는 개수 조건으로 한 번 더 확인)
        var plan = TradePlanner.Make(BagRows(a), Offers(t.SA), BagRows(b), Offers(t.SB), id => _data.Items.TryGetValue(id, out var d) ? d : null);
        if (plan.Fail == 3) { Fail(TradeCode.Untradeable, TradeCode.Untradeable); return; }
        if (plan.Fail == 1) { Fail(TradeCode.BagFull, TradeCode.PartnerBagFull); return; }   // −21 (s_01581 / s_01582)
        if (plan.Fail == 2) { Fail(TradeCode.PartnerBagFull, TradeCode.BagFull); return; }

        // 돈: 메모리에서 먼저 (그 사이 주기 저장이 옛 값을 쓰지 않게 — 상점과 같은 규칙). DB 실패면 되돌림
        long ga = t.SA.Gold, gb = t.SB.Gold;
        a.Gold = a.Gold - ga + gb; b.Gold = b.Gold - gb + ga;
        long goldA = a.Gold, goldB = b.Gold, idA = a.CharId, idB = b.CharId;
        t.Committing = true;
        RunDb(a, "trade", async (c, tx) =>
        {
            var done = new TradeDone();
            // 1. 빼기 (양쪽 먼저 — 칸이 비어야 받는 쪽 새 칸이 겹치지 않음)
            foreach (var (side, other, removals) in new[] { (idA, idB, plan.A.Removals), (idB, idA, plan.B.Removals) })
                foreach (var r in removals)
                    await TakeFromBag(c, tx, side, r.Uid, r.ItemId, r.NewCount + r.Removed, r.Removed, TradeLogReason, other);
            // 2. 받기
            foreach (var (side, other, adds, changed) in new[] { (idA, idB, plan.A.Adds, done.ChangedA), (idB, idA, plan.B.Adds, done.ChangedB) })
                foreach (var add in adds)
                {
                    long uid = add.Uid;
                    if (uid == 0)
                        uid = await c.ExecuteScalarAsync<long>(
                            "INSERT INTO character_item (char_id, item_id, container, slot, count, enhance, soul) VALUES (@side, @itemId, 0, @slot, @count, @enhance, @soul); SELECT LAST_INSERT_ID();",
                            new { side, itemId = add.ItemId, slot = add.Slot, count = add.NewCount, enhance = add.Enhance, soul = add.Soul }, tx);
                    else
                    {
                        int n = await c.ExecuteAsync("UPDATE character_item SET count = @count WHERE item_uid = @uid AND char_id = @side AND container = 0 AND count = @old",
                            new { count = add.NewCount, uid, side, old = add.NewCount - add.Added }, tx);
                        if (n != 1) throw new InvalidOperationException($"거래 받기 칸 {uid} 개수가 예상과 다름");
                    }
                    await InsertLog(c, tx, side, uid, add.ItemId, add.Added, TradeLogReason, other);
                    changed.Add(new ItemSlotInfo { ItemUid = uid, ItemId = add.ItemId, Container = 0, Slot = (short)add.Slot, Count = add.NewCount, Enhance = add.Enhance, Soul = add.Soul });
                }
            // 3. 돈 (메모리 값 그대로)
            await c.ExecuteAsync("UPDATE `character` SET gold = @goldA WHERE char_id = @idA", new { goldA, idA }, tx);
            await c.ExecuteAsync("UPDATE `character` SET gold = @goldB WHERE char_id = @idB", new { goldB, idB }, tx);
            return done;
        },
        (ok, result) =>
        {
            _trades.Remove(idA); _trades.Remove(idB);
            var pa = Online(idA) == a ? a : null; var pb = Online(idB) == b ? b : null;
            a.InvBusy = false; b.InvBusy = false;
            if (!ok)
            {
                a.Gold = a.Gold + ga - gb; b.Gold = b.Gold + gb - ga;
                _log.LogError("거래 DB 실패: {A} ↔ {B} — 돈 되돌림, 아이템 그대로", idA, idB);
                if (pa != null) TradeResult(pa, TradeCode.DbError, b.Name, closed: true);
                if (pb != null) TradeResult(pb, TradeCode.DbError, a.Name, closed: true);
                return;
            }
            var done = (TradeDone)result!;
            foreach (var (p, removals, changed, gotGold, gaveGold, partner) in new[]
                     { (a, plan.A.Removals, done.ChangedA, gb, ga, b), (b, plan.B.Removals, done.ChangedB, ga, gb, a) })
            {
                var delta = new S2C_InventoryDelta { Reason = InventoryReason.Trade };
                foreach (var r in removals) ApplyTakeMemory(p, r.Uid, r.NewCount, delta);
                foreach (var it in changed)
                {
                    p.Items[it.ItemUid] = InvItem.From(it);
                    delta.Removed.Remove(it.ItemUid);
                    delta.Changed.RemoveAll(x => x.ItemUid == it.ItemUid);
                    delta.Changed.Add(it);
                }
                if (Online(p.CharId) != p) continue;
                if (delta.Changed.Count > 0 || delta.Removed.Count > 0) p.Session.Send(delta);
                if (gotGold != gaveGold) p.Session.Send(new S2C_GoldDelta { Delta = gotGold - gaveGold, Gold = p.Gold });
                TradeResult(p, TradeCode.Done, partner.Name, closed: true);   // s_02068 거래가 완료되었습니다.
            }
            _log.LogInformation("거래 완료: {A} ({ItemsA}개 · {GoldA}원) ↔ {B} ({ItemsB}개 · {GoldB}원)",
                a.Name, plan.A.Removals.Count, ga, b.Name, plan.B.Removals.Count, gb);
        });
    }
}
