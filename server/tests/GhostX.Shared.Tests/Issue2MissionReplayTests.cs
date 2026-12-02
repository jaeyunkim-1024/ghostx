using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

/// <summary>
/// 이슈 #2 (2026-12-02): 미션 6 을 클리어한 캐릭터가 다시 [시작]하면 #31 이어 하기 규칙이 반복 퀘스트 122(받을 수 있음)를 보고
/// 시작 맵 60133 에서 3초 뒤 끊긴 구역 60110 으로 옮겼음 → 클리어한 미션은 처음부터, 끊긴 구역은 다시 돌기 이동으로 이음
/// (MissionFlowRules.Cleared · ArrivalTarget · ReplayRoute, C2 문서 §2-4)
/// </summary>
public class Issue2MissionReplayTests
{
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
        public byte[] Done = Array.Empty<byte>();
        public Dictionary<int, QuestState> States = new();
        public bool IsDone(int quest) => QuestRules.IsDone(Done, quest);
        public QuestState StateOf(int quest) => States.TryGetValue(quest, out var s) ? s : QuestState.None;
        public int ActiveCount => States.Count;
        public bool HasTimed(GameData d) => false;
    }

    static Book DoneUpTo(int last)
    {
        var b = new Book();
        for (int i = 1; i <= last; i++) b.Done = QuestRules.SetDone(b.Done, i);
        return b;
    }

    [Fact]
    public void Cleared_mission_restarts_from_start_map()
    {
        var d = Repo();
        var m6 = d.Missions[6];
        var cleared = DoneUpTo(122);
        Assert.True(MissionFlowRules.Cleared(m6, cleared));
        Assert.Equal(QuestAcceptResult.Ok, QuestRules.CanAccept(d, d.Quests[122], 25, cleared));   // 반복 퀘스트 = 다시 받을 수 있음 (예전 이동의 원인)
        Assert.Equal(0, MissionFlowRules.ArrivalTarget(d, m6, 60133, 25, cleared, entryRoom: true));
        cleared.States[122] = QuestState.Progress;   // 다시 받아 진행 중이어도 처음부터
        Assert.Equal(0, MissionFlowRules.ArrivalTarget(d, m6, 60133, 25, cleared, entryRoom: true));
        // 아직 안 깬 캐릭터의 #31 이어 하기는 그대로
        var b = DoneUpTo(121);
        b.States[122] = QuestState.Progress;
        Assert.False(MissionFlowRules.Cleared(m6, b));
        Assert.Equal(60110, MissionFlowRules.ArrivalTarget(d, m6, 60133, 25, b, entryRoom: true));
    }

    [Fact]
    public void Mission6_replay_boss_room_leads_to_final_chapter()
    {
        var d = Repo();
        var m6 = d.Missions[6];
        var route = MissionFlowRules.ReplayRoute(d, m6, 1);
        var used = new HashSet<int>();
        int i = MissionFlowRules.ReplayPick(route, 1011, used);
        Assert.True(i >= 0, "보스 방 1011 에서 나가는 다시 돌기 이동이 없음");
        var mv = route[i];
        Assert.Equal(60110, mv.To);
        Assert.Equal(120, mv.Quest);
        // 하이잭 형제 셋을 잡아야 옮김 (원작 120 달성과 같은 일)
        Assert.Equal(3, mv.Kills.Count);
        Assert.False(MissionFlowRules.ReplayKillsDone(mv, _ => 0));
        Assert.True(MissionFlowRules.ReplayKillsDone(mv, _ => 1));
        // 시작 맵 · 걸어 다니는 방 · 최종장 방에서는 옮기지 않음
        foreach (var here in new[] { 60133, 60144, 60145, 60101, 60103, 60110, 1003 })
            Assert.Equal(-1, MissionFlowRules.ReplayPick(route, here, used));
        // 모든 방에 닿음 (최종장 60110 · 1003 포함)
        Assert.True(MissionFlowRules.ReplayCoverage(d, m6, route).SetEquals(m6.Maps.Select(x => x.MapId).Where(d.MissionMapAssembled)));
    }

    [Fact]
    public void Every_phase1_mission_replay_reaches_all_assembled_rooms()
    {
        var d = Repo();
        var errors = new List<string>();
        foreach (var m in d.Missions.Values.Where(x => x.Phase == 1))
        {
            var route = MissionFlowRules.ReplayRoute(d, m, 1);
            var cov = MissionFlowRules.ReplayCoverage(d, m, route);
            var miss = m.Maps.Select(x => x.MapId).Where(x => d.MissionMapAssembled(x) && !cov.Contains(x)).ToList();
            if (miss.Count > 0) errors.Add($"미션 {m.Id}: 다시 돌기로 못 가는 방 {string.Join(",", miss)}");
            foreach (var mv in route)
                if (mv.Kills.Count == 0 && m.MapOf(mv.From)!.Exits.Count > 0 && !mv.Once)
                    errors.Add($"미션 {m.Id}: 지나가는 방 {mv.From} 도착 계기 이동이 한 번 · 들를 방 조건 없이 옮김");
        }
        Assert.True(errors.Count == 0, string.Join("\n", errors));
    }

    /// <summary>
    /// 이슈 #32 보강: 다시 돌기 이동 계기가 보스 처치인데 그 처치가 곧 클리어(MissionClearRules.BossKillClears)면 그 이동은 일어나지 않음
    /// (미션 11 110904 뮈르 → 111908 이 예전 규칙에선 클리어로 끊겨 옥상에 못 갔음) — 그런 이동이 없어야 함
    /// </summary>
    [Fact]
    public void Replay_boss_trigger_moves_are_not_cut_by_clear()
    {
        var d = Repo();
        var errors = new List<string>();
        foreach (var m in d.Missions.Values.Where(x => x.Phase == 1))
        {
            var placed = MissionClearRules.PlacedBosses(d, m);
            foreach (var mv in MissionFlowRules.ReplayRoute(d, m, 1))
                foreach (var k in mv.Kills)
                    foreach (var id in k.Monsters.Where(id => d.Monsters[id].Boss))
                    {
                        var killed = new HashSet<int>(placed);   // 가장 나쁜 경우: 배치된 보스를 다 잡은 뒤
                        if (MissionClearRules.BossKillClears(d, m, d.Monsters[id], killed, out _))
                            errors.Add($"미션 {m.Id}: 다시 돌기 이동 {mv.From} → {mv.To} 계기 보스 {id} 처치가 곧 클리어 — 이동이 안 일어남");
                    }
        }
        Assert.True(errors.Count == 0, string.Join("\n", errors));
    }

    [Fact]
    public void Through_room_arrival_move_waits_for_region_and_runs_once()
    {
        var d = Repo();
        var m9 = d.Missions[9];
        var route = MissionFlowRules.ReplayRoute(d, m9, 1);
        int i = MissionFlowRules.ReplayPick(route, 90155, new HashSet<int>());
        Assert.True(i >= 0);
        var mv = route[i];
        Assert.Equal(90145, mv.To);   // 원작 191 수락 → 끊긴 구역 90145
        Assert.True(mv.Once);
        Assert.Contains(90153, mv.Visit);   // 공장 구역을 먼저 다님 (들어서자마자 옮기지 않음)
        Assert.Equal(-1, MissionFlowRules.ReplayPick(route, 90155, new HashSet<int> { i }));   // 한 번만
        // 미션 8 80109 → 80107 (160 휴대폰 수락) 은 없어도 모든 방에 닿아 뺌 — 있으면 1014 로 못 감
        Assert.Equal(-1, MissionFlowRules.ReplayPick(MissionFlowRules.ReplayRoute(d, d.Missions[8], 1), 80109, new HashSet<int>()));
    }
}
