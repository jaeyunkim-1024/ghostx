using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace GhostX.Client.Town
{
    /// <summary>
    /// QA-25 조작법 키 (도움말 1-1 · 1-2) — 이동 쪽. 근거 01.Rebuild/03.원작_동작_분석/37-조작법_키_대조.md §2 · §3 (중국판 hmzy.exe, 같은 엔진)
    /// - 이동 입력 함수 0x4e94d0: 왼쪽 Alt(DIK 0x38) · 왼쪽 Ctrl(0x1d)을 누르고 있으면 이번 프레임 이동 입력 없음 (Ctrl + ↑↓ = NPC 대화 목록 이동 등)
    /// - 자동 달리기 「Shift + 방향키」: 방향키를 누를 때 왼쪽 Shift(0x2a)도 누르고 있으면 그 방향을 기억(+0x13c~0x13f),
    ///   Shift 없이 방향키를 누르면 기억을 지움, 방향키를 다 떼었고 기억이 있으면 그 방향으로 계속 달림 (0x4e971f~0x4e97cd)
    /// - 대쉬 「→ →」: 방향키를 누르는 순간마다 0x4e9dd0 — 같은 방향을 0.2초(200ms) 안에 다시 누르면 대쉬, 그 뒤 1초 동안은 그 방향 두 번 누르기를 안 받음
    ///   (마지막 시각 = 지금 + 1000ms). 대쉬 조건 0x41ef1e~0x41ef93: 합체 중(0x432460) · 계열 ≠ 0 · 계열 ≠ 4(탑승) · 점프 상태(6 · 7 · 8 · 0x14) 아님
    /// </summary>
    public sealed partial class LocalPlayer
    {
        // 자동 달리기 기억 (원작 +0x13c~0x13f = 아래 · 왼 · 위 · 오른 눌림)
        Vector2 _autoRun;
        bool _autoRunOn;
        // 방향별 마지막으로 누른 시각 (원작 +0x12c + 방향×4, timeGetTime ms) — 위 · 아래 · 왼 · 오른
        readonly float[] _tapLast = { -10f, -10f, -10f, -10f };
        /// <summary>같은 방향 두 번 누르기 간격 (원작 0x4e9df2 add 0xc8 = 200ms)</summary>
        public const float DashTapWindow = 0.2f;
        /// <summary>대쉬 뒤 두 번 누르기를 다시 받기까지 (원작 0x4e9e12 add 0x3e8 = 1000ms)</summary>
        public const float DashTapLockout = 1f;

        /// <summary>왼쪽 Ctrl · 왼쪽 Alt 를 누르고 있는지 — 원작은 이때 이동 · 점프 · 공격 · 스킬 입력을 통째로 버림 (DIK 0x1d · 0x38, 0x4e9559~0x4e957d)</summary>
        public static bool CtrlAltHeld(Keyboard kb) => kb != null && (kb.leftCtrlKey.isPressed || kb.leftAltKey.isPressed);

        Vector2 KeyRules(Keyboard kb, Vector2 input, ref float amount)
        {
            if (kb == null) return input;
            // 왼쪽 Alt · 왼쪽 Ctrl = 이동 입력 없음 (원작 0x4e9559~0x4e957d)
            if (CtrlAltHeld(kb)) { amount = 0f; return Vector2.zero; }

            // →→ 대쉬 (누르는 순간마다 두 번 누르기 검사 — 원작은 대쉬가 안 되는 상태여도 시각은 기록)
            if (TapDash(kb.upArrowKey, 0, Vector2.up) || TapDash(kb.downArrowKey, 1, Vector2.down)
                || TapDash(kb.leftArrowKey, 2, Vector2.left) || TapDash(kb.rightArrowKey, 3, Vector2.right))
            {
                amount = 0f;
                return Vector2.zero;
            }

            // 2026-11-30 사용자 지정: 합체 중이면 Shift = 대쉬 키 (누르는 순간, 방향키 두 번과 같은 대쉬 — 원작에 없는 리메이크 단축키).
            // 합체 중엔 Shift 를 자동 달리기에 쓰지 않음(겹치지 않게), 합체 안 했을 때는 원작 그대로 Shift + 방향키 = 자동 달리기
            bool armedShift = View != null && View.Armed;
            if (armedShift && kb.leftShiftKey.wasPressedThisFrame && ShiftDash(kb))
            {
                amount = 0f;
                return Vector2.zero;
            }

            // Shift + 방향키 = 자동 달리기 (합체 안 했을 때)
            var raw = Vector2.zero;
            if (kb.upArrowKey.isPressed) raw.y += 1f;
            if (kb.downArrowKey.isPressed) raw.y -= 1f;
            if (kb.rightArrowKey.isPressed) raw.x += 1f;
            if (kb.leftArrowKey.isPressed) raw.x -= 1f;
            bool any = kb.upArrowKey.isPressed || kb.downArrowKey.isPressed || kb.leftArrowKey.isPressed || kb.rightArrowKey.isPressed;
            if (any)
            {
                if (kb.leftShiftKey.isPressed && !armedShift)
                {
                    if (!_autoRunOn || _autoRun != raw) Debug.Log("[GhostX] 자동 달리기 켜짐 (Shift + 방향키 — 방향키만 누르면 꺼짐)");
                    _autoRun = raw; _autoRunOn = raw.sqrMagnitude > 0.01f;
                }
                else if (_autoRunOn) { _autoRunOn = false; Debug.Log("[GhostX] 자동 달리기 꺼짐 (Shift 없이 방향키)"); }
                return input;
            }
            if (_autoRunOn && amount <= 0f) { amount = 1f; return _autoRun.normalized; }
            return input;
        }

        /// <summary>한 방향 키의 두 번 누르기 (원작 0x4e9dd0) → 되면 대쉬 시도. 돌려줌: 대쉬를 시작했는지</summary>
        bool TapDash(KeyControl key, int d, Vector2 screenDir)
        {
            if (!key.wasPressedThisFrame) return false;
            float now = Time.unscaledTime;
            bool twice = now < _tapLast[d] + DashTapWindow && now > _tapLast[d];
            if (twice) _tapLast[d] = now + DashTapLockout;
            else if (now > _tapLast[d]) _tapLast[d] = now;
            if (!twice || !CanDash) return false;
            // 몸을 그 방향으로 (원작 vtable +0x88 = 방향 × 45°) — 방향키는 월드 고정 방향(카메라 고정 각, Update 와 같은 계산)
            var fc = CameraTransform != null ? CameraTransform.GetComponent<FollowCamera>() : null;
            var yaw = fc != null ? fc.InputYaw : CameraTransform != null ? CameraTransform.eulerAngles.y : FollowCamera.OriginalYaw;
            var dir = Quaternion.Euler(0f, yaw, 0f) * new Vector3(screenDir.x, 0f, screenDir.y);
            var before = transform.rotation;
            transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
            if (!View.StartDash(ClientData.DashSpeed(View.WeaponFamily, View.Armed))) { transform.rotation = before; return false; }
            _autoRunOn = false;
            _vel = Vector3.zero;
            Debug.Log($"[GhostX] 대쉬 (방향키 두 번, 계열 {View.WeaponFamily})");
            return true;
        }

        /// <summary>
        /// 합체 중 Shift = 대쉬 (2026-11-30 사용자 지정). 방향 = 누르고 있는 방향키(8방향), 없으면 지금 보는 방향.
        /// 조건 · 동작은 방향키 두 번 대쉬와 같음(CanDash · View.StartDash), 두 번 누르기 잠금(1초)도 같이 걸어 연달아 겹치지 않게
        /// </summary>
        bool ShiftDash(Keyboard kb)
        {
            if (!CanDash) return false;
            var raw = Vector2.zero;
            if (kb.upArrowKey.isPressed) raw.y += 1f;
            if (kb.downArrowKey.isPressed) raw.y -= 1f;
            if (kb.rightArrowKey.isPressed) raw.x += 1f;
            if (kb.leftArrowKey.isPressed) raw.x -= 1f;
            var before = transform.rotation;
            if (raw.sqrMagnitude > 0.01f)
            {
                var fc = CameraTransform != null ? CameraTransform.GetComponent<FollowCamera>() : null;
                var yaw = fc != null ? fc.InputYaw : CameraTransform != null ? CameraTransform.eulerAngles.y : FollowCamera.OriginalYaw;
                var dir = Quaternion.Euler(0f, yaw, 0f) * new Vector3(raw.x, 0f, raw.y).normalized;
                transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
            }
            if (!View.StartDash(ClientData.DashSpeed(View.WeaponFamily, View.Armed))) { transform.rotation = before; return false; }
            float lock_ = Time.unscaledTime + DashTapLockout;
            for (int i = 0; i < _tapLast.Length; i++) _tapLast[i] = lock_;
            _autoRunOn = false;
            _vel = Vector3.zero;
            Debug.Log($"[GhostX] 대쉬 (합체 중 Shift, 계열 {View.WeaponFamily})");
            return true;
        }

        /// <summary>원작 대쉬 조건 (0x41ef1e~0x41ef93): 합체 중 · 계열 1 · 2 · 3 · 5 (탑승 4 · 없음 0 제외) · 땅 위 · 합체/스킬/대쉬 동작 중 아님</summary>
        bool CanDash => View != null && !View.IsDead && View.Armed && View.WeaponFamily > 0 && View.WeaponFamily != 4
                        && !View.IsJumping && !View.IsTransforming && !View.IsSkillCasting && !View.IsDashing && !View.Climbing
                        && !View.SeizeHolding;   // QA-27 너클 잡은 동안 대쉬 없음 (원작 0x41ef44 → 0x43a0d0). 세검 WINDMILL(땅 공격 0xe) 중엔 원작도 대쉬 됨
    }
}
