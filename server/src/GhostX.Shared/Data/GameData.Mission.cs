using System;
using System.Collections.Generic;
using System.Linq;

namespace GhostX.Shared.Data
{
    /// <summary>미션 한 개 (data/missions.csv ← 원작 list_mission.xml). 근거 01.Rebuild/03.원작_동작_분석/30-미션_진행.md · 23-원작_UI_창.md §4-1</summary>
    public sealed class MissionDef
    {
        public int Id { get; set; }
        public string Title { get; set; } = "";
        /// <summary>1 = 1차(한국판), 2 = 2차(중국판 전용)</summary>
        public int Phase { get; set; }
        public string Origin { get; set; } = "";
        /// <summary>원작 시작 맵 (미션×10000 + 원래 맵)</summary>
        public int StartMap { get; set; }
        public int Level { get; set; }
        /// <summary>원작 limit (늘 StartQuest − 1 — 입장 조건 퀘스트로 추정, 22 문서 §8)</summary>
        public int LimitQuest { get; set; }
        public int StartQuest { get; set; }
        public int OkQuest { get; set; }
        public int OkMap { get; set; }
        /// <summary>원작 perfectclear "점수 초 노데쓰" (0 = 그 조건 없음)</summary>
        public int PerfectScore { get; set; }
        public int PerfectTime { get; set; }
        public bool PerfectNoDeath { get; set; }
        /// <summary>m_missionPic 그림 "시트 열 행"</summary>
        public string Png { get; set; } = "";
        /// <summary>입장 필요 아이템 원문 ("번호 옵션…")</summary>
        public List<string> NeedItems { get; } = new List<string>();
        /// <summary>PERFECT CLEAR 보상 원문 ("번호 옵션…", 옵션 숫자 뜻 미확인)</summary>
        public List<string> Rewards { get; } = new List<string>();
        /// <summary>보상 칸별 개수 (원작 rewardCnt, 비면 1)</summary>
        public List<int> RewardCounts { get; } = new List<int>();
        public string RewardTitle { get; set; } = "";
        /// <summary>원작 배치표 list_mapmoblist 미션 맵 몬스터 · 보스 줄 수 (미션 점수 처치율 · 보스율 분모, 09-결정_적용_수치.md M1)</summary>
        public int MobCount { get; set; }
        public int BossCount { get; set; }
        /// <summary>
        /// 미션 안 능력치 제한 기준 레벨 (이슈 #16 사용자 결정 2026-12-02, 원작에 없음): 미션별_적정_레벨.md §1 적정 레벨 최소값, 표에 없는 미션 · 미궁 = level + 2
        /// (생성기 gen_missions.py). 이 레벨을 넘은 캐릭터가 이 미션 방에서 몬스터를 때리면 MissionLevelCapRules 로 제한
        /// </summary>
        public int CapLevel { get; set; }
        /// <summary>
        /// 시티맵 열린 미션 권장 레벨 안내 범위 (이슈 #22 사용자 요청 2026-12-02, 원작에 없음): 미션별_적정_레벨.md §1 적정 레벨 범위,
        /// 표에 없는 미션 · 미궁 = level ~ level + 2 (생성기 gen_missions.py). RecMax 0 = 상한 없음 (「Lv. 40 이상」)
        /// </summary>
        public int RecMin { get; set; }
        public int RecMax { get; set; }
        /// <summary>권장 레벨 글 (이슈 #22): 「Lv. 8~10」 · 상한 없음 「Lv. 40 이상」 · 같으면 「Lv. 8」</summary>
        public string RecLevelText => RecMax == 0 ? $"Lv. {RecMin} 이상" : RecMax == RecMin ? $"Lv. {RecMin}" : $"Lv. {RecMin}~{RecMax}";
        public string Dlg { get; set; } = "";
        /// <summary>미션 안 맵 (seq 순)</summary>
        public List<MissionMapDef> Maps { get; } = new List<MissionMapDef>();

