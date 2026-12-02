using System.Collections.Generic;
using System.Linq;
using GhostX.Shared.Data;
using GhostX.Shared.Net;

namespace GhostX.Shared.Rules
{
    /// <summary>미션에서 보스 처치가 클리어가 되는 방식 (MissionClearRules.ModeOf)</summary>
    public enum MissionBossClearMode
    {
        /// <summary>클리어 퀘스트(okquest) 처치 목표(1 · 11)가 조립된 미션 맵에 배치된 보스 — 진행자가 없으면 그 보스 처치 = 클리어 (C4, 미션 2~4 · 6~10 · 12~16 · 19~29 · 미궁)</summary>
        OkQuestBoss,
        /// <summary>
        /// 클리어 퀘스트 처치 목표에 보스가 없음 (미션 1 · 5 · 11 · 17 · 18 · 1003) — 이슈 #32: 보스 처치로는 클리어하지 않음.
        /// 클리어 = 클리어 퀘스트 완료(원작), 진행 안 전원이 이미 클리어한 다시 돌기면 클리어 퀘스트 목표를 다 잡았을 때 (ReplayClearTargets)
        /// </summary>
        OkQuestOnly,
        /// <summary>클리어 퀘스트가 없거나 그 보스 목표가 아직 조립 안 된 맵에 있음 (2차 미조립 미션) — 예전 규칙: 배치된 보스를 다 잡으면 (배치도 없으면 그 보스로)</summary>
        PlacedBosses,
    }

    /// <summary>
    /// 미션 클리어 판정 규칙 (서버 GameWorld.MissionBoss.cs 가 씀). 근거 01.Rebuild/03.원작_동작_분석/30-미션_진행.md §5 · 22 §8.
    /// 원작 미션 클리어 = 클리어 퀘스트(list_mission okquest) 완료. 진행 안에 okquest 진행자가 있으면 서버는 그 완료를 기다림(MissionWaitsOkQuest).
    /// 진행자가 없을 때(이야기 도중 · 다시 돌기 — 원작 서버 규칙 없음, 리메이크 규칙)가 이 클래스.
    ///  - 이슈 #32 (사용자 확정 12-02, 원작에 가깝게): 미션 11 첫 진행에서 224 · 226 으로 망령 뮈르를 잡을 때마다 「배치된 보스를 다 잡음」으로 가짜 클리어 →
    ///    클리어 퀘스트 목표에 보스가 없는 미션(OkQuestOnly)은 보스 처치로 클리어하지 않음. 다시 돌기(진행 안 전원이 이미 클리어)는 클리어 퀘스트 목표
    ///    (미션 11 = 230 검은 망령 12 + 잿빛 망령 12)를 진행 안 처치 합으로 다 채우면 클리어.
    ///  - 이슈 #33 (사용자 확정 12-02): 클리어 직후 그 방에 그 사람의 끝나지 않은 조사 목표(type 4, 조사 지점 맵 = 그 방)가 있으면 그 사람은 조사를 끝낼 때까지
    ///    자동 퇴장 · 입력 잠금을 미룸 (PendingInvestigation). 원작은 클리어 뒤에도 방에 남아 있었음(30 §5) — 자동 퇴장은 리메이크 결정(11-30).
    ///  - 이슈 #39 (사용자 확정 12-02): 위 미룸을 처치 · 드롭 · 맵 처치 목표(1 · 2 · 6 · 11)로 넓힘 — 대상이 그 클리어 방에만 있으면 미룸 (PendingRoomKill),
    ///    시간 상한 RoomKillDeferSeconds (미션 12 보스 방 1013 · 271).
    /// </summary>
    public static class MissionClearRules
    {
        /// <summary>조립된 미션 맵(spawns.csv 배치)에 놓인 보스 종류 (리메이크 몬스터 id)</summary>
        public static HashSet<int> PlacedBosses(GameData d, MissionDef m)
        {
            var placed = new HashSet<int>();
            foreach (var mm in m.Maps)
                if (d.Maps.TryGetValue(mm.MapId, out var map))
                    foreach (var s in map.Spawns)
                        if (d.Monsters.TryGetValue(s.MonsterId, out var md) && md.Boss) placed.Add(md.Id);
            return placed;
        }

