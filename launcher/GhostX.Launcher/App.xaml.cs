using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace GhostX.Launcher;

/// <summary>
/// 실행 갈래 (LaunchOptions 참고):
///   - 제거(--uninstall / --uninstall-run) · 무인 설치(--silent-install) · 무인 게임 받기(--update-game)
///   - 설치 안 된 exe(받은 파일): 설치된 런처가 같거나 새 버전이면 그것을 열고 끝, 아니면 설치 화면
///   - 설치된 사본: 하나만 실행(이미 떠 있으면 그 창을 앞으로) → 런처
/// </summary>
public partial class App : Application
{
    const string MutexName = @"Local\GhostX.Launcher.Single";
    const string ActivateName = @"Local\GhostX.Launcher.Activate";
    Mutex? _single;
    EventWaitHandle? _activate;

    /// <summary>창 없는 모드(--silent · --silent-install · --update-game): 오류도 창 대신 로그 + 종료 코드</summary>
    bool _quiet;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandled;
        _quiet = e.Args.Any(a => a.Equals("--silent", StringComparison.OrdinalIgnoreCase)
                              || a.Equals("--silent-install", StringComparison.OrdinalIgnoreCase)
                              || a.Equals("--update-game", StringComparison.OrdinalIgnoreCase)
                              || a.Equals("--update-all", StringComparison.OrdinalIgnoreCase));
        LaunchOptions o;
        try { o = LaunchOptions.Parse(e.Args); }
        catch (Exception ex) { Fatal($"실행 인자가 잘못됐습니다: {ex.Message} (인자: {string.Join(' ', e.Args)})", _quiet); return; }
        LauncherEnv.Options = o;
        if (o.LogFile != null) LauncherEnv.LogPath = o.LogFile;
        if (o.Unknown.Count > 0) { Fatal($"알 수 없는 옵션: {string.Join(' ', o.Unknown)}", _quiet); return; }
        LauncherEnv.Info($"실행 v{LauncherEnv.LauncherVersion}: {LauncherEnv.ExePath} {string.Join(' ', e.Args)}");

        if (o.UninstallRun) { RunUninstall(o); return; }
        // 자기 업데이트 뒤 다시 실행된 경우: 옛 런처가 끝날 때까지 기다리고 옛 exe 정리
        if (o.WaitPid > 0) SelfInstall.WaitParent(o.WaitPid);
        SelfUpdater.CleanupOld();
        if (o.Uninstall) { BeginUninstall(o); return; }
        if (o.SilentInstall) { SilentInstall(o); return; }
        if (o.UpdateGame) { _ = SilentUpdateGameAsync(); return; }
        if (o.UpdateAll) { _ = SilentUpdateAllAsync(); return; }

        if (!LauncherEnv.IsInstalledCopy)
        {
            var dir = LauncherEnv.InstallDir;
            var installed = SelfInstall.InstalledVersion(dir);
            if (installed != null && installed >= SelfInstall.OwnVersion && SelfInstall.ReadRecord(dir) != null)
            {
                // 이미 같거나 새 런처가 설치돼 있음 → 그것을 연다
                try { SelfInstall.StartInstalled(dir); Shutdown(0); }
                catch (Exception ex) { Fatal($"설치된 런처를 열지 못했습니다: {ex.Message}", false); }
                return;
            }
            OpenMain(installMode: true);
            return;
        }

