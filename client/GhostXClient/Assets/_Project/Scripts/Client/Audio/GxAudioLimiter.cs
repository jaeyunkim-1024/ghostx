using System;
using System.Threading;
using UnityEngine;

namespace GhostX.Client.Audio
{
    /// <summary>
    /// 최종 출력 리미터 (이슈 #10, 2026-12-02 — 미션 7 Mr.머독 보스전 「터지는」 소리).
    /// 사용자 결정: 소리 크기는 원작 그대로(머독 표 음량 2 · 3, Miles 곡선 GxAudio.Gain, 효과음 옵션 · 거리 계단 · 장면 중 2D 1.0 · pan 가운데 모두 그대로),
    /// **여러 소리가 겹쳐 합이 0 dBFS 를 넘을 때 찢어지는(클리핑) 것만** 막는다.
    ///
    /// 방식: AudioListener 오브젝트의 OnAudioFilterRead = Unity 가 모든 AudioSource(BGM · 효과음 · 맵 반복음)를 다 섞은 최종 출력.
    ///   - 문턱(Ceiling) −1 dBFS: 소리 하나는 최대여도 Gain(1) = 0.812(−1.8 dBFS) 라 원본 파일이 0 dBFS 여도 문턱 아래 → **혼자 나는 소리 · 평소 음량은 배율 1.0 그대로(손대지 않음)**.
    ///     겹친 합의 순간 최고값이 문턱을 넘을 때만 그 구간을 눌러 문턱에 맞춤(좌우 같은 배율 — 소리 위치 · 가운데 pan 그대로).
    ///   - 미리 보기 3 ms(출력이 그만큼 늦음 — 들리지 않는 수준): 큰 값이 나오기 전에 배율을 미리 부드럽게 내려 찢어짐 · 딸깍임 없이 누름.
    ///   - 풀림 150 ms: 겹침이 끝나면 원래 크기(1.0)로 천천히 돌아옴.
    /// 원작 근거: 원작은 Miles quick API 만 쓰고 클리핑 처리 · 같은 소리 동시 수 제한이 없음(10-사운드.md §9-5). Miles 믹서 동시 재생 칸 = 기본값 64
    ///   (exe 가 AIL_set_preference 를 안 부름 → mss32.dll 0x211010ec 기본 DIG_MIXER_CHANNELS 0x40, 0x211331ff 에서 칸 64개 할당) — 넘치면 새 소리가 안 남.
    ///   이 리미터는 원작에 없는 장치(원작 값 없음)이며, 음량을 바꾸지 않는 쪽으로 고른 것.
    /// 결정 · 대안: 10-사운드.md §9-6.
    ///
    /// 이슈 #26 (2026-12-02, 맵 이동마다 파열음): 예전엔 씬마다 새로 생기는 카메라 AudioListener 에 붙여 맵을 옮길 때마다 리미터가
    /// 없어지고 새로 생겼음 → 늦춘 3 ms 가 버려지고 새 리미터가 3 ms 동안 0 을 낸 뒤 다시 소리를 내 곡 · 반복음이 「소리 → 0 → 소리」로 두 번 끊김(딸깍).
    /// 지금은 GxAudio 의 영구 리스너 하나에만 붙어 게임 내내 그대로 이어지고(맵 이동과 무관), 처음 시작 · 출력 장치 변경 때만 다시 준비하며
    /// 그때도 늦춘 구간이 찬 뒤 10 ms 동안 0 → 1 로 올려 끊김 없이 시작함.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class GxAudioLimiter : MonoBehaviour
    {
        /// <summary>문턱 −1 dBFS (선형 0.891)</summary>
        public const float Ceiling = 0.8912509f;
        const float LookaheadSec = 0.003f;
        const float ReleaseSec = 0.15f;
        /// <summary>다시 준비한 뒤 출력을 0 → 1 로 올리는 시간 (갑자기 소리가 튀어나오는 딸깍 방지, 이슈 #26)</summary>
        const float StartFadeSec = 0.01f;

        // 오디오 스레드 상태
        int _rate, _L;
        float[] _delay;       // 늦춘 소리 (프레임 × 채널, 고리)
        int _delayCh, _dw;    // 채널 수 · 쓰는 자리(프레임)
        float[] _req;         // 프레임마다 필요한 배율 (고리, 길이 L)
        long[] _dqIdx;        // 최근 L+1 프레임 최소값 찾기 (단조 덱 — 프레임 번호)
        float[] _dqVal;
        int _dqHead, _dqCount;
        float[] _hold;        // 최소값 고리 (길이 L) — 평균용
        double _holdSum;
        long _n;              // 지금까지 처리한 프레임 수
        float _env = 1f;
        float _relStep;
        int _startFade;       // 시작 올림 길이(프레임)

        // 메인 스레드 로그용 (지난 구간 가장 많이 누른 배율 — 1 = 안 누름, float 비트로 주고받음)
        int _minGainBits = BitConverter.SingleToInt32Bits(1f);
        // 출력 장치가 바뀜 → 오디오 스레드가 다음 블록에서 다시 준비 (#26: 예전엔 메인 스레드가 _delay 를 null 로 바꿔 쓰는 도중 블록과 엇갈릴 수 있었음)
        volatile bool _resetReq;

        void Awake()
        {
            _rate = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 48000;
            AudioSettings.OnAudioConfigurationChanged += OnConfigChanged;
        }

        void OnDestroy() => AudioSettings.OnAudioConfigurationChanged -= OnConfigChanged;

        void OnConfigChanged(bool deviceWasChanged)
        {
            _rate = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 48000;
            _resetReq = true;   // 다음 블록에서 새 표본율 · 채널로 다시 준비
        }

        void Setup(int channels)
        {
            _resetReq = false;
            _startFade = Mathf.Max(1, Mathf.RoundToInt(StartFadeSec * _rate));
            _L = Mathf.Max(2, Mathf.RoundToInt(LookaheadSec * _rate));
            _delayCh = channels;
            _delay = new float[_L * channels];
            _req = new float[_L];
            _hold = new float[_L];
            _dqIdx = new long[_L + 2];
            _dqVal = new float[_L + 2];
            for (int i = 0; i < _L; i++) { _req[i] = 1f; _hold[i] = 1f; }
            _holdSum = _L;
            _dqHead = 0; _dqCount = 0; _dw = 0; _n = 0; _env = 1f;
            _relStep = 1f / Mathf.Max(1f, ReleaseSec * _rate);   // 가장 많이 눌렀을 때도 풀림 시간 안에 1.0 으로
        }

        /// <summary>
        /// 최종 출력 (오디오 스레드). 프레임 p 의 필요 배율 r = min(1, 문턱 / 그 프레임 좌우 최고값).
        /// hold[n] = 프레임 n−L ~ n 의 r 최소, s[n] = 최근 L 개 hold 평균 → 출력 프레임(n − L, 늦춘 소리) 의 r 이 평균에 든 hold 모두에 들어 있어
        /// s[n] ≤ r 이라 문턱을 안 넘음(평균이 배율 계단을 부드럽게).
        /// 풀림 = env 가 s 보다 크면 s 로 바로, 작으면 relStep 씩 올라감(s 를 넘지 않음).
        /// </summary>
        void OnAudioFilterRead(float[] data, int channels)
        {
            if (channels <= 0) return;
            if (_resetReq || _delay == null || _delayCh != channels) Setup(channels);
            int frames = data.Length / channels;
            float minG = 1f;
            for (int f = 0; f < frames; f++)
            {
                int o = f * channels;
                // 1) 이 프레임 최고값 → 필요 배율
                float peak = 0f;
                for (int c = 0; c < channels; c++) { float a = Math.Abs(data[o + c]); if (a > peak) peak = a; }
                float r = peak > Ceiling ? Ceiling / peak : 1f;

                // 2) 최근 L+1 프레임(n−L ~ n) 최소 (단조 덱)
                int cap = _dqIdx.Length;
                while (_dqCount > 0 && _dqVal[(_dqHead + _dqCount - 1) % cap] >= r) _dqCount--;
                _dqIdx[(_dqHead + _dqCount) % cap] = _n;
                _dqVal[(_dqHead + _dqCount) % cap] = r;
                _dqCount++;
                long oldest = _n - _L;
                while (_dqIdx[_dqHead] < oldest) { _dqHead = (_dqHead + 1) % cap; _dqCount--; }
                float hold = _dqVal[_dqHead];

                // 3) 최근 L 개 hold 평균
                int hi = (int)(_n % _L);
                _holdSum += hold - _hold[hi];
                _hold[hi] = hold;
                float s = (float)(_holdSum / _L);
                if (s > 1f) s = 1f;

                // 4) 풀림
                if (s < _env) _env = s;
                else { _env += _relStep; if (_env > s) _env = s; }
                if (_env < minG) minG = _env;

                // 5) 늦춘 소리 꺼내 배율 곱하고, 지금 소리를 넣음.
                //    다시 준비한 직후엔 늦춘 칸이 0 이라 처음 L 프레임은 0, 그 뒤 StartFade 동안 0 → 1 로 올림 (#26 — 소리가 갑자기 튀어나오지 않게)
                float sg = 1f;
                long since = _n - _L;
                if (since < _startFade) sg = since <= 0 ? 0f : (float)since / _startFade;
                int d = _dw * channels;
                for (int c = 0; c < channels; c++)
                {
                    float x = data[o + c];
                    float y = _delay[d + c] * _env * sg;
                    // 평균 · 부동소수 오차로 아주 조금 넘는 경우만 문턱에 맞춤(정상이면 안 걸림)
                    if (y > Ceiling) y = Ceiling; else if (y < -Ceiling) y = -Ceiling;
                    data[o + c] = y;
                    _delay[d + c] = x;
                }
                _dw++; if (_dw >= _L) _dw = 0;
                _n++;
            }
            if (minG < 1f)
            {
                // 가장 많이 누른 값만 남김 (메인 스레드가 읽고 1 로 되돌림)
                int cur = Volatile.Read(ref _minGainBits);
                while (minG < BitConverter.Int32BitsToSingle(cur))
                {
                    int got = Interlocked.CompareExchange(ref _minGainBits, BitConverter.SingleToInt32Bits(minG), cur);
                    if (got == cur) break;
                    cur = got;
                }
            }
        }

        /// <summary>지난번 뒤로 가장 많이 누른 배율(1 = 안 누름)을 읽고 1 로 되돌림 — GxAudio 가 Console 기록에 씀</summary>
        public float TakeMinGain() => BitConverter.Int32BitsToSingle(Interlocked.Exchange(ref _minGainBits, BitConverter.SingleToInt32Bits(1f)));
    }
}
