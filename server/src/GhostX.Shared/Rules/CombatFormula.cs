using System;

namespace GhostX.Shared.Rules
{
    /// <summary>한 번의 타격 결과</summary>
    public readonly struct HitResult
    {
        public readonly int Damage;
        public readonly bool Crit;
        public HitResult(int damage, bool crit) { Damage = damage; Crit = crit; }
    }

    /// <summary>
    /// 데미지 공식 (설계 06 §6-2, 서버가 실행 — 클라는 툴팁 예상치에만 씀):
    ///   raw = ATK × 스킬계수 + 스킬고정값
    ///   감쇄 = 100 / (100 + 대상DEF)
    ///   레벨차 = clamp(1 + 0.05 × (공격자Lv − 대상Lv), 0.5, 1.3)
    ///   편차 = 난수 min ~ max (#25 2026-12-02 사용자 확정: 플레이어 → 몬스터 0.8 ~ 1.2, 몬스터 → 플레이어 0.8 ~ 1.0 —
    ///          tuning.csv combat.player_var_* · combat.mob_var_* + 운영값, DamageVarianceRules. 예전 0.9 ~ 1.1 공통 상수)
    ///   치명 = 확률이면 × 배율
    ///   데미지 = max(1, round(raw × 감쇄 × 레벨차 × 편차 × 치명))
    /// 난수는 바깥에서 주입 (서버 = 시드 로그를 남긴 Random, 테스트 = 고정 시드).
    /// </summary>
    public static class CombatFormula
    {
        public const double LevelStep = 0.05;
        public const double LevelMin = 0.5;
        public const double LevelMax = 1.3;

        public static double Mitigation(double def) => 100.0 / (100.0 + Math.Max(0, def));

        public static double LevelFactor(int attackerLevel, int targetLevel)
        {
            var f = 1 + LevelStep * (attackerLevel - targetLevel);
            return f < LevelMin ? LevelMin : f > LevelMax ? LevelMax : f;
        }

        /// <summary>편차·치명 없이 기대값 (툴팁·테스트용)</summary>
        public static double Expected(double atk, double coef, double flat, double def, int attackerLevel, int targetLevel) =>
            (atk * coef + flat) * Mitigation(def) * LevelFactor(attackerLevel, targetLevel);

        /// <summary>varMin · varMax = 편차 범위 (배수 — 플레이어 DamageVarianceRules.Player · 몬스터 DamageVarianceRules.Mob)</summary>
        public static HitResult Roll(double atk, double coef, double flat, double def, int attackerLevel, int targetLevel,
                                     double critRate, double critMul, double varMin, double varMax, Random rng) =>
            RollRaw(atk * coef + flat, def, attackerLevel, targetLevel, critRate, critMul, varMin, varMax, rng);

        /// <summary>
        /// raw(감쇄 전 데미지)를 바깥에서 만든 경우 (#12 플레이어 공격 — 기본 공격 배율 · 스킬 물리 몫 + 요력 몫 · #14 거리 감소, PlayerDamageRules).
        /// 감쇄 · 레벨차 · 편차 · 치명 · 반올림은 Roll 과 같음
        /// </summary>
        public static HitResult RollRaw(double raw, double def, int attackerLevel, int targetLevel, double critRate, double critMul,
                                        double varMin, double varMax, Random rng)
        {
            var variance = Variance(varMin, varMax, rng);
            var crit = rng.NextDouble() < critRate;
            var dmg = raw * Mitigation(def) * LevelFactor(attackerLevel, targetLevel) * variance * (crit ? critMul : 1.0);
            var rounded = (int)Math.Round(dmg, MidpointRounding.AwayFromZero);
            return new HitResult(rounded < 1 ? 1 : rounded, crit);
        }

        /// <summary>편차 한 번 굴림 = min + 난수 × (max − min) (min = max 면 고정)</summary>
        public static double Variance(double varMin, double varMax, Random rng) => varMin + rng.NextDouble() * (varMax - varMin);

        /// <summary>
        /// 감쇄 · 레벨차까지 끝난 기대 피해(expected)에 편차만 굴려 반올림 · 최소 1 (#25 요괴병기 패시브 지속 피해 틱마다 — 치명 없음)
        /// </summary>
        public static int RollScaled(double expected, double varMin, double varMax, Random rng)
        {
            var rounded = (int)Math.Round(expected * Variance(varMin, varMax, rng), MidpointRounding.AwayFromZero);
            return rounded < 1 ? 1 : rounded;
        }
    }
}
