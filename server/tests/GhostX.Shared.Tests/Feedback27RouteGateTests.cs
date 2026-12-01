using System.Text.Json;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

/// <summary>
/// 피드백 #27 (2026-12-01): 원작 닫힌 문(route flag 0) — 문 너머 구역 목표 퀘스트 진행 중 · 그 구역에서 받을 휴대폰 퀘스트가 있을 때만 열림 (Shared RouteGateRules).
/// 133 → 157 주차장 B3 에서 시작, 같은 날 사용자 결정으로 나머지 flag 0 출구 전체 (04-포털_맵_표지.md §7-4)
/// </summary>
public class Feedback27RouteGateTests
{
    static GameData? s_data;
    static GameData Load() => s_data ??= GameData.LoadFromDirectory(Path.Combine(Root(), "data"));
    static string Root() => (TestRepo.Root() ?? throw new DirectoryNotFoundException("리포 data/ 폴더를 찾지 못함")).FullName;

    /// <summary>근거 없어 열림 유지한 flag 0 출구 (04 문서 §7-4 「근거 없음 — 사용자 확인 필요」 · 원작 다른 여는 방식)</summary>
    static readonly (int From, int To, string Why)[] KeptOpen =
    {
        (212, 236, "비밀사당 — 목표 퀘스트 없음, 메라(NPC 31) 퀘스트 수락 · 보고 자리"),
        (700, 701, "요천교 — 원작 = NPC 비샤포 [입장] 차원의 문(유료), 리메이크 미구현"),
    };

    [Fact]
    public void Sewer_to_parking_opens_only_with_quest_targeting_parking()
    {
        var d = Load();
        Assert.True(RouteGateRules.IsQuestGate(133, 157));
        // 퀘스트 없음 (신고한 Lv9 캐릭터) → 닫힘: 원작처럼 표지 · 안내 · 이동 없음
        Assert.False(RouteGateRules.Open(d, 133, 157, new int[0]));
        Assert.False(RouteGateRules.Open(d, 133, 157, new int[0], new Book(), 9, new HashSet<int>(), 1));
        // 퀘스트 125 「살금살금 두근두근」: 조사(4) 지점 69 가 157 (quest_trigger_points.csv) → 열림
        Assert.True(RouteGateRules.QuestTargetsMap(d, d.Quests[125], 157));
        Assert.True(RouteGateRules.Open(d, 133, 157, new[] { 125 }));
        // 퀘스트 126 「요괴병기 대 요괴병기」: 블랙(11) 처치 — 157 원작 배치에 있음 → 열림
        Assert.True(RouteGateRules.Open(d, 133, 157, new[] { 126 }));
        // 157 과 상관없는 퀘스트만 → 닫힘
        Assert.False(RouteGateRules.QuestTargetsMap(d, d.Quests[124], 157));
        Assert.False(RouteGateRules.Open(d, 133, 157, new[] { 124 }));
    }

    [Fact]
    public void Other_exits_unchanged()
    {
        var d = Load();
        // 나가는 길(원작 flag 1): 157 → 158 → 159 → 151 로비 · 돌아가는 문 — 늘 열림
        Assert.True(RouteGateRules.Open(d, 157, 158, new int[0]));
        Assert.True(RouteGateRules.Open(d, 158, 159, new int[0]));
        Assert.True(RouteGateRules.Open(d, 159, 151, new int[0]));
        Assert.True(RouteGateRules.Open(d, 133, 132, new int[0]));
        Assert.True(RouteGateRules.Open(d, 148, 145, new int[0]));   // 빌딩1 → 마천루 거리2 (나가는 쪽은 flag 1)
        Assert.True(RouteGateRules.Open(d, 182, 181, new int[0]));   // 수련의 방 → 입구
        // 근거 없어 열림 유지 (표에 없음)
        foreach (var k in KeptOpen)
        {
            Assert.False(RouteGateRules.IsQuestGate(k.From, k.To));
            Assert.True(RouteGateRules.Open(d, k.From, k.To, new int[0]));
        }
    }

