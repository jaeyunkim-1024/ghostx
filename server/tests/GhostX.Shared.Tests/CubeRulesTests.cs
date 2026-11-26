using GhostX.Shared.Data;
using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

/// <summary>큐브·요혼 규칙 + 원작 값 (01.Rebuild/03.원작_동작_분석/14-큐브_요혼.md)</summary>
public class CubeRulesTests
{
    static GameData Repo()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "data", "player.csv"))) d = d.Parent;
        if (d == null) throw new DirectoryNotFoundException("리포 data/ 폴더를 찾지 못함");
        return GameData.LoadAndValidate(n => { var p = Path.Combine(d.FullName, "data", n); return File.Exists(p) ? File.ReadAllText(p) : null; });
    }

    [Fact]
    public void Original_cubes_and_souls_are_loaded()
    {
        var d = Repo();
        // 원작 한국판 list_cube.xml soulmax
        Assert.Equal(new[] { 267, 942, 1719, 4608, 10164 }, new[] { 120000001, 120000002, 120000003, 120000004, 120000005 }.Select(i => d.Cubes[i].SoulMax));
        Assert.Equal(new[] { 10009, 30002, 50009, 10003, 10005 }, d.Cubes[120000001].Arms);
        // 요혼 1개 양 = 번호 − 130000000 (중국판 exe 0x79033a)
        foreach (var s in d.Souls.Values) Assert.Equal(s.ItemId - 130000000, s.Units);
        Assert.All(d.Souls.Keys, id => Assert.Equal(100, d.Items[id].Stack));
        Assert.All(d.Cubes.Keys, id => Assert.Equal(ItemType.Cube, d.Items[id].Type));
    }

    [Fact]
    public void Charge_takes_only_what_fits()
    {
        Assert.Equal(CubeRules.ChargeCheck.Ok, CubeRules.Charge(267, 0, 100, 5, out var n));
        Assert.Equal(2, n);
        Assert.Equal(CubeRules.ChargeCheck.Ok, CubeRules.Charge(267, 200, 1, 100, out n));
        Assert.Equal(67, n);
        Assert.Equal(CubeRules.ChargeCheck.Ok, CubeRules.Charge(267, 200, 1, 10, out n));
        Assert.Equal(10, n);
        Assert.Equal(CubeRules.ChargeCheck.TooPure, CubeRules.Charge(267, 200, 100, 5, out _));
        Assert.Equal(CubeRules.ChargeCheck.Full, CubeRules.Charge(267, 267, 1, 5, out _));
    }

    [Fact]
    public void Convert_goes_one_step_down_and_pick_uses_only_real_candidates()
    {
        var d = Repo();
        Assert.Equal(130000100, CubeRules.LowerSoul(d, 130010000)!.ItemId);
        Assert.Equal(130000001, CubeRules.LowerSoul(d, 130000100)!.ItemId);
        Assert.Null(CubeRules.LowerSoul(d, 130000001));

        var cube = new CubeDef { Id = 1, SoulMax = 10 };
        cube.Arms.AddRange(new[] { 30006, 0, 20005, 0, 0 });
        var rng = new Random(1);
        var seen = new HashSet<int>();
        for (int i = 0; i < 200; i++) seen.Add(CubeRules.Pick(cube, rng));
        Assert.Equal(new HashSet<int> { 30006, 20005 }, seen);
    }
}
