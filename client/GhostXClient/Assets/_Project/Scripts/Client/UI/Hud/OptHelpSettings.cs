using System.Collections.Generic;
using System.Globalization;
using GhostX.Client.Audio;
using GhostX.Rendering;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// 원작 설정 창(option.xml) 값 — 원작 Config.ini [CONFIG] 대신 PlayerPrefs (23-원작_UI_창.md §7, 근거 중국판 hmzy.exe 0x49cd55~0x49cf43 읽기 ·
    /// 0x56a812 기본값 쓰기 · 0x49c940 [확인] 적용). 원작 기본값 = exe 기본값(Full 1 · Stretch 1 · Tag 0 · Silhouette 1 · Resolution 1 · Shadow 2 ·
    /// Texture 1 · Sight 30 · Music 1.0 · Sound 1.0 · Anti 0, AS-IS Config.ini 와 같음).
    /// 그래픽 항목은 사용자 룩뎁 프로필(RenderProfileApplier)을 기준으로 두고 거기서 낮추기만 함 (사용자 규칙: 그래픽 = 룩뎁).
    /// - 화면 품질(안티엘리어싱): 0 = 룩뎁 그대로("화면 품질 매우높음") · 1 = MSAA · 후처리 AA 끔("화면 품질 보통") — 한국판 문구 목록은 exe 보호로 못 찾음(추정 2단)
    /// - 그림자 2 자세하게 = 룩뎁 그대로 · 1 단순하게 = 딱딱한 그림자 · 0 표시안함 = 그림자 끔 (s_00442~444)
    /// - 시야거리 15·20·25·30·100 (s_00445~449): 카메라 먼 거리 = 장면 원래 값 × 값/30 (30 = 원작 기본 = 그대로, 추정 비율)
    /// - 텍스쳐 품질: 끄면 텍스처 절반 해상도 (원작 = DXT1/DXT3 압축 선택)
    /// - 실루엣 표현 = 원작 silhouetteshader(윤곽선) 켜고 끄기 (exe 0x49cab2 → 0x887589, GX_Toon 윤곽선 패스)
    /// - 대상 정보바 표시 = 머리 위 이름표(Lv · 이름 · HP 막대) 전체 켜고 끄기 (exe 0x49cbca → 이름표 관리자 +0x1d0 → 그리기 0x6d3a90 첫 조건)
    /// - 화면 최대화 · 해상도: [확인] 때 Screen.SetResolution (원작도 [확인] 때 적용). 화면 최대화 = 전체 화면(체크) ↔ 창 모드(빈 칸) —
    ///   QA 3-2 #24: Alt+Enter 로도 바꿈(SetFullscreen · GxDisplayMode, 저장), 런처 [창모드로 실행] 인자가 있는 실행은 인자 우선
    /// - 카메라 모드: 원작 옵션에 없는 리메이크 줄 (사용자 지시 — 원작 ` 키 모드 전환과 같은 규칙. ` 키 자체는 #42 로 없앰 → 모드는 이 줄에서만)
    /// - 수직동기: 리메이크 줄 (QA-51 메인 결정 2026-11-30) — 기본 켬(vSyncCount 1), 끄면 화면 주사율 상한 (ApplyFrameRate)
    /// </summary>
    public static class OptHelpSettings
    {
        const string P = "gx.opt.";

        public static readonly int[] SightValues = { 15, 20, 25, 30, 100 };
        public static readonly string[] SightText = { "거리표현최소", "거리표현낮음", "거리표현보통", "거리표현높음", "거리표현최상" };   // s_00445~449
        /// <summary>그림자 값 2 · 1 · 0 순서 (원작 콤보 순환 순서 = 문구 번호 순)</summary>
        public static readonly int[] ShadowValues = { 2, 1, 0 };
        public static readonly string[] ShadowText = { "그림자 자세하게", "그림자 단순하게", "그림자 표시안함" };   // s_00442~444
        public static readonly string[] QualityText = { "화면 품질 매우높음", "화면 품질 보통" };   // 첫 줄 = 한국판 xml 예시 글, 둘째 = 추정
        public static readonly string[] CameraText = { "카메라 기본 시점", "카메라 내려다보기", "카메라 가까이" };   // 리메이크 줄 (원작 모드 0 · 1 · 2)

        /// <summary>한 벌의 설정 값 (창은 사본을 고치다 [확인] 때 저장)</summary>
        public sealed class Values
        {
            public int Quality;          // 0 매우높음(룩뎁) · 1 보통
            public int Shadow = 2;       // 2 · 1 · 0
            public int Sight = 30;       // 15 · 20 · 25 · 30 · 100
            public bool Full = true;
            public int ResW, ResH;       // 0 = 지금 화면 그대로
            public bool Texture = true;
            public bool Silhouette = true;
            public float Music = 1f, Sound = 1f;
            public bool Tag = true;      // 원작 기본 0(꺼짐) — 리메이크는 켬 (결정 필요, HANDOFF)
            public int Camera;           // 원작 카메라 모드 0 · 1 · 2
            public bool VSync = true;    // QA-51 수직동기 (리메이크 줄 — 원작 해상도 최적화 칸 자리). 끄면 화면 주사율 상한

            public Values Clone() => (Values)MemberwiseClone();
        }

        static Values s_cur;
        static bool s_hooked;
        static readonly Dictionary<int, float> s_baseFar = new Dictionary<int, float>();
        static bool s_cameraApplied;

        /// <summary>저장된 값 (처음 부를 때 PlayerPrefs 에서 읽음)</summary>
        public static Values Current { get { if (s_cur == null) s_cur = Load(); return s_cur; } }

        /// <summary>원작 [기본값] (exe 0x56a812 기본값. 해상도 = 지금 화면, 대상 정보바 = 켬 — 위 설명)</summary>
        public static Values Defaults() => new Values
        {
            Quality = 0, Shadow = 2, Sight = 30, Full = true, ResW = 0, ResH = 0, Texture = true, Silhouette = true,
            Music = 1f, Sound = 1f, Tag = true, Camera = 0, VSync = true,
        };

        static Values Load()
        {
            var d = Defaults();
            return new Values
            {
                Quality = Mathf.Clamp(PlayerPrefs.GetInt(P + "quality", d.Quality), 0, QualityText.Length - 1),
                Shadow = Mathf.Clamp(PlayerPrefs.GetInt(P + "shadow", d.Shadow), 0, 2),
                Sight = System.Array.IndexOf(SightValues, PlayerPrefs.GetInt(P + "sight", d.Sight)) >= 0 ? PlayerPrefs.GetInt(P + "sight", d.Sight) : d.Sight,
                Full = PlayerPrefs.GetInt(P + "full", d.Full ? 1 : 0) != 0,
                ResW = PlayerPrefs.GetInt(P + "resw", 0),
                ResH = PlayerPrefs.GetInt(P + "resh", 0),
                Texture = PlayerPrefs.GetInt(P + "texture", 1) != 0,
                Silhouette = PlayerPrefs.GetInt(P + "silhouette", 1) != 0,
                Music = GxAudio.BgmVolume,
                Sound = GxAudio.SfxVolume,
                Tag = PlayerPrefs.GetInt(P + "tag", 1) != 0,
                Camera = Mathf.Clamp(PlayerPrefs.GetInt(P + "camera", 0), 0, 2),
                VSync = PlayerPrefs.GetInt(P + "vsync", 1) != 0,
            };
        }

        /// <summary>[확인]: 저장 + 적용 (원작 0x49c940 = Config.ini 쓰기 + 해상도 · 텍스처 · 볼륨 적용)</summary>
        public static void Save(Values v)
        {
            s_cur = v.Clone();
            PlayerPrefs.SetInt(P + "quality", v.Quality);
            PlayerPrefs.SetInt(P + "shadow", v.Shadow);
            PlayerPrefs.SetInt(P + "sight", v.Sight);
            PlayerPrefs.SetInt(P + "full", v.Full ? 1 : 0);
            PlayerPrefs.SetInt(P + "resw", v.ResW);
            PlayerPrefs.SetInt(P + "resh", v.ResH);
            PlayerPrefs.SetInt(P + "texture", v.Texture ? 1 : 0);
            PlayerPrefs.SetInt(P + "silhouette", v.Silhouette ? 1 : 0);
            PlayerPrefs.SetInt(P + "tag", v.Tag ? 1 : 0);
            PlayerPrefs.SetInt(P + "camera", v.Camera);
            PlayerPrefs.SetInt(P + "vsync", v.VSync ? 1 : 0);
            PlayerPrefs.SetInt(P + "saved", 1);
            GxAudio.BgmVolume = v.Music;
            GxAudio.SfxVolume = v.Sound;
            GxAudio.SaveVolumes();   // 미리 듣기(Preview)는 지금 값만 — 저장은 [확인] 때만 (#23 점검)
            PlayerPrefs.Save();
            Preview(v);
            ApplyScreen(v);
            Debug.Log($"[GhostX] 설정 저장: 화면 품질 {QualityText[v.Quality]} · {ShadowText[System.Array.IndexOf(ShadowValues, v.Shadow)]} · 시야 {v.Sight} · " +
                      $"화면 최대화 {(v.Full ? "켬" : "끔")} · 해상도 {ResText(v)} · 텍스쳐 품질 {(v.Texture ? "켬" : "끔")} · 실루엣 {(v.Silhouette ? "켬" : "끔")} · " +
                      $"배경음 {v.Music.ToString("0.00", CultureInfo.InvariantCulture)} · 효과음 {v.Sound.ToString("0.00", CultureInfo.InvariantCulture)} · 대상 정보바 {(v.Tag ? "켬" : "끔")} · {CameraText[v.Camera]} · 수직동기 {(v.VSync ? "켬" : $"끔(상한 {RefreshHz()}fps)")}");
        }

        /// <summary>창에서 값을 바꾸는 즉시 반영 (해상도 · 화면 최대화 빼고). [취소]면 저장값으로 다시 부름</summary>
        public static void Preview(Values v)
        {
            Hook();
            GxAudio.BgmVolume = v.Music;
            GxAudio.SfxVolume = v.Sound;
            GhostX.Client.Town.TownHud.OptTagsShown = v.Tag;
            QualitySettings.globalTextureMipmapLimit = v.Texture ? 0 : 1;
            // 같은 모드면 FollowCamera 가 바로 무시 — 늘 요청해야 시작화면(카메라 없는 씬)에서 [취소] 때 남은 요청도 되돌림 (피드백 #25)
            GhostX.Client.Town.FollowCamera.RequestOriginalMode(v.Camera);
            ApplyFrameRate(v);
            ApplyGraphics(v);
        }

        /// <summary>
        /// QA-51 프레임 제한 (메인 결정 2026-11-30): 기본 = 수직동기 켬(vSyncCount 1 · targetFrameRate −1 — 예전엔 vSync 0 · 상한 없음이라 프레임 시간이
        /// 들쭉날쭉해 달릴 때 끊김 체감). 끄면 화면 주사율을 상한으로. 창 포커스를 잃은 동안은 GxBackgroundRun 이 30fps 로 낮추고, 돌아오면 이걸 다시 부름
        /// </summary>
        public static void ApplyFrameRate(Values v)
        {
            if (GhostX.Client.GxBackgroundRun.Limited) return;   // 백그라운드 제한 중 — 포커스가 돌아오면 GxBackgroundRun 이 다시 부름
            QualitySettings.vSyncCount = v.VSync ? 1 : 0;
            Application.targetFrameRate = v.VSync ? -1 : RefreshHz();
        }

        /// <summary>지금 화면 주사율 (Hz, 못 읽으면 60)</summary>
        public static int RefreshHz()
        {
            double hz = Screen.currentResolution.refreshRateRatio.value;
            return hz >= 30 && hz <= 1000 ? Mathf.RoundToInt((float)hz) : 60;
        }

        public static string ResText(Values v)
        {
            int w = v.ResW > 0 ? v.ResW : Screen.width, h = v.ResH > 0 ? v.ResH : Screen.height;
            return $"{w} x {h}";   // 원작 xml 예시 글 "1024 x 768" 형식
        }

        /// <summary>고를 수 있는 해상도 (원작 4종 800×600 · 1024×768 · 1280×1024 · 1680×1050 → 이 모니터의 해상도 목록, 800×600 이상)</summary>
        public static List<Vector2Int> Resolutions()
        {
            var list = new List<Vector2Int>();
            foreach (var r in Screen.resolutions)
            {
                var v = new Vector2Int(r.width, r.height);
                if (v.x >= 800 && v.y >= 600 && !list.Contains(v)) list.Add(v);
            }
            var now = new Vector2Int(Screen.width, Screen.height);
            if (!list.Contains(now)) list.Add(now);
            list.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
            return list;
        }

        // ------------------------------------------------------------------ 적용

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            s_cur = null;
            s_baseFar.Clear();
            s_cameraApplied = false;
            var v = Current;
            Hook();
            GhostX.Client.Town.TownHud.OptTagsShown = v.Tag;
            QualitySettings.globalTextureMipmapLimit = v.Texture ? 0 : 1;
            // 화면 모드 (QA 3-2 #23 · #24): 런처 [창모드로 실행] 인자가 있으면 그 실행은 인자 우선 — 저장값을 덮지 않음.
            // 인자가 없으면 저장값(한 번도 안 바꿨으면 기본 전체 화면) — Unity 가 지난 실행(런처 창모드)의 창 모드를 기억해 와도 저장값으로 맞춤
            if (GhostX.Client.GxDisplayMode.LaunchArgsOverride) { }
            else if (PlayerPrefs.GetInt(P + "saved", 0) != 0) ApplyScreen(v);
            else if (!Application.isEditor && (Screen.fullScreenMode == FullScreenMode.Windowed) == v.Full) ApplyScreen(v);   // 한 번도 안 바꿨고 모드가 같으면 빌드 기본 화면 그대로
            ApplyFrameRate(v);   // QA-51 기본 수직동기
            ApplyGraphics(v);
        }

        /// <summary>저장된 카메라 모드는 게임을 켠 뒤 처음 마을에 들어갈 때 한 번 (원작 모드는 프로그램 동안 유지 — 맵이 바뀌어도 그대로)</summary>
        public static void ApplyCameraOnce()
        {
            if (s_cameraApplied) return;
            s_cameraApplied = true;
            var m = Current.Camera;
            if (m != 0 && GhostX.Client.Town.FollowCamera.OriginalMode != m) GhostX.Client.Town.FollowCamera.RequestOriginalMode(m);
        }

        /// <summary>
        /// 설정 창이 보여 줄 지금 카메라 모드. 마을에 한 번도 안 들어갔으면(시작화면 — 피드백 #25) 저장값, 아니면 FollowCamera 모드(남은 요청 포함)
        /// </summary>
        public static int LiveCamera => s_cameraApplied ? GhostX.Client.Town.FollowCamera.PendingOrCurrentMode : Current.Camera;

        static void Hook()
        {
            if (s_hooked) return;
            s_hooked = true;
            RenderProfileApplier.Applied += _ => ApplyGraphics(Current);   // 룩뎁 프로필을 다시 적용하면 설정 값으로 다시 낮춤
            SceneManager.sceneLoaded += (_, __) => ApplyGraphics(Current);
#if UNITY_EDITOR
            Application.quitting += () => QualitySettings.globalTextureMipmapLimit = 0;   // 에디터 품질 설정에 남지 않게
#endif
        }

        /// <summary>
        /// 창모드 ↔ 전체 화면만 바꿔 저장 + 적용 (QA 3-2 #24 — Alt+Enter, GxDisplayMode). 설정 창 "화면 최대화" 와 같은 값(gx.opt.full).
        /// 설정 창이 열려 있으면 ScreenModeChanged 로 창의 값도 맞춤 (안 맞추면 [확인] 때 옛 값으로 되돌아감).
        /// </summary>
        public static void SetFullscreen(bool full, string by)
        {
            var v = Current;
            v.Full = full;
            PlayerPrefs.SetInt(P + "full", full ? 1 : 0);
            PlayerPrefs.SetInt(P + "saved", 1);
            PlayerPrefs.Save();
            ApplyScreen(v);
            ScreenModeChanged?.Invoke(full);
            Debug.Log($"[GhostX] {by}: {(full ? "전체 화면" : "창 모드")} 로 바꿈 (저장 — 다음 실행 유지)");
        }

        /// <summary>Alt+Enter 로 화면 모드가 바뀜 (true = 전체 화면)</summary>
        public static event System.Action<bool> ScreenModeChanged;

        /// <summary>
        /// 화면 적용. 전체 화면 = 고른 해상도(없으면 모니터 해상도), 창 모드 = 고른 해상도가 화면에 들어가면 그것 · 아니면 1600×900 부터 들어가는 크기
        /// (QA 24 — 예전엔 해상도 0 이면 지금 화면 크기 그대로라 전체 화면 → 창 모드 때 모니터만 한 창이 됐음)
        /// </summary>
        static void ApplyScreen(Values v)
        {
            var s = v.Full ? GhostX.Client.GxDisplayMode.FullscreenSize(v.ResW, v.ResH) : GhostX.Client.GxDisplayMode.WindowedSize(v.ResW, v.ResH);
            int w = s.x, h = s.y;
            var mode = v.Full ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed;
            if (Screen.width == w && Screen.height == h && Screen.fullScreenMode == mode) return;
            Screen.SetResolution(w, h, mode);
            Debug.Log($"[GhostX] 설정: 화면 {w} x {h} · {(v.Full ? "전체 화면" : "창 모드")}");
        }

        /// <summary>룩뎁 프로필 사본을 설정 값만큼 낮춰 그림자 · 윤곽선 · 안티엘리어싱 · 먼 거리에 적용</summary>
        static void ApplyGraphics(Values v)
        {
            var cam = Camera.main;
            if (cam != null)
            {
                int id = cam.GetInstanceID();
                if (!s_baseFar.TryGetValue(id, out var baseFar)) { baseFar = cam.farClipPlane; s_baseFar[id] = baseFar; }
                cam.farClipPlane = Mathf.Max(cam.nearClipPlane + 1f, baseFar * v.Sight / 30f);
            }
            var inst = RenderProfileApplier.Instance;
            if (inst == null || inst.Current == null) return;   // 룩뎁 적용기가 없는 씬(로비 등) — 프로필이 적용되면 Applied 로 다시 옴
            var d = inst.Current.Clone();
            if (v.Shadow == 1) d.lighting.softShadows = false;
            if (v.Shadow == 0) d.lighting.shadows = false;
            if (!v.Silhouette) d.outline.enabled = false;
            if (v.Quality == 1) { d.quality.msaa = 1; d.quality.postAA = PostAAChoice.None; }
            inst.ResolveSceneRefs();
            RenderProfileApplier.ApplyShaderGlobals(d, inst);
            RenderProfileApplier.ApplyLight(d, inst.mainLight);
            if (inst.applyCamera && Application.isPlaying)
            {
                var target = inst.targetCamera != null ? inst.targetCamera : cam;
                RenderProfileApplier.ApplyCamera(d, target, setFov: false);
                GhostX.Client.Town.TownController.ReapplyMapBackground(target);   // 맵 안이면 원작 bgcolor 유지 (이슈 #20 ② — ApplyCamera 가 룩뎁 바탕으로 덮음)
            }
        }
    }
}
