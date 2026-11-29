using System.Diagnostics;
using System.IO;
using System.Windows;

namespace GhostX.Setup;

/// <summary>
/// 실행 갈래: 설치(기본) · 제거 확인(--uninstall) · 실제 제거(--uninstall-run, 임시 폴더 복사본).
/// 무인(--silent)은 창 없이 돌고 종료 코드(0 성공 · 1 실패)와 로그로 결과를 남긴다.
/// </summary>
public partial class App : Application
{
    sealed class NullProgress : IProgress<(double, string)> { public void Report((double, string) value) { } }

    public static SetupOptions Options { get; private set; } = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var silent = e.Args.Any(a => a.Equals("--silent", StringComparison.OrdinalIgnoreCase));
        try
        {
            Options = SetupOptions.Parse(e.Args);
        }
        catch (Exception ex)
        {
            Fatal($"실행 인자가 잘못됐습니다: {ex.Message}", silent);
            return;
        }
        var o = Options;
        if (o.LogFile != null) SetupLog.PathLog = o.LogFile;
        SetupLog.Info($"실행: {Environment.ProcessPath} {string.Join(' ', e.Args)}");
        if (o.Unknown.Count > 0)
        {
            Fatal($"알 수 없는 옵션: {string.Join(' ', o.Unknown)}", o.Silent);
            return;
        }

        var self = Environment.ProcessPath!;
        if (o.UninstallRun) { RunUninstall(o); return; }
        if (o.Uninstall) { BeginUninstall(o, self); return; }

        Payload.Info? payload;
        Installer.PackageInfo pkg;
        try
        {
            payload = Payload.Find(self);
            if (payload == null)
                throw new InvalidOperationException("설치 데이터가 없습니다. tools/dist/make_setup.ps1 로 만든 GhostX_Setup.exe 를 실행해 주세요.");
            pkg = Installer.ReadPackage(payload);
        }
        catch (Exception ex)
        {
            Fatal($"설치 파일을 읽지 못했습니다: {ex.Message}", o.Silent);
            return;
        }

        var dir = o.Target ?? Installer.ExistingInstallDir() ?? Installer.DefaultDir;
        if (o.Silent)
        {
            try
            {
                Installer.Install(payload, dir, !o.NoShortcut, !o.NoShortcut, !o.NoRegister, new NullProgress(), CancellationToken.None);
                if (o.Launch) StartLauncher(dir);
                Shutdown(0);
            }
            catch (Exception ex)
            {
                SetupLog.Error($"설치 실패: {ex}");
                Shutdown(1);
            }
            return;
        }
        new SetupWindow(SetupWindow.Mode.Install, o, payload, pkg, dir).Show();
    }

    // ---------------- 제거 ----------------

    void BeginUninstall(SetupOptions o, string self)
    {
        var dir = Path.GetDirectoryName(self)!;
        if (o.Silent)
        {
            try
            {
                RelaunchFromTemp(o, self, dir, o.PurgeUser);
                Shutdown(0);
            }
            catch (Exception ex)
            {
                SetupLog.Error($"제거 시작 실패: {ex}");
                Shutdown(1);
            }
            return;
        }
        new SetupWindow(SetupWindow.Mode.UninstallConfirm, o, null, null, dir).Show();
    }

    /// <summary>실행 중인 exe 는 자기 자신을 지울 수 없으므로 임시 폴더 복사본이 실제 제거를 한다.</summary>
    public static void RelaunchFromTemp(SetupOptions o, string self, string dir, bool purgeUser)
    {
        var temp = Path.Combine(Path.GetTempPath(), $"GhostX_Uninstall_{Guid.NewGuid():N}.exe");
        File.Copy(self, temp, true);
        var psi = new ProcessStartInfo(temp) { UseShellExecute = false };
        psi.ArgumentList.Add("--uninstall-run");
        psi.ArgumentList.Add("--dir");
        psi.ArgumentList.Add(dir);
        psi.ArgumentList.Add("--wait-pid");
        psi.ArgumentList.Add(Environment.ProcessId.ToString());
        o.PurgeUser = purgeUser;
        foreach (var a in o.ForwardFlags()) psi.ArgumentList.Add(a);
        Process.Start(psi);
        SetupLog.Info($"임시 제거 프로그램 실행: {temp}");
    }

    void RunUninstall(SetupOptions o)
    {
        if (o.Dir == null) { Fatal("--uninstall-run 에는 --dir 이 필요합니다.", o.Silent); return; }
        WaitParent(o.WaitPid);
        if (o.Silent)
        {
            var code = 0;
            try { Installer.Uninstall(o.Dir, !o.NoRegister, o.PurgeUser, new NullProgress()); }
            catch (Exception ex) { SetupLog.Error($"제거 실패: {ex}"); code = 1; }
            ScheduleSelfDelete();
            Shutdown(code);
            return;
        }
        new SetupWindow(SetupWindow.Mode.Uninstalling, o, null, null, o.Dir).Show();
    }

    static void WaitParent(int pid)
    {
        if (pid <= 0) return;
        try
        {
            using var p = Process.GetProcessById(pid);
            if (!p.WaitForExit(30_000)) SetupLog.Error($"제거 프로그램(pid {pid})이 30초 안에 끝나지 않음 — 그대로 진행");
        }
        catch (ArgumentException) { /* 이미 끝남 */ }
    }

    /// <summary>임시 복사본(GhostX_Uninstall_*.exe)만 스스로 지움</summary>
    public static void ScheduleSelfDelete()
    {
        var self = Environment.ProcessPath;
        if (self == null || !Path.GetFileName(self).StartsWith("GhostX_Uninstall_", StringComparison.OrdinalIgnoreCase)) return;
        try
        {
            Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping 127.0.0.1 -n 3 > nul & del /f /q \"{self}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                WindowStyle = ProcessWindowStyle.Hidden,
            });
        }
        catch (Exception ex) { SetupLog.Error($"임시 제거 프로그램 삭제 예약 실패: {ex.Message}"); }
    }

    public static void StartLauncher(string dir)
    {
        var exe = Path.Combine(dir, Installer.LauncherExe);
        Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = dir, UseShellExecute = false });
        SetupLog.Info($"런처 실행: {exe}");
    }

    void Fatal(string message, bool silent)
    {
        SetupLog.Error(message);
        if (!silent) MessageBox.Show(message + $"\n\n로그: {SetupLog.PathLog}", "GhostX 설치", MessageBoxButton.OK, MessageBoxImage.Error);
        Shutdown(1);
    }
}
