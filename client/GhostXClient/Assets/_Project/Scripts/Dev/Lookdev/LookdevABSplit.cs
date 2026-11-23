using GhostX.Rendering;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace GhostX.Lookdev
{
    /// <summary>
    /// A/B 화면 나누기: 왼쪽 = A(현재 편집 중 프로파일), 오른쪽 = B(비교 프로파일, 기본 "원작 재현(2010)").
    /// 같은 장면을 카메라 2대로 그리고, 각 카메라가 그려지기 직전(beginCameraRendering)에
    /// 셰이더 전역값·주광·대상별 덮어쓰기·카메라 AA 를 그 카메라의 프로파일로 바꿔 끼운다.
    /// 후처리는 카메라별 Volume 레이어(B = 31번)로 나눈다.
    /// 한계: URP 에셋 수준 값(렌더 스케일, MSAA 샘플 수, 그림자 거리·해상도, SSAO 세기)은 A 값을 같이 쓴다.
    /// </summary>
    public class LookdevABSplit : MonoBehaviour
    {
        public const int VolumeLayerB = 31;

        public RenderProfileApplier applier;
        public Camera cameraA;

        public bool Enabled { get; private set; }
        public RenderProfileData ProfileB { get; private set; }
        public Camera CameraB => _camB;

        private Camera _camB;
        private Volume _volumeB;
        private VolumeProfile _volumeProfileB;
        private Rect _rectA;
        private int _maskA = -1;

        private void OnEnable() => RenderPipelineManager.beginCameraRendering += OnBeginCamera;

        private void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
            if (Enabled) SetEnabled(false);
        }

        private void OnDestroy()
        {
            if (_volumeProfileB != null) Destroy(_volumeProfileB);
        }

        public void SetProfileB(RenderProfileData d)
        {
            ProfileB = d?.Clone() ?? RenderProfileData.CreateOriginal2010();
            ProfileB.Sanitize();
            if (_volumeProfileB != null) RenderProfileApplier.ApplyVolumeProfile(ProfileB, _volumeProfileB);
            if (Enabled) RefreshShared();
        }

        public void SetEnabled(bool on)
        {
            if (applier == null) applier = RenderProfileApplier.Instance;
            if (cameraA == null) cameraA = Camera.main;
            if (cameraA == null || applier == null) return;
            if (ProfileB == null) SetProfileB(RenderProfileData.CreateOriginal2010());

            if (on && !Enabled)
            {
                EnsureCameraB();
                EnsureVolumeB();
                _rectA = cameraA.rect;
                var addA = cameraA.GetUniversalAdditionalCameraData();
                _maskA = addA.volumeLayerMask;
                addA.volumeLayerMask = _maskA & ~(1 << VolumeLayerB);
                cameraA.rect = new Rect(0f, 0f, 0.5f, 1f);
                _camB.rect = new Rect(0.5f, 0f, 0.5f, 1f);
                _camB.gameObject.SetActive(true);
                _volumeB.gameObject.SetActive(true);
                Enabled = true;
                RefreshShared();
            }
            else if (!on && Enabled)
            {
                cameraA.rect = _rectA;
                if (_maskA != -1) cameraA.GetUniversalAdditionalCameraData().volumeLayerMask = _maskA;
                if (_camB != null) _camB.gameObject.SetActive(false);
                if (_volumeB != null) _volumeB.gameObject.SetActive(false);
                Enabled = false;
                applier.Reapply();
            }
        }

        /// <summary>A·B 공용 값(URP 에셋) 갱신: SSAO 는 둘 중 하나라도 쓰면 켬.</summary>
        public void RefreshShared()
        {
            if (!Enabled || applier == null || applier.Current == null) return;
            RenderProfileApplier.ApplyPipelineQuality(applier.Current, applier.Current.post.ssao || (ProfileB != null && ProfileB.post.ssao));
            RenderProfileApplier.ApplyCamera(ProfileB, _camB, setFov: false);
        }

        private void EnsureCameraB()
        {
            if (_camB != null) return;
            var go = new GameObject("Lookdev Camera B (비교)");
            go.hideFlags = HideFlags.DontSave;
            _camB = go.AddComponent<Camera>();
            _camB.CopyFrom(cameraA);
            var add = _camB.GetUniversalAdditionalCameraData();
            add.renderPostProcessing = true;
            add.volumeLayerMask = 1 << VolumeLayerB;
            go.SetActive(false);
        }

        private void EnsureVolumeB()
        {
            if (_volumeB != null) return;
            var go = new GameObject("Lookdev Volume B (비교)");
            go.hideFlags = HideFlags.DontSave;
            go.layer = VolumeLayerB;
            _volumeB = go.AddComponent<Volume>();
            _volumeB.isGlobal = true;
            _volumeB.priority = 100f;
            _volumeProfileB = ScriptableObject.CreateInstance<VolumeProfile>();
            _volumeProfileB.hideFlags = HideFlags.DontSave;
            RenderProfileApplier.ApplyVolumeProfile(ProfileB, _volumeProfileB);
            _volumeB.sharedProfile = _volumeProfileB;
            go.SetActive(false);
        }

        private void LateUpdate()
        {
            if (!Enabled || _camB == null || cameraA == null) return;
            _camB.transform.SetPositionAndRotation(cameraA.transform.position, cameraA.transform.rotation);
            _camB.fieldOfView = cameraA.fieldOfView;
            _camB.nearClipPlane = cameraA.nearClipPlane;
            _camB.farClipPlane = cameraA.farClipPlane;
        }

        private void OnBeginCamera(ScriptableRenderContext ctx, Camera cam)
        {
            if (!Enabled || applier == null) return;
            if (cam == _camB) applier.ApplyCameraScoped(ProfileB, _camB);
            else applier.ApplyCameraScoped(applier.Current, cam == cameraA ? cameraA : null);
        }
    }
}
