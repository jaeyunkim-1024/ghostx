using System.IO;
using System.Text;
using System.Text.Json;

namespace GhostX.Launcher;

/// <summary>
/// 설치 폴더 · 설정 · 버전 · 로그.
/// 설치 폴더(= 런처 exe 옆): launcher.json · version.json · Game\GhostX.exe · GhostX_Uninstall.exe
/// 사용자 폴더 %LOCALAPPDATA%\GhostX\Launcher: login.dat(로그인 유지, DPAPI) · launcher.log — 덮어 설치해도 유지
/// </summary>
public static class LauncherEnv
{
    public static readonly string InstallDir = AppContext.BaseDirectory.TrimEnd('\\', '/');
    public static readonly string UserDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GhostX", "Launcher");
    public static string ConfigPath => Path.Combine(InstallDir, "launcher.json");
    public static string VersionPath => Path.Combine(InstallDir, "version.json");
    public static string LogPath => Path.Combine(UserDir, "launcher.log");

    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
    static readonly object LogLock = new();

    // ---------------- 설정 ----------------

    public sealed class Config
    {
        public string ApiBase { get; set; } = "";
        public string SiteUrl { get; set; } = "";
        public string GameExe { get; set; } = "";
    }

    /// <summary>launcher.json 읽기. 없거나 잘못되면 (null, 이유) — 몰래 기본값으로 대체하지 않는다.</summary>
    public static (Config? cfg, string? error) LoadConfig()
    {
        try
        {
            if (!File.Exists(ConfigPath)) return (null, $"설정 파일이 없습니다: {ConfigPath}\n설치 파일로 다시 설치해 주세요.");
            var c = JsonSerializer.Deserialize<Config>(File.ReadAllText(ConfigPath, Encoding.UTF8), Json);
            if (c == null) return (null, $"설정 파일이 비어 있습니다: {ConfigPath}");
            if (!Uri.TryCreate(c.ApiBase, UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https"))
                return (null, $"launcher.json 의 apiBase 가 올바른 주소가 아닙니다: \"{c.ApiBase}\"");
            if (string.IsNullOrWhiteSpace(c.GameExe)) return (null, "launcher.json 의 gameExe 가 비어 있습니다.");
            c.ApiBase = c.ApiBase.TrimEnd('/');
            return (c, null);
        }
        catch (Exception e)
        {
            return (null, $"설정 파일을 읽지 못했습니다 ({ConfigPath}): {e.Message}");
        }
    }

    public static string GameExePath(Config c) => Path.GetFullPath(Path.Combine(InstallDir, c.GameExe));

    /// <summary>원작 시작화면 영상 (Unity 빌드의 StreamingAssets — 원작 에셋이라 리포에는 없고 설치된 게임에서 읽음)</summary>
    public static string TitleVideoPath(Config c)
    {
        var exe = GameExePath(c);
        var data = Path.Combine(Path.GetDirectoryName(exe)!, Path.GetFileNameWithoutExtension(exe) + "_Data");
        return Path.Combine(data, "StreamingAssets", "GhostXVideo", "lobby.mp4");
    }

    // ---------------- 버전 ----------------

    /// <summary>version.json — make_setup.ps1 이 패키징 때 씀. protocol = 들어 있는 클라 빌드의 GxVersion.Protocol</summary>
    public sealed class VersionInfo
    {
        public int Build { get; set; }
        public string Version { get; set; } = "";
        public int Protocol { get; set; }
        public string BuiltAt { get; set; } = "";
    }

    public static (VersionInfo? ver, string? error) LoadVersion()
    {
        try
        {
            if (!File.Exists(VersionPath)) return (null, $"버전 파일이 없습니다: {VersionPath}");
            var v = JsonSerializer.Deserialize<VersionInfo>(File.ReadAllText(VersionPath, Encoding.UTF8), Json);
            if (v == null || v.Protocol <= 0) return (null, $"버전 파일 내용이 올바르지 않습니다: {VersionPath}");
            return (v, null);
        }
        catch (Exception e)
        {
            return (null, $"버전 파일을 읽지 못했습니다 ({VersionPath}): {e.Message}");
        }
    }

    // ---------------- 로그 ----------------

    public static void Log(string level, string message)
    {
        try
        {
            lock (LogLock)
            {
                Directory.CreateDirectory(UserDir);
                var fi = new FileInfo(LogPath);
                if (fi.Exists && fi.Length > 2 * 1024 * 1024) File.Delete(LogPath);   // 2MB 넘으면 새로
                File.AppendAllText(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{level}] {message}{Environment.NewLine}", Encoding.UTF8);
            }
        }
        catch
        {
            // 로그 파일을 못 쓰면 화면 안내로만 (런처 동작은 계속)
        }
    }

    public static void Info(string m) => Log("정보", m);
    public static void Error(string m) => Log("오류", m);
}
