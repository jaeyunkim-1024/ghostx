using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Xunit.Abstractions;

namespace GhostX.Shared.Tests;

/// <summary>
/// 퀘스트 진행창 제목 뒤 「 - 미션 N - '맵'」 표기 (사용자 요청 12-03) — QuestPlaceRules.
/// 1차(phase 1) 퀘스트 전부 × 단계 전부(목표 칸마다 · 달성)에서 맵을 데이터로 정하는지 전수 집계: 못 정함(Unknown) 0 · 맵 이름 못 찾음 0 목표
/// </summary>
public class QuestPlaceRulesTests
{
    readonly ITestOutputHelper _out;
    public QuestPlaceRulesTests(ITestOutputHelper o) => _out = o;

    static GameData? s_data;
    static GameData Repo()
    {
        if (s_data != null) return s_data;
        var d = TestRepo.Root();
        Assert.True(d != null, "리포 data/ 폴더를 찾지 못함");
        return s_data = GameData.LoadFromDirectory(Path.Combine(d!.FullName, "data"));
    }

    [Fact]
    public void Survey_phase1_all_quests_all_stages()
    {
        var d = Repo();
        int quests = 0, stages = 0, maps = 0, none = 0;
        var unknown = new List<string>();
        var eventUnknown = new List<string>();
        var noName = new List<string>();
        var noneWhy = new Dictionary<string, int>();
        int overWidth = 0;
        var overSample = new List<string>();
        foreach (var q in d.Quests.Values.Where(x => x.Phase == 1).OrderBy(x => x.Id))
        {
            quests++;
            var objs = q.Objectives.OrderBy(o => o.Slot).ToList();
            // 진행 중: 앞 칸부터 하나씩 채운 단계마다 (k = 채운 칸 수) + 달성
            for (int k = 0; k <= objs.Count; k++)
            {
                var filled = objs.Take(k).Select(o => o.Slot).ToHashSet();
                bool ready = k == objs.Count;
                var st = ready ? QuestState.Ready : QuestState.Progress;
                int map = QuestPlaceRules.TargetMap(d, q, st, s => filled.Contains(s) ? 9999 : 0, 0, out var why);
                stages++;
                string tag = $"퀘스트 {q.Id} {(ready ? "달성" : $"목표 {objs[k].Slot}(종류 {objs[k].Type})")} — {q.Title}";
                if (map == QuestPlaceRules.Unknown)
                {
                    // 원작 자료 결손: 시즌 이벤트(QA-57, 새로 못 받음) 퀘스트 1988 크리스마스 트리 — 조사 지점 맵 0 · 위치 없음 (quest_trigger_points.csv). 클라는 Error 로그 + 표기 없음
                    if (q.Event) eventUnknown.Add($"{tag}: {why}"); else unknown.Add($"{tag}: {why}");
                    continue;
                }
                if (map == QuestPlaceRules.None) { none++; noneWhy[why] = noneWhy.GetValueOrDefault(why) + 1; continue; }
                maps++;
                if (QuestPlaceRules.MapName(d, map).Length == 0) noName.Add($"{tag}: 맵 {map}");
                // 진행창 본문 폭 250px(원작 history 23~273) · 12px 글자 어림: 한글 · 전각 12px, 그 밖 6px — 넘으면 끝이 「…」 (한 줄 규칙)
                var line = (q.Story ? "[메인스토리] " : "") + QuestRules.Plain(q.Title) + QuestPlaceRules.Suffix(QuestPlaceRules.MissionLabel(d, map), QuestPlaceRules.MapName(d, map));
                if (line.Sum(c => c >= 0x1100 ? 12 : 6) > 250) { overWidth++; if (overSample.Count < 5) overSample.Add(line); }
            }
        }
        _out.WriteLine($"1차 퀘스트 {quests} · 단계 {stages} · 맵 표기 {maps} · 장소 없음(의도) {none} · 못 정함 {unknown.Count} (시즌 이벤트 {eventUnknown.Count}) · 맵 이름 없음 {noName.Count}");
        _out.WriteLine($"  진행창 폭 250px 넘어 「…」 로 줄 단계(어림) {overWidth} / {maps} — 예: " + string.Join(" | ", overSample));
        foreach (var kv in noneWhy.OrderByDescending(x => x.Value)) _out.WriteLine($"  장소 없음: {kv.Key} × {kv.Value}");
        foreach (var s in unknown) _out.WriteLine("  못 정함: " + s);
        foreach (var s in eventUnknown) _out.WriteLine("  못 정함(시즌 이벤트 · 원작 자료 결손): " + s);
        foreach (var s in noName) _out.WriteLine("  맵 이름 없음: " + s);
        Assert.Empty(unknown);
        Assert.Empty(noName);
    }

    [Fact]
    public void Suffix_format()
    {
        Assert.Equal(" - 미션 5 - '지하철 객실1'", QuestPlaceRules.Suffix("미션 5", "지하철 객실1"));
        Assert.Equal(" - '쇼핑타운'", QuestPlaceRules.Suffix("", "쇼핑타운"));
    }

    [Fact]
    public void Mission_label_rules()
    {
        var d = Repo();
        Assert.Equal("미션 5", QuestPlaceRules.MissionLabel(d, 50107));
        Assert.Equal("", QuestPlaceRules.MissionLabel(d, 120));
        Assert.Equal(d.Missions[1001].Title, QuestPlaceRules.MissionLabel(d, 10010001));   // 1000 이상 = 이름만 (악마의 발톱)
    }

    [Fact]
    public void Sample_quests()
    {
        var d = Repo();
        // 퀘스트 2 = 훈련용 로봇 12기 (type 6, 맵 10127)
        Assert.Equal(10127, QuestPlaceRules.TargetMap(d, d.Quests[2], QuestState.Progress, _ => 0, 0, out _));
        // 퀘스트 1 = 트위너와 대화 (type 3) → 트위너가 선 맵
        int m1 = QuestPlaceRules.TargetMap(d, d.Quests[1], QuestState.Progress, _ => 0, 0, out _);
        Assert.Equal(QuestPlaceRules.NpcMap(d, 10012), m1);
        Assert.True(m1 > 0);
        foreach (var id in new[] { 1, 2, 3, 5, 95, 97 })
        {
            var q = d.Quests[id];
            int m = QuestPlaceRules.TargetMap(d, q, QuestState.Progress, _ => 0, 0, out var why);
            _out.WriteLine($"퀘스트 {id} {q.Title}{(m > 0 ? QuestPlaceRules.Suffix(QuestPlaceRules.MissionLabel(d, m), QuestPlaceRules.MapName(d, m)) : " (" + why + ")")}");
        }
    }
}
