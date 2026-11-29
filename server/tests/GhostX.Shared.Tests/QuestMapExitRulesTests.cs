using System.Collections.Generic;
using GhostX.Shared.Data;
using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

/// <summary>QA 52 출구 없는 퀘스트 맵 들어온 자리 돌아가는 출구 (1008 창고 → 120)</summary>
public class QuestMapExitRulesTests
{
    [Fact]
    public void Exitless_map_gets_return_exit_at_spawn()
    {
        var area = new WalkArea(1008, new List<WalkArea.Rect> { new WalkArea.Rect { X0 = -20, X1 = 8, Z0 = -6, Z1 = 8, Code = 0 } }, new List<WalkArea.Box>());
        var map = new MapDef { Id = 1008, SpawnX = 0, SpawnZ = 0 };
        var e = QuestMapExitRules.AddReturnExit(area, map, 120);
        Assert.NotNull(e);
        Assert.Equal(1120, e!.Code);
        Assert.Equal("walk", WalkArea.ExitKind(e.Code));                 // 안내 「나간다」
        Assert.Equal(120, WalkArea.Destination(e));
        Assert.Same(e, area.ExitNear(0, 0, 1.5f));
        Assert.False(QuestMapExitRules.HasOriginalExit(area));          // 들어가는 조건 · 달성 뒤 돌려보내기는 예전 그대로
        Assert.Null(QuestMapExitRules.AddReturnExit(area, map, 120));   // 두 번 안 붙음
    }
}
