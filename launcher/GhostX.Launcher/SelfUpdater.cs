using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace GhostX.Launcher;

/// <summary>
/// 런처 자기 업데이트 (LAUNCH 2026-11-29, 3-3 업데이트 흐름).
/// 출처 = launcher.json releaseSource → release.json (tools/dist/make_release.ps1 이 만들고 publish_release.ps1 이 GitHub Releases 에 올림;
///   런처는 https://github.com/&lt;레포&gt;/releases/latest/download/release.json 을 읽음).
/// release.json: { "build", "version": SemVer(예 "0.0.2-beta", DEPLOY 11-30 — 예전 "0.3.N"), "tag": "v&lt;version&gt;", "protocol", "apiBase", "releaseSource", "createdAt",
///                 "files": [ { "file": "GhostXLauncher.exe", "size", "sha256" }, { "file": "game_manifest.json", … }, 조각 … ] }
/// 순서: 시작할 때 version 이 내 버전보다 새로우면 같은 릴리스의 GhostXLauncher.exe 를 설치 폴더 Downloads\ 에 받기(이어받기 · SHA256)
///   → 실행 중인 GhostXLauncher.exe 를 GhostXLauncher.old.exe 로 이름 바꿈(Windows 는 실행 중 exe 이름 바꾸기를 허용) → 새 exe 를 그 자리로
///   → 설치 기록 · 앱 및 기능 버전 갱신 → 새 런처를 --wait-pid 로 실행하고 나는 끝냄 → 새 런처가 시작하며 .old.exe 를 지움.
/// 설치 폴더 · 바로가기(같은 exe 경로) · 제거 항목 · 로그인 유지(%LOCALAPPDATA%\GhostX\Launcher) 는 그대로.
/// 실패하면 이유를 담은 예외 — 화면 · 로그에 보이고 지금 런처로 계속 (교체 도중 실패하면 원래 이름으로 되돌림).
/// </summary>
public static class SelfUpdater
{
    public const string ReleaseFile = "release.json";
    public const string ManifestFile = "game_manifest.json";
    const string OldName = "GhostXLauncher.old.exe";

    public sealed class FileEntry { public string File { get; set; } = ""; public long Size { get; set; } public string Sha256 { get; set; } = ""; }
    public sealed class Release
    {
        public int Build { get; set; }
        public string Version { get; set; } = "";
        public string Tag { get; set; } = "";
        public int Protocol { get; set; }
        public string ApiBase { get; set; } = "";
        public string CreatedAt { get; set; } = "";
        public List<FileEntry> Files { get; set; } = new();
        public FileEntry? Launcher => Files.FirstOrDefault(f => f.File.Equals(LauncherEnv.ExeName, StringComparison.OrdinalIgnoreCase));
        /// <summary>이 release.json 을 실제로 읽은 곳 (ReleaseLocator 가 GitHub latest 를 태그 주소로 바꾼 값) — 같은 릴리스의 런처 exe 를 여기서 받음</summary>
        [System.Text.Json.Serialization.JsonIgnore] public string Source { get; set; } = "";
    }

    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>release.json 이 가리키는 같은 릴리스의 game_manifest.json 위치 (GitHub latest 면 사전 릴리스 포함 최고 SemVer 판 — ReleaseLocator)</summary>
    public static async Task<string> ManifestSourceAsync(string releaseSource, CancellationToken ct) =>
        GameUpdater.PartLocation(await ReleaseLocator.ResolveAsync(releaseSource, ct), ManifestFile);

    public static async Task<Release> FetchAsync(string releaseSource, CancellationToken ct)
    {
        var src = await ReleaseLocator.ResolveAsync(releaseSource, ct);
        var text = await GameUpdater.FetchTextAsync(src, "최신 릴리스 정보(release.json)", ct);
        var r = JsonSerializer.Deserialize<Release>(text, Json) ?? throw new InvalidDataException($"릴리스 정보가 비어 있습니다: {src}");
        if (!GxSemVer.TryParse(r.Version, out _) || r.Launcher == null || r.Launcher.Size <= 0 || r.Launcher.Sha256.Length != 64)
            throw new InvalidDataException($"릴리스 정보 내용이 올바르지 않습니다 (version \"{r.Version}\" · 런처 파일): {src}");
        r.Source = src;
        return r;
    }

    /// <summary>릴리스 버전이 지금 런처보다 새로운지 (SemVer — 0.0.1-beta &lt; 0.0.2-beta &lt; 0.0.2)</summary>
    public static bool IsNewer(Release r) =>
        GxSemVer.TryParse(r.Version, out var v) && v > SelfInstall.OwnVersion;

