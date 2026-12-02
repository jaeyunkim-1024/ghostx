using System.Collections.Generic;
using System.Linq;
using GhostX.Shared.Data;
using GhostX.Shared.Net;

namespace GhostX.Shared.Rules
{
    /// <summary>미션 퀘스트 흐름 이동이 판정되는 때 (서버 GameWorld.MissionFlow)</summary>
    public enum MissionFlowStage
    {
        /// <summary>수락 → 목표 맵이 필요</summary>
        Accepted,
        /// <summary>목표 달성 → 완료 NPC 맵이 필요 (휴대폰 · 자동 완료면 다음 퀘스트 받는 맵)</summary>
        Achieved,
        /// <summary>완료 → 다음 퀘스트(link_quest, 없으면 이 퀘스트가 선행인 퀘스트) 받는 맵이 필요</summary>
        Completed,
    }

    /// <summary>
    /// 미션 안 막다른 방 · 끊긴 방 · 「미궁」 방 이어 가기 (C2 2026-11-29, 메인 결정 1).
    /// 원작 자료(맵 xml 출구 · list_minimap_cfg route · list_mission · 퀘스트 · 이벤트 장면)에는 출구 없는 방(보스 방 1011 · 「미궁」 915 · 회관 내부 240240 …)에서
    /// 다음 방으로 가는 길이 없다 → 원작은 서버가 맵 입장 패킷으로 옮긴 것으로 보고(**추정**), 원작 퀘스트 흐름에 가장 가까운 규칙을 데이터로 정함:
    /// 퀘스트가 다음에 필요로 하는 방(목표 맵 · 완료 NPC 맵 · 다음 퀘스트 받는 맵) 중 어느 것도 지금 방에서 출구로 닿지 않으면 그 방(끊긴 구역이면 구역 입구)으로 옮긴다.
    /// 미션별 하드코딩 없음. 근거 · 미션마다 결과 01.Rebuild/03.원작_동작_분석/C2-미션_출구_방이어가기.md §2
    /// </summary>
    public static class MissionFlowRules
    {
        /// <summary>방 from 에서 출구(mission_maps exits = 원작 route + 규칙 출구)로 닿는 같은 미션 방 (from 포함). 조립 여부는 안 봄</summary>
        public static HashSet<int> Reachable(MissionDef m, int from)
        {
            var seen = new HashSet<int> { from };
            var stack = new Stack<int>();
            stack.Push(from);
            while (stack.Count > 0)
            {
                var here = m.MapOf(stack.Pop());
                if (here == null) continue;
                foreach (var to in here.Exits.Values)
                    if (m.MapOf(to) != null && seen.Add(to)) stack.Push(to);
            }
            return seen;
        }

        /// <summary>
        /// target 으로 옮길 때 실제 도착 방: 시작 맵에서 출구로 닿는 방이면 그 방 그대로, 끊긴 구역(mission_maps link "연결 없음")이면 그 구역 입구 방
        /// (target 에 닿는 "연결 없음" 방 중 출구 수가 가장 적게 걸리는 방 — 예 미션 9 90149 → 90145). 걸어서 그 구역을 지나가게 (원작 방 순서 유지)
        /// </summary>
        public static int EntryFor(MissionDef m, int target)
        {
            if (m.Maps.Count == 0 || Reachable(m, m.StartMap).Contains(target)) return target;
            int best = target, bestDist = int.MaxValue;
            foreach (var root in m.Maps.Where(x => x.Link == "연결 없음"))
            {
                int d = Distance(m, root.MapId, target);
                if (d >= 0 && d < bestDist) { best = root.MapId; bestDist = d; }
            }
            return best;
        }

        static int Distance(MissionDef m, int from, int to)
        {
            var dist = new Dictionary<int, int> { [from] = 0 };
            var q = new Queue<int>();
            q.Enqueue(from);
            while (q.Count > 0)
            {
                int u = q.Dequeue();
                if (u == to) return dist[u];
                var here = m.MapOf(u);
                if (here == null) continue;
                foreach (var v in here.Exits.Values)
                    if (m.MapOf(v) != null && !dist.ContainsKey(v)) { dist[v] = dist[u] + 1; q.Enqueue(v); }
            }
            return -1;
        }

