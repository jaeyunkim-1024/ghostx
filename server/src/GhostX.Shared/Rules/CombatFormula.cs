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
    ///   편차 = 난수 0.9 ~ 1.1
    ///   치명 = 확률이면 × 배율
    ///   데미지 = max(1, round(raw × 감쇄 × 레벨차 × 편차 × 치명))
    /// 난수는 바깥에서 주입 (서버 = 시드 로그를 남긴 Random, 테스트 = 고정 시드).
    /// </summary>
    public static class CombatFormula
    {
        public const double VarianceMin = 0.9;
        public const double VarianceMax = 1.1;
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

        public static HitResult Roll(double atk, double coef, double flat, double def, int attackerLevel, int targetLevel,
                                     double critRate, double critMul, Random rng) =>
            RollRaw(atk * coef + flat, def, attackerLevel, targetLevel, critRate, critMul, rng);

        /// <summary>
        /// raw(감쇄 전 데미지)를 바깥에서 만든 경우 (#12 플레이어 공격 — 기본 공격 배율 · 스킬 물리 몫 + 요력 몫 · #14 거리 감소, PlayerDamageRules).
        /// 감쇄 · 레벨차 · 편차 · 치명 · 반올림은 Roll 과 같음
        /// </summary>
        public static HitResult RollRaw(double raw, double def, int attackerLevel, int targetLevel, double critRate, double critMul, Random rng)
        {
            var variance = VarianceMin + rng.NextDouble() * (VarianceMax - VarianceMin);
            var crit = rng.NextDouble() < critRate;
            var dmg = raw * Mitigation(def) * LevelFactor(attackerLevel, targetLevel) * variance * (crit ? critMul : 1.0);
            var rounded = (int)Math.Round(dmg, MidpointRounding.AwayFromZero);
            return new HitResult(rounded < 1 ? 1 : rounded, crit);
        }
    }
}
