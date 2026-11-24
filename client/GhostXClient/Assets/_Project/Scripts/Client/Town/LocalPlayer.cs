using GhostX.Client.Net;
using GhostX.Client.View;
using GhostX.Shared.Net;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 내 캐릭터: WASD(카메라 기준)로 바로 움직이고(예측), 이동 중 10Hz + 상태가 바뀌는 순간 C2S_Move.
    /// 서버가 거부하면 S2C_MoveCorrect 위치로 스냅 (설계 §3-5 B).
    /// </summary>
    public sealed class LocalPlayer : MonoBehaviour
    {
        public CharacterView View;
        public Transform CameraTransform;
        public float MoveSpeed = 5f;
        /// <summary>채팅 입력 중이면 이동 키 무시</summary>
        public System.Func<bool> InputBlocked;

        uint _seq;
        float _sendTimer;
        MoveState _sentState = MoveState.Idle;
        bool _dirtySinceSend;

        void Update()
        {
            var kb = Keyboard.current;
            Vector2 input = Vector2.zero;
            if (kb != null && (InputBlocked == null || !InputBlocked()))
            {
                if (kb.wKey.isPressed || kb.upArrowKey.isPressed) input.y += 1f;
                if (kb.sKey.isPressed || kb.downArrowKey.isPressed) input.y -= 1f;
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) input.x += 1f;
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) input.x -= 1f;
            }

            var state = input.sqrMagnitude > 0.01f ? MoveState.Run : MoveState.Idle;
            if (state == MoveState.Run)
            {
                // 카메라의 수평 방향 기준
                var yaw = CameraTransform != null ? CameraTransform.eulerAngles.y : 0f;
                var rot = Quaternion.Euler(0f, yaw, 0f);
                var dir = rot * new Vector3(input.x, 0f, input.y).normalized;
                transform.position += dir * (MoveSpeed * Time.deltaTime);
                transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
                _dirtySinceSend = true;
            }
            View.SetState(state);

            _sendTimer += Time.deltaTime;
            bool stateChanged = state != _sentState;
            if (stateChanged || (state == MoveState.Run && _sendTimer >= ClientConfig.MoveSendInterval && _dirtySinceSend))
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
            transform.position = new Vector3(c.X, 0f, c.Z);
            Debug.Log($"[GhostX] 이동 보정 seq {c.Seq} → ({c.X:F2}, {c.Z:F2})");
        }
    }
}
