using System.Windows;

namespace GhostX.Launcher;

/// <summary>
/// [게임 시작] 아래 [창모드로 실행] 체크 + 창 크기 단추 (QA 3-2 #23, ONECLICK 2026-11-29). 값 = LaunchSettings (기억).
/// 크기 단추는 누를 때마다 다음 크기(주 모니터에 들어가는 것만) — 인게임 설정 창 콤보(누를 때마다 다음 값)와 같은 방식.
/// </summary>
public partial class MainWindow
{
    LaunchSettings.Data _launch = new();

    void InitWindowMode()
    {
        _launch = LaunchSettings.Load();
        var (w, h) = LaunchSettings.Normalize(_launch);
        _launch.Width = w;
        _launch.Height = h;
        WindowedCheck.IsChecked = _launch.Windowed;
        RefreshWindowMode();
    }

    void RefreshWindowMode()
    {
        WindowSizeButton.Content = $"창 크기 {_launch.Width} × {_launch.Height}  ▸";
        WindowSizeButton.Opacity = _launch.Windowed ? 1.0 : 0.45;
        WindowSizeButton.ToolTip = _launch.Windowed
            ? "누를 때마다 다음 창 크기 (이 모니터에 들어가는 크기만)"
            : "[창모드로 실행] 을 켜면 이 크기의 창으로 실행합니다. 끄면 게임 안에서 고른 화면(기본 전체 화면) — 게임 안에서는 Alt+Enter 로도 전환";
    }

    void WindowedCheck_Click(object sender, RoutedEventArgs e)
    {
        _launch.Windowed = WindowedCheck.IsChecked == true;
        LaunchSettings.Save(_launch);
        RefreshWindowMode();
        LauncherEnv.Info($"창모드로 실행: {(_launch.Windowed ? $"켬 ({_launch.Width}×{_launch.Height})" : "끔")}");
    }

    void WindowSize_Click(object sender, RoutedEventArgs e)
    {
        var list = LaunchSettings.FittingSizes();
        int i = list.IndexOf((_launch.Width, _launch.Height));
        var next = list[(i + 1) % list.Count];
        _launch.Width = next.W;
        _launch.Height = next.H;
        if (!_launch.Windowed) { _launch.Windowed = true; WindowedCheck.IsChecked = true; }   // 크기를 고르면 창모드 켬
        LaunchSettings.Save(_launch);
        RefreshWindowMode();
        LauncherEnv.Info($"창모드 창 크기: {next.W}×{next.H}");
    }
}
