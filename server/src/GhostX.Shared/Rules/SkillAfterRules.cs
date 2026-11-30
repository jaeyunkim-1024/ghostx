using System;
using GhostX.Shared.Data;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// QA-54 (2026-11-30 사용자 지정 · 메인 결정): 스킬 · 대쉬 공격을 쓰고 data/tuning.csv skill.after_ms(500) 가 지나면 다른 행동으로 남은 동작을 끊을 수 있음.
    /// 끊으면 그 스킬의 남은 예약 타격도 서버에서 취소(끊기 전에 나간 타격은 유지). 새 패킷 없이 기존 행동 패킷
    /// (C2S_UseSkill 모든 번호 · C2S_Move 상태 Run · Jump · Jump2 · Dash — 클라는 스킬 동작 중엔 Idle 만 보냄)이 들어온 때 판정.
    /// 원작은 스킬 동작 끝까지 잠금(중국판 exe 0x41eec9 · 0x41f618) — 근거 01.Rebuild/03.원작_동작_분석/08-스킬.md 끝 절.
    /// </summary>
    public static class SkillAfterRules
    {
        /// <summary>도착 순서 · 지연 여유 (클라가 잠금을 푼 직후 보낸 행동이 서버 시계로 조금 이르게 와도 끊기로 봄)</summary>
        public const int SlackMs = 50;

        /// <summary>castAt 에 시전한 스킬을 now 에 온 행동으로 끊을 수 있는가 (skill.after_ms 가 없으면(−1) 원작처럼 끊지 않음)</summary>
        public static bool CanCancel(TuningDef t, DateTime castAt, DateTime now) =>
            t.SkillAfterMs >= 0 && now >= castAt.AddMilliseconds(Math.Max(0, t.SkillAfterMs - SlackMs));

        /// <summary>기본 공격 · 대쉬 공격 · MVP 공용 스킬 번호 (3001~3007) — 스킬 데미지 배율에서 뺌</summary>
        public static bool IsBasicFamily(int skillId) => skillId >= 3001 && skillId <= 3007;

        /// <summary>
        /// 요괴병기 스킬 데미지 배율 (피드백 9 후속 2026-11-30): tuning skill.dmg_pct ÷ 100, 기본 공격 계열(3001~3007)은 1.
        /// 원작 계수(damagemulti÷10)는 그대로 두고 서버 계산에서만 곱함 (클라 툴팁 예상치도 같은 함수)
        /// </summary>
        public static double DamageMul(TuningDef t, int skillId) =>
            IsBasicFamily(skillId) || t.SkillDmgPct <= 0 ? 1.0 : t.SkillDmgPct / 100.0;
    }
}
