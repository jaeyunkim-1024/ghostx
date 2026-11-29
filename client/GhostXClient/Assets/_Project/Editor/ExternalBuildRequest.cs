using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace GhostX.EditorTools
{
    /// <summary>
    /// 바탕화면 원클릭 업데이트(tools/dist/local_update.ps1 · 바탕화면 "GhostX 업데이트.bat", ONECLICK 2026-11-29)의 Unity 쪽.
    /// 사용자 흐름: Claude 가 소스를 고치고 push → 사용자가 바탕화면 bat 더블클릭 → Unity 배포 빌드 → make_release → 설치된 런처 · 게임 반영.
    ///
    /// 두 갈래 (빌드 내용은 메뉴 GhostX/Build/Windows 배포 빌드 와 같은 함수 WindowsReleaseBuild.Run — 모델 반입 검사 포함, 창만 없음):
    /// 1) 에디터가 이 프로젝트를 열고 있으면 batchmode 를 못 씀 → 이 스크립트가 EditorApplication.update 로 요청 파일을 감시:
    ///    Logs/ExternalBuild/request.json(스크립트가 씀) → 소스 반영(AssetDatabase.Refresh) → 컴파일 끝 대기(오류면 멈춤) →
    ///    [맵 일괄 조립] → [씬 만들기] → 배포 빌드 → result.json. 진행은 status.json, 살아 있음은 editor_heartbeat.json(2초마다).
    ///    단계는 SessionState 에 두어 컴파일 · 도메인 리로드를 넘어 이어감. 10분 넘은 요청은 실행하지 않고 버림(스크립트가 죽고 남은 파일).
    /// 2) 에디터가 닫혀 있으면 스크립트가 Unity.exe -batchmode -quit -projectPath … -executeMethod GhostX.EditorTools.ExternalBuildRequest.BatchBuild
    ///    -logFile … -gxId &lt;id&gt; [-gxMaps "11 12"] [-gxScenes] → 같은 단계 → result.json · 종료 코드 0/1.
    /// 폴더 Logs/ 는 gitignore (Library 밖). 몰래 대체 없음 — 실패는 result.json 의 한글 이유 + Console Error.
    /// </summary>
    [InitializeOnLoad]
    public static class ExternalBuildRequest
    {
        public const string Version = "1";
        const string KeyId = "GhostX.ExternalBuild.Id";
        const string KeyStage = "GhostX.ExternalBuild.Stage";
        const string KeyTicks = "GhostX.ExternalBuild.StageTicks";
        const string KeyStart = "GhostX.ExternalBuild.StartTicks";
        const string KeyMaps = "GhostX.ExternalBuild.Maps";
        const string KeyScenes = "GhostX.ExternalBuild.Scenes";
        static readonly TimeSpan MaxRequestAge = TimeSpan.FromMinutes(10);

        public static string Dir => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs", "ExternalBuild"));
        static string RequestPath => Path.Combine(Dir, "request.json");
        static string StatusPath => Path.Combine(Dir, "status.json");
        static string ResultPath => Path.Combine(Dir, "result.json");
        static string BeatPath => Path.Combine(Dir, "editor_heartbeat.json");

        [Serializable] sealed class Request { public string id; public string maps; public bool scenes; public string createdUtc; }
        [Serializable] sealed class Status { public string id; public string stage; public string message; public string time; public int pid; public bool batch; }
        [Serializable] sealed class Result { public string id; public bool ok; public string message; public string startedAt; public string finishedAt; public float seconds; public string mode; public string buildDir; }
        [Serializable] sealed class Beat { public string version; public string time; public int pid; public bool compiling; public bool playing; public bool compileFailed; public string pending; }

        static double _nextTick, _nextBeat;
        static int _badReads;

        static ExternalBuildRequest()
        {
            if (Application.isBatchMode) return;   // batchmode 는 BatchBuild 가 직접 처리 (남은 요청 파일을 집어 들지 않게)
            EditorApplication.update += Tick;
        }

        // ------------------------------------------------------------------ 열린 에디터: 요청 파일 감시

        static void Tick()
        {
            var now = EditorApplication.timeSinceStartup;
            if (now < _nextTick) return;
            _nextTick = now + 0.5;
            try
            {
                if (now >= _nextBeat) { _nextBeat = now + 2.0; WriteBeat(); }
                var id = SessionState.GetString(KeyId, "");
                if (id.Length == 0) { TryPickUp(); return; }
                Continue(id);
            }
            catch (Exception e)
            {
                var id = SessionState.GetString(KeyId, "");
                Debug.LogError($"[GhostX] 원클릭 업데이트 빌드: 처리 중 예외 — {e.Message}");
                if (id.Length > 0) Finish(id, false, $"Unity 쪽 예외: {e.GetType().Name}: {e.Message}", "editor");
            }
        }

        static void TryPickUp()
        {
            if (!File.Exists(RequestPath)) return;
            Request r = null;
            try { r = JsonUtility.FromJson<Request>(File.ReadAllText(RequestPath, Encoding.UTF8)); }
            catch (Exception) { /* 아직 쓰는 중일 수 있음 */ }
            if (r == null || string.IsNullOrEmpty(r.id))
            {
                if (++_badReads < 6) return;
                _badReads = 0;
                TryDelete(RequestPath);
                WriteResult(new Result { id = "?", ok = false, message = "요청 파일(request.json)을 읽지 못해 버렸습니다.", mode = "editor", finishedAt = Now() });
                Debug.LogError("[GhostX] 원클릭 업데이트 빌드: 요청 파일을 읽지 못해 버림");
                return;
            }
            _badReads = 0;
            if (DateTime.TryParse(r.createdUtc, null, System.Globalization.DateTimeStyles.RoundtripKind, out var created) &&
                DateTime.UtcNow - created.ToUniversalTime() > MaxRequestAge)
            {
                TryDelete(RequestPath);
                WriteResult(new Result { id = r.id, ok = false, message = $"10분 넘은 요청이라 실행하지 않고 버렸습니다 (만든 때 {r.createdUtc}).", mode = "editor", finishedAt = Now() });
                Debug.LogWarning($"[GhostX] 원클릭 업데이트 빌드: 오래된 요청 {r.id} 버림");
                return;
            }
            SessionState.SetString(KeyId, r.id);
            SessionState.SetString(KeyMaps, r.maps ?? "");
            SessionState.SetBool(KeyScenes, r.scenes);
            SessionState.SetString(KeyStart, DateTime.UtcNow.Ticks.ToString());
            SetStage("refresh");
            TryDelete(RequestPath);
            Debug.Log($"[GhostX] 원클릭 업데이트 빌드 요청 {r.id} 받음 (맵 조립: {(string.IsNullOrWhiteSpace(r.maps) ? "없음" : r.maps)} · 씬 만들기: {(r.scenes ? "함" : "안 함")})");
            WriteStatus(r.id, "요청 받음", "소스 반영을 시작합니다.", false);
        }

        static void Continue(string id)
        {
            var stage = SessionState.GetString(KeyStage, "refresh");
            switch (stage)
            {
                case "refresh":
                    if (EditorApplication.isPlayingOrWillChangePlaymode) { Finish(id, false, "Unity 가 Play 중입니다 — Play 를 끄고 다시 실행하세요.", "editor"); return; }
                    WriteStatus(id, "소스 반영", "AssetDatabase.Refresh — 바뀐 스크립트 · 자료를 가져옵니다.", false);
                    SetStage("compile");
                    AssetDatabase.Refresh();   // 바뀐 .cs 가 있으면 여기서 컴파일 → 도메인 리로드 (SessionState 로 이어감)
                    return;
                case "compile":
                    if (EditorApplication.isCompiling || EditorApplication.isUpdating || StageSeconds() < 2.0)
                    {
                        WriteStatus(id, "컴파일", EditorApplication.isCompiling ? "스크립트 컴파일 중…" : "가져오기 확인 중…", false);
                        return;
                    }
                    if (EditorUtility.scriptCompilationFailed) { Finish(id, false, "스크립트 컴파일 오류가 있어 빌드하지 않습니다 — Unity Console 의 빨간 오류를 확인하세요.", "editor"); return; }
                    SetStage("run");
                    WriteStatus(id, "빌드 준비", "컴파일 오류 없음 — 빌드를 시작합니다 (빌드 중엔 Unity 가 바빠 하트비트가 멈춤).", false);
                    return;
                case "run":
                {
                    // 2026-11-29 메인: 맵 조립 · 씬 만들기 뒤 Unity 가 스크립트를 다시 컴파일하면(도메인 리로드) 바로 빌드하면 "컴파일 중" 으로 실패했음
                    //   → 준비 단계(맵 · 씬)만 하고, Refresh 뒤 컴파일이 끝날 때까지 기다렸다가("prebuild") 빌드("build")
                    SetStage("prepared");   // 준비 중 도메인이 다시 올라와도 맵 조립을 또 돌리지 않게
                    var prepOk = RunSteps(id, SessionState.GetString(KeyMaps, ""), SessionState.GetBool(KeyScenes, false), false, out var prepMsg, build: false);
                    if (!prepOk) { Finish(id, false, prepMsg, "editor"); return; }
                    SetStage("prebuild");
                    WriteStatus(id, "빌드 준비", "맵 · 씬 끝 — 바뀐 자료를 가져오고 컴파일이 끝나기를 기다립니다.", false);
                    AssetDatabase.Refresh();
                    return;
                }
                case "prepared":   // 준비 단계 중 도메인 리로드(맵 · 씬은 이미 저장됨) → 컴파일 대기로 이어감
                case "prebuild":
                    if (EditorApplication.isCompiling || EditorApplication.isUpdating || StageSeconds() < 2.0)
                    {
                        WriteStatus(id, "빌드 준비", EditorApplication.isCompiling ? "스크립트 컴파일 중… (끝나면 빌드)" : "가져오기 확인 중…", false);
                        return;
                    }
                    if (EditorUtility.scriptCompilationFailed) { Finish(id, false, "스크립트 컴파일 오류가 있어 빌드하지 않습니다 — Unity Console 의 빨간 오류를 확인하세요.", "editor"); return; }
                    SetStage("build");
                    return;
                case "build":
                {
                    SetStage("finishing");   // 빌드 중 예외로 도메인이 다시 올라와도 같은 빌드를 또 돌리지 않게
                    var ok = RunSteps(id, "", false, false, out var msg, build: true, prep: false);
                    Finish(id, ok, msg, "editor");
                    return;
                }
                default:
                    Finish(id, false, $"빌드 도중 Unity 가 다시 올라와 결과를 알 수 없습니다 (단계 {stage}). Console 을 확인하고 다시 실행하세요.", "editor");
                    return;
            }
        }

        // ------------------------------------------------------------------ batchmode (에디터가 닫혀 있을 때)

        /// <summary>Unity.exe -batchmode -quit -projectPath … -executeMethod GhostX.EditorTools.ExternalBuildRequest.BatchBuild -gxId &lt;id&gt; [-gxMaps "11 12"] [-gxScenes]</summary>
        public static void BatchBuild()
        {
            var args = Environment.GetCommandLineArgs();
            string Arg(string name)
            {
                int i = Array.FindIndex(args, a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));
                return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
            }
            var id = Arg("-gxId") ?? DateTime.Now.ToString("yyyyMMdd_HHmmss");
            var maps = Arg("-gxMaps") ?? "";
            bool scenes = args.Any(a => string.Equals(a, "-gxScenes", StringComparison.OrdinalIgnoreCase));
            SessionState.SetString(KeyStart, DateTime.UtcNow.Ticks.ToString());
            Debug.Log($"[GhostX] 원클릭 업데이트 빌드 (batchmode) {id} 시작 (맵 조립: {(maps.Length == 0 ? "없음" : maps)} · 씬 만들기: {(scenes ? "함" : "안 함")})");
            bool ok;
            string msg;
            try
            {
                if (EditorUtility.scriptCompilationFailed) { ok = false; msg = "스크립트 컴파일 오류가 있어 빌드하지 않습니다 — 로그 파일의 error CS 줄을 확인하세요."; }
                else ok = RunSteps(id, maps, scenes, true, out msg);
            }
            catch (Exception e)
            {
                ok = false;
                msg = $"Unity 쪽 예외: {e.GetType().Name}: {e.Message}";
                Debug.LogException(e);
            }
            Finish(id, ok, msg, "batch");
            EditorApplication.Exit(ok ? 0 : 1);
        }

        // ------------------------------------------------------------------ 공용 단계

        /// <summary>[맵 일괄 조립] → [씬 만들기] → 배포 빌드. 창은 모두 자동 답(GxDialog 자동 모드), 실패하면 거기서 멈춤.</summary>
        static bool RunSteps(string id, string maps, bool scenes, bool batch, out string message, bool build = true, bool prep = true)
        {
            bool prevSilent = SessionState.GetBool(GxDialog.SilentKey, false);
            SessionState.SetBool(GxDialog.SilentKey, true);
            try
            {
                if (!prep) goto BuildStep;
                if (!batch)
                {
                    var dirty = Enumerable.Range(0, EditorSceneManager.sceneCount).Select(EditorSceneManager.GetSceneAt).Where(s => s.isDirty)
                        .Select(s => string.IsNullOrEmpty(s.path) ? "(이름 없는 씬)" : s.path).ToArray();
                    if (dirty.Length > 0)
                    {
                        message = "Unity 에 저장 안 한 씬 변경이 있습니다 — 저장(Ctrl+S)하거나 되돌린 뒤 다시 실행하세요: " + string.Join(", ", dirty);
                        return false;
                    }
                }

                if (!string.IsNullOrWhiteSpace(maps))
                {
                    WriteStatus(id, "맵 일괄 조립", maps, batch);
                    var ids = MapBatchAssembler.Resolve(maps, out var errs);
                    if (errs.Count > 0) { message = "맵 목록 오류: " + string.Join(" · ", errs); return false; }
                    if (ids.Count == 0) { message = $"맵 목록이 비었습니다: {maps}"; return false; }
                    MapBatchAssembler.Run(ids, false);
                    if (MapBatchAssembler.LastFailed != 0)
                    {
                        message = MapBatchAssembler.LastFailed < 0
                            ? "맵 일괄 조립을 시작하지 못했습니다 (02.Content 폴더를 찾지 못함) — Console 확인."
                            : $"맵 일괄 조립 실패 {MapBatchAssembler.LastFailed}개 — client/GhostXClient/Logs/map_batch_*.txt 의 사유 확인 (빌드 안 함).";
                        return false;
                    }
                }

                if (scenes)
                {
                    WriteStatus(id, "씬 만들기", "Boot · Town · Dungeon · 맵 씬", batch);
                    ClientSceneBuilder.Build();
                    var list = EditorBuildSettings.scenes;
                    if (list.Length == 0 || list[0].path != ClientSceneBuilder.BootPath)
                    {
                        message = "씬 만들기가 끝나지 않았습니다 (Build Settings 첫 씬이 Boot 가 아님) — Console 의 [GhostX] 오류 확인.";
                        return false;
                    }
                }

                if (!build) { message = "준비 끝"; return true; }
                if (batch)
                {
                    // batchmode: 맵 · 씬 뒤 바뀐 자료를 가져오고 컴파일을 동기로 끝낸 뒤 빌드
                    AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                    if (EditorUtility.scriptCompilationFailed) { message = "스크립트 컴파일 오류가 있어 빌드하지 않습니다 — 로그 파일의 error CS 줄을 확인하세요."; return false; }
                }
            BuildStep:
                WriteStatus(id, "배포 빌드", "모델 반입 검사 → Windows 64bit 릴리스 빌드 (몇 분)", batch);
                return WindowsReleaseBuild.Run(false, out message);
            }
            finally
            {
                SessionState.SetBool(GxDialog.SilentKey, prevSilent);
            }
        }

        static void Finish(string id, bool ok, string message, string mode)
        {
            double secs = 0;
            if (long.TryParse(SessionState.GetString(KeyStart, ""), out var t0) && t0 > 0) secs = TimeSpan.FromTicks(DateTime.UtcNow.Ticks - t0).TotalSeconds;
            WriteResult(new Result
            {
                id = id, ok = ok, message = message ?? (ok ? "완료" : "실패(이유 없음)"), mode = mode,
                startedAt = t0 > 0 ? new DateTime(t0, DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") : "",
                finishedAt = Now(), seconds = (float)secs, buildDir = WindowsReleaseBuild.OutDir,
            });
            WriteStatus(id, ok ? "끝 (성공)" : "끝 (실패)", message, mode == "batch");
            foreach (var k in new[] { KeyId, KeyStage, KeyTicks, KeyStart, KeyMaps }) SessionState.EraseString(k);
            SessionState.EraseBool(KeyScenes);
            if (ok) Debug.Log($"[GhostX] 원클릭 업데이트 빌드 {id} 성공 ({secs:0}초): {message}");
            else Debug.LogError($"[GhostX] 원클릭 업데이트 빌드 {id} 실패 ({secs:0}초): {message}");
        }

        // ------------------------------------------------------------------ 파일

        static void SetStage(string s)
        {
            SessionState.SetString(KeyStage, s);
            SessionState.SetString(KeyTicks, DateTime.UtcNow.Ticks.ToString());
        }

        static double StageSeconds() =>
            long.TryParse(SessionState.GetString(KeyTicks, ""), out var t) ? TimeSpan.FromTicks(DateTime.UtcNow.Ticks - t).TotalSeconds : 999;

        static string Now() => DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");

        static void WriteBeat()
        {
            WriteAtomic(BeatPath, JsonUtility.ToJson(new Beat
            {
                version = Version, time = DateTime.UtcNow.ToString("o"), pid = Process.GetCurrentProcess().Id,
                compiling = EditorApplication.isCompiling, playing = EditorApplication.isPlaying,
                compileFailed = EditorUtility.scriptCompilationFailed, pending = SessionState.GetString(KeyId, ""),
            }));
        }

        static void WriteStatus(string id, string stage, string message, bool batch) =>
            WriteAtomic(StatusPath, JsonUtility.ToJson(new Status { id = id, stage = stage, message = message ?? "", time = DateTime.UtcNow.ToString("o"), pid = Process.GetCurrentProcess().Id, batch = batch }, true));

        static void WriteResult(Result r) => WriteAtomic(ResultPath, JsonUtility.ToJson(r, true));

        static void WriteAtomic(string path, string text)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var tmp = path + ".tmp";
                File.WriteAllText(tmp, text, new UTF8Encoding(false));
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
            }
            catch (Exception e)
            {
                // 하트비트 · 진행 파일은 스크립트가 읽는 중일 수 있음 — 결과 파일만 실패를 알림
                if (path == ResultPath) Debug.LogError($"[GhostX] 원클릭 업데이트 빌드: 결과 파일을 쓰지 못함 {path} — {e.Message}");
            }
        }

        static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch (Exception e) { Debug.LogWarning($"[GhostX] 원클릭 업데이트 빌드: 파일을 지우지 못함 {path} — {e.Message}"); }
        }
    }
}
