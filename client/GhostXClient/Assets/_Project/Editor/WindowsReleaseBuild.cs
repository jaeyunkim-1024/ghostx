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
    /// - 원작 모델 · 이펙트 반입 검사 (QA 18, ModelImportGate): 몹 · NPC · 요괴병기 모델 · 스킬 이펙트 중 빠진 것 자동 반입, 그래도 빠지면(허용 목록 밖) 멈춤 + 필드 씬이 카탈로그를 가리키는지
    /// - 실행 아이콘 = 원작 고스트X 클라이언트 아이콘(Art/OriginalUI/AppIcon, tools/dist/gen_icon.py) 을 PlayerSettings 에 넣음 (QA 3-1 #1)
    /// - 빌드 폴더에 build_info.json(protocol = GxVersion.Protocol) → tools/dist/make_release.ps1 이 game_manifest.json 으로 씀
    /// 개발 계정 Automation/config.json 은 프로젝트 폴더(Assets 밖)라 빌드에 안 들어가고, 릴리스 빌드는 LaunchAuth 가 읽지도 않는다(런처 토큰만).
    /// 실패하면 Console Error + 창, 결과 폴더는 쓰지 않은 것으로 본다.
    /// 창 없는 모드 Run(interactive: false) = 바탕화면 원클릭 업데이트(ExternalBuildRequest — 열린 에디터의 요청 파일 · batchmode)가 부름:
    /// 같은 검사 · 같은 빌드, 확인 창 · 완료 창 · 탐색기 열기만 없음, 결과는 반환 문자열 + Console.
    /// </summary>
    public static class WindowsReleaseBuild
    {
        public const string ExeName = "GhostX.exe";
        static readonly string ProjectDir = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        public static string OutDir => Path.Combine(ProjectDir, "Build", "Windows");
        static string RepoDataDir => Path.GetFullPath(Path.Combine(ProjectDir, "..", "..", "data"));
        static readonly string[] RequiredVideos = { "logo.mp4", "GX2_rating.mp4", "lobby.mp4", "ghostx_gstar.mp4", "intro.mp4" };

        /// <summary>지금 Run 이 창을 띄우는 모드인가 (Fail 이 창을 띄울지)</summary>
        static bool s_interactive = true;
        /// <summary>마지막 Fail 문구 (창 없는 모드 결과)</summary>
        static string s_failMessage;

        [MenuItem("GhostX/Build/Windows 배포 빌드", priority = 1)]
        public static void Build() => Run(true, out _);

        /// <summary>
        /// 배포 빌드 본체 (메뉴 · 원클릭 업데이트 공용). interactive = false 면 창 없이: 저장 안 한 씬이 있으면 저장하지 않고 멈춤(몰래 저장 금지),
        /// 확인 창 없이 바로 빌드, 완료 창 · 탐색기 없음. 반환 = 성공 여부, message = 결과 · 실패 이유(한글).
        /// </summary>
        public static bool Run(bool interactive, out string message)
        {
            s_interactive = interactive;
            s_failMessage = null;
            try
            {
                bool ok = RunInner(out message);
                if (!ok && message == null) message = s_failMessage ?? "취소됨";
                return ok;
            }
            finally { s_interactive = true; }
        }

        static bool RunInner(out string message)
        {
            message = null;
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Fail("플레이 모드를 끄고 다시 실행하세요."); return false; }
            // batchmode(원클릭 업데이트 · Unity 꺼짐)는 시작 때 이미 컴파일 끝 + BuildPlayer 가 플레이어 스크립트를 따로 컴파일 → 에디터 재컴파일 대기 표시로 막지 않음 (2026-11-29 메인)
            if (EditorApplication.isCompiling && !Application.isBatchMode) { Fail("스크립트 컴파일이 끝난 뒤 다시 실행하세요."); return false; }
            if (EditorUtility.scriptCompilationFailed) { Fail("스크립트 컴파일 오류가 있습니다 — Console(배치 모드는 로그 파일)의 error CS 줄을 고친 뒤 다시 실행하세요."); return false; }
            if (s_interactive)
            {
                if (!GxDialog.SaveCurrentModifiedScenesIfUserWantsTo()) { message = "씬 저장 확인에서 취소"; return false; }
            }
            else
            {
                var dirty = Enumerable.Range(0, UnityEditor.SceneManagement.EditorSceneManager.sceneCount)
                    .Select(UnityEditor.SceneManagement.EditorSceneManager.GetSceneAt).Where(s => s.isDirty)
                    .Select(s => string.IsNullOrEmpty(s.path) ? "(이름 없는 씬)" : s.path).ToArray();
                if (dirty.Length > 0) { Fail("Unity 에 저장 안 한 씬 변경이 있습니다 — 저장(Ctrl+S)하거나 되돌린 뒤 다시 실행하세요: " + string.Join(", ", dirty)); return false; }
            }

            // ---- 씬 ----
            var scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
            if (scenes.Length == 0) { Fail("Build Settings 에 켜진 씬이 없습니다. 먼저 'GhostX/Client/씬 만들기' 를 실행하세요."); return false; }
            if (scenes[0] != ClientSceneBuilder.BootPath) { Fail($"첫 씬이 Boot 가 아닙니다 ({scenes[0]}). 'GhostX/Client/씬 만들기' 를 다시 실행하세요."); return false; }
            var missingScenes = scenes.Where(p => !File.Exists(Path.Combine(ProjectDir, p))).ToArray();
            if (missingScenes.Length > 0) { Fail("Build Settings 의 씬 파일이 없습니다:\n" + string.Join("\n", missingScenes)); return false; }

            // ---- StreamingAssets ----
            if (!SyncData(out var dataCount, out var err)) { Fail(err); return false; }
            RenderProfileExporter.EnsureStreamingCopy();
            var videoDir = Path.Combine(Application.streamingAssetsPath, "GhostXVideo");
            var missingVideos = RequiredVideos.Where(v => !File.Exists(Path.Combine(videoDir, v))).ToArray();
            if (missingVideos.Length > 0)
            {
                Fail($"원작 시작화면 영상이 없습니다: {string.Join(", ", missingVideos)}\n(python tools/ui/import_title_assets.py 로 반입 후 다시)");
                return false;
            }
            AssetDatabase.Refresh();

            // ---- 원작 모델 · 이펙트 반입 (QA 18): 빠진 것 자동 반입, 그래도 빠진 게 있으면 멈춤 — 배포 빌드에 초록 캡슐 몬스터가 들어가면 안 됨 ----
            // (data 동기화 뒤 — 요괴병기 모델 목록 WeaponLook 이 StreamingAssets/data/items.csv 를 읽음)
            var gate = ModelImportGate.EnsureAll("Windows 배포 빌드");
            if (!gate.Ok) { Fail("원작 모델 · 이펙트가 빠져 있어 배포 빌드를 멈춥니다 (몬스터 캡슐 · 부품 없는 요괴병기 금지).\n" + gate.Summary()); return false; }
            if (!ScenesLinkCatalogs(scenes, out var linkErr)) { Fail(linkErr); return false; }

            // ---- 실행 아이콘 = 원작 클라이언트 아이콘 (QA 3-1 #1) ----
            if (!ApplyAppIcon(out var iconErr)) { Fail(iconErr); return false; }

            // ---- 창모드 ↔ 전체 화면 (QA 3-2 #24): Unity 기본 Alt+Enter 전환을 끄고 게임 코드(GxDisplayMode)가 처리 — 바꾼 모드 저장 · 창 크기 ----
            if (PlayerSettings.allowFullscreenSwitch)
            {
                PlayerSettings.allowFullscreenSwitch = false;
                AssetDatabase.SaveAssets();
                Debug.Log("[GhostX] Player 설정 Allow Fullscreen Switch 끔 — Alt+Enter 는 게임(GxDisplayMode)이 처리 (QA 24)");
            }

            if (s_interactive && !GxDialog.DisplayDialog("GhostX Windows 배포 빌드",
                    $"릴리스 Windows 64bit 빌드를 만듭니다.\n씬 {scenes.Length}개 · data {dataCount}개\n{gate.Summary()}\n출력: {OutDir}\n\n(기존 출력 폴더는 지우고 새로 만듭니다. 몇 분 걸릴 수 있음)",
                    "빌드", "취소"))
            {
                message = "확인 창에서 취소";
                return false;
            }

            // ---- 출력 폴더 비우기 (고정 경로 Build/Windows 만) ----
            try
            {
                if (Directory.Exists(OutDir)) Directory.Delete(OutDir, true);
                Directory.CreateDirectory(OutDir);
            }
            catch (Exception e)
            {
                Fail($"출력 폴더를 비우지 못했습니다 (게임이 실행 중인지 확인): {OutDir}\n{e.Message}");
                return false;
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
                return false;
            }

            // ---- 결과 확인 ----
            var dataOut = Path.Combine(OutDir, "GhostX_Data", "StreamingAssets");
            var outCsv = Directory.Exists(Path.Combine(dataOut, "data")) ? Directory.GetFiles(Path.Combine(dataOut, "data"), "*.csv").Length : 0;
            if (!File.Exists(Path.Combine(OutDir, ExeName))) { Fail($"빌드는 성공으로 나왔지만 {ExeName} 이 없습니다: {OutDir}"); return false; }
            if (outCsv < dataCount) { Fail($"빌드 결과의 StreamingAssets/data 가 모자랍니다 ({outCsv}/{dataCount}): {dataOut}"); return false; }
            if (!File.Exists(Path.Combine(dataOut, "GhostXVideo", "lobby.mp4"))) { Fail($"빌드 결과에 원작 시작화면 영상이 없습니다: {dataOut}\\GhostXVideo"); return false; }
            if (Directory.Exists(Path.Combine(OutDir, "Automation"))) { Fail("빌드 폴더에 Automation(개발 계정) 폴더가 있습니다 — 배포 금지. 지우고 다시 빌드하세요."); return false; }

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
                      "다음: PowerShell 에서 tools/dist/make_release.ps1 → build/dist/GhostXLauncher.exe + 게임 zip 조각 + game_manifest.json\n" +
                      "(바탕화면 'GhostX 업데이트.bat' = 이 빌드 → make_release → 설치된 런처 · 게임 반영까지 한 번에)";
            Debug.Log("[GhostX] " + msg.Replace("\n", " "));
            message = $"Windows 배포 빌드 완료 ({sum.totalTime.TotalMinutes:0.0}분) · 프로토콜 {info.protocol} · 씬 {info.scenes}개 · data {info.dataFiles}개 · {info.sizeMB}MB · {Path.Combine(OutDir, ExeName)}";
            if (s_interactive)
            {
                GxDialog.DisplayDialog("GhostX Windows 배포 빌드", msg, "확인");
                EditorUtility.RevealInFinder(Path.Combine(OutDir, ExeName));
            }
            return true;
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

        /// <summary>
        /// 게임 exe 아이콘을 원작 고스트X 클라이언트 아이콘으로 (QA 3-1 #1, QA-L 2026-11-29).
        /// 그림 = tools/dist/gen_icon.py 가 원작 exe 아이콘 리소스에서 옮긴 Art/OriginalUI/AppIcon/*.png (런처 launcher/Art/ghostx.ico 와 같은 원작 아이콘).
        /// Standalone 아이콘 칸마다 같은 크기의 원작 그림(없으면 그보다 큰 것 중 가장 작은 것, 512 · 1024 칸은 256)과 기본 아이콘(256)을 넣는다.
        /// 그림이 없으면 몰래 Unity 기본 아이콘으로 빌드하지 않고 멈춘다.
        /// </summary>
        static bool ApplyAppIcon(out string error)
        {
            error = null;
            var tex = new System.Collections.Generic.SortedDictionary<int, Texture2D>();
            foreach (var s in AppIconTextureImporter.Sizes)
            {
                var path = AppIconTextureImporter.PathOf(s);
                if (!File.Exists(Path.Combine(ProjectDir, path)))
                {
                    error = $"원작 실행 아이콘 그림이 없습니다: {path}\n(리포 루트에서 python -I -X utf8 tools/dist/gen_icon.py 로 만든 뒤 다시)";
                    return false;
                }
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                var t = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                if (t == null || t.width != s || t.height != s)
                {
                    error = $"원작 실행 아이콘 그림을 불러오지 못했거나 크기가 다릅니다: {path} (기대 {s}×{s})";
                    return false;
                }
                tex[s] = t;
            }

            var target = UnityEditor.Build.NamedBuildTarget.Standalone;
            var slots = PlayerSettings.GetIconSizes(target, IconKind.Any);
            var icons = slots.Select(sz => tex.Where(k => k.Key >= sz).Select(k => k.Value).FirstOrDefault() ?? tex[256]).ToArray();
            PlayerSettings.SetIcons(target, icons, IconKind.Any);
            PlayerSettings.SetIcons(UnityEditor.Build.NamedBuildTarget.Unknown, new[] { tex[256] }, IconKind.Any);   // 기본 아이콘
            AssetDatabase.SaveAssets();
            Debug.Log($"[GhostX] 게임 실행 아이콘 = 원작 클라이언트 아이콘 (칸 {string.Join("·", slots)} ← 원작 {string.Join("·", icons.Select(i => i.width))})");
            return true;
        }

        /// <summary>
        /// 필드 씬(Boot 밖 전부 — 씬 만들기 BuildField)이 몹 · NPC · 무기 카탈로그 에셋을 가리키는지 (QA 18).
        /// 카탈로그가 없던 때 만든 씬은 연결이 비어 있어(카탈로그를 나중에 만들어도 안 붙음) 몬스터가 전부 캡슐 → 씬 만들기를 다시 하라고 멈춤.
        /// </summary>
        static bool ScenesLinkCatalogs(string[] scenes, out string error)
        {
            error = null;
            var need = new[] { MobModelImporter.CatalogPath, NpcModelImporter.CatalogPath, WeaponModelImporter.CatalogPath };
            var bad = new System.Collections.Generic.List<string>();
            foreach (var s in scenes)
            {
                if (s == ClientSceneBuilder.BootPath) continue;
                // 장면 전용 무대 씬(Stage_<맵>, QA 40) = 맵 프리팹만 덧붙여 불러오는 씬 — 몹 · NPC · 무기를 만들지 않아 카탈로그가 필요 없음
                if (Path.GetFileNameWithoutExtension(s).StartsWith("Stage_", System.StringComparison.Ordinal)) continue;
                var deps = AssetDatabase.GetDependencies(s, false);
                var lack = need.Where(c => !deps.Contains(c)).Select(Path.GetFileNameWithoutExtension).ToArray();
                if (lack.Length > 0) bad.Add($"{Path.GetFileNameWithoutExtension(s)} ({string.Join(", ", lack)})");
            }
            if (bad.Count == 0) return true;
            error = $"모델 카탈로그가 연결되지 않은 씬 {bad.Count}개 — 'GhostX/Client/씬 만들기' 를 다시 실행한 뒤 배포 빌드하세요.\n{string.Join("\n", bad.Take(15))}{(bad.Count > 15 ? $"\n… 외 {bad.Count - 15}개" : "")}";
            return false;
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
            s_failMessage = message.Replace("\n", " ");
            Debug.LogError("[GhostX] Windows 배포 빌드: " + s_failMessage);
            if (s_interactive) GxDialog.DisplayDialog("GhostX Windows 배포 빌드", message, "확인");
        }
    }
}