    /// <summary>새 런처 받기 → 교체 → 새 런처 실행. 돌아오면 호출한 쪽이 곧바로 끝내야 함 (뮤텍스를 먼저 놓을 것).</summary>
    public static async Task DownloadAndApplyAsync(string releaseSource, Release r, IEnumerable<string> restartArgs,
        IProgress<GameUpdater.Progress> progress, CancellationToken ct)
    {
        if (!LauncherEnv.IsInstalledCopy || LauncherEnv.Options.Portable)
            throw new InvalidOperationException("설치된 런처가 아니라 자기 업데이트를 하지 않습니다.");
        var dir = LauncherEnv.ExeDir;
        var src = string.IsNullOrEmpty(r.Source) ? await ReleaseLocator.ResolveAsync(releaseSource, ct) : r.Source;
        var entry = r.Launcher!;
        var part = new GameUpdater.Part { File = entry.File, Size = entry.Size, Sha256 = entry.Sha256 };
        Directory.CreateDirectory(LauncherEnv.DownloadDir);
        var dest = Path.Combine(LauncherEnv.DownloadDir, $"GhostXLauncher_{r.Version}.exe.part");
        LauncherEnv.Info($"런처 업데이트 받기: v{LauncherEnv.LauncherVersion} → v{r.Version} ← {GameUpdater.PartLocation(src, entry.File)}");

        for (int attempt = 1; ; attempt++)
        {
            await GameUpdater.DownloadPartAsync(GameUpdater.PartLocation(src, entry.File), dest, part, 0, part.Size, progress, ct);
            var sha = await GameUpdater.Sha256Async(dest, ct);
            if (string.Equals(sha, entry.Sha256, StringComparison.OrdinalIgnoreCase)) break;
            LauncherEnv.Error($"새 런처 해시 불일치 (받은 {sha}, 기대 {entry.Sha256}) — {attempt}번째");
            File.Delete(dest);
            if (attempt >= 2) throw new InvalidDataException("받은 새 런처 파일이 손상됐습니다 (해시 불일치 2회). 잠시 뒤 다시 시도해 주세요.");
        }

        // ---- 교체: 실행 중 exe 이름 바꾸기 → 새 exe 를 그 자리로
        var current = Path.Combine(dir, LauncherEnv.ExeName);
        var old = Path.Combine(dir, OldName);
        if (File.Exists(old)) File.Delete(old);   // 지난 업데이트 찌꺼기 (실행 중이 아니어야 함)
        File.Move(current, old);
        try
        {
            File.Move(dest, current);
        }
        catch
        {
            File.Move(old, current);   // 되돌림 — 지금 런처로 계속
            throw;
        }
        UpdateRecord(dir, r.Version);
        LauncherEnv.Info($"런처 교체 완료 v{r.Version} → 다시 실행");

        var psi = new ProcessStartInfo(current) { WorkingDirectory = dir, UseShellExecute = false };
        foreach (var a in restartArgs) psi.ArgumentList.Add(a);
        psi.ArgumentList.Add("--wait-pid");
        psi.ArgumentList.Add(Environment.ProcessId.ToString());
        Process.Start(psi);
    }

    /// <summary>설치 기록 · 앱 및 기능의 버전 갱신 (이 설치가 등록돼 있을 때만)</summary>
    static void UpdateRecord(string dir, string version)
    {
        try
        {
            var rec = SelfInstall.ReadRecord(dir);
            if (rec != null)
            {
                rec.LauncherVersion = version;
                File.WriteAllText(Path.Combine(dir, LauncherEnv.InstallRecord), JsonSerializer.Serialize(rec, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }));
            }
            using var k = Registry.CurrentUser.OpenSubKey(LauncherEnv.UninstallKey, true);
            if (k?.GetValue("InstallLocation") is string loc && string.Equals(loc.TrimEnd('\\'), dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                k.SetValue("DisplayVersion", version);
        }
        catch (Exception e) { LauncherEnv.Error($"설치 기록 버전 갱신 실패: {e.Message}"); }
    }

    /// <summary>지난 업데이트가 남긴 GhostXLauncher.old.exe 지우기 (옛 런처가 끝날 때까지 잠깐 재시도)</summary>
    public static void CleanupOld()
    {
        if (!LauncherEnv.IsInstalledCopy) return;
        var old = Path.Combine(LauncherEnv.ExeDir, OldName);
        for (int i = 0; i < 20 && File.Exists(old); i++)
        {
            try { File.Delete(old); LauncherEnv.Info("지난 런처(GhostXLauncher.old.exe) 정리"); return; }
            catch (IOException) { Thread.Sleep(250); }
            catch (UnauthorizedAccessException) { Thread.Sleep(250); }
        }
        if (File.Exists(old)) LauncherEnv.Error($"지난 런처를 지우지 못함 (다음 실행 때 다시): {old}");
    }
}
