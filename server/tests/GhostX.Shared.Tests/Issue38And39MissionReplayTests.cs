using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Xunit.Abstractions;

namespace GhostX.Shared.Tests;

/// <summary>
/// 이슈 #38 · #39 (사용자 확정 12-02 「추천대로 수정」).
///  #38 다시 돌기 다음 방 이동 조건(ReplayRoute 계기)을 화면 가운데 위 알림으로 안내 (MissionReplayNotice)
///  #39 클리어 방에만 있는 처치 · 드롭 · 맵 처치 목표가 남았으면 자동 퇴장을 미룸 (MissionClearRules.PendingRoomKill, 미션 12 1013 · 271)
/// </summary>
public class Issue38And39MissionReplayTests
{
    readonly ITestOutputHelper _out;
    public Issue38And39MissionReplayTests(ITestOutputHelper o) => _out = o;

    static GameData? s_data;
    static GameData Repo()
    {
        if (s_data != null) return s_data;
        var d = TestRepo.Root();
        Assert.True(d != null, "리포 data/ 폴더를 찾지 못함");
        return s_data = GameData.LoadFromDirectory(Path.Combine(d!.FullName, "data"));
    }

    // ------------------------------------------------------------------ #38

    [Fact]
    public void Replay_notice_texts()
    {
        Assert.Equal("[다시 돌기] 다음 방 '망령의 기억' — 미글 3/15 · 지그리 15/15 처치",
            MissionReplayNotice.Kills("망령의 기억", new[] { ("미글", 3, 15), ("지그리", 20, 15) }));
        Assert.Equal("[다시 돌기] 다음 방 '거리' — 아직 안 들른 방: '공장1' · '공장2'", MissionReplayNotice.Visit("거리", new[] { "공장1", "공장2" }));
        Assert.Equal("[다시 돌기] '한강다리3'으로 이동합니다", MissionReplayNotice.Moving("한강다리3"));
        Assert.Equal("[다시 돌기] '갱웨이'로 이동합니다", MissionReplayNotice.Moving("갱웨이"));
        Assert.Equal("[다시 돌기] 모든 방을 들렀습니다 — '구름다리'로 가면 '거리'로 이동합니다", MissionReplayNotice.VisitDone("구름다리", "거리"));
        Assert.True(MissionReplayNotice.Is(MissionReplayNotice.Moving("거리")));
        Assert.False(MissionReplayNotice.Is("새로운 맵이 열렸습니다."));
        Assert.Equal("로", MissionReplayNotice.Euro("연구자재실"));   // ㄹ 받침
        Assert.Equal("으로", MissionReplayNotice.Euro("망령의 기억"));
        Assert.Equal("로", MissionReplayNotice.Euro("지하수로2"));
    }

    /// <summary>미션 9~14 다시 돌기 이동마다 안내할 수 있음: 처치 묶음 이름 · 수, 안 들른 방은 조립된 방 (이슈 표의 조건과 같음)</summary>
    [Fact]
    public void Missions_9_to_14_replay_conditions_are_describable()
    {
        var d = Repo();
        foreach (int mid in new[] { 9, 10, 11, 12, 13, 14 })
        {
            var m = d.Missions[mid];
            foreach (var mv in MissionFlowRules.ReplayRoute(d, m, 1))
            {
                foreach (var k in mv.Kills)
                {
                    Assert.True(k.Count > 0, $"미션 {mid} {mv.From}→{mv.To} 처치 수 0");
                    Assert.False(string.IsNullOrEmpty(MissionReplayNotice.GroupName(d, k)));
                }
                foreach (var v in mv.Visit) Assert.True(d.MissionMapAssembled(v), $"미션 {mid} 안 들른 방 {v} 이 조립 안 된 방");
                Assert.True(d.Maps.ContainsKey(mv.To), $"미션 {mid} 다음 방 {mv.To} 이 maps.csv 에 없음");
                _out.WriteLine($"미션 {mid} {mv.From}→{mv.To} '{d.Maps[mv.To].Name}': " +
                    (mv.Kills.Count > 0 ? MissionReplayNotice.Kills(d.Maps[mv.To].Name, mv.Kills.Select(k => (MissionReplayNotice.GroupName(d, k), 0, k.Count)))
                     : mv.Visit.Count > 0 ? MissionReplayNotice.Visit(d.Maps[mv.To].Name, mv.Visit.Select(v => d.Maps[v].Name)) : "도착 계기"));
            }
        }
        // 미션 9 = 90155 → 90145 는 공장 방을 다 들른 뒤 (안내 대상)
        var m9 = MissionFlowRules.ReplayRoute(d, d.Missions[9], 1);
        Assert.Contains(m9, mv => mv.From == 90155 && mv.To == 90145 && mv.Once && mv.Visit.Count > 0);
    }

    // ------------------------------------------------------------------ #39

