using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace GhostX.Setup;

/// <summary>
/// 설치 · 업데이트(덮어 설치) · 제거 본체. UI(SetupWindow)와 무인 모드(--silent)가 같이 쓴다.
/// 설치 폴더 구성:
///   GhostXLauncher.exe · launcher.json · version.json   ← 페이로드 zip 루트
///   Game\GhostX.exe · Game\GhostX_Data\…               ← Unity Windows 빌드
///   GhostX_Uninstall.exe                                ← 이 exe 의 스텁 부분 (페이로드 없음)
///   ghostx_install.json                                 ← 설치 기록(파일 목록 · 바로가기 · 등록 여부) — 제거는 이 목록만 지운다
/// 사용자 데이터 %LOCALAPPDATA%\GhostX\Launcher (로그인 유지 · 로그)는 설치 폴더 밖 — 덮어 설치해도 유지.
/// </summary>
public static class Installer
{
    public const string AppName = "GhostX";
    public const string DisplayName = "GhostX (고스트X 리메이크)";
    public const string Publisher = "GhostX Remake";
    public const string LauncherExe = "GhostXLauncher.exe";
    public const string GameExeRel = @"Game\GhostX.exe";
    public const string UninstallExe = "GhostX_Uninstall.exe";
    public const string ManifestName = "ghostx_install.json";
    public const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\GhostX";
    public const string ProtocolKey = @"Software\Classes\ghostx";

    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static string DefaultDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", AppName);
    public static string UserDataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName, "Launcher");
    static string DesktopLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "GhostX.lnk");
    static string StartMenuDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "GhostX");

    public sealed class Manifest
    {
        public int Build { get; set; }
        public string Version { get; set; } = "";
        public int Protocol { get; set; }
        public string InstalledAt { get; set; } = "";
        public bool Registered { get; set; }
        public List<string> Shortcuts { get; set; } = new();
        public List<string> Files { get; set; } = new();
    }

    public sealed class PackageInfo
    {
        public int Build { get; set; }
        public string Version { get; set; } = "";
        public int Protocol { get; set; }
        public long TotalBytes { get; set; }
        public int FileCount { get; set; }
    }

    sealed class VersionJson { public int Build { get; set; } public string Version { get; set; } = ""; public int Protocol { get; set; } }

    // ====================================================================
    // 조회
    // ====================================================================

    public static PackageInfo ReadPackage(Payload.Info p)
    {
        using var s = Payload.Open(p);
        using var zip = new ZipArchive(s, ZipArchiveMode.Read);
        var info = new PackageInfo();
        bool hasLauncher = false, hasGame = false;
        foreach (var e in zip.Entries)
        {
            if (e.FullName.EndsWith('/') || e.FullName.EndsWith('\\')) continue;
            info.FileCount++;
            info.TotalBytes += e.Length;
            var rel = Rel(e.FullName);
            if (rel.Equals(LauncherExe, StringComparison.OrdinalIgnoreCase)) hasLauncher = true;
            if (rel.Equals(GameExeRel, StringComparison.OrdinalIgnoreCase)) hasGame = true;
            if (rel.Equals("version.json", StringComparison.OrdinalIgnoreCase))
            {
                using var r = new StreamReader(e.Open(), Encoding.UTF8);
                var v = JsonSerializer.Deserialize<VersionJson>(r.ReadToEnd(), Json);
                if (v != null) { info.Build = v.Build; info.Version = v.Version; info.Protocol = v.Protocol; }
            }
        }
        if (!hasLauncher) throw new InvalidDataException($"설치 데이터에 런처({LauncherExe})가 없습니다.");
        if (!hasGame) throw new InvalidDataException($"설치 데이터에 게임({GameExeRel})이 없습니다.");
        if (info.Protocol <= 0) throw new InvalidDataException("설치 데이터에 version.json(프로토콜)이 없습니다.");
        return info;
    }

    /// <summary>기존 설치 폴더 (HKCU 제거 항목의 InstallLocation, 설치 기록이 있을 때만)</summary>
    public static string? ExistingInstallDir()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(UninstallKey);
            var loc = k?.GetValue("InstallLocation") as string;
            return !string.IsNullOrEmpty(loc) && File.Exists(Path.Combine(loc, ManifestName)) ? loc : null;
        }
        catch (Exception e)
        {
            SetupLog.Error($"기존 설치 위치 조회 실패: {e.Message}");
            return null;
        }
    }

    public static Manifest? ReadManifest(string dir)
    {
        var path = Path.Combine(dir, ManifestName);
        if (!File.Exists(path)) return null;
        return JsonSerializer.Deserialize<Manifest>(File.ReadAllText(path, Encoding.UTF8), Json);
    }

    /// <summary>설치 폴더로 쓸 수 있는지. 문제가 있으면 이유</summary>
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
        };
        if (forbidden.Any(f => !string.IsNullOrEmpty(f) && string.Equals(f.TrimEnd('\\'), full, StringComparison.OrdinalIgnoreCase)))
            return "이 폴더에는 바로 설치할 수 없습니다. 아래에 GhostX 같은 하위 폴더를 지정해 주세요.";
        if (Directory.Exists(full) && Directory.EnumerateFileSystemEntries(full).Any()
            && !File.Exists(Path.Combine(full, ManifestName)) && !File.Exists(Path.Combine(full, LauncherExe)))
            return "비어 있지 않은 폴더입니다. 빈 폴더나 기존 GhostX 설치 폴더를 지정해 주세요.";
        return null;
    }

    /// <summary>설치 폴더 안에서 실행 중인 런처 · 게임</summary>
    public static List<string> RunningInDir(string dir)
    {
        var found = new List<string>();
        var prefix = Path.GetFullPath(dir).TrimEnd('\\') + "\\";
        foreach (var name in new[] { Path.GetFileNameWithoutExtension(LauncherExe), Path.GetFileNameWithoutExtension(GameExeRel) })
        {
            foreach (var p in Process.GetProcessesByName(name))
            {
                string? path = null;
                try { path = p.MainModule?.FileName; } catch { /* 경로를 못 읽으면 이름만으로 판단 */ }
                if (path == null || path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    found.Add(name == "GhostX" ? "게임(GhostX.exe)" : "런처(GhostXLauncher.exe)");
                p.Dispose();
            }
        }
        return found.Distinct().ToList();
    }

    // ====================================================================
    // 설치
    // ====================================================================

    public static void Install(Payload.Info p, string dir, bool desktop, bool startMenu, bool register, IProgress<(double ratio, string text)> progress, CancellationToken ct)
    {
        dir = Path.GetFullPath(dir).TrimEnd('\\');
        if (CheckTargetDir(dir) is { } bad) throw new InvalidOperationException(bad);
        var running = RunningInDir(dir);
        if (running.Count > 0) throw new InvalidOperationException($"{string.Join(", ", running)} 이(가) 실행 중입니다. 닫고 다시 시도해 주세요.");

        var old = ReadManifest(dir);
        var pkg = ReadPackage(p);
        SetupLog.Info($"설치 시작: {dir} (빌드 {pkg.Build}, 프로토콜 {pkg.Protocol}, 파일 {pkg.FileCount}개 {pkg.TotalBytes / 1048576}MB{(old != null ? $", 기존 빌드 {old.Build} 업데이트" : "")})");
        Directory.CreateDirectory(dir);

        var files = new List<string>();
        using (var s = Payload.Open(p))
        using (var zip = new ZipArchive(s, ZipArchiveMode.Read))
        {
            var entries = zip.Entries.Where(e => !(e.FullName.EndsWith('/') || e.FullName.EndsWith('\\'))).ToList();
            var newSet = new HashSet<string>(entries.Select(e => Rel(e.FullName)), StringComparer.OrdinalIgnoreCase);

            // 덮어 설치: 새 판에 없는 옛 파일 정리
            if (old != null)
            {
                foreach (var rel in old.Files.Where(f => !newSet.Contains(f) && !IsSelfFile(f)))
                    TryDelete(SafeJoin(dir, rel));
                RemoveEmptyDirs(dir);
            }

            long done = 0;
            var buf = new byte[1 << 20];
            var sw = Stopwatch.StartNew();
            foreach (var e in entries)
            {
                ct.ThrowIfCancellationRequested();
                var rel = Rel(e.FullName);
                var dest = SafeJoin(dir, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                try
                {
                    using var src = e.Open();
                    using var dst = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16);
                    int n;
                    while ((n = src.Read(buf, 0, buf.Length)) > 0)
                    {
                        dst.Write(buf, 0, n);
                        done += n;
                        if (sw.ElapsedMilliseconds > 80)
                        {
                            progress.Report((pkg.TotalBytes > 0 ? (double)done / pkg.TotalBytes * 0.97 : 0, rel));
                            sw.Restart();
                        }
                    }
                }
                catch (IOException ex)
                {
                    throw new IOException($"파일을 쓸 수 없습니다 (사용 중이거나 디스크 공간 부족): {dest}\n{ex.Message}", ex);
                }
                files.Add(rel);
            }
        }

        // 제거 프로그램 = 이 exe 의 스텁 부분
        progress.Report((0.975, UninstallExe));
        var uninst = Path.Combine(dir, UninstallExe);
        using (var src = new FileStream(p.ExePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var dst = new FileStream(uninst, FileMode.Create, FileAccess.Write))
        {
            CopyBytes(src, dst, p.Offset);
        }
        files.Add(UninstallExe);

        var m = new Manifest
        {
            Build = pkg.Build,
            Version = pkg.Version,
            Protocol = pkg.Protocol,
            InstalledAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            Files = files,
            Registered = old?.Registered == true,
            Shortcuts = old?.Shortcuts ?? new(),
        };

        var launcher = Path.Combine(dir, LauncherExe);
        var links = new List<string>();
        if (desktop)
        {
            ShellLink.Create(DesktopLink, launcher, "GhostX 런처");
            links.Add(DesktopLink);
        }
        if (startMenu)
        {
            var main = Path.Combine(StartMenuDir, "GhostX.lnk");
            var remove = Path.Combine(StartMenuDir, "GhostX 제거.lnk");
            ShellLink.Create(main, launcher, "GhostX 런처");
            ShellLink.Create(remove, uninst, "GhostX 제거", "--uninstall");
            links.Add(main);
            links.Add(remove);
        }
        foreach (var l in links)
            if (!m.Shortcuts.Contains(l, StringComparer.OrdinalIgnoreCase)) m.Shortcuts.Add(l);
        if (links.Count > 0) SetupLog.Info($"바로가기 만듦: {string.Join(", ", links)}");

        if (register)
        {
            progress.Report((0.99, "Windows 등록"));
            Register(dir, pkg, files.Sum(f => SafeLength(Path.Combine(dir, f))));
            m.Registered = true;
            SetupLog.Info("HKCU 등록: 앱 및 기능 제거 항목 · ghostx:// 주소");
        }

        File.WriteAllText(Path.Combine(dir, ManifestName), JsonSerializer.Serialize(m, Json), Encoding.UTF8);
        progress.Report((1.0, "완료"));
        SetupLog.Info($"설치 완료: {dir}");
    }

    static void Register(string dir, PackageInfo pkg, long bytes)
    {
        var launcher = Path.Combine(dir, LauncherExe);
        var uninst = Path.Combine(dir, UninstallExe);
        using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey, true))
        {
            k.SetValue("DisplayName", DisplayName);
            k.SetValue("DisplayVersion", string.IsNullOrEmpty(pkg.Version) ? $"빌드 {pkg.Build}" : pkg.Version);
            k.SetValue("Publisher", Publisher);
            k.SetValue("InstallLocation", dir);
            k.SetValue("DisplayIcon", $"\"{launcher}\",0");
            k.SetValue("UninstallString", $"\"{uninst}\" --uninstall");
            k.SetValue("QuietUninstallString", $"\"{uninst}\" --uninstall --silent");
            k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
            k.SetValue("EstimatedSize", (int)Math.Min(int.MaxValue, bytes / 1024), RegistryValueKind.DWord);
            k.SetValue("NoModify", 1, RegistryValueKind.DWord);
            k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }
        using (var k = Registry.CurrentUser.CreateSubKey(ProtocolKey, true))
        {
            k.SetValue("", "URL:GhostX Protocol");
            k.SetValue("URL Protocol", "");
            using (var icon = k.CreateSubKey("DefaultIcon", true)) icon.SetValue("", $"\"{launcher}\",0");
            using (var cmd = k.CreateSubKey(@"shell\open\command", true)) cmd.SetValue("", $"\"{launcher}\" \"%1\"");
        }
    }

    // ====================================================================
    // 제거
    // ====================================================================

    /// <summary>실제 삭제 (임시 폴더에서 도는 제거 프로그램이 호출). 설치 기록에 있는 것만 지운다.</summary>
    public static void Uninstall(string dir, bool unregister, bool purgeUser, IProgress<(double ratio, string text)> progress)
    {
        dir = Path.GetFullPath(dir).TrimEnd('\\');
        var m = ReadManifest(dir) ?? throw new InvalidOperationException($"설치 기록({ManifestName})이 없어 제거할 수 없습니다: {dir}");
        var running = RunningInDir(dir);
        if (running.Count > 0) throw new InvalidOperationException($"{string.Join(", ", running)} 이(가) 실행 중입니다. 닫고 다시 시도해 주세요.");
        SetupLog.Info($"제거 시작: {dir} (빌드 {m.Build}, 파일 {m.Files.Count}개)");

        foreach (var l in m.Shortcuts)
            TryDelete(l);
        if (Directory.Exists(StartMenuDir) && !Directory.EnumerateFileSystemEntries(StartMenuDir).Any())
            Directory.Delete(StartMenuDir);

        if (m.Registered && unregister) Unregister(dir);

        var failed = new List<string>();
        for (int i = 0; i < m.Files.Count; i++)
        {
            var path = SafeJoin(dir, m.Files[i]);
            if (!TryDelete(path)) failed.Add(path);
            if (i % 50 == 0) progress.Report(((double)i / m.Files.Count * 0.95, m.Files[i]));
        }
        TryDelete(Path.Combine(dir, ManifestName));
        RemoveEmptyDirs(dir);
        if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);

        if (purgeUser && Directory.Exists(UserDataDir))
        {
            try
            {
                Directory.Delete(UserDataDir, true);
                var parent = Path.GetDirectoryName(UserDataDir)!;
                if (Directory.Exists(parent) && !Directory.EnumerateFileSystemEntries(parent).Any()) Directory.Delete(parent);
                SetupLog.Info($"사용자 데이터 삭제: {UserDataDir}");
            }
            catch (Exception e) { failed.Add($"{UserDataDir} ({e.Message})"); }
        }

        progress.Report((1.0, "완료"));
        if (failed.Count > 0)
        {
            SetupLog.Error($"지우지 못한 파일 {failed.Count}개: {string.Join(", ", failed.Take(10))}");
            throw new IOException($"일부 파일을 지우지 못했습니다 ({failed.Count}개). 직접 지워 주세요: {dir}");
        }
        SetupLog.Info($"제거 완료: {dir}");
    }

    /// <summary>이 설치를 가리키는 HKCU 항목만 지움 (다른 위치 설치 항목은 그대로)</summary>
    static void Unregister(string dir)
    {
        try
        {
            using (var k = Registry.CurrentUser.OpenSubKey(UninstallKey))
            {
                var loc = k?.GetValue("InstallLocation") as string;
                if (loc != null && string.Equals(Path.GetFullPath(loc).TrimEnd('\\'), dir, StringComparison.OrdinalIgnoreCase))
                {
                    k!.Dispose();
                    Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
                }
            }
            using (var k = Registry.CurrentUser.OpenSubKey(ProtocolKey + @"\shell\open\command"))
            {
                var cmd = k?.GetValue("") as string;
                if (cmd != null && cmd.Contains(Path.Combine(dir, LauncherExe), StringComparison.OrdinalIgnoreCase))
                {
                    k!.Dispose();
                    Registry.CurrentUser.DeleteSubKeyTree(ProtocolKey, false);
                }
            }
            SetupLog.Info("HKCU 등록 해제: 제거 항목 · ghostx://");
        }
        catch (Exception e)
        {
            SetupLog.Error($"HKCU 등록 해제 실패: {e.Message}");
            throw;
        }
    }

    // ====================================================================
    // 도우미
    // ====================================================================

    static string Rel(string zipName) => zipName.Replace('/', '\\').TrimStart('\\');

    static bool IsSelfFile(string rel) =>
        rel.Equals(UninstallExe, StringComparison.OrdinalIgnoreCase) || rel.Equals(ManifestName, StringComparison.OrdinalIgnoreCase);

    /// <summary>설치 폴더 밖으로 나가는 경로(../) 차단</summary>
    static string SafeJoin(string dir, string rel)
    {
        var full = Path.GetFullPath(Path.Combine(dir, rel));
        if (!full.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"설치 폴더 밖 경로가 들어 있습니다: {rel}");
        return full;
    }

    static bool TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.SetAttributes(path, FileAttributes.Normal);
                File.Delete(path);
            }
            return true;
        }
        catch (Exception e)
        {
            SetupLog.Error($"삭제 실패 {path}: {e.Message}");
            return false;
        }
    }

    static void RemoveEmptyDirs(string root)
    {
        if (!Directory.Exists(root)) return;
        foreach (var d in Directory.GetDirectories(root, "*", SearchOption.AllDirectories).OrderByDescending(x => x.Length))
        {
            try { if (!Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); }
            catch (Exception e) { SetupLog.Error($"빈 폴더 삭제 실패 {d}: {e.Message}"); }
        }
    }

    static long SafeLength(string path)
    {
        try { return new FileInfo(path).Length; } catch { return 0; }
    }

    static void CopyBytes(Stream src, Stream dst, long count)
    {
        var buf = new byte[1 << 20];
        while (count > 0)
        {
            var n = src.Read(buf, 0, (int)Math.Min(buf.Length, count));
            if (n <= 0) throw new EndOfStreamException("설치 프로그램 파일을 끝까지 읽지 못했습니다.");
            dst.Write(buf, 0, n);
            count -= n;
        }
    }
}
