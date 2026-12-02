using GhostX.Shared.Data;
using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

/// <summary>
/// GitHub #25 데미지 랜덤 범위 (2026-12-02 사용자 확정): 플레이어 → 몬스터 0.8 ~ 1.2 · 몬스터 → 플레이어 0.8 ~ 1.0 ·
/// 요괴병기 패시브 지속 피해 틱마다 플레이어 범위 · Y 정보창 「최소~최대」.
/// </summary>
public class DamageVariance25Tests
{
    static readonly GameData D = GameData.LoadFromDirectory(Path.Combine(TestRepo.Root()!.FullName, "data"));

    [Fact]
    public void Confirmed_values_are_in_tuning_csv()
    {
        var t = D.Tuning;
        Assert.Equal((80, 120, 80, 100), (t.PlayerVarMinPct, t.PlayerVarMaxPct, t.MobVarMinPct, t.MobVarMaxPct));
        Assert.Equal((0.8, 1.2), DamageVarianceRules.Player(t));
        Assert.Equal((0.8, 1.0), DamageVarianceRules.Mob(t));
    }

    [Fact]
    public void Player_hits_cover_80_to_120_and_average_100()
    {
        var (lo, hi) = DamageVarianceRules.Player(D.Tuning);
        var rng = new Random(25);
        var all = new List<int>();
        for (int i = 0; i < 20000; i++)
        {
            var h = CombatFormula.RollRaw(1000, 0, 1, 1, 0, 1.5, lo, hi, rng);
            Assert.InRange(h.Damage, 800, 1200);
            all.Add(h.Damage);
        }
        Assert.InRange(all.Average(), 990, 1010);   // 평균은 그대로 (기대값 · 툴팁과 같음)
        Assert.True(all.Min() < 810 && all.Max() > 1190);   // 범위 끝까지 실제로 나옴
    }

    [Fact]
    public void Monster_hits_never_exceed_1x_and_average_90()
    {
        var (lo, hi) = DamageVarianceRules.Mob(D.Tuning);
        var rng = new Random(2025);
        var all = new List<int>();
        for (int i = 0; i < 20000; i++)
        {
            var h = CombatFormula.Roll(1000, 1, 0, 0, 1, 1, 0, 1.5, lo, hi, rng);   // 치명 0 — 편차만
            Assert.InRange(h.Damage, 800, 1000);
            all.Add(h.Damage);
        }
        Assert.InRange(all.Average(), 895, 905);   // 받는 피해 평균 약 10% 감소
        Assert.Equal(1000, CombatFormula.Expected(1000, 1, 0, 0, 1, 1), 6);   // 기대값(툴팁)은 편차 없이 그대로
    }

    [Fact]
    public void Dot_tick_rolls_each_tick_in_player_range_minimum_one()
    {
        var (lo, hi) = DamageVarianceRules.Player(D.Tuning);
        double per = ArmPassiveRules.DotPerTickExpected(500, 5);
        Assert.Equal(100, per, 6);
        var rng = new Random(9);
        var ticks = Enumerable.Range(0, 2000).Select(_ => CombatFormula.RollScaled(per, lo, hi, rng)).ToList();
        Assert.All(ticks, x => Assert.InRange(x, 80, 120));
        Assert.True(ticks.Distinct().Count() > 10);   // 예전처럼 고정값이 아님
        Assert.Equal(1, CombatFormula.RollScaled(0.2, lo, hi, rng));   // 최소 1
    }

    [Fact]
    public void Info_window_shows_min_max_of_player_range()
    {
        Assert.Equal((346, 520), DamageVarianceRules.DisplayRange(433, D.Tuning));
        Assert.Equal("346~520", DamageVarianceRules.DisplayText(433, D.Tuning));
        Assert.Equal("0", DamageVarianceRules.DisplayText(0, D.Tuning));
    }

    [Fact]
    public void Bad_range_falls_to_1x_and_validator_reports()
    {
        Assert.False(DamageVarianceRules.Valid(120, 80));
        Assert.False(DamageVarianceRules.Valid(0, 100));
        Assert.False(DamageVarianceRules.Valid(80, 501));
        Assert.True(DamageVarianceRules.Valid(100, 100));
        var t = new TuningDef { PlayerVarMinPct = 120, PlayerVarMaxPct = 80 };
        Assert.Equal((1.0, 1.0), DamageVarianceRules.Player(t));
        Assert.Equal((1.0, 1.0), DamageVarianceRules.Mob(t));   // -1 = 없음
    }
}