        _single = new Mutex(true, MutexName, out var first);
        if (!first)
        {
            try { EventWaitHandle.OpenExisting(ActivateName).Set(); }
            catch (Exception ex) { LauncherEnv.Error($"이미 실행 중인 런처를 깨우지 못함: {ex.Message}"); }
            Shutdown(0);
            return;
        }
        _activate = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateName);
        var waiter = new Thread(() =>
        {
            while (_activate.WaitOne())
                Dispatcher.BeginInvoke(() => (MainWindow as MainWindow)?.BringToFront());
        }) { IsBackground = true, Name = "런처 깨우기 대기" };
        waiter.Start();
        OpenMain(installMode: false);
    }

    void OpenMain(bool installMode)
    {
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        var w = new MainWindow(installMode);
        MainWindow = w;
        w.Show();
    }

    // ---------------- 무인 (시험 · 운영) ----------------

    void SilentInstall(LaunchOptions o)
    {
        try
        {
            var dir = o.InstallDir ?? LauncherEnv.RegisteredInstallDir() ?? LauncherEnv.DefaultInstallDir;
            SelfInstall.Install(dir, !o.NoShortcut, !o.NoShortcut, !o.NoRegister);
            Shutdown(0);
        }
        catch (Exception ex)
        {
            LauncherEnv.Error($"무인 설치 실패: {ex}");
            Shutdown(1);
        }
    }

    async Task SilentUpdateGameAsync()
    {
        try
        {
            var (cfg, err) = LauncherEnv.LoadConfig();
            if (cfg == null) throw new InvalidOperationException(err);
            var source = await SelfUpdater.ManifestSourceAsync(cfg.ReleaseSource, CancellationToken.None);
            var remote = await GameUpdater.FetchAsync(source, CancellationToken.None);
            if (GameUpdater.IsCurrent(GameUpdater.Installed(), remote))
                LauncherEnv.Info($"게임 빌드 {remote.Build} 이미 최신");
            else
                await GameUpdater.InstallAsync(source, remote, new Progress<GameUpdater.Progress>(_ => { }), CancellationToken.None);
            Shutdown(0);
        }
        catch (Exception ex)
        {
            LauncherEnv.Error($"무인 게임 받기 실패: {ex}");
            Shutdown(1);
        }
    }

    /// <summary>무인: 런처가 새로우면 자기 업데이트 → 새 런처가 --update-game 으로 이어서, 아니면 바로 게임 업데이트</summary>
    async Task SilentUpdateAllAsync()
    {
        try
        {
            var (cfg, err) = LauncherEnv.LoadConfig();
            if (cfg == null) throw new InvalidOperationException(err);
            var rel = await SelfUpdater.FetchAsync(cfg.ReleaseSource, CancellationToken.None);
            if (SelfUpdater.IsNewer(rel))
            {
                var args = new List<string> { "--update-game" };
                if (LauncherEnv.Options.LogFile != null) { args.Add("--log"); args.Add(LauncherEnv.Options.LogFile); }
                await SelfUpdater.DownloadAndApplyAsync(cfg.ReleaseSource, rel, args, new Progress<GameUpdater.Progress>(_ => { }), CancellationToken.None);
                Shutdown(0);
                return;
            }
            LauncherEnv.Info($"런처 v{LauncherEnv.LauncherVersion} 최신 (릴리스 v{rel.Version})");
            await SilentUpdateGameAsync();
        }
        catch (Exception ex)
        {
            LauncherEnv.Error($"무인 업데이트 실패: {ex}");
            Shutdown(1);
        }
    }

    /// <summary>자기 업데이트로 새 런처를 띄우기 직전: 하나만 실행 잠금을 놓는다</summary>
    public void ReleaseSingleInstance()
    {
        _single?.ReleaseMutex();
        _single?.Dispose();
        _single = null;
    }

    // ---------------- 제거 ----------------

    void BeginUninstall(LaunchOptions o)
    {
        var dir = LauncherEnv.ExeDir;
        if (SelfInstall.ReadRecord(dir) == null) { Fatal($"설치된 런처가 아니라 제거할 수 없습니다: {dir}", o.Silent); return; }
        if (!o.Silent)
        {
            if (MessageBox.Show($"GhostX 를 제거할까요?\n\n위치: {dir}\n런처 · 받은 게임 파일 · 바로가기 · 앱 및 기능 항목을 지웁니다.",
                    "GhostX 제거", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            {
                Shutdown(0);
                return;
            }
            o.PurgeUser = MessageBox.Show("저장된 로그인 정보와 런처 로그도 지울까요?", "GhostX 제거", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
        }
        try
        {
            SelfInstall.RelaunchUninstallFromTemp(dir, o);
            Shutdown(0);
        }
        catch (Exception ex) { Fatal($"제거를 시작하지 못했습니다: {ex.Message}", o.Silent); }
    }

    void RunUninstall(LaunchOptions o)
    {
        if (o.Dir == null) { Fatal("--uninstall-run 에는 --dir 이 필요합니다.", o.Silent); return; }
        SelfInstall.WaitParent(o.WaitPid);
        int code = 0;
        try
        {
            SelfInstall.Uninstall(o.Dir, !o.NoRegister, o.PurgeUser);
            if (!o.Silent) MessageBox.Show("GhostX 를 제거했습니다.", "GhostX 제거", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            LauncherEnv.Error($"제거 실패: {ex}");
            if (!o.Silent) MessageBox.Show($"제거 실패: {ex.Message}\n\n로그: {LauncherEnv.LogPath}", "GhostX 제거", MessageBoxButton.OK, MessageBoxImage.Error);
            code = 1;
        }
        SelfInstall.ScheduleSelfDelete();
        Shutdown(code);
    }

    // ---------------- 공용 ----------------

    void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LauncherEnv.Error($"처리되지 않은 오류: {e.Exception}");
        e.Handled = true;
        if (_quiet) { Shutdown(1); return; }
        MessageBox.Show($"런처 오류가 발생했습니다.\n{e.Exception.Message}\n\n로그: {LauncherEnv.LogPath}", "GhostX 런처", MessageBoxButton.OK, MessageBoxImage.Error);
    }

    void Fatal(string message, bool silent)
    {
        LauncherEnv.Error(message);
        if (!silent) MessageBox.Show(message + $"\n\n로그: {LauncherEnv.LogPath}", "GhostX 런처", MessageBoxButton.OK, MessageBoxImage.Error);
        Shutdown(1);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _single?.Dispose();
        base.OnExit(e);
    }
}
