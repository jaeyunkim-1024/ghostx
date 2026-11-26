using GhostX.Client.Net;
using GhostX.Client.View;
using GhostX.Shared.Net;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 내 캐릭터: 방향키(원작 keyinfo, 화면 기준)로 바로 움직이고(예측), 이동 중 10Hz + 상태가 바뀌는 순간 C2S_Move.
    /// 서버가 거부하면 S2C_MoveCorrect 위치로 스냅 (설계 §3-5 B).
    /// 원작 맵이 있으면 걷는 영역(MapWalkArea) 밖으로는 미리 막고(벽에서 미끄러짐), 높이는 바닥을 따라간다.
    /// </summary>
    public sealed class LocalPlayer : MonoBehaviour
    {
        public CharacterView View;
        public Transform CameraTransform;
        public float MoveSpeed = 5f;
        /// <summary>채팅 입력 중이면 이동 키 무시</summary>
        public System.Func<bool> InputBlocked;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        /// <summary>자동 테스트(AutoPlay)용: 방향키 대신 쓸 입력 (화면 기준 x·y, 없으면 null)</summary>
        public static System.Func<Vector2> DevInputOverride;
#endif

        uint _seq;
        float _sendTimer;
        MoveState _sentState = MoveState.Idle;
        bool _dirtySinceSend;
        float _syncTimer = -1f;
        bool _groundLogged;
        bool _wasLunging;

        /// <summary>delay 초 뒤 현재 위치를 한 번 보냄 (입장 위치를 걷는 영역 안으로 옮겼을 때 — 서버 이동 검증 여유가 쌓이도록 조금 기다림)</summary>
        public void QueueSync(float delay) => _syncTimer = delay;

        void Update()
        {
            var kb = Keyboard.current;
            Vector2 input = Vector2.zero;
            // 합체·해제 동작 중에는 방향·점프 입력 무시 (원작 상태 0x1d — CharacterView.IsTransforming)
            // 스킬 동작 중에도 방향키·점프 무시 (사용자 지시 2026-11-26) — 방향도 바꾸지 않음
            bool transforming = View != null && (View.IsTransforming || View.IsSkillCasting);
            if (kb != null && !transforming && (InputBlocked == null || !InputBlocked()))
            {
                // 원작 keyinfo: 방향키 이동, S 점프 (A·S·D·Q·W·E 는 공격·스킬 등이라 WASD 이동 없음)
                if (kb.upArrowKey.isPressed) input.y += 1f;
                if (kb.downArrowKey.isPressed) input.y -= 1f;
                if (kb.rightArrowKey.isPressed) input.x += 1f;
                if (kb.leftArrowKey.isPressed) input.x -= 1f;
                // 공격 중 점프: combo 지점(마지막 타는 타격 시각) 이후면 공격을 끊고 바로 점프
                // (중국판 exe 0x4221ac: 땅 공격 상태 0xe 에서는 combo 플래그 0x88cd26 이 켜져 있어야 점프 — 확인). 그 전에는 무시
                if (kb.sKey.wasPressedThisFrame && View != null && !View.IsJumping && !View.IsDead
                    && (!View.IsAttacking || View.CanCancelAttack))
                {
                    if (View.IsAttacking) View.CancelAttack();
                    View.SetState(MoveState.Jump);
                }
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (!transforming && DevInputOverride != null && input.sqrMagnitude < 0.01f) input = DevInputOverride();
#endif

            bool airborne = View != null && View.IsJumping;
            // 기본 공격 중: 방향키로 달리지 않고 방향만 바꿈 (원작 중국판 exe 0x41f5dd~0x41f63c: 방향키 처리에서 방향 설정은 항상,
            // 달리기 시작(0x421c10)은 상태가 대기·전투 대기·0xc 일 때만 — 확인). 공격이 끝나면 누르고 있던 방향으로 다시 달림
            bool attacking = View != null && View.IsAttacking && !airborne;
            // 공격 캔슬 → 달리기: combo 지점(마지막 타는 타격 시각) 이후 방향키를 누르면 남은 공격을 끊고 바로 달림.
            // 사용자 요구(2026-11-25). 원작(0x41f618)은 공격 상태 0xe 에서 달리기를 시작하지 않아 클립 끝까지 방향만 바뀜 — 원작과 다른 점.
            // 타격 전에는 지금처럼 방향만 바꿈
            if (attacking && input.sqrMagnitude > 0.01f && View.CanCancelAttack) { View.CancelAttack(); attacking = false; }
            var state = airborne ? MoveState.Jump : (!attacking && input.sqrMagnitude > 0.01f) ? MoveState.Run : MoveState.Idle;
            var pos = transform.position;
            var area = MapWalkArea.Current;
            if (input.sqrMagnitude > 0.01f)
            {
                // 원작 방향키는 월드 고정 방향 (중국판 exe 0x420740 — 카메라를 읽지 않음). 원작 카메라도 방향이 고정이라
                // 화면 위 = 원작 +z. 카메라 실제 회전(합체 연출·흔들림)을 읽으면 방향이 튀므로 FollowCamera 의 고정 각을 씀
                var fc = CameraTransform != null ? CameraTransform.GetComponent<FollowCamera>() : null;
                var yaw = fc != null ? fc.InputYaw : CameraTransform != null ? CameraTransform.eulerAngles.y : FollowCamera.OriginalYaw;
                var rot = Quaternion.Euler(0f, yaw, 0f);
                var dir = rot * new Vector3(input.x, 0f, input.y).normalized;
                transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
                if (!attacking)
                {
                    var next = pos + dir * (MoveSpeed * Time.deltaTime);
                    if (area != null) next = area.Slide(pos, next);
                    if ((next - pos).sqrMagnitude > 1e-8f) { pos = next; _dirtySinceSend = true; }
                }
            }
            // 공격 중 내딛기: 원작 sap run→stop 구간 동안 캐릭터 앞으로 계열별 속도 (exe 0x42ade0 — ComboTiming.LungeSpeed)
            float lunge = View != null ? View.LungeSpeedNow : 0f;
            if (lunge > 0f)
            {
                var next = pos + transform.forward * (lunge * Time.deltaTime);
                if (area != null) next = area.Slide(pos, next);
                if ((next - pos).sqrMagnitude > 1e-8f) { pos = next; _dirtySinceSend = true; }
            }
            pos.y = GroundHeight.Sample(pos.x, pos.z, pos.y);
            transform.position = pos;
            if (!_groundLogged)
            {
                // 진단 (사용자: "발이 바닥에 잠김"): 서 있는 바닥 콜라이더와 높이를 한 번 남김. 콜라이더가 없으면 높이 0 으로 섬
                _groundLogged = true;
                var hitName = GroundHeight.ProbeName(pos.x, pos.z, pos.y);
                Debug.Log($"[GhostX] 바닥 진단: 위치 ({pos.x:F2}, {pos.y:F3}, {pos.z:F2}) · 바닥 콜라이더 {(hitName ?? "없음 → 높이 0 사용")} · 맵 {(MapWalkArea.Current != null ? MapWalkArea.Current.MapId.ToString() : "-")}");
            }
            if (!airborne) View.SetState(state);

            if (_syncTimer >= 0f)
            {
                _syncTimer -= Time.deltaTime;
                if (_syncTimer < 0f) { SendMove(state); return; }
            }

            _sendTimer += Time.deltaTime;
            bool stateChanged = state != _sentState;
            bool lungeEnded = _wasLunging && lunge <= 0f && _dirtySinceSend;   // 내딛기가 끝난 자리를 바로 한 번 알림
            _wasLunging = lunge > 0f;
            if (stateChanged || lungeEnded || ((state != MoveState.Idle || lunge > 0f) && _sendTimer >= ClientConfig.MoveSendInterval && _dirtySinceSend))
                SendMove(state);
        }

        void SendMove(MoveState state)
        {
            _sendTimer = 0f;
            _sentState = state;
            _dirtySinceSend = false;
            var p = transform.position;
            NetPump.Instance.Send(new C2S_Move
            {
                Seq = ++_seq, X = p.x, Z = p.z, Dir = CharacterView.RotationToDir(transform.rotation), State = state,
            });
        }

        /// <summary>서버가 이동을 거부 → 서버 위치로</summary>
        public void Correct(S2C_MoveCorrect c)
        {
            var y = GroundHeight.Sample(c.X, c.Z, transform.position.y);
            transform.position = new Vector3(c.X, y, c.Z);
            Debug.Log($"[GhostX] 이동 보정 seq {c.Seq} → ({c.X:F2}, {c.Z:F2})");
        }
    }
}
