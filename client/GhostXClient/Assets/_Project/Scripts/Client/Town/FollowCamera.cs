using System.Collections.Generic;
using System.Globalization;
using GhostX.Rendering;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 게임 카메라. 기본 = **원작 시점** (맵 xml caminfo), ` 키(원작 keyinfo key_camera=192)로 룩뎁 게임 시점과 전환.
    ///
    /// 원작 caminfo 한 줄 = "사각형번호 : a b zLine mode x y z side" (원작 좌표).
    /// 전체 맵 994건을 걷는 사각형과 맞춰 본 해석 (추정 — 실행 파일은 풀지 않음):
    /// - zLine = 카메라가 서는 **월드 z** (870건이 그 사각형 앞쪽). 카메라는 이 선 위에서 캐릭터 x 를 따라가는 횡스크롤 측면 시점
    /// - mode 2.0 = 이 값 사용, "0 0" = 덮어쓰지 않음
    /// - b 3.4 = 카메라 높이, a 2.4 = 바라보는 높이 (캐릭터 발 기준). x y z(대부분 비어 있음 −107374176) · side(−1/0/1) 는 아직 안 씀
    /// - 목록에 없는 사각형은 그 맵에서 가장 많이 쓴 zLine (쇼핑타운 = −4, 길 앞쪽 가장자리 0.1 보다 4m 앞)
    /// - 화각은 원작 Config.ini Sight=30 을 세로 화각으로 봄 (추정)
    /// 맵 판정 자료(MapWalkArea)가 없는 맵(임시 던전)은 룩뎁 시점.
    /// </summary>
    public sealed class FollowCamera : MonoBehaviour
    {
        public Transform Target;
        public Camera Cam;

        [Header("원작 시점 (caminfo 없을 때 기본값)")]
        public float OriginalFov = 30f;
        public float DefaultHeight = 3.4f;
        public float DefaultLookHeight = 2.4f;
        /// <summary>zLine 이 바뀔 때(구역 이동) 따라가는 시간</summary>
        public float ZSmoothTime = 0.6f;
        public float YSmoothTime = 0.25f;

        public bool UseOriginal = true;

        struct CamLine { public float LookH, Height, GameZ; }

        MapWalkArea _parsedFor;
        readonly Dictionary<int, CamLine> _lines = new Dictionary<int, CamLine>();
        CamLine _default;
        bool _hasOriginal;
        float _z, _zVel, _y, _yVel;
        bool _snap = true;

        void LateUpdate()
        {
            var kb = Keyboard.current;
            if (kb != null && kb.backquoteKey.wasPressedThisFrame) { UseOriginal = !UseOriginal; _snap = true; }
            if (Target == null) return;

            var area = MapWalkArea.Current;
            if (area != _parsedFor) Parse(area);

            if (UseOriginal && _hasOriginal) Original(area);
            else Lookdev();
        }

        void Original(MapWalkArea area)
        {
            var p = Target.position;
            var line = _default;
            for (int i = 0; i < area.Rects.Count; i++)
                if (area.Rects[i].Contains(p.x, p.z)) { if (_lines.TryGetValue(i, out var l)) line = l; break; }

            if (_snap) { _z = line.GameZ; _y = p.y; _zVel = _yVel = 0f; _snap = false; }
            _z = Mathf.SmoothDamp(_z, line.GameZ, ref _zVel, ZSmoothTime);
            _y = Mathf.SmoothDamp(_y, p.y, ref _yVel, YSmoothTime);

            // 원작 +z(안쪽) = 게임 −z → 카메라는 게임 +z 쪽에서 −z 를 봄 (yaw 180). 좌우는 평행이동만 → 방향키가 늘 화면 기준
            var pos = new Vector3(p.x, _y + line.Height, _z);
            var depth = Mathf.Max(0.5f, pos.z - p.z);
            var pitch = Mathf.Atan2(line.Height - line.LookH, depth) * Mathf.Rad2Deg;
            transform.SetPositionAndRotation(pos, Quaternion.Euler(pitch, 180f, 0f));
            if (Cam != null) Cam.fieldOfView = OriginalFov;
        }

        void Lookdev()
        {
            // 룩뎁 LookdevCameraRig.ApplyPose 와 같은 식 (렌더 프로파일의 게임 시점)
            var d = RenderProfileApplier.Instance != null ? RenderProfileApplier.Instance.Current : null;
            var c = d != null ? d.camera : new CameraSettings();
            var rot = Quaternion.Euler(c.pitch, c.yaw, 0f);
            var pivot = Target.position + Vector3.up * c.targetHeight;
            transform.SetPositionAndRotation(pivot + rot * new Vector3(0f, 0f, -c.distance), rot);
            if (Cam != null) Cam.fieldOfView = c.fov;
            _snap = true;
        }

        void Parse(MapWalkArea area)
        {
            _parsedFor = area;
            _lines.Clear();
            _hasOriginal = false;
            _snap = true;
            if (area == null || area.Rects.Count == 0) return;

            var counts = new Dictionary<float, int>();
            foreach (var raw in area.CamInfo)
            {
                var colon = raw.IndexOf(':');
                if (colon < 0 || !int.TryParse(raw.Substring(0, colon).Trim(), out var idx)) continue;
                var v = raw.Substring(colon + 1).Split((char[])null, System.StringSplitOptions.RemoveEmptyEntries);
                if (v.Length < 4) continue;
                float F(int i) => float.Parse(v[i], CultureInfo.InvariantCulture);
                if (Mathf.Approximately(F(3), 0f)) continue;   // "0 0" = 덮어쓰지 않음
                var line = new CamLine { LookH = F(0), Height = F(1), GameZ = -F(2) };
                _lines[idx] = line;
                counts.TryGetValue(line.GameZ, out var n);
                counts[line.GameZ] = n + 1;
            }

            // 목록에 없는 사각형: 그 맵에서 가장 많이 쓴 zLine, 하나도 없으면 길 앞쪽 가장자리 + 4m
            float front = float.MinValue;
            foreach (var r in area.Rects) front = Mathf.Max(front, r.Z1);
            _default = new CamLine { LookH = DefaultLookHeight, Height = DefaultHeight, GameZ = front + 4f };
            int best = 0;
            foreach (var kv in counts)
                if (kv.Value > best) { best = kv.Value; _default.GameZ = kv.Key; }
            _hasOriginal = true;
        }
    }
}