    [Theory]
    // (출발, 도착, 여는 퀘스트, 퀘스트 목표 맵) — 04 문서 §7-4 표
    [InlineData(120, 1008, 82, 1008)]     // 「사라진! 창고 속 비밀」 (출구 없는 맵 FIN-A 와 같이)
    [InlineData(121, 119, 169, 119)]      // 조사 47
    [InlineData(121, 1001, 108, 1001)]    // 「그건 내 거라니까」 캐체트
    [InlineData(145, 148, 693, 148)]
    [InlineData(145, 148, 726, 149)]      // 빌딩2 목표 → 빌딩1 문 (구역)
    [InlineData(160, 164, 637, 164)]
    [InlineData(160, 164, 646, 165)]      // 알섬공원2 목표 → 공원1 문 (구역)
    [InlineData(181, 182, 1001, 182)]     // 수련의 성과 첫 번째 (Lv32 방)
    [InlineData(181, 188, 1007, 188)]     // 수련의 성과 일곱 번째 (Lv50 방)
    [InlineData(220, 223, 730, 223)]
    [InlineData(220, 223, 787, 222)]      // 빼마 거리3 목표 → 회관 위1 문 (구역)
    [InlineData(220, 223, 786, 238)]      // 비밀통로2 목표 → 회관 위1 문 · 비밀통로1 문 둘 다
    [InlineData(224, 241, 786, 238)]
    [InlineData(224, 241, 771, 241)]
    [InlineData(226, 227, 1102, 227)]
    [InlineData(226, 227, 1217, 231)]     // 메인스토리 「속일 수 없는 안목」 남겔고성2
    [InlineData(226, 227, 1131, 1018)]    // 남겔고성3 목표 → 성벽 동측1 문 · 남겔고성3 문 둘 다
    [InlineData(231, 1018, 1131, 1018)]
    public void Gate_opens_with_quest_targeting_region(int from, int to, int quest, int target)
    {
        var d = Load();
        Assert.True(RouteGateRules.IsQuestGate(from, to));
        Assert.Contains(target, RouteGateRules.Region(from, to));
        Assert.True(RouteGateRules.QuestTargetsMap(d, d.Quests[quest], target));
        Assert.False(RouteGateRules.Open(d, from, to, new int[0]));
        Assert.True(RouteGateRules.Open(d, from, to, new[] { quest }));
    }

    [Fact]
    public void Training_rooms_open_only_for_their_own_quest()
    {
        var d = Load();
        // 수련의 방 182~188 = 퀘스트 1001~1007 방마다 하나 (원작 대사 「수련의 방 (Lv 32)에 가서 … 8분 동안 백인 베기」)
        for (int i = 0; i < 7; i++)
            for (int j = 0; j < 7; j++)
                Assert.Equal(i == j, RouteGateRules.Open(d, 181, 182 + i, new[] { 1001 + j }));
        // 189 보스전 = 목표 퀘스트 없음 · 미조립 → 표에 없음
        Assert.False(RouteGateRules.IsQuestGate(181, 189));
    }

    [Fact]
    public void Phone_quest_received_beyond_gate_opens_until_called()
    {
        var d = Load();
        var q = d.Quests[645];   // 「알섬 공원1 장치 해제!」 휴대폰 · 받는 맵 164 · 선행 644
        Assert.True(q.AcceptPhone);
        Assert.Equal(164, q.ActivateMap);
        var book = new Book { DoneAll = true, Except = { 645 } };
        // 받을 수 있고 아직 전화 안 옴 → 열림 (그 맵에 들어가야 전화가 옴)
        Assert.True(RouteGateRules.Open(d, 160, 164, new int[0], book, q.ReqLevel, new HashSet<int>(), 1));
        // 전화가 이미 옴 → 그 이유로는 안 열림 (받으면 ① 진행 중 목표로 열림)
        var offered = new HashSet<int>(d.Quests.Values.Where(x => x.AcceptPhone).Select(x => x.Id));
        Assert.False(RouteGateRules.Open(d, 160, 164, new int[0], book, q.ReqLevel, offered, 1));
        // 레벨 부족 · 선행 미완료 → 닫힘
        Assert.False(RouteGateRules.Open(d, 160, 164, new int[0], book, 1, new HashSet<int>(), 1));
        Assert.False(RouteGateRules.Open(d, 160, 164, new int[0], new Book(), 99, new HashSet<int>(), 1));
    }

    // ------------------------------------------------------------------ 전수 검사 (원작 cfg → walk json route flag 0)

    sealed class Graph
    {
        public readonly Dictionary<int, List<(int To, int Flag)>> Edges = new();
        public readonly HashSet<int> Shared = new();
        public readonly HashSet<int> Starts = new();
    }