        /// <summary>그 단계에서 퀘스트가 필요로 하는 같은 미션 방 (앞쪽이 우선). 비면 이동 판정 없음</summary>
        public static List<int> QuestTargets(GameData d, MissionDef m, QuestDef q, MissionFlowStage stage)
        {
            var list = new List<int>();
            switch (stage)
            {
                case MissionFlowStage.Accepted:
                    foreach (var o in q.Objectives) ObjectiveRooms(d, m, q, o, list);
                    break;
                case MissionFlowStage.Achieved:
                    if (q.Id == m.OkQuest && (q.FinishPhone || q.FinishAuto)) return list;   // 클리어 퀘스트를 휴대폰 · 자동으로 완료 = 미션 클리어 (이동 없음)
                    if (!q.FinishPhone && !q.FinishAuto) list.Add(NpcMap(d, q.FinishNpc));
                    else return QuestTargets(d, m, q, MissionFlowStage.Completed);
                    break;
                case MissionFlowStage.Completed:
                    if (q.Id == m.OkQuest) return list;   // 미션 클리어 → 결과 · ok_map 귀환 (GameWorld.Mission)
                    foreach (var n in NextQuests(d, q))
                    {
                        list.Add(n.ActivateMap);
                        // 이슈 #35 (사용자 확정 12-02): 전화 수락(AcceptPhone)이면 받는 곳 = 전화 오는 방(activate_map)뿐 — 수락 NPC 맵(전화를 거는 사람이 서 있는 곳)은
                        // 필요한 방이 아님. 넣으면 그 맵이 출구로 닿는 방에서 옮기지 않아 전화가 안 옴(미션 13 279 → 280 전화 방 131325). ArrivalTarget · ReplayRoute 와 같은 규칙
                        if (!n.AcceptPhone) list.Add(NpcMap(d, n.AcceptNpc));
                    }
                    break;
            }
            return list.Where(x => x != 0 && m.MapOf(x) != null).Distinct().ToList();
        }

        /// <summary>목표 한 칸이 필요로 하는 같은 미션 방을 list 에 더함 (미션 밖 방도 들어갈 수 있음 — 부르는 쪽이 m.MapOf 로 거름)</summary>
        internal static void ObjectiveRooms(GameData d, MissionDef m, QuestDef q, QuestObjectiveDef o, List<int> list)
        {
            switch (o.Type)
            {
                case 1: case 11: case 2:   // 처치 · 드롭 수집 — 그 몬스터가 서 있는 방 (spawns.csv = 조립된 맵의 원작 배치)
                    foreach (var s in d.Spawns)
                        if (m.MapOf(s.MapId) != null && d.Monsters.TryGetValue(s.MonsterId, out var md) && QuestRules.MonsterMatches(q, o.Code, md)) list.Add(s.MapId);
                    break;
                case 6: list.Add(o.Code); break;   // 지정 맵의 아무 몬스터
                case 3: list.Add(NpcMap(d, o.Code)); break;   // NPC 대화
                case 4: list.AddRange(q.TriggerPoints.Where(t => t.Code == o.Code && t.HasPos).Select(t => t.MapId)); break;   // 조사
            }
        }

        /// <summary>다음 퀘스트 = link_quest (자기 자신 · 없는 번호면 무시), 없으면 이 퀘스트가 선행(req_quest)인 같은 판 퀘스트</summary>
        public static IEnumerable<QuestDef> NextQuests(GameData d, QuestDef q)
        {
            if (q.LinkQuest != 0 && q.LinkQuest != q.Id && d.Quests.TryGetValue(q.LinkQuest, out var link)) return new[] { link };
            return d.Quests.Values.Where(x => x.ReqQuest == q.Id && x.Id != q.Id && x.Phase == q.Phase).OrderBy(x => x.Id);
        }

        internal static int NpcMap(GameData d, int npcId) =>
            d.MissionNpcs.TryGetValue(npcId, out var mn) ? mn.MapId : d.Npcs.TryGetValue(npcId, out var n) ? n.MapId : 0;

