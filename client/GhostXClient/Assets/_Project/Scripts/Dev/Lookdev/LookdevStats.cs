using Unity.Profiling;
using UnityEngine;

namespace GhostX.Lookdev
{
    /// <summary>
    /// 성능 표시: FPS(0.5초 평균), 프레임 시간, 드로우콜·배치·SetPass·삼각형 수(ProfilerRecorder), 메모리.
    /// 렌더 통계 카운터는 에디터와 개발 빌드에서만 값이 나온다.
    /// </summary>
    public class LookdevStats : MonoBehaviour
    {
        private ProfilerRecorder _drawCalls, _batches, _setPass, _tris, _verts, _usedMem;
        private float _accum;
        private int _frames;
        private float _fps, _ms;

        public string Text { get; private set; } = "";

        private void OnEnable()
        {
            _drawCalls = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count");
            _batches = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Batches Count");
            _setPass = ProfilerRecorder.StartNew(ProfilerCategory.Render, "SetPass Calls Count");
            _tris = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count");
            _verts = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Vertices Count");
            _usedMem = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "Total Used Memory");
        }

        private void OnDisable()
        {
            _drawCalls.Dispose(); _batches.Dispose(); _setPass.Dispose();
            _tris.Dispose(); _verts.Dispose(); _usedMem.Dispose();
        }

        private void Update()
        {
            _accum += Time.unscaledDeltaTime;
            _frames++;
            if (_accum < 0.5f) return;
            _fps = _frames / _accum;
            _ms = 1000f * _accum / _frames;
            _accum = 0f; _frames = 0;

            Text = $"FPS {_fps:0.0} ({_ms:0.0} ms)\n" +
                   $"드로우콜 {Val(_drawCalls)} · 배치 {Val(_batches)} · SetPass {Val(_setPass)}\n" +
                   $"삼각형 {Fmt(_tris)} · 정점 {Fmt(_verts)}\n" +
                   $"메모리 사용 {(_usedMem.Valid ? (_usedMem.LastValue / (1024f * 1024f)).ToString("0") + " MB" : "-")} · 화면 {Screen.width}x{Screen.height}";
        }

        private static string Val(ProfilerRecorder r) => r.Valid ? r.LastValue.ToString() : "-";

        private static string Fmt(ProfilerRecorder r)
        {
            if (!r.Valid) return "-";
            long v = r.LastValue;
            return v >= 1000000 ? (v / 1000000f).ToString("0.00") + "M" : v >= 1000 ? (v / 1000f).ToString("0.0") + "K" : v.ToString();
        }
    }
}