    /// <summary>
    /// 조립된 마을 · 필드 출구 그래프: data/maps/map_*_walk.json exits (route.toMap · alt · flag), 시티맵 출구(4000+) → 그 지역 시티맵 필드 · 월드맵 도착 맵.
    /// 시작 = 기본 마을 120 · 1차 미션 귀환 맵(ok_map)
    /// </summary>
    static Graph BuildGraph(GameData d)
    {
        var g = new Graph();
        foreach (var m in d.Maps.Values) if (m.Kind != MapKind.Dungeon) g.Shared.Add(m.Id);
        g.Starts.Add(120);
        foreach (var mi in d.Missions.Values) if (mi.Phase == 1) g.Starts.Add(mi.OkMap);
        foreach (var id in g.Shared)
        {
            var path = Path.Combine(Root(), "data", "maps", $"map_{id}_walk.json");
            var list = g.Edges[id] = new List<(int, int)>();
            if (!File.Exists(path)) continue;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (!doc.RootElement.TryGetProperty("exits", out var exits)) continue;
            foreach (var x in exits.EnumerateArray())
            {
                int code = x.GetProperty("code").GetInt32();
                if (code >= 4000)
                {
                    foreach (var f in CityZones.FieldsOf(CityZones.ZoneOf(id))) if (f.Kind == CityZones.FieldKind.Map) list.Add((f.MapId, 1));
                    for (int w = CityZones.WorldSeoul; w <= CityZones.WorldIsland; w++) list.Add((CityZones.WorldArrival(w), 1));
                    continue;
                }
                if (!x.TryGetProperty("route", out var r) || r.ValueKind != JsonValueKind.Object) { list.Add((x.GetProperty("toMap").GetInt32(), 1)); continue; }
                int flag = r.TryGetProperty("flag", out var fl) ? fl.GetInt32() : 1;
                list.Add((r.GetProperty("toMap").GetInt32(), flag));
                if (r.TryGetProperty("alt", out var alt))
                    foreach (var a in alt.EnumerateArray()) list.Add((a.GetInt32(), flag));
            }
        }
        return g;
    }

    /// <summary>닫힌 문(closed 판정)을 빼고 갈 수 있는 조립된 마을 · 필드</summary>
    static HashSet<int> Reach(Graph g, Func<int, int, bool> closed)
    {
        var seen = new HashSet<int>(g.Starts.Where(g.Shared.Contains));
        var st = new Stack<int>(seen);
        while (st.Count > 0)
        {
            int m = st.Pop();
            if (!g.Edges.TryGetValue(m, out var es)) continue;
            foreach (var (to, flag) in es)
            {
                if (!g.Shared.Contains(to) || seen.Contains(to)) continue;
                if (flag == 0 && closed(m, to)) continue;
                seen.Add(to);
                st.Push(to);
            }
        }
        return seen;
    }

    /// <summary>조립된 마을 · 필드의 flag 0 출구 (출발, 도착) — 튜토리얼 11~14 (dungeon) 은 제외</summary>
    static List<(int From, int To)> Flag0(Graph g) =>
        g.Edges.SelectMany(kv => kv.Value.Where(e => e.Flag == 0).Select(e => (kv.Key, e.To))).Distinct().OrderBy(x => x.Key).ThenBy(x => x.To).ToList();

    [Fact]
    public void Every_flag0_exit_is_gated_or_listed()
    {
        var d = Load();
        var g = BuildGraph(d);
        var all = Reach(g, (_, _) => false);
        var p1 = d.Quests.Values.Where(q => q.Phase == 1).ToList();
        var flag0 = Flag0(g);
        Assert.NotEmpty(flag0);
        var errors = new List<string>();
        foreach (var (from, to) in flag0)
        {
            bool assembled = g.Shared.Contains(to);
            // 문 너머 구역 = 도착 맵 + 이 문만 닫았을 때 못 가게 되는 맵
            var lost = all.Except(Reach(g, (a, b) => a == from && b == to)).ToHashSet();
            if (assembled) lost.Add(to);
            bool hasQuest = assembled && p1.Any(q => lost.Any(m => RouteGateRules.QuestTargetsMap(d, q, m)) || (q.AcceptPhone && lost.Contains(q.ActivateMap)));
            bool gated = RouteGateRules.IsQuestGate(from, to);
            if (KeptOpen.Any(k => k.From == from && k.To == to))
            {
                // 원작이 퀘스트 말고 다른 방식으로 여는 문(700 → 701 비샤포 [입장]) · 근거 없는 문 — 표에 넣지 않음
                if (gated) errors.Add($"{from} → {to}: 열림 유지 목록인데 QuestGates 에 있음");
            }
            else if (hasQuest)
            {
                if (!gated) errors.Add($"{from} → {to}: 문 너머 목표 퀘스트가 있는데 QuestGates 에 없음");
                else if (!RouteGateRules.Region(from, to).ToHashSet().SetEquals(lost))
                    errors.Add($"{from} → {to}: 구역 {string.Join(",", RouteGateRules.Region(from, to))} ≠ 그래프 {string.Join(",", lost.OrderBy(x => x))}");
            }
            else
            {
                // 목표 퀘스트 없는 닫힌 문 = QuestGates 에 없음 (닫으면 영영 못 감) — 근거 없음 목록 또는 미조립
                if (gated) errors.Add($"{from} → {to}: 목표 퀘스트가 없는데 QuestGates 에 있음");
                if (assembled) errors.Add($"{from} → {to}: 목표 퀘스트 없음 — 열림 유지 목록(04 문서 §7-4)에 없음");
            }
        }
        // 표의 문은 모두 실제 flag 0 출구
        foreach (var gt in RouteGateRules.QuestGates)
            if (!flag0.Contains((gt.From, gt.To))) errors.Add($"QuestGates {gt.From} → {gt.To}: 원작 flag 0 출구가 아님");
        Assert.True(errors.Count == 0, string.Join("\n", errors));
    }

