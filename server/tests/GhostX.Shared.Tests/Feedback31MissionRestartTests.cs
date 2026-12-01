using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

/// <summary>
/// 피드백 #31 (2026-12-01): 미션 6 마지막 퀘스트 122(목표 1003 세에르 — 끊긴 방 60110 너머)를 들고 미션을 포기 → 다시 시작하면
/// 시작 맵 60133 에서 출구로 1003 · 60110 에 닿지 않아 막다른 보스 방 1011(하이잭 삼형제)까지만 갈 수 있었음 →
/// 미션 입장 방 도착 때 이어 하는 퀘스트의 방으로 옮김 (MissionFlowRules.ArrivalTarget, C2 문서 §2-3)
/// </summary>
public class Feedback31MissionRestartTests
{
    static GameData Repo()
    {
        var d = TestRepo.Root();
        Assert.True(d != null, "리포 data/ 폴더를 찾지 못함");
        return GameData.LoadAndValidate(n => { var p = Path.Combine(d!.FullName, "data", n); return File.Exists(p) ? File.ReadAllText(p) : null; });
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
    public void Restart_with_last_quest_moves_from_start_map_to_cut_off_room()
    {
        var d = Repo();
        var m6 = d.Missions[6];
        Assert.Equal(60133, m6.StartMap);
        var b = DoneUpTo(121);
        b.States[122] = QuestState.Progress;   // 운영 DB 캐릭터 6 의 실제 상태 (11-30 23:18 수락)
        Assert.Equal(60110, MissionFlowRules.ArrivalTarget(d, m6, 60133, 25, b, entryRoom: true));
        // 60110 에서는 출구 111 로 1003 에 닿음 → 안 옮김. 입장 방이 아닌 방(막다른 1011 포함)은 보지 않음 (걸어 다니는 중 · 파티 돕기)
        Assert.Equal(0, MissionFlowRules.ArrivalTarget(d, m6, 60110, 25, b, entryRoom: true));
        Assert.Equal(0, MissionFlowRules.ArrivalTarget(d, m6, 1011, 25, b, entryRoom: false));
        // 120 완료 · 121 아직 안 받음 상태로 포기해도 121 받는 방(60110 루나)으로
        Assert.Equal(60110, MissionFlowRules.ArrivalTarget(d, m6, 60133, 25, DoneUpTo(120), entryRoom: true));
    }

    [Fact]
    public void Fresh_start_and_walkable_progress_do_not_move()
    {
        var d = Repo();
        var m6 = d.Missions[6];
        // 처음 시작: 112 받는 곳 = 시작 맵 60133 (지하수로 60012)
        Assert.Equal(0, MissionFlowRules.ArrivalTarget(d, m6, 60133, 15, DoneUpTo(111), entryRoom: true));
        // 120(보스 방 1011) 진행 중 다시 시작: 60133 → 60103 → 1011 출구로 닿음 → 걸어서 감
        var b = DoneUpTo(119);
        b.States[120] = QuestState.Progress;
        Assert.Equal(0, MissionFlowRules.ArrivalTarget(d, m6, 60133, 15, b, entryRoom: true));
        // 미션 1 퀘스트 2(전투교장 10127) 진행 중 다시 시작: 출구로 닿음 (30 문서 §13 그대로)
        var b1 = DoneUpTo(1);
        b1.States[2] = QuestState.Progress;
        Assert.Equal(0, MissionFlowRules.ArrivalTarget(d, d.Missions[1], 10122, 1, b1, entryRoom: true));
    }
}