        /// <summary>okquest 처치 목표(1 · 11)에 맞는 보스 (조립된 맵 배치만 — placedOnly, 아니면 몬스터 표 전체)</summary>
        static List<int> OkQuestBosses(GameData d, MissionDef m, QuestDef ok, bool placedOnly)
        {
            var codes = ok.Objectives.Where(o => o.Type == 1 || o.Type == 11).Select(o => o.Code).ToList();
            IEnumerable<int> pool = placedOnly ? PlacedBosses(d, m) : d.Monsters.Values.Where(x => x.Boss).Select(x => x.Id);
            return pool.Where(id => codes.Any(c => QuestRules.MonsterMatches(ok, c, d.Monsters[id]))).ToList();
        }

        /// <summary>이 미션에서 보스 처치가 클리어가 되는 방식 (요약은 MissionBossClearMode)</summary>
        public static MissionBossClearMode ModeOf(GameData d, MissionDef m)
        {
            if (m.OkQuest == 0 || !d.Quests.TryGetValue(m.OkQuest, out var ok)) return MissionBossClearMode.PlacedBosses;
            if (OkQuestBosses(d, m, ok, placedOnly: true).Count > 0) return MissionBossClearMode.OkQuestBoss;
            if (OkQuestBosses(d, m, ok, placedOnly: false).Count > 0) return MissionBossClearMode.PlacedBosses;   // 보스 목표가 아직 미조립 맵에 (2차)
            return MissionBossClearMode.OkQuestOnly;
        }

        /// <summary>
        /// okquest 진행자가 없을 때 이 보스 처치(kills = 이 진행에서 잡은 보스 종류, boss 포함)로 미션을 클리어할지. why = 아닐 때 한글 사유.
        /// OkQuestBoss = okquest 처치 목표 보스일 때만 (미션 14 아스타로 · 하이잭 형제 같은 앞 보스로는 아님), OkQuestOnly = 늘 아님(#32),
        /// PlacedBosses = 배치된 보스를 다 잡았을 때 (배치 없음 = 그 보스로)
        /// </summary>
        public static bool BossKillClears(GameData d, MissionDef m, MonsterDef boss, ICollection<int> kills, out string why)
        {
            why = "";
            switch (ModeOf(d, m))
            {
                case MissionBossClearMode.OkQuestBoss:
                {
                    var ok = d.Quests[m.OkQuest];
                    if (ok.Objectives.Any(o => (o.Type == 1 || o.Type == 11) && QuestRules.MonsterMatches(ok, o.Code, boss))) return true;
                    why = $"클리어 퀘스트 {ok.Id} 의 보스({string.Join(", ", OkQuestBosses(d, m, ok, placedOnly: true).Select(id => d.Monsters[id].Name))})를 잡아야 함";
                    return false;
                }
                case MissionBossClearMode.OkQuestOnly:
                    why = $"클리어 퀘스트 {m.OkQuest} 목표에 보스가 없음 — 클리어 퀘스트 완료(다시 돌기면 그 목표 처치)가 클리어 (이슈 #32)";
                    return false;
                default:
                {
                    var placed = PlacedBosses(d, m);
                    var left = placed.Where(id => !kills.Contains(id)).ToList();
                    if (left.Count == 0) return true;
                    why = $"남은 보스 {string.Join(", ", left.Select(id => d.Monsters[id].Name))}";
                    return false;
                }
            }
        }

