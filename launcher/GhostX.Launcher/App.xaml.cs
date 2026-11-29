using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace GhostX.Launcher;

/// <summary>
/// 런처 하나만 실행. 이미 떠 있으면(바로가기 다시 클릭 · ghostx:// 주소) 떠 있는 창을 앞으로 가져오고 끝낸다.
/// ghostx:// 주소: 설치 프로그램이 HKCU\Software\Classes\ghostx 에 등록 → "GhostXLauncher.exe" "ghostx://launch".
/// 3-1 에서는 런처 창을 여는 것만 (3-3 업데이트 · 바로가기용으로 자리만 둠).
/// </summary>
public partial class App : Application
{
    const string MutexName = @"Local\GhostX.Launcher.Single";
    const string ActivateName = @"Local\GhostX.Launcher.Activate";
    Mutex? _single;
    EventWaitHandle? _activate;

    protected override void OnStartup(StartupEventArgs e)
    {
        var url = e.Args.FirstOrDefault(a => a.StartsWith("ghostx:", StringComparison.OrdinalIgnoreCase));
        _single = new Mutex(true, MutexName, out var first);
        if (!first)
        {
            try { EventWaitHandle.OpenExisting(ActivateName).Set(); }
            catch (Exception ex) { LauncherEnv.Error($"이미 실행 중인 런처를 깨우지 못함: {ex.Message}"); }
            Shutdown(0);
            return;
        }

        DispatcherUnhandledException += OnUnhandled;
        LauncherEnv.Info($"런처 시작 (설치 폴더 {LauncherEnv.InstallDir}{(url != null ? $", 주소 {url}" : "")})");

        _activate = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateName);
        var waiter = new Thread(() =>
        {
            while (_activate.WaitOne())
                Dispatcher.BeginInvoke(() => (MainWindow as MainWindow)?.BringToFront());
        }) { IsBackground = true, Name = "런처 깨우기 대기" };
        waiter.Start();

        base.OnStartup(e);
        var w = new MainWindow();
        MainWindow = w;
        w.Show();
    }

    void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LauncherEnv.Error($"처리되지 않은 오류: {e.Exception}");
        MessageBox.Show($"런처 오류가 발생했습니다.\n{e.Exception.Message}\n\n로그: {LauncherEnv.LogPath}", "GhostX 런처", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _single?.Dispose();
        base.OnExit(e);
    }
}
