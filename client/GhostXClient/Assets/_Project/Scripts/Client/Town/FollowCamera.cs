using GhostX.Rendering;
using UnityEngine;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 원작풍 고정 쿼터뷰: 렌더 프로파일의 게임 시점(FOV·거리·피치·요·주시 높이)으로 대상을 따라간다.
    /// 룩뎁 LookdevCameraRig.ApplyPose 와 같은 식이라 룩뎁에서 본 게임 시점과 같은 화면.
    /// (카메라 방식 선택 — 원작 고정 / 제한 회전 / 3인칭 — 은 나중에 설정으로)
    /// </summary>
    public sealed class FollowCamera : MonoBehaviour
    {
        public Transform Target;
        public Camera Cam;

        void LateUpdate()
        {
            if (Target == null) return;
            var d = RenderProfileApplier.Instance != null ? RenderProfileApplier.Instance.Current : null;
            var c = d != null ? d.camera : new CameraSettings();
            var rot = Quaternion.Euler(c.pitch, c.yaw, 0f);
            var pivot = Target.position + Vector3.up * c.targetHeight;
            transform.SetPositionAndRotation(pivot + rot * new Vector3(0f, 0f, -c.distance), rot);
            if (Cam != null) Cam.fieldOfView = c.fov;
        }
    }
}
