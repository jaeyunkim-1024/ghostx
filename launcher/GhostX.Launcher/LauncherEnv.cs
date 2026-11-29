using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace GhostX.Launcher;

/// <summary>
/// 경로 · 설정 · 실행 인자 · 로그.
/// 배포 = 런처 exe 하나(GhostXLauncher.exe). 첫 실행 때 스스로 %LOCALAPPDATA%\Programs\GhostX 로 설치(SelfInstall),
/// 게임은 로그인 뒤 런처가 받아서 Game\ 에 설치(GameUpdater).
/// 설치 폴더: GhostXLauncher.exe · ghostx_install.json(설치 기록) · Game\(GhostX.exe · game_manifest.json) · Downloads\(이어받기 조각)
/// 사용자 폴더 %LOCALAPPDATA%\GhostX\Launcher: login.dat(로그인 유지, DPAPI) · launcher.log — 다시 설치해도 유지
/// </summary>
public static class LauncherEnv
{
    public const string AppName = "GhostX";
    public const string ExeName = "GhostXLauncher.exe";
    public const string InstallRecord = "ghostx_install.json";
    public const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\GhostX";

    public static readonly string ExePath = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, ExeName);
    public static readonly string ExeDir = Path.GetDirectoryName(ExePath)!;
    public static readonly string UserDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName, "Launcher");
    public static readonly string DefaultInstallDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", AppName);
    public static string LogPath { get; set; } = Path.Combine(UserDir, "launcher.log");

    public static LaunchOptions Options { get; set; } = new();

    /// <summary>지금 실행 중인 exe 가 설치된 사본인가 (옆에 설치 기록이 있음)</summary>
    public static bool IsInstalledCopy => File.Exists(Path.Combine(ExeDir, InstallRecord)) || Options.Portable;

    /// <summary>설치 폴더: 설치된 사본이면 그 폴더, 아니면 --install-dir → HKCU 설치 위치 → 기본 위치</summary>
    public static string InstallDir
    {
        get
        {
            if (IsInstalledCopy) return ExeDir;
            if (Options.InstallDir != null) return Options.InstallDir;
            return RegisteredInstallDir() ?? DefaultInstallDir;
        }
    }

    public static string GameDir => Path.Combine(InstallDir, "Game");
    public static string GameExe => Path.Combine(GameDir, "GhostX.exe");
    public static string DownloadDir => Path.Combine(InstallDir, "Downloads");

    public static string LauncherVersion =>
        Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0";

    public static string? RegisteredInstallDir()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(UninstallKey);
            var loc = k?.GetValue("InstallLocation") as string;
            return !string.IsNullOrEmpty(loc) && File.Exists(Path.Combine(loc, InstallRecord)) ? loc : null;
        }
        catch (Exception e)
        {
            Error($"설치 위치 조회 실패: {e.Message}");
            return null;
        }
    }

    // ---------------- 설정 ----------------

    /// <summary>
    /// launcher.json — 런처 exe 안에 들어 있다(make_release.ps1 이 apiBase · gameSource 를 채워 빌드).
    /// exe 옆에 launcher.json 이 있으면 그것을 쓴다(운영 중 주소 바꾸기 · 시험용, 로그에 남김).
    /// releaseSource = 최신 릴리스 정보(release.json) 위치: 로컬 파일 경로 또는 http(s) 주소
    ///   (3-1 로컬 build/dist/release.json, 3-3 https://github.com/&lt;레포&gt;/releases/latest/download/release.json).
    ///   같은 곳의 GhostXLauncher.exe(런처 자기 업데이트) · game_manifest.json + 조각(게임 업데이트)을 쓴다.
    /// </summary>
    public sealed class Config
    {
        public string ApiBase { get; set; } = "";
        // siteUrl([홈페이지] 버튼)은 전시 피드백 W3(2026-11-29)로 버튼과 함께 삭제 — 옛 launcher.json 에 남아 있어도 무시됨(모르는 키)
        public string ReleaseSource { get; set; } = "";
    }

    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
    static readonly object LogLock = new();

    public static (Config? cfg, string? error) LoadConfig()
    {
        string text, from;
        try
        {
            var side = Path.Combine(ExeDir, "launcher.json");
            if (File.Exists(side))
            {
                text = File.ReadAllText(side, Encoding.UTF8);
                from = side;
                Info($"설정: exe 옆 launcher.json 사용 ({side})");
            }
            else
            {
                using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("launcher.json");
                if (s == null) return (null, "런처 안에 기본 설정(launcher.json)이 없습니다. 런처를 다시 빌드하세요.");
                using var r = new StreamReader(s, Encoding.UTF8);
                text = r.ReadToEnd();
                from = "런처 내장 설정";
            }
            var c = JsonSerializer.Deserialize<Config>(text, Json);
            if (c == null) return (null, $"설정이 비어 있습니다 ({from}).");
            if (!Uri.TryCreate(c.ApiBase, UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https"))
                return (null, $"설정의 apiBase 가 올바른 주소가 아닙니다: \"{c.ApiBase}\" ({from})");
            if (string.IsNullOrWhiteSpace(c.ReleaseSource)) return (null, $"설정의 releaseSource(업데이트 받을 곳)가 비어 있습니다 ({from}).");
            c.ApiBase = c.ApiBase.TrimEnd('/');
            return (c, null);
        }
        catch (Exception e)
        {
            return (null, $"설정을 읽지 못했습니다: {e.Message}");
        }
    }

    // ---------------- 로그 ----------------

    public static void Log(string level, string message)
    {
        try
        {
            lock (LogLock)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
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

/// <summary>
/// 실행 인자.
///   (없음)                       설치 안 된 exe 면 설치 화면, 설치된 사본이면 런처
///   --install-dir &lt;폴더&gt;         설치 위치 지정 (시험: scratch 폴더)
///   --no-shortcut / --no-register 바로가기 · HKCU 제거 항목을 만들지 않음 (시험)
///   --silent-install              창 없이 설치만 하고 끝 (시험 · 종료 코드 0/1)
///   --update-game                 창 없이 게임 파일만 받아 설치하고 끝 (시험 · 운영, 설치된 사본에서)
///   --update-all                  창 없이 런처 자기 업데이트 → (새 런처로 다시 실행되어) 게임 업데이트까지 하고 끝 (시험 · 운영)
///   --wait-pid &lt;pid&gt;              그 프로세스가 끝날 때까지 기다린 뒤 시작 (자기 업데이트 뒤 다시 실행 · 제거 임시 사본)
///   --no-self-update              시작할 때 런처 업데이트 확인 안 함 (시험)
///   --uninstall [--silent] [--purge-user]   제거 (앱 및 기능의 제거 단추가 부름)
///   --uninstall-run --dir &lt;폴더&gt; --wait-pid &lt;pid&gt;   (내부) 임시 폴더 사본이 실제 삭제
///   --portable                    설치 없이 이 폴더에서 바로 (개발 실행용)
///   --log &lt;파일&gt;                  로그 위치
/// </summary>
public sealed class LaunchOptions
{
    public string? InstallDir;
    public bool NoShortcut, NoRegister, SilentInstall, UpdateGame, UpdateAll, NoSelfUpdate, Uninstall, UninstallRun, Silent, PurgeUser, Portable;
    public string? Dir;
    public int WaitPid;
    public string? LogFile;
    public readonly List<string> Unknown = new();

    public static LaunchOptions Parse(string[] args)
    {
        var o = new LaunchOptions();
        for (int i = 0; i < args.Length; i++)
        {
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} 뒤에 값이 필요합니다.");
            switch (args[i].ToLowerInvariant())
            {
                case "--install-dir": o.InstallDir = Path.GetFullPath(Next()).TrimEnd('\\'); break;
                case "--no-shortcut": o.NoShortcut = true; break;
                case "--no-register": o.NoRegister = true; break;
                case "--silent-install": o.SilentInstall = true; break;
                case "--update-game": o.UpdateGame = true; break;
                case "--update-all": o.UpdateAll = true; break;
                case "--no-self-update": o.NoSelfUpdate = true; break;
                case "--uninstall": o.Uninstall = true; break;
                case "--uninstall-run": o.UninstallRun = true; break;
                case "--silent": o.Silent = true; break;
                case "--purge-user": o.PurgeUser = true; break;
                case "--portable": o.Portable = true; break;
                case "--dir": o.Dir = Path.GetFullPath(Next()).TrimEnd('\\'); break;
                case "--wait-pid": o.WaitPid = int.Parse(Next()); break;
                case "--log": o.LogFile = Path.GetFullPath(Next()); break;
                default: o.Unknown.Add(args[i]); break;
            }
        }
        return o;
    }

    /// <summary>임시 사본으로 넘길 인자</summary>
    public IEnumerable<string> ForwardFlags()
    {
        if (Silent) yield return "--silent";
        if (NoRegister) yield return "--no-register";
        if (PurgeUser) yield return "--purge-user";
        if (LogFile != null) { yield return "--log"; yield return LogFile; }
    }
}
