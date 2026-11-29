using GhostX.Client.View;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GhostX.Client.Town
{
    /// <summary>
    /// QA-27 대쉬 공격 입력 · 서버 메시지. 근거 01.Rebuild/03.원작_동작_분석/37-조작법_키_대조.md §6 · Shared DashAttackRules (중국판 hmzy.exe).
    /// - 대쉬(→→) 중 A (원작 0x41eea5 → 0x428940): 세검 = CA_X_WINDMILL · 너클 = 잡기 CA_X_SEIZE · 이도 · 대검 = 원작도 아무것도 안 함 (A 무시)
    /// - 너클로 잡은 동안 A (0x41f727~0x41f88c): 방향키 없음 = 잡고 치기 CA_X_SEIZE_ATK · 방향키 = 그 방향으로 돌아 던지기 CA_X_THROW
    /// - 서버로는 기존 C2S_UseSkill (스킬 번호 3004~3007) — 판정 · 데미지는 서버 (GameWorld.DashAttack.cs)
    /// </summary>
    public sealed partial class TownController
    {
        /// <summary>TownController.Combat CombatInput 에서 (공격 · 스킬 키 처리 앞). 이번 프레임 공격 · 스킬 입력을 여기서 먹었으면 true</summary>
        bool DashAttackInput(Keyboard kb)
        {
            if (_meView == null) return false;
            // 잡은 대상이 사라졌으면(죽음 · 안 보임) 놓음
            if (_meView.SeizeHolding && (!_others.TryGetValue(_meView.SeizeTarget, out var held) || held.Dead)) _meView.SetSeize(0, 0f);
            // 대쉬 공격 동작 중: 다른 공격 · 스킬 없음 (원작 상태 0xe WINDMILL · 0x1b 잡기 · 0x1c 잡고 치기/던지기 — 같은 키 처리 갈래가 막음)
            if (_meView.IsDashAttacking) { _attackBufferedAt = -10f; return true; }
            bool a = kb != null && kb.aKey.wasPressedThisFrame && !LocalPlayer.CtrlAltHeld(kb);
            if (_meView.IsDashing)
            {
                // 원작 0x41eea5: 대쉬 상태면 공격 키만 봄 (방향키 · 점프 · 스킬 무시)
                _attackBufferedAt = -10f;
                if (a) StartDashAttack(DashAttackRules.ForFamily(_meView.WeaponFamily));
                return true;
            }
            if (_meView.SeizeHolding)
            {
                // 잡은 동안 스킬 키는 막음 (원작 미확인 — 잡힌 몬스터가 남는 어색한 상태를 막는 추정)
                _attackBufferedAt = -10f;
                if (a) SeizeFollow(kb);
                return true;
            }
            return false;
        }

        void StartDashAttack(int skillId)
        {
            if (skillId == 0) return;   // 이도 · 대검: 원작 0x42897d 기본 갈래 = 아무것도 안 함
            if (S.Dead || !_meView.Armed) return;
            long held = _meView.SeizeTarget;   // 던지기는 시작하면 놓으므로 먼저 (QA-55 예측 대상)
            if (!_meView.StartDashAttack(skillId, _me != null ? _me.MoveSpeed : 0f)) return;
            PredictDashHit(skillId, held);   // QA-55 원작 타격 시각에 서버 왕복 없이 연출 (TownController.HitPredict.cs)
            Debug.Log($"[GhostX] 대쉬 공격: {DashName(skillId)} (계열 {_meView.WeaponFamily})");
            _pump.Send(new C2S_UseSkill { Seq = ++_skillSeq, SkillId = skillId, TargetId = 0, Dir = CharacterView.RotationToDir(_meView.transform.rotation) });
        }

        /// <summary>잡은 채 A: 방향키를 누르고 있으면 그 방향으로 돌아 던지기, 아니면 잡고 치기 (원작 0x41f761~0x41f88c — 방향키 4개 중 먼저 눌린 것 아래 · 왼 · 위 · 오른)</summary>
        void SeizeFollow(Keyboard kb)
        {
            var screen = kb.downArrowKey.isPressed ? Vector2.down : kb.leftArrowKey.isPressed ? Vector2.left
                : kb.upArrowKey.isPressed ? Vector2.up : kb.rightArrowKey.isPressed ? Vector2.right : Vector2.zero;
            int id = screen == Vector2.zero ? DashAttackRules.SeizeAtk : DashAttackRules.Throw;
            if (id == DashAttackRules.Throw)
            {
                // 원작 0x41f82a: 몸 방향(vtable +0x88)을 그 방향으로 — 방향키는 월드 고정 방향 (LocalPlayer 와 같은 계산)
                var yaw = FollowCam != null ? FollowCam.InputYaw : FollowCamera.OriginalYaw;
                var dir = Quaternion.Euler(0f, yaw, 0f) * new Vector3(screen.x, 0f, screen.y);
                _meView.transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
            }
            StartDashAttack(id);
        }

        static string DashName(int id) =>
            id == DashAttackRules.Windmill ? "세검 CA_X_WINDMILL" : id == DashAttackRules.Seize ? "너클 잡기 CA_X_SEIZE"
            : id == DashAttackRules.SeizeAtk ? "잡고 치기 CA_X_SEIZE_ATK" : "던지기 CA_X_THROW";

        /// <summary>S2C_SkillCast 중 대쉬 공격 몫 (TownController.Combat HandleCombat 맨 앞). 처리했으면 true</summary>
        bool HandleDashCast(S2C_SkillCast c)
        {
            if (!DashAttackRules.Is(c.SkillId)) return false;
            if (c.SkillId == DashAttackRules.Seize && c.TargetId != 0)
            {
                // 잡기 성공 (원작 0xbd3 단계 0 응답의 대상 번호 → 0x43e760). 잡힌 몬스터 자리는 서버가 캐릭터 앞에 붙여 보냄
                if (c.CasterId == S.CharId) { _meView?.SetSeize(c.TargetId, DashAttackRules.HoldSeconds); Debug.Log($"[GhostX] 잡기 성공 → 몬스터 {c.TargetId}"); }
                else if (_others.TryGetValue(c.CasterId, out var rc)) rc.View.SetSeize(c.TargetId, DashAttackRules.HoldSeconds);
                return true;
            }
            if (c.CasterId == S.CharId) return true;   // 내 동작은 이미 재생함
            if (_others.TryGetValue(c.CasterId, out var caster) && !caster.Dead)
            {
                caster.transform.rotation = Quaternion.Euler(0f, c.Dir, 0f);
                caster.View.RemoteDashAttack(c.SkillId);
            }
            return true;
        }
    }
}
