using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Xunit.Abstractions;

namespace GhostX.Shared.Tests;

/// <summary>
/// 이슈 #48 · #49 (사용자 지시 12-03 「구현」).
///  #48 미션 안 진행창 전화 대기 안내 — 클라 TownController.Quest.AddMissionPhoneLines (규칙: 전화 오는 방이 지금 미션 안). 여기서는 적용 범위 전수 출력만.
///  #49 다시 돌기 Visit 조건 면제 — MissionFlowRules.ReplayVisitWaiver (진행 중 퀘스트 목표가 이동 너머에서만 되면 면제)
/// </summary>
public class Issue48And49Tests
{
    readonly ITestOutputHelper _out;
    public Issue48And49Tests(ITestOutputHelper o) => _out = o;

    static GameData? s_data;
    static GameData Repo()
    {
        if (s_data != null) return s_data;
        var d = TestRepo.Root();
        Assert.True(d != null, "리포 data/ 폴더를 찾지 못함");
        return s_data = GameData.LoadFromDirectory(Path.Combine(d!.FullName, "data"));
    }

    sealed class Book : QuestRules.IQuestBook
    {
        public Dictionary<int, QuestState> States = new();
        public bool IsDone(int quest) => false;
        public QuestState StateOf(int quest) => States.TryGetValue(quest, out var s) ? s : QuestState.None;
        public int ActiveCount => States.Count;
        public bool HasTimed(GameData d) => false;
    }

    static int MissionOf(GameData d, int map) => d.MissionOfMap(map)?.Id ?? (map >= 10000 ? map / 10000 : 0);

    /// <summary>#48 적용 범위: 미션 안 방에서 오는 전화 퀘스트 전부 (95 · 97 포함)</summary>
    [Fact]
    public void Survey_mission_phone_quests()
    {
        var d = Repo();
        var hits = d.Quests.Values.Where(q => q.AcceptPhone && MissionOf(d, q.ActivateMap) != 0).OrderBy(q => MissionOf(d, q.ActivateMap)).ThenBy(q => q.Id).ToList();
        foreach (var q in hits)
            _out.WriteLine($"미션 {MissionOf(d, q.ActivateMap)} 퀘스트 {q.Id} (phase {q.Phase}, mission {q.Mission}) '{(d.Maps.TryGetValue(q.ActivateMap, out var mp) ? mp.Name : "?")}'({q.ActivateMap}) {q.Delay}초 — {q.Title}");
        Assert.Contains(hits, q => q.Id == 95 && MissionOf(d, q.ActivateMap) == 5);
        Assert.Contains(hits, q => q.Id == 97 && MissionOf(d, q.ActivateMap) == 5);
    }

    [Fact]
    public void Mission9_replay_visit_waived_for_209()
    {
        var d = Repo();
        var m = d.Missions[9];
        var mv = MissionFlowRules.ReplayRoute(d, m, 1).Single(x => x.From == 90155 && x.To == 90145);
        Assert.True(mv.Once && mv.Visit.Count > 0);
        Assert.Contains(90145, mv.Beyond);
        Assert.Contains(90149, mv.Beyond);
        Assert.DoesNotContain(90155, mv.Beyond);
        Assert.DoesNotContain(90153, mv.Beyond);   // 공장 구역은 너머가 아님
        _out.WriteLine("미션 9 90155 → 90145 너머: " + string.Join(", ", mv.Beyond.OrderBy(x => x).Select(x => $"{x} '{d.Maps[x].Name}'")));

        Assert.Equal(0, MissionFlowRules.ReplayVisitWaiver(d, m, mv, new Book()));   // 목표 퀘스트 없음 → 지금 규칙 그대로
        Assert.Equal(209, MissionFlowRules.ReplayVisitWaiver(d, m, mv, new Book { States = { [209] = QuestState.Progress } }));   // 무엇이든 박사님 (GX-0' 코어칩)
        Assert.Equal(203, MissionFlowRules.ReplayVisitWaiver(d, m, mv, new Book { States = { [203] = QuestState.Progress } }));   // 똑똑한 GX-0'
        Assert.Equal(0, MissionFlowRules.ReplayVisitWaiver(d, m, mv, new Book { States = { [m.OkQuest] = QuestState.Progress } }));   // 다시 받은 클리어 퀘스트는 면제 근거 아님
        Assert.Equal(0, MissionFlowRules.ReplayVisitWaiver(d, m, mv, new Book { States = { [209] = QuestState.Ready } }));   // 달성 → 보고 NPC 는 연구소(미션 밖)
    }

    /// <summary>#49 적용 범위 전수: 미션 1~끝 다시 돌기 Visit 조건 이동과 그 너머 방, 면제 근거가 되는 퀘스트(미션 줄기 밖, 목표 한 칸이 너머에서만 됨)</summary>
    [Fact]
    public void Survey_visit_moves_and_waiver_quests()
    {
        var d = Repo();
        int moves = 0;
        foreach (var m in d.Missions.Values.Where(m => m.Phase <= 1).OrderBy(m => m.Id))
        {
            foreach (var mv in MissionFlowRules.ReplayRoute(d, m, 1).Where(x => x.Once && x.Visit.Count > 0))
            {
                moves++;
                Assert.NotEmpty(mv.Beyond);
                var waivers = d.Quests.Values.Where(q => q.Phase <= 1).OrderBy(q => q.Id)
                    .Where(q => MissionFlowRules.ReplayVisitWaiver(d, m, mv, new Book { States = { [q.Id] = QuestState.Progress } }) == q.Id)
                    .Select(q => $"{q.Id} {q.Title}").ToList();
                _out.WriteLine($"미션 {m.Id} {mv.From}→{mv.To} 방문 {mv.Visit.Count}곳 · 너머 [{string.Join(", ", mv.Beyond.OrderBy(x => x))}] · 면제 퀘스트 {waivers.Count}: {string.Join(" / ", waivers)}");
            }
        }
        _out.WriteLine($"Visit 조건 이동 {moves}건");
        Assert.True(moves >= 1);
    }
}
