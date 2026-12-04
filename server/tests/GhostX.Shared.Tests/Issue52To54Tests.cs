using GhostX.Shared.Data;
using GhostX.Shared.Rules;
using Xunit.Abstractions;

namespace GhostX.Shared.Tests;

/// <summary>
/// 이슈 #52 · #53 · #54 (미션 1~20 검수, 사용자 지시 12-03 「추천안대로 구현」).
///  #52 150190 극장복도 리메이크 규칙 출구 191 → 150191 뺌 (gen_missions.py RULE_EXIT_DROP) — 트위너 대화 상자 위 출구
///  #53 NPC 대화 상자 높이 — 원작 높이에 설 바닥이 없으면 아래 끝을 발밑 바닥까지 (NpcTalkRules)
///  #54 원작 보스 처치 장면 방의 장면 배우 몹도 방 보스 처치 알림 대상 (RoomBossNoticeRules)
/// </summary>
public class Issue52To54Tests
{
    readonly ITestOutputHelper _out;
    public Issue52To54Tests(ITestOutputHelper o) => _out = o;

    static GameData? s_data;
    static DirectoryInfo Root()
    {
        var d = TestRepo.Root();
        Assert.True(d != null, "리포 data/ 폴더를 찾지 못함");
        return d!;
    }
    static GameData Repo() => s_data ??= GameData.LoadFromDirectory(Path.Combine(Root().FullName, "data"));

    static WalkArea.Rect R(float x0, float x1, float z0, float z1, float floor = 0f, int code = 0) => new() { X0 = x0, X1 = x1, Z0 = z0, Z1 = z1, Code = code, Floor = floor };

    [Fact]
    public void Issue52_theater_hall_rule_exit_191_removed()
    {
        var d = Repo();
        var m = d.MissionOfMap(150190);
        Assert.NotNull(m);
        var hall = m!.MapOf(150190);
        Assert.NotNull(hall);
        Assert.False(hall!.Exits.ContainsKey(191));            // 원작 route 없는 출구 = 안내 · 이동 없음 (트위너 대화 상자)
        Assert.Equal(150196, hall.Exits[196]);                 // 원작 route 출구는 그대로
        Assert.Equal(150201, hall.Exits[201]);
        // 맞은편 150191 → 150190 도 원작 route 없는 규칙 출구 → 같이 뺌 (한쪽 길 막기). 원작 길 = 블루 오션 → 151193 유클라이 처치 흐름 이동 → 150190
        Assert.False(m.MapOf(150191)!.Exits.ContainsKey(190));
        Assert.Equal(150192, m.MapOf(150191)!.Exits[192]);
        Assert.Equal("연결 없음", hall.Link);
        Assert.Equal(150190, MissionFlowRules.EntryFor(m, 150190));   // 다시 돌기 · 흐름 이동 도착 = 그 구역 입구 (미션 9 90145 와 같은 구조)
        Assert.Equal(150190, MissionFlowRules.EntryFor(m, 150202));
        Assert.Equal(150192, MissionFlowRules.EntryFor(m, 150192));   // 시작 맵에서 걸어서 닿는 방은 그대로
    }

