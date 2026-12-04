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

    /// <summary>
    /// 12-04 사용자 「퀘스트 제목 옆에 {미션} - {맵} - {몬스터}」 전수: 1차 퀘스트 전부 × 단계 전부에서 대상 이름을 데이터로 정하는지.
    /// 처치 · 수집 대상은 몬스터 번호 기준 — 같은 이름 다른 번호(필드판 / 미션판)가 있으면 표에 그 번호 · 배치 맵을 같이 적음.
    /// GHOSTX_QUEST_TARGET_TABLE 환경변수에 경로를 주면 전수 표(md)를 씀
    /// </summary>
    [Fact]
    public void Survey_phase1_target_names()
    {
        var d = Repo();
        int stages = 0, withTarget = 0, noTarget = 0, sameNameOther = 0, tagOver = 0;
        var tagOverSample = new List<string>();
        var unknown = new List<string>();
        var byType = new SortedDictionary<string, (int Stages, int Target)>();
        var rows = new System.Text.StringBuilder();
        rows.AppendLine("| 퀘스트 | 제목 | 단계 | 목표 종류 · 코드 | 제목 옆 안내 | 같은 이름 다른 몬스터 번호 (배치 맵) | 근거 |");
        rows.AppendLine("|---|---|---|---|---|---|---|");
        string MapsOf(int monId) => string.Join(" · ", d.Spawns.Where(s => s.MonsterId == monId && s.Count > 0).Select(s => s.MapId).Distinct().Select(m => $"{m}"));
        foreach (var q in d.Quests.Values.Where(x => x.Phase == 1).OrderBy(x => x.Id))
        {
            var objs = q.Objectives.OrderBy(o => o.Slot).ToList();
            for (int k = 0; k <= objs.Count; k++)
            {
                var filled = objs.Take(k).Select(o => o.Slot).ToHashSet();
                bool ready = k == objs.Count;
                var st = ready ? QuestState.Ready : QuestState.Progress;
                Func<int, int> cnt = s => filled.Contains(s) ? 9999 : 0;
                stages++;
                var o = ready ? null : objs[k];
                string typeKey = o == null ? "달성" : $"종류 {o.Type}";
                var tk = byType.GetValueOrDefault(typeKey);
                tk.Stages++;
                int map = QuestPlaceRules.TargetMap(d, q, st, cnt, 0, out var why);
                string suffix, src, same = "";
                if (map <= 0)
                {
                    suffix = map == QuestPlaceRules.None ? "(표기 없음)" : "(못 정함 — Error 로그)";
                    src = why;
                    if (map == QuestPlaceRules.Unknown && !q.Event) unknown.Add($"퀘스트 {q.Id} 맵: {why}");
                }
                else
                {
                    var target = QuestPlaceRules.TargetName(d, q, st, cnt, map, out var why2);
                    if (target == null) { if (!q.Event) unknown.Add($"퀘스트 {q.Id} {typeKey}: {why2}"); target = ""; }
                    suffix = QuestPlaceRules.Suffix(QuestPlaceRules.MissionLabel(d, map), QuestPlaceRules.MapName(d, map), target).TrimStart(' ', '-').Trim();
                    if (target.Length > 0) { withTarget++; tk.Target++; } else noTarget++;
                    // 표기만으로 진행창 본문 폭 250px(12px 어림)을 넘으면 오른쪽이 잘림 — 몇 단계인지 집계
                    if ((" - " + suffix).Sum(c => c >= 0x1100 ? 12 : 6) > 250) { tagOver++; if (tagOverSample.Count < 5) tagOverSample.Add($"{q.Id}: {suffix}"); }
                    src = o == null ? $"완료 NPC {q.FinishNpc} 의 맵" : o.Type switch
                    {
                        1 or 11 or 2 => $"spawns.csv 몬스터 {o.Code} 배치",
                        6 => $"지정 맵 {o.Code} 배치 몬스터",
                        3 => $"NPC {o.Code} 의 맵",
                        4 => $"조사 지점 {o.Code} 의 맵",
                        _ => "",
                    };
                    if (o != null && (o.Type == 1 || o.Type == 11 || o.Type == 2))
                    {
                        var names = d.Monsters.Values.Where(m => QuestRules.MonsterMatches(q, o.Code, m)).Select(m => m.Name).ToHashSet();
                        var ids = d.Monsters.Values.Where(m => QuestRules.MonsterMatches(q, o.Code, m)).Select(m => m.Id).ToHashSet();
                        var others = d.Monsters.Values.Where(m => names.Contains(m.Name) && !ids.Contains(m.Id) && MapsOf(m.Id).Length > 0).OrderBy(m => m.Id).ToList();
                        if (others.Count > 0) { sameNameOther++; same = string.Join(" / ", others.Select(m => $"{m.Id} ({MapsOf(m.Id)})")); }
                    }
                }
                byType[typeKey] = tk;
                string code = o == null ? $"달성 · 완료 NPC {q.FinishNpc}" : $"{o.Type} · {o.Code}";
                rows.AppendLine($"| {q.Id} | {QuestRules.Plain(q.Title).Replace("|", "/")} | {(ready ? "달성" : $"목표 {o!.Slot}")} | {code} | {suffix.Replace("|", "/")} | {same} | {src.Replace("|", "/")} |");
            }
        }
        _out.WriteLine($"1차 단계 {stages} · 대상 붙음 {withTarget} · 맵만 {noTarget} · 같은 이름 다른 번호 있는 처치·수집 단계 {sameNameOther} · 못 정함 {unknown.Count}");
        foreach (var kv in byType) _out.WriteLine($"  {kv.Key}: 단계 {kv.Value.Stages} · 대상 붙음 {kv.Value.Target}");
        _out.WriteLine($"  표기만으로 폭 250px 넘음(어림) {tagOver} — 예: " + string.Join(" | ", tagOverSample));
        foreach (var s in unknown) _out.WriteLine("  못 정함: " + s);
        var path = Environment.GetEnvironmentVariable("GHOSTX_QUEST_TARGET_TABLE");
        if (!string.IsNullOrEmpty(path))
        {
            var head = new System.Text.StringBuilder();
            head.AppendLine("# 퀘스트 진행창 제목 옆 「{미션} - {맵} - {몬스터}」 전수 표 (1차 퀘스트 · 단계 전부)");
            head.AppendLine();
            head.AppendLine("> 자동 생성 — `GHOSTX_QUEST_TARGET_TABLE=<이 파일> dotnet test server/tests/GhostX.Shared.Tests --filter Survey_phase1_target_names`. 손으로 고치지 말 것.");
            head.AppendLine("> 규칙 = Shared `QuestPlaceRules.TargetMap` · `TargetName` (22-퀘스트_시스템.md §7-1). 단계 = 앞 목표부터 하나씩 채운 상태마다 + 달성. 맵 고르기는 「지금 맵」을 모르는 상태(0) 기준 — 게임에선 지금 맵이 후보면 그 맵.");
            head.AppendLine("> 「같은 이름 다른 몬스터 번호」 = 목표 몬스터와 이름이 같지만 번호가 다른(필드판 / 미션판 등) 몬스터와 그 배치 맵 — 안내는 목표 번호의 배치만 가리킴 (강남 '앨리오' 26 ≠ 미션5 '징벌의 앨리오' 50026 교훈).");
            head.AppendLine();
            head.AppendLine($"요약: 단계 {stages} · 대상 붙음 {withTarget} · 맵까지만 {noTarget} · 같은 이름 다른 번호가 있는 처치·수집 단계 {sameNameOther} · 못 정함 {unknown.Count} (시즌 이벤트 1988 원작 자료 결손 제외)");
            head.AppendLine();
            File.WriteAllText(path, head.ToString() + rows.ToString());
        }
        Assert.Empty(unknown);
    }

    [Fact]
    public void Target_names_sample()
    {
        var d = Repo();
        // 446 「일반 나무조각은 안될까?『3/9』」 = 로기통(180091)의 나무조각 수집 → 그 번호가 배치된 맵 · 그 몬스터
        var q = d.Quests[446];
        int m = QuestPlaceRules.TargetMap(d, q, QuestState.Progress, _ => 0, 0, out _);
        Assert.True(m > 0);
        Assert.Contains(d.Spawns, s => s.MapId == m && s.MonsterId == 180091 && s.Count > 0);
        Assert.Equal(d.Monsters[180091].Name, QuestPlaceRules.TargetName(d, q, QuestState.Progress, _ => 0, m, out _));
        // 1 = 트위너와 대화 → NPC 이름, 2 = 지정 맵 10127 → 훈련용 로봇
        int m1 = QuestPlaceRules.TargetMap(d, d.Quests[1], QuestState.Progress, _ => 0, 0, out _);
        Assert.Equal("트위너", QuestPlaceRules.TargetName(d, d.Quests[1], QuestState.Progress, _ => 0, m1, out _));
        _out.WriteLine("퀘스트 2: " + QuestPlaceRules.TargetName(d, d.Quests[2], QuestState.Progress, _ => 0, 10127, out _));
        _out.WriteLine($"퀘스트 446: {QuestPlaceRules.Suffix(QuestPlaceRules.MissionLabel(d, m), QuestPlaceRules.MapName(d, m), d.Monsters[180091].Name)}");
    }

    [Fact]
    public void Suffix_format()
    {
        Assert.Equal(" - 미션 5 - '지하철 객실1'", QuestPlaceRules.Suffix("미션 5", "지하철 객실1"));
        Assert.Equal(" - '쇼핑타운'", QuestPlaceRules.Suffix("", "쇼핑타운"));
        Assert.Equal(" - 미션 5 - '지하철 객실1' - 징벌의 앨리오", QuestPlaceRules.Suffix("미션 5", "지하철 객실1", "징벌의 앨리오"));
        Assert.Equal(" - '쇼핑타운' - 트위너", QuestPlaceRules.Suffix("", "쇼핑타운", "트위너"));
        Assert.Equal(" - '상가'", QuestPlaceRules.Suffix("", "상가", ""));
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
