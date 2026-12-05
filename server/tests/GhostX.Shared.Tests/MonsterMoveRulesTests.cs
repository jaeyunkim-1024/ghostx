using System.IO;
using System.Linq;
using GhostX.Shared.Data;
using GhostX.Shared.Rules;
using Xunit;

namespace GhostX.Shared.Tests;

/// <summary>F-05 (게시판 #89): 걷기 동작 없는 원작 모델 몬스터는 서버 이동 0 — 미션 14 생명의 수레바퀴 140083</summary>
public class MonsterMoveRulesTests
{
    [Fact]
    public void Wheels_and_cannon_do_not_move_others_keep_speed()
    {
        var root = TestRepo.Root() ?? throw new DirectoryNotFoundException("리포 data/ 폴더를 찾지 못함");
        var d = GameData.LoadFromDirectory(Path.Combine(root.FullName, "data"));
        Assert.Equal(0f, MonsterMoveRules.Speed(d.Monsters[140083]));   // 생명의 수레바퀴 (미션 14)
        var still = d.Monsters.Values.Where(x => MonsterMoveRules.NoWalkModels.Contains(x.Model)).Select(x => x.Id).OrderBy(x => x).ToList();
        Assert.Contains(180118, still);   // 수호의 수레바퀴 (미션 18)
        Assert.Contains(180117, still);   // 빼마 대포
        var walker = d.Monsters.Values.First(x => !MonsterMoveRules.NoWalkModels.Contains(x.Model));
        Assert.Equal(walker.MoveSpeed, MonsterMoveRules.Speed(walker));
    }
}
