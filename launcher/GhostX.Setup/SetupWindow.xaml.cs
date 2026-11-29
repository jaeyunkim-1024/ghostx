using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace GhostX.Setup;

/// <summary>설치 · 제거 창 (설치 준비 → 진행 → 완료/오류, 제거 확인 → 진행 → 완료)</summary>
public partial class SetupWindow : Window
{
    public enum Mode { Install, UninstallConfirm, Uninstalling }
    enum After { None, InstallDone, Fail, UninstallConfirm, UninstallDone }

    readonly Mode _mode;
    readonly SetupOptions _o;
    readonly Payload.Info? _payload;
    readonly Installer.PackageInfo? _pkg;
    readonly string _dir;
    After _after;
    bool _busy;
    int _exitCode;

    public SetupWindow(Mode mode, SetupOptions o, Payload.Info? payload, Installer.PackageInfo? pkg, string dir)
    {
        InitializeComponent();
        _mode = mode; _o = o; _payload = payload; _pkg = pkg; _dir = dir;
        Loaded += (_, _) => OnLoaded();
    }

    void OnLoaded()
    {
        switch (_mode)
        {
            case Mode.Install: ShowReady(); break;
            case Mode.UninstallConfirm: ShowUninstallConfirm(); break;
            case Mode.Uninstalling: _ = RunUninstallAsync(); break;
        }
    }

    // ================= 설치 =================

    void ShowReady()
    {
        Title = "GhostX 설치";
        SideVersion.Text = _pkg != null ? $"빌드 {_pkg.Build} · 프로토콜 {_pkg.Protocol}" : "";
        SpaceText.Text = _pkg != null ? $"필요 공간 약 {_pkg.TotalBytes / 1073741824.0:0.0}GB · 파일 {_pkg.FileCount:N0}개" : "";
        if (_o.NoShortcut)
        {
            DesktopCheck.IsChecked = StartMenuCheck.IsChecked = false;
            DesktopCheck.IsEnabled = StartMenuCheck.IsEnabled = false;
        }
        PathBox.Text = _dir;
        Show(PageReady);
        RefreshReady();
    }

