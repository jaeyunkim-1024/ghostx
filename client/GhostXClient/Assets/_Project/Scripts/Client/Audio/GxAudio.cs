using System.Collections.Generic;
using GhostX.Client.Town;
using GhostX.Client.View;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using UnityEngine.Video;

namespace GhostX.Client.Audio
{
    /// <summary>
    /// 원작 사운드 (BGM · 효과음 · UI). 근거: 01.Rebuild/03.원작_동작_분석/10-사운드.md
    /// - 소리 파일: 한국판 Sound.pak 의 mp3 그대로 (tools/ui/import_sounds.py → Resources/GhostXSound, gitignore)
    /// - BGM: 중국판 exe 맵 BGM 선택 함수(0x553290 안, 0x5555ae~0x556990) 의 맵 → BGM·트랙 볼륨 그대로. 시작화면은 0x44e2b0 (bgm_1 0.7)
    /// - 볼륨: 원작 옵션 창(interface/option.xml) 은 BGM·효과음 두 막대, 기본값 1.0 (exe 기본값 — 아래 옵션 줄) — 같은 구조
    /// - 캐릭터·몬스터 효과음: 각 CharacterView 에 GxAnimSound 를 붙여 동작 시작·footprint 이벤트에 맞춰 재생 (GxAnimSound 참고)
    /// - UI: 원작 exe 0x46cb4c — 시작화면 메뉴 단추(1802~1805) 등은 ui_btn_03, 그 밖의 단추는 ui_btn_01
    /// 소리 파일이 없으면 조용히 넘어가지 않고 Console Error (몬스터별 소리처럼 원작에 원래 없는 것은 예외 — 원작도 무음)
    /// </summary>
    public sealed class GxAudio : MonoBehaviour
    {
        // ---- 옵션 (원작 option.xml: 배경음 · 효과음 막대). 기본 1.0 = 원작 exe 기본값 "1.f" (중국판 0x49ceb7 Music · 0x49cef3 Sound, AS-IS Config.ini 1.00 —
        // xml 의 "0.50" 은 자리 예시 글). 설정 창(OptionPanel, OPTHELP)이 막대를 움직이면 지금 값만 바꾸고(미리 듣기 — 저장 안 함),
        // [확인] 때 OptHelpSettings.Save → SaveVolumes + PlayerPrefs.Save. (#23 점검 2026-12-01: 예전엔 미리 듣기도 PlayerPrefs 에 바로 써서,
        // 창을 연 채 게임을 끄면 Unity 가 끌 때 PlayerPrefs 를 저장해 [확인] 안 한 값이 다음 실행에 남을 수 있었음)
        const string KeyBgm = "gx.vol.bgm", KeySfx = "gx.vol.sfx";
        static float s_bgmVol = -1f, s_sfxVol = -1f;   // -1 = 아직 저장값을 안 읽음
        public static float BgmVolume
        {
            get { if (s_bgmVol < 0f) s_bgmVol = Mathf.Clamp01(PlayerPrefs.GetFloat(KeyBgm, 1f)); return s_bgmVol; }
            set => s_bgmVol = Mathf.Clamp01(value);
        }
        public static float SfxVolume
        {
            get { if (s_sfxVol < 0f) s_sfxVol = Mathf.Clamp01(PlayerPrefs.GetFloat(KeySfx, 1f)); return s_sfxVol; }
            set => s_sfxVol = Mathf.Clamp01(value);
        }
        /// <summary>지금 볼륨을 PlayerPrefs 에 씀 (설정 [확인] — 디스크 저장은 부르는 쪽 PlayerPrefs.Save)</summary>
        public static void SaveVolumes()
        {
            PlayerPrefs.SetFloat(KeyBgm, BgmVolume);
            PlayerPrefs.SetFloat(KeySfx, SfxVolume);
        }

        const string Dir = "GhostXSound/";
        const string DataDir = "GhostXSoundData/";

        /// <summary>
        /// 원작 3D 효과음 0x548dc0(이름, 위치, 음량, 최대 거리) 의 최대 거리 기본값 — 캐릭터 소리 0x41e470 · 몬스터 피격 0x52bc03 · 몬스터 공격 표 대부분이 6
        /// (#23 2026-12-01: 예전 리메이크는 카메라에서 10m 까지 그대로 · 30m 에서 0 (추정)이라 방 안 몬스터 소리가 전부 크게 겹쳤음)
        /// </summary>
        public const float DefaultMaxDist = 6f;