        /// <summary>
        /// 퀘스트 단계 변화 뒤 옮길 방 (0 = 안 옮김): 필요한 방이 있고, 지금 방이 아니고, 지금 방에서 출구로 닿는 것이 하나도 없을 때 → 첫 필요한 방의 EntryFor
        /// </summary>
        public static int MoveTarget(GameData d, MissionDef m, int here, QuestDef q, MissionFlowStage stage)
        {
            var need = QuestTargets(d, m, q, stage);
            if (need.Count == 0 || need.Contains(here)) return 0;
            var reach = Reachable(m, here);
            if (need.Any(reach.Contains)) return 0;
            int to = EntryFor(m, need[0]);
            return to == here ? 0 : to;
        }

        /// <summary>
        /// 피드백 #31 (2026-12-01): 방에 도착했을 때(미션 [시작] · 다시 시작 · 출구 · 흐름 이동 · 재접속) 이 미션 줄기 퀘스트(missioncode = 미션)가 필요로 하는 방이
        /// 지금 방에서 출구로 하나도 닿지 않으면 옮길 방 (0 = 안 옮김). 퀘스트 단계가 바뀔 때만 보던 MoveTarget 의 빈틈 — 미션을 포기하고 다시 시작하면
        /// 끊긴 방(60110)에 필요한 퀘스트(122)를 들고 시작 맵에서 출발해 막다른 보스 방(1011)에 갇혔음. 원작 0x582 = 「마지막으로 끝낸 퀘스트 다음부터 이어 함」(30 문서 §13 · §14),
        /// 이어 하는 방으로 옮기는 서버 규칙은 클라에 없음(**추정** — C2 문서 §2-2).
        /// 필요한 방: 진행 중 퀘스트 = 목표 방(Accepted), 달성 = 완료 NPC 방(Achieved). 진행 중 · 달성이 하나도 없으면 지금 받을 수 있는(CanAccept) 줄기 퀘스트의 받는 방.
        /// 하나라도 지금 방이거나 출구로 닿으면 안 옮김 (걸어서 감) — 처음 시작 · 보통 진행은 늘 0.
        /// 보는 방은 미션 입장 방(entryRoom — [시작] · 다시 시작 · 유예 지난 재접속)뿐. 그 밖 방(걸어 다니는 중 · 막다른 보스 방에서 파티를 돕는 중)은 예전 그대로 안 옮김.
        /// </summary>
        public static int ArrivalTarget(GameData d, MissionDef m, int here, int level, QuestRules.IQuestBook book, bool entryRoom)
        {
            if (!entryRoom) return 0;
            if (Cleared(m, book)) return 0;   // 이슈 #2: 클리어한 미션 다시 돌기 = 처음부터 (끊긴 구역은 ReplayMove 가 이어 줌)
            var need = new List<int>();
            bool active = false;
            foreach (var q in d.Quests.Values.Where(x => x.Mission == m.Id).OrderBy(x => x.Id))
            {
                var st = book.StateOf(q.Id);
                if (st == QuestState.Progress) { active = true; need.AddRange(QuestTargets(d, m, q, MissionFlowStage.Accepted)); }
                else if (st == QuestState.Ready) { active = true; need.AddRange(QuestTargets(d, m, q, MissionFlowStage.Achieved)); }
            }
            if (!active)
                foreach (var q in d.Quests.Values.Where(x => x.Mission == m.Id).OrderBy(x => x.Id))
                {
                    if (QuestRules.CanAccept(d, q, level, book) != QuestAcceptResult.Ok) continue;
                    if (m.MapOf(q.ActivateMap) != null) need.Add(q.ActivateMap);
                    if (!q.AcceptPhone && m.MapOf(NpcMap(d, q.AcceptNpc)) != null) need.Add(NpcMap(d, q.AcceptNpc));
                }
            need = need.Where(x => x != 0 && m.MapOf(x) != null).Distinct().ToList();
            if (need.Count == 0 || need.Contains(here)) return 0;
            var reach = Reachable(m, here);
            if (need.Any(reach.Contains)) return 0;
            int to = EntryFor(m, need[0]);
            return to == here ? 0 : to;
        }

        // ------------------------------------------------------------------ 이슈 #2 (2026-12-02): 클리어한 미션 다시 돌기

        /// <summary>
        /// 이 캐릭터가 이 미션을 클리어했는지 = 클리어 퀘스트(okquest) 완료 기록. 1차 미션 45개 okquest 는 모두 반복 퀘스트(22 문서 §2)라
        /// 다시 돌 때 그 퀘스트를 다시 받아 진행 중이어도 클리어로 봄
        /// </summary>
        public static bool Cleared(MissionDef m, QuestRules.IQuestBook book) => m.OkQuest != 0 && book.IsDone(m.OkQuest);

