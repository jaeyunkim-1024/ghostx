using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

/// <summary>
/// 이슈 #32 · #33 · #35 (사용자 확정 12-02, 원작에 가깝게).
///  #32 클리어 퀘스트 목표에 보스가 없는 미션(1 · 5 · 11 · 17 · 18 · 1003)은 보스 처치로 클리어하지 않음 — 미션 11 이야기 도중 뮈르 처치 가짜 클리어.
///      다시 돌기(전원 클리어)는 클리어 퀘스트 목표(미션 11 = 230 옥상 망령 12 + 12)를 다 잡으면 클리어 (MissionClearRules)
///  #33 클리어 직후 그 방에 끝나지 않은 조사 목표(type 4, 지점 맵 = 그 방)가 있으면 그 사람 자동 퇴장을 미룸 (미션 9 펜리 1005 · 204 「난전 속의 분석」)
///  #35 다음 퀘스트가 전화 수락이면 필요한 방 = 전화 오는 방(activate_map)만 (미션 13 279 → 280 전화 방 131325)
/// </summary>
public class Issue32MissionClearTests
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

    // ------------------------------------------------------------------ #32

    [Fact]
    public void Only_missions_without_okquest_boss_skip_boss_clear()
    {
        var d = Repo();
        var only = d.Missions.Values.Where(m => m.Phase == 1 && MissionClearRules.ModeOf(d, m) == MissionBossClearMode.OkQuestOnly).Select(m => m.Id).OrderBy(x => x).ToList();
        Assert.Equal(new[] { 1, 5, 11, 17, 18, 1003 }, only);
        // 나머지 1차 미션은 예전 그대로 (클리어 퀘스트 보스 처치 = 클리어)
        foreach (var m in d.Missions.Values.Where(m => m.Phase == 1 && !only.Contains(m.Id)))
            Assert.Equal(MissionBossClearMode.OkQuestBoss, MissionClearRules.ModeOf(d, m));
    }

    [Fact]
    public void Mission11_mur_kill_is_not_clear()
    {
        var d = Repo();
        var m11 = d.Missions[11];
        var mur = d.Monsters[110030];   // 망령 뮈르 (224 · 226 목표, 110904 · 111904)
        Assert.True(mur.Boss);
        Assert.False(MissionClearRules.BossKillClears(d, m11, mur, new HashSet<int> { mur.Id }, out var why));
        Assert.Contains("230", why);
        // 미션 5 험비 · 17 메라 (클리어 퀘스트 = 드롭 수집) 도 보스 처치로는 클리어 아님 — 클리어 퀘스트 완료가 클리어
        Assert.False(MissionClearRules.BossKillClears(d, d.Missions[5], d.Monsters[50067], new HashSet<int> { 50066, 50067 }, out _));
        Assert.False(MissionClearRules.BossKillClears(d, d.Missions[17], d.Monsters[170105], new HashSet<int> { 170075, 170105 }, out _));
    }

    [Fact]
    public void Okquest_boss_missions_unchanged()
    {
        var d = Repo();
        // 미션 9 펜리 · 14 플리전드 = 클리어, 앞 보스 = 아님 (C4 그대로)
        Assert.True(MissionClearRules.BossKillClears(d, d.Missions[9], d.Monsters[90034], new HashSet<int> { 90034 }, out _));
        Assert.False(MissionClearRules.BossKillClears(d, d.Missions[14], d.Monsters[140065], new HashSet<int> { 140065 }, out _));
        Assert.True(MissionClearRules.BossKillClears(d, d.Missions[14], d.Monsters[140055], new HashSet<int> { 140065, 140055 }, out _));
        Assert.False(MissionClearRules.BossKillClears(d, d.Missions[15], d.Monsters[150056], new HashSet<int> { 150056 }, out _));
        Assert.True(MissionClearRules.BossKillClears(d, d.Missions[15], d.Monsters[151056], new HashSet<int> { 150056, 151056 }, out _));
    }

    [Fact]
    public void Mission11_replay_clears_on_rooftop_ghosts()
    {
        var d = Repo();
        var m11 = d.Missions[11];
        var t = MissionClearRules.ReplayClearTargets(d, m11);
        Assert.Equal(2, t.Count);
        Assert.All(t, x => Assert.Equal(12, x.Count));
        Assert.Contains(t, x => x.Monsters!.Contains(110035));   // 검은 망령
        Assert.Contains(t, x => x.Monsters!.Contains(110076));   // 잿빛 망령
        var kills = new Dictionary<(int Map, int Monster), int> { [(110904, 110030)] = 1, [(111904, 110030)] = 1 };
        Assert.False(MissionClearRules.ReplayClearDone(t, kills));   // 뮈르 둘로는 아님
        kills[(110013, 110035)] = 12;
        kills[(110013, 110076)] = 11;
        Assert.False(MissionClearRules.ReplayClearDone(t, kills));
        kills[(110013, 110076)] = 12;
        Assert.True(MissionClearRules.ReplayClearDone(t, kills));
        // 옥상 망령은 110013 에 배치 (리스폰으로 12 마리씩)
        Assert.Contains(d.Spawns, s => s.MapId == 110013 && s.MonsterId == 110035);
        Assert.Contains(d.Spawns, s => s.MapId == 110013 && s.MonsterId == 110076);
    }

    [Fact]
    public void Mission11_replay_reaches_rooftop_for_234_and_243()
    {
        var d = Repo();
        var m11 = d.Missions[11];
        Assert.True(MissionFlowRules.Cleared(m11, DoneUpTo(230)));
        var route = MissionFlowRules.ReplayRoute(d, m11, 1);
        // 110904 뮈르 처치 → 다음 방 (예전엔 여기서 가짜 클리어로 나가짐)
        int i = MissionFlowRules.ReplayPick(route, 110904, new HashSet<int>());
        Assert.True(i >= 0);
        Assert.Contains(route[i].Kills, k => k.Monsters.Contains(110030));
        Assert.False(MissionClearRules.BossKillClears(d, m11, d.Monsters[110030], new HashSet<int> { 110030 }, out _));
        var cov = MissionFlowRules.ReplayCoverage(d, m11, route);
        foreach (var room in new[] { 110011, 110012, 110013 }) Assert.Contains(room, cov);
        // 234 「재연배우가 되다」 = 옥상 망령 드롭(110013), 243 「잘못된 전설」 = 110011 NPC 에게 수락
        var q234 = d.Quests[234];
        Assert.All(q234.Objectives, o => Assert.Contains(d.Spawns, s => s.MapId == 110013 && QuestRules.MonsterMatches(q234, o.Code, d.Monsters[s.MonsterId])));
        Assert.Equal(110011, d.MissionNpcs[d.Quests[243].AcceptNpc].MapId);
    }

    [Fact]
    public void Every_okquest_only_mission_replay_can_reach_clear_targets()
    {
        var d = Repo();
        var errors = new List<string>();
        foreach (var m in d.Missions.Values.Where(m => m.Phase == 1 && MissionClearRules.ModeOf(d, m) == MissionBossClearMode.OkQuestOnly))
        {
            var targets = MissionClearRules.ReplayClearTargets(d, m);
            if (targets.Count == 0) { errors.Add($"미션 {m.Id}: 다시 돌기 클리어 목표 없음"); continue; }
            var cov = MissionFlowRules.ReplayCoverage(d, m, MissionFlowRules.ReplayRoute(d, m, 1));
            foreach (var t in targets)
            {
                bool placed = t.Map != 0 ? cov.Contains(t.Map)
                    : d.Spawns.Any(s => cov.Contains(s.MapId) && m.MapOf(s.MapId) != null && t.Monsters!.Contains(s.MonsterId));
                if (!placed) errors.Add($"미션 {m.Id}: 클리어 퀘스트 {t.Quest} 목표 {t.Slot} 대상이 다시 돌기로 닿는 방에 없음");
            }
        }
        Assert.True(errors.Count == 0, string.Join("\n", errors));
    }

    // ------------------------------------------------------------------ #33

    [Fact]
    public void Mission9_fenri_room_defers_for_204_investigation()
    {
        var d = Repo();
        var m9 = d.Missions[9];
        Assert.NotNull(m9.MapOf(1005));
        Assert.Equal(MissionBossClearMode.OkQuestBoss, MissionClearRules.ModeOf(d, m9));   // 펜리 처치 = 클리어 (그대로)
        var q = d.Quests[204];
        Assert.Contains(q.Objectives, o => o.Type == 4);
        var active = new List<(int, QuestState, byte[])> { (204, QuestState.Progress, new byte[3]) };
        Assert.Equal(204, MissionClearRules.PendingInvestigation(d, 1005, active));
        Assert.Equal(0, MissionClearRules.PendingInvestigation(d, 90155, active));   // 다른 방이면 미루지 않음
        Assert.Equal(0, MissionClearRules.PendingInvestigation(d, 1005, new List<(int, QuestState, byte[])> { (204, QuestState.Progress, new byte[] { 1, 0, 0 }) }));   // 조사 끝
        Assert.Equal(0, MissionClearRules.PendingInvestigation(d, 1005, new List<(int, QuestState, byte[])> { (204, QuestState.Ready, new byte[] { 1, 0, 0 }) }));
        Assert.Equal(0, MissionClearRules.PendingInvestigation(d, 1005, new List<(int, QuestState, byte[])>()));   // 퀘스트 없음 = 그대로 자동 퇴장
    }

    // ------------------------------------------------------------------ #35

    [Fact]
    public void Phone_accept_next_quest_targets_activate_map_only()
    {
        var d = Repo();
        var m13 = d.Missions[13];
        Assert.True(d.Quests[280].AcceptPhone);
        Assert.Equal(new List<int> { 131325 }, MissionFlowRules.QuestTargets(d, m13, d.Quests[279], MissionFlowStage.Completed));
        // 279 달성(휴대폰 보고 전)만 하고 다시 들어오면 시작 맵 130321 → 전화 방 131325 (예전엔 수락 NPC 맵 130324 가 닿아 안 옮김)
        var b = DoneUpTo(278);
        b.States[279] = QuestState.Ready;
        Assert.Equal(131325, MissionFlowRules.ArrivalTarget(d, m13, m13.StartMap, 40, b, entryRoom: true));
        // 미션 8 160 · 미션 18 448 (180226 은 180231 로 돌아가는 출구가 없음 → 옮김)
        Assert.Equal(new List<int> { 80109 }, MissionFlowRules.QuestTargets(d, d.Missions[8], d.Quests[159], MissionFlowStage.Completed));
        Assert.Equal(180231, MissionFlowRules.MoveTarget(d, d.Missions[18], 180226, d.Quests[447], MissionFlowStage.Completed));
    }

    [Fact]
    public void No_phone_accept_npc_map_in_completed_targets()
    {
        var d = Repo();
        var errors = new List<string>();
        foreach (var m in d.Missions.Values.Where(m => m.Phase == 1))
            foreach (var q in d.Quests.Values.Where(x => x.Mission == m.Id && x.Id != m.OkQuest))
            {
                var next = MissionFlowRules.NextQuests(d, q).ToList();
                var need = MissionFlowRules.QuestTargets(d, m, q, MissionFlowStage.Completed);
                foreach (var n in next.Where(n => n.AcceptPhone))
                {
                    if (m.MapOf(n.ActivateMap) != null && !need.Contains(n.ActivateMap)) errors.Add($"미션 {m.Id} 퀘스트 {q.Id} → {n.Id}: 전화 방 {n.ActivateMap} 이 필요한 방에 없음");
                    int npcMap = d.MissionNpcs.TryGetValue(n.AcceptNpc, out var mn) ? mn.MapId : 0;
                    bool npcNeeded = next.Any(x => !x.AcceptPhone && d.MissionNpcs.TryGetValue(x.AcceptNpc, out var xn) && xn.MapId == npcMap) || next.Any(x => x.ActivateMap == npcMap);
                    if (npcMap != 0 && !npcNeeded && need.Contains(npcMap)) errors.Add($"미션 {m.Id} 퀘스트 {q.Id} → {n.Id}: 전화 수락인데 수락 NPC 맵 {npcMap} 이 필요한 방에 있음");
                }
            }
        Assert.True(errors.Count == 0, string.Join("\n", errors));
    }
}
