using System;
using System.Collections.Generic;
using System.Linq;
using GhostX.Shared.Data;
using GhostX.Shared.Net;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 레벨을 내린 캐릭터의 퀘스트를 새 레벨에 맞게 되돌리기 (2026-12-04 사용자 지시 — CHAR_LEVEL_ADJUST 후속, server_command CHAR_QUEST_LEVEL_FIX · migration 038).
    /// 「진행 중인 퀘스트들도 레벨에 맞게 조정 … 이미 완료된 거는 보상은 회수 못하지만, 퀘스트는 안 깬 것처럼 … 다시 레벨 되면 퀘스트 받거나 수락해서 깰 수 있게」
    /// + 추가 지시 「보상 중 아이템 같은 건 회수해도 됨」(EXP · 원은 회수 안 함).
    /// 원작엔 레벨이 내려가는 일이 없어 원작 규칙에 가장 가까운 처리로 정함 (01.Rebuild/00.설계/미션별_적정_레벨.md §7):
    ///   - 대상(직접): 수락 레벨(req_level) &gt; 새 레벨 — 원작 수락 조건 −15 「적합한 레벨이 아닙니다」(QuestRules.CanAccept)로 지금은 받을 수 없는 퀘스트.
    ///       완료 비트 → 끔 · 진행 3 · 달성 4 · 실패 5 줄 → 지움(받기 전 상태 — 진행 수 · 시간 제한 같이 사라짐) · 전화 온 기록 2 줄 → 지움(레벨이 되면 원래 조건대로 다시 전화).
    ///       퀘스트 포기(22 §4-9)와 달리 휴대폰 퀘스트도 상태 2 로 남기지 않음 — 그 레벨에선 받을 수 없어 휴대폰 창에 「받을 수 없는 제안」이 남기 때문.
    ///       드롭 수집(type 2)은 가방 아이템이 아니라 진행 수라(GameWorld.Quest.cs) 따로 지울 퀘스트 아이템 없음.
    ///   - 연쇄: 선행(req_quest)이나 진행 조건(pro_quest)이 되돌려진 퀘스트(완료 · 진행 · 전화 온 기록)도 되돌림 — 끝날 때까지 반복.
    ///   - 기간 한정 이벤트 퀘스트(quests.csv event, QA-57)는 새로 받을 수 없어 되돌리지 않음(되돌리면 영영 못 깸).
    ///   - 정의가 데이터에 없는 기록은 건드리지 않음(QuestOnJoin 과 같은 규칙 — 로그만).
    ///   - 미션: 게임 안 「클리어」 판정은 클리어 퀘스트(okquest) 완료(MissionFlowRules.Cleared)라 그 퀘스트가 되돌려지면 다시 깨야 함.
    ///     character_mission(클리어 수 · 퍼펙트 보상 받은 칸 · 랭킹)은 그대로 — 퍼펙트 보상 · 칭호를 두 번 받지 않게.
    ///   - 보상 아이템 회수(PlanReclaim): 완료 기록을 지운 퀘스트의 보상 아이템만, 지급 기록(item_log 70 · ref = 퀘스트) 기준.
    /// </summary>
    public static class QuestLevelFixRules
    {
        public enum Kind { Done, Active, Offered }

        public sealed class Revert
        {
            public int QuestId;
            public Kind Kind;
            /// <summary>되돌리기 전 상태 (Active · Offered — 원작 상태값)</summary>
            public QuestState State;
            public string Why = "";
        }

        public sealed class Plan
        {
            public readonly List<Revert> Reverts = new List<Revert>();
            /// <summary>새 완료 비트셋 (바뀐 게 없으면 원래 배열 사본)</summary>
            public byte[] Bits = Array.Empty<byte>();
            /// <summary>클리어 퀘스트(okquest)가 되돌려진 미션 — 다시 깨야 다시 돌기 · 보스 바로 입장 (결과 문구용)</summary>
            public readonly List<int> MissionsReopened = new List<int>();
            /// <summary>입장 조건 퀘스트(limit)가 되돌려진 미션 — 그 퀘스트를 다시 깨야 시티맵에서 열림</summary>
            public readonly List<int> MissionsRelocked = new List<int>();
            public IEnumerable<int> DoneIds => Reverts.Where(r => r.Kind == Kind.Done).Select(r => r.QuestId);
        }

        /// <summary>새 레벨로는 받을 수 없는 퀘스트인지 (수락 레벨 — 원작 −15)</summary>
        public static bool TooHigh(QuestDef q, int level) => q.ReqLevel > level;

        /// <summary>
        /// 되돌릴 계획. rows = character_quest 줄(퀘스트 → 원작 상태값 2 · 3 · 4 · 5). 정의 없는 퀘스트는 unknown 으로 알려 주고 건드리지 않음.
        /// </summary>
        public static Plan Make(GameData d, int level, byte[] bits, IReadOnlyDictionary<int, QuestState> rows, Action<int>? unknown = null)
        {
            if (level < 1) throw new ArgumentOutOfRangeException(nameof(level));
            bits ??= Array.Empty<byte>();
            var p = new Plan { Bits = (byte[])bits.Clone() };
            var done = new SortedSet<int>();
            for (int i = 0; i < bits.Length * 8; i++)
                if ((bits[i >> 3] & (1 << (i & 7))) != 0) done.Add(i + 1);

            var all = new SortedSet<int>(done);
            foreach (var k in rows.Keys) all.Add(k);
            var why = new Dictionary<int, string>();
            foreach (var id in all)
            {
                if (!d.Quests.TryGetValue(id, out var q)) { unknown?.Invoke(id); continue; }
                if (q.Event) continue;   // 기간 한정 이벤트 퀘스트(QA-57)는 새로 받을 수 없어 되돌리면 영영 못 깸 → 그대로
                if (TooHigh(q, level)) why[id] = $"수락 레벨 {q.ReqLevel} > {level}";
            }
            bool changed = true;
            while (changed)
            {
                changed = false;
                foreach (var id in all)
                {
                    if (why.ContainsKey(id) || !d.Quests.TryGetValue(id, out var q) || q.Event) continue;
                    if (q.ReqQuest != 0 && why.ContainsKey(q.ReqQuest)) { why[id] = $"선행 퀘스트 {q.ReqQuest} 되돌림 연쇄"; changed = true; }
                    else if (q.ProQuest != 0 && why.ContainsKey(q.ProQuest)) { why[id] = $"진행 조건 퀘스트 {q.ProQuest} 되돌림 연쇄"; changed = true; }
                }
            }

            foreach (var kv in why)
            {
                int id = kv.Key;
                if (done.Contains(id))
                {
                    p.Reverts.Add(new Revert { QuestId = id, Kind = Kind.Done, Why = kv.Value });
                    int i = id - 1;
                    p.Bits[i >> 3] &= (byte)~(1 << (i & 7));
                }
                // 완료 비트와 진행 줄이 같이 있을 수 있음 (반복 퀘스트 다시 받기) → 둘 다 정리
                if (rows.TryGetValue(id, out var st))
                    p.Reverts.Add(new Revert { QuestId = id, Kind = st == QuestState.Available ? Kind.Offered : Kind.Active, State = st, Why = kv.Value });
            }
            p.Reverts.Sort((a, b) => a.QuestId != b.QuestId ? a.QuestId.CompareTo(b.QuestId) : a.Kind.CompareTo(b.Kind));

            var doneGone = new HashSet<int>(p.DoneIds);
            foreach (var m in d.Missions.Values.OrderBy(m => m.Id))
            {
                if (m.OkQuest != 0 && doneGone.Contains(m.OkQuest)) p.MissionsReopened.Add(m.Id);
                if (m.LimitQuest > 0 && doneGone.Contains(m.LimitQuest)) p.MissionsRelocked.Add(m.Id);
            }
            return p;
        }

        // ------------------------------------------------------------------ 보상 아이템 회수

        /// <summary>지급 기록 한 줄 (item_log reason 70, ref = 퀘스트, delta &gt; 0)</summary>
        public readonly struct Grant
        {
            public readonly int QuestId; public readonly long ItemUid; public readonly int ItemId; public readonly int Count;
            public Grant(int questId, long itemUid, int itemId, int count) { QuestId = questId; ItemUid = itemUid; ItemId = itemId; Count = count; }
        }

        /// <summary>
        /// 지금 가진 칸. Modified = 받은 뒤 손댄 흔적(강화 · 요혼 충전 · 요괴병기 레벨/경험치/이름/스킬 · 증폭옥 사용 · 퀘스트 고정 속성이 아닌 옵션 · 리매 강화) — 겹치지 않는 아이템에서만 봄
        /// </summary>
        public sealed class Holding
        {
            public long ItemUid; public int ItemId; public byte Container; public short Slot; public int Count; public bool Modified;
        }

        public sealed class Take
        {
            public int QuestId; public long ItemUid; public int ItemId; public byte Container; public int Count;
            /// <summary>뺀 뒤 남는 개수 (0 = 칸 지움)</summary>
            public int Left;
            /// <summary>지급 기록 칸이 아닌 같은 아이템 칸에서 뺌 (겹치는 아이템 — 기록 칸이 합쳐지거나 다른 칸으로 옮겨짐)</summary>
            public bool OtherStack;
        }

        public sealed class Skip
        {
            public int QuestId; public int ItemId; public int Count; public long ItemUid; public string Why = "";
            /// <summary>사용자 결정이 필요한 건너뜀 (장착 중 · 손댄 장비) — 그 밖은 이미 써서 없음 등 그냥 건너뜀</summary>
            public bool NeedsDecision;
        }

        public sealed class ReclaimPlan
        {
            public readonly List<Take> Takes = new List<Take>();
            public readonly List<Skip> Skips = new List<Skip>();
            /// <summary>지급 기록이 없어 퀘스트 데이터 보상으로 판단한 퀘스트 (결과 문구에 밝힘)</summary>
            public readonly List<int> NoLogQuests = new List<int>();
        }

        public const byte ContBag = 0, ContEquip = 1, ContStorage = 2;

        /// <summary>회수할 수 있는 자리: 가방 · 창고 · 요괴병기 보관 (장착 칸 1 · 증폭옥 칸 4 는 아님)</summary>
        public static bool Reclaimable(byte container) => container == ContBag || container == ContStorage || container == ArmMenuRules.BankContainer;

        public static string Where(byte container) => container switch
        {
            ContBag => "가방", ContEquip => "장착", ContStorage => "창고", ArmMenuRules.BankContainer => "요괴병기 보관", JewelRules.Container => "증폭옥 칸", _ => $"칸 {container}",
        };

        /// <summary>
        /// 완료 기록을 지운 퀘스트(quests)의 보상 아이템 회수 계획 (사용자 추가 지시 12-04).
        ///   - 지급 기록(grants) 기준. 기록이 하나도 없는 퀘스트는 퀘스트 데이터 보상으로 판단(선택 보상이면 무엇을 골랐는지 몰라 건너뜀) — NoLogQuests 로 알림.
        ///   - 겹치는 아이템: 기록 칸 먼저, 모자라면 같은 아이템의 다른 가방 · 창고 칸 (같은 물건이라 칸이 합쳐지거나 옮겨진 것과 구분 못 함).
        ///   - 겹치지 않는 아이템: 기록 칸 그 하나만 (기록 없으면 같은 아이템 칸 하나). 장착 중이면 회수 안 함 · 손댄 흔적(Modified)이 있으면 회수 안 함 — 둘 다 결정 필요로 보고.
        ///   - 없으면(이미 써서 · 팔아서 · 재료로 써서) 그만큼 건너뜀 — 빚(음수)을 만들지 않음.
        /// </summary>
        public static ReclaimPlan PlanReclaim(GameData d, IEnumerable<int> quests, IReadOnlyList<Grant> grants, IReadOnlyList<Holding> holdings)
        {
            var r = new ReclaimPlan();
            var left = holdings.ToDictionary(h => h.ItemUid, h => h.Count);
            var byUid = holdings.ToDictionary(h => h.ItemUid);
            foreach (var qid in quests.Distinct().OrderBy(x => x))
            {
                var mine = grants.Where(g => g.QuestId == qid && g.Count > 0).ToList();
                if (mine.Count == 0 && d.Quests.TryGetValue(qid, out var q) && q.Rewards.Count > 0)
                {
                    if (q.SelCount > 0 && q.SelCount < q.Rewards.Count)
                    {
                        foreach (var w in q.Rewards)
                            r.Skips.Add(new Skip { QuestId = qid, ItemId = w.ItemId, Count = w.Count, Why = $"지급 기록 없음 · 선택 보상({q.SelCount}/{q.Rewards.Count}개)이라 무엇을 받았는지 모름" });
                        continue;
                    }
                    r.NoLogQuests.Add(qid);
                    mine = q.Rewards.Select(w => new Grant(qid, 0, w.ItemId, w.Count)).ToList();
                }
                foreach (var g in mine)
                {
                    bool stack = d.Items.TryGetValue(g.ItemId, out var idef) && idef.Stack > 1;
                    int need = g.Count;
                    var cands = new List<Holding>();
                    if (g.ItemUid != 0 && byUid.TryGetValue(g.ItemUid, out var own) && own.ItemId == g.ItemId) cands.Add(own);
                    if (stack)
                        cands.AddRange(holdings.Where(h => h.ItemId == g.ItemId && h.ItemUid != g.ItemUid && Reclaimable(h.Container))
                                               .OrderBy(h => h.Container).ThenBy(h => h.Slot));
                    else if (g.ItemUid == 0)
                    {
                        // 기록 없는 겹치지 않는 아이템 — 같은 아이템 칸 하나 (아직 안 고른 것 · 회수 가능한 자리 · 손 안 댄 것 먼저)
                        var one = holdings.Where(h => h.ItemId == g.ItemId && left[h.ItemUid] > 0)
                                          .OrderBy(h => Reclaimable(h.Container) ? 0 : 1).ThenBy(h => h.Modified ? 1 : 0).ThenBy(h => h.ItemUid).FirstOrDefault();
                        if (one != null) cands.Add(one);
                    }
                    foreach (var h in cands)
                    {
                        if (need <= 0) break;
                        int have = left[h.ItemUid];
                        if (have <= 0) continue;
                        if (!Reclaimable(h.Container))
                        {
                            r.Skips.Add(new Skip { QuestId = qid, ItemId = g.ItemId, Count = Math.Min(need, have), ItemUid = h.ItemUid, NeedsDecision = true,
                                Why = h.Container == ContEquip ? "장착 중 — 회수 안 함 (결정 필요)" : $"{Where(h.Container)}에 있음 — 회수 안 함 (결정 필요)" });
                            left[h.ItemUid] = have - Math.Min(need, have);
                            need -= Math.Min(need, have);
                            continue;
                        }
                        if (!stack && h.Modified)
                        {
                            r.Skips.Add(new Skip { QuestId = qid, ItemId = g.ItemId, Count = 1, ItemUid = h.ItemUid, NeedsDecision = true, Why = "받은 뒤 강화 · 성장 · 옵션이 바뀜 — 회수 안 함 (결정 필요)" });
                            need = 0;
                            break;
                        }
                        int take = Math.Min(need, have);
                        left[h.ItemUid] = have - take;
                        need -= take;
                        var t = r.Takes.FirstOrDefault(x => x.ItemUid == h.ItemUid && x.QuestId == qid);
                        if (t != null) { t.Count += take; t.Left = have - take; }
                        else r.Takes.Add(new Take { QuestId = qid, ItemUid = h.ItemUid, ItemId = g.ItemId, Container = h.Container, Count = take, Left = have - take, OtherStack = h.ItemUid != g.ItemUid });
                    }
                    if (need > 0)
                        r.Skips.Add(new Skip { QuestId = qid, ItemId = g.ItemId, Count = need, ItemUid = g.ItemUid, Why = "가진 것 없음 (이미 써서 · 팔아서 · 재료로 써서) — 건너뜀" });
                }
            }
            return r;
        }
    }
}
