using System.Text.Json;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Xunit.Abstractions;

namespace GhostX.Shared.Tests;

/// <summary>
/// GitHub #69 (게시판 #97 · #85, 12-05): 미션 방 닫힌 문 ② — 전화가 이미 온(거절 · 놓침) 휴대폰 줄기 퀘스트도 아직 안 받았으면
/// 받는 자리(activate_map)가 문 너머일 때 문을 엶. 예전엔 빼서 미션을 나갔다 들어오면 시작 방 문이 안 열림(미션 5 50101 → 50103).
/// 1차 미션 줄기 휴대폰 퀘스트 전부: 그 퀘스트 바로 앞 단계에서 「전화 온 기록」이 있어도 문 열림이 전화 안 온 때와 같아야 함
/// (첫 진행 전수 증명 Issue50And51MissionGateTests 는 전화 안 온 상태로 계산 → 같은 열림이면 #50 · #51 증명 그대로).
/// </summary>
public class Issue69MissionGatePhoneTests
{
    readonly ITestOutputHelper _out;
    public Issue69MissionGatePhoneTests(ITestOutputHelper o) => _out = o;

    static GameData? s_data;
    static string Root() => (TestRepo.Root() ?? throw new DirectoryNotFoundException("리포 data/ 폴더를 찾지 못함")).FullName;
    static GameData Load() => s_data ??= GameData.LoadFromDirectory(Path.Combine(Root(), "data"));

    static Dictionary<(int, int, int), int>? s_flags;

    /// <summary>walk json exits[].route → (맵, event, 도착) → flag (Issue50And51MissionGateTests 와 같은 읽기)</summary>
    static int? RouteFlag(int map, int ev, int to)
    {
        if (s_flags == null)
        {
            var f = new Dictionary<(int, int, int), int>();
            foreach (var path in Directory.EnumerateFiles(Path.Combine(Root(), "data", "maps"), "map_*_walk.json"))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                var root = doc.RootElement;
                int mapId = root.GetProperty("mapId").GetInt32();
                if (!root.TryGetProperty("exits", out var exits) || exits.ValueKind != JsonValueKind.Array) continue;
                foreach (var x in exits.EnumerateArray())
                {
                    if (!x.TryGetProperty("route", out var r) || r.ValueKind != JsonValueKind.Object || !r.TryGetProperty("toMap", out var t)) continue;
                    int e = x.GetProperty("code").GetInt32() % 1000;
                    int flag = r.TryGetProperty("flag", out var fl) ? fl.GetInt32() : 1;
                    f[(mapId, e, t.GetInt32())] = flag;
                    if (r.TryGetProperty("alt", out var alt) && alt.ValueKind == JsonValueKind.Array)
                        foreach (var a in alt.EnumerateArray()) f[(mapId, e, a.GetInt32())] = flag;
                }
            }
            s_flags = f;
        }
        return s_flags.TryGetValue((map, ev, to), out var v) ? v : null;
    }

    sealed class Book : QuestRules.IQuestBook
    {
        public HashSet<int> Done = new();
        public bool IsDone(int quest) => Done.Contains(quest);
        public QuestState StateOf(int quest) => QuestState.None;
        public int ActiveCount => 0;
        public bool HasTimed(GameData d) => false;
    }

    /// <summary>그 퀘스트 바로 앞 단계(이야기 순서상 앞 줄기 퀘스트 전부 완료 · 미션 밖 선행 완료) 기록</summary>
    static Book Before(GameData d, MissionDef m, QuestDef q)
    {
        var b = new Book();
        foreach (var x in d.Quests.Values) if (!MissionGateRules.IsStory(m, x, 1)) b.Done.Add(x.Id);
        foreach (var x in MissionFlowRules.StoryOrder(d, m, 1))
        {
            if (x.Id == q.Id) break;
            b.Done.Add(x.Id);
        }
        return b;
    }

    [Fact]
    public void Mission5_station_gate_opens_after_phone_95_was_declined()
    {
        var d = Load();
        var m = d.Missions[5];
        var g = MissionGateRules.Compute(d, m, RouteFlag, 1).Single(x => x.From == 50101 && x.To == 50103);
        var who = new MissionGateRules.Member { Book = Before(d, m, d.Quests[95]), Level = 13, Offered = new List<int> { 95 } };
        var why = MissionGateRules.OpenReason(d, m, g, new[] { who }, 1);
        _out.WriteLine($"미션 5 50101 → 50103 (95 전화 온 기록): {why ?? "닫힘"}");
        Assert.NotNull(why);
        Assert.Contains("95", why);
        Assert.False(MissionGateRules.HoldHere(d, m, g, who, 1));
    }

    [Fact]
    public void Mission3_park_gate_opens_after_phone_45_was_declined()
    {
        var d = Load();
        var m = d.Missions[3];
        var g = MissionGateRules.Compute(d, m, RouteFlag, 1).Single(x => x.From == 30141 && x.To == 30142);
        var who = new MissionGateRules.Member { Book = Before(d, m, d.Quests[45]), Level = 8, Offered = new List<int> { 45 } };
        var why = MissionGateRules.OpenReason(d, m, g, new[] { who }, 1);
        _out.WriteLine($"미션 3 30141 → 30142 (45 전화 온 기록): {why ?? "닫힘"}");
        Assert.NotNull(why);
    }

    [Fact]
    public void Every_phase1_story_phone_quest_offered_or_not_opens_same_gates()
    {
        var d = Load();
        var diff = new List<string>();
        int quests = 0, checks = 0;
        foreach (var m in d.Missions.Values.Where(x => x.Phase == 1).OrderBy(x => x.Id))
        {
            var gates = MissionGateRules.Compute(d, m, RouteFlag, 1);
            if (gates.Count == 0) continue;
            foreach (var q in MissionFlowRules.StoryOrder(d, m, 1).Where(x => x.AcceptPhone))
            {
                quests++;
                var book = Before(d, m, q);
                int lv = Math.Max(m.Level, q.ReqLevel);
                if (q.EndLevel > 0 && lv > q.EndLevel) lv = q.EndLevel;
                var plain = new MissionGateRules.Member { Book = book, Level = lv };
                var offered = new MissionGateRules.Member { Book = book, Level = lv, Offered = new List<int> { q.Id } };
                foreach (var g in gates)
                {
                    checks++;
                    bool a = MissionGateRules.OpenReason(d, m, g, new[] { plain }, 1) != null;
                    bool b = MissionGateRules.OpenReason(d, m, g, new[] { offered }, 1) != null;
                    if (a != b) diff.Add($"미션 {m.Id} 퀘스트 {q.Id} {q.Title} 문 {g.From} → {g.To}: 전화 안 옴 {(a ? "열림" : "닫힘")} · 전화 옴 {(b ? "열림" : "닫힘")}");
                }
            }
        }
        _out.WriteLine($"1차 줄기 휴대폰 퀘스트 {quests}건 · 문 판정 {checks}번 · 다름 {diff.Count}건");
        foreach (var x in diff) _out.WriteLine(x);
        Assert.True(diff.Count == 0, string.Join("\n", diff));
    }
}