    [Fact]
    public void No_phase1_quest_is_blocked_by_closed_gates()
    {
        var d = Load();
        var g = BuildGraph(d);
        var all = Reach(g, (_, _) => false);
        var closedAll = Reach(g, (a, b) => RouteGateRules.IsQuestGate(a, b));
        var errors = new List<string>();
        foreach (var q in d.Quests.Values.Where(q => q.Phase == 1))
        {
            // ① 진행 중: 목표 맵 모두 갈 수 있어야 함 (이 퀘스트 하나만 진행 중이어도)
            var withQ = Reach(g, (a, b) => !RouteGateRules.Open(d, a, b, new[] { q.Id }));
            foreach (var m in all)
                if (!withQ.Contains(m) && RouteGateRules.QuestTargetsMap(d, q, m))
                    errors.Add($"퀘스트 {q.Id} {q.Title}: 목표 맵 {m} 에 못 감");
            // ② 휴대폰 퀘스트 받는 맵: 받을 수 있는 때(선행 완료 · 진행 중 조건 · 레벨) 갈 수 있어야 함. 기간 한정 시즌 이벤트(q.Event)는 원래 안 줌
            if (q.AcceptPhone && !q.Event && all.Contains(q.ActivateMap))
            {
                var book = new Book { DoneAll = true, Except = { q.Id } };
                if (q.ProQuest != 0) book.Progress.Add(q.ProQuest);
                var phone = Reach(g, (a, b) => !RouteGateRules.Open(d, a, b, new int[0], book, Math.Max(q.ReqLevel, 1), new HashSet<int>(), 1));
                if (!phone.Contains(q.ActivateMap)) errors.Add($"휴대폰 퀘스트 {q.Id} {q.Title}: 받는 맵 {q.ActivateMap} 에 못 감");
            }
            // ③ 수락 · 보고 NPC 자리: 퀘스트 없이도(닫힌 문 모두 닫힘) 갈 수 있어야 함
            foreach (var npcId in new[] { q.AcceptPhone ? 0 : q.AcceptNpc, q.FinishPhone || q.FinishAuto ? 0 : q.FinishNpc })
                if (npcId > 0 && d.Npcs.TryGetValue(npcId, out var npc) && g.Shared.Contains(npc.MapId) && !closedAll.Contains(npc.MapId))
                    errors.Add($"퀘스트 {q.Id} {q.Title}: NPC {npcId} {npc.Name} 자리 {npc.MapId} 에 못 감");
        }
        Assert.True(errors.Count == 0, string.Join("\n", errors.Distinct()));
    }

    /// <summary>시험용 퀘스트 기록: DoneAll 이면 Except 빼고 모두 완료, Progress 만 진행 중</summary>
    sealed class Book : QuestRules.IQuestBook
    {
        public bool DoneAll;
        public HashSet<int> Except { get; } = new();
        public HashSet<int> Progress { get; } = new();
        public bool IsDone(int quest) => DoneAll && !Except.Contains(quest) && !Progress.Contains(quest);
        public QuestState StateOf(int quest) => Progress.Contains(quest) ? QuestState.Progress : QuestState.None;
        public int ActiveCount => Progress.Count;
        public bool HasTimed(GameData d) => false;
    }
}