        /// <summary>다시 돌기 처치 계기 하나: Monsters(리메이크 id) 를 그 방에서 Count 마리 잡음</summary>
        public sealed class ReplayKill
        {
            public HashSet<int> Monsters = new HashSet<int>();
            public int Count;
        }

        /// <summary>
        /// 다시 돌기 이동 한 건: 방 From 에서 To 로 (원작 첫 진행 때 퀘스트 Quest 의 Stage 로 서버가 옮겨 주던 이동).
        /// Kills 가 비지 않으면 그 처치를 그 방에서 모두 채웠을 때, 비면 방 도착 뒤
        /// </summary>
        public sealed class ReplayMove
        {
            public int From, To, Quest;
            public MissionFlowStage Stage;
            public List<ReplayKill> Kills = new List<ReplayKill>();
            /// <summary>
            /// 출구가 있는(지나가는) 방의 이동 = 진행마다 한 번 (다시 지나갈 때 또 옮기지 않게 — 막다른 방 이동만 다시 씀).
            /// 그중 도착 계기는 이 진행에서 Visit 방(첫 진행에서 그 전에 거친, From 에서 출구로 닿는 조립된 방)을 다 들른 뒤 —
            /// 원작 첫 진행에서 그 구역 퀘스트를 다 끝내고 그 방에 와서야 받던 순서를 흉내 냄(들어서자마자 옮겨 그 구역을 못 다니는 일이 없게)
            /// </summary>
            public bool Once;
            public HashSet<int> Visit = new HashSet<int>();
            /// <summary>
            /// 이슈 #49 (2026-12-03): 이 이동으로만 닿는 조립된 방 (이 이동을 빼면 다시 돌기로 못 가는 방 — 미션 9 90155 → 90145 = 90145 · 90149 · 1005).
            /// Visit 조건이 있는 이동만 채움. 진행 중 퀘스트 목표가 여기 있으면 Visit 조건 면제 (ReplayVisitWaiver)
            /// </summary>
            public HashSet<int> Beyond = new HashSet<int>();
        }

