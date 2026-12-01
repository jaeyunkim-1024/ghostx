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
                    foreach (var o in q.Objectives)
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
                        list.Add(NpcMap(d, n.AcceptNpc));
                    }
                    break;
            }
            return list.Where(x => x != 0 && m.MapOf(x) != null).Distinct().ToList();
        }

        /// <summary>다음 퀘스트 = link_quest (자기 자신 · 없는 번호면 무시), 없으면 이 퀘스트가 선행(req_quest)인 같은 판 퀘스트</summary>
        public static IEnumerable<QuestDef> NextQuests(GameData d, QuestDef q)
        {
            if (q.LinkQuest != 0 && q.LinkQuest != q.Id && d.Quests.TryGetValue(q.LinkQuest, out var link)) return new[] { link };
            return d.Quests.Values.Where(x => x.ReqQuest == q.Id && x.Id != q.Id && x.Phase == q.Phase).OrderBy(x => x.Id);
        }

        static int NpcMap(GameData d, int npcId) =>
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
    }
}
