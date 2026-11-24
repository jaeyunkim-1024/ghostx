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
    /// 원작 맵이 있으면 걷는 영역(MapWalkArea) 밖으로는 미리 막고(벽에서 미끄러짐), 높이는 바닥을 따라간다.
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
        float _syncTimer = -1f;

        /// <summary>delay 초 뒤 현재 위치를 한 번 보냄 (입장 위치를 걷는 영역 안으로 옮겼을 때 — 서버 이동 검증 여유가 쌓이도록 조금 기다림)</summary>
        public void QueueSync(float delay) => _syncTimer = delay;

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
            var pos = transform.position;
            if (state == MoveState.Run)
            {
                // 카메라의 수평 방향 기준
                var yaw = CameraTransform != null ? CameraTransform.eulerAngles.y : 0f;
                var rot = Quaternion.Euler(0f, yaw, 0f);
                var dir = rot * new Vector3(input.x, 0f, input.y).normalized;
                var next = pos + dir * (MoveSpeed * Time.deltaTime);
                var area = MapWalkArea.Current;
                if (area != null) next = area.Slide(pos, next);
                transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
                if ((next - pos).sqrMagnitude > 1e-8f) { pos = next; _dirtySinceSend = true; }
            }
            pos.y = GroundHeight.Sample(pos.x, pos.z, pos.y);
            transform.position = pos;
            View.SetState(state);

            if (_syncTimer >= 0f)
            {
                _syncTimer -= Time.deltaTime;
                if (_syncTimer < 0f) { SendMove(state); return; }
            }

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
            var y = GroundHeight.Sample(c.X, c.Z, transform.position.y);
            transform.position = new Vector3(c.X, y, c.Z);
            Debug.Log($"[GhostX] 이동 보정 seq {c.Seq} → ({c.X:F2}, {c.Z:F2})");
        }
    }
}
