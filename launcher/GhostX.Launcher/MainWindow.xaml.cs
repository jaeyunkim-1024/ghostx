using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace GhostX.Launcher;

/// <summary>
/// 런처 창: 로그인 · 가입(이메일 인증) · 로그인 유지 · 서버 상태(/health) · 버전 확인 · 게임 시작.
/// 게임 시작 = 다시 로그인해서 새 액세스 토큰(1시간)을 받은 뒤 `Game\GhostX.exe --gx-token &lt;토큰&gt; -api &lt;apiBase&gt;`
/// (클라 LaunchAuth.LauncherToken · ClientConfig.ApiBase 가 받는 인자 그대로).
/// 실패는 이유를 화면에 보이고 launcher.log 에 남긴다 — 몰래 다른 경로로 대체하지 않는다.
/// </summary>
public partial class MainWindow : Window
{
    sealed class Session
    {
        public string Email = "";
        public string Password = "";
        public string Name = "";
    }

    /// <summary>Unity 플레이어 로그 (ProjectSettings companyName/productName 기준: DefaultCompany/GhostXClient)</summary>
    static readonly string PlayerLogPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow", "DefaultCompany", "GhostXClient", "Player.log");

    readonly LauncherEnv.Config? _cfg;
    readonly LauncherEnv.VersionInfo? _ver;
    readonly string? _setupError;
    readonly LauncherApi? _api;
    readonly DispatcherTimer _healthTimer = new() { Interval = TimeSpan.FromSeconds(15) };
    readonly DispatcherTimer _codeTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    int _codeCooldown;

    LauncherApi.Health? _health;
    string? _healthError;
    Session? _session;
    bool _busy;

