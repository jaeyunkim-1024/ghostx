using System;
using GhostX.Shared.Data;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 요괴병기 패시브(자동발동) 규칙 — 원작 틀(조건 · 재사용 · 버프 종류) + 리메이크 수치(data/arm_passives.csv, 사용자 결정 2026-11-28 P1).
    /// 근거 01.Rebuild/03.원작_동작_분석/20-요괴병기_패시브_스킬.md · 01.Rebuild/00.설계/09-결정_적용_수치.md
    /// </summary>
    public static class ArmPassiveRules
    {
        /// <summary>발동 조건 (원작 설명: 공격시 / 피격시 / 기본공격시)</summary>
        public enum Trigger { Attack, Hurt, BasicAttack }

        public static Trigger TriggerOf(ArmPassiveKind k) => k switch
        {
            ArmPassiveKind.Crit or ArmPassiveKind.PhysAtk => Trigger.Attack,
            ArmPassiveKind.Poison or ArmPassiveKind.Burn => Trigger.BasicAttack,
            _ => Trigger.Hurt,
        };

        /// <summary>막는 종류 (호신강기 · 반탄강기 · 금강벽)</summary>
        public static bool IsGuard(ArmPassiveKind k) => k == ArmPassiveKind.Guard || k == ArmPassiveKind.GuardKnock || k == ArmPassiveKind.GuardWall;

        /// <summary>튕겨냄(반탄강기 · 금강벽) = 때린 몬스터의 다음 공격을 이만큼 늦춤 (리메이크 표현, 추정)</summary>
        public const double StaggerSeconds = 1.5;

        /// <summary>발동 확률(%) = 표 값 + 캐릭터 패시브 「위기의 순간」(효과 10, 원작 값 1/100 % — 100 = 1%p)</summary>
        public static float Chance(ArmPassiveDef d, PassiveBonus bonus) =>
            Math.Min(100f, d.Chance + (bonus?[PassiveEffect.ArmAutoSkill] ?? 0) / 100f);

        public static bool Roll(ArmPassiveDef d, PassiveBonus bonus, Random rng) => rng.NextDouble() * 100.0 < Chance(d, bonus);

        /// <summary>공격력 배율 (선풍연격 물리공격 % + 열혈 물리/요력공격 %)</summary>
        public static double AtkMul(float physPct, float allPct) => 1.0 + (Math.Max(0f, physPct) + Math.Max(0f, allPct)) / 100.0;

        /// <summary>치유의빛 회복량 = 최대 HP × value% (최소 1)</summary>
        public static int Heal(int maxHp, float pct) => Math.Max(1, (int)Math.Round(maxHp * pct / 100.0, MidpointRounding.AwayFromZero));

        /// <summary>지속 피해 횟수 (1초마다, 최소 1)</summary>
        public static int DotTicks(float duration) => Math.Max(1, (int)Math.Round(duration, MidpointRounding.AwayFromZero));

        /// <summary>
        /// 지속 피해 총량 기대 식: ATK × value% + flat → 몬스터 방어 · 레벨 보정은 CombatFormula 와 같음(치명 없음). 한 번 기대값 = 총량 ÷ 횟수.
        /// #25 (2026-12-02): 틱마다 CombatFormula.RollScaled 로 플레이어 편차를 굴리고 반올림 · 최소 1 (예전 = 시작 때 한 번 굴린 총량 ÷ 횟수 고정)
        /// </summary>
        public static double DotPerTickExpected(double total, int ticks) => total / Math.Max(1, ticks);
    }
}