    void PathBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) => RefreshReady();

    void RefreshReady()
    {
        if (_mode != Mode.Install || !IsLoaded) return;
        var dir = PathBox.Text.Trim();
        var err = dir.Length == 0 ? "설치 위치를 입력해 주세요." : Installer.CheckTargetDir(dir);
        ReadyError.Text = err ?? "";
        InstallButton.IsEnabled = err == null;

        Installer.Manifest? old = null;
        if (err == null)
        {
            try { old = Installer.ReadManifest(dir); }
            catch (Exception ex) { ReadyError.Text = $"기존 설치 기록을 읽지 못했습니다: {ex.Message}"; }
        }
        var notes = new List<string>();
        if (old != null) notes.Add($"기존 설치(빌드 {old.Build})를 빌드 {_pkg?.Build} 로 업데이트합니다. 로그인 정보는 그대로 유지됩니다.");
        if (_o.NoShortcut) notes.Add("시험 옵션: 바로가기를 만들지 않습니다.");
        if (_o.NoRegister) notes.Add("시험 옵션: Windows 등록(앱 및 기능 · ghostx://)을 하지 않습니다.");
        ReadyNote.Text = string.Join("\n", notes);
        ReadyTitle.Text = old != null ? "업데이트" : "설치 준비";
        InstallButton.Content = old != null ? "업데이트" : "설치";
    }

    void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "GhostX 설치 위치", Multiselect = false };
        var cur = PathBox.Text.Trim();
        if (Directory.Exists(cur)) dlg.InitialDirectory = cur;
        if (dlg.ShowDialog(this) != true) return;
        var picked = dlg.FolderName;
        // 고른 폴더가 GhostX 설치 폴더가 아니면 그 아래 GhostX 폴더에 설치 (일반 폴더를 통째로 쓰지 않게)
        if (!string.Equals(Path.GetFileName(picked), "GhostX", StringComparison.OrdinalIgnoreCase)
            && !File.Exists(Path.Combine(picked, Installer.ManifestName)))
            picked = Path.Combine(picked, "GhostX");
        PathBox.Text = picked;
    }

    async void Install_Click(object sender, RoutedEventArgs e)
    {
        if (_payload == null || _busy) return;
        var dir = Path.GetFullPath(PathBox.Text.Trim());
        var desktop = DesktopCheck.IsChecked == true && !_o.NoShortcut;
        var startMenu = StartMenuCheck.IsChecked == true && !_o.NoShortcut;
        var register = !_o.NoRegister;

        ProgressTitle.Text = InstallButton.Content as string == "업데이트" ? "업데이트 중" : "설치 중";
        Show(PageProgress);
        SetBusy(true);
        var progress = new Progress<(double ratio, string text)>(p => SetProgress(p.ratio, p.text));
        try
        {
            await Task.Run(() => Installer.Install(_payload, dir, desktop, startMenu, register, progress, CancellationToken.None));
            SetBusy(false);
            _after = After.InstallDone;
            ShowResult("설치 완료",
                $"GhostX 가 설치됐습니다.\n위치: {dir}\n\n런처에서 회원가입 · 로그인한 뒤 [게임 시작] 을 누르세요.",
                "GhostX 런처 실행", true, "완료", cancel: false);
            _installedDir = dir;
        }
        catch (Exception ex)
        {
            SetBusy(false);
            SetupLog.Error($"설치 실패: {ex}");
            Fail("설치 실패", ex.Message);
        }
    }

    string? _installedDir;

    // ================= 제거 =================

    void ShowUninstallConfirm()
    {
        Title = "GhostX 제거";
        CaptionText.Text = "GHOST X  UNINSTALL";
        Installer.Manifest? m = null;
        try { m = Installer.ReadManifest(_dir); }
        catch (Exception ex) { Fail("제거할 수 없음", $"설치 기록을 읽지 못했습니다: {ex.Message}"); return; }
        if (m == null) { Fail("제거할 수 없음", $"설치 기록({Installer.ManifestName})이 없습니다: {_dir}"); return; }
        SideVersion.Text = $"빌드 {m.Build} · 프로토콜 {m.Protocol}";
        _after = After.UninstallConfirm;
        ShowResult("GhostX 제거",
            $"설치 위치: {_dir}\n게임 · 런처 · 바로가기 · Windows 등록을 지웁니다.",
            "저장된 로그인 정보와 런처 로그도 지우기", true, "제거", cancel: true);
    }

    async Task RunUninstallAsync()
    {
        Title = "GhostX 제거";
        CaptionText.Text = "GHOST X  UNINSTALL";
        ProgressTitle.Text = "제거 중";
        Show(PageProgress);
        SetBusy(true);
        var progress = new Progress<(double ratio, string text)>(p => SetProgress(p.ratio, p.text));
        try
        {
            await Task.Run(() => Installer.Uninstall(_dir, !_o.NoRegister, _o.PurgeUser, progress));
            SetBusy(false);
            _after = After.UninstallDone;
            ShowResult("제거 완료", "GhostX 를 제거했습니다.", null, false, "닫기", cancel: false);
        }
        catch (Exception ex)
        {
            SetBusy(false);
            SetupLog.Error($"제거 실패: {ex}");
            Fail("제거 실패", ex.Message);
        }
    }

    // ================= 공용 =================

    void Result_Click(object sender, RoutedEventArgs e)
    {
        switch (_after)
        {
            case After.InstallDone:
                if (ResultCheck.IsChecked == true && _installedDir != null)
                {
                    try { App.StartLauncher(_installedDir); }
                    catch (Exception ex) { SetupLog.Error($"런처 실행 실패: {ex.Message}"); Fail("런처 실행 실패", ex.Message); return; }
                }
                Quit(0);
                break;
            case After.UninstallConfirm:
                try
                {
                    App.RelaunchFromTemp(_o, Environment.ProcessPath!, _dir, ResultCheck.IsChecked == true);
                    Quit(0);
                }
                catch (Exception ex)
                {
                    SetupLog.Error($"제거 시작 실패: {ex}");
                    Fail("제거 실패", ex.Message);
                }
                break;
            default:
                Quit(_exitCode);
                break;
        }
    }

    void Fail(string title, string message)
    {
        _after = After.Fail;
        _exitCode = 1;
        ShowResult(title, $"{message}\n\n로그: {SetupLog.PathLog}", null, false, "닫기", cancel: false);
        ResultTitle.Foreground = (System.Windows.Media.Brush)FindResource("ErrorBrush");
    }

    void ShowResult(string title, string text, string? check, bool checkedDefault, string button, bool cancel)
    {
        ResultTitle.Text = title;
        ResultTitle.ClearValue(ForegroundProperty);
        ResultText.Text = text;
        ResultCheck.Visibility = check != null ? Visibility.Visible : Visibility.Collapsed;
        ResultCheck.Content = check;
        ResultCheck.IsChecked = checkedDefault;
        ResultButton.Content = button;
        ResultCancel.Visibility = cancel ? Visibility.Visible : Visibility.Collapsed;
        Show(PageResult);
    }

    void SetProgress(double ratio, string text)
    {
        ratio = Math.Clamp(ratio, 0, 1);
        BarFill.Width = Math.Max(0, (BarHost.ActualWidth - 4) * ratio);
        PercentText.Text = $"{ratio * 100:0}%";
        FileText.Text = text;
    }

    void SetBusy(bool busy)
    {
        _busy = busy;
        CloseButton.IsEnabled = !busy;
    }

    void Show(FrameworkElement page)
    {
        PageReady.Visibility = page == PageReady ? Visibility.Visible : Visibility.Collapsed;
        PageProgress.Visibility = page == PageProgress ? Visibility.Visible : Visibility.Collapsed;
        PageResult.Visibility = page == PageResult ? Visibility.Visible : Visibility.Collapsed;
    }

    void Close_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        Quit(_exitCode);
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (_busy) { e.Cancel = true; return; }   // 설치 · 제거 중에는 닫지 않음 (반쯤 쓴 상태 방지)
        base.OnClosing(e);
    }

    void Quit(int code)
    {
        _exitCode = code;
        Close();
    }

    /// <summary>창이 닫히면(버튼 · Alt+F4) 앱 종료. 임시 제거 프로그램은 스스로 지움</summary>
    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        if (_mode == Mode.Uninstalling) App.ScheduleSelfDelete();
        Application.Current.Shutdown(_exitCode);
    }
}