        /// <summary>
        /// 이슈 #2 (2026-12-02): 클리어한 미션을 다시 돌 때 쓰는 이동 목록 (이야기 순서). 다시 돌 때는 줄기 퀘스트(반복인 okquest 말고)를 다시 받지 못해
        /// 퀘스트 단계가 바뀌지 않음 → 위 MoveTarget 이 잇던 막다른 보스 방(1011) · 끊긴 구역(60110)으로 가는 길이 없어 최종장에 못 갔음.
        /// 원작 퀘스트 줄기(시작 퀘스트부터 link_quest · 선행 순)를 처음부터 따라가며 첫 진행 때 일어나던 퀘스트 흐름 이동을 그대로 모으고,
        /// 다시 돌 때는 퀘스트 대신 「그 단계가 일어나던 일」을 계기로 같은 이동을 한다(**추정 · 사용자 제안 12-02** — 원작 서버 규칙 없음, C2 문서 §2-4).
        ///  - 수락 · 보고(NPC · 휴대폰) 단계 = 그 방 도착, 달성 단계 = 그 방에 배치된 목표 몬스터(처치 1 · 11 · 드롭 2 · 맵 몬스터 6)를
        ///    목표 수만큼(그 방 배치 수가 더 적으면 배치 수) 잡음. 목표 몬스터가 그 방에 없으면 도착.
        ///  - 첫 진행 흉내: 지금 방 = 시작 맵. 수락 = 받는 방(휴대폰 activate_map · NPC 방)으로, 달성 = 목표 방 중 지금 방에서 출구로 닿는 첫 방으로,
        ///    보고 = 보고 NPC 방으로 걸어간 뒤 MoveTarget 이 0 이 아니면 이동 한 건 + 지금 방 = 옮긴 방.
        ///    달성 목표 방이 여럿이면 고르지 않은 막다른 방(출구 0)에서도 같은 이동 (미궁 1003 10030003 처럼 어느 방에서 끝내도 나갈 수 있게 — 첫 진행 MoveTarget 과 같음).
        ///  - 지나가는 방(출구 있음)의 도착 계기 이동은 없어도 모든 방에 닿으면 뺌(미션 8 80109 → 80107: 들어서자마자 옮겨 1014 로 못 가던 것),
        ///    꼭 필요하면(미션 9 90155 → 90145) Once + Visit (위 ReplayMove).
        /// 퀘스트 = 콘텐츠 단계 phase 까지 (미션 29 의 2차 퀘스트 10240~ 는 1차 이야기에서 뺌).
        /// </summary>
        public static List<ReplayMove> ReplayRoute(GameData d, MissionDef m, int phase)
        {
            var route = new List<ReplayMove>();
            if (m.Maps.Count == 0) return route;
            int cur = m.StartMap;
            var visited = new HashSet<int> { cur };   // 첫 진행에서 지금까지 거친 방
            var alts = new List<ReplayMove>();
            void Walk(int to) { if (to != 0 && m.MapOf(to) != null) { cur = to; visited.Add(to); } }
            void Step(QuestDef q, MissionFlowStage s)
            {
                int to = MoveTarget(d, m, cur, q, s);
                if (to == 0) return;
                var mv = new ReplayMove { From = cur, To = to, Quest = q.Id, Stage = s, Visit = new HashSet<int>(visited) };
                if (s == MissionFlowStage.Achieved || (s == MissionFlowStage.Completed && (q.FinishPhone || q.FinishAuto)))
                    mv.Kills = KillsIn(d, q, cur);
                route.Add(mv);
                Walk(to);
            }
            foreach (var q in StoryOrder(d, m, phase))
            {
                int acceptAt = q.AcceptPhone ? 0 : NpcMap(d, q.AcceptNpc);
                Walk(acceptAt != 0 && m.MapOf(acceptAt) != null ? acceptAt : q.ActivateMap);
                Step(q, MissionFlowStage.Accepted);
                var need = QuestTargets(d, m, q, MissionFlowStage.Accepted);
                if (need.Count > 0)
                {
                    var reach = Reachable(m, cur);
                    int t = need.FirstOrDefault(reach.Contains);
                    Walk(t != 0 ? t : need[0]);
                    foreach (var alt in need)   // 고르지 않은 막다른 목표 방 (첫 진행 이동이 따로 없는 방만 — 아래에서)
                    {
                        if (alt == cur || m.MapOf(alt)!.Exits.Count > 0) continue;
                        int to = MoveTarget(d, m, alt, q, MissionFlowStage.Achieved);
                        if (to != 0) alts.Add(new ReplayMove { From = alt, To = to, Quest = q.Id, Stage = MissionFlowStage.Achieved, Kills = KillsIn(d, q, alt) });
                    }
                }
                Step(q, MissionFlowStage.Achieved);
                if (!q.FinishPhone && !q.FinishAuto) Walk(NpcMap(d, q.FinishNpc));
                if (q.Id != m.OkQuest) Step(q, MissionFlowStage.Completed);
            }
            foreach (var a in alts)
                if (!route.Any(r => r.From == a.From)) route.Add(a);
            // 빼도 되는 이동: 지나가는 방의 도착 계기(들어서자마자 옮겨 그 구역을 못 다님) · 클리어 퀘스트 목표 방(마지막 방에서 보스 전에 내보냄) — 없어도 모든 방에 닿으면 뺌
            var okRooms = d.Quests.TryGetValue(m.OkQuest, out var okq) ? QuestTargets(d, m, okq, MissionFlowStage.Accepted) : new List<int>();
            var full = ReplayCoverage(d, m, route);
            for (int i = route.Count - 1; i >= 0; i--)
            {
                var mv = route[i];
                bool through = mv.Kills.Count == 0 && m.MapOf(mv.From)!.Exits.Count > 0;
                if (!through && !okRooms.Contains(mv.From)) continue;
                var without = route.Where((_, j) => j != i).ToList();
                if (ReplayCoverage(d, m, without).IsSupersetOf(full)) { route.RemoveAt(i); continue; }
                if (!through) continue;
                mv.Once = true;   // 꼭 필요한 지나가는 방 도착 계기 = 한 번, 첫 진행에서 그 전에 거친 그 구역 방을 다 들른 뒤
                mv.Visit.IntersectWith(AssembledReach(d, m, mv.From));
            }
            foreach (var mv in route)
            {
                bool throughArrival = mv.Kills.Count == 0 && m.MapOf(mv.From)!.Exits.Count > 0;
                if (!throughArrival) mv.Visit.Clear();
                // 지나가는 방의 처치 계기도 한 번 (미션 15 151193 보스 처치 → 150190 뒤 다시 지나갈 때 또 옮기지 않게). 막다른 방만 다시 씀
                if (m.MapOf(mv.From)!.Exits.Count > 0) mv.Once = true;
            }
            // 이슈 #49: Visit 조건 이동 너머 방 (이 이동 없이는 못 닿는 방)
            var reachAll = ReplayCoverage(d, m, route);
            for (int i = 0; i < route.Count; i++)
            {
                var mv = route[i];
                if (!mv.Once || mv.Visit.Count == 0) continue;
                mv.Beyond = new HashSet<int>(reachAll);
                mv.Beyond.ExceptWith(ReplayCoverage(d, m, route.Where((_, j) => j != i).ToList()));
            }
            return route;
        }

