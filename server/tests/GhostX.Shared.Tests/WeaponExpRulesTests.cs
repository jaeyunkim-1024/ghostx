using GhostX.Shared.Data;
using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

/// <summary>요괴병기 경험치·레벨 규칙 + 원작 값 (01.Rebuild/03.원작_동작_분석/16-요괴병기_경험치_레벨.md)</summary>
public class WeaponExpRulesTests
{
    static GameData Repo()
    {
        var d = TestRepo.Root();
        if (d == null) throw new DirectoryNotFoundException("리포 data/ 폴더를 찾지 못함");
        return GameData.LoadAndValidate(n => { var p = Path.Combine(d.FullName, "data", n); return File.Exists(p) ? File.ReadAllText(p) : null; });
    }

    [Fact]
    public void Every_weapon_has_original_base_level_and_exp_table_to_59()
    {
        var d = Repo();
        foreach (var it in d.Items.Values.Where(i => i.Type == ItemType.Weapon)) Assert.True(d.WeaponLevels.ContainsKey(it.Id), $"{it.Id}");
        // 원작 한국판 list_arm level
        Assert.Equal(8, d.WeaponLevels[10001].BaseLevel);   // 로렐라이
        Assert.Equal(1, d.WeaponLevels[10002].BaseLevel);   // 비류
        Assert.Equal((10005, 13), (d.WeaponLevels[10001].EvolveTo, d.WeaponLevels[10001].EvolveLevel));   // 로렐라이 → 옥토퍼스 Lv13
        // 캐릭터 exp.csv 와 같은 표 (12-05 사용자 결정 — 원작 「캐릭터와 같은 양 · 같은 식」, B안 곡선 그대로), 최고 59 (중국판 얼티밋 최고 level·진화 사슬 — 2026-11-27, 52 는 NEXT "-" 표시 규칙)
        for (int lv = 1; lv <= 58; lv++) Assert.Equal(d.ExpToNext(lv), d.WeaponExpToNext(lv));
        Assert.Equal(59, GameData.WeaponMaxLevel);
        Assert.Equal(52, GameData.WeaponNextHiddenLevel);
        Assert.Equal(-1, d.WeaponExpToNext(59));
        Assert.True(d.WeaponExpToNext(52) > 0 && d.WeaponExpToNext(58) > 0);
        // 원작 진화 사슬이 모두 최고 레벨 안에서 닿음 (예 현소의 칼날 → 파천의 칼날 Lv59)
        foreach (var w in d.WeaponLevels.Values) Assert.True(w.BaseLevel <= GameData.WeaponMaxLevel && (w.EvolveTo == 0 || w.EvolveLevel <= GameData.WeaponMaxLevel), $"{w.WeaponId}");
        Assert.Equal(59, d.WeaponLevels[30069].BaseLevel);   // 파천의 칼날 (중국판 list_arm level)
    }

    [Fact]
    public void Evolve_target_follows_original_table_and_level()
    {
        var d = Repo();
        Assert.Equal(0, WeaponExpRules.EvolveTarget(d, 10001, 12));
        Assert.Equal(10005, WeaponExpRules.EvolveTarget(d, 10001, 13));   // 로렐라이 → 옥토퍼스 Lv13
        Assert.Equal(10009, WeaponExpRules.EvolveTarget(d, 10002, 5));    // 비류 → 섬뢰
        Assert.Equal(0, WeaponExpRules.EvolveTarget(d, 10005, 52));       // 옥토퍼스는 다음 진화 없음
        // 진화 결과는 모두 게임 자료에 있고, 진화 레벨 = 결과 병기의 원작 level (원작 규칙)
        foreach (var w in d.WeaponLevels.Values.Where(x => x.EvolveTo != 0 && d.Items.ContainsKey(x.EvolveTo)))
            Assert.Equal(d.WeaponLevels[w.EvolveTo].BaseLevel, w.EvolveLevel);
    }

    [Fact]
    public void Level_of_new_weapon_is_base_level()
    {
        var d = Repo();
        Assert.Equal(8, WeaponExpRules.LevelOf(d, 10001, 0));
        Assert.Equal(12, WeaponExpRules.LevelOf(d, 10001, 12));
    }

