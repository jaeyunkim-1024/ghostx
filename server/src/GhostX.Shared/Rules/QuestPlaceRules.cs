using System;
using System.Collections.Generic;
using System.Linq;
using GhostX.Shared.Data;
using GhostX.Shared.Net;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 퀘스트 진행창 제목 뒤 「 - 미션 N - '맵'」 / 「 - '맵'」 표기용 — 지금 단계 목표를 해야 하는 맵 (사용자 요청 2026-12-03, 리메이크 개선 · 원작 진행창엔 없음).
    /// 단계별 맵:
    ///   - 진행 중: 아직 못 채운 첫 목표(칸 순서, 진행창 「(완료)」 판정과 같음 — 3 NPC 대화는 늘 남은 목표)
    ///       1·11 처치 · 2 드롭 수집 = 그 몬스터가 서 있는 맵(spawns.csv, QuestRules.MonsterMatches) · 6 = 지정 맵(code) · 3 = NPC 가 선 맵(mission_npcs → npcs)
    ///       · 4 조사 = 조사 지점 맵(quest_trigger_points.csv, 위치 있는 것 먼저) · 12 콤보 · 15 합성 = 어디서나(장소 없음, 2차 전용)
    ///   - 달성(Ready) 또는 목표를 다 채움: 완료 NPC 가 선 맵. 휴대폰 보고 · 자동 완료 = 장소 없음
    ///   - 시간 초과(Failed): 장소 없음
    /// 후보 맵이 여럿이면 대표 1개 (추천으로 정함): 지금 있는 맵 → 그 퀘스트 미션(missioncode) 안 → 진행창 미션 필터(fieldmission) 안 → 미션 밖(필드) → 아무 데나, 같은 묶음은 spawns.csv 순서 첫째.
    /// 결과: &gt; 0 맵, 0 = 장소 없음(의도), −1 = 데이터로 못 정함(부르는 쪽이 Error 로그 — 몰래 비우지 않음)
    /// </summary>
    public static class QuestPlaceRules
    {
        public const int None = 0, Unknown = -1;

        /// <param name="count">목표 칸(1~3) → 지금 수</param>
        /// <param name="here">지금 맵 (대표 맵 고를 때 먼저, 0 = 모름)</param>
        public static int TargetMap(GameData d, QuestDef q, QuestState state, Func<int, int> count, int here, out string why)
        {
            why = "";
            if (state == QuestState.Failed) { why = "시간 초과 — 장소 없음"; return None; }
            if (state != QuestState.Ready)
            {
                foreach (var o in q.Objectives.OrderBy(x => x.Slot))
                {
                    bool done = o.Type != 3 && count(o.Slot) >= o.Count;
                    if (done) continue;
                    var cands = ObjectiveMaps(d, q, o, out bool anywhere);
                    if (anywhere) { why = $"목표 {o.Slot} 종류 {o.Type}(콤보 · 합성)는 어디서나 — 장소 없음"; return None; }
                    if (cands.Count == 0) { why = $"목표 {o.Slot} 종류 {o.Type} 코드 {o.Code}: 이 목표를 할 맵을 데이터에서 못 찾음"; return Unknown; }
                    return Pick(d, q, cands, here);
                }
            }
            // 달성 (또는 목표를 다 채움) → 완료 NPC
            if (q.FinishPhone) { why = "휴대폰 보고 — 장소 없음"; return None; }
            if (q.FinishAuto) { why = "자동 완료 — 장소 없음"; return None; }
            int m = NpcMap(d, q.FinishNpc);
            if (m == 0) { why = $"완료 NPC {q.FinishNpc} 가 선 맵을 mission_npcs.csv · npcs.csv 에서 못 찾음"; return Unknown; }
            return m;
        }

        /// <summary>목표 한 칸을 할 수 있는 맵 후보 (spawns.csv 순서). anywhere = 장소와 상관없는 목표</summary>
        public static List<int> ObjectiveMaps(GameData d, QuestDef q, QuestObjectiveDef o, out bool anywhere)
        {
            anywhere = false;
            var list = new List<int>();
            switch (o.Type)
            {
                case 1: case 11: case 2:
                    foreach (var s in d.Spawns)
                        if (d.Monsters.TryGetValue(s.MonsterId, out var md) && QuestRules.MonsterMatches(q, o.Code, md) && !list.Contains(s.MapId)) list.Add(s.MapId);
                    break;
                case 6: if (o.Code != 0) list.Add(o.Code); break;
                case 3: { int m = NpcMap(d, o.Code); if (m != 0) list.Add(m); } break;
                case 4:
                    foreach (var t in q.TriggerPoints.Where(t => t.Code == o.Code).OrderBy(t => t.HasPos ? 0 : 1))
                        if (t.MapId != 0 && !list.Contains(t.MapId)) list.Add(t.MapId);
                    break;
                case 12: case 15: anywhere = true; break;
            }
            return list;
        }

        static int Pick(GameData d, QuestDef q, List<int> cands, int here)
        {
            if (here != 0 && cands.Contains(here)) return here;
            int MissionOf(int map) => MissionIdOfMap(d, map);
            if (q.Mission != 0) { var x = cands.FirstOrDefault(c => MissionOf(c) == q.Mission); if (x != 0) return x; }
            if (q.FieldMission != 0 && q.FieldMission != 9999) { var x = cands.FirstOrDefault(c => MissionOf(c) == q.FieldMission); if (x != 0) return x; }
            var field = cands.FirstOrDefault(c => MissionOf(c) == 0);
            return field != 0 ? field : cands[0];
        }

        /// <summary>NPC 가 선 맵 (미션 안 NPC = mission_npcs.csv, 그 밖 = npcs.csv). 0 = 없음</summary>
        public static int NpcMap(GameData d, int npcId) =>
            npcId == 0 ? 0 : d.MissionNpcs.TryGetValue(npcId, out var mn) ? mn.MapId : d.Npcs.TryGetValue(npcId, out var n) ? n.MapId : 0;

        /// <summary>맵이 속한 미션 (미션 맵 표, 없으면 원작 규칙 맵 ≥ 10000 → 맵 ÷ 10000 — 클라 TownController.MissionIdOfMap 과 같음). 0 = 미션 밖</summary>
        public static int MissionIdOfMap(GameData d, int mapId) => d.MissionOfMap(mapId)?.Id ?? (mapId >= 10000 ? mapId / 10000 : 0);

        /// <summary>
        /// 미션 표기: 1~999 = 「미션 N」(원작 진행창 · 미션 창 표기 — 「미션 10 파티 매칭 신청 중」 · mission.xml 「미션 N.  이름」의 번호 부분),
        /// 1000 이상(미궁 · 보스 던전) = 미션 이름 (원작 mission.xml 이 번호 없이 이름만 — MapUiMissionInfo · QuestPhonePanel 과 같은 규칙). 미션 밖 = ""
        /// </summary>
        public static string MissionLabel(GameData d, int mapId)
        {
            int id = MissionIdOfMap(d, mapId);
            if (id == 0) return "";
            if (id < 1000) return $"미션 {id}";
            return d.Missions.TryGetValue(id, out var m) && m.Title.Length > 0 ? m.Title : $"미션 {id}";
        }

        /// <summary>맵 이름 (maps.csv → 미션 맵 표). 못 찾으면 "" (클라는 원작 미니맵 표까지 봄 — QuestNames.Map)</summary>
        public static string MapName(GameData d, int mapId)
        {
            if (d.Maps.TryGetValue(mapId, out var m) && !string.IsNullOrEmpty(m.Name)) return m.Name;
            foreach (var mi in d.Missions.Values)
                foreach (var mm in mi.Maps)
                    if (mm.MapId == mapId && !string.IsNullOrEmpty(mm.Name)) return mm.Name;
            return "";
        }

        /// <summary>제목 뒤에 붙일 글 「 - 미션 N - '맵'」 / 「 - '맵'」 (맵 이름 작은따옴표 — 진행창 · 알림 규칙)</summary>
        public static string Suffix(string missionLabel, string mapName) =>
            missionLabel.Length > 0 ? $" - {missionLabel} - '{mapName}'" : $" - '{mapName}'";
    }
}
