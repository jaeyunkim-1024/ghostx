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
    /// 12-04 사용자: 맵 뒤에 대상 「 - {몬스터}」 도 붙임 (TargetName — 처치 · 수집 몬스터는 번호 기준 · 실제 배치(count &gt; 0)만, NPC 대화 · 달성 = NPC 이름, 조사 = 없음)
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
                    // 몬스터 번호 기준 (같은 이름 다른 번호 — 강남 '앨리오'(26) / 미션5 '징벌의 앨리오'(50026) — 은 섞지 않음), 실제 나오는 배치(count &gt; 0)만 — DropSourceRules 와 같은 규칙 (12-04)
                    foreach (var s in d.Spawns)
                        if (s.Count > 0 && d.Monsters.TryGetValue(s.MonsterId, out var md) && QuestRules.MonsterMatches(q, o.Code, md) && !list.Contains(s.MapId)) list.Add(s.MapId);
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

        /// <summary>
        /// 제목 뒤에 붙일 글 + 대상 (12-04 사용자 「몬스터를 죽이거나 아이템 수집하게 되면 혹은 퀘스트 관련해서 … 퀘스트 제목 옆에 {미션} - {맵} - {몬스터}」):
        /// 「 - 미션 N - '맵' - 대상」 / 「 - '맵' - 대상」, 대상이 없으면(조사 · 장소만) Suffix 와 같음
        /// </summary>
        public static string Suffix(string missionLabel, string mapName, string target) =>
            Suffix(missionLabel, mapName) + (string.IsNullOrEmpty(target) ? "" : $" - {target}");

        /// <summary>지금 단계 목표 칸 (아직 못 채운 첫 칸 — TargetMap 과 같은 판정). null = 달성 · 목표를 다 채움 · 시간 초과</summary>
        public static QuestObjectiveDef? CurrentObjective(QuestDef q, QuestState state, Func<int, int> count)
        {
            if (state == QuestState.Failed || state == QuestState.Ready) return null;
            foreach (var o in q.Objectives.OrderBy(x => x.Slot))
                if (!(o.Type != 3 && count(o.Slot) >= o.Count)) return o;
            return null;
        }

        /// <summary>
        /// 제목 뒤 「{미션} - {맵} - {대상}」 의 대상 (12-04 사용자) — 지금 단계 목표에서 데이터로 정함 (추정 없음):
        ///   1·11 처치 · 2 드롭 수집 = 목표 몬스터(code, QuestRules.MonsterMatches) 중 그 맵(map)에 배치된(spawns.csv) 몬스터 이름 — 수집은 그 아이템을 주는 몬스터
        ///   6 지정 맵 처치 = 그 맵(code)에 배치된 몬스터 이름 전부(spawns.csv 순서, 같은 이름 한 번)
        ///   3 NPC 대화 = 그 NPC 이름 · 달성 = 완료 NPC 이름 (npc_names.csv — GameData.NpcName)
        ///   4 조사 · 12 콤보 · 15 합성 · 휴대폰 보고 · 자동 완료 · 시간 초과 = 대상 없음 ""
        /// 대상이 있어야 하는데 이름을 못 찾으면 null + why (부르는 쪽 Error 로그 — 몰래 비우지 않음)
        /// </summary>
        public static string? TargetName(GameData d, QuestDef q, QuestState state, Func<int, int> count, int map, out string why)
        {
            why = "";
            if (state == QuestState.Failed) return "";
            var o = CurrentObjective(q, state, count);
            if (o == null)
            {
                if (q.FinishPhone || q.FinishAuto) return "";
                var fn = d.NpcName(q.FinishNpc);
                if (string.IsNullOrEmpty(fn)) { why = $"완료 NPC {q.FinishNpc} 이름이 npc_names.csv 에 없음"; return null; }
                return fn;
            }
            switch (o.Type)
            {
                case 1: case 11: case 2:
                {
                    var names = MonsterNames(d, map, md => QuestRules.MonsterMatches(q, o.Code, md));
                    if (names.Count == 0) { why = $"목표 {o.Slot} 종류 {o.Type} 몬스터 {o.Code}: 맵 {map} 배치(spawns.csv)에서 이 몬스터 이름을 못 찾음"; return null; }
                    return JoinNames(names);
                }
                case 6:
                {
                    var names = MonsterNames(d, o.Code, _ => true);
                    if (names.Count == 0) { why = $"목표 {o.Slot} 종류 6 지정 맵 {o.Code}: 배치(spawns.csv)된 몬스터가 없음"; return null; }
                    return JoinNames(names);
                }
                case 3:
                {
                    var n = d.NpcName(o.Code);
                    if (string.IsNullOrEmpty(n)) { why = $"목표 {o.Slot} NPC {o.Code} 이름이 npc_names.csv 에 없음"; return null; }
                    return n;
                }
                default: return "";
            }
        }

        /// <summary>
        /// 몬스터 이름 여럿: 2개까지 「a · b」, 넘으면 「a · b 외 N종」 (진행창 한 줄 — 표기는 다 보이고 제목만 「…」 이라 길이를 묶음.
        /// 「외 N종」 = 아이템 설명 얻는 곳 DropSourceRules.Lines 와 같은 표기)
        /// </summary>
        public static string JoinNames(List<string> names) =>
            names.Count <= 2 ? string.Join(" · ", names) : $"{names[0]} · {names[1]} 외 {names.Count - 2}종";

        /// <summary>맵에 배치된(spawns.csv 순서) 몬스터 중 조건에 맞는 것의 이름 (같은 이름 한 번)</summary>
        static List<string> MonsterNames(GameData d, int map, Func<MonsterDef, bool> match)
        {
            var list = new List<string>();
            foreach (var s in d.Spawns)
                if (s.MapId == map && s.Count > 0 && d.Monsters.TryGetValue(s.MonsterId, out var md) && match(md) && !string.IsNullOrEmpty(md.Name) && !list.Contains(md.Name)) list.Add(md.Name);
            return list;
        }
    }
}