    static readonly Brush OkBrush = new SolidColorBrush(Color.FromRgb(0xB6, 0xFF, 0x2E));
    static readonly Brush BadBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0x4D, 0x6A));
    static readonly Brush InfoBrush = new SolidColorBrush(Color.FromRgb(0x19, 0xF0, 0xFF));

    public MainWindow()
    {
        InitializeComponent();

        (_cfg, var cfgErr) = LauncherEnv.LoadConfig();
        (_ver, var verErr) = LauncherEnv.LoadVersion();
        if (cfgErr != null) LauncherEnv.Error(cfgErr);
        if (verErr != null) LauncherEnv.Error(verErr);
        _setupError = cfgErr ?? verErr;
        if (_cfg != null) _api = LauncherApi.Create(_cfg.ApiBase);

        VersionText.Text = _ver != null
            ? $"클라 빌드 {_ver.Build}{(string.IsNullOrEmpty(_ver.Version) ? "" : $" (v{_ver.Version})")} · 프로토콜 {_ver.Protocol}"
            : "클라 버전 정보 없음";
        SiteButton.IsEnabled = _cfg != null && !string.IsNullOrWhiteSpace(_cfg.SiteUrl);

        _healthTimer.Tick += async (_, _) => await RefreshHealthAsync();
        _codeTimer.Tick += (_, _) => TickCodeCooldown();
        Loaded += async (_, _) => await OnLoadedAsync();
    }

    async Task OnLoadedAsync()
    {
        StartTitleVideo();
        UpdateBanner();
        if (_cfg == null)
        {
            LoginButton.IsEnabled = RegisterButton.IsEnabled = SendCodeButton.IsEnabled = false;
            SetStatus(false, "설정 오류 — 위 안내를 확인하세요");
            return;
        }

        var saved = SavedLogin.Load();
        if (saved != null)
        {
            LoginEmail.Text = saved.Email;
            RememberCheck.IsChecked = saved.Remember;
        }
        LoginEmail.Focus();

        await RefreshHealthAsync();
        _healthTimer.Start();

        var pw = saved != null ? SavedLogin.UnprotectPassword(saved) : null;
        if (saved != null && pw != null)
        {
            LoginPassword.Password = pw;
            Say(LoginMsg, "자동 로그인 중…", InfoBrush);
            await DoLoginAsync(saved.Email, pw, remember: true, auto: true);
        }
    }

    // ================= 원작 시작화면 영상 =================

    void StartTitleVideo()
    {
        if (_cfg == null) return;
        var path = LauncherEnv.TitleVideoPath(_cfg);
        if (!File.Exists(path))
        {
            var msg = $"원작 시작화면 영상을 찾지 못했습니다: {path}";
            LauncherEnv.Error(msg);
            VideoNote.Text = msg;
            VideoNote.Visibility = Visibility.Visible;
            return;
        }
        TitleVideo.Source = new Uri(path);
        TitleVideo.Play();
    }

    void TitleVideo_MediaEnded(object sender, RoutedEventArgs e)
    {
        TitleVideo.Position = TimeSpan.Zero;
        TitleVideo.Play();
    }

    void TitleVideo_MediaFailed(object? sender, ExceptionRoutedEventArgs e)
    {
        var msg = $"원작 시작화면 영상을 재생하지 못했습니다: {e.ErrorException?.Message}";
        LauncherEnv.Error(msg);
        VideoNote.Text = msg;
        VideoNote.Visibility = Visibility.Visible;
    }

    // ================= 서버 상태 · 버전 =================

    async Task RefreshHealthAsync()
    {
        if (_api == null) return;
        var r = await _api.HealthAsync();
        if (r.Ok)
        {
            _health = r.Value;
            _healthError = null;
            var h = r.Value!;
            if (h.Status == "ok")
                SetStatus(true, $"서버 정상 · 프로토콜 {h.Protocol} · 데이터 {Short(h.DataVersion)}");
            else
            {
                _healthError = $"서버 DB 오류: {h.Db?.Error ?? h.Status}";
                SetStatus(false, _healthError);
            }
        }
        else
        {
            if (_healthError != r.Message) LauncherEnv.Error($"서버 상태 확인 실패: {r.Message}");
            _health = null;
            _healthError = r.Message;
            SetStatus(false, "서버 연결 안 됨 — " + r.Message);
        }
        UpdateBanner();
    }

    static string Short(string s) => string.IsNullOrEmpty(s) ? "?" : s.Length > 8 ? s[..8] : s;

    bool ProtocolMismatch => _health != null && _ver != null && _health.Protocol != _ver.Protocol;

    void SetStatus(bool ok, string text)
    {
        var c = ok ? Color.FromRgb(0xB6, 0xFF, 0x2E) : Color.FromRgb(0xFF, 0x4D, 0x6A);
        StatusDot.Fill = new SolidColorBrush(c);
        StatusGlow.Color = c;
        StatusText.Text = text;
        StatusText.ToolTip = text;
    }

    void UpdateBanner()
    {
        string? text = null;
        if (_setupError != null) text = _setupError;
        else if (ProtocolMismatch)
            text = $"업데이트가 필요합니다. 설치된 게임은 프로토콜 {_ver!.Protocol}, 서버는 {_health!.Protocol} 입니다.\n" +
                   "[홈페이지] 의 릴리스에서 새 설치 파일(GhostX_Setup.exe)을 받아 덮어 설치해 주세요. (자동 업데이트는 3-3)";
        Banner.Visibility = text != null ? Visibility.Visible : Visibility.Collapsed;
        BannerText.Text = text ?? "";
        StartButton.IsEnabled = !_busy && _setupError == null && !ProtocolMismatch;
    }

    // ================= 로그인 =================

    async void Login_Click(object sender, RoutedEventArgs e)
    {
        var email = InputRules.NormalizeEmail(LoginEmail.Text);
        var pw = LoginPassword.Password;
        if (email.Length == 0) { Say(LoginMsg, "이메일을 입력해 주세요.", BadBrush); LoginEmail.Focus(); return; }
        if (pw.Length == 0) { Say(LoginMsg, "비밀번호를 입력해 주세요.", BadBrush); LoginPassword.Focus(); return; }
        await DoLoginAsync(email, pw, RememberCheck.IsChecked == true, auto: false);
    }

    void LoginPassword_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && LoginButton.IsEnabled) Login_Click(sender, e);
    }

    async Task DoLoginAsync(string email, string pw, bool remember, bool auto)
    {
        if (_api == null || _busy) return;
        SetBusy(true);
        Say(LoginMsg, auto ? "자동 로그인 중…" : "로그인 중…", InfoBrush);
        var r = await _api.LoginAsync(email, pw);
        SetBusy(false);
        if (!r.Ok)
        {
            LauncherEnv.Error($"로그인 실패 ({email}): {r.Message}");
            Say(LoginMsg, (auto ? "자동 로그인 실패: " : "") + r.Message, BadBrush);
            if (auto && r.Status == 401) { SavedLogin.ForgetPassword(); LoginPassword.Clear(); }
            return;
        }
        LauncherEnv.Info($"로그인 성공: {email}");
        SavedLogin.Save(email, remember, pw);
        EnterReady(new Session { Email = email, Password = pw, Name = r.Value!.Name }, "");
    }

    void EnterReady(Session s, string notice)
    {
        _session = s;
        LoginMsg.Text = SignupMsg.Text = "";
        WelcomeText.Text = $"{(string.IsNullOrWhiteSpace(s.Name) ? "요원" : s.Name)} 님, 환영합니다";
        WelcomeEmail.Text = s.Email;
        Say(ReadyMsg, notice, InfoBrush);
        ShowPanel(ReadyPanel);
        UpdateBanner();
    }

    void Logout_Click(object sender, RoutedEventArgs e)
    {
        LauncherEnv.Info($"로그아웃: {_session?.Email}");
        _session = null;
        SavedLogin.ForgetPassword();
        LoginPassword.Clear();
        RememberCheck.IsChecked = false;
        ReadyMsg.Text = "";
        ShowPanel(LoginPanel);
    }

    // ================= 가입 =================

    void ShowSignup_Click(object sender, RoutedEventArgs e)
    {
        if (SignupEmail.Text.Length == 0) SignupEmail.Text = LoginEmail.Text.Trim();
        ShowPanel(SignupPanel);
        SignupEmail.Focus();
    }

    void ShowLogin_Click(object sender, RoutedEventArgs e) => ShowPanel(LoginPanel);

    async void SendCode_Click(object sender, RoutedEventArgs e)
    {
        if (_api == null || _busy) return;
        var email = InputRules.NormalizeEmail(SignupEmail.Text);
        if (InputRules.CheckEmail(email) is { } err) { Say(SignupMsg, err, BadBrush); SignupEmail.Focus(); return; }
        SetBusy(true);
        Say(SignupMsg, "인증 코드를 보내는 중…", InfoBrush);
        var r = await _api.EmailCodeAsync(email);
        SetBusy(false);
        if (!r.Ok)
        {
            LauncherEnv.Error($"인증 코드 요청 실패 ({email}): {r.Message}");
            Say(SignupMsg, r.Message, BadBrush);
            return;
        }
        var min = Math.Max(1, r.Value!.ExpiresInSeconds / 60);
        LauncherEnv.Info($"인증 코드 발송: {email}");
        Say(SignupMsg, $"인증 코드를 보냈습니다. 메일함(스팸함 포함)을 확인해 {min}분 안에 입력해 주세요.", InfoBrush);
        _codeCooldown = 60;   // 서버 AuthEndpoints.ResendSeconds
        TickCodeCooldown();
        _codeTimer.Start();
        SignupCode.Focus();
    }

    void TickCodeCooldown()
    {
        if (_codeCooldown <= 0)
        {
            _codeTimer.Stop();
            SendCodeButton.Content = "다시 받기";
            SendCodeButton.IsEnabled = !_busy && _api != null;
            return;
        }
        SendCodeButton.Content = $"다시 받기 {_codeCooldown}";
        SendCodeButton.IsEnabled = false;
        _codeCooldown--;
    }

    void SignupPassword2_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && RegisterButton.IsEnabled) Register_Click(sender, e);
    }

    async void Register_Click(object sender, RoutedEventArgs e)
    {
        if (_api == null || _busy) return;
        var email = InputRules.NormalizeEmail(SignupEmail.Text);
        var code = SignupCode.Text.Trim();
        var name = SignupName.Text.Trim();
        var pw = SignupPassword.Password;
        var err = InputRules.CheckEmail(email) ?? InputRules.CheckCode(code) ?? InputRules.CheckAccountName(name) ?? InputRules.CheckPassword(pw);
        if (err == null && pw != SignupPassword2.Password) err = "비밀번호 확인이 일치하지 않습니다.";
        if (err != null) { Say(SignupMsg, err, BadBrush); return; }

        SetBusy(true);
        Say(SignupMsg, "가입 중…", InfoBrush);
        var r = await _api.RegisterAsync(email, code, pw, name);
        SetBusy(false);
        if (!r.Ok)
        {
            LauncherEnv.Error($"가입 실패 ({email}): {r.Message}");
            Say(SignupMsg, r.Message, BadBrush);
            return;
        }
        LauncherEnv.Info($"가입 완료: {email}");
        LoginEmail.Text = email;
        SavedLogin.Save(email, RememberCheck.IsChecked == true, pw);
        SignupCode.Clear(); SignupPassword.Clear(); SignupPassword2.Clear();
        EnterReady(new Session { Email = email, Password = pw, Name = r.Value!.Name }, "가입이 완료됐습니다. [게임 시작] 으로 캐릭터를 만들어 보세요.");
    }

    // ================= 게임 시작 =================

    async void Start_Click(object sender, RoutedEventArgs e)
    {
        if (_api == null || _cfg == null || _ver == null || _session == null || _busy) return;
        var exe = LauncherEnv.GameExePath(_cfg);
        if (!File.Exists(exe))
        {
            Fail($"게임 파일이 없습니다: {exe}\n설치 파일로 다시 설치해 주세요.");
            return;
        }
        var procName = Path.GetFileNameWithoutExtension(exe);
        if (Process.GetProcessesByName(procName).Length > 0)
        {
            Fail("게임이 이미 실행 중입니다.");
            return;
        }

        SetBusy(true);
        Say(ReadyMsg, "서버 확인 중…", InfoBrush);
        await RefreshHealthAsync();
        if (_health == null || _healthError != null)
        {
            SetBusy(false);
            Fail("서버에 접속할 수 없어 게임을 시작할 수 없습니다. " + (_healthError ?? ""));
            return;
        }
        if (ProtocolMismatch)
        {
            SetBusy(false);
            Fail("게임 버전이 서버와 다릅니다. 위 안내대로 업데이트해 주세요.");
            return;
        }

        // 액세스 토큰은 1시간짜리라 시작할 때마다 새로 받는다
        Say(ReadyMsg, "로그인 확인 중…", InfoBrush);
        var r = await _api.LoginAsync(_session.Email, _session.Password);
        if (!r.Ok)
        {
            SetBusy(false);
            LauncherEnv.Error($"게임 시작 전 로그인 실패: {r.Message}");
            Fail(r.Message);
            if (r.Status == 401) Logout_Click(sender, e);
            return;
        }

        try
        {
            var psi = new ProcessStartInfo(exe)
            {
                WorkingDirectory = Path.GetDirectoryName(exe)!,
                UseShellExecute = false,
            };
            psi.ArgumentList.Add("--gx-token");
            psi.ArgumentList.Add(r.Value!.AccessToken);
            psi.ArgumentList.Add("-api");
            psi.ArgumentList.Add(_cfg.ApiBase);
            var p = Process.Start(psi) ?? throw new InvalidOperationException("Process.Start 가 null 을 돌려줌");
            var started = DateTime.Now;
            p.EnableRaisingEvents = true;
            p.Exited += (_, _) => Dispatcher.BeginInvoke(() => OnGameExited(p, started));
            LauncherEnv.Info($"게임 실행: {exe} (pid {p.Id}, API {_cfg.ApiBase})");
            Say(ReadyMsg, "게임을 실행했습니다.", InfoBrush);
            WindowState = WindowState.Minimized;
        }
        catch (Exception ex)
        {
            LauncherEnv.Error($"게임 실행 실패: {ex}");
            Fail($"게임을 실행하지 못했습니다: {ex.Message}");
        }
        finally
        {
            SetBusy(false);
        }
    }

    void OnGameExited(Process p, DateTime started)
    {
        int code;
        try { code = p.ExitCode; } catch { code = int.MinValue; }
        var secs = (DateTime.Now - started).TotalSeconds;
        LauncherEnv.Info($"게임 종료 (코드 {code}, {secs:0}초)");
        BringToFront();
        if (code != 0 && secs < 15)
            Fail($"게임이 바로 종료됐습니다 (종료 코드 {code}). 게임 로그: {PlayerLogPath}");
        else
            Say(ReadyMsg, "", InfoBrush);
    }

    // ================= 공용 =================

    void Fail(string message)
    {
        LauncherEnv.Error(message);
        var target = ReadyPanel.Visibility == Visibility.Visible ? ReadyMsg
                   : SignupPanel.Visibility == Visibility.Visible ? SignupMsg : LoginMsg;
        Say(target, message, BadBrush);
    }

    static void Say(System.Windows.Controls.TextBlock t, string text, Brush brush)
    {
        t.Text = text;
        t.Foreground = brush;
    }

    void SetBusy(bool busy)
    {
        _busy = busy;
        LoginButton.IsEnabled = !busy && _api != null;
        RegisterButton.IsEnabled = !busy && _api != null;
        if (_codeCooldown <= 0) SendCodeButton.IsEnabled = !busy && _api != null;
        Cursor = busy ? Cursors.AppStarting : null;
        UpdateBanner();
    }

    void ShowPanel(FrameworkElement panel)
    {
        LoginPanel.Visibility = panel == LoginPanel ? Visibility.Visible : Visibility.Collapsed;
        SignupPanel.Visibility = panel == SignupPanel ? Visibility.Visible : Visibility.Collapsed;
        ReadyPanel.Visibility = panel == ReadyPanel ? Visibility.Visible : Visibility.Collapsed;
    }

    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    void Site_Click(object sender, RoutedEventArgs e)
    {
        var url = _cfg?.SiteUrl ?? "";
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https"))
        {
            Fail($"launcher.json 의 siteUrl 이 올바른 주소가 아닙니다: \"{url}\"");
            return;
        }
        try { Process.Start(new ProcessStartInfo(u.ToString()) { UseShellExecute = true }); }
        catch (Exception ex) { Fail($"홈페이지를 열지 못했습니다: {ex.Message}"); }
    }

    void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Close_Click(object sender, RoutedEventArgs e) => Close();
}