        /// <summary>원작 제목 규칙 (exe 0x7a4624): key ≤ 1000 → "미션 %d.  %s" (s_00421), 추가 던전은 제목만</summary>
        public string DisplayTitle => Id <= 1000 ? $"미션 {Id}.  {Title}" : Title;
        /// <summary>미궁·추가 던전 (key ≥ 1000) — mission_title 그림이 migoong_N (exe 0x6bfb60)</summary>
        public bool IsDungeon => Id >= 1000;
        public int RewardItemId(int i) => i < Rewards.Count && int.TryParse(Rewards[i].Split(' ')[0], out var v) ? v : 0;
        public int RewardCount(int i) => i < RewardCounts.Count && RewardCounts[i] > 0 ? RewardCounts[i] : 1;
        public MissionMapDef? MapOf(int mapId) => Maps.FirstOrDefault(m => m.MapId == mapId);
    }

    /// <summary>미션 안 맵 한 개 (data/mission_maps.csv)</summary>
    public sealed class MissionMapDef
    {
        public int MissionId { get; set; }
        public int Seq { get; set; }
        public int MapId { get; set; }
        public string Name { get; set; } = "";
        /// <summary>원작 맵 xml·모델 (Y / 부분 / N)</summary>
        public string Xml { get; set; } = "";
        /// <summary>들어오는 출구 "맵#event" · 시작 · 연결 없음</summary>
        public string Link { get; set; } = "";
        /// <summary>출구 event(= 출구 코드 % 1000) → 목적지 맵</summary>
        public Dictionary<int, int> Exits { get; } = new Dictionary<int, int>();
    }

    /// <summary>미션 표 (missions.csv · mission_maps.csv — 생성기 tools/data/gen_missions.py)</summary>
    public sealed partial class GameData
    {
        public Dictionary<int, MissionDef> Missions { get; } = new Dictionary<int, MissionDef>();

        /// <summary>미션 맵 → 미션 (mission_maps.csv 그대로 — LoadMissions 가 채움)</summary>
        readonly Dictionary<int, MissionDef> _missionByMap = new Dictionary<int, MissionDef>();

        /// <summary>
        /// 미션 안 맵이면 그 미션 = mission_maps.csv 에 그 맵이 있는 미션. 원작 규칙은 맵 번호 ≥ 10000 이고 맵 // 10000 = 미션 번호(22 문서 §3-3)지만,
        /// 미션 보스 맵은 4자리 번호(1007 야외공연장 = 미션 4 등, 원작 출구 목적지 — gen_missions.py)라 번호 계산이 아니라 표로 찾음 (C2 2026-11-29)
        /// </summary>
        public MissionDef? MissionOfMap(int mapId) => _missionByMap.TryGetValue(mapId, out var m) ? m : null;

        /// <summary>게임에서 들어갈 수 있게 조립된 미션 맵인지 (data/maps.csv 의 dungeon 맵)</summary>
        public bool MissionMapAssembled(int mapId) => Maps.TryGetValue(mapId, out var m) && m.Kind == MapKind.Dungeon;

        static List<string> SplitList(string s) =>
            s.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0).ToList();

