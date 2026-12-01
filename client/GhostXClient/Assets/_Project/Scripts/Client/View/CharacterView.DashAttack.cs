using GhostX.Shared.Rules;
using UnityEngine;

namespace GhostX.Client.View
{
    /// <summary>
    /// QA-27 대쉬 공격 동작 — 대쉬(→→) 중 A. 근거 01.Rebuild/03.원작_동작_분석/37-조작법_키_대조.md §6 · Shared DashAttackRules (중국판 hmzy.exe).
    /// - 세검 CA_X_WINDMILL (0x428940): 보간 0.12 · 속도 1.0, 땅 공격 상태 0xe (방향키 = 방향만 — 원작 0x41f5dd), sap run 0.034 ~ stop 1.200 동안
    ///   앞으로 달리기 속도(+0x1f44 → 0x417d60), 이펙트 atk_1_21_sl (0x41e620) · 소리 atk_1_8 (0x41e470)
    /// - 너클 CA_X_SEIZE (0x432660): 상태 0x1b(A 무시), 소리 atk_5_8. 잡으면(서버 응답) SEIZE_ATK · THROW (상태 0x1c)
    /// - 잡은 동안: 점프(0x41f0d5) · 대쉬(0x41ef44) 없음 — JumpPressed · LocalPlayer.CanDash 가 SeizeHolding 을 봄
    /// </summary>
    public sealed partial class CharacterView
    {
        float _dashAtkUntil;
        long _seizeTarget;
        float _seizeUntil;

        /// <summary>대쉬 공격 동작(WINDMILL · SEIZE · SEIZE_ATK · THROW) 중 — 다른 공격 · 스킬 입력 없음</summary>
        public bool IsDashAttacking => IsAttacking && Time.time < _dashAtkUntil && DashAttackRules.Is(CurrentSkillId);

        /// <summary>너클 잡기로 몬스터를 잡고 있음 (서버가 잡기 성공을 알린 뒤 HoldSeconds 동안, 던지기 · 사망 · 대상 사라짐이면 끝)</summary>
        public bool SeizeHolding => !_dead && _seizeTarget != 0 && Time.time < _seizeUntil;
        public long SeizeTarget => SeizeHolding ? _seizeTarget : 0;

        public void SetSeize(long target, float seconds)
        {
            _seizeTarget = target;
            _seizeUntil = target != 0 ? Time.time + seconds : 0f;
        }

        /// <summary>
        /// 대쉬 공격 동작 시작 (skillId = DashAttackRules 3004~3007). runSpeed = 지금 달리기 속도 (WINDMILL 내딛기).
        /// 돌려줌: 시작했는지 (그 계열 세트에 원작 클립이 없으면 Error 후 false — 몰래 다른 동작으로 대신하지 않음)
        /// </summary>
        public bool StartDashAttack(int skillId, float runSpeed)
        {
            if (_dead || _anim == null || IsJumping || IsTransforming) return false;
            string anim = AnimOf(skillId);
            if (anim == null) return false;
            if (IsAttacking) CancelAttack();   // 대쉬 동작(상태 0x1a)을 끊고 (원작 0x42898a vtable +0x84 = 지금 동작 멈춤)
            float len = PlaySkill(anim, skillId);
            if (len <= 0f)
            {
                Debug.LogError($"[GhostX] 대쉬 공격 동작 CA_X_{anim} 이 계열 {WeaponFamily} 세트({DisplayName})에 없음 — 대쉬 공격 안 함");
                return false;
            }
            _dashAtkUntil = Time.time + Mathf.Min(len, SkillAfterSec());   // QA-54: 다른 공격 · 스킬 잠금은 skill.after_ms(0.5초)까지 (잡은 동안 규칙 SeizeHolding 은 그대로)
            if (skillId == DashAttackRules.Windmill)
            {
                // 땅 공격 상태 0xe: 방향키로 방향만 바꿈 (스킬 잠금 아님), 내딛기 = 달리기 속도 (원작 0x4289a2)
                _skillCasting = false;
                _lungeSpeed = runSpeed;
                // 원작 0x428a3c → 0x41e620. 궤적 배율(사용자 결정 12-01 trailFxScale)은 기본 공격 휘두름과 같게 캐릭터 중심 기준
                if (Kind == GhostX.Shared.Net.EntityKind.Player) Fx.HitFx.ScaleTrail(Fx.SkillFx.Play("atk_1_21_sl", transform), this);
                GhostX.Client.Audio.GxAudio.Play("atk_1_8", 1f, transform.position);                            // 원작 0x428a77 → 0x41e470 (음량 1.0)
            }
            else if (skillId == DashAttackRules.Seize) GhostX.Client.Audio.GxAudio.Play("atk_5_8", 1f, transform.position);   // 원작 0x43274c
            if (skillId == DashAttackRules.Throw) SetSeize(0, 0f);   // 던지면 놓음 (서버도 throw 순간 놓음)
            return true;
        }

        /// <summary>남의 대쉬 공격 (서버 S2C_SkillCast 3004~3007 — 원작 0x440e0a · 0x440e5b · 0x440ea5 · 0x440f46). 자리는 서버 보간이라 동작 · 소리만</summary>
        public void RemoteDashAttack(int skillId)
        {
            if (_dead || _anim == null || IsJumping) return;
            StartDashAttack(skillId, 0f);
        }

        static string AnimOf(int skillId) =>
            skillId == DashAttackRules.Windmill ? "WINDMILL" : skillId == DashAttackRules.Seize ? "SEIZE"
            : skillId == DashAttackRules.SeizeAtk ? "SEIZE_ATK" : skillId == DashAttackRules.Throw ? "THROW" : null;
    }
}
