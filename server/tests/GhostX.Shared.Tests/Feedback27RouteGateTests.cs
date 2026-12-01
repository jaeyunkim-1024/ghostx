using GhostX.Shared.Data;
using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

/// <summary>피드백 #27 (2026-12-01): 133 지하수로3 → 157 주차장 B3 = 원작 닫힌 문(route flag 0) — 그 맵 목표 퀘스트 진행 중일 때만 열림 (Shared RouteGateRules)</summary>
public class Feedback27RouteGateTests
{
    static GameData Load()
    {
        var root = TestRepo.Root() ?? throw new DirectoryNotFoundException("리포 data/ 폴더를 찾지 못함");
        return GameData.LoadFromDirectory(Path.Combine(root.FullName, "data"));
    }

    [Fact]
    public void Sewer_to_parking_opens_only_with_quest_targeting_parking()
    {
        var d = Load();
        Assert.True(RouteGateRules.IsQuestGate(133, 157));
        // 퀘스트 없음 (신고한 Lv9 캐릭터) → 닫힘: 원작처럼 표지 · 안내 · 이동 없음
        Assert.False(RouteGateRules.Open(d, 133, 157, new int[0]));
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
        // 여는 조건 근거를 아직 확인 안 한 다른 flag 0 출구는 이 표에 없음 → 예전처럼 열림 (04 문서 §7)
        Assert.False(RouteGateRules.IsQuestGate(181, 182));
        Assert.True(RouteGateRules.Open(d, 181, 182, new int[0]));
    }
}
