using System.Linq;
using GhostX.Shared.Data;
using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

/// <summary>
/// 리메이크 조정값 (data/tuning.csv — 사용자 결정 2026-11-28 N5 · N6 · P6 추천안, 01.Rebuild/00.설계/09-결정_적용_수치.md). 기능당 기본 동작만 (세부는 사용자 플레이 확인)
/// </summary>
public class TuningRulesTests
{
    static GameData Data()
    {
        var d = TestRepo.Root();
        return GameData.LoadFromDirectory(Path.Combine(d!.FullName, "data"));
    }

    [Fact]
    public void Enchant_up_half_down_quarter_of_rimae()
    {
        var t = Data().Tuning;
        Assert.Equal(5, NpcFnRules.EnchantDurability(t, 2));
        Assert.Equal(30, NpcFnRules.EnchantApply(t, 20, 20, true));
        Assert.Equal(15, NpcFnRules.EnchantApply(t, 20, 20, false));
    }

    [Fact]
    public void Jewel_catalyst_is_floor_grade()
    {
        var t = Data().Tuning;
        Assert.Equal(new[] { 0, 83, 12, 4, 1 }, NpcFnRules.JewelGradeChances(t, 2));   // 증폭옥 촉매 = 중급 이상
        Assert.Equal(5, NpcFnRules.JewelRollGrade(t, 250000104, new Random(1)));          // 진귀한 = 최상급
    }

    [Fact]
    public void Bp_shop_sells_both_reset_contracts_at_tuning_price()
    {
        var d = Data();
        foreach (var item in new[] { 240000003, 240000002 })
            Assert.Contains(d.Npcs[10].Shops.Values.SelectMany(s => s), x => x.ItemId == item && x.Price == 6000 && x.Currency == ShopCurrency.Bp);
    }
}
