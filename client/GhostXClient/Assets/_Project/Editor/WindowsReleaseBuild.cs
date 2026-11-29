using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace GhostX.EditorTools
{
    /// <summary>
    /// GhostX/Build/Windows 배포 빌드 (3-1 내부테스트, LAUNCH 2026-11-29).
    /// 릴리스(개발 빌드 아님) Windows 64bit 를 client/GhostXClient/Build/Windows/GhostX.exe 로 만든다 (Build/ 는 gitignore).
    /// - 씬 = Build Settings 의 켜진 씬 (GhostX/Client/씬 만들기 결과, 첫 씬 Boot)
    /// - StreamingAssets/data = 리포 data/*.csv 와 맞춘 뒤 빌드, 빌드 결과에 들어갔는지 확인
    /// - 원작 시작화면 영상(StreamingAssets/GhostXVideo) 확인 — 게임 시작화면이 씀
    /// - 빌드 폴더에 build_info.json(protocol = GxVersion.Protocol) → tools/dist/make_release.ps1 이 game_manifest.json 으로 씀
    /// 개발 계정 Automation/config.json 은 프로젝트 폴더(Assets 밖)라 빌드에 안 들어가고, 릴리스 빌드는 LaunchAuth 가 읽지도 않는다(런처 토큰만).
    /// 실패하면 Console Error + 창, 결과 폴더는 쓰지 않은 것으로 본다.
    /// </summary>
    public static class WindowsReleaseBuild
    {
        public const string ExeName = "GhostX.exe";
        static readonly string ProjectDir = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        public static string OutDir => Path.Combine(ProjectDir, "Build", "Windows");
        static string RepoDataDir => Path.GetFullPath(Path.Combine(ProjectDir, "..", "..", "data"));
        static readonly string[] RequiredVideos = { "logo.mp4", "GX2_rating.mp4", "lobby.mp4", "ghostx_gstar.mp4", "intro.mp4" };

        [MenuItem("GhostX/Build/Windows 배포 빌드", priority = 1)]
        public static void Build()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Fail("플레이 모드를 끄고 다시 실행하세요."); return; }
            if (EditorApplication.isCompiling) { Fail("스크립트 컴파일이 끝난 뒤 다시 실행하세요."); return; }
            if (!GxDialog.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            // ---- 씬 ----
            var scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
            if (scenes.Length == 0) { Fail("Build Settings 에 켜진 씬이 없습니다. 먼저 'GhostX/Client/씬 만들기' 를 실행하세요."); return; }
            if (scenes[0] != ClientSceneBuilder.BootPath) { Fail($"첫 씬이 Boot 가 아닙니다 ({scenes[0]}). 'GhostX/Client/씬 만들기' 를 다시 실행하세요."); return; }
            var missingScenes = scenes.Where(p => !File.Exists(Path.Combine(ProjectDir, p))).ToArray();
            if (missingScenes.Length > 0) { Fail("Build Settings 의 씬 파일이 없습니다:\n" + string.Join("\n", missingScenes)); return; }

            // ---- StreamingAssets ----
            if (!SyncData(out var dataCount, out var err)) { Fail(err); return; }
            RenderProfileExporter.EnsureStreamingCopy();
            var videoDir = Path.Combine(Application.streamingAssetsPath, "GhostXVideo");
            var missingVideos = RequiredVideos.Where(v => !File.Exists(Path.Combine(videoDir, v))).ToArray();
            if (missingVideos.Length > 0)
            {
                Fail($"원작 시작화면 영상이 없습니다: {string.Join(", ", missingVideos)}\n(python tools/ui/import_title_assets.py 로 반입 후 다시)");
                return;
            }
            AssetDatabase.Refresh();

            if (!GxDialog.DisplayDialog("GhostX Windows 배포 빌드",
                    $"릴리스 Windows 64bit 빌드를 만듭니다.\n씬 {scenes.Length}개 · data {dataCount}개\n출력: {OutDir}\n\n(기존 출력 폴더는 지우고 새로 만듭니다. 몇 분 걸릴 수 있음)",
                    "빌드", "취소"))
                return;

            // ---- 출력 폴더 비우기 (고정 경로 Build/Windows 만) ----
            try
            {
                if (Directory.Exists(OutDir)) Directory.Delete(OutDir, true);
                Directory.CreateDirectory(OutDir);
            }
            catch (Exception e)
            {
                Fail($"출력 폴더를 비우지 못했습니다 (게임이 실행 중인지 확인): {OutDir}\n{e.Message}");
                return;
            }

            var opts = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = Path.Combine(OutDir, ExeName),
                target = BuildTarget.StandaloneWindows64,
                targetGroup = BuildTargetGroup.Standalone,
                options = BuildOptions.None,   // 개발 빌드 아님 (Debug.isDebugBuild = false → 개발 계정 로그인 꺼짐)
            };
            Debug.Log($"[GhostX] Windows 배포 빌드 시작: 씬 {scenes.Length}개 → {opts.locationPathName}");
            var report = BuildPipeline.BuildPlayer(opts);
            var sum = report.summary;
            if (sum.result != BuildResult.Succeeded)
            {
                Fail($"빌드 실패: {ResultText(sum.result)} (오류 {sum.totalErrors}개). Console 의 빌드 오류를 확인하세요.");
                return;
            }

            // ---- 결과 확인 ----
            var dataOut = Path.Combine(OutDir, "GhostX_Data", "StreamingAssets");
            var outCsv = Directory.Exists(Path.Combine(dataOut, "data")) ? Directory.GetFiles(Path.Combine(dataOut, "data"), "*.csv").Length : 0;
            if (!File.Exists(Path.Combine(OutDir, ExeName))) { Fail($"빌드는 성공으로 나왔지만 {ExeName} 이 없습니다: {OutDir}"); return; }
            if (outCsv < dataCount) { Fail($"빌드 결과의 StreamingAssets/data 가 모자랍니다 ({outCsv}/{dataCount}): {dataOut}"); return; }
            if (!File.Exists(Path.Combine(dataOut, "GhostXVideo", "lobby.mp4"))) { Fail($"빌드 결과에 원작 시작화면 영상이 없습니다: {dataOut}\\GhostXVideo"); return; }
            if (Directory.Exists(Path.Combine(OutDir, "Automation"))) { Fail("빌드 폴더에 Automation(개발 계정) 폴더가 있습니다 — 배포 금지. 지우고 다시 빌드하세요."); return; }

            var info = new BuildInfo
            {
                protocol = GhostX.Shared.GxVersion.Protocol,
                builtAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                unity = Application.unityVersion,
                scenes = scenes.Length,
                dataFiles = outCsv,
                sizeMB = (long)(sum.totalSize / (1024 * 1024)),
            };
            File.WriteAllText(Path.Combine(OutDir, "build_info.json"), JsonUtility.ToJson(info, true));

            var msg = $"Windows 배포 빌드 완료 ({sum.totalTime.TotalMinutes:0.0}분)\n{Path.Combine(OutDir, ExeName)}\n프로토콜 {info.protocol} · 씬 {info.scenes}개 · data {info.dataFiles}개\n\n" +
                      "다음: PowerShell 에서 tools/dist/make_release.ps1 → build/dist/GhostXLauncher.exe + 게임 zip 조각 + game_manifest.json";
            Debug.Log("[GhostX] " + msg.Replace("\n", " "));
            GxDialog.DisplayDialog("GhostX Windows 배포 빌드", msg, "확인");
            EditorUtility.RevealInFinder(Path.Combine(OutDir, ExeName));
        }

        [Serializable]
        sealed class BuildInfo
        {
            public int protocol;
            public string builtAt;
            public string unity;
            public int scenes;
            public int dataFiles;
            public long sizeMB;
        }

        /// <summary>리포 data/*.csv → StreamingAssets/data (GhostX.Shared 빌드가 하는 복사와 같음). 다르거나 없는 것만 복사.</summary>
        static bool SyncData(out int count, out string error)
        {
            count = 0; error = null;
            if (!Directory.Exists(RepoDataDir)) { error = $"리포 data 폴더가 없습니다: {RepoDataDir}"; return false; }
            var src = Directory.GetFiles(RepoDataDir, "*.csv");
            if (src.Length == 0) { error = $"리포 data 폴더에 csv 가 없습니다: {RepoDataDir}"; return false; }
            var dstDir = Path.Combine(Application.streamingAssetsPath, "data");
            Directory.CreateDirectory(dstDir);
            int copied = 0;
            try
            {
                foreach (var f in src)
                {
                    var d = Path.Combine(dstDir, Path.GetFileName(f));
                    if (!File.Exists(d) || !File.ReadAllBytes(d).AsSpan().SequenceEqual(File.ReadAllBytes(f)))
                    {
                        File.Copy(f, d, true);
                        copied++;
                    }
                }
            }
            catch (Exception e)
            {
                error = $"StreamingAssets/data 복사 실패: {e.Message}";
                return false;
            }
            count = src.Length;
            if (copied > 0) Debug.Log($"[GhostX] StreamingAssets/data 갱신: {copied}개 (리포 data/ 와 맞춤)");
            return true;
        }

        static string ResultText(BuildResult r) => r switch
        {
            BuildResult.Failed => "실패",
            BuildResult.Cancelled => "취소됨",
            BuildResult.Unknown => "알 수 없음",
            _ => r.ToString(),
        };

        static void Fail(string message)
        {
            Debug.LogError("[GhostX] Windows 배포 빌드: " + message.Replace("\n", " "));
            GxDialog.DisplayDialog("GhostX Windows 배포 빌드", message, "확인");
        }
    }
}
