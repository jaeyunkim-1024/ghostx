using System;
using GhostX.Shared.Data;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 플레이어 공격 raw 데미지 (감쇄 · 레벨차 · 편차 · 치명 전 — CombatFormula.RollRaw 에 넣음). #12 · #14 (2026-12-02 사용자 확정, GitHub 이슈 #12 「수정 방안」 · #14).
    /// <para>원작 근거: 한국판 interface/char_stat.xml 「힘 - 기본 공격력 증가 / 기 - 요력 공격력 증가 / 속 - 크리티컬 확률 증가」 + 사용자 제공 원작 스탯 육성법 레퍼런스
    /// (힘 = 일반 공격 피해량 · 기 = 스킬 공격 피해량 · 속 = 치명타 확률 및 치명타 피해량), 원작 스킬 값 13칸의 elementmulti · elementadditional (요력 몫, 08-스킬.md §1).
    /// 원작 서버 식은 유실 → 계수 · 배율은 원작 숫자 없음(운영값). 28-장비_능력치_평판_도감.md §5-2.</para>
    /// <list type="bullet">
    /// <item>기본 공격 계열(3001~3007 — 기본 · 점프 · 대쉬 연타 · 잡고 치기) = (물리공격 × coef + flat) × basic.dmg_pct — 물리공격 = 기본 몫 + 힘 몫</item>
    /// <item>요괴병기 스킬 = ((스킬 물리 몫 × coef + flat) + (요력공격 × elem_coef + elem_flat)) × skill.dmg_pct × 거리 배율(#14) ÷ 타격 수
    ///   — 스킬 물리 몫 = 물리공격 − 힘 몫 × (1 − str_skill_pct%) (사용자 확정 0% = 힘은 기본 공격에만)</item>
    /// <item>요괴병기 패시브: 선풍연격(물리공격 %)은 물리 몫에만, 열혈(물리/요력공격 %)은 두 몫에 (GameWorld.ArmPassive.cs 가 배율을 넘김)</item>
    /// </list>
    /// </summary>
    public static class PlayerDamageRules
    {
        /// <summary>기본 공격 계열 (3001~3007) — basic.dmg_pct 가 붙고 #14 거리 감소 · skill.dmg_pct 는 안 붙음</summary>
        public static bool IsBasic(int skillId) => SkillAfterRules.IsBasicFamily(skillId);

        /// <summary>basic.dmg_pct ÷ 100 (없거나 0 이하면 1 — 검사기가 오류로 잡음)</summary>
        public static double BasicMul(TuningDef t) => t.BasicDmgPct <= 0 ? 1.0 : t.BasicDmgPct / 100.0;

        /// <summary>스킬 물리 몫 공격력 = 물리공격 − 힘 몫 × (1 − str_skill_pct ÷ 100)</summary>
        public static double SkillPhysAtk(PlayerStats st) =>
            st.Atk - st.StrAtk * (1.0 - Math.Max(0f, Math.Min(100f, st.StrSkillPct)) / 100.0);

        /// <summary>기본 공격 계열 한 타 raw. physMul = 요괴병기 패시브 물리 배율(선풍연격 · 열혈), split = 타격 수</summary>
        public static double BasicRaw(PlayerStats st, SkillDef sk, TuningDef t, double physMul = 1.0, int split = 1) =>
            (st.Atk * physMul * sk.Coef + sk.Flat) * BasicMul(t) / Math.Max(1, split);

        /// <summary>
        /// 요괴병기 스킬 한 타 raw. physMul = 선풍연격 · 열혈 배율, magMul = 열혈 배율, falloff = #14 거리 배율(SkillAreaRules.Falloff), split = 타격 수
        /// (여러 번 때리는 스킬은 한 타 = 전체 ÷ 타격 수 — 추정, 예전과 같음)
        /// </summary>
        public static double SkillRaw(PlayerStats st, SkillDef sk, TuningDef t, double physMul = 1.0, double magMul = 1.0, double falloff = 1.0, int split = 1) =>
            ((SkillPhysAtk(st) * physMul * sk.Coef + sk.Flat) + (st.MagAtk * magMul * sk.ElemCoef + sk.ElemFlat))
            * SkillAfterRules.DamageMul(t, sk.Id) * falloff / Math.Max(1, split);

        /// <summary>스킬 번호로 갈라 raw (기본 공격 계열이면 BasicRaw — falloff · magMul 무시)</summary>
        public static double Raw(PlayerStats st, SkillDef sk, TuningDef t, double physMul = 1.0, double magMul = 1.0, double falloff = 1.0, int split = 1) =>
            IsBasic(sk.Id) ? BasicRaw(st, sk, t, physMul, split) : SkillRaw(st, sk, t, physMul, magMul, falloff, split);
    }
}