    [Fact]
    public void Mission12_boss_room_defers_for_271_room_kills()
    {
        var d = Repo();
        Assert.NotNull(d.Missions[12].MapOf(1013));
        var none = new HashSet<int>();
        List<(int, QuestState, byte[])> At(byte n, QuestState s = QuestState.Progress) => new() { (271, s, new byte[] { n, 0, 0 }) };
        Assert.Equal(271, MissionClearRules.PendingRoomKill(d, 1013, At(9), none));   // 졸개가 다시 나옴 → 살아 있는 게 없어도 미룸
        Assert.Equal(0, MissionClearRules.PendingRoomKill(d, 1013, At(15), none));   // 다 채움
        Assert.Equal(0, MissionClearRules.PendingRoomKill(d, 1013, At(15, QuestState.Ready), none));
        Assert.Equal(0, MissionClearRules.PendingRoomKill(d, 120160, At(9), none));   // 다른 방이면 미루지 않음
        Assert.Equal(0, MissionClearRules.PendingRoomKill(d, 1013, new List<(int, QuestState, byte[])>(), none));
    }

    [Fact]
    public void Room_kill_defer_skips_targets_found_elsewhere_or_gone()
    {
        var d = Repo();
        // 필드에도 배치된 몬스터 처치 목표는 미루지 않음 (퇴장 뒤 필드에서 끝낼 수 있음)
        var field = d.Quests.Values.SelectMany(q => q.Objectives.Where(o => o.Type == 1).Select(o => (q, o)))
            .Select(x => (x.q, x.o, maps: d.Spawns.Where(sp => d.Monsters.TryGetValue(sp.MonsterId, out var md) && QuestRules.MonsterMatches(x.q, x.o.Code, md)).Select(sp => sp.MapId).Distinct().ToList()))
            .First(x => x.maps.Count >= 2);
        Assert.False(MissionClearRules.RoomOnlyTarget(d, field.q, field.o, field.maps[0], new HashSet<int>()));
        // 다시 안 나오는 대상만 있고 살아 있는 게 없으면 미루지 않음, 살아 있으면 미룸
        var gone = d.Quests.Values.SelectMany(q => q.Objectives.Where(o => o.Type == 1 || o.Type == 11).Select(o => (q, o)))
            .Select(x => (x.q, x.o, sps: d.Spawns.Where(sp => d.Monsters.TryGetValue(sp.MonsterId, out var md) && QuestRules.MonsterMatches(x.q, x.o.Code, md)).ToList()))
            .FirstOrDefault(x => x.sps.Count > 0 && x.sps.Select(s => s.MapId).Distinct().Count() == 1 && x.sps.All(s => (s.Respawn ?? d.Monsters[s.MonsterId].Respawn) <= 0));
        if (gone.q != null)
        {
            int map = gone.sps[0].MapId;
            Assert.False(MissionClearRules.RoomOnlyTarget(d, gone.q, gone.o, map, new HashSet<int>()));
            Assert.True(MissionClearRules.RoomOnlyTarget(d, gone.q, gone.o, map, new HashSet<int> { gone.sps[0].MonsterId }));
        }
    }

    /// <summary>전수: 1차 미션 보스 방(클리어 퀘스트 보스가 배치된 방)에서 이 미룸이 걸리는 퀘스트 목표 — 271 이 들어 있어야 함 (목록은 출력)</summary>
    [Fact]
    public void Survey_boss_room_only_objectives()
    {
        var d = Repo();
        var hits = new List<string>();
        foreach (var m in d.Missions.Values.Where(m => m.Phase == 1 && m.OkQuest != 0 && d.Quests.ContainsKey(m.OkQuest)))
        {
            var ok = d.Quests[m.OkQuest];
            var bossRooms = m.Maps.Select(mm => mm.MapId).Where(id => d.Maps.TryGetValue(id, out var map) &&
                map.Spawns.Any(s => d.Monsters.TryGetValue(s.MonsterId, out var md) && md.Boss)).ToList();
            foreach (var room in bossRooms)
            {
                var alive = new HashSet<int>(d.Maps[room].Spawns.Where(s => !d.Monsters[s.MonsterId].Boss).Select(s => s.MonsterId));
                foreach (var q in d.Quests.Values.Where(q => q.Id != m.OkQuest).OrderBy(q => q.Id))
                    foreach (var o in q.Objectives.Where(o => o.Type is 1 or 2 or 6 or 11))
                        if (MissionClearRules.RoomOnlyTarget(d, q, o, room, alive))
                            hits.Add($"미션 {m.Id} 방 {room} '{d.Maps[room].Name}': 퀘스트 {q.Id} {q.Title} (type {o.Type} code {o.Code} ×{o.Count})");
            }
        }
        foreach (var h in hits) _out.WriteLine(h);
        Assert.Contains(hits, h => h.Contains("퀘스트 271 "));
    }
}