        /// <summary>다시 돌기 클리어 목표 하나: Monsters(리메이크 id, null = 그 맵 아무 몬스터) 를 Map(0 = 어느 방이든)에서 Count 마리 — 진행 안 처치 합</summary>
        public sealed class ClearTarget
        {
            public int Quest, Slot;
            public HashSet<int>? Monsters;
            public int Map;
            public int Count;
        }

        /// <summary>
        /// 이슈 #32: OkQuestOnly 미션을 진행 안 전원이 이미 클리어한 채(다시 돌기) 돌 때 클리어 조건 = okquest 처치 목표
        /// (1 · 11 처치 · 2 드롭 수집의 대상 몬스터 · 6 맵 몬스터)를 목표 수만큼. 원작 서버 규칙 없음 — 「다시 받지 않은 클리어 퀘스트를 했다면 끝났을 때」(**추정 · 사용자 확정**).
        /// 2 드롭 수집은 떨어지는지 안 보고 처치 수로. 처치 대상이 몬스터 표에 없는 목표는 빼지 않고 Monsters 빈 칸(채울 수 없음) — 서버가 Error 로그
        /// </summary>
        public static List<ClearTarget> ReplayClearTargets(GameData d, MissionDef m)
        {
            var list = new List<ClearTarget>();
            if (m.OkQuest == 0 || !d.Quests.TryGetValue(m.OkQuest, out var ok)) return list;
            foreach (var o in ok.Objectives)
            {
                switch (o.Type)
                {
                    case 1: case 11: case 2:
                        list.Add(new ClearTarget
                        {
                            Quest = ok.Id, Slot = o.Slot, Count = System.Math.Max(o.Count, 1),
                            Monsters = new HashSet<int>(d.Monsters.Values.Where(x => QuestRules.MonsterMatches(ok, o.Code, x)).Select(x => x.Id)),
                        });
                        break;
                    case 6:
                        list.Add(new ClearTarget { Quest = ok.Id, Slot = o.Slot, Count = System.Math.Max(o.Count, 1), Map = o.Code });
                        break;
                }
            }
            return list;
        }

        /// <summary>목표 하나를 채웠는지. kills = 이 진행에서 (방, 몬스터 id) → 잡은 수 (파티 합)</summary>
        public static int TargetCount(ClearTarget t, IReadOnlyDictionary<(int Map, int Monster), int> kills) =>
            kills.Where(kv => (t.Map == 0 || kv.Key.Map == t.Map) && (t.Monsters == null || t.Monsters.Contains(kv.Key.Monster))).Sum(kv => kv.Value);

        /// <summary>다시 돌기 클리어 목표를 모두 채웠는지 (목표가 없으면 false — 채울 게 없는 클리어는 하지 않음)</summary>
        public static bool ReplayClearDone(List<ClearTarget> targets, IReadOnlyDictionary<(int Map, int Monster), int> kills) =>
            targets.Count > 0 && targets.All(t => TargetCount(t, kills) >= t.Count);

        /// <summary>
        /// 이슈 #33: 방 mapId 에 끝나지 않은 조사 목표(type 4)가 있는 진행 중 퀘스트 (0 = 없음). active = (퀘스트, 상태, 목표 칸 수).
        /// 조사 지점(quest_trigger_points, 위치 있는 것)의 맵이 그 방이어야 함 — 위치 없는 지점은 조사할 수 없어 미루지 않음
        /// </summary>
        public static int PendingInvestigation(GameData d, int mapId, IEnumerable<(int Quest, QuestState State, byte[] Counts)> active)
        {
            foreach (var (qid, st, counts) in active.OrderBy(x => x.Quest))
            {
                if (st != QuestState.Progress || !d.Quests.TryGetValue(qid, out var q)) continue;
                foreach (var o in q.Objectives)
                {
                    if (o.Type != 4) continue;
                    int have = o.Slot >= 1 && o.Slot <= counts.Length ? counts[o.Slot - 1] : 0;
                    if (have >= o.Count) continue;   // 서버 조사 판정(OnQuestInvestigate AlreadyDone)과 같은 기준
                    if (q.TriggerPoints.Any(t => t.Code == o.Code && t.HasPos && t.MapId == mapId)) return qid;
                }
            }
            return 0;
        }

