using GhostX.Shared.Data;
using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

/// <summary>
/// GitHub #12 능력치 반영 · 데미지 밸런스 + #14 요괴병기 스킬 거리별 감소 (2026-12-02 사용자 확정).
/// 힘 = 기본 공격 쪽 · 기 = 스킬 요력 몫(원작 elementmulti · elementadditional) · 속 = 치명 확률 및 치명 배율(상한) · 스킬 범위 끝 40% 직선 감소.
/// </summary>
public class DamageBalance12Tests
{
    static readonly GameData D = GameData.LoadFromDirectory(Path.Combine(TestRepo.Root()!.FullName, "data"));

    [Fact]
    public void Confirmed_values_are_in_data()
    {
        var c = D.CharStats; var t = D.Tuning;
        // 12-02 A안: 포인트 레벨당 2 → 포인트당 계수 #12 값 × 2.5 (str 4 → 10 · spr 25 → 62.5 · dex_crit 0.0032 → 0.008 · dex_critmul 0.008 → 0.02)
        Assert.Equal((10f, 0f, 62.5f, 0.008f, 0.02f, 2.2f), (c.StrAtk, c.StrSkillPct, c.SprMatk, c.DexCrit, c.DexCritMul, c.CritMulMax));
        Assert.Equal((400, 300, 40), (t.BasicDmgPct, t.SkillDmgPct, t.SkillFalloffMinPct));
        // 원작 잔월야 110030001 value: damagemulti 16 · elementmulti 4 · damageadditional 3 · elementadditional 4
        var sk = D.Skills[110030001];
        Assert.Equal((1.6f, 3f, 0.4f, 4f), (sk.Coef, sk.Flat, sk.ElemCoef, sk.ElemFlat));
    }

    [Fact]
    public void Dex_raises_crit_rate_and_crit_mul_with_caps()
    {
        var c = D.CharStats;
        // 12-02 A안 속 배율 0.02/포인트 → 속 20 = 1.5 + 0.4 = 1.9 (상한 2.2 아래)
        Assert.Equal(1.5f + 20 * 0.02f, StatCalc.CritMulOf(1.5f, 20, c), 4);
        Assert.Equal(1.9f, StatCalc.CritMulOf(1.5f, 20, c), 4);
        Assert.Equal(2.2f, StatCalc.CritMulOf(1.5f, 300, c), 4);            // 상한
        var s = StatCalc.Compute(D, 60, Array.Empty<int>(), 1, new CharStatInput { Stats = new short[] { 10, 10, 10, 310, 10 } });
        Assert.Equal(1f, s.CritRate, 4);                                      // 치명률 상한 100% (Lv60 속 올인 300포인트)
        Assert.Equal(2.2f, s.CritMul, 4);
        // 치명적 손상 3 (+0.5) 은 상한 위에 더함 → 2.7
        var p = PassiveTreeRules.Apply(s, PassiveTreeRules.Bonus(D, new Dictionary<int, int> { [1000023] = 3 }));
        Assert.Equal(2.7f, p.CritMul, 4);
    }

    [Fact]
    public void Str_goes_to_basic_attack_and_spr_to_skill()
    {
        var t = D.Tuning;
        var sk = D.Skills[110030001];
        var basic = D.Skills[StatCalc.BasicAttackSkillId];
        var st = new PlayerStats { Atk = 1000, StrAtk = 400, StrSkillPct = 0, MagAtk = 500 };
        // 기본 공격 = 물리공격(기본 + 힘 몫) × basic.dmg_pct 400%
        Assert.Equal(1000 * 4.0, PlayerDamageRules.Raw(st, basic, t), 3);
        // 스킬 = ((물리 − 힘 몫) × coef + flat + 요력 × elem_coef + elem_flat) × skill.dmg_pct 300%
        double want = ((600 * 1.6 + 3) + (500 * 0.4 + 4)) * 3.0;
        Assert.Equal(want, PlayerDamageRules.Raw(st, sk, t), 2);
        // 거리 배율은 스킬 몫 전체(요력 몫 포함)에 · 타격 수로 나눔
        Assert.Equal(want * 0.7 / 2, PlayerDamageRules.Raw(st, sk, t, falloff: 0.7, split: 2), 2);
        // 기본 공격 계열에는 거리 배율 · 요력 몫이 안 붙음
        Assert.Equal(1000 * 4.0, PlayerDamageRules.Raw(st, basic, t, magMul: 2, falloff: 0.4), 3);
        // str_skill_pct 100 이면 힘 몫이 스킬에도 다 들어감
        st.StrSkillPct = 100;
        Assert.Equal(((1000 * 1.6 + 3) + (500 * 0.4 + 4)) * 3.0, PlayerDamageRules.Raw(st, sk, t), 2);
    }

    [Fact]
    public void Skill_falloff_is_linear_to_range_end()
    {
        var t = D.Tuning;
        var fan = D.Skills[110030001];    // 잔월야 single → 앞 부채꼴 반지름 4.5
        Assert.Equal(SkillArea.Fan, SkillAreaRules.AreaOf(fan));
        Assert.Equal(1f, SkillAreaRules.Falloff(fan, 0, 0, 0, 0, 0.01f, t), 3);     // 가운데
        Assert.Equal(1f, SkillAreaRules.Falloff(fan, 0, 0, 0, 0, 0.9f, t), 3);      // 몸 겹침(1m) 안
        Assert.Equal(0.7f, SkillAreaRules.Falloff(fan, 0, 0, 0, 0, 2.25f, t), 3);   // 반 거리
        Assert.Equal(0.4f, SkillAreaRules.Falloff(fan, 0, 0, 0, 0, 4.5f, t), 3);    // 끝
        Assert.Equal(0.4f, SkillAreaRules.Falloff(fan, 0, 0, 0, 0, 4.9f, t), 3);    // 지연 여유로 밖에서 맞음 = 끝 배율
        var line = D.Skills[110030009];   // 탄검음 line → 앞 직선 길이 3.0
        Assert.Equal(SkillArea.Line, SkillAreaRules.AreaOf(line));
        Assert.Equal(0.7f, SkillAreaRules.Falloff(line, 0, 0, 0, 0f, 1.5f, t), 3);
        Assert.Equal(0.7f, SkillAreaRules.Falloff(line, 0, 0, 0, 0.7f, 1.5f, t), 3); // 옆으로 벗어난 거리는 영향 없음
        Assert.Equal(0.4f, SkillAreaRules.Falloff(line, 0, 0, 90, 3f, 0f, t), 3);   // 방향 90° (+X) 끝
        var off = new TuningDef { SkillFalloffMinPct = 100, BasicOverlapCm = 100 };
        Assert.Equal(1f, SkillAreaRules.Falloff(fan, 0, 0, 0, 0, 4.5f, off), 3);    // 100 = 감소 없음
    }
}
