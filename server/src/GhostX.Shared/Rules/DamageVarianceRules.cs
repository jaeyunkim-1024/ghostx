using System;
using GhostX.Shared.Data;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// #25 데미지 랜덤 범위 (2026-12-02 사용자 확정 — GitHub 이슈 #25). 원작 실제 굴림은 서버라 원작 자료 없음 → 사용자 지정.
    /// <list type="bullet">
    /// <item>플레이어 → 몬스터 (기본 공격 · 대쉬 · 요괴병기 스킬 · 다단은 한 타씩 · 요괴병기 패시브 지속 피해는 틱마다) = combat.player_var_min_pct ~ max_pct (80 ~ 120)</item>
    /// <item>몬스터 → 플레이어 (일반 공격 · 보스 패턴 — GameWorld.Combat.cs MonsterHit 한 곳) = combat.mob_var_min_pct ~ max_pct (80 ~ 100, 최대 1.0배)</item>
    /// </list>
    /// 값 = tuning.csv 기본 + 운영값 live_override (게임 서버 RuntimeSettings.TuningPct → GameWorld.DamageBalance.cs 가 TuningDef 에 덮어씀).
    /// 클라 Y 정보창 물리공격 · 요력공격 「최소~최대」 = 표시값 × 플레이어 범위 (클라는 tuning.csv 값 — 운영값을 받는 메시지가 없음).
    /// 툴팁 · 기대값(CombatFormula.Expected)은 평균 그대로.
    /// </summary>
    public static class DamageVarianceRules
    {
        /// <summary>live_override · tuning.csv 검사 범위 (정수 %) — admin OverrideController · RuntimeSettings.Apply 와 같음</summary>
        public const int PctMin = 1, PctMax = 500;

        /// <summary>플레이어가 주는 피해 편차 (배수). 값이 없거나 잘못이면 (1, 1) — 검사기(GameData.ValidateTuning)가 오류로 잡음</summary>
        public static (double Min, double Max) Player(TuningDef t) => Range(t.PlayerVarMinPct, t.PlayerVarMaxPct);

        /// <summary>몬스터가 주는 피해 편차 (배수)</summary>
        public static (double Min, double Max) Mob(TuningDef t) => Range(t.MobVarMinPct, t.MobVarMaxPct);

        public static bool Valid(int minPct, int maxPct) => minPct >= PctMin && maxPct <= PctMax && minPct <= maxPct;

        static (double, double) Range(int minPct, int maxPct) => Valid(minPct, maxPct) ? (minPct / 100.0, maxPct / 100.0) : (1.0, 1.0);

        /// <summary>정보창 표시 「최소~최대」 = round(값 × 최소) ~ round(값 × 최대) (플레이어 범위)</summary>
        public static (int Min, int Max) DisplayRange(int value, TuningDef t)
        {
            var (lo, hi) = Player(t);
            return ((int)Math.Round(value * lo, MidpointRounding.AwayFromZero), (int)Math.Round(value * hi, MidpointRounding.AwayFromZero));
        }

        /// <summary>정보창 글자 "최소~최대" (둘이 같으면 하나만)</summary>
        public static string DisplayText(int value, TuningDef t)
        {
            var (lo, hi) = DisplayRange(value, t);
            return lo == hi ? lo.ToString() : $"{lo}~{hi}";
        }
    }
}
