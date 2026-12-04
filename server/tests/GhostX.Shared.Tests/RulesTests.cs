using GhostX.Shared.Data;
using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

public class RulesTests
{
    static GameData Data()
    {
        var d = TestRepo.Root();
        return GameData.LoadFromDirectory(Path.Combine(d!.FullName, "data"));
    }

    [Fact]
    public void Design_example_player_hits_monster_a_about_15()
    {
        // 설계 §6-2 예: Lv1(ATK 10 + 무기 5 = 15) 기본공격 → 몬스터A(DEF 2) ≈ 15 → HP 60 이면 4~5대
        var exp = CombatFormula.Expected(15, 1.0, 0, 2, 1, 1);
        Assert.InRange(exp, 14.5, 15.0);
        var rng = new Random(1234);
        int hp = 60, hits = 0;
        var counts = new List<int>();
        for (int trial = 0; trial < 200; trial++)
        {
            hp = 60; hits = 0;
            while (hp > 0) { hp -= CombatFormula.Roll(15, 1.0, 0, 2, 1, 1, 0.05, 1.5, 0.8, 1.2, rng).Damage; hits++; }
            counts.Add(hits);
        }
        Assert.InRange(counts.Average(), 3.8, 5.0);
        Assert.All(counts, c => Assert.InRange(c, 3, 5));
    }

    [Fact]
    public void Design_example_monster_a_hits_lv1_with_armor_about_7()
    {
        // 설계 §6-3 검산: 몬스터A(ATK 8, Lv1) → Lv1(DEF 5+방어구 3) ≈ 7
        Assert.Equal(7, (int)Math.Round(CombatFormula.Expected(8, 1.0, 0, 8, 1, 1)));
        // 보스 내려찍기는 Lv6 파티원(DEF ~18)에게 약 50
        Assert.InRange(CombatFormula.Expected(30, 2.0, 0, 18, 7, 6), 50, 56);
    }

    [Fact]
    public void Variance_crit_level_clamp_and_minimum_one()
    {
        var rng = new Random(7);
        for (int i = 0; i < 500; i++)
        {
            var h = CombatFormula.Roll(100, 1, 0, 0, 1, 1, 0, 1.5, 0.8, 1.2, rng);   // #25 플레이어 범위 80 ~ 120%
            Assert.InRange(h.Damage, 80, 120);
            Assert.False(h.Crit);
        }
        var always = CombatFormula.Roll(100, 1, 0, 0, 1, 1, 1.0, 1.5, 0.8, 1.2, new Random(1));
        Assert.True(always.Crit);
        Assert.InRange(always.Damage, 120, 180);

        Assert.Equal(1.3, CombatFormula.LevelFactor(30, 1));
        Assert.Equal(0.5, CombatFormula.LevelFactor(1, 30));
        Assert.Equal(1.05, CombatFormula.LevelFactor(6, 5), 6);
        Assert.Equal(1, CombatFormula.Roll(1, 0.01, 0, 10000, 1, 30, 0, 1, 0.8, 1.2, new Random(1)).Damage);
    }

    [Fact]
    public void Stats_by_weapon_family()
    {
        var d = Data();
        var segeom = StatCalc.Compute(d, 1, new[] { 10001 });
        Assert.Equal(89f, segeom.Atk, 3);          // (10 + 로렐라이 원작 공격 82·76 의 가운데 79) × 1.00
        Assert.Equal(1220, segeom.MaxHp);          // 원작 HUD 직선 Lv1 = 1535 − 35 × 9
        Assert.Equal(0.20f, segeom.AttackInterval);
        Assert.Equal(1, segeom.FamilyId);

        var daegeom = StatCalc.Compute(d, 1, new[] { 30001, 2201 });
        Assert.Equal(103f, daegeom.Atk, 3);        // 10 + 모비딕 93 (계열 공격 배율 없음 — 원작)
        Assert.Equal(1301, daegeom.MaxHp);         // 1220 × 1.05 + 방어구 20
        Assert.Equal(9f, daegeom.Def, 3);          // 5 + 3 + 1
        Assert.Equal(2.6f, daegeom.AttackRange);

        var mount = StatCalc.Compute(d, 10, new[] { 40002 });
        Assert.Equal(10f + 50f, mount.Atk, 3);           // 레오파드 원작 공격 51·49 → 50, 배율 없음 (Lv10 기본 10 — atk_per_lv 0, 공격 성장은 스탯 힘: 2026-11-28 EQUIP)
        Assert.Equal(1842, mount.MaxHp);           // 1535 × 1.2
        Assert.Equal(6.5f, mount.MoveSpeed, 3);    // 5 × 1.3

        var knuckle = StatCalc.Compute(d, 1, new[] { 50001, 2301 });
        Assert.Equal(0.05f + 0.05f + 0.03f, knuckle.CritRate, 4);

        var bare = StatCalc.Compute(d, 1, Array.Empty<int>());
        Assert.Equal(0, bare.FamilyId);
        Assert.Equal(10f, bare.Atk);
    }

    [Fact]
    public void Exp_party_bonus_low_level_penalty_and_level_up()
    {
        var d = Data();
        Assert.Equal(12, ExpRules.ForMember(12, 1, 1, 1));
        Assert.Equal(7, ExpRules.ForMember(12, 2, 1, 1));        // 12 × 1.1 / 2 = 6.6
        Assert.Equal(1200 * 1.3 / 4, ExpRules.PartyShare(1200, 4), 6);
        Assert.Equal(6, ExpRules.ForMember(12, 1, 6, 1));        // 5레벨 이상 낮음 → ×0.5
        Assert.Equal(12, ExpRules.ForMember(12, 1, 5, 1));       // 4레벨 차이는 그대로

        // 경험치 표 = 예전 식 × k 25 (data/tuning.csv exp.k — 2026-11-28 사용자 결정 15 → 2026-11-30 피드백 19 사용자 결정 25)
        var g = ExpRules.Add(d, 1, 1245, 12);                    // 1,257 ≥ 1,250 → Lv2, 7 남음
        Assert.Equal(2, g.Level);
        Assert.Equal(7, g.Exp);
        Assert.Equal(1, g.LevelsGained);

        var big = ExpRules.Add(d, 1, 0, 9740 * 25);              // 누적 243,500 = Lv10 (만렙 60 이라 더 오를 수 있음)
        Assert.Equal(10, big.Level);
        Assert.Equal(0, big.Exp);
        Assert.Equal(9, big.LevelsGained);
        var past10 = ExpRules.Add(d, 10, 0, 3150 * 25 + 100);     // 예전 만렙 10 에서도 계속 오름
        Assert.Equal(11, past10.Level);
        Assert.Equal(100, past10.Exp);
        var top = ExpRules.Add(d, 1, 0, 205274036L);             // 누적 = 만렙 60 (B안 2026-12-04 — Lv13+ × L/12 곡선 · 12-04 후속 Lv50~59 × 1.7)
        Assert.Equal(60, top.Level);
        Assert.Equal(0, top.Exp);
        var capped = ExpRules.Add(d, 60, 0, 500);
        Assert.Equal(60, capped.Level);
        Assert.Equal(0, capped.Exp);
    }
}
