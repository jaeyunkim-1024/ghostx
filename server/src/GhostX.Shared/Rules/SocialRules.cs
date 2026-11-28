using System;
using System.Collections.Generic;
using System.Linq;
using GhostX.Shared.Data;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 플레이어끼리 기능 규칙 (거래 · 친구 · 쪽지 · 마켓 · 크루). 근거 01.Rebuild/03.원작_동작_분석/26-거래_친구_마켓_크루.md.
    /// "원작" = 원작 자료·exe 로 확인한 값, "결정 필요" = 원작 숫자 없음 → 원작과 가장 비슷한 쪽으로 정한 값 (§8).
    /// </summary>
    public static class SocialRules
    {
        // ---- 거래 (deal.xml) ----
        /// <summary>원작: 신청 거리 20 초과면 s_00652 (exe 0x79ae2b fcomp [0x839d08]=20)</summary>
        public const float TradeRange = 20f;
        /// <summary>원작: 한쪽 6칸 (SPR_MINE1~6)</summary>
        public const int TradeSlots = 6;
        /// <summary>원작: "한번에 100억원까지 거래할 수 있습니다." (s_00154)</summary>
        public const long TradeGoldMax = 10_000_000_000L;
        /// <summary>결정 필요: 거래·친구·크루 초대 응답 시간 (원작 숫자 없음 → 리메이크 파티 초대 30초와 같게)</summary>
        public const int AnswerSeconds = 30;

        // ---- 친구 (phone_message 친구 탭) ----
        /// <summary>원작: 기본 그룹 "친구" 는 삭제 불가 (s_01306)</summary>
        public const string DefaultGroup = "친구";
        /// <summary>원작: 그룹은 10개까지 (s_01304) — 기본 그룹 포함으로 셈 (추정)</summary>
        public const int FriendGroupMax = 10;
        /// <summary>결정 필요: 친구 수 상한 (원작 숫자 없음, s_01319 만 있음)</summary>
        public const int FriendMax = 50;

        // ---- 쪽지 (phone_msgtab31/32) ----
        /// <summary>결정 필요: 쪽지함 크기 (원작 숫자 없음, s_02001 만 있음)</summary>
        public const int MailBoxMax = 50;
        /// <summary>결정 필요: 쪽지 글자 수 (원작 숫자 없음)</summary>
        public const int MailTextMax = 200;
        /// <summary>결정 필요: 아이템 첨부 수수료 (원작 숫자 없음, s_02002 만 있음) — 0 이면 −10 은 안 남</summary>
        public const long MailAttachFee = 0;
        /// <summary>원작: 글만 = 수신 3일 뒤 자동 삭제 (s_00394), 아이템 첨부 = 31일 (s_00395 · s_00068)</summary>
        public const int MailTextDays = 3, MailItemDays = 31;

        // ---- 마켓 (market*.xml) ----
        /// <summary>원작: 마켓 시스템 계약 3000원 (s_02022)</summary>
        public const long MarketContractFee = 3000;
        /// <summary>원작: 판매 시작 때 수수료 5% (s_00279 — 특혜 마켓 2% 는 캐쉬라 없음)</summary>
        public const int MarketFeePercent = 5;
        /// <summary>추정: 판매 칸 3 (현황 창 10칸 − 특혜 마켓 "+7" s_00699)</summary>
        public const int MarketSlots = 3;
        /// <summary>원작: 목록 한 쪽 5줄 (LISTITEM1~5)</summary>
        public const int MarketPageSize = 5;
        /// <summary>판매 값 상한 (거래 상한과 같게 — 원작 숫자 없음)</summary>
        public const long MarketPriceMax = TradeGoldMax;

        // ---- 크루 ----
        /// <summary>원작: 창설비용 10만원 (s_00132, 트위너 대사)</summary>
        public const long CrewCreateFee = 100_000;
        /// <summary>원작: 파티원 레벨 10 이상 (s_01260, 트위너 대사 "LV 10 이상")</summary>
        public const int CrewMinLevel = 10;
        /// <summary>원작: "마음이 통하는 파티원 3명" (트위너 대사) — 본인 포함 3명으로 봄 (추정, 파티 최대 4명)</summary>
        public const int CrewMinParty = 3;
        /// <summary>원작: 부크루장 3명까지 (s_01287)</summary>
        public const int CrewSubMasterMax = 3;
        /// <summary>결정 필요: 크루 인원 상한 (원작 숫자 없음, s_01272 만 있음)</summary>
        public const int CrewMaxMembers = 50;
        /// <summary>크루 알림말 글자 수 (원작 숫자 없음 — EDT_MESSAGE 240×60 칸 어림)</summary>
        public const int CrewNoticeMax = 100;

        /// <summary>쪽지 자동 삭제 시각</summary>
        public static DateTime MailExpire(DateTime sentUtc, bool hasItem) => sentUtc.AddDays(hasItem ? MailItemDays : MailTextDays);

        /// <summary>마켓 판매 시작 수수료 (원, 버림) — 개당 값 × 개수 × 5%</summary>
        public static long MarketFee(long unitPrice, int count) => unitPrice <= 0 || count <= 0 ? 0 : unitPrice * count * MarketFeePercent / 100;

        /// <summary>거래·쪽지·마켓에 내놓을 수 있는 아이템 — 가방 아이템만, 요괴병기 제외 (원작 요괴병기는 가방 아이템이 아님 — 18 문서).
        /// 원작 "거래불가" 속성은 items.csv 에 아직 없음 (결정 필요, E 작업자)</summary>
        public static bool Tradeable(ItemDef? def) => def != null && def.Type != ItemType.Weapon;

        public enum NameResult { Ok, Empty, TooLong, Forbidden, BadChar }

        /// <summary>
        /// 크루 이름 (crew_name.xml): 빈 이름 s_00141 · 김 s_00143 · 금지어 s_00144 (원작 list_rejection — 금지어 목록).
        /// 글자 규칙·길이는 원작 숫자 없음 → 요괴병기 이름과 같게 (완성 한글·영어·숫자, 영문 14자·한글 7자).
        /// </summary>
        public static NameResult CheckCrewName(string? name, IEnumerable<string> forbidden)
        {
            if (string.IsNullOrWhiteSpace(name)) return NameResult.Empty;
            int w = 0;
            foreach (var ch in name!)
            {
                if (ch >= '가' && ch <= '힣') w += 2;
                else if ((ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z') || (ch >= '0' && ch <= '9')) w += 1;
                else return NameResult.BadChar;
            }
            if (w > 14) return NameResult.TooLong;
            return ContainsForbidden(name, forbidden) ? NameResult.Forbidden : NameResult.Ok;
        }

        /// <summary>친구 그룹 이름: 빈 이름 s_00369. 길이 원작 숫자 없음 → 16자 (DB 열)</summary>
        public static bool GroupNameOk(string? name) => !string.IsNullOrWhiteSpace(name) && name!.Trim().Length <= 16;

        /// <summary>원작 list_rejection 은 "들어가면 안 되는 말" — 대소문자 무시 부분 일치 (추정: 원작 판정 방식 미확인)</summary>
        public static bool ContainsForbidden(string text, IEnumerable<string> forbidden)
        {
            if (string.IsNullOrEmpty(text)) return false;
            foreach (var w in forbidden)
                if (w.Length > 0 && text.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        /// <summary>쪽지·채팅 글 정리 (제어 문자 빼고 앞뒤 공백 정리)</summary>
        public static string CleanText(string? text) =>
            new string((text ?? "").Where(ch => !char.IsControl(ch) || ch == '\n').ToArray()).Trim();
    }

    /// <summary>
    /// 거래 칸 계획 — 두 가방에서 내놓은 것을 빼고(먼저), 받는 것을 넣음(겹침 먼저 → 빈 칸, BagPlanner 와 같은 규칙).
    /// 서버는 이 계획 그대로 DB 트랜잭션 하나로 반영한다 (중복·복제 방지: 빼기 UPDATE 에 count 조건).
    /// </summary>
    public static class TradePlanner
    {
        public sealed class Row
        {
            public long Uid { get; set; }
            public int ItemId { get; set; }
            public int Slot { get; set; }
            public int Count { get; set; }
            public byte Enhance { get; set; }
            public int Soul { get; set; }
        }

        public sealed class Offer
        {
            public long Uid { get; set; }
            public int Count { get; set; }
        }

        /// <summary>한쪽 결과: 빼기(Uid → 남는 개수, 0 = 칸 지움) · 받기(기존 칸 새 개수 또는 새 칸)</summary>
        public sealed class SidePlan
        {
            public List<(long Uid, int ItemId, int NewCount, int Removed)> Removals { get; } = new List<(long, int, int, int)>();
            /// <summary>Uid 0 = 새 칸. Added = 이번에 들어온 양 (item_log)</summary>
            public List<(long Uid, int ItemId, int Slot, int NewCount, int Added, byte Enhance, int Soul)> Adds { get; } =
                new List<(long, int, int, int, int, byte, int)>();
        }

        public sealed class Plan
        {
            public SidePlan A { get; } = new SidePlan();
            public SidePlan B { get; } = new SidePlan();
            /// <summary>0 = 가능, 1 = A 가방 부족, 2 = B 가방 부족, 3 = 내놓은 아이템이 없거나 모자람(복제 시도 포함)</summary>
            public int Fail { get; set; }
        }

        public static Plan Make(IList<Row> bagA, IList<Offer> offerA, IList<Row> bagB, IList<Offer> offerB, Func<int, ItemDef?> def)
        {
            var plan = new Plan();
            // 1. 빼기 — 같은 칸을 두 번 내놓으면 합쳐서 셈 (복제 방지)
            var simA = Remove(bagA, offerA, plan.A, out var givenA);
            var simB = Remove(bagB, offerB, plan.B, out var givenB);
            if (simA == null || simB == null) { plan.Fail = 3; return plan; }
            // 2. 받기
            if (!Add(simB, givenA, plan.B, def)) { plan.Fail = 2; return plan; }
            if (!Add(simA, givenB, plan.A, def)) { plan.Fail = 1; return plan; }
            return plan;
        }

        static List<Row>? Remove(IList<Row> bag, IList<Offer> offers, SidePlan side, out List<Row> given)
        {
            given = new List<Row>();
            var sim = bag.Select(r => new Row { Uid = r.Uid, ItemId = r.ItemId, Slot = r.Slot, Count = r.Count, Enhance = r.Enhance, Soul = r.Soul }).ToList();
            foreach (var g in offers.Where(o => o.Count > 0).GroupBy(o => o.Uid))
            {
                int count = g.Sum(o => o.Count);
                var row = sim.FirstOrDefault(r => r.Uid == g.Key);
                if (row == null || count > row.Count) return null;
                row.Count -= count;
                side.Removals.Add((row.Uid, row.ItemId, row.Count, count));
                given.Add(new Row { Uid = row.Uid, ItemId = row.ItemId, Count = count, Enhance = row.Enhance, Soul = row.Soul });
            }
            sim.RemoveAll(r => r.Count <= 0);
            return sim;
        }

        static bool Add(List<Row> sim, List<Row> incoming, SidePlan side, Func<int, ItemDef?> def)
        {
            long pseudo = -1;
            var touched = new Dictionary<long, int>();   // 기존 칸 uid → 이번에 더한 양
            foreach (var g in incoming)
            {
                var d = def(g.ItemId);
                if (d == null) return false;
                int stack = Math.Max(1, d.Stack);
                int left = g.Count;
                bool plain = g.Enhance == 0 && g.Soul == 0;   // 강화·충전된 것은 겹치지 않음
                if (stack > 1 && plain)
                {
                    foreach (var r in sim.Where(r => r.ItemId == g.ItemId && r.Count < stack && r.Enhance == 0 && r.Soul == 0).OrderBy(r => r.Slot))
                    {
                        int add = Math.Min(stack - r.Count, left);
                        r.Count += add; left -= add;
                        touched[r.Uid] = (touched.TryGetValue(r.Uid, out var t) ? t : 0) + add;
                        if (left == 0) break;
                    }
                }
                var used = new HashSet<int>(sim.Select(r => r.Slot));
                for (int i = 0; i < BagPlanner.BagSlots && left > 0; i++)
                {
                    if (used.Contains(i)) continue;
                    int add = Math.Min(stack, left);
                    var nr = new Row { Uid = pseudo--, ItemId = g.ItemId, Slot = i, Count = add, Enhance = g.Enhance, Soul = g.Soul };
                    sim.Add(nr); used.Add(i);
                    touched[nr.Uid] = add;
                    left -= add;
                }
                if (left > 0) return false;
            }
            foreach (var kv in touched)
            {
                var r = sim.First(x => x.Uid == kv.Key);
                side.Adds.Add((r.Uid > 0 ? r.Uid : 0, r.ItemId, r.Slot, r.Count, kv.Value, r.Enhance, r.Soul));
            }
            return true;
        }
    }
}
