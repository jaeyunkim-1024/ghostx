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
        // xml 의 "0.50" 은 자리 예시 글). 설정 창(OptionPanel, OPTHELP)이 바꾸고 [확인] 때 OptHelpSettings.Save 가 PlayerPrefs.Save (끄는 중 미리 듣기는 저장 없이)
        const string KeyBgm = "gx.vol.bgm", KeySfx = "gx.vol.sfx";
        public static float BgmVolume
        {
            get => PlayerPrefs.GetFloat(KeyBgm, 1f);
            set => PlayerPrefs.SetFloat(KeyBgm, Mathf.Clamp01(value));
        }
        public static float SfxVolume
        {
            get => PlayerPrefs.GetFloat(KeySfx, 1f);
            set => PlayerPrefs.SetFloat(KeySfx, Mathf.Clamp01(value));
        }

        const string Dir = "GhostXSound/";
        /// <summary>BGM 바꿀 때 겹쳐 넘기는 시간 (원작은 교체 방식 미확인 — 추정)</summary>
        const float BgmFade = 0.6f;
        /// <summary>남의 소리: 카메라에서 이 거리 안은 그대로, 그 밖은 줄어 MaxHear 에서 0 (원작 3D 감쇠 값 미확인 — 추정)</summary>
        const float FullHear = 10f, MaxHear = 30f;

        static GxAudio s_i;
        static HashSet<string> s_have;
        static readonly Dictionary<string, AudioClip> s_cache = new Dictionary<string, AudioClip>();
        static readonly HashSet<string> s_errored = new HashSet<string>();

        AudioSource _bgmA, _bgmB;
        string _bgmName;
        float _bgmTrackVol = 1f, _fadeT = 1f;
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
            _bgmA = NewSource("BGM A", true);
            _bgmB = NewSource("BGM B", true);
            for (int i = 0; i < 24; i++) _pool.Add(NewSource("SFX " + i, false));
            LoadManifest();
        }

        AudioSource NewSource(string n, bool loop)
        {
            var child = new GameObject(n);
            child.transform.SetParent(transform, false);
            var s = child.AddComponent<AudioSource>();
            s.playOnAwake = false;
            s.loop = loop;
            s.spatialBlend = 0f;   // 거리 감쇠는 볼륨으로 직접 (원작 Miles 2D 재생 + 거리 볼륨 — 추정)
            return s;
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

        /// <summary>효과음. at 이 있으면 카메라와의 거리로 줄임. required=false 면 원작에 없는 소리를 조용히 건너뜀(원작도 무음)</summary>
        public static void Play(string name, float vol = 1f, Vector3? at = null, bool required = true)
        {
            if (s_i == null) return;
            var clip = Clip(name, required);
            if (clip == null) return;
            float v = vol * SfxVolume;
            if (at.HasValue)
            {
                var cam = Camera.main;
                if (cam != null)
                {
                    float d = Vector3.Distance(cam.transform.position, at.Value);
                    if (d > MaxHear) return;
                    if (d > FullHear) v *= 1f - (d - FullHear) / (MaxHear - FullHear);
                }
            }
            if (v <= 0.001f) return;
            s_i.Source().PlayOneShot(clip, v);
        }

        AudioSource Source()
        {
            foreach (var s in _pool) if (!s.isPlaying) return s;
            return _pool[Random.Range(0, _pool.Count)];
        }

        // ------------------------------------------------------------------ BGM

        /// <summary>
        /// 맵 → BGM·트랙 볼륨 (중국판 exe 0x5555ae~0x555fd8 확인, 한국판 Sound 에 있는 파일). 지금 게임에 있는 맵만:
        /// 1 로비(캐릭터 선택) bgm_1 0.7 · 120 쇼핑타운 bgm_120 0.45 · 121 기지 bgm_124 0.6 · 128 보석상점 bgm_120 0.45 ·
        /// 129 의류점 bgm_129 0.5 · 10,000,000 넘는 미션 맵(악마의 발톱 10010004 등) bgm_6 0.6
        /// </summary>
        public static (string name, float vol) BgmFor(int mapId)
        {
            if (mapId > 10000000) return ("bgm_6", 0.6f);
            switch (mapId)
            {
                case 1: return ("bgm_1", 0.7f);
                case 11: case 12: case 13: return ("bgm_11", 0.7f);
                case 120: case 128: return ("bgm_120", 0.45f);
                case 121: case 122: case 123: case 124: return ("bgm_124", 0.6f);
                case 127: return ("bgm_127", 0.55f);
                case 129: return ("bgm_129", 0.5f);
            }
            return (null, 0f);
        }

        public static void PlayBgm(string name, float trackVol)
        {
            if (s_i == null || name == s_i._bgmName) return;
            var clip = string.IsNullOrEmpty(name) ? null : Clip(name, true);
            s_i._bgmName = name;
            s_i._bgmTrackVol = trackVol;
            var t = s_i._bgmA; s_i._bgmA = s_i._bgmB; s_i._bgmB = t;   // A = 새 곡, B = 나가는 곡
            s_i._bgmA.Stop();
            if (clip != null) { s_i._bgmA.clip = clip; s_i._bgmA.volume = 0f; s_i._bgmA.Play(); }
            s_i._fadeT = 0f;
        }

        void UpdateBgm()
        {
            string want = null; float vol = 0f;
            var area = MapWalkArea.Current;
            if (area != null) (want, vol) = BgmFor(area.MapId);
            else if (SceneManager.GetActiveScene().name == "Boot") (want, vol) = ("bgm_1", 0.7f);   // 시작화면 (exe 0x44e334) · 로비 map_1 과 같은 곡
            if (want != _bgmName) PlayBgm(want, vol);

            // 시작화면 '동영상'(intro, 소리 있음) 재생 중에는 BGM 을 끔 (추정: 영상 소리와 겹치지 않게)
            float duck = MovieWithSoundPlaying() ? 0f : 1f;
            _fadeT = Mathf.Min(1f, _fadeT + Time.unscaledDeltaTime / BgmFade);
            float master = BgmVolume * duck;
            _bgmA.volume = _bgmTrackVol * master * _fadeT;
            _bgmB.volume = _bgmB.isPlaying ? _bgmB.volume * (1f - _fadeT) : 0f;
            if (_fadeT >= 1f && _bgmB.isPlaying) _bgmB.Stop();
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
            if (Time.unscaledTime < _nextScan) return;
            _nextScan = Time.unscaledTime + 0.5f;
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