        static GxAudio s_i;
        static HashSet<string> s_have;
        static readonly Dictionary<string, AudioClip> s_cache = new Dictionary<string, AudioClip>();
        static readonly HashSet<string> s_errored = new HashSet<string>();

        AudioSource _bgmA;
        string _bgmName;
        float _bgmTrackVol = 1f;
        readonly List<AudioSource> _pool = new List<AudioSource>();
        float _nextScan;
        readonly HashSet<VisualElement> _hookedRoots = new HashSet<VisualElement>();
        VisualElement _downBtn;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (s_i != null) return;
            var go = new GameObject("[GhostX] Audio");
            DontDestroyOnLoad(go);
            s_i = go.AddComponent<GxAudio>();
        }

        void Awake()
        {
            _bgmA = NewFadeSource("BGM 0", true);
            _bgmSrc.Add(_bgmA);
            for (int i = 0; i < 24; i++) _pool.Add(NewSource("SFX " + i, false));
            LoadManifest();
            // 이슈 #26: 듣는 귀(AudioListener) + 출력 리미터는 이 영구 오브젝트에 하나만 — 씬 카메라 리스너는 끔
            var lgo = new GameObject("리스너 (출력 리미터)");
            lgo.transform.SetParent(transform, false);
            _listener = lgo.AddComponent<AudioListener>();
            _limiter = lgo.AddComponent<GxAudioLimiter>();
            SceneManager.sceneLoaded += (s, _) => KeepOneListener(s.name);
            KeepOneListener(SceneManager.GetActiveScene().name);
        }

        // ------------------------------------------------------------------ 듣는 귀 · 출력 리미터 (이슈 #10 · #26, 2026-12-02)

        AudioListener _listener;
        GxAudioLimiter _limiter;
        float _limMin = 1f, _nextLimLog;

        /// <summary>
        /// 리스너는 이 영구 오브젝트([GhostX] Audio, DontDestroyOnLoad)의 것 하나만 켜 두고, 씬 카메라마다 있는 AudioListener 는 끔.
        /// #26 원인 (2026-12-02, 맵 이동마다 파열음): 예전엔 씬 카메라 리스너마다 GxAudioLimiter(최종 출력 리미터, #10)를 붙였는데,
        /// 맵을 옮기면(씬 단일 로드) 옛 카메라 · 리스너 · 리미터가 없어지고 새 씬 카메라에 새 리미터가 붙음 → 리미터가 늦춰 두던 3 ms 가 버려지고,
        /// 새 리미터는 늦춘 칸이 비어 3 ms 동안 0 을 낸 뒤 소리를 냄 = 계속 나던 곡 · 반복음 · 효과음이 「소리 → 0 → 소리」로 두 번 끊김(딸깍 · 파열음).
        /// 리스너가 바뀌는 순간 자체도 Unity 출력 사슬이 바뀌는 때라 리미터를 한 곳에 계속 두는 게 맞음.
        /// 모든 소리는 2D(spatialBlend 0 — 거리 감쇠는 원작 0x548dc0 처럼 음량으로 직접, 씬에 AudioSource 없음)라 리스너 위치는 소리에 영향 없음.
        /// 씬이 불릴 때와 0.5초마다(장면 무대 맵 등 씬 안에서 카메라가 새로 켜진 경우) 확인.
        /// </summary>
        void KeepOneListener(string scene)
        {
            if (_listener == null) return;
            if (!_listener.enabled) _listener.enabled = true;
            int off = 0;
            foreach (var l in FindObjectsByType<AudioListener>(FindObjectsSortMode.None))
                if (l != _listener && l.enabled) { l.enabled = false; off++; }
            if (off > 0)
                Debug.Log($"[GhostX] 소리: 씬 {scene} 카메라 리스너 {off}개 끔 — 소리 관리자 리스너 하나로 출력 (맵 이동 때 출력 리미터가 끊기지 않게, 이슈 #26)");
        }

        /// <summary>리미터가 1 dB 넘게 누른 적이 있으면 3초에 한 번 Console 기록 (어느 순간 겹쳤는지 Play 에서 대조용 — 화면 알림 아님)</summary>
        void LogLimiter()
        {
            if (_limiter != null) _limMin = Mathf.Min(_limMin, _limiter.TakeMinGain());
            if (Time.unscaledTime < _nextLimLog || _limMin >= 0.891f) return;
            _nextLimLog = Time.unscaledTime + 3f;
            Debug.Log($"[GhostX] 소리 리미터: 겹친 소리 합이 문턱(−1 dBFS)을 넘어 최대 {-20f * Mathf.Log10(Mathf.Max(_limMin, 1e-4f)):0.0} dB 눌렀음 (찢어짐 방지 — 소리 크기 자체는 원작 그대로, 이슈 #10)");
            _limMin = 1f;
        }

