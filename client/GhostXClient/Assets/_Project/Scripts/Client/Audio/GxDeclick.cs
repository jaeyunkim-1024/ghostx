using UnityEngine;

namespace GhostX.Client.Audio
{
    /// <summary>
    /// 곡 · 반복음 소스의 끊김 딸깍 방지 (이슈 #26, 2026-12-02 — 맵 이동마다 파열음).
    /// 맵을 옮길 때 곡(원작 0x548c00: 지금 스트림을 지우고 새로 처음부터)과 맵 반복음(원작 0x5530c0 → 샘플 내림)을 끊는데,
    /// 소리가 0 이 아닌 자리에서 바로 Stop 하면 파형이 한 표본 만에 0 으로 떨어져 「딱」 소리가 남.
    /// FadeOut() 을 부르면 오디오 스레드에서 FadeSec(15 ms) 동안 표본마다 1 → 0 으로 줄이고, 다 줄면 Silent = true → GxAudio 가 그때 Stop.
    /// 원작 동작(곡을 끊고 새 곡을 바로 처음부터 — 겹쳐 넘기기 없음)은 그대로: 새 곡은 다른 소스에서 바로 시작하고, 옛 곡은 15 ms 안에 사라짐(들리는 겹침 없음).
    /// 음량 · pan 은 안 바꿈(끊는 순간에만 작동).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class GxDeclick : MonoBehaviour
    {
        public const float FadeSec = 0.015f;

        volatile bool _fadeReq, _resetReq, _silent;
        float _step = 1f / (FadeSec * 48000f);
        // 오디오 스레드 전용
        bool _fading;
        float _g = 1f;

        /// <summary>메인 스레드: 지금부터 FadeSec 동안 줄여 무음으로</summary>
        public void FadeOut()
        {
            int rate = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 48000;
            _step = 1f / Mathf.Max(1f, FadeSec * rate);
            _silent = false;
            _fadeReq = true;
        }

        /// <summary>메인 스레드: Stop 한 뒤 다시 쓸 수 있게 배율 1 로 되돌림</summary>
        public void Restore()
        {
            _fadeReq = false;
            _silent = false;
            _resetReq = true;
        }

        /// <summary>줄이기가 끝나 무음 (GxAudio 가 Stop 해도 딸깍 없음)</summary>
        public bool Silent => _silent;

        void OnAudioFilterRead(float[] data, int channels)
        {
            if (_resetReq) { _resetReq = false; _fading = false; _g = 1f; }
            if (_fadeReq) { _fadeReq = false; if (!_fading) { _fading = true; _g = 1f; } }
            if (!_fading || channels <= 0) return;
            int frames = data.Length / channels;
            float step = _step;
            for (int f = 0; f < frames; f++)
            {
                _g -= step;
                if (_g < 0f) _g = 0f;
                int o = f * channels;
                for (int c = 0; c < channels; c++) data[o + c] *= _g;
            }
            if (_g <= 0f) _silent = true;
        }
    }
}
