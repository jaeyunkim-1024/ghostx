using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace GhostX.Launcher;

/// <summary>
/// 런처 창. 왼쪽 = 전시(ShowcaseView), 오른쪽 = 설치(받은 exe 첫 실행) / 로그인 / 가입 / 게임(받기 · 업데이트 · 시작).
/// 게임: 로그인 뒤 gameSource 의 game_manifest.json 과 설치된 Game\game_manifest.json 을 비교 → 없거나 다르면 바로 받기 시작(이어받기 · 해시 검사).
/// 게임 시작 = 서버 프로토콜 확인 → 다시 로그인해 새 액세스 토큰(1시간) → `Game\GhostX.exe --gx-token &lt;토큰&gt; -api &lt;apiBase&gt;`
/// (클라 LaunchAuth.LauncherToken · ClientConfig.ApiBase 가 받는 인자). 실패는 이유를 화면 · launcher.log 에 — 몰래 대체하지 않음.
/// </summary>
public partial class MainWindow : Window
{
    enum GameState { Unknown, Checking, NeedDownload, Downloading, Ready, Failed, NoMatch }

    sealed class Session
    {
        public string Email = "";
        public string Password = "";
        public string Name = "";
        public string Token = "";            // 피드백 게시판(전시 피드백 W7)용 액세스 토큰 — 1시간짜리라 55분 지나면 다시 로그인
        public DateTime TokenAt;
    }

    ShowcaseView? _showcase;

    /// <summary>전시 「피드백」 탭이 부르는 토큰 (로그인 안 했으면 null, 오래됐으면 저장된 이메일 · 비밀번호로 새로 받음)</summary>
    async Task<string?> FeedbackTokenAsync()
    {
        var s = _session;
        if (s == null || _api == null) return null;
        if (s.Token.Length > 0 && DateTime.UtcNow - s.TokenAt < TimeSpan.FromMinutes(55)) return s.Token;
        var r = await _api.LoginAsync(s.Email, s.Password);
        if (!r.Ok) { LauncherEnv.Error($"피드백 게시판 로그인 갱신 실패: {r.Message}"); return null; }
        s.Token = r.Value!.AccessToken;
        s.TokenAt = DateTime.UtcNow;
        return s.Token;
    }

    /// <summary>Unity 플레이어 로그 (ProjectSettings companyName/productName 기준: DefaultCompany/GhostXClient)</summary>
    static readonly string PlayerLogPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow", "DefaultCompany", "GhostXClient", "Player.log");

    readonly bool _installMode;
    readonly LauncherEnv.Config? _cfg;
    readonly string? _cfgError;
    readonly LauncherApi? _api;
    readonly DispatcherTimer _healthTimer = new() { Interval = TimeSpan.FromSeconds(15) };
    readonly DispatcherTimer _codeTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    int _codeCooldown;

    LauncherApi.Health? _health;
    string? _healthError;
    Session? _session;
    bool _busy;

    GameState _game = GameState.Unknown;
    GameUpdater.Manifest? _remote;
    /// <summary>_remote 를 읽은 game_manifest.json 위치 (GitHub 이면 그 태그의 주소 — ReleaseLocator)</summary>
    string? _remoteSource;
    CancellationTokenSource? _downloadCts;