        AudioSource NewSource(string n, bool loop)
        {
            var child = new GameObject(n);
            child.transform.SetParent(transform, false);
            var s = child.AddComponent<AudioSource>();
            s.playOnAwake = false;
            s.loop = loop;
            s.spatialBlend = 0f;   // 거리 감쇠는 볼륨으로 직접 (원작 0x548dc0 도 Miles quick 2D 재생 + 거리 계단 음량)
            return s;
        }

        // ------------------------------------------------------------------ 끊김 딸깍 방지 (이슈 #26)

        /// <summary>곡 · 반복음 소스 (GxDeclick 달림 — 끊을 때 15 ms 줄인 뒤 멈춤)</summary>
        AudioSource NewFadeSource(string n, bool loop)
        {
            var s = NewSource(n, loop);
            s.gameObject.AddComponent<GxDeclick>();
            return s;
        }

        readonly List<AudioSource> _bgmSrc = new List<AudioSource>();
        readonly List<AudioSource> _loopSrc = new List<AudioSource>();
        readonly List<(AudioSource src, float until)> _stopping = new List<(AudioSource, float)>();
        readonly List<(Object host, AudioSource src)> _hostLoops = new List<(Object, AudioSource)>();

        /// <summary>
        /// 소리를 바로 Stop 하지 않고 GxDeclick 으로 15 ms 줄인 뒤 멈춤(다 줄면 TickStopping 이 Stop).
        /// 오디오가 멈춰 있어(창 비활성 등) 줄이기가 안 끝나면 0.25초 뒤 그냥 Stop.
        /// </summary>
        void SoftStop(AudioSource s)
        {
            if (s == null) return;
            if (!s.isPlaying) { s.Stop(); return; }
            var d = s.GetComponent<GxDeclick>();
            if (d == null) { Debug.LogError($"[GhostX] 소리: {s.name} 에 끊김 방지(GxDeclick)가 없어 바로 멈춤 — 딸깍 날 수 있음 (이슈 #26)"); s.Stop(); return; }
            foreach (var x in _stopping) if (x.src == s) return;
            d.FadeOut();
            _stopping.Add((s, Time.unscaledTime + 0.25f));
        }

        void TickStopping()
        {
            for (int i = _stopping.Count - 1; i >= 0; i--)
            {
                var (s, until) = _stopping[i];
                if (s == null) { _stopping.RemoveAt(i); continue; }
                var d = s.GetComponent<GxDeclick>();
                if ((d != null && d.Silent) || !s.isPlaying || Time.unscaledTime > until)
                {
                    s.Stop();
                    s.clip = null;
                    d?.Restore();
                    _stopping.RemoveAt(i);
                }
            }
        }

        bool IsStopping(AudioSource s)
        {
            foreach (var x in _stopping) if (x.src == s) return true;
            return false;
        }

        /// <summary>안 쓰는(재생 중도 줄이는 중도 아닌) 소스, 없으면 새로</summary>
        AudioSource FreeFadeSource(List<AudioSource> list, string label, bool loop)
        {
            foreach (var s in list) if (s != null && !s.isPlaying && !IsStopping(s)) { s.loop = loop; return s; }
            var n = NewFadeSource($"{label} {list.Count}", loop);
            list.Add(n);
            return n;
        }

        /// <summary>
        /// 씬 물체(host)에 딸린 반복 효과음 (튜토리얼 사이렌 · 헬기 등). 소스는 이 영구 오브젝트 쪽에 두고, host 가 없어지면(씬이 바뀜)
        /// 15 ms 줄여 끔 — 예전처럼 host 에 AudioSource 를 달면 씬이 내려가는 순간 소리가 잘려 딸깍 남(#26). 음량은 부르는 쪽이 volume 으로.
        /// </summary>
        public static AudioSource HostLoop(Object host, AudioClip clip)
        {
            if (s_i == null || host == null || clip == null) return null;
            var s = s_i.FreeFadeSource(s_i._loopSrc, "반복음", true);
            s.clip = clip;
            s.time = 0f;
            s_i._hostLoops.Add((host, s));
            return s;
        }

        void TickHostLoops()
        {
            for (int i = _hostLoops.Count - 1; i >= 0; i--)
            {
                var (host, s) = _hostLoops[i];
                if (host != null && s != null && (s.isPlaying || s.clip != null)) continue;
                if (host == null) SoftStop(s);
                _hostLoops.RemoveAt(i);
            }
        }

