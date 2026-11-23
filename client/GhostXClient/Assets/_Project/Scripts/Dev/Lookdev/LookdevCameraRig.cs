using System;
using System.Collections.Generic;
using GhostX.Rendering;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GhostX.Lookdev
{
    /// <summary>
    /// 룩뎁 카메라: 자유 궤도 + "게임 시점" 프리셋 + 고정 시점(스크린샷용).
    /// 조작: 우클릭/좌클릭 드래그 = 회전, 가운데 드래그 = 이동, 휠 = 거리, G = 게임 시점, 1~4 = 고정 시점.
    /// </summary>
    public class LookdevCameraRig : MonoBehaviour
    {
        [Serializable]
        public class Viewpoint
        {
            public string name = "View";
            public Vector3 target = Vector3.up;
            public float yaw = 180f;
            public float pitch = 25f;
            public float distance = 6f;
        }

        public Camera cam;
        public Vector3 target = new Vector3(0f, 1f, 0f);
        public float yaw = 180f;
        public float pitch = 30f;
        public float distance = 8f;

        [Header("게임 시점 기준점 (캐릭터 발밑)")]
        public Vector3 gameViewPivot = Vector3.zero;

        [Header("고정 시점 4개 (캐릭터·요괴·몬스터·맵)")]
        public List<Viewpoint> viewpoints = new List<Viewpoint>();

        public float orbitSpeed = 0.25f;
        public float panSpeed = 0.002f;

        /// <summary>화면 좌표(좌하단 원점)가 UI 위면 true — 패널이 설정</summary>
        public Func<Vector2, bool> isPointerOverUI;

        private bool _dragging;

        private void Reset() => cam = GetComponent<Camera>();

        private void LateUpdate()
        {
            if (cam == null) cam = GetComponent<Camera>();
            HandleInput();
            ApplyPose();
        }

        private void HandleInput()
        {
            var mouse = Mouse.current;
            var kb = Keyboard.current;
            if (mouse != null)
            {
                Vector2 pos = mouse.position.ReadValue();
                bool overUI = isPointerOverUI != null && isPointerOverUI(pos);
                bool anyPressed = mouse.leftButton.wasPressedThisFrame || mouse.rightButton.wasPressedThisFrame || mouse.middleButton.wasPressedThisFrame;
                if (anyPressed) _dragging = !overUI;
                if (!mouse.leftButton.isPressed && !mouse.rightButton.isPressed && !mouse.middleButton.isPressed) _dragging = false;

                Vector2 delta = mouse.delta.ReadValue();
                if (_dragging)
                {
                    if (mouse.leftButton.isPressed || mouse.rightButton.isPressed)
                    {
                        yaw += delta.x * orbitSpeed;
                        pitch = Mathf.Clamp(pitch - delta.y * orbitSpeed, -10f, 89f);
                    }
                    else if (mouse.middleButton.isPressed && cam != null)
                    {
                        var t = cam.transform;
                        target -= (t.right * delta.x + t.up * delta.y) * (panSpeed * distance);
                    }
                }
                float scroll = mouse.scroll.ReadValue().y;
                if (!overUI && Mathf.Abs(scroll) > 0.01f)
                    distance = Mathf.Clamp(distance * (scroll > 0 ? 0.9f : 1.1f), 0.5f, 200f);
            }
            if (kb != null)
            {
                if (kb.gKey.wasPressedThisFrame) GoGameView();
                if (kb.digit1Key.wasPressedThisFrame) GoViewpoint(0);
                if (kb.digit2Key.wasPressedThisFrame) GoViewpoint(1);
                if (kb.digit3Key.wasPressedThisFrame) GoViewpoint(2);
                if (kb.digit4Key.wasPressedThisFrame) GoViewpoint(3);
            }
        }

        public void ApplyPose()
        {
            if (cam == null) return;
            var rot = Quaternion.Euler(pitch, yaw, 0f);
            cam.transform.SetPositionAndRotation(target + rot * new Vector3(0f, 0f, -distance), rot);
        }

        /// <summary>프로파일의 게임 시점(FOV·거리·피치·요·높이)으로 이동.</summary>
        public void GoGameView()
        {
            var d = RenderProfileApplier.Instance != null ? RenderProfileApplier.Instance.Current : null;
            var c = d != null ? d.camera : new CameraSettings();
            target = gameViewPivot + Vector3.up * c.targetHeight;
            yaw = c.yaw; pitch = c.pitch; distance = c.distance;
            if (cam != null) cam.fieldOfView = c.fov;
            ApplyPose();
        }

        public void GoViewpoint(int i)
        {
            if (i < 0 || i >= viewpoints.Count) return;
            var v = viewpoints[i];
            target = v.target; yaw = v.yaw; pitch = v.pitch; distance = v.distance;
            ApplyPose();
        }
    }
}