    [Fact]
    public void Add_levels_up_carries_over_and_stops_at_59()
    {
        var d = Repo();
        long n8 = d.WeaponExpToNext(8);
        var g = WeaponExpRules.Add(d, 8, n8 - 10, 17);
        Assert.Equal((9, 7L, 1), (g.Level, g.Exp, g.LevelsGained));
        g = WeaponExpRules.Add(d, 1, 0, d.WeaponExpToNext(1) + d.WeaponExpToNext(2) + 5);   // 두 번 오름
        Assert.Equal((3, 5L, 2), (g.Level, g.Exp, g.LevelsGained));
        g = WeaponExpRules.Add(d, 52, 0, d.WeaponExpToNext(52) + 3);      // 52 넘어서도 오름 (NEXT 는 "-" 표시만)
        Assert.Equal((53, 3L, 1), (g.Level, g.Exp, g.LevelsGained));
        g = WeaponExpRules.Add(d, 58, 0, 1_000_000_000);
        Assert.Equal((59, 0L), (g.Level, g.Exp));
        g = WeaponExpRules.Add(d, 59, 0, 100);
        Assert.Equal((59, 0L, 0, 0L), (g.Level, g.Exp, g.LevelsGained, g.Added));
    }

    [Fact]
    public void Attack_multiplier_and_stat_growth_are_original_formula()
    {
        // 중국판 exe 0x6fbeb5: (min+max) × (14L + 86) × 0.005
        Assert.Equal(1f, WeaponExpRules.AtkMul(1));
        Assert.Equal(1.98f, WeaponExpRules.AtkMul(8), 3);
        Assert.Equal(2.26f, WeaponExpRules.AtkMul(10), 3);
        Assert.Equal(9.12f, WeaponExpRules.AtkMul(59), 3);   // 원작 식은 레벨 상한·꺾임 없이 1차식 (exe 에 레벨 비교 없음) — 파천의 칼날 Lv59
        // 0x6fc12b: stat + (L − 1) × statplus
        // 한국판 출신 = 한국판 list_arm stat (statplus 없음 → 레벨로 안 늘어남, 2026-11-27 KR 우선): 로렐라이 "0 3 0 0 0"
        var d = Repo();
        var w = d.WeaponLevels[10001];
        Assert.Equal(0, WeaponExpRules.Stat(w, 0, 8));
        Assert.Equal(3, WeaponExpRules.Stat(w, 1, 8));
        Assert.Equal(3, WeaponExpRules.Stat(w, 1, 30));
        // 중국판 전용 = 중국판 stat·statplus: 더스트 40003 stat "10 10 30 2 10", statplus "9 9 16 2 1"
        var dust = d.WeaponLevels[40003];
        Assert.Equal(10 + 19 * 9, WeaponExpRules.Stat(dust, 0, 20));
        Assert.Equal(30 + 19 * 16, WeaponExpRules.Stat(dust, 2, 20));
        // 무기 ATK 만 배율 — StatCalc
        var lv1 = StatCalc.Compute(d, 1, new[] { 10001 }, 1);
        var lv8 = StatCalc.Compute(d, 1, new[] { 10001 }, 8);
        Assert.Equal(d.Items[10001].Atk * 0.98f, lv8.Atk - lv1.Atk, 2);
    }

    [Fact]
    public void Orb_split_follows_original_0x447980()
    {
        static string S(List<WeaponExpRules.Orb> l) => string.Join(" ", l.Select(o => $"{o.Amount}{(o.Big ? "B" : "s")}{(o.Red ? "r" : "g")}"));
        Assert.Equal("17sg", S(WeaponExpRules.Split(17, 2000)));                 // < 80: 작은 초록 1개
        Assert.Equal("80sg 20sg", S(WeaponExpRules.Split(100, 2000)));          // 80씩 + 나머지
        Assert.Equal("80sg 80sg 80sg 80sg 0sg", S(WeaponExpRules.Split(320, 9999)));   // 나머지 0 도 구슬 (원작 그대로)
        Assert.Equal("80sg 80sg 80sg 160Bg 60Bg", S(WeaponExpRules.Split(460, 9999)));  // 400~559
        Assert.Equal("860Br", S(WeaponExpRules.Split(860, 0)));                  // 남은 양 0 → 큰 빨간 하나
        // 860 / 2610 > 0.1 → 261 의 배수 783 큰 빨간 + 77 → 77 작은 초록
        Assert.Equal("783Br 77sg", S(WeaponExpRules.Split(860, 2610)));
        // 1000 / 100000 ≤ 0.1 → 320 ×3 작은 빨간 + 40 작은 초록
        Assert.Equal("320sr 320sr 320sr 40sg", S(WeaponExpRules.Split(1000, 100000)));
        Assert.Equal(0.3f, WeaponExpRules.Split(17, 2000)[0].Size);
    }
}