        static void LoadManifest()
        {
            if (s_have != null) return;
            s_have = new HashSet<string>();
            var ta = Resources.Load<TextAsset>(Dir + "manifest");
            if (ta == null)
            {
                Debug.LogError("[GhostX] 원작 소리가 반입되지 않음 (Resources/GhostXSound/manifest 없음) → 03.Dev/ghostx 에서 python -I tools/ui/import_sounds.py");
                return;
            }
            foreach (var raw in ta.text.Split('\n'))
            {
                var l = raw.Trim();
                if (l.Length > 0) s_have.Add(l);
            }
        }

        /// <summary>원작에 이 이름의 소리가 있는지 (반입 목록 기준)</summary>
        public static bool Has(string name)
        {
            LoadManifest();
            return s_have != null && s_have.Contains(name);
        }

        static AudioClip Clip(string name, bool required)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (s_cache.TryGetValue(name, out var c)) return c;
            if (!Has(name))
            {
                if (required && s_errored.Add(name)) Debug.LogError($"[GhostX] 소리 없음: {name} (원작 Sound 목록에 없음 — 규칙 확인 필요)");
                s_cache[name] = null;
                return null;
            }
            c = Resources.Load<AudioClip>(Dir + name);   // 확장자 없이
            if (c == null && s_errored.Add(name)) Debug.LogError($"[GhostX] 소리 파일을 못 읽음: Resources/{Dir}{name}.mp3 → python -I tools/ui/import_sounds.py");
            s_cache[name] = c;
            return c;
        }

        /// <summary>
        /// 효과음. at 이 없으면 2D(원작 0x548d70), 있으면 원작 3D 0x548dc0 규칙 (중국판 exe 확인, 10-사운드.md §9):
        ///  - 이벤트 장면 중(0x43ec70 = 장면 +0xd74 있음)이면 거리 없이 2D 음량 1.0, 효과음 옵션도 안 곱함 (0x548df8 → 0x54da80 — 0x5490f0 를 안 거침, 사용자 결정 12-01: 원작대로)
        ///  - 아니면 듣는 자리 = 내 캐릭터([0x88f380]) — 없으면 안 냄(0x548e13). 거리 d 가 maxDist 넘으면 안 냄,
        ///    d &gt; 5 ×0.4 · &gt; 4 ×0.6 · &gt; 3 ×0.8 · &gt; 2 ×0.9 (0x548e55~0x548ec8). 내 캐릭터 소리는 d = 0 이라 원작 2D(0x41e470 종류 1)와 같음
        ///  - 끝으로 음량 × 효과음 옵션, 1 넘으면 1 (0x5490f0)
        /// 좌우 위치(pan): 원작은 d &gt; 1 이면 한쪽 끝으로 몰아 냄(0x548ecb~0x548efb) — **사용자 결정(12-01): pan 원작 미적용, 가운데** ("이건 중요해").
        /// required=false 면 원작에 없는 소리를 조용히 건너뜀(원작도 무음)
        /// </summary>
        public static void Play(string name, float vol = 1f, Vector3? at = null, bool required = true, float maxDist = DefaultMaxDist)
        {
            if (s_i == null) return;
            var clip = Clip(name, required);
            if (clip == null) return;
            float v = vol;
            bool sceneFlat = false;
            if (at.HasValue)
            {
                if (SceneMode) { v = 1f; sceneFlat = true; }
                else
                {
                    var me = s_i.Listener();
                    if (me == null) return;
                    float d = Vector3.Distance(me.position, at.Value);
                    if (d > maxDist) return;
                    v *= DistGain(d);
                }
            }
            if (!sceneFlat) v = Mathf.Min(1f, v * SfxVolume);
            if (v <= 0.001f) return;
            s_i.Source().PlayOneShot(clip, Gain(v));
            LogArrivalSound(name, v, at.HasValue);
        }

        // ---- 진단 (12-02 사용자 제보: "맵 도착 순간 「D 들어간다」 안내 소리(띠리릭)가 2~4번 남").
        // 코드 전수 확인 결과 D 안내(KeyPrompt · TownHud.SetExitPrompt · OriginalHud.SetGuide)는 소리를 내지 않음 (KeyPrompt.OnShown 구독자 0 —
        // 처음 만든 7e612b1 부터). 효과음은 전부 이 Play 한 곳을 지나므로, 맵 도착 뒤 몇 초 동안 실제로 난 소리 이름 · 부른 곳을 남겨 원인 소리를 특정한다.
        // 소리 자체 · 음량 · 좌우는 안 건드림 (로그만)
        const float ArrivalLogSec = 6f;
        static float s_arrivedAt = -1000f;
        static int s_arrivalMap;

        static void LogArrivalSound(string name, float v, bool threeD)
        {
            float t = Time.unscaledTime - s_arrivedAt;
            if (t < 0f || t > ArrivalLogSec) return;
            Debug.Log($"[GhostX] 소리 진단: 맵 {s_arrivalMap} 도착 {t:0.00}초 뒤 「{name}」 재생 (음량 {v:0.00}, {(threeD ? "3D" : "2D")}) · 부른 곳 {Caller()}");
        }

        /// <summary>Play 를 부른 코드 (GxAudio 밖 첫 두 단계) — 진단 로그용</summary>
        static string Caller()
        {
            var st = new System.Diagnostics.StackTrace(2, false);
            var parts = new List<string>();
            for (int i = 0; i < st.FrameCount && parts.Count < 2; i++)
            {
                var m = st.GetFrame(i)?.GetMethod();
                if (m == null || m.DeclaringType == typeof(GxAudio)) continue;
                parts.Add($"{m.DeclaringType?.Name}.{m.Name}");
            }
            return parts.Count == 0 ? "알 수 없음" : string.Join(" ← ", parts);
        }

        /// <summary>
        /// 원작 Miles 7.2a 음량 곡선 (#23 2026-12-01, mss32.dll 디스어셈블 확인): AIL_quick_set_volume(음량, pan) → AIL_set_sample_volume_pan →
        /// 0x2112cdd0: 실제 배율 = pow(음량, 1.66667) (상수 0x2115be08), 좌우 = pow(1−pan, 0.3) · pow(pan, 0.3) (0x2115bdf8) — 가운데(pan 0.5)면 둘 다 × 0.812252 (0x2115be00).
        /// 원작 exe 는 모든 곡 · 효과음을 pan 0.5 로 이 함수에 넘김(0x54da80 · 0x54dbe0 · 0x54dc20). Unity AudioSource.volume 은 그대로 배율이라
        /// 예전 리메이크는 같은 값이 원작보다 컸음 (곡 0.45 → 원작 0.214 vs 리메이크 0.45 = +6.4 dB, 효과음 1.0 → 원작 0.812 = +1.8 dB)
        /// </summary>
        public static float Gain(float v) => v <= 0f ? 0f : Mathf.Pow(Mathf.Min(1f, v), 5f / 3f) * 0.812252f;

        /// <summary>원작 0x548dc0 거리 계단 (exe 상수 0x838d28 5 · 0x83c320 0.4 · 0x838a40 4 · 0x83a150 0.6 · 0x838a2c 3 · 0x838a5c 0.8 · 0x838d78 2 · 0x839574 0.9)</summary>
        public static float DistGain(float d) => d > 5f ? 0.4f : d > 4f ? 0.6f : d > 3f ? 0.8f : d > 2f ? 0.9f : 1f;

        /// <summary>원작 0x43ec70 (이벤트 장면 중) 과 같은 뜻: 퀘스트 이벤트 장면 · 장면 잠금(QuestFxRunner.Busy) · 요괴병기 진화 장면 8888</summary>
        public static bool SceneMode => GhostX.Client.Quest.QuestFxRunner.Busy || EvolveScene.Playing;

        Transform _me;
        float _nextMeFind;
        /// <summary>듣는 자리 = 내 캐릭터 (원작 [0x88f380] — 맵 불러올 때 0x586026 이 내 캐릭터 객체로 채움). 로비 · 시작화면처럼 없으면 null</summary>
        Transform Listener()
        {
            if (_me != null) return _me;
            if (Time.unscaledTime < _nextMeFind) return null;
            _nextMeFind = Time.unscaledTime + 0.25f;
            var lp = FindFirstObjectByType<LocalPlayer>();
            _me = lp != null ? lp.transform : null;
            return _me;
        }

        AudioSource Source()
        {
            foreach (var s in _pool) if (!s.isPlaying) return s;
            return _pool[Random.Range(0, _pool.Count)];
        }

        // ------------------------------------------------------------------ BGM

        /// <summary>맵 BGM 규칙 하나 (map_bgm.txt 한 줄)</summary>
        public enum BgmRule { Keep, Stop, Play }

        static Dictionary<int, (BgmRule rule, string name, float vol, string loop)> s_mapBgm;
        static readonly HashSet<int> s_bgmLogged = new HashSet<int>();
        /// <summary>곡 위에 겹치는 반복 효과음 (map_bgm.txt " loop 이름 음량" — 230321~230324 · 230327 의 bgm_11 0.5)</summary>
        static readonly Dictionary<int, (string name, float vol)> s_mapLoop = new Dictionary<int, (string, float)>();
        AudioSource _mapLoop;

        /// <summary>
        /// 맵 → BGM (#20 2026-12-01: 원작 맵 불러오기 0x553290 안 0x5555ae~0x5569a8 를 tools/ui/extract_exe_sounds.py 가 맵마다 따라가 만든 표
        /// Resources/GhostXSoundData/map_bgm.txt). Play = 그 곡 · 곡 볼륨, Stop = 곡 끔(0x548c00("")), Keep = 원작이 BGM 을 안 건드림(지금 곡 그대로 — 26 · 906 · 14 등).
        /// 표에 없는 맵 = Error 한 번 + Keep (표 다시 만들기)
        /// </summary>
        public static (BgmRule rule, string name, float vol) BgmFor(int mapId)
        {
            LoadMapBgm();
            if (s_mapBgm != null && s_mapBgm.TryGetValue(mapId, out var e))
            {
                return (e.rule, e.name, e.vol);
            }
            if (s_bgmLogged.Add(mapId))
                Debug.LogError($"[GhostX] 맵 {mapId} BGM: 원작 맵 → 곡 표(Resources/GhostXSoundData/map_bgm.txt)에 없음 → 지금 곡 그대로 둠. 03.Dev/ghostx 에서 python tools/ui/extract_exe_sounds.py 로 표를 다시 만드세요");
            return (BgmRule.Keep, null, 0f);
        }

        static void LoadMapBgm()
        {
            if (s_mapBgm != null) return;
            var ta = Resources.Load<TextAsset>(DataDir + "map_bgm");
            if (ta == null) { Debug.LogError("[GhostX] 맵 BGM 표 없음 (Resources/GhostXSoundData/map_bgm) → python tools/ui/extract_exe_sounds.py"); s_mapBgm = new Dictionary<int, (BgmRule, string, float, string)>(); return; }
            s_mapBgm = new Dictionary<int, (BgmRule, string, float, string)>();
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            foreach (var raw in ta.text.Split('\n'))
            {
                var l = raw.Trim();
                if (l.Length == 0 || l[0] == '#') continue;
                var p = l.Split(' ');
                if (p.Length < 2 || !int.TryParse(p[0], out var id)) { Debug.LogError($"[GhostX] 맵 BGM 표 줄을 못 읽음: {l}"); continue; }
                int at = 2;
                (BgmRule, string, float, string) e;
                if (p[1] == "keep") e = (BgmRule.Keep, null, 0f, null);
                else if (p[1] == "stop") e = (BgmRule.Stop, null, 0f, null);
                else if (p.Length >= 3 && float.TryParse(p[2], System.Globalization.NumberStyles.Float, inv, out var v)) { e = (BgmRule.Play, p[1], v, null); at = 3; }
                else { Debug.LogError($"[GhostX] 맵 BGM 표 줄을 못 읽음: {l}"); continue; }
                if (p.Length > at + 2 && p[at] == "loop")
                {
                    if (float.TryParse(p[at + 2], System.Globalization.NumberStyles.Float, inv, out var lv)) { e.Item4 = p[at + 1]; s_mapLoop[id] = (p[at + 1], lv); }
                    else Debug.LogError($"[GhostX] 맵 BGM 표 반복음 음량을 못 읽음: {l}");
                }
                s_mapBgm[id] = e;
            }
        }

        /// <summary>
        /// 곡 틀기. 원작 0x548c00 은 같은 곡이어도 지금 스트림을 지우고 새로 처음부터 틂(겹쳐 넘기기 없음) → restart=true.
        /// name 이 비면 곡 끔. restart=false 면 같은 곡일 때 그대로 둠 (시작화면 · 로비)
        /// </summary>
        public static void PlayBgm(string name, float trackVol, bool restart = true)
        {
            if (s_i == null) return;
            if (string.IsNullOrEmpty(name)) name = null;
            if (!restart && name == s_i._bgmName) return;
            var clip = name == null ? null : Clip(name, true);
            s_i._bgmName = name;
            s_i._bgmTrackVol = trackVol;
            // #26: 옛 곡은 바로 Stop 하지 않고 15 ms 줄여 끔(딸깍 방지), 새 곡은 다른 소스에서 바로 처음부터 — 원작처럼 겹쳐 넘기기 없음
            s_i.SoftStop(s_i._bgmA);
            if (clip != null)
            {
                var s = s_i.FreeFadeSource(s_i._bgmSrc, "BGM", true);
                s.clip = clip;
                s.time = 0f;
                s.volume = s_i.BgmSourceVolume();   // 첫 블록부터 맞는 음량
                s.Play();
                s_i._bgmA = s;
            }
            else s_i._bgmA = null;
        }

        /// <summary>원작 0x5490f0: 곡 볼륨 × 배경음 옵션, 1 넘으면 1 → Miles 곡선(Gain). 시작화면 intro 영상 중엔 0</summary>
        float BgmSourceVolume() => Gain(Mathf.Min(1f, _bgmTrackVol * BgmVolume)) * (MovieWithSoundPlaying() ? 0f : 1f);

        MapWalkArea _bgmArea;

        /// <summary>
        /// 맵 반복음 (확인 2026-12-01): 원작 0x553290 은 맨 앞(0x5532c2)에서 앞 맵 정리 0x5530c0 을 부르고, 그게 0x553272 에서 소리 관리자 0x548740 으로
        /// 그때그때 읽은 소리 묶음(+0x10 — soundlist.xml 에 없는 소리, bgm_11 포함)을 비움 → 샘플이 내려지며(AIL_quick_unload) 반복도 멈춤.
        /// 그다음 새 맵 곡 고르기에서 230321~230324 · 230327 이면 0x548d70("bgm_11", 반복 1, 0.5) 로 다시 겹침. 음량은 이름이 bgm_ 이라 배경음 옵션을 곱함(0x5490f0),
        /// 트는 순간 한 번 정함(배경음 설정 0x549160 은 곡 스트림만 바꿈)
        /// </summary>
        void ApplyMapLoop(int mapId)
        {
            SoftStop(_mapLoop);   // #26: 바로 Stop 하면 딸깍 → 15 ms 줄여 끔
            _mapLoop = null;
            if (!s_mapLoop.TryGetValue(mapId, out var lp)) return;
            var clip = Clip(lp.name, true);
            if (clip == null) return;
            _mapLoop = FreeFadeSource(_loopSrc, "맵 반복음", true);
            _mapLoop.clip = clip;
            _mapLoop.time = 0f;
            _mapLoop.volume = Gain(Mathf.Min(1f, lp.vol * BgmVolume));
            _mapLoop.Play();
            Debug.Log($"[GhostX] 맵 {mapId}: 곡 위에 {lp.name} 반복음 ×{lp.vol} (원작 0x5567d6 · 0x556807)");
        }

        /// <summary>
        /// 원작은 맵을 불러올 때(0x553290)만 BGM 을 바꿈 — 이벤트 장면 · 보스 처치 · 결과창은 곡을 안 건드림 (장면 끝 0x557720 은 es5(튜토리얼)만 곡 끔 — TownController.Tutorial).
        /// #20 (2026-12-01) 원인: 예전엔 매 프레임 "지금 맵(MapWalkArea.Current) → 곡"을 다시 골라, 장면 무대 맵(Stage_&lt;맵&gt;)이 붙거나 맵 루트가 잠깐 꺼지면(Current 없음 · 표에 없는 맵)
        /// 곡을 끄고(0.6초 줄여 무음) 장면이 끝나면 처음부터 다시 틀었음. 또 표에 없는 맵(4자리 보스 맵 등 대부분)은 늘 무음이었음.
        /// 지금: 새 맵(새 MapWalkArea)에 들어올 때 한 번만 원작 표대로. 장면 무대 맵(QuestFxStage — 원작 0x553290(906 · 26) 은 keep)과 맵이 잠깐 없는 동안은 지금 곡 유지
        /// </summary>
        void UpdateBgm()
        {
            var area = MapWalkArea.Current;
            if (area != null)
            {
                if (area != _bgmArea && !area.gameObject.scene.name.StartsWith("Stage_", System.StringComparison.Ordinal))
                {
                    _bgmArea = area;
                    s_arrivedAt = Time.unscaledTime; s_arrivalMap = area.MapId;   // 소리 진단 시작 (LogArrivalSound)
                    var (rule, name, vol) = BgmFor(area.MapId);
                    ApplyMapLoop(area.MapId);
                    // 맵 1(로비): 원작 0x555caa 는 0x4d1410 결과에 따라 곡을 안 바꾸는 갈래가 있음(조건 뜻 미확인) → 시작화면 곡이 이미 bgm_1 이면 끊지 않음 (예전 동작 유지)
                    if (rule == BgmRule.Play) PlayBgm(name, vol, restart: area.MapId != 1);
                    else if (rule == BgmRule.Stop) PlayBgm(null, 0f);
                    Debug.Log($"[GhostX] 맵 {area.MapId} BGM: {(rule == BgmRule.Play ? $"{name} ×{vol}" : rule == BgmRule.Stop ? "끔" : "그대로(원작이 안 바꿈)")} (원작 0x553290)");
                }
            }
            else if (SceneManager.GetActiveScene().name == "Boot")
            {
                if (_bgmArea != null) ApplyMapLoop(0);   // 맵을 떠남 → 반복음 정리 (0x5530c0)
                _bgmArea = null;
                PlayBgm("bgm_1", 0.7f, restart: false);   // 시작화면 (exe 0x44e334) · 로비 map_1 과 같은 곡
            }
            // 그 밖(씬 불러오는 중 · 장면 무대 맵 교체로 맵 루트가 잠깐 꺼짐)은 지금 곡 유지

            // 시작화면 '동영상'(intro, 소리 있음) 재생 중에는 BGM 을 끔 (추정: 영상 소리와 겹치지 않게) — BgmSourceVolume 안
            if (_bgmA != null && !IsStopping(_bgmA)) _bgmA.volume = BgmSourceVolume();
        }

        float _nextMovieCheck; bool _movie;
        bool MovieWithSoundPlaying()
        {
            if (Time.unscaledTime < _nextMovieCheck) return _movie;
            _nextMovieCheck = Time.unscaledTime + 0.25f;
            _movie = false;
            foreach (var vp in FindObjectsByType<VideoPlayer>(FindObjectsSortMode.None))
                if (vp.isPlaying && vp.audioOutputMode != VideoAudioOutputMode.None && !string.IsNullOrEmpty(vp.url) && vp.url.Contains("intro")) _movie = true;
            return _movie;
        }

        // ------------------------------------------------------------------ 매 프레임

        void Update()
        {
            UpdateBgm();
            TickStopping();
            TickHostLoops();
            if (Time.unscaledTime < _nextScan) return;
            _nextScan = Time.unscaledTime + 0.5f;
            KeepOneListener(SceneManager.GetActiveScene().name);   // 이슈 #26 — 씬 안에서 카메라(리스너)가 새로 켜진 경우 (씬 로드 때는 sceneLoaded 에서)
            LogLimiter();
            // 캐릭터·몬스터 효과음: 새로 생긴 CharacterView 에 GxAnimSound 를 붙임 (CharacterView 는 고치지 않음)
            foreach (var v in FindObjectsByType<CharacterView>(FindObjectsSortMode.None))
                if (v.GetComponent<GxAnimSound>() == null) v.gameObject.AddComponent<GxAnimSound>();
            // UI 단추 소리: 화면 UI 마다 한 번 훅
            foreach (var doc in FindObjectsByType<UIDocument>(FindObjectsSortMode.None))
            {
                var root = doc.rootVisualElement;
                if (root == null || _hookedRoots.Contains(root)) continue;
                _hookedRoots.Add(root);
                root.RegisterCallback<PointerDownEvent>(e => _downBtn = FindButton(e.target as VisualElement), TrickleDown.TrickleDown);
                root.RegisterCallback<PointerUpEvent>(e =>
                {
                    var b = FindButton(e.target as VisualElement);
                    if (b != null && b == _downBtn) Play(ClickSound(b), 1f);
                    _downBtn = null;
                }, TrickleDown.TrickleDown);
            }
        }

        /// <summary>눌린 요소에서 위로 올라가며 단추를 찾음: Button, 원작 단추(OriginalArt 클래스 gx-btn), 원작 HUD xml 단추(이름에 _BTN_)</summary>
        static VisualElement FindButton(VisualElement e)
        {
            for (int i = 0; e != null && i < 8; i++, e = e.parent)
            {
                if (e is Button) return e;
                if (e.ClassListContains(ClassBtn) || e.ClassListContains(ClassBtnMain)) return e;
                if (!string.IsNullOrEmpty(e.name) && e.name.Contains("_BTN_")) return e;
            }
            return null;
        }

        public const string ClassBtn = "gx-btn", ClassBtnMain = "gx-btn-main";

        /// <summary>원작 exe 0x46cb4c: 시작화면 메뉴 단추(ID 1802~1805)·일부 단추 → ui_btn_03, 나머지 → ui_btn_01</summary>
        static string ClickSound(VisualElement b) => b.ClassListContains(ClassBtnMain) ? "ui_btn_03" : "ui_btn_01";
    }
}
