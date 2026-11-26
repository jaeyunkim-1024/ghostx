using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace GhostX.Automation
{
    /// <summary>
    /// Claude 에디터 브리지: 열린 Unity 에디터를 파일로 조작한다 (사용법: 03.Dev/ghostx/tools/unity/README.md).
    ///   프로젝트 루트 Automation/inbox/*.json 명령 → 순서대로 실행 → Automation/outbox/&lt;id&gt;.json 결과, 처리한 명령은 done/ 로.
    ///   로그: Automation/logs/editor.log (에디터·Play 로그 전부), logs/compile.json (마지막 컴파일 오류)
    ///   상태: Automation/heartbeat.json (1초마다), 진행 중 명령: Automation/state.json (도메인 리로드·Play 진입을 넘어 이어감)
    /// 기본 흐름 = apply: (Play 중이면 멈춤) → Refresh → 컴파일 완료 대기 → (오류면 멈추고 보고) → 메뉴들 → Boot 씬 Play — Play 는 켜 둔 채로 끝냄.
    /// 게임 어셈블리를 참조하지 않는다 (게임 코드가 깨져도 이 브리지는 따로 컴파일됨). 자동 시나리오는 리플렉션으로 GhostX.AutoPlay 를 부른다.
    /// </summary>
    [InitializeOnLoad]
    public static class ClaudeBridge
    {
        public const string Version = "1";
        const string BootScene = "Assets/_Project/Scenes/Boot.unity";
        const string StartSceneKey = "GhostX.ClaudeBridge.SetStartScene";
        /// <summary>켜져 있으면 GhostX 메뉴(GxDialog)가 확인 창을 띄우지 않고 '진행' 으로 답함 (브리지가 메뉴를 돌리는 동안만)</summary>
        const string SilentKey = "GhostX.Automation.Silent";

        static readonly string Root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Automation"));
        static string InboxDir => Path.Combine(Root, "inbox");
        static string OutboxDir => Path.Combine(Root, "outbox");
        static string DoneDir => Path.Combine(Root, "done");
        static string ShotsDir => Path.Combine(Root, "outbox", "shots");
        static string LogDir => Path.Combine(Root, "logs");
        static string LogPath => Path.Combine(LogDir, "editor.log");
        static string CompilePath => Path.Combine(LogDir, "compile.json");
        static string StatePath => Path.Combine(Root, "state.json");
        static string BeatPath => Path.Combine(Root, "heartbeat.json");
        static string ConfigPath => Path.Combine(Root, "config.json");

        [Serializable] class Cmd { public string id; public string cmd; public string arg; public string arg2; public float num; public int w; public int h; }

        [Serializable]
        class Pending
        {
            public Cmd c;
            public int phase;
            public long startTicks, phaseTicks, deadlineTicks;
            public List<string> menus = new List<string>();
            public int menuIndex;
            public string note = "";
        }

        [Serializable] class CompileErr { public string file; public int line; public string message; }

        [Serializable]
        class CompileReport
        {
            public string time;
            public bool failed;
            public int errorCount, warningCount;
            public List<CompileErr> errors = new List<CompileErr>();
        }

        [Serializable]
        class Result
        {
            public string id, cmd, status, message;
            public float seconds;
            public string data = "";
            public string shot = "";
            public List<CompileErr> errors = new List<CompileErr>();
        }

        [Serializable]
        class Beat
        {
            public string version, time, scene, pending;
            public bool playing, compiling, updating, compileFailed;
            public int frame;
            public float playTime;
        }

        static Pending _p;
        static double _nextTick, _nextBeat;
        static readonly object LogLock = new object();
        static readonly List<CompileErr> s_errs = new List<CompileErr>();
        static int s_warns;

        static ClaudeBridge()
        {
            try
            {
                foreach (var d in new[] { InboxDir, OutboxDir, DoneDir, ShotsDir, LogDir }) Directory.CreateDirectory(d);
            }
            catch (Exception e) { Debug.LogWarning("[ClaudeBridge] 폴더를 만들 수 없음: " + e.Message); return; }

            Application.logMessageReceivedThreaded += OnLog;
            CompilationPipeline.compilationStarted += _ => { lock (s_errs) { s_errs.Clear(); s_warns = 0; } };
            CompilationPipeline.assemblyCompilationFinished += OnAssemblyCompiled;
            CompilationPipeline.compilationFinished += _ => WriteCompileReport();
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            EditorApplication.update += Tick;
            _p = LoadState();
            SessionState.SetBool(SilentKey, _p != null && (_p.c.cmd == "menu" || _p.c.cmd == "apply"));
        }

        // ------------------------------------------------------------------ 로그 · 컴파일

        static void OnLog(string msg, string stack, LogType type)
        {
            try
            {
                var first = string.IsNullOrEmpty(stack) ? "" : stack.Split('\n').FirstOrDefault(l => l.Trim().Length > 0)?.Trim() ?? "";
                var kind = type == LogType.Exception || type == LogType.Error || type == LogType.Assert ? "Error" : type == LogType.Warning ? "Warning" : "Log";
                var line = $"[{DateTime.Now:HH:mm:ss.fff}] [{kind}] {msg.Replace("\r", "").Replace("\n", " ⏎ ")}"
                           + (kind == "Error" && first.Length > 0 ? $"  @ {first}" : "") + "\n";
                lock (LogLock)
                {
                    var fi = new FileInfo(LogPath);
                    if (fi.Exists && fi.Length > 10 * 1024 * 1024)
                    {
                        var old = LogPath + ".1";
                        if (File.Exists(old)) File.Delete(old);
                        File.Move(LogPath, old);
                    }
                    File.AppendAllText(LogPath, line, Encoding.UTF8);
                }
            }
            catch { /* 로그 쓰기 실패는 무시 (재귀 방지) */ }
        }

        static void Mark(string text) => OnLog($"=== {text} ===", null, LogType.Log);

        static void OnAssemblyCompiled(string asm, CompilerMessage[] msgs)
        {
            lock (s_errs)
            {
                foreach (var m in msgs)
                {
                    if (m.type == CompilerMessageType.Error) s_errs.Add(new CompileErr { file = m.file, line = m.line, message = m.message });
                    else s_warns++;
                }
            }
        }

        static void WriteCompileReport()
        {
            var r = new CompileReport { time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") };
            lock (s_errs) { r.errors.AddRange(s_errs); r.errorCount = s_errs.Count; r.warningCount = s_warns; }
            r.failed = r.errorCount > 0;
            WriteAtomic(CompilePath, JsonUtility.ToJson(r, true));
        }

        static CompileReport ReadCompileReport()
        {
            try { if (File.Exists(CompilePath)) return JsonUtility.FromJson<CompileReport>(File.ReadAllText(CompilePath)); }
            catch { }
            return new CompileReport();
        }

        static bool CompileFailed => EditorUtility.scriptCompilationFailed;
        static bool Busy => EditorApplication.isCompiling || EditorApplication.isUpdating;

        static void OnPlayModeChanged(PlayModeStateChange s)
        {
            Mark("PlayMode " + s);
            // 브리지가 시작 씬을 Boot 로 바꿔 뒀으면, Play 가 끝난 뒤 원래대로 (사용자가 다른 씬에서 Play 할 때 영향 없게)
            if (s == PlayModeStateChange.EnteredEditMode && SessionState.GetBool(StartSceneKey, false))
            {
                EditorSceneManager.playModeStartScene = null;
                SessionState.SetBool(StartSceneKey, false);
            }
            if (s == PlayModeStateChange.EnteredPlayMode) Application.runInBackground = true;
        }

        // ------------------------------------------------------------------ 루프

        static void Tick()
        {
            var now = EditorApplication.timeSinceStartup;
            if (now < _nextTick) return;
            _nextTick = now + 0.25;
            if (now >= _nextBeat) { _nextBeat = now + 1.0; WriteBeat(); }
            try
            {
                if (_p != null) { Continue(); return; }
                var next = NextInbox();
                if (next != null) Begin(next);
            }
            catch (Exception e)
            {
                if (_p != null) Finish("error", "브리지 예외: " + e.Message);
                else Debug.LogWarning("[Unity 명령 장치] 명령 처리 중 오류: " + e.Message);
            }
        }

        static Cmd NextInbox()
        {
            var files = Directory.GetFiles(InboxDir, "*.json").OrderBy(f => f, StringComparer.Ordinal).ToArray();
            foreach (var f in files)
            {
                Cmd c = null;
                string err = null;
                try { c = JsonUtility.FromJson<Cmd>(File.ReadAllText(f, Encoding.UTF8)); }
                catch (Exception e) { err = e.Message; }
                var dest = Path.Combine(DoneDir, Path.GetFileName(f));
                try { if (File.Exists(dest)) File.Delete(dest); File.Move(f, dest); }
                catch (IOException) { continue; }   // 아직 쓰는 중
                if (c == null || string.IsNullOrEmpty(c.cmd))
                {
                    var id = Path.GetFileNameWithoutExtension(f);
                    WriteResult(new Result { id = id, cmd = "?", status = "error", message = "명령 JSON 을 읽을 수 없음: " + (err ?? "cmd 없음") });
                    continue;
                }
                if (string.IsNullOrEmpty(c.id)) c.id = Path.GetFileNameWithoutExtension(f);
                return c;
            }
            return null;
        }

        static float DefaultTimeout(Cmd c)
        {
            switch (c.cmd)
            {
                case "apply": return 1200f;
                case "menu": return 900f;
                case "refresh": return 600f;
                case "play": return 180f;
                case "stop": return 60f;
                case "screenshot": return 20f;
                case "runTest": return c.num > 0 ? c.num : 300f;
                case "wait": return c.num + 10f;
                default: return 30f;
            }
        }

        static void Begin(Cmd c)
        {
            var now = DateTime.UtcNow.Ticks;
            _p = new Pending
            {
                c = c, phase = 0, startTicks = now, phaseTicks = now,
                deadlineTicks = now + TimeSpan.FromSeconds(DefaultTimeout(c)).Ticks,
            };
            if (c.cmd == "apply" && !string.IsNullOrEmpty(c.arg))
                _p.menus = c.arg.Split(new[] { ';', '|' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
            Mark($"cmd {c.id} {c.cmd} {c.arg} start");
            SessionState.SetBool(SilentKey, c.cmd == "menu" || c.cmd == "apply");
            SaveState();
            Continue();
        }

        static float Elapsed => (float)TimeSpan.FromTicks(DateTime.UtcNow.Ticks - _p.startTicks).TotalSeconds;
        static float PhaseElapsed => (float)TimeSpan.FromTicks(DateTime.UtcNow.Ticks - _p.phaseTicks).TotalSeconds;

        static void Phase(int n, string note = null)
        {
            _p.phase = n;
            _p.phaseTicks = DateTime.UtcNow.Ticks;
            if (note != null) _p.note = note;
            SaveState();
        }

        static void Continue()
        {
            if (DateTime.UtcNow.Ticks > _p.deadlineTicks) { Finish("error", $"시간 초과 (단계 {_p.phase}, {_p.note})"); return; }
            var c = _p.c;
            switch (c.cmd)
            {
                case "status": Finish("ok", "상태", StatusJson()); return;
                case "log": Finish("ok", "로그", ReadLog(c.arg == "errors", c.num > 0 ? (int)c.num : 200, null)); return;
                case "clearLog":
                    lock (LogLock) { if (File.Exists(LogPath)) File.WriteAllText(LogPath, ""); }
                    Finish("ok", "로그를 비웠습니다"); return;
                case "wait": if (Elapsed >= c.num) Finish("ok", $"{c.num}초 기다림"); return;
                case "refresh": DoRefresh(); return;
                case "menu": DoMenu(); return;
                case "openScene": DoOpenScene(); return;
                case "play": DoPlay(); return;
                case "stop": DoStop(); return;
                case "screenshot": DoScreenshot(); return;
                case "runTest": DoRunTest(); return;
                case "apply": DoApply(); return;
                default: Finish("error", $"모르는 명령 '{c.cmd}' (status·log·clearLog·wait·refresh·menu·openScene·play·stop·screenshot·runTest·apply)"); return;
            }
        }

        // ------------------------------------------------------------------ 명령

        static bool CompileErrorFinish()
        {
            if (!CompileFailed) return false;
            var r = ReadCompileReport();
            var msg = $"컴파일 오류 {r.errorCount}개 — Play 하지 않음";
            Finish("error", msg, string.Join("\n", r.errors.Take(40).Select(e => $"{e.file}:{e.line}: {e.message}")), r.errors);
            return true;
        }

        static void DoRefresh()
        {
            if (_p.phase == 0) { AssetDatabase.Refresh(); Phase(1, "컴파일 대기"); return; }
            if (Busy || PhaseElapsed < 1.5f) return;
            if (CompileErrorFinish()) return;
            Finish("ok", "Refresh·컴파일 완료 (오류 없음)");
        }

        static void DoMenu()
        {
            if (_p.phase == 0)
            {
                if (Busy) return;
                if (!EditorApplication.ExecuteMenuItem(_p.c.arg)) { Finish("error", $"메뉴를 찾을 수 없음: {_p.c.arg}"); return; }
                Phase(1, "메뉴 실행 후 대기");
                return;
            }
            if (Busy || PhaseElapsed < 0.5f) return;
            Finish("ok", $"메뉴 실행: {_p.c.arg}", ReadLog(true, 50, $"cmd {_p.c.id} "));
        }

        static void DoOpenScene()
        {
            var path = string.IsNullOrEmpty(_p.c.arg) ? BootScene : _p.c.arg;
            if (EditorApplication.isPlaying) { Finish("error", "Play 중에는 씬을 열 수 없음 (stop 먼저)"); return; }
            bool dirty = Enumerable.Range(0, EditorSceneManager.sceneCount).Any(i => EditorSceneManager.GetSceneAt(i).isDirty);
            if (dirty)
            {
                if (_p.c.arg2 == "save") EditorSceneManager.SaveOpenScenes();
                else if (_p.c.arg2 != "discard") { Finish("error", "저장하지 않은 씬 변경이 있음 — arg2 에 save 또는 discard"); return; }
            }
            EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            Finish("ok", "씬 열기: " + path);
        }

        /// <summary>Play 시작 (기본 Boot 씬부터 — 열린 씬은 그대로, Play 가 끝나면 시작 씬 설정을 되돌림)</summary>
        static bool StartPlay(string sceneArg)
        {
            if (sceneArg != "current")
            {
                var path = string.IsNullOrEmpty(sceneArg) ? BootScene : sceneArg;
                var asset = AssetDatabase.LoadAssetAtPath<SceneAsset>(path);
                if (asset == null) { Finish("error", "씬이 없음: " + path + " (메뉴 GhostX/Client/씬 만들기)"); return false; }
                EditorSceneManager.playModeStartScene = asset;
                SessionState.SetBool(StartSceneKey, true);
            }
            EditorApplication.isPlaying = true;
            return true;
        }

        static void DoPlay()
        {
            switch (_p.phase)
            {
                case 0:
                    if (Busy) return;
                    if (EditorApplication.isPlaying) { Finish("ok", "이미 Play 중"); return; }
                    if (CompileErrorFinish()) return;
                    if (!StartPlay(_p.c.arg)) return;
                    Phase(1, "Play 진입 대기");
                    return;
                case 1:
                    if (!EditorApplication.isPlaying || EditorApplication.isCompiling) return;
                    Phase(2, "Play 안정 대기");
                    return;
                default:
                    if (PhaseElapsed < (_p.c.num > 0 ? _p.c.num : 3f)) return;
                    Finish("ok", "Play 중", ReadLog(true, 50, $"cmd {_p.c.id} "));
                    return;
            }
        }

        static void DoStop()
        {
            if (_p.phase == 0)
            {
                if (!EditorApplication.isPlaying) { Finish("ok", "Play 중이 아님"); return; }
                EditorApplication.isPlaying = false;
                Phase(1, "Play 종료 대기");
                return;
            }
            if (EditorApplication.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode) return;
            Finish("ok", "Play 멈춤");
        }

        static void DoScreenshot()
        {
            var path = Path.Combine(ShotsDir, _p.c.id + ".png");
            if (_p.phase == 0)
            {
                if (File.Exists(path)) File.Delete(path);
                if (EditorApplication.isPlaying)
                {
                    ScreenCapture.CaptureScreenshot(path, Mathf.Max(1, (int)_p.c.num));
                    UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
                    Phase(1, "캡처 대기");
                    return;
                }
                var err = RenderCameraTo(path, _p.c.w > 0 ? _p.c.w : 1280, _p.c.h > 0 ? _p.c.h : 720);
                if (err != null) Finish("error", err);
                else Finish("ok", "편집 모드 카메라 캡처", "", null, path);
                return;
            }
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
            if (!File.Exists(path) || new FileInfo(path).Length == 0) return;
            if (PhaseElapsed < 0.3f) return;   // 다 써질 때까지 조금
            if (IsAllBlack(path))
            {
                // Game 뷰가 그려지지 않으면(에디터가 뒤에 있을 때 등) 검은 화면이 저장됨 → 메인 카메라를 직접 그려 하나 더 (UI 는 빠짐)
                var cam = Path.Combine(ShotsDir, _p.c.id + "_cam.png");
                var err = RenderCameraTo(cam, _p.c.w > 0 ? _p.c.w : 1280, _p.c.h > 0 ? _p.c.h : 720);
                Finish("ok", "Game 화면이 검음 (게임 화면이 실제로 검거나, Unity 가 뒤에 있어 Game 뷰가 안 그려짐) — 카메라 직접 캡처를 함께 남김 (UI 없음)",
                    err ?? "", null, err == null ? cam : path);
                return;
            }
            Finish("ok", "Game 화면 캡처", "", null, path);
        }

        static bool IsAllBlack(string path)
        {
            try
            {
                var t = new Texture2D(2, 2);
                if (!t.LoadImage(File.ReadAllBytes(path))) return false;
                var px = t.GetPixels32();
                UnityEngine.Object.DestroyImmediate(t);
                int step = Math.Max(1, px.Length / 4000);
                for (int i = 0; i < px.Length; i += step)
                    if (px[i].r > 8 || px[i].g > 8 || px[i].b > 8) return false;
                return true;
            }
            catch { return false; }
        }

        static string RenderCameraTo(string path, int w, int h)
        {
            var cam = Camera.main;
            if (cam == null && SceneView.lastActiveSceneView != null) cam = SceneView.lastActiveSceneView.camera;
            if (cam == null) return "캡처할 카메라가 없음";
            var rt = RenderTexture.GetTemporary(w, h, 24);
            var prev = cam.targetTexture;
            var prevActive = RenderTexture.active;
            try
            {
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                tex.Apply();
                File.WriteAllBytes(path, tex.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(tex);
                return null;
            }
            catch (Exception e) { return "카메라 캡처 실패: " + e.Message; }
            finally
            {
                cam.targetTexture = prev;
                RenderTexture.active = prevActive;
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        static Type DriverType => AppDomain.CurrentDomain.GetAssemblies()
            .Select(a => a.GetType("GhostX.AutoPlay.AutoPlayDriver", false)).FirstOrDefault(t => t != null);

        static void DoRunTest()
        {
            var t = DriverType;
            if (t == null) { Finish("error", "GhostX.AutoPlay 어셈블리가 없음 (컴파일 오류 확인)"); return; }
            if (_p.phase == 0)
            {
                if (!EditorApplication.isPlaying) { Finish("error", "Play 중이 아님 (apply 또는 play 먼저)"); return; }
                var start = t.GetMethod("Start", BindingFlags.Public | BindingFlags.Static);
                var args = new object[] { string.IsNullOrEmpty(_p.c.arg) ? "all" : _p.c.arg, _p.c.id, ShotsDir, ConfigPath, null };
                bool ok = (bool)start.Invoke(null, args);
                if (!ok) { Finish("error", "시나리오 시작 실패: " + args[4]); return; }
                Phase(1, "시나리오 진행");
                return;
            }
            if (!EditorApplication.isPlaying) { Finish("error", "시나리오 도중 Play 가 멈춤"); return; }
            var json = t.GetMethod("TryGetResult", BindingFlags.Public | BindingFlags.Static).Invoke(null, new object[] { _p.c.id }) as string;
            if (json == null) return;
            bool good = json.Contains("\"status\": \"ok\"") || json.Contains("\"status\":\"ok\"");
            Finish(good ? "ok" : "error", good ? "시나리오 통과" : "시나리오 실패", json + "\n--- 로그 오류 ---\n" + ReadLog(true, 40, $"cmd {_p.c.id} "));
        }

        /// <summary>
        /// 기본 흐름: (Play 중이면 멈춤) → Refresh → 컴파일 완료 대기 (오류면 멈추고 오류 목록 보고, Play 안 함) → 메뉴들(arg, ';' 로 구분) → Boot 씬 Play.
        /// Play 는 켜 둔 채로 끝낸다 (사용자가 이어서 플레이). arg2 = noplay 면 Play 안 함. num = Play 뒤 기다릴 초 (기본 4).
        /// </summary>
        static void DoApply()
        {
            switch (_p.phase)
            {
                case 0:
                    if (EditorApplication.isPlaying) { EditorApplication.isPlaying = false; Phase(1, "기존 Play 멈추는 중"); }
                    else Phase(2);
                    return;
                case 1:
                    if (EditorApplication.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode) return;
                    Phase(2);
                    return;
                case 2:
                    AssetDatabase.Refresh();
                    Phase(3, "Refresh·컴파일 대기");
                    return;
                case 3:
                    if (Busy || PhaseElapsed < 1.5f) return;
                    if (CompileErrorFinish()) return;
                    _p.menuIndex = 0;
                    Phase(4);
                    return;
                case 4:
                    if (Busy) return;
                    if (_p.menuIndex >= _p.menus.Count) { Phase(6); return; }
                    var m = _p.menus[_p.menuIndex];
                    Mark($"apply menu {m}");
                    if (!EditorApplication.ExecuteMenuItem(m)) { Finish("error", $"메뉴를 찾을 수 없음: {m}"); return; }
                    _p.menuIndex++;
                    Phase(5, "메뉴 뒤 대기: " + m);
                    return;
                case 5:
                    if (Busy || PhaseElapsed < 0.5f) return;
                    if (CompileErrorFinish()) return;
                    Phase(4);
                    return;
                case 6:
                    if (_p.c.arg2 == "noplay") { Finish("ok", "적용 완료 (Play 안 함)", ReadLog(true, 60, $"cmd {_p.c.id} ")); return; }
                    if (Busy) return;
                    if (CompileErrorFinish()) return;
                    if (!StartPlay(null)) return;
                    Phase(7, "Play 진입 대기");
                    return;
                case 7:
                    if (!EditorApplication.isPlaying || EditorApplication.isCompiling) return;
                    Phase(8, "Play 안정 대기");
                    return;
                default:
                    if (PhaseElapsed < (_p.c.num > 0 ? _p.c.num : 4f)) return;
                    var errs = ReadLog(true, 60, $"cmd {_p.c.id} ");
                    Finish("ok", "적용 완료 · Boot 씬 Play 중 (켜 둠)" + (errs.Length > 0 ? " — 로그에 오류 있음" : ""), errs);
                    return;
            }
        }

        // ------------------------------------------------------------------ 결과·상태

        static void Finish(string status, string message, string data = "", List<CompileErr> errors = null, string shot = "")
        {
            var c = _p?.c;
            var r = new Result
            {
                id = c?.id ?? "?", cmd = c?.cmd ?? "?", status = status, message = message,
                seconds = _p != null ? Elapsed : 0f, data = data ?? "", shot = shot ?? "",
            };
            if (errors != null) r.errors.AddRange(errors);
            Mark($"cmd {r.id} {r.cmd} → {status}: {message}");
            _p = null;
            SessionState.SetBool(SilentKey, false);
            try { if (File.Exists(StatePath)) File.Delete(StatePath); } catch { }
            WriteResult(r);
        }

        static void WriteResult(Result r) => WriteAtomic(Path.Combine(OutboxDir, r.id + ".json"), JsonUtility.ToJson(r, true));

        static string StatusJson()
        {
            var cr = ReadCompileReport();
            var sb = new StringBuilder();
            sb.Append("{");
            sb.Append($"\"bridge\":\"{Version}\",\"unity\":\"{Application.unityVersion}\",");
            sb.Append($"\"playing\":{(EditorApplication.isPlaying ? "true" : "false")},\"paused\":{(EditorApplication.isPaused ? "true" : "false")},");
            sb.Append($"\"compiling\":{(EditorApplication.isCompiling ? "true" : "false")},\"updating\":{(EditorApplication.isUpdating ? "true" : "false")},");
            sb.Append($"\"compileFailed\":{(CompileFailed ? "true" : "false")},\"lastCompile\":\"{cr.time}\",\"lastCompileErrors\":{cr.errorCount},");
            sb.Append($"\"scene\":\"{Esc(EditorSceneManager.GetActiveScene().path)}\"");
            sb.Append("}");
            return sb.ToString();
        }

        static string Esc(string s) => (s ?? "").Replace("\\", "/").Replace("\"", "'");

        /// <summary>editor.log 끝에서 lines 줄. marker 가 있으면 그 줄 이후만. errorsOnly 면 [Error] 줄만</summary>
        static string ReadLog(bool errorsOnly, int lines, string marker)
        {
            string[] all;
            lock (LogLock)
            {
                if (!File.Exists(LogPath)) return "";
                using (var fs = new FileStream(LogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var sr = new StreamReader(fs, Encoding.UTF8))
                    all = sr.ReadToEnd().Split('\n');
            }
            int from = 0;
            if (marker != null)
                for (int i = all.Length - 1; i >= 0; i--)
                    if (all[i].Contains(marker) && all[i].Contains(" start ===")) { from = i + 1; break; }
            var sel = all.Skip(from).Where(l => l.Length > 0 && (!errorsOnly || l.Contains("[Error]"))).ToList();
            return string.Join("\n", sel.Skip(Math.Max(0, sel.Count - lines)));
        }

        static void WriteBeat()
        {
            var b = new Beat
            {
                version = Version, time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                scene = EditorSceneManager.GetActiveScene().path, pending = _p != null ? $"{_p.c.id} {_p.c.cmd} 단계 {_p.phase} {_p.note}" : "",
                playing = EditorApplication.isPlaying, compiling = EditorApplication.isCompiling,
                updating = EditorApplication.isUpdating, compileFailed = CompileFailed,
                frame = Time.frameCount, playTime = EditorApplication.isPlaying ? Time.time : 0f,
            };
            WriteAtomic(BeatPath, JsonUtility.ToJson(b, true));
        }

        static void SaveState() { if (_p != null) WriteAtomic(StatePath, JsonUtility.ToJson(_p, true)); }

        static Pending LoadState()
        {
            try
            {
                if (!File.Exists(StatePath)) return null;
                var p = JsonUtility.FromJson<Pending>(File.ReadAllText(StatePath));
                return p != null && p.c != null && !string.IsNullOrEmpty(p.c.cmd) ? p : null;
            }
            catch { return null; }
        }

        static void WriteAtomic(string path, string text)
        {
            try
            {
                var tmp = path + ".tmp";
                File.WriteAllText(tmp, text, new UTF8Encoding(false));
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
            }
            catch (Exception e) { Debug.LogWarning("[ClaudeBridge] 파일 쓰기 실패 " + path + ": " + e.Message); }
        }
    }
}