        /// <summary>GameData.Load 가 부름</summary>
        static void LoadMissions(GameData d, Dictionary<string, string> texts)
        {
            foreach (var r in Table(texts, "missions.csv").Rows)
            {
                var m = new MissionDef
                {
                    Id = r.Int("id"), Title = r.Str("title"), Phase = r.Int("phase"), Origin = r.Str("origin"), StartMap = r.Int("start_map"),
                    Level = r.Int("level"), LimitQuest = r.Int("limit_quest"), StartQuest = r.Int("start_quest"), OkQuest = r.Int("ok_quest"),
                    OkMap = r.Int("ok_map"), PerfectScore = r.Int("perfect_score"), PerfectTime = r.Int("perfect_time"),
                    PerfectNoDeath = r.Int("perfect_nodeath") != 0, Png = r.Str("png"), RewardTitle = r.Str("reward_title"),
                    Dlg = r.Str("dlg").Replace("[nl]", "\n"), MobCount = r.Int("mob_count"), BossCount = r.Int("boss_count"),
                    CapLevel = r.Int("cap_level"),   // 이슈 #16
                    RecMin = r.Int("rec_min"), RecMax = r.Int("rec_max"),   // 이슈 #22
                };
                m.NeedItems.AddRange(SplitList(r.Str("need_items")));
                m.Rewards.AddRange(SplitList(r.Str("rewards")));
                foreach (var part in r.Str("reward_counts").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (!int.TryParse(part, out var n)) throw new GameDataException($"{r.Where}: reward_counts '{part}' 는 숫자여야 함");
                    m.RewardCounts.Add(n);
                }
                d.Put(d.Missions, m.Id, m, r);
            }
            foreach (var r in Table(texts, "mission_maps.csv").Rows)
            {
                var mm = new MissionMapDef
                {
                    MissionId = r.Int("mission_id"), Seq = r.Int("seq"), MapId = r.Int("map_id"), Name = r.Str("name"),
                    Xml = r.Str("xml"), Link = r.Str("link"),
                };
                foreach (var part in r.Str("exits").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var kv = part.Split(':');
                    if (kv.Length != 2 || !int.TryParse(kv[0], out var ev) || !int.TryParse(kv[1], out var to))
                        throw new GameDataException($"{r.Where}: exits '{part}' 는 event:맵 이어야 함");
                    mm.Exits[ev] = to;
                }
                if (!d.Missions.TryGetValue(mm.MissionId, out var m)) { d.LoadIssues.Add($"{r.Where}: 미션 {mm.MissionId} 가 missions.csv 에 없음"); continue; }
                if (m.Maps.Any(x => x.MapId == mm.MapId)) { d.LoadIssues.Add($"{r.Where}: 미션 {mm.MissionId} 맵 {mm.MapId} 중복"); continue; }
                if (d._missionByMap.TryGetValue(mm.MapId, out var other)) { d.LoadIssues.Add($"{r.Where}: 맵 {mm.MapId} 이 미션 {other.Id} 에도 있음 (맵 하나는 미션 하나)"); continue; }
                m.Maps.Add(mm);
                d._missionByMap[mm.MapId] = m;
            }
            foreach (var m in d.Missions.Values) m.Maps.Sort((a, b) => a.Seq.CompareTo(b.Seq));
        }