        /// <summary>
        /// 이슈 #49 (2026-12-03, 이슈 추천안): 다시 돌기 Visit 조건(「그 구역 방을 다 들른 뒤」 — 원작에 없는 리메이크 추정 규칙) 면제 퀘스트 (0 = 면제 없음).
        /// 진행 중(Progress) 퀘스트의 목표 한 칸(처치 · 드롭 · 맵 처치 · 조사 · NPC 대화)이 이 미션 안에서 이 이동 너머(Beyond) 방에서만 되거나,
        /// 달성(Ready) 퀘스트의 보고 NPC 방(휴대폰 · 자동 완료 제외)이 너머에 있으면 면제 — 미션퀘(203 · 209 「무엇이든 박사님」 등)는 그 목표를 잡으러 다시 들어가는 것이라
        /// 목표와 상관없는 구역 순회를 요구하지 않음. 이쪽 구역에서도 되는 목표(여러 방에 나오는 몬스터 등)는 면제 근거가 아님(공장 구역을 못 다니게 되는 일 방지).
        /// 이 미션 줄기 퀘스트(mission = 미션, 다시 받는 클리어 퀘스트 포함)는 Visit 이 흉내 내는 첫 진행 순서 그 자체라 면제 근거로 안 씀(넣으면 클리어 퀘스트 보스 방이 늘 너머라 조건이 사라짐).
        /// 미션별 하드코딩 없음.
        /// </summary>
        public static int ReplayVisitWaiver(GameData d, MissionDef m, ReplayMove mv, QuestRules.IQuestBook book)
        {
            if (!mv.Once || mv.Visit.Count == 0 || mv.Beyond.Count == 0) return 0;
            foreach (var q in d.Quests.Values.OrderBy(x => x.Id))
            {
                if (q.Mission == m.Id) continue;
                var st = book.StateOf(q.Id);
                if (st == QuestState.Progress)
                {
                    foreach (var o in q.Objectives)
                    {
                        var rooms = new List<int>();
                        ObjectiveRooms(d, m, q, o, rooms);
                        rooms = rooms.Where(x => x != 0 && m.MapOf(x) != null).Distinct().ToList();
                        if (rooms.Count > 0 && rooms.All(mv.Beyond.Contains)) return q.Id;
                    }
                }
                else if (st == QuestState.Ready && !q.FinishPhone && !q.FinishAuto)
                {
                    int at = NpcMap(d, q.FinishNpc);
                    if (at != 0 && mv.Beyond.Contains(at)) return q.Id;
                }
            }
            return 0;
        }

        /// <summary>조립된 방만 따라 출구로 닿는 방 (from 포함)</summary>
        static HashSet<int> AssembledReach(GameData d, MissionDef m, int from)
        {
            var seen = new HashSet<int> { from };
            var stack = new Stack<int>();
            stack.Push(from);
            while (stack.Count > 0)
            {
                var here = m.MapOf(stack.Pop());
                if (here == null) continue;
                foreach (var to in here.Exits.Values)
                    if (m.MapOf(to) != null && d.MissionMapAssembled(to) && seen.Add(to)) stack.Push(to);
            }
            return seen;
        }

