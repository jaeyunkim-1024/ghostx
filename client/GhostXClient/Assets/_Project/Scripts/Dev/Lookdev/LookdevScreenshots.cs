using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace GhostX.Lookdev
{
    /// <summary>
    /// 스크린샷: 고정 시점 4장(캐릭터·요괴·몬스터·맵)을 PNG 로 저장. 패널은 찍는 동안 숨긴다.
    /// 저장 위치: <see cref="LookdevPaths.ScreenshotDir"/> (client/GhostXClient/Screenshots/Lookdev, gitignore).
    /// A/B 분할 중이면 분할 화면 그대로 찍힌다.
    /// </summary>
    public class LookdevScreenshots : MonoBehaviour
    {
        public LookdevCameraRig rig;

        public bool Busy { get; private set; }

        /// <summary>찍는 동안 숨길 UI (패널이 등록)</summary>
        public Action<bool> setUiVisible;

        public event Action<string> Finished;

        public void CaptureAll(string label)
        {
            if (Busy || rig == null) return;
            StartCoroutine(CaptureRoutine(label));
        }

        private IEnumerator CaptureRoutine(string label)
        {
            Busy = true;
            var dir = LookdevPaths.ScreenshotDir;
            Directory.CreateDirectory(dir);
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            string safe = LookdevPaths.SafeFileName(label);

            var saved = (rig.target, rig.yaw, rig.pitch, rig.distance);
            setUiVisible?.Invoke(false);

            int n = Mathf.Max(1, rig.viewpoints.Count);
            for (int i = 0; i < n; i++)
            {
                if (rig.viewpoints.Count > 0) rig.GoViewpoint(i);
                yield return null;                       // 새 시점으로 한 프레임 그리기
                yield return new WaitForEndOfFrame();
                var tex = ScreenCapture.CaptureScreenshotAsTexture();
                try
                {
                    string vname = rig.viewpoints.Count > 0 ? LookdevPaths.SafeFileName(rig.viewpoints[i].name) : "view";
                    File.WriteAllBytes(Path.Combine(dir, $"{stamp}_{safe}_{i + 1}_{vname}.png"), tex.EncodeToPNG());
                }
                finally { Destroy(tex); }
            }

            (rig.target, rig.yaw, rig.pitch, rig.distance) = saved;
            rig.ApplyPose();
            setUiVisible?.Invoke(true);
            Busy = false;
            Debug.Log($"[Lookdev] 스크린샷 {n}장 저장: {dir}");
            Finished?.Invoke(dir);
        }
    }
}
