using GhostX.Shared.Data;
using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

/// <summary>요괴병기 메뉴 규칙 + 원작 값 (01.Rebuild/03.원작_동작_분석/18-요괴병기_메뉴.md)</summary>
public class ArmMenuRulesTests
{
    static GameData Repo()
    {
        var d = TestRepo.Root();
        if (d == null) throw new DirectoryNotFoundException("리포 data/ 폴더를 찾지 못함");
        return GameData.LoadAndValidate(n => { var p = Path.Combine(d.FullName, "data", n); return File.Exists(p) ? File.ReadAllText(p) : null; });
    }

    [Fact]
    public void Original_create_recipes_seeds_and_combines_are_loaded()
    {
        var d = Repo();
        // 원작 한국판 list_arm 10002 비류: level 1, item 170021002×5 · 170031001×2 · 170013005×1 · 130000001×3, 시드 160000001
        var c = d.ArmCreates[10002];
        Assert.Equal((1, 160000001), (c.ReqLevel, c.Seed));
        Assert.Equal(new[] { (170021002, 5), (170031001, 2), (170013005, 1), (130000001, 3) }, c.Materials.ToArray());
        Assert.Equal(10002, d.SeedWeapons[160000001]);
        Assert.Equal(ItemType.Seed, d.Items[160000001].Type);
        Assert.Equal(ItemType.Material, d.Items[170021002].Type);
        Assert.Equal(250, d.Items[170021002].Stack);   // master item.csv max
        // 원작 조합표: 타이거샤크 + 비룡 → 로렐라이 (순서 무관)
        Assert.Equal(10001, d.CombinesOf(50009, 30002).Single().Result);
        Assert.Empty(d.CombinesOf(10001, 10002));
        Assert.All(d.ArmCombines.GroupBy(x => (Math.Min(x.A, x.B), Math.Max(x.A, x.B))), g => Assert.Equal(100f, g.Sum(x => x.Chance), 2));
    }

    [Fact]
    public void Bank_expand_costs_and_level_rules_follow_original_text()
    {
        // s_01972 1500 · s_01973 2만 · s_01974 10만 (2 → 5칸), 그 뒤 −1
        Assert.Equal(new long[] { 1500, 20000, 100000, -1 }, new[] { 2, 3, 4, 5 }.Select(ArmMenuRules.ExpandCost));
        // 사용자 결정 12-03: 창고 처음부터 8칸 전부 (원작 2) → 확장 메뉴는 늘 s_01557
        Assert.Equal(8, ArmMenuRules.BankSlotsStart);
        Assert.Equal(ArmMenuRules.BankSlotsMax, ArmMenuRules.BankSlotsStart);
        Assert.True(ArmMenuRules.BankSlotsStart >= ArmMenuRules.BankSlotsByGold);
        Assert.Equal("더이상 확장이 불가능합니다.", ArmMenuRules.ExpandAsk(ArmMenuRules.BankSlotsStart));
        // s_01898: 캐릭터보다 5 이상 높으면 못 데리고 다님
        Assert.True(ArmMenuRules.CanCarry(10, 14));
        Assert.False(ArmMenuRules.CanCarry(10, 15));
        // s_01904: 결과보다 3 이상 낮으면 합성 불가
        Assert.True(ArmMenuRules.CanCombine(6, 8));
        Assert.False(ArmMenuRules.CanCombine(5, 8));
    }

    [Fact]
    public void Combine_odds_weapon_90_mount_10_and_souls_split()
    {
        var results = new List<ArmCombineDef> { new() { Result = 30011, Chance = 90 }, new() { Result = 40007, Chance = 10 } };
        var rng = new Random(1234);
        int mounts = Enumerable.Range(0, 10000).Count(_ => ArmMenuRules.PickCombine(results, rng) == 40007);
        Assert.InRange(mounts, 850, 1150);
        Assert.Equal(30011, ArmMenuRules.PreviewCombine(results));
        Assert.Equal((1, 2, 3), ArmMenuRules.SplitSouls(10203));
        Assert.Equal(3, ArmMenuRules.ReleaseSoulUnits(Repo(), 10002));   // 비류 생성 재료 요혼 1% ×3 (추정 규칙)
    }

    [Theory]
    [InlineData("번개돌이7", ArmMenuRules.NameCheck.Ok)]
    [InlineData("abcdefghijklmn", ArmMenuRules.NameCheck.Ok)]
    [InlineData("한글일곱글자다", ArmMenuRules.NameCheck.Ok)]
    [InlineData("한글여덟글자이다", ArmMenuRules.NameCheck.TooLong)]
    [InlineData("a", ArmMenuRules.NameCheck.TooShort)]
    [InlineData("", ArmMenuRules.NameCheck.Empty)]
    [InlineData("두 글자", ArmMenuRules.NameCheck.Space)]
    [InlineData("ㅋㅋ", ArmMenuRules.NameCheck.BadChar)]
    public void Name_rules_follow_original_messages(string name, ArmMenuRules.NameCheck expect) =>
        Assert.Equal(expect, ArmMenuRules.CheckName(name));
}