    [Fact]
    public void Issue53_talk_floor_lowers_only_when_npc_height_has_no_floor()
    {
        // 150202 모야군 (−24, 6.59, −9): 칸 바닥 0 (원작 rangelist), 발코니(개체 20, 6.60)는 보이는 개체라 리메이크 판정 자료 · 콜라이더 없음
        var a = new WalkArea(150202, new List<WalkArea.Rect> { R(-30f, -22.7f, -9f, 4.5f) }, new List<WalkArea.Box>());
        float f = NpcTalkRules.TalkFloorY(a, -24f, 6.59f, -9f, colliderAtNpc: false);
        Assert.Equal(0f, f);
        Assert.True(NpcTalkRules.InHeight(0.15f, 6.59f, f));   // 현관 단(0.15)에서 대화 됨
        Assert.True(NpcTalkRules.InHeight(10.59f, 6.59f, f));  // 위 끝은 원작 그대로 y + 4
        Assert.False(NpcTalkRules.InHeight(10.6f, 6.59f, f));
        Assert.False(NpcTalkRules.InHeight(0.15f, 6.59f, 6.59f));   // 예전(원작 상자 그대로) = 대화 불가

        // 그 높이에 콜라이더가 있으면 원작 그대로 (140179 트위너 8.33 = y_stand_01 콜라이더 + 사다리)
        Assert.Equal(8.33f, NpcTalkRules.TalkFloorY(a, -24f, 8.33f, -9f, colliderAtNpc: true));
        // 칸 바닥 · 숨은 판정 상자 윗면이 NPC 높이 ± 0.3 이면 원작 그대로
        var b = new WalkArea(1, new List<WalkArea.Rect> { R(-10f, 10f, -10f, 10f), R(-10f, 10f, -10f, 10f, floor: 8.33f) }, new List<WalkArea.Box>());
        Assert.Equal(8.33f, NpcTalkRules.TalkFloorY(b, 0f, 8.33f, 0f, false));
        var c = new WalkArea(1, new List<WalkArea.Rect> { R(-10f, 10f, -10f, 10f) }, new List<WalkArea.Box>());
        c.Stands.Add(new WalkArea.Box { MinX = -1, MaxX = 1, MinZ = -1, MaxZ = 1, MinY = 5f, MaxY = 6f });
        Assert.Equal(6.1f, NpcTalkRules.TalkFloorY(c, 0f, 6.1f, 0f, false));
        // 숨은 상자가 NPC 보다 낮으면 그 윗면이 기준 (칸 바닥 0 보다 높은 것)
        Assert.Equal(6f, NpcTalkRules.TalkFloorY(c, 0f, 9f, 0f, false));
        // 바닥 0 에 선 보통 NPC 는 그대로 · 칸 밖 NPC 도 그대로
        Assert.Equal(0f, NpcTalkRules.TalkFloorY(c, 5f, 0f, 5f, false));
        Assert.Equal(0.91f, NpcTalkRules.TalkFloorY(c, 50f, 0.91f, 50f, false));
    }

    [Fact]
    public void Issue54_scene_actor_mob_is_notice_target()
    {
        Assert.True(RoomBossNoticeRules.IsTarget(180225, 180118, false));    // 수호의 수레바퀴 → es89
        Assert.False(RoomBossNoticeRules.IsTarget(180225, 180049, false));   // 같은 방 졸개는 아님
        Assert.False(RoomBossNoticeRules.IsTarget(180226, 180118, false));   // 다른 방은 아님
        Assert.True(RoomBossNoticeRules.IsTarget(150196, 150056, true));     // boss = 1 은 늘 대상

        var d = Repo();
        Assert.False(d.Monsters[180118].Boss);   // boss 표시 · 능력치는 그대로 (원작 list_mob boss 0)
        // 표에 넣은 몹은 그 방에 배치되고 다시 안 나옴 (다 쓰러짐 = 파괴)
        foreach (var (map, ids) in RoomBossNoticeRules.SceneActorMobs)
            foreach (var id in ids)
            {
                var sp = d.Spawns.Where(s => s.MapId == map && s.MonsterId == id).ToList();
                Assert.True(sp.Count > 0, $"방 {map} 에 몹 {id} 배치 없음");
                Assert.All(sp, s => Assert.True((s.Respawn ?? d.Monsters[id].Respawn) <= 0, $"방 {map} 몹 {id} 이 다시 나옴"));
            }
    }

    /// <summary>
    /// #54 재발 막기 (전수): 원작 보스 처치 장면(quest_fx_scenes.csv when bossclear)이 있는 조립된 미션 방마다 알림 대상(boss = 1 또는 장면 배우 몹 표)이 배치돼 있어야 함
    /// </summary>
    /// <summary>같은 유형인데 알림 때를 아직 안 정한 방 (gen_quest_fx.py BOSS_CLEAR_NOTICE_PENDING 과 같음). 12-05 로 비움 — 233325 es111 · 10081915 es77 모두 QuestRooms (#55)</summary>
    static readonly HashSet<int> PendingRooms = new();