        /// <summary>
        /// 이슈 #39: 처치 목표 때문에 미룬 클리어 결과 · 자동 퇴장의 시간 상한 (초) — 넘으면 원래 흐름대로 결과 → 자동 퇴장.
        /// **원작 숫자 없음**(원작은 자동 퇴장 자체가 없음) — 이슈 추천안 「예 3분」 그대로 (사용자 확정 12-02)
        /// </summary>
        public const int RoomKillDeferSeconds = 180;

        /// <summary>
        /// 이슈 #39 (사용자 확정 12-02, #33 미룸 확장): 방 mapId 에서 클리어됐을 때 그 사람의 끝나지 않은 처치 · 드롭 · 맵 처치 목표(type 1 · 2 · 6 · 11)인데
        /// 그 대상이 **이 방에만** 있어 퇴장하면 그 진행에서 못 끝내는 진행 중 퀘스트 (0 = 없음). 예: 미션 12 보스 방 1013 · 271 「1013 아무 몬스터 15」.
        /// alive = 지금 그 방에 살아 있는 몬스터 id. 판정은 RoomOnlyTarget
        /// </summary>
        public static int PendingRoomKill(GameData d, int mapId, IEnumerable<(int Quest, QuestState State, byte[] Counts)> active, ICollection<int> alive)
        {
            foreach (var (qid, st, counts) in active.OrderBy(x => x.Quest))
            {
                if (st != QuestState.Progress || !d.Quests.TryGetValue(qid, out var q)) continue;
                foreach (var o in q.Objectives)
                {
                    if (o.Type != 1 && o.Type != 2 && o.Type != 6 && o.Type != 11) continue;
                    int have = o.Slot >= 1 && o.Slot <= counts.Length ? counts[o.Slot - 1] : 0;
                    if (have >= o.Count) continue;   // 서버 처치 판정(QuestOnKill)과 같은 기준
                    if (RoomOnlyTarget(d, q, o, mapId, alive)) return qid;
                }
            }
            return 0;
        }

        /// <summary>
        /// 이슈 #39: 목표 o 의 대상을 방 mapId 에서만 잡을 수 있고, 지금도 잡을 수 있는지.
        ///  - type 6 (맵 몬스터) = 목표 맵이 그 방. type 1 · 11 · 2 = 맞는 몬스터가 그 방에 배치돼 있고 다른 맵(필드 · 다른 방)에는 배치가 없음 (있으면 나가서 잡으면 됨).
        ///  - 지금도 잡을 수 있음 = 그 방의 맞는 배치가 다시 나오거나(배치 respawn, 빈 칸 = 몬스터 respawn), 맞는 몬스터가 아직 살아 있음 —
        ///    다시 안 나오는 보스만 대상이면(이미 잡음) 미뤄도 끝낼 수 없어 미루지 않음
        /// </summary>
        public static bool RoomOnlyTarget(GameData d, QuestDef q, QuestObjectiveDef o, int mapId, ICollection<int> alive)
        {
            if (o.Type == 6 && o.Code != mapId) return false;
            bool Match(MonsterDef md) => o.Type == 6 || QuestRules.MonsterMatches(q, o.Code, md);
            bool regen = false;
            foreach (var sp in d.Spawns)
            {
                if (!d.Monsters.TryGetValue(sp.MonsterId, out var md) || !Match(md)) continue;
                if (sp.MapId != mapId)
                {
                    if (o.Type != 6) return false;   // 다른 맵에도 있음 — 퇴장해도 끝낼 수 있음
                    continue;
                }
                if ((sp.Respawn ?? md.Respawn) > 0) regen = true;
            }
            return regen || alive.Any(id => d.Monsters.TryGetValue(id, out var md) && Match(md));
        }
    }
}
