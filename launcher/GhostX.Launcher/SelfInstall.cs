using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace GhostX.Launcher;

/// <summary>
/// 런처 자기 설치 · 덮어 설치(업데이트) · 제거. (옛 GhostX.Setup 의 기능을 런처로 옮김, LAUNCH 2026-11-29)
/// - 설치: 받은 GhostXLauncher.exe 를 설치 폴더로 복사 + 설치 기록 + 바로가기(바탕화면 · 시작 메뉴) + HKCU 앱 및 기능 제거 항목.
///   exe 옆에 launcher.json 이 있으면 같이 복사(운영 · 시험용 설정 덮어쓰기).
/// - 제거: 설치 기록이 있는 폴더에서 우리 것만(런처 · launcher.json · Game · Game.new · Downloads · 기록) 지움, HKCU 는 이 설치를 가리키는 항목만.
/// 관리자 권한 불필요 (%LOCALAPPDATA% + HKCU).
/// </summary>
public static class SelfInstall
{
    public const string DisplayName = "GhostX (고스트X 리메이크)";
    public const string Publisher = "GhostX Remake";
    static readonly string[] OwnedDirs = { "Game", "Game.new", "Downloads" };
    static readonly string[] OwnedFiles = { LauncherEnv.ExeName, "GhostXLauncher.old.exe", "launcher.json", LauncherEnv.InstallRecord };

    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    static string DesktopLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "GhostX.lnk");
    static string StartMenuDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "GhostX");

    public sealed class Record
    {
        public string LauncherVersion { get; set; } = "";
        public string InstalledAt { get; set; } = "";
        public bool Registered { get; set; }
        public List<string> Shortcuts { get; set; } = new();
    }

    public static Record? ReadRecord(string dir)
    {
        var p = Path.Combine(dir, LauncherEnv.InstallRecord);
        return File.Exists(p) ? JsonSerializer.Deserialize<Record>(File.ReadAllText(p, Encoding.UTF8), Json) : null;
    }

    /// <summary>설치된 런처 버전 (없으면 null)</summary>
    public static GxSemVer? InstalledVersion(string dir)
    {
        var exe = Path.Combine(dir, LauncherEnv.ExeName);
        if (!File.Exists(exe)) return null;
        var v = FileVersionInfo.GetVersionInfo(exe).ProductVersion?.Split('+')[0];   // ProductVersion = InformationalVersion ("0.0.2-beta+커밋")
        return GxSemVer.TryParse(v, out var ver) ? ver : GxSemVer.Zero;
    }

    /// <summary>이 런처 버전 (SemVer, DEPLOY 11-30)</summary>
    public static GxSemVer OwnVersion => GxSemVer.TryParse(LauncherEnv.LauncherVersion, out var v) ? v : GxSemVer.Zero;

    /// <summary>설치 위치로 쓸 수 있는지. 문제가 있으면 이유</summary>
    public static string? CheckTargetDir(string dir)
    {
        string full;
        try { full = Path.GetFullPath(dir).TrimEnd('\\'); }
        catch (Exception e) { return $"설치 위치가 올바르지 않습니다: {e.Message}"; }
        if (Path.GetPathRoot(full)?.TrimEnd('\\') == full) return "드라이브 최상위에는 설치할 수 없습니다. 폴더를 지정해 주세요.";
        string[] forbidden =
        {
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
        };
        if (forbidden.Any(f => !string.IsNullOrEmpty(f) && string.Equals(f.TrimEnd('\\'), full, StringComparison.OrdinalIgnoreCase)))
            return "이 폴더에는 바로 설치할 수 없습니다. 아래에 GhostX 같은 하위 폴더를 지정해 주세요.";
        if (string.Equals(full, LauncherEnv.ExeDir, StringComparison.OrdinalIgnoreCase) && !File.Exists(Path.Combine(full, LauncherEnv.InstallRecord)))
            return "받은 파일이 있는 폴더와 다른 곳에 설치해 주세요.";
        if (Directory.Exists(full) && Directory.EnumerateFileSystemEntries(full).Any() && !File.Exists(Path.Combine(full, LauncherEnv.InstallRecord)))
            return "비어 있지 않은 폴더입니다. 빈 폴더나 기존 GhostX 설치 폴더를 지정해 주세요.";
        return null;
    }

    /// <summary>폴더 안에서 실행 중인 (나 말고) 런처 · 게임</summary>
    public static List<string> RunningIn(string dir)
    {
        var found = new List<string>();
        var prefix = Path.GetFullPath(dir).TrimEnd('\\') + "\\";
        foreach (var (name, label) in new[] { ("GhostXLauncher", "런처"), ("GhostX", "게임(GhostX.exe)") })
        {
            foreach (var p in Process.GetProcessesByName(name))
            {
                using (p)
                {
                    if (p.Id == Environment.ProcessId) continue;
                    string? path = null;
                    try { path = p.MainModule?.FileName; } catch { /* 경로를 못 읽으면 이름만으로 판단 */ }
                    if (path == null || path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) found.Add(label);
                }
            }
        }
        return found.Distinct().ToList();
    }

    // ================================================================ 설치

    public static void Install(string dir, bool desktop, bool startMenu, bool register)
    {
        dir = Path.GetFullPath(dir).TrimEnd('\\');
        if (CheckTargetDir(dir) is { } bad) throw new InvalidOperationException(bad);
        var running = RunningIn(dir);
        if (running.Count > 0) throw new InvalidOperationException($"설치 폴더의 {string.Join(", ", running)} 이(가) 실행 중입니다. 닫고 다시 시도해 주세요.");

        var old = ReadRecord(dir);
        Directory.CreateDirectory(dir);
        var target = Path.Combine(dir, LauncherEnv.ExeName);
        File.Copy(LauncherEnv.ExePath, target, true);
        var side = Path.Combine(LauncherEnv.ExeDir, "launcher.json");
        if (File.Exists(side)) File.Copy(side, Path.Combine(dir, "launcher.json"), true);
        LauncherEnv.Info($"런처 설치: {target} (v{LauncherEnv.LauncherVersion}{(old != null ? $", 기존 v{old.LauncherVersion} 덮어씀" : "")})");

        var rec = old ?? new Record();
        rec.LauncherVersion = LauncherEnv.LauncherVersion;
        rec.InstalledAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");

        if (desktop)
        {
            ShellLink.Create(DesktopLink, target, "GhostX 런처");
            AddUnique(rec.Shortcuts, DesktopLink);
        }
        if (startMenu)
        {
            var main = Path.Combine(StartMenuDir, "GhostX.lnk");
            var remove = Path.Combine(StartMenuDir, "GhostX 제거.lnk");
            ShellLink.Create(main, target, "GhostX 런처");
            ShellLink.Create(remove, target, "GhostX 제거", "--uninstall");
            AddUnique(rec.Shortcuts, main);
            AddUnique(rec.Shortcuts, remove);
        }
        if (desktop || startMenu) LauncherEnv.Info($"바로가기: {string.Join(", ", rec.Shortcuts)}");

        if (register)
        {
            Register(dir);
            rec.Registered = true;
            LauncherEnv.Info("HKCU 앱 및 기능 제거 항목 등록");
        }
        File.WriteAllText(Path.Combine(dir, LauncherEnv.InstallRecord), JsonSerializer.Serialize(rec, Json), Encoding.UTF8);
    }

    static void AddUnique(List<string> list, string s)
    {
        if (!list.Contains(s, StringComparer.OrdinalIgnoreCase)) list.Add(s);
    }

    static void Register(string dir)
    {
        var exe = Path.Combine(dir, LauncherEnv.ExeName);
        using var k = Registry.CurrentUser.CreateSubKey(LauncherEnv.UninstallKey, true);
        k.SetValue("DisplayName", DisplayName);
        k.SetValue("DisplayVersion", LauncherEnv.LauncherVersion);
        k.SetValue("Publisher", Publisher);
        k.SetValue("InstallLocation", dir);
        k.SetValue("DisplayIcon", $"\"{exe}\",0");
        k.SetValue("UninstallString", $"\"{exe}\" --uninstall");
        k.SetValue("QuietUninstallString", $"\"{exe}\" --uninstall --silent");
        k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
        k.SetValue("NoModify", 1, RegistryValueKind.DWord);
        k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        k.SetValue("EstimatedSize", (int)(new FileInfo(exe).Length / 1024), RegistryValueKind.DWord);
    }

    /// <summary>게임을 받은 뒤 앱 및 기능의 크기 갱신 (이 설치가 등록돼 있을 때만)</summary>
    public static void UpdateEstimatedSize(string dir)
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(LauncherEnv.UninstallKey, true);
            if (k?.GetValue("InstallLocation") is not string loc || !string.Equals(loc.TrimEnd('\\'), dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return;
            long bytes = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
            k.SetValue("EstimatedSize", (int)Math.Min(int.MaxValue, bytes / 1024), RegistryValueKind.DWord);
        }
        catch (Exception e) { LauncherEnv.Error($"앱 및 기능 크기 갱신 실패: {e.Message}"); }
    }

    // ================================================================ 제거

    public static void Uninstall(string dir, bool unregister, bool purgeUser)
    {
        dir = Path.GetFullPath(dir).TrimEnd('\\');
        var rec = ReadRecord(dir) ?? throw new InvalidOperationException($"설치 기록({LauncherEnv.InstallRecord})이 없어 제거할 수 없습니다: {dir}");
        var running = RunningIn(dir);
        if (running.Count > 0) throw new InvalidOperationException($"{string.Join(", ", running)} 이(가) 실행 중입니다. 닫고 다시 시도해 주세요.");
        LauncherEnv.Info($"제거 시작: {dir}");

        var failed = new List<string>();
        foreach (var l in rec.Shortcuts) TryDeleteFile(l, failed);
        try { if (Directory.Exists(StartMenuDir) && !Directory.EnumerateFileSystemEntries(StartMenuDir).Any()) Directory.Delete(StartMenuDir); }
        catch (Exception e) { failed.Add($"{StartMenuDir} ({e.Message})"); }

        if (rec.Registered && unregister)
        {
            using var k = Registry.CurrentUser.OpenSubKey(LauncherEnv.UninstallKey);
            var loc = k?.GetValue("InstallLocation") as string;
            k?.Dispose();
            if (loc != null && string.Equals(loc.TrimEnd('\\'), dir, StringComparison.OrdinalIgnoreCase))
            {
                Registry.CurrentUser.DeleteSubKeyTree(LauncherEnv.UninstallKey, false);
                LauncherEnv.Info("HKCU 제거 항목 삭제");
            }
        }

        foreach (var d in OwnedDirs)
        {
            var p = Path.Combine(dir, d);
            try { if (Directory.Exists(p)) Directory.Delete(p, true); }
            catch (Exception e) { failed.Add($"{p} ({e.Message})"); }
        }
        foreach (var f in OwnedFiles) TryDeleteFile(Path.Combine(dir, f), failed);
        try { if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); }
        catch (Exception e) { failed.Add($"{dir} ({e.Message})"); }

        if (purgeUser && Directory.Exists(LauncherEnv.UserDir))
        {
            try
            {
                Directory.Delete(LauncherEnv.UserDir, true);
                var parent = Path.GetDirectoryName(LauncherEnv.UserDir)!;
                if (Directory.Exists(parent) && !Directory.EnumerateFileSystemEntries(parent).Any()) Directory.Delete(parent);
            }
            catch (Exception e) { failed.Add($"{LauncherEnv.UserDir} ({e.Message})"); }
        }

        if (failed.Count > 0)
        {
            LauncherEnv.Error($"지우지 못한 것 {failed.Count}개: {string.Join(", ", failed.Take(10))}");
            throw new IOException($"일부를 지우지 못했습니다 ({failed.Count}개). 직접 지워 주세요: {dir}");
        }
        LauncherEnv.Info($"제거 완료: {dir}");
    }

    static void TryDeleteFile(string path, List<string> failed)
    {
        try
        {
            if (!File.Exists(path)) return;
            File.SetAttributes(path, FileAttributes.Normal);
            File.Delete(path);
        }
        catch (Exception e) { failed.Add($"{path} ({e.Message})"); }
    }

    /// <summary>실행 중인 exe 는 자기 자신을 못 지우므로 임시 폴더 사본이 실제 제거를 한다.</summary>
    public static void RelaunchUninstallFromTemp(string dir, LaunchOptions o)
    {
        var temp = Path.Combine(Path.GetTempPath(), $"GhostX_Uninstall_{Guid.NewGuid():N}.exe");
        File.Copy(LauncherEnv.ExePath, temp, true);
        var psi = new ProcessStartInfo(temp) { UseShellExecute = false };
        foreach (var a in new[] { "--uninstall-run", "--dir", dir, "--wait-pid", Environment.ProcessId.ToString() }) psi.ArgumentList.Add(a);
        foreach (var a in o.ForwardFlags()) psi.ArgumentList.Add(a);
        Process.Start(psi);
        LauncherEnv.Info($"임시 제거 프로그램 실행: {temp}");
    }

    /// <summary>임시 사본(GhostX_Uninstall_*.exe)만 스스로 지움</summary>
    public static void ScheduleSelfDelete()
    {
        if (!Path.GetFileName(LauncherEnv.ExePath).StartsWith("GhostX_Uninstall_", StringComparison.OrdinalIgnoreCase)) return;
        try
        {
            Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping 127.0.0.1 -n 3 > nul & del /f /q \"{LauncherEnv.ExePath}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                WindowStyle = ProcessWindowStyle.Hidden,
            });
        }
        catch (Exception e) { LauncherEnv.Error($"임시 제거 프로그램 삭제 예약 실패: {e.Message}"); }
    }

    public static void WaitParent(int pid)
    {
        if (pid <= 0) return;
        try
        {
            using var p = Process.GetProcessById(pid);
            if (!p.WaitForExit(30_000)) LauncherEnv.Error($"pid {pid} 이(가) 30초 안에 끝나지 않음 — 그대로 진행");
        }
        catch (ArgumentException) { /* 이미 끝남 */ }
    }

    public static void StartInstalled(string dir, IEnumerable<string>? args = null)
    {
        var exe = Path.Combine(dir, LauncherEnv.ExeName);
        var psi = new ProcessStartInfo(exe) { WorkingDirectory = dir, UseShellExecute = false };
        if (args != null) foreach (var a in args) psi.ArgumentList.Add(a);
        Process.Start(psi);
        LauncherEnv.Info($"설치된 런처 실행: {exe}");
    }
}