    /// <summary>
    /// #55 (12-05): 퀘스트 달성 알림 방(QuestRooms)은 그 퀘스트에 그 방 처치 목표(type 6, code = 방)가 있고, 그 방이 그 퀘스트 미션의 방이며,
    /// 퀘스트가 미션 클리어 퀘스트 완료 뒤에 받는 것이면(늘 클리어한 미션 진행) 12-03 장면 생략 규칙의 예외 방(AlwaysPlayRooms)이어야 함 — 아니면 장면이 절대 안 나옴
    /// </summary>
    [Fact]
    public void Issue55_quest_notice_rooms_have_kill_objective_in_room()
    {
        var d = Repo();
        Assert.True(RoomBossNoticeRules.IsQuestNotice(233325, 661));
        Assert.False(RoomBossNoticeRules.IsQuestNotice(233325, 710));   // 같은 방 미션퀘로는 안 틂
        Assert.True(RoomBossNoticeRules.IsQuestNotice(10081915, 365));   // es77 (12-05 사용자 결정)
        Assert.True(RoomBossNoticeRules.AlwaysPlaysScene(10081915));
        Assert.False(RoomBossNoticeRules.AlwaysPlaysScene(233325));      // es111 은 생략 규칙 그대로
        foreach (var (map, qid) in RoomBossNoticeRules.QuestRooms)
        {
            Assert.True(d.Quests.TryGetValue(qid, out var q), $"퀘스트 {qid} 없음");
            Assert.Contains(q!.Objectives, o => o.Type == 6 && o.Code == map && o.Count > 0);
            var mission = d.MissionOfMap(map);
            Assert.NotNull(mission);
            Assert.True(d.MissionMapAssembled(map), $"방 {map} 조립 안 됨");
            if (mission!.OkQuest == q.ReqQuest)
                Assert.True(RoomBossNoticeRules.AlwaysPlaysScene(map), $"방 {map}: 퀘스트 {qid} 는 클리어 퀘스트 {mission.OkQuest} 뒤에만 진행 — 생략 규칙 예외(AlwaysPlayRooms)가 아니면 장면이 안 나옴");
            else
                Assert.False(RoomBossNoticeRules.AlwaysPlaysScene(map), $"방 {map}: 첫 진행에서 나오는 장면인데 생략 규칙 예외에 들어 있음");
            Assert.False(RoomBossNoticeRules.SceneActorMobs.ContainsKey(map), $"방 {map} 은 장면 배우 몹 표와 겹침");
            _out.WriteLine($"방 {map}: 퀘스트 {qid} {q.Title} 달성 → 방 보스 처치 알림 (미션 {mission.Id} 클리어 퀘스트 {mission.OkQuest})");
        }
    }

    [Fact]
    public void Issue54_every_assembled_boss_clear_room_has_notice_target()
    {
        var d = Repo();
        var path = Path.Combine(Root().FullName, "data", "quest_fx_scenes.csv");
        var lines = File.ReadAllLines(path).Where(l => !l.StartsWith("#")).ToList();
        var head = lines[0].Split(',');
        int iw = Array.IndexOf(head, "when"), ik = Array.IndexOf(head, "key"), isc = Array.IndexOf(head, "scene");
        int rooms = 0;
        var missing = new List<string>();
        foreach (var l in lines.Skip(1))
        {
            var c = l.Split(',');
            if (c[iw] != "bossclear") continue;
            int map = int.Parse(c[ik]);
            if (PendingRooms.Contains(map)) { _out.WriteLine($"방 {map} es{c[isc]}: 알림 때 미정 — GitHub #55 (원작 서버 조건 모름, 사용자 확정 대기)"); continue; }
            bool mission = d.MissionOfMap(map) != null, built = d.MissionMapAssembled(map);
            if (!mission || !built) { _out.WriteLine($"방 {map} es{c[isc]}: {(mission ? "미션 방이지만 조립 안 됨(원작 xml 없음)" : "미션 방 아님")} — 대상 밖"); continue; }
            rooms++;
            var targets = d.Spawns.Where(s => s.MapId == map && d.Monsters.TryGetValue(s.MonsterId, out var md) && RoomBossNoticeRules.IsTarget(map, s.MonsterId, md.Boss))
                                  .Select(s => s.MonsterId).Distinct().ToList();
            bool questNotice = RoomBossNoticeRules.QuestRooms.ContainsKey(map);   // #55 퀘스트 달성 알림 방
            _out.WriteLine($"방 {map} es{c[isc]}: 알림 대상 {string.Join(" · ", targets)}{(questNotice ? $" · 퀘스트 {RoomBossNoticeRules.QuestRooms[map]} 달성" : "")}");
            if (targets.Count == 0 && !questNotice) missing.Add($"{map} es{c[isc]}");
        }
        Assert.True(rooms >= 20, $"조립된 보스 처치 장면 방이 너무 적음 ({rooms})");
        Assert.True(missing.Count == 0, "알림 대상이 없어 보스 처치 장면이 안 나오는 방: " + string.Join(", ", missing));
    }
}