        /// <summary>GameDataValidator 가 부름</summary>
        internal static void ValidateMissions(GameData d, List<string> e)
        {
            foreach (var m in d.Missions.Values)
            {
                string w = $"missions.csv 미션 {m.Id} {m.Title}";
                if (m.Phase != 1 && m.Phase != 2) e.Add($"{w}: phase {m.Phase} (1·2)");
                if (m.Level < 1) e.Add($"{w}: level {m.Level}");
                // 이슈 #16 능력치 제한 기준 레벨: 진입 레벨 이상 · 진입 + 10 이하 (적정 범위 표 · level + 2 규칙에서 벗어나면 생성기 · 표 확인)
                if (m.CapLevel < m.Level || m.CapLevel > m.Level + 10)
                    e.Add($"{w}: cap_level {m.CapLevel} 이 진입 레벨 {m.Level} ~ {m.Level + 10} 밖 — python -I tools/data/gen_missions.py 다시 (미션별_적정_레벨.md §1)");
                // 이슈 #22 권장 레벨 범위: 진입 ≤ rec_min ≤ cap_level, rec_max = 0(상한 없음) 또는 cap_level ≤ rec_max ≤ 진입 + 10
                if (m.RecMin < m.Level || m.RecMin > m.CapLevel)
                    e.Add($"{w}: rec_min {m.RecMin} 이 진입 레벨 {m.Level} ~ cap_level {m.CapLevel} 밖 — gen_missions.py 다시");
                if (m.RecMax != 0 && (m.RecMax < m.CapLevel || m.RecMax > m.Level + 10))
                    e.Add($"{w}: rec_max {m.RecMax} 이 cap_level {m.CapLevel} ~ 진입 + 10 ({m.Level + 10}) 밖 (0 = 상한 없음) — gen_missions.py 다시");
                if (m.Maps.Count == 0) e.Add($"{w}: mission_maps.csv 에 맵이 없음");
                else if (m.Maps[0].MapId != m.StartMap) e.Add($"{w}: mission_maps seq 1 ({m.Maps[0].MapId}) ≠ start_map {m.StartMap}");
                if (m.StartMap / 10000 != m.Id) e.Add($"{w}: start_map {m.StartMap} 이 미션 번호 규칙(맵 // 10000 = 미션)에 안 맞음");
                if (m.PerfectScore < 0 || m.PerfectTime < 0) e.Add($"{w}: perfect 조건 음수");
                if (m.Rewards.Count > 3 || m.NeedItems.Count > 3) e.Add($"{w}: 보상·필요 아이템은 3칸까지 (원작)");
                if (m.Title.Length == 0) e.Add($"{w}: 제목 없음");
            }
            foreach (var mm in d.Missions.Values.SelectMany(x => x.Maps))
                if (mm.MapId / 10000 != mm.MissionId && !(mm.MapId >= 1000 && mm.MapId < 10000))   // 4자리 = 미션 보스 맵 (gen_missions.py, C2 2026-11-29)
                    e.Add($"mission_maps.csv 미션 {mm.MissionId} 맵 {mm.MapId}: 미션 번호 규칙(맵 // 10000 = 미션, 또는 4자리 보스 맵)에 안 맞음");
            // 이슈 #24 (2026-12-02): 미션 퀘스트를 달성한 방에서 보고 NPC 방까지 출구로 못 가면 퀘스트 흐름 이동(MoveTarget 달성 단계)이
            // 조립된 방으로 옮겨 줘야 함. 아니면 「임무완료! ○○에게 보고한다」 채로 미션 포기밖에 길이 없음
            foreach (var m in d.Missions.Values)
                foreach (var q in d.Quests.Values.Where(x => x.Mission == m.Id && !x.FinishPhone && !x.FinishAuto))
                {
                    if (!d.MissionNpcs.TryGetValue(q.FinishNpc, out var fn) || m.MapOf(fn.MapId) == null || !d.MissionMapAssembled(fn.MapId)) continue;
                    foreach (var room in Rules.MissionFlowRules.QuestTargets(d, m, q, Rules.MissionFlowStage.Accepted))
                    {
                        if (room == fn.MapId || !d.MissionMapAssembled(room) || Rules.MissionFlowRules.Reachable(m, room).Contains(fn.MapId)) continue;
                        int to = Rules.MissionFlowRules.MoveTarget(d, m, room, q, Rules.MissionFlowStage.Achieved);
                        if (to == 0 || !d.MissionMapAssembled(to))
                            e.Add($"미션 {m.Id} 퀘스트 {q.Id} {q.Title}: 목표 방 {room} 에서 달성하면 보고 NPC {q.FinishNpc} 방 {fn.MapId} 로 출구 길이 없고 흐름 이동({to})도 조립된 방이 아님 — 보고하러 못 감 (이슈 #24)");
                    }
                }
            // 조립된 미션 맵(maps.csv dungeon)은 미션 표에 있어야 함 — 없으면 결과·귀환 규칙이 없음
            foreach (var map in d.Maps.Values.Where(x => x.Kind == MapKind.Dungeon && !GhostX.Shared.Rules.TutorialRules.IsTutorialMap(x.Id)))   // 튜토리얼 11~14 = 미션 아닌 혼자 방 (C1)
                if (d.MissionOfMap(map.Id) == null) e.Add($"maps.csv 던전 맵 {map.Id}: mission_maps.csv 에 없는 맵 (미션 규칙 없음)");
        }
    }
}