    static readonly Brush BadBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0x4D, 0x6A));
    static readonly Brush InfoBrush = new SolidColorBrush(Color.FromRgb(0x19, 0xF0, 0xFF));
    static readonly Brush OkBrush = new SolidColorBrush(Color.FromRgb(0xB6, 0xFF, 0x2E));

    public MainWindow(bool installMode)
    {
        InitializeComponent();
        _installMode = installMode;
        (_cfg, _cfgError) = LauncherEnv.LoadConfig();
        if (_cfgError != null) LauncherEnv.Error(_cfgError);
        if (_cfg != null) _api = LauncherApi.Create(_cfg.ApiBase);

        _showcase = new ShowcaseView(ShowcaseHost, NavBar, _api, FeedbackTokenAsync) { ReleaseSource = _cfg?.ReleaseSource };   // 「릴리즈 노트」 탭 (#40) = 같은 GitHub 릴리스
        _healthTimer.Tick += async (_, _) => await RefreshHealthAsync();
        _codeTimer.Tick += (_, _) => TickCodeCooldown();
        Loaded += async (_, _) => await OnLoadedAsync();
        UpdateVersionText();
        InitWindowMode();   // QA 3-2 #23 [창모드로 실행] (MainWindow.WindowMode.cs)
    }

    async Task OnLoadedAsync()
    {
        Banner.Visibility = _cfgError != null ? Visibility.Visible : Visibility.Collapsed;
        BannerText.Text = _cfgError ?? "";

        if (_installMode) { ShowInstall(); }
        else ShowPanel(LoginPanel);

        if (_cfg == null)
        {
            LoginButton.IsEnabled = RegisterButton.IsEnabled = SendCodeButton.IsEnabled = false;
            SetStatus(false, "설정 오류 — 위 안내를 확인하세요");
            return;
        }
        await RefreshHealthAsync();
        _healthTimer.Start();
        if (_installMode) return;
        if (await CheckSelfUpdateAsync()) return;   // 새 런처로 바꿔 다시 실행 중

        var saved = SavedLogin.Load();
        if (saved != null)
        {
            LoginEmail.Text = saved.Email;
            RememberCheck.IsChecked = saved.Remember;
        }
        LoginEmail.Focus();
        var pw = saved != null ? SavedLogin.UnprotectPassword(saved) : null;
        if (saved != null && pw != null)
        {
            LoginPassword.Password = pw;
            await DoLoginAsync(saved.Email, pw, remember: true, auto: true);
        }
    }

    // ================= 설치 (받은 exe 첫 실행) =================

    void ShowInstall()
    {
        ShowPanel(InstallPanel);
        InstallPath.Text = LauncherEnv.InstallDir;
        if (LauncherEnv.Options.NoShortcut)
        {
            DesktopCheck.IsChecked = StartMenuCheck.IsChecked = false;
            DesktopCheck.IsEnabled = StartMenuCheck.IsEnabled = false;
        }
        RefreshInstall();
    }

    void InstallPath_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) => RefreshInstall();

    void RefreshInstall()
    {
        if (!IsLoaded) return;
        var dir = InstallPath.Text.Trim();
        var err = dir.Length == 0 ? "설치 위치를 입력해 주세요." : SelfInstall.CheckTargetDir(dir);
        InstallButton.IsEnabled = err == null && !_busy;
        var old = err == null ? SelfInstall.InstalledVersion(dir) : null;
        InstallTitle.Text = old != null ? "런처 업데이트" : "GhostX 설치";
        InstallButton.Content = old != null ? "업데이트" : "설치";
        var notes = new List<string>();
        if (old != null) notes.Add($"설치된 런처 v{old} 를 v{LauncherEnv.LauncherVersion} 로 바꿉니다. 로그인 정보 · 받은 게임은 그대로.");
        else notes.Add("런처를 설치합니다. 게임 파일은 로그인한 뒤 런처가 받아 설치합니다.");
        if (LauncherEnv.Options.NoRegister) notes.Add("시험 옵션: 앱 및 기능 등록을 하지 않습니다.");
        InstallDesc.Text = string.Join("\n", notes);
        Say(InstallMsg, err ?? "", BadBrush);
    }

    void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "GhostX 설치 위치", Multiselect = false };
        if (dlg.ShowDialog(this) != true) return;
        var picked = dlg.FolderName;
        // 고른 폴더가 GhostX 설치 폴더가 아니면 그 아래 GhostX 폴더에 (일반 폴더를 통째로 쓰지 않게)
        if (!string.Equals(Path.GetFileName(picked), "GhostX", StringComparison.OrdinalIgnoreCase)
            && !File.Exists(Path.Combine(picked, LauncherEnv.InstallRecord)))
            picked = Path.Combine(picked, "GhostX");
        InstallPath.Text = picked;
    }

    async void Install_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var dir = Path.GetFullPath(InstallPath.Text.Trim());
        var desktop = DesktopCheck.IsChecked == true;
        var startMenu = StartMenuCheck.IsChecked == true;
        var register = !LauncherEnv.Options.NoRegister;
        SetBusy(true);
        Say(InstallMsg, "설치 중…", InfoBrush);
        try
        {
            await Task.Run(() => SelfInstall.Install(dir, desktop, startMenu, register));
            Say(InstallMsg, "설치 완료 — 런처를 다시 엽니다.", OkBrush);
            SelfInstall.StartInstalled(dir);
            Application.Current.Shutdown(0);
        }
        catch (Exception ex)
        {
            LauncherEnv.Error($"설치 실패: {ex}");
            Say(InstallMsg, "설치 실패: " + ex.Message, BadBrush);
        }
        finally { SetBusy(false); }
    }

    // ================= 런처 자기 업데이트 =================

    /// <summary>
    /// 시작할 때 최신 릴리스(release.json)의 런처 버전 확인 → 새로우면 받아서 교체하고 다시 실행(true 돌려줌 = 이 창은 곧 닫힘).
    /// 확인 · 받기 실패는 위 띠 · 로그에 이유(404 = 아직 안 올렸거나 비공개 레포 등)를 보이고 지금 런처로 계속.
    /// </summary>
    async Task<bool> CheckSelfUpdateAsync()
    {
        if (_cfg == null || LauncherEnv.Options.NoSelfUpdate || LauncherEnv.Options.Portable || !LauncherEnv.IsInstalledCopy) return false;
        SelfUpdater.Release rel;
        try
        {
            rel = await SelfUpdater.FetchAsync(_cfg.ReleaseSource, CancellationToken.None);
            _release = rel;
        }
        catch (Exception ex)
        {
            LauncherEnv.Error($"런처 업데이트 확인 실패: {ex.Message}");
            ShowBanner("업데이트 정보를 확인하지 못했습니다.\n" + ex.Message);
            return false;
        }
        if (!SelfUpdater.IsNewer(rel)) return false;

        ShowBanner($"새 런처 v{rel.Version} 를 받는 중입니다… (지금 v{LauncherEnv.LauncherVersion})");
        LoginButton.IsEnabled = RegisterButton.IsEnabled = false;
        var progress = new Progress<GameUpdater.Progress>(p =>
        {
            if (p.Total > 0) BannerText.Text = $"새 런처 v{rel.Version} 를 받는 중입니다… {p.Done * 100 / p.Total}%";
        });
        try
        {
            await SelfUpdater.DownloadAndApplyAsync(_cfg.ReleaseSource, rel, Array.Empty<string>(), progress, CancellationToken.None);
            BannerText.Text = $"런처 v{rel.Version} 로 다시 엽니다…";
            ((App)Application.Current).ReleaseSingleInstance();
            Application.Current.Shutdown(0);
            return true;
        }
        catch (Exception ex)
        {
            LauncherEnv.Error($"런처 업데이트 실패: {ex}");
            ShowBanner($"런처 업데이트(v{rel.Version})에 실패해 지금 런처(v{LauncherEnv.LauncherVersion})로 계속합니다.\n{ex.Message}");
            LoginButton.IsEnabled = RegisterButton.IsEnabled = true;
            return false;
        }
    }

    SelfUpdater.Release? _release;

    void ShowBanner(string text)
    {
        Banner.Visibility = Visibility.Visible;
        BannerText.Text = _cfgError != null ? _cfgError + "\n" + text : text;
    }

    // ================= 서버 상태 =================

    async Task RefreshHealthAsync()
    {
        if (_api == null) return;
        var r = await _api.HealthAsync();
        if (r.Ok)
        {
            _health = r.Value;
            _healthError = null;
            var h = r.Value!;
            if (h.Status == "ok") SetStatus(true, $"서버 정상 · 프로토콜 {h.Protocol} · 데이터 {Short(h.DataVersion)}");
            else { _healthError = $"서버 DB 오류: {h.Db?.Error ?? h.Status}"; SetStatus(false, _healthError); }
        }
        else
        {
            if (_healthError != r.Message) LauncherEnv.Error($"서버 상태 확인 실패: {r.Message}");
            _health = null;
            _healthError = r.Message;
            SetStatus(false, "서버 연결 안 됨 — " + r.Message);
        }
    }

    static string Short(string s) => string.IsNullOrEmpty(s) ? "?" : s.Length > 8 ? s[..8] : s;

    void SetStatus(bool ok, string text)
    {
        var c = ok ? Color.FromRgb(0xB6, 0xFF, 0x2E) : Color.FromRgb(0xFF, 0x4D, 0x6A);
        StatusDot.Fill = new SolidColorBrush(c);
        StatusGlow.Color = c;
        StatusText.Text = text;
        StatusText.ToolTip = text;
    }

    void UpdateVersionText()
    {
        var g = GameUpdater.Installed();
        VersionText.Text = $"런처 v{LauncherEnv.LauncherVersion} · 게임 " + (g != null ? $"빌드 {g.Build} (프로토콜 {g.Protocol})" : "미설치");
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
        await EnterReadyAsync(new Session { Email = email, Password = pw, Name = r.Value!.Name, Token = r.Value.AccessToken, TokenAt = DateTime.UtcNow }, "");
    }

    async Task EnterReadyAsync(Session s, string notice)
    {
        _session = s;
        LoginMsg.Text = SignupMsg.Text = "";
        WelcomeText.Text = $"{(string.IsNullOrWhiteSpace(s.Name) ? "요원" : s.Name)} 님, 환영합니다";
        WelcomeEmail.Text = s.Email;
        Say(ReadyMsg, notice, InfoBrush);
        ShowPanel(ReadyPanel);
        _showcase?.SetSignedIn(s.Name);   // 전시 「피드백」 탭 — 로그인 회원 화면으로
        await CheckGameAsync(autoDownload: true);
    }

    void Logout_Click(object sender, RoutedEventArgs e)
    {
        if (_game == GameState.Downloading) { Say(ReadyMsg, "게임을 받는 중입니다. 먼저 받기를 멈춰 주세요.", BadBrush); return; }
        LauncherEnv.Info($"로그아웃: {_session?.Email}");
        _session = null;
        _showcase?.SetSignedIn(null);     // 전시 「피드백」 탭 — 로그인 안내로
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
        SignupInvite.Focus();   // 초대 코드가 첫 칸 (전시 피드백 W10)
    }

    void ShowLogin_Click(object sender, RoutedEventArgs e) => ShowPanel(LoginPanel);

    async void SendCode_Click(object sender, RoutedEventArgs e)
    {
        if (_api == null || _busy) return;
        var email = InputRules.NormalizeEmail(SignupEmail.Text);
        var invite = InputRules.NormalizeInvite(SignupInvite.Text);   // 전시 피드백 W10 — 메일 보내기 전에 서버가 초대 코드 검사
        if (InputRules.CheckInvite(invite) is { } ierr) { Say(SignupMsg, ierr, BadBrush); SignupInvite.Focus(); return; }
        if (InputRules.CheckEmail(email) is { } err) { Say(SignupMsg, err, BadBrush); SignupEmail.Focus(); return; }
        SetBusy(true);
        Say(SignupMsg, "인증 코드를 보내는 중…", InfoBrush);
        var r = await _api.EmailCodeAsync(email, invite);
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
        var invite = InputRules.NormalizeInvite(SignupInvite.Text);
        var err = InputRules.CheckInvite(invite) ?? InputRules.CheckEmail(email) ?? InputRules.CheckCode(code) ?? InputRules.CheckAccountName(name) ?? InputRules.CheckPassword(pw);
        if (err == null && pw != SignupPassword2.Password) err = "비밀번호 확인이 일치하지 않습니다.";
        if (err != null) { Say(SignupMsg, err, BadBrush); return; }

        SetBusy(true);
        Say(SignupMsg, "가입 중…", InfoBrush);
        var r = await _api.RegisterAsync(invite, email, code, pw, name);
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
        await EnterReadyAsync(new Session { Email = email, Password = pw, Name = r.Value!.Name, Token = r.Value.AccessToken, TokenAt = DateTime.UtcNow }, "가입이 완료됐습니다.");
    }

    // ================= 게임 받기 · 업데이트 =================

    async Task CheckGameAsync(bool autoDownload)
    {
        if (_cfg == null) return;
        SetGame(GameState.Checking, "게임 버전 확인 중…");
        try
        {
            _remoteSource = await SelfUpdater.ManifestSourceAsync(_cfg.ReleaseSource, CancellationToken.None);
            _remote = await GameUpdater.FetchAsync(_remoteSource, CancellationToken.None);
        }
        catch (Exception ex)
        {
            LauncherEnv.Error($"게임 정보 확인 실패: {ex.Message}");
            SetGame(GameState.Failed, "게임 정보를 가져오지 못했습니다.");
            Say(ReadyMsg, ex.Message, BadBrush);
            return;
        }
        await RefreshHealthAsync();
        var installed = GameUpdater.Installed();
        int? server = _health?.Protocol;
        bool remoteFits = server == null || _remote.Protocol == server;          // 서버가 꺼져 있으면 받기는 막지 않음 (시작 때 다시 확인)
        bool installedFits = installed != null && (server == null || installed.Protocol == server);

        if (GameUpdater.IsCurrent(installed, _remote))
        {
            if (installedFits) SetGame(GameState.Ready, $"게임 빌드 {installed!.Build} · 최신");
            else NoMatch(server!.Value);
            return;
        }
        if (remoteFits)
        {
            var what = installed == null ? "게임 받기" : $"업데이트 (빌드 {installed.Build} → {_remote.Build})";
            SetGame(GameState.NeedDownload, $"{what} — {_remote.ZipSize / 1073741824.0:0.00}GB");
            if (autoDownload) await DownloadAsync();
            return;
        }
        if (installedFits)
        {
            // 새 게임이 서버보다 먼저 올라옴 → 지금 게임으로 계속, 새 판은 서버 업데이트 뒤 받음
            SetGame(GameState.Ready, $"게임 빌드 {installed!.Build}");
            Say(ReadyMsg, $"새 게임 빌드 {_remote.Build} 는 서버 업데이트가 끝나면 받습니다.", InfoBrush);
            return;
        }
        NoMatch(server!.Value);
    }

    /// <summary>서버 프로토콜과 맞는 게임이 없음 — 서버를 먼저 배포했을 때 / 게임을 먼저 올렸을 때 각각 안내 ([다시 확인])</summary>
    void NoMatch(int server)
    {
        if (_remote!.Protocol < server)
        {
            SetGame(GameState.NoMatch, $"서버가 먼저 업데이트됐습니다 (프로토콜 {server}).");
            Say(ReadyMsg, $"새 게임 파일이 아직 올라오지 않았습니다 (지금 받을 수 있는 빌드 {_remote.Build} · 프로토콜 {_remote.Protocol}). 잠시 뒤 [다시 확인] 을 눌러 주세요.", BadBrush);
        }
        else
        {
            SetGame(GameState.NoMatch, $"서버 업데이트를 기다리는 중입니다 (서버 프로토콜 {server}).");
            Say(ReadyMsg, $"새 게임(빌드 {_remote.Build} · 프로토콜 {_remote.Protocol})이 서버보다 먼저 나왔습니다. 서버 업데이트가 끝나면 [다시 확인] 을 눌러 주세요.", BadBrush);
        }
    }

    async Task DownloadAsync()
    {
        if (_cfg == null || _remote == null) return;
        _downloadCts = new CancellationTokenSource();
        SetGame(GameState.Downloading, $"게임 빌드 {_remote.Build} 받는 중");
        ReadyMsg.Text = "";
        var progress = new Progress<GameUpdater.Progress>(OnProgress);
        try
        {
            // 확인 때 본 그 릴리스에서 받음 (그 사이 새 릴리스가 올라와도 manifest 와 조각이 섞이지 않게)
            await GameUpdater.InstallAsync(_remoteSource ?? await SelfUpdater.ManifestSourceAsync(_cfg.ReleaseSource, CancellationToken.None), _remote, progress, _downloadCts.Token);
            UpdateVersionText();
            SetGame(GameState.Ready, $"게임 빌드 {_remote.Build} 설치 완료");
            Say(ReadyMsg, "[게임 시작] 을 누르세요.", OkBrush);
        }
        catch (OperationCanceledException)
        {
            LauncherEnv.Info("게임 받기 멈춤 (다음에 이어받기)");
            SetGame(GameState.NeedDownload, "받기를 멈췄습니다 — 다시 누르면 이어받습니다.");
        }
        catch (Exception ex)
        {
            LauncherEnv.Error($"게임 받기 · 설치 실패: {ex}");
            SetGame(GameState.Failed, "게임을 받지 못했습니다.");
            Say(ReadyMsg, ex.Message, BadBrush);
        }
        finally
        {
            _downloadCts?.Dispose();
            _downloadCts = null;
        }
    }

    void OnProgress(GameUpdater.Progress p)
    {
        var ratio = p.Total > 0 ? Math.Clamp((double)p.Done / p.Total, 0, 1) : 0;
        BarFill.Width = Math.Max(0, (BarHost.ActualWidth - 4) * ratio);
        PercentText.Text = $"{ratio * 100:0}%";
        DownloadDetail.Text = p.Stage switch
        {
            "받기" => $"받는 중 {p.Done / 1048576.0:0} / {p.Total / 1048576.0:0} MB · {p.BytesPerSec / 1048576.0:0.0} MB/s",
            "확인" => $"파일 검사 중 · {p.Detail}",
            "설치" => $"설치 중 · {p.Detail}",
            _ => p.Detail,
        };
        CancelDownloadButton.Visibility = p.Stage == "받기" ? Visibility.Visible : Visibility.Collapsed;
    }

    void CancelDownload_Click(object sender, RoutedEventArgs e) => _downloadCts?.Cancel();

    void SetGame(GameState s, string status)
    {
        _game = s;
        GameStatus.Text = status;
        GameStatus.Foreground = s is GameState.Failed or GameState.NoMatch ? BadBrush : s == GameState.Ready ? OkBrush : (Brush)FindResource("Text");
        DownloadBox.Visibility = s == GameState.Downloading ? Visibility.Visible : Visibility.Collapsed;
        if (s == GameState.Downloading) { BarFill.Width = 0; PercentText.Text = "0%"; DownloadDetail.Text = ""; }
        StartButton.Content = s switch
        {
            GameState.Ready => "게임 시작",
            GameState.NeedDownload => GameUpdater.Installed() == null ? "게임 받기" : "업데이트",
            GameState.Downloading => "받는 중…",
            GameState.Checking => "확인 중…",
            _ => "다시 확인",
        };
        StartButton.IsEnabled = !_busy && s is not (GameState.Downloading or GameState.Checking);
    }

    // ================= 게임 시작 =================

    async void Start_Click(object sender, RoutedEventArgs e)
    {
        switch (_game)
        {
            case GameState.NeedDownload: await DownloadAsync(); return;
            case GameState.Failed:
            case GameState.NoMatch:
            case GameState.Unknown: await RefreshHealthAsync(); await CheckGameAsync(autoDownload: true); return;
            case GameState.Ready: break;
            default: return;
        }
        if (_api == null || _cfg == null || _session == null || _busy) return;
        var exe = LauncherEnv.GameExe;
        var installed = GameUpdater.Installed();
        if (installed == null || !File.Exists(exe)) { await CheckGameAsync(autoDownload: false); return; }
        if (Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)).Length > 0) { Fail("게임이 이미 실행 중입니다."); return; }

        SetBusy(true);
        Say(ReadyMsg, "서버 확인 중…", InfoBrush);
        await RefreshHealthAsync();
        if (_health == null || _healthError != null)
        {
            SetBusy(false);
            Fail("서버에 접속할 수 없어 게임을 시작할 수 없습니다. " + (_healthError ?? ""));
            return;
        }
        if (installed.Protocol != _health.Protocol)
        {
            SetBusy(false);
            Say(ReadyMsg, $"게임 버전(프로토콜 {installed.Protocol})이 서버({_health.Protocol})와 다릅니다 — 새 판을 확인합니다.", BadBrush);
            await CheckGameAsync(autoDownload: true);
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
            var psi = new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe)!, UseShellExecute = false };
            psi.ArgumentList.Add("--gx-token");
            psi.ArgumentList.Add(r.Value!.AccessToken);
            psi.ArgumentList.Add("-api");
            psi.ArgumentList.Add(_cfg.ApiBase);
            var screenArgs = LaunchSettings.GameArgs(_launch).ToList();   // QA 3-2 #23 창모드로 실행 → Unity 화면 인자 (그 실행은 인자 우선)
            foreach (var a in screenArgs) psi.ArgumentList.Add(a);
            var p = Process.Start(psi) ?? throw new InvalidOperationException("Process.Start 가 null 을 돌려줌");
            var started = DateTime.Now;
            p.EnableRaisingEvents = true;
            p.Exited += (_, _) => Dispatcher.BeginInvoke(() => OnGameExited(p, started));
            LauncherEnv.Info($"게임 실행: {exe} (pid {p.Id}, 빌드 {installed.Build}, API {_cfg.ApiBase}, 화면 {(screenArgs.Count > 0 ? string.Join(' ', screenArgs) : "게임 저장값")})");
            Say(ReadyMsg, "게임을 실행했습니다.", InfoBrush);
            WindowState = WindowState.Minimized;
        }
        catch (Exception ex)
        {
            LauncherEnv.Error($"게임 실행 실패: {ex}");
            Fail($"게임을 실행하지 못했습니다: {ex.Message}");
        }
        finally { SetBusy(false); }
    }

    void OnGameExited(Process p, DateTime started)
    {
        int code;
        try { code = p.ExitCode; } catch { code = int.MinValue; }
        var secs = (DateTime.Now - started).TotalSeconds;
        LauncherEnv.Info($"게임 종료 (코드 {code}, {secs:0}초)");
        BringToFront();
        if (code != 0 && secs < 15) Fail($"게임이 바로 종료됐습니다 (종료 코드 {code}). 게임 로그: {PlayerLogPath}");
        else Say(ReadyMsg, "", InfoBrush);
    }

    // ================= 공용 =================

    void Fail(string message)
    {
        LauncherEnv.Error(message);
        var target = ReadyPanel.Visibility == Visibility.Visible ? ReadyMsg
                   : SignupPanel.Visibility == Visibility.Visible ? SignupMsg
                   : InstallPanel.Visibility == Visibility.Visible ? InstallMsg : LoginMsg;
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
        InstallButton.IsEnabled = !busy;
        StartButton.IsEnabled = !busy && _game is not (GameState.Downloading or GameState.Checking);
        Cursor = busy ? Cursors.AppStarting : null;
    }

    void ShowPanel(FrameworkElement panel)
    {
        foreach (var p in new FrameworkElement[] { InstallPanel, LoginPanel, SignupPanel, ReadyPanel })
            p.Visibility = p == panel ? Visibility.Visible : Visibility.Collapsed;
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

    void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Close_Click(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (_game == GameState.Downloading)
        {
            var ok = MessageBox.Show(this, "게임을 받는 중입니다. 닫으면 다음에 실행할 때 이어받습니다.\n닫을까요?", "GhostX 런처", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (ok != MessageBoxResult.Yes) { e.Cancel = true; return; }
            _downloadCts?.Cancel();
        }
        base.OnClosing(e);
    }
}