        /// <summary>다시 돌기로 닿는 조립된 방: 시작 맵에서 조립된 방 출구 + 다시 돌기 이동(도착 방이 조립된 것)</summary>
        public static HashSet<int> ReplayCoverage(GameData d, MissionDef m, List<ReplayMove> route)
        {
            var all = AssembledReach(d, m, m.StartMap);
            bool grew = true;
            while (grew)
            {
                grew = false;
                foreach (var mv in route)
                    if (all.Contains(mv.From) && d.MissionMapAssembled(mv.To) && !all.Contains(mv.To))
                    {
                        all.UnionWith(AssembledReach(d, m, mv.To));
                        grew = true;
                    }
            }
            return all;
        }

        /// <summary>미션 줄기 퀘스트 이야기 순서 (콘텐츠 단계 phase 까지): 시작 퀘스트부터 다음 퀘스트(NextQuests — 같은 미션만) 너비 우선, 닿지 않은 미션 퀘스트는 뒤에 번호 순</summary>
        public static List<QuestDef> StoryOrder(GameData d, MissionDef m, int phase)
        {
            var list = new List<QuestDef>();
            var seen = new HashSet<int>();
            var q0 = new Queue<QuestDef>();
            if (d.Quests.TryGetValue(m.StartQuest, out var start) && start.Mission == m.Id && start.Phase <= phase) { q0.Enqueue(start); seen.Add(start.Id); }
            while (q0.Count > 0)
            {
                var q = q0.Dequeue();
                list.Add(q);
                foreach (var n in NextQuests(d, q))
                    if (n.Mission == m.Id && n.Phase <= phase && seen.Add(n.Id)) q0.Enqueue(n);
            }
            foreach (var q in d.Quests.Values.Where(x => x.Mission == m.Id && x.Phase <= phase && !seen.Contains(x.Id)).OrderBy(x => x.Id)) list.Add(q);
            return list;
        }

        /// <summary>퀘스트 q 의 처치 목표 중 방 here 에 배치된 것 (ReplayRoute 계기)</summary>
        static List<ReplayKill> KillsIn(GameData d, QuestDef q, int here)
        {
            var list = new List<ReplayKill>();
            foreach (var o in q.Objectives)
            {
                if (o.Type != 1 && o.Type != 11 && o.Type != 2 && !(o.Type == 6 && o.Code == here)) continue;
                var k = new ReplayKill();
                int placed = 0;
                foreach (var sp in d.Spawns)
                {
                    if (sp.MapId != here || !d.Monsters.TryGetValue(sp.MonsterId, out var md)) continue;
                    if (o.Type != 6 && !QuestRules.MonsterMatches(q, o.Code, md)) continue;
                    k.Monsters.Add(md.Id);
                    placed += System.Math.Max(sp.Count, 1);
                }
                if (placed == 0) continue;
                k.Count = System.Math.Min(System.Math.Max(o.Count, 1), placed);
                list.Add(k);
            }
            return list;
        }

        /// <summary>
        /// 다시 돌기: 방 here 에서 쓸 이동 (null = 없음 — 출구로 걸어 다님). 같은 방에서 나가는 이동이 여럿이면(미션 11 110904 → 111908 · 110011)
        /// 이 진행에서 아직 안 쓴 것 중 이야기 순서로 첫 번째, 다 썼으면 마지막 것(막다른 방에 다시 들어와도 나갈 수 있게 — Once 이동은 다시 안 씀).
        /// used = route 번호, -1 = 없음
        /// </summary>
        public static int ReplayPick(List<ReplayMove> route, int here, ICollection<int> used)
        {
            int last = -1;
            for (int i = 0; i < route.Count; i++)
            {
                if (route[i].From != here) continue;
                if (!used.Contains(i)) return i;
                if (!route[i].Once) last = i;
            }
            return last;
        }

        /// <summary>다시 돌기 처치 계기를 채웠는지. killed(몬스터 id) = 이 진행 · 이 방에서 잡은 수. 처치 계기 없는 이동(도착 계기)은 늘 true</summary>
        public static bool ReplayKillsDone(ReplayMove mv, System.Func<int, int> killed) =>
            mv.Kills.All(k => k.Monsters.Sum(killed) >= k.Count);
    }
}
