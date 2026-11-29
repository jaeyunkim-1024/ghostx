using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GhostX.Client
{
    /// <summary>
    /// 창모드 ↔ 전체 화면 (QA 3-2 #23 · #24, ONECLICK 2026-11-29).
    /// - Alt+Enter = 지금 화면이 창 모드면 전체 화면, 아니면 창 모드로 바꾸고 설정 창 "화면 최대화" 값(OptHelpSettings.Full, PlayerPrefs gx.opt.full)으로 저장 → 다음 실행 유지.
    ///   Unity 기본 Alt+Enter 전환(Player 설정 Allow Fullscreen Switch)은 끔 — 기본 전환은 저장도 안 되고 창 크기가 모니터만 해짐 (배포 빌드가 끔, WindowsReleaseBuild).
    /// - 런처 [창모드로 실행] 은 Unity 실행 인자(-screen-fullscreen 0 -screen-width W -screen-height H)로 줌 → 그 실행은 인자 우선:
    ///   시작 때 저장된 화면 모드를 덮어 적용하지 않음(LaunchArgsOverride). 인게임에서 Alt+Enter · 설정 [확인] 으로 바꾸면 그때부터는 그 값.
    ///   인자가 없는 실행은 저장된 값(한 번도 안 바꿨으면 기본 전체 화면) — Unity 가 스스로 기억하는 지난 실행의 창 모드(런처 창모드 실행 뒤)가 남지 않게 OptHelpSettings.Boot 가 맞춤.
    /// - 창 크기: 설정 창에서 고른 해상도가 화면에 들어가면 그것, 아니면 1600×900(런처 기본과 같음 — 원작 숫자 없음, 24~32인치 1920×1080~2560×1440 화면에서 창 테두리까지 들어가는 크기)부터 들어가는 것.
    /// </summary>
    public sealed class GxDisplayMode : MonoBehaviour
    {
        public const int DefaultWindowWidth = 1600, DefaultWindowHeight = 900;
        static readonly Vector2Int[] WindowCandidates = { new Vector2Int(1600, 900), new Vector2Int(1366, 768), new Vector2Int(1280, 720), new Vector2Int(1024, 768), new Vector2Int(800, 600) };
        static readonly string[] OverrideArgs = { "-screen-fullscreen", "-window-mode", "-screen-width", "-screen-height", "-popupwindow" };

        static GxDisplayMode _instance;
        static bool? _override;

        /// <summary>이번 실행에 화면 모드 · 크기 실행 인자가 있었나 (런처 [창모드로 실행]) — 있으면 시작 때 저장값을 덮어 적용하지 않음</summary>
        public static bool LaunchArgsOverride
        {
            get
            {
                if (_override == null)
                {
                    bool found = false;
                    foreach (var a in Environment.GetCommandLineArgs())
                        foreach (var o in OverrideArgs)
                            if (string.Equals(a, o, StringComparison.OrdinalIgnoreCase)) found = true;
                    _override = found && !Application.isEditor;
                }
                return _override.Value;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Init()
        {
            _override = null;
            if (LaunchArgsOverride)
                Debug.Log($"[GhostX] 화면: 런처 실행 인자 우선 ({DisplayArgs()}) — 저장된 화면 모드는 이번 실행에 적용 안 함");
            if (_instance != null) return;
            var go = new GameObject("GhostX DisplayMode");
            DontDestroyOnLoad(go);
            _instance = go.AddComponent<GxDisplayMode>();
        }

        /// <summary>화면 관련 실행 인자만 (로그용 — 런처 토큰 등 다른 인자는 남기지 않음)</summary>
        static string DisplayArgs()
        {
            var a = Environment.GetCommandLineArgs();
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < a.Length; i++)
            {
                if (Array.FindIndex(OverrideArgs, o => string.Equals(o, a[i], StringComparison.OrdinalIgnoreCase)) < 0) continue;
                sb.Append(sb.Length > 0 ? " " : "").Append(a[i]);
                if (i + 1 < a.Length && !a[i + 1].StartsWith("-", StringComparison.Ordinal)) sb.Append(' ').Append(a[++i]);
            }
            return sb.ToString();
        }

        void Update()
        {
            var kb = Keyboard.current;
            if (kb == null) return;
            bool enter = kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame;
            if (!enter || !(kb.leftAltKey.isPressed || kb.rightAltKey.isPressed)) return;
            bool toFull = Application.isEditor ? !UI.Hud.OptHelpSettings.Current.Full : Screen.fullScreenMode == FullScreenMode.Windowed;
            UI.Hud.OptHelpSettings.SetFullscreen(toFull, "Alt+Enter");
            if (Application.isEditor) Debug.Log("[GhostX] (에디터 Game 창은 화면 모드가 바뀌지 않음 — 값만 저장, 빌드에서 확인)");
        }

        void OnDestroy()
        {
            if (_instance == this) _instance = null;
        }

        // ------------------------------------------------------------------ 크기

        /// <summary>창이 놓일 모니터 해상도</summary>
        public static Vector2Int DisplaySize()
        {
            try
            {
                var d = Screen.mainWindowDisplayInfo;
                if (d.width > 0 && d.height > 0) return new Vector2Int(d.width, d.height);
            }
            catch (Exception) { /* 일부 환경에서 지원 안 함 → 아래 */ }
            var r = Screen.currentResolution;
            return new Vector2Int(Mathf.Max(800, r.width), Mathf.Max(600, r.height));
        }

        static bool FitsWindowed(Vector2Int s, Vector2Int display) =>
            s.x >= 800 && s.y >= 600 && s.x <= display.x - 16 && s.y <= display.y - 80;   // 창 테두리 · 제목줄 · 작업 표시줄 여유

        /// <summary>창 모드 크기: 고른 해상도가 들어가면 그것, 아니면 1600×900 부터 들어가는 것</summary>
        public static Vector2Int WindowedSize(int resW, int resH)
        {
            var display = DisplaySize();
            var chosen = new Vector2Int(resW, resH);
            if (resW > 0 && resH > 0 && FitsWindowed(chosen, display)) return chosen;
            foreach (var c in WindowCandidates)
                if (FitsWindowed(c, display)) return c;
            return WindowCandidates[WindowCandidates.Length - 1];
        }

        /// <summary>전체 화면 크기: 고른 해상도, 없으면 모니터 해상도</summary>
        public static Vector2Int FullscreenSize(int resW, int resH) =>
            resW > 0 && resH > 0 ? new Vector2Int(resW, resH) : DisplaySize();
    }
}
