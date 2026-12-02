using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shell;
using System.Windows.Threading;

namespace GhostX.Launcher;

/// <summary>
/// 런처 왼쪽 전시 영역 — 홈(대문 키 비주얼 · 카피라이트 · 바로 가기 · 조작 키 · 1차/2차) · 요괴병기 도감(W9) · 요괴병기 합성표(검색 · 계열 필터 · 합성/생성)
/// · 대략적인 스토리 · 재화 · 상점(W8) · 실행 사양(QA 3-1 #2) · 피드백 게시판(W7 — 로그인 회원, ShowcaseView.Feedback.cs).
/// 전시 피드백 W1 · W2 · W4 · W5(2026-11-29): 특징 카드 · 원작과 다른 점 탭 · 지표 줄 삭제, 글꼴은 인게임과 같은 도현체 하나(영문 장식 글꼴 없음).
/// 전시 피드백 W6: 글자 크기 = 아래 숫자 × FontScale(1.25) — 코드의 크기 숫자는 예전 기준값 그대로 두고 Fs() 로 한 번에 키움 (비율 유지).
/// 화면을 바꾸면 로컬 HTML 미리보기 생성기 tools/site/gen_showcase_preview.py 의 같은 함수도 같이 고칠 것 (같은 FS 배율).
/// 내용은 Showcase(showcase.json, tools/site/gen_showcase.py 생성)를 그대로 그린다. 표 · 카드 위주라 화면은 코드로 만든다.
/// 화면 = 밝은 테마(흰 바탕 · 진한 글자, QA 3-2 #22 — 처음 만든 HTML 전시 페이지 라이트 모드 계열). 색은 App.xaml S* 키만 쓴다.
/// 어두운 그림(대문 키 비주얼 · 합성표/스토리 머리 · 바로 가기 그림)과 원작 아이콘은 그대로 둔다.
/// </summary>
public sealed partial class ShowcaseView
{
    /// <summary>전시 글자 배율 (전시 피드백 W6 — 지금보다 확실히 크게, 비율 유지). HTML 미리보기 FS 와 같은 값</summary>
    public const double FontScale = 1.25;
    /// <summary>기준 크기 → 실제 글자 크기 (JS Math.round 와 같은 반올림)</summary>
    public static double Fs(double size) => Math.Round(size * FontScale, MidpointRounding.AwayFromZero);

    readonly Grid _host;
    readonly Showcase? _d;
    readonly string? _error;
    static readonly string[] TabNames = { "홈", "도감", "요괴병기 합성표", "대략적인 스토리", "재화 · 상점", "실행 사양", "피드백", "공지사항", "릴리즈 노트" };
    const int TabDogam = 1, TabCombine = 2, TabStory = 3, TabShops = 4, TabSpecs = 5, TabFeedback = 6;
    const int TabNotice = 7, TabRelease = 8;   // #40 (2026-12-01) — ShowcaseView.Notice.cs · ShowcaseView.Releases.cs
    readonly UIElement?[] _pages = new UIElement?[TabNames.Length];
    readonly List<RadioButton> _tabs = new();
    int _current = -1;

    // 합성표 상태
    StackPanel? _combineList;
    TextBlock? _combineCount;
    string _query = "";
    string _family = "";
    bool _createMode;

    public ShowcaseView(Grid host, Panel nav, LauncherApi? api, Func<Task<string?>> token)
    {
        _host = host;
        _api = api;
        _token = token;
        (_d, _error) = Showcase.Load();
        if (_error != null) LauncherEnv.Error(_error);
        for (int i = 0; i < TabNames.Length; i++)
        {
            int idx = i;
            var tab = new RadioButton { Content = TabNames[i], GroupName = "nav", Style = Res<Style>("NavTab"), Height = 40 };
            WindowChrome.SetIsHitTestVisibleInChrome(tab, true);
            tab.Checked += (_, _) => Show(idx);
            _tabs.Add(tab);
            nav.Children.Add(tab);
        }
        _tabs[0].IsChecked = true;
    }

    public void Show(int i)
    {
        if (_tabs[i].IsChecked != true) { _tabs[i].IsChecked = true; return; }
        _pages[i] ??= _d == null ? ErrorPage() : i switch
        {
            0 => BuildHome(),
            TabDogam => BuildDogam(),
            TabCombine => BuildCombine(),
            TabStory => BuildStory(),
            TabShops => BuildShops(),
            TabFeedback => BuildFeedback(),
            TabNotice => BuildNotice(),
            TabRelease => BuildReleases(),
            _ => BuildSpecs(),
        };
        _current = i;
        _host.Children.Clear();
        _host.Children.Add(_pages[i]!);
        if (_pages[i] is ScrollViewer sv) sv.ScrollToTop();
    }

    /// <summary>탭 화면을 버리고 다시 만들어 보여 줌 (합성표 검색어 넘기기 · 로그인 바뀜)</summary>
    void Rebuild(int i)
    {
        _pages[i] = null;
        if (_current == i) { _current = -1; Show(i); }
        else Show(i);
    }

    // ================================================================ 공용

    static T Res<T>(string key) => (T)Application.Current.FindResource(key);
    static Brush B(string key) => Res<Brush>(key);
    static FontFamily Font => Res<FontFamily>("GxFont");
    // 전시 영역 = 밝은 테마(QA 3-2 #22): 색은 App.xaml 의 S* 키(흰 바탕 대비 4.5:1 이상). 대문 키 비주얼 위 글자만 어두운 테마 키(Text · Lime · Muted).
    static Brush Orange => B("SOrange");
    static Brush CardBg => B("SPage");
    static Brush FieldBg => B("SSub");
    static Brush HeadBg => B("SHead");
    static Brush ZebraBg => B("SSub");

    /// <summary>글자 (size = 기준 크기 → Fs 배율, 줄 높이 = 실제 크기 × 1.5)</summary>
    static TextBlock Text(string s, double size = 15, string brush = "SInk", bool wrap = true) => new()
    {
        Text = s,
        FontSize = Fs(size),
        Foreground = B(brush),
        FontFamily = Font,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
        LineHeight = Math.Round(Fs(size) * 1.5, MidpointRounding.AwayFromZero),
    };

    /// <summary>줄 높이 없이 한 줄 글자 (라벨 · 숫자)</summary>
    static TextBlock Label(string s, double size, string brush) => new() { Text = s, FontFamily = Font, FontSize = Fs(size), Foreground = B(brush) };

    // 단 머리 작은 영문 줄 — 인게임 글꼴(도현체) 13
    static TextBlock Kicker(string s, string brush = "SCyan") => new() { Text = s, FontFamily = Font, FontSize = Fs(13), Foreground = B(brush), Margin = new Thickness(0, 0, 0, 2) };

    static StackPanel SectionTitle(string kicker, string title, double top = 30)
    {
        var p = new StackPanel { Margin = new Thickness(0, top, 0, 14) };
        p.Children.Add(Kicker(kicker));
        p.Children.Add(Text(title, 26));
        p.Children.Add(new Border { Height = 3, Width = 56, HorizontalAlignment = HorizontalAlignment.Left, Background = B("SCyan"), Margin = new Thickness(0, 6, 0, 0) });
        return p;
    }

    /// <summary>상세 화면 안 작은 머리 (아래 옅은 선)</summary>
    static Border SubHead(string title, double top = 22) => new()
    {
        BorderBrush = B("SLine"), BorderThickness = new Thickness(0, 0, 0, 1), Margin = new Thickness(0, top, 0, 10), Padding = new Thickness(0, 0, 0, 6),
        Child = Text(title, 17, "SInk"),
    };

    static ScrollViewer Scroll(UIElement content) => new()
    {
        Content = content,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        Focusable = false,
    };

    static Image? Img(string rel, double width = double.NaN, double height = double.NaN)
    {
        var src = Showcase.Image(rel);
        if (src == null) return null;
        var img = new Image { Source = src, Stretch = Stretch.Uniform };
        if (!double.IsNaN(width)) img.Width = width;
        if (!double.IsNaN(height)) img.Height = height;
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        return img;
    }

    /// <summary>그림이 없으면 몰래 비우지 않고 빨간 글자로 표시</summary>
    static UIElement ImgOrMissing(string rel, double width = double.NaN, double height = double.NaN) =>
        (UIElement?)Img(rel, width, height) ?? Text($"그림 없음: {rel}", 11, "SError");

    static Border Card(UIElement child, Thickness? margin = null, Brush? border = null) => new()
    {
        Background = CardBg,
        BorderBrush = border ?? B("SLine"),
        BorderThickness = new Thickness(1),
        Padding = new Thickness(16, 14, 16, 14),
        Margin = margin ?? new Thickness(0, 0, 0, 10),
        Child = child,
    };

    static void Hover(Border c)
    {
        var normal = c.BorderBrush;
        c.Cursor = Cursors.Hand;
        c.MouseEnter += (_, _) => c.BorderBrush = B("SCyan");   // 흰 바탕에서 보이는 진한 청록
        c.MouseLeave += (_, _) => c.BorderBrush = normal;
    }

    /// <summary>목록 카드 재사용 (12-02 검색창 멈춤 수정) — 검색 · 칩을 바꿀 때마다 카드(그림 · 글자)를 새로 만들지 않고 처음 만든 것을 다시 붙임.
    /// 키 = showcase.json 항목 객체(참조 비교). 모양은 처음 만든 그대로, 올려 둔 채 떠난 테두리 색만 평소 색으로 되돌림</summary>
    readonly Dictionary<object, Border> _cardCache = new(ReferenceEqualityComparer.Instance);

    Border CachedCard(object key, Func<Border> make, Dictionary<object, Border>? cache = null)
    {
        cache ??= _cardCache;
        if (!cache.TryGetValue(key, out var c)) { c = make(); cache[key] = c; return c; }
        if (c.Parent is Panel old) old.Children.Remove(c);
        c.BorderBrush = B("SLine");   // Hover 로 청록이 된 채 목록에서 빠졌을 수 있음 (목록 카드는 모두 SLine 테두리)
        return c;
    }

    /// <summary>목록을 다시 그리기 전에 지난 목록 판을 비워 재사용 카드를 떼어 둠 (한 장씩 Remove 하면 느림)</summary>
    static void ReleaseList(ContentControl body)
    {
        if (body.Content is ScrollViewer { Content: Panel old }) old.Children.Clear();
    }

    static void Add(Grid g, UIElement e, int col, int row = 0) { Grid.SetColumn(e, col); Grid.SetRow(e, row); g.Children.Add(e); }

    static Button LinkButton(string text, Action click, Thickness? margin = null)
    {
        var b = new Button { Style = Res<Style>("SLinkButton"), Content = text, HorizontalAlignment = HorizontalAlignment.Left, Margin = margin ?? new Thickness(0) };
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>검색 디바운스 — 마지막 글자 입력 뒤 이만큼 쉬면 한 번만 검색 (12-02 검색창 멈춤 수정)</summary>
    static readonly TimeSpan SearchDebounce = TimeSpan.FromMilliseconds(220);

    /// <summary>검색창 + 안내 글자 (합성표 · 도감 · 상점 공용).
    /// 12-02: 예전엔 글자 하나(한글은 조합 중 ㄱ→가→각 마다)마다 결과 목록 카드를 전부 다시 만들어(몬스터 482장 · 상점 200줄) UI 스레드가 멈췄음.
    /// → 마지막 입력 뒤 220ms 쉬면 한 번만 검색, 엔터는 바로 검색. 안내 글자 숨김은 바로 (매칭 규칙 · 결과는 그대로)</summary>
    static Grid SearchBox(string hintText, string initial, Action<string> changed)
    {
        var search = new TextBox { Style = Res<Style>("SBox"), Height = 38, Margin = new Thickness(10, 0, 0, 0) };
        var hint = new TextBlock { Text = hintText, FontFamily = Font, FontSize = Fs(14), Foreground = B("SMuted"), IsHitTestVisible = false, Margin = new Thickness(22, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        search.Text = initial;
        hint.Visibility = initial.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = SearchDebounce };
        void Fire()
        {
            timer.Stop();
            var q = search.Text.Trim();
            try { changed(q); }
            catch (Exception ex)
            {
                LauncherEnv.Error($"전시 검색 처리 실패 (검색창 「{hintText}」, 검색어 「{q}」): {ex}");
                throw;
            }
        }
        timer.Tick += (_, _) => Fire();
        search.TextChanged += (_, _) =>
        {
            hint.Visibility = search.Text.Trim().Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            timer.Stop();
            timer.Start();   // 다시 입력하면 기다림을 처음부터
        };
        search.KeyDown += (_, e) => { if (e.Key == Key.Enter && timer.IsEnabled) { e.Handled = true; Fire(); } };   // 엔터 = 기다리지 않고 바로
        search.Unloaded += (_, _) => { if (timer.IsEnabled) Fire(); };   // 기다리는 중 탭을 바꿔도 친 글자와 결과가 어긋나지 않게 바로 반영
        var sg = new Grid();
        sg.Children.Add(search);
        sg.Children.Add(hint);
        return sg;
    }

    UIElement ErrorPage()
    {
        var p = new StackPanel { Margin = new Thickness(40), VerticalAlignment = VerticalAlignment.Center };
        p.Children.Add(Text("전시 내용을 불러오지 못했습니다", 22, "SError"));
        p.Children.Add(Text(_error ?? "", 14, "SMuted"));
        return p;
    }

    // ================================================================ 홈

    UIElement BuildHome()
    {
        var h = _d!.Hero;
        var root = new StackPanel();

        // ---- 대문: 키 비주얼(launcher_hero.png, 글자 없는 판) + 제목 · 카피라이트
        var hero = new Grid { Height = 560, ClipToBounds = true };
        var src = Showcase.Image(h.Image);
        if (src != null)
            hero.Background = new ImageBrush(src) { Stretch = Stretch.UniformToFill, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top };
        else
            hero.Children.Add(Text($"그림 없음: {h.Image}", 13, "SError"));
        hero.Children.Add(new Border
        {
            IsHitTestVisible = false,
            Background = new LinearGradientBrush(new GradientStopCollection
            {
                new(Color.FromArgb(0x00, 0x05, 0x07, 0x0C), 0.45),
                new(Color.FromArgb(0xF2, 0x05, 0x07, 0x0C), 1.0),
            }, 90),
        });
        var over = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(40, 0, 40, 26) };
        // 대문은 어두운 키 비주얼 그림 그대로 → 위 글자는 어두운 테마 색(흰 글자 · 라임)
        var title = new TextBlock { FontFamily = Font, FontSize = Fs(46), Foreground = B("Text"), TextWrapping = TextWrapping.Wrap };
        // 원작 문구 "요괴병기와 합체하라" 의 '합체' 강조 (WEB 대문 그림과 같은 표현)
        var idx = h.Title.IndexOf("합체", StringComparison.Ordinal);
        if (idx >= 0)
        {
            title.Inlines.Add(new Run(h.Title[..idx]));
            title.Inlines.Add(new Run("합체") { Foreground = B("Lime") });
            title.Inlines.Add(new Run(h.Title[(idx + 2)..]));
        }
        else title.Text = h.Title;
        title.Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 16, ShadowDepth = 0, Opacity = 0.9 };
        over.Children.Add(title);
        // 소개 줄(lead)은 QA 3-1 #5 로 생성기에서 지움 — 비어 있으면 자리를 만들지 않음
        if (!string.IsNullOrWhiteSpace(h.Lead))
        {
            var lead = Text(h.Lead, 16, "Text"); lead.Margin = new Thickness(0, 8, 0, 0); lead.Opacity = 0.85; lead.MaxWidth = 700; lead.HorizontalAlignment = HorizontalAlignment.Left;
            over.Children.Add(lead);
        }
        // 지표 줄 자리 = 카피라이트 한 줄 (전시 피드백 W4) — 제작자 표기(사용자 문구 그대로) + 원작 권리 표기, 작은 글자
        if (!string.IsNullOrWhiteSpace(h.Copyright) || !string.IsNullOrWhiteSpace(h.CopyrightNote))
        {
            var cr = new TextBlock { FontFamily = Font, FontSize = Fs(13), Foreground = B("Text"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, string.IsNullOrWhiteSpace(h.Lead) ? 12 : 18, 0, 0) };
            if (!string.IsNullOrWhiteSpace(h.Copyright)) cr.Inlines.Add(new Run(h.Copyright));
            if (!string.IsNullOrWhiteSpace(h.CopyrightNote))
                cr.Inlines.Add(new Run((cr.Inlines.Count > 0 ? "   ·   " : "") + h.CopyrightNote) { Foreground = B("Muted") });
            over.Children.Add(cr);
        }
        hero.Children.Add(over);
        root.Children.Add(hero);

        var body = new StackPanel { Margin = new Thickness(36, 0, 36, 32) };
        if (!string.IsNullOrWhiteSpace(h.About))
        {
            body.Children.Add(SectionTitle("ABOUT", "고스트X 리메이크"));
            body.Children.Add(Text(h.About, 15, "SInk2"));
        }

        // ---- 바로 가기 (합성표 · 스토리 안내 그림) — 특징 카드(FEATURES)는 전시 피드백 W1 로 삭제, 대문 바로 아래 (위 여백 30 = 단 제목과 같은 간격)
        var tiles = new UniformGrid { Columns = 2, Margin = new Thickness(-5, 30, -5, 0) };
        foreach (var (key, tab) in new[] { ("combine", TabCombine), ("story", TabStory) })
        {
            if (!h.Tiles.TryGetValue(key, out var rel)) continue;
            // 그림 자체에 테두리 · 잘린 모서리가 있어 평소엔 선 없음(흰 바탕에 네모 선이 모서리 밖으로 보이지 않게), 올리면 청록 선
            var c = new Border { BorderBrush = Brushes.Transparent, BorderThickness = new Thickness(1), Margin = new Thickness(5, 0, 5, 0), Child = ImgOrMissing(rel) };
            Hover(c);
            c.MouseLeftButtonUp += (_, _) => Show(tab);
            tiles.Children.Add(c);
        }
        if (tiles.Children.Count > 0) body.Children.Add(tiles);

        // ---- 조작 키
        if (h.Keys.Count > 0)
        {
            body.Children.Add(SectionTitle("CONTROLS", "조작 키"));
            var keys = new WrapPanel();
            foreach (var k in h.Keys)
            {
                var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 18, 10), Width = 370 };
                sp.Children.Add(KeyCap(k.Name, 15));
                var a = Text(k.Action, 14, "SInk"); a.VerticalAlignment = VerticalAlignment.Center; a.Margin = new Thickness(12, 0, 0, 0);
                sp.Children.Add(a);
                keys.Children.Add(sp);
            }
            body.Children.Add(keys);
        }

        // ---- 1차 · 2차
        if (_d.Phases.Count > 0)
        {
            body.Children.Add(SectionTitle("ROADMAP", "1차 · 2차"));
            var grid = new UniformGrid { Columns = _d.Phases.Count, Margin = new Thickness(-5, 0, -5, 0) };
            for (int i = 0; i < _d.Phases.Count; i++)
            {
                var ph = _d.Phases[i];
                var sp = new StackPanel();
                sp.Children.Add(Kicker(ph.Level, i == 0 ? "SLime" : "SMagenta"));
                sp.Children.Add(Text(ph.Name, 20));
                sp.Children.Add(Text(ph.Content, 15, "SInk"));
                var sc = Text(ph.Scale, 13, "SMuted"); sc.Margin = new Thickness(0, 6, 0, 0); sp.Children.Add(sc);
                if (!string.IsNullOrWhiteSpace(ph.Note)) { var n = Text(ph.Note, 12, "SMuted"); n.Margin = new Thickness(0, 6, 0, 0); sp.Children.Add(n); }
                grid.Children.Add(Card(sp, new Thickness(5, 0, 5, 10), i == 0 ? B("SLime") : null));
            }
            body.Children.Add(grid);
        }
        root.Children.Add(body);
        return Scroll(root);
    }

    /// <summary>키캡: 밝은 회색 칸 + 진한 글자, 아래 테두리 두껍게(눌리는 키 모양)</summary>
    static Border KeyCap(string key, double size) => new()
    {
        MinWidth = 64, Padding = new Thickness(10, 4, 10, 4), BorderBrush = B("SEdge"), BorderThickness = new Thickness(1, 1, 1, 3), VerticalAlignment = VerticalAlignment.Center,
        Background = FieldBg, Child = new TextBlock { Text = key, FontFamily = Font, FontSize = Fs(size), Foreground = B("SInk"), HorizontalAlignment = HorizontalAlignment.Center },
    };

    // ================================================================ 합성표

    /// <summary>합성표로 가서 이 이름으로 찾기 (도감 상세 → 합성표 링크)</summary>
    void OpenCombine(string query, bool create)
    {
        _query = query;
        _createMode = create;
        _family = "";
        Rebuild(TabCombine);
    }

    UIElement BuildCombine()
    {
        var root = new DockPanel();
        var top = new StackPanel { Margin = new Thickness(24, 14, 24, 6) };
        DockPanel.SetDock(top, Dock.Top);
        var header = _d!.Hero.Headers.TryGetValue("combine", out var hc) ? Img(hc) : null;
        if (header != null) { header.MaxHeight = 140; header.HorizontalAlignment = HorizontalAlignment.Left; top.Children.Add(header); }
        else top.Children.Add(SectionTitle("YOKAI WEAPON · COMBINE", "요괴병기 합성표", 4));

        // 도구줄: 합성/생성 · 검색 · 개수
        var bar = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        var modes = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (label, create) in new[] { ($"합성 {_d.Combine.Count}", false), ($"생성 {_d.Create.Count}", true) })
        {
            var rb = new RadioButton { Content = label, GroupName = "cmode", Style = Res<Style>("Chip"), IsChecked = create == _createMode, Margin = new Thickness(0, 0, 6, 0) };
            rb.Checked += (_, _) => { _createMode = create; RefreshCombine(); };
            modes.Children.Add(rb);
        }
        DockPanel.SetDock(modes, Dock.Left);
        bar.Children.Add(modes);
        _combineCount = new TextBlock { FontFamily = Font, FontSize = Fs(13), Foreground = B("SMuted"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), MinWidth = 44 };
        DockPanel.SetDock(_combineCount, Dock.Right);
        bar.Children.Add(_combineCount);
        bar.Children.Add(SearchBox("요괴병기 · 재료 이름으로 찾기", _query, q => { _query = q; RefreshCombine(); }));
        top.Children.Add(bar);

        var fams = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        var all = new RadioButton { Content = "전체 계열", GroupName = "cfam", Style = Res<Style>("Chip"), IsChecked = _family.Length == 0 };
        all.Checked += (_, _) => { _family = ""; RefreshCombine(); };
        fams.Children.Add(all);
        foreach (var f in _d.Families)
        {
            var id = f.Id;
            var rb = new RadioButton { Content = f.Name, GroupName = "cfam", Style = Res<Style>("Chip"), IsChecked = _family == id };
            rb.Checked += (_, _) => { _family = id; RefreshCombine(); };
            fams.Children.Add(rb);
        }
        top.Children.Add(fams);
        root.Children.Add(top);

        _combineList = new StackPanel { Margin = new Thickness(24, 4, 24, 24) };
        root.Children.Add(Scroll(_combineList));
        RefreshCombine();
        return root;
    }

    bool Match(IEnumerable<string> names) =>
        _query.Length == 0 || names.Any(n => n.Contains(_query, StringComparison.OrdinalIgnoreCase));

    string FamilyName(string id) => _d!.Families.FirstOrDefault(f => f.Id == id)?.Name ?? "";

    void RefreshCombine()
    {
        if (_combineList == null) return;
        _combineList.Children.Clear();
        int shown = 0;
        if (!_createMode)
        {
            foreach (var r in _d!.Combine)
            {
                if (_family.Length > 0 && r.Result.Family != _family) continue;
                if (!Match(new[] { r.A.Name, r.B.Name, r.Result.Name })) continue;
                var g = new Grid();
                foreach (var w in new[] { 3.0, 0.45, 3.0, 0.55, 3.4, 0.9 }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w, GridUnitType.Star) });
                Add(g, WeaponCell(r.A, 40), 0);
                Add(g, Sym("＋"), 1);
                Add(g, WeaponCell(r.B, 40), 2);
                Add(g, Sym("→"), 3);
                Add(g, WeaponCell(r.Result, 52, true), 4);
                var ch = Text($"{r.Chance}%", 14, r.Chance >= 100 ? "SLime" : "SMagenta", wrap: false);
                ch.VerticalAlignment = VerticalAlignment.Center; ch.HorizontalAlignment = HorizontalAlignment.Right;
                Add(g, ch, 5);
                _combineList.Children.Add(Card(g, new Thickness(0, 0, 0, 8)));
                shown++;
            }
        }
        else
        {
            foreach (var r in _d!.Create)
            {
                if (_family.Length > 0 && r.Weapon.Family != _family) continue;
                if (!Match(new[] { r.Weapon.Name, r.Seed.Name }.Concat(r.Materials.Select(m => m.Name)))) continue;
                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(72) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                Add(g, WeaponCell(r.Weapon, 48, true), 0);
                Add(g, new TextBlock { Text = $"Lv {r.ReqLevel}", FontFamily = Font, FontSize = Fs(15), Foreground = B("SLime"), VerticalAlignment = VerticalAlignment.Center }, 1);
                var mats = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
                mats.Children.Add(ItemChip(r.Seed, true));
                foreach (var m in r.Materials) mats.Children.Add(ItemChip(m, false));
                Add(g, mats, 2);
                _combineList.Children.Add(Card(g, new Thickness(0, 0, 0, 8)));
                shown++;
            }
        }
        if (shown == 0) _combineList.Children.Add(Text("찾는 조건에 맞는 항목이 없습니다.", 15, "SMuted"));
        if (_combineCount != null) _combineCount.Text = $"{shown}개";
    }

    static TextBlock Sym(string s) => new() { Text = s, FontSize = Fs(18), Foreground = B("SCyan"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontFamily = Font };

    /// <summary>요괴병기 칸 (초상 + 이름 + 계열) — 누르면 도감 상세 (W9 서로 링크)</summary>
    UIElement WeaponCell(Showcase.Thing w, double size, bool strong = false)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent };
        // 아이콘 칸: 밝은 회색 칸 + 옅은 테두리, 결과(strong) = 진한 청록 2px (흰 바탕에선 네온 빛 대신 선 굵기로 강조)
        var frame = new Border { Width = size + 6, Height = size + 6, BorderBrush = strong ? B("SCyan") : B("SLine"), BorderThickness = new Thickness(strong ? 2 : 1), Background = FieldBg, Child = ImgOrMissing(w.Icon, size, size) };
        sp.Children.Add(frame);
        var txt = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 4, 0), MaxWidth = 150 };
        txt.Children.Add(Text(w.Name, strong ? 15 : 14, "SInk"));
        var fam = FamilyName(w.Family);
        if (fam.Length > 0) txt.Children.Add(Label(fam, 11, "SMuted"));
        sp.Children.Add(txt);
        if (_d!.Dogam.Any(e => e.Id == w.Id))
        {
            sp.Cursor = Cursors.Hand;
            sp.ToolTip = "도감에서 보기";
            sp.MouseLeftButtonUp += (_, _) => OpenDogam(w.Id);
        }
        return sp;
    }

    static UIElement ItemChip(Showcase.Thing it, bool seed)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        sp.Children.Add(ImgOrMissing(it.Icon, 28, 28));
        var t = Text(it.Name + (it.Count > 0 ? $" ×{it.Count}" : ""), 13, seed ? "SLime" : "SInk", wrap: false);
        t.VerticalAlignment = VerticalAlignment.Center;
        t.Margin = new Thickness(6, 0, 0, 0);
        sp.Children.Add(t);
        return new Border
        {
            Child = sp,
            Padding = new Thickness(4, 3, 8, 3),
            Margin = new Thickness(0, 2, 6, 2),
            BorderBrush = seed ? B("SLime") : B("SLine"),
            BorderThickness = new Thickness(1),
            Background = FieldBg,
            ToolTip = seed ? "GX-Seed — 가방에서 오른쪽 클릭해 도감에 등록" : null,
        };
    }

    // ================================================================ 스토리

    UIElement BuildStory()
    {
        var s = _d!.Story;
        var p = new StackPanel { Margin = new Thickness(36, 14, 36, 32) };
        var header = _d.Hero.Headers.TryGetValue("story", out var hs) ? Img(hs) : null;
        if (header != null) { header.MaxHeight = 150; header.HorizontalAlignment = HorizontalAlignment.Left; p.Children.Add(header); }
        else p.Children.Add(SectionTitle("STORY", "대략적인 스토리", 4));

        p.Children.Add(SectionTitle("PROLOGUE", "시작"));
        foreach (var para in s.Intro) { var t = Text(para, 15, "SInk"); t.Margin = new Thickness(0, 0, 0, 10); p.Children.Add(t); }
        if (s.Terms.Count > 0)
        {
            var terms = new StackPanel();
            foreach (var term in s.Terms)
            {
                var tb = new TextBlock { FontFamily = Font, FontSize = Fs(14), Foreground = B("SInk2"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8), LineHeight = Math.Round(Fs(14) * 1.5, MidpointRounding.AwayFromZero) };
                tb.Inlines.Add(new Run(term.Name + "   ") { Foreground = B("SCyan"), FontSize = Fs(15) });
                tb.Inlines.Add(new Run(term.Text));
                terms.Children.Add(tb);
            }
            p.Children.Add(Card(terms, new Thickness(0, 4, 0, 0)));
        }

        p.Children.Add(SectionTitle("PART 1", s.Part1.Title));
        if (!string.IsNullOrWhiteSpace(s.Part1.Text)) { var t = Text(s.Part1.Text, 14, "SInk2"); t.Margin = new Thickness(0, 0, 0, 12); p.Children.Add(t); }
        for (int i = 0; i < s.Part1.Chapters.Count; i++)
        {
            var ch = s.Part1.Chapters[i];
            var box = new StackPanel();
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(244) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Add(g, new Border { BorderBrush = B("SLine"), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Top, Child = ImgOrMissing(ch.Image, 230) }, 0);
            var right = new StackPanel { Margin = new Thickness(16, 0, 0, 0) };
            right.Children.Add(Label($"CHAPTER {i + 1:00}  ·  {ch.Level}  ·  {ch.Range}", 12, "SLime"));
            right.Children.Add(Text(ch.Title, 21, "SInk"));
            if (ch.Lead != null)
            {
                var lt = Text($"미션 {ch.Lead.Id} 「{ch.Lead.Title}」", 15, "SCyan"); lt.Margin = new Thickness(0, 8, 0, 2); right.Children.Add(lt);
                right.Children.Add(Text(ch.Lead.Text, 14, "SInk2"));
            }
            Add(g, right, 1);
            box.Children.Add(g);

            var list = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 12, 0, 0) };
            foreach (var m in ch.Missions)
            {
                var row = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
                var head = new TextBlock { FontFamily = Font, FontSize = Fs(15), Foreground = B("SInk"), TextWrapping = TextWrapping.Wrap };
                head.Inlines.Add(new Run(m.Maze ? $"미궁 {m.Id}.  " : $"{m.Id}.  ") { Foreground = m.Maze ? B("SMagenta") : B("SCyan") });
                head.Inlines.Add(new Run(m.Title));
                head.Inlines.Add(new Run($"    Lv {m.Level}") { Foreground = B("SMuted"), FontSize = Fs(13) });
                row.Children.Add(head);
                row.Children.Add(Text(m.Text, 13, "SInk2"));
                list.Children.Add(row);
            }
            int count = ch.Missions.Count;
            var toggle = new Button { Style = Res<Style>("SLinkButton"), Content = $"▸ 이 장의 미션 {count}개 펼쳐 보기", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) };
            toggle.Click += (_, _) =>
            {
                var open = list.Visibility != Visibility.Visible;
                list.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                toggle.Content = open ? $"▾ 미션 {count}개 접기" : $"▸ 이 장의 미션 {count}개 펼쳐 보기";
            };
            box.Children.Add(toggle);
            box.Children.Add(list);
            p.Children.Add(Card(box));
        }

        if (s.Part2 != null)
        {
            p.Children.Add(SectionTitle("PART 2", s.Part2.Title));
            if (!string.IsNullOrWhiteSpace(s.Part2.Text)) p.Children.Add(Text(s.Part2.Text, 15, "SInk2"));
            if (!string.IsNullOrWhiteSpace(s.Part2.Quote))
            {
                var q = new StackPanel();
                q.Children.Add(Text(s.Part2.Quote, 15, "SInk"));
                if (!string.IsNullOrWhiteSpace(s.Part2.QuoteFrom)) { var src = Text("— " + s.Part2.QuoteFrom, 13, "SMuted"); src.Margin = new Thickness(0, 6, 0, 0); q.Children.Add(src); }
                p.Children.Add(new Border { BorderBrush = B("SMagenta"), BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(14, 6, 6, 6), Margin = new Thickness(0, 12, 0, 0), Child = q });
            }
        }
        if (!string.IsNullOrWhiteSpace(s.Source)) { var t = Text(s.Source, 12, "SMuted"); t.Margin = new Thickness(0, 24, 0, 0); p.Children.Add(t); }
        return Scroll(p);
    }

    // ================================================================ 실행 사양 (QA 3-1 #2)

    /// <summary>값 + (근거 없는 값이면) 「추정」 표시</summary>
    static TextBlock SpecValue(string value, bool estimate, double size = 15)
    {
        var tb = Text(value, size, "SInk");
        if (estimate)
        {
            tb.Inlines.Add(new Run("  "));
            tb.Inlines.Add(new InlineUIContainer(new Border
            {
                BorderBrush = B("SMagenta"), BorderThickness = new Thickness(1), Padding = new Thickness(5, 0, 5, 1),
                // 바깥 글줄 높이(LineHeight, 상속됨)를 끊어야 상자가 글자 크기에 맞음 — 안 끊으면 상자가 위로 뜬 듯 커 보임
                Child = new TextBlock { Text = "추정", FontFamily = Font, FontSize = Fs(11), Foreground = B("SMagenta"), LineHeight = double.NaN },
            }) { BaselineAlignment = BaselineAlignment.Center });
        }
        return tb;
    }

    /// <summary>항목 | 값 칸들 표 — 줄마다 아래에 근거 한 줄(작은 글자)</summary>
    static Grid SpecTableGrid(IReadOnlyList<(string Head, string Brush)> heads, IEnumerable<(string Label, (string V, bool Est)[] Cells, string Basis)> rows)
    {
        var table = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(124) });
        foreach (var _ in heads) table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        int r = 0;
        table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var hb = new Border { Background = HeadBg, BorderBrush = B("SLine"), BorderThickness = new Thickness(0, 0, 0, 1) };
        Add(table, hb, 0, r); Grid.SetColumnSpan(hb, heads.Count + 1);
        var h0 = Text("항목", 13, "SMuted"); h0.Margin = new Thickness(12, 9, 8, 9); Add(table, h0, 0, r);
        for (int i = 0; i < heads.Count; i++) { var h = Text(heads[i].Head, 14, heads[i].Brush); h.Margin = new Thickness(12, 9, 12, 9); Add(table, h, i + 1, r); }
        r++;
        foreach (var (label, cells, basis) in rows)
        {
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var bg = new Border { Background = r % 2 == 0 ? ZebraBg : Brushes.Transparent, BorderBrush = B("SLine"), BorderThickness = new Thickness(0, 0, 0, 1) };
            Add(table, bg, 0, r); Grid.SetColumnSpan(bg, heads.Count + 1);
            var l = Text(label, 14, "SCyan"); l.Margin = new Thickness(12, 10, 8, 4); Add(table, l, 0, r);
            var cellsPanel = new Grid();
            for (int i = 0; i < heads.Count; i++) cellsPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            cellsPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            cellsPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int i = 0; i < heads.Count && i < cells.Length; i++)
            {
                var v = SpecValue(cells[i].V, cells[i].Est, 14); v.Margin = new Thickness(12, 10, 12, 4);
                Add(cellsPanel, v, i, 0);
            }
            if (!string.IsNullOrWhiteSpace(basis))
            {
                var b = Text("근거  " + basis, 12, "SMuted"); b.Margin = new Thickness(12, 0, 12, 10);
                Add(cellsPanel, b, 0, 1); Grid.SetColumnSpan(b, heads.Count);
            }
            Add(table, cellsPanel, 1, r); Grid.SetColumnSpan(cellsPanel, heads.Count);
            r++;
        }
        return table;
    }

    UIElement BuildSpecs()
    {
        var p = new StackPanel { Margin = new Thickness(36, 0, 36, 32) };
        p.Children.Add(SectionTitle("SYSTEM REQUIREMENTS", "실행 사양", 24));
        var sp = _d!.Specs;
        if (sp == null)
        {
            const string msg = "전시 데이터에 실행 사양(specs)이 없습니다 — python -I -X utf8 tools/site/gen_showcase.py 로 showcase.json 을 다시 만든 뒤 런처를 다시 빌드하세요.";
            LauncherEnv.Error(msg);
            p.Children.Add(Text(msg, 14, "SError"));
            return Scroll(p);
        }
        if (!string.IsNullOrWhiteSpace(sp.Note)) p.Children.Add(Text(sp.Note, 14, "SInk2"));

        // ---- 리메이크: 최소 · 권장
        var rk = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 22, 0, 0) };
        rk.Children.Add(Text(sp.Remake.Title, 20, "SInk", wrap: false));
        if (!string.IsNullOrWhiteSpace(sp.Remake.Sub))
        {
            var sub = Label(sp.Remake.Sub, 13, "SLime"); sub.VerticalAlignment = VerticalAlignment.Center; sub.Margin = new Thickness(12, 2, 0, 0);
            rk.Children.Add(sub);
        }
        p.Children.Add(rk);
        p.Children.Add(SpecTableGrid(new[] { ("최소 사양", "SInk"), ("권장 사양", "SLime") },
            sp.Remake.Rows.Select(r => (r.Label, new[] { (r.Min, r.MinEst), (r.Rec, r.RecEst) }, r.Basis))));

        // ---- 원작
        if (sp.Original != null)
        {
            var o = sp.Original;
            var ok = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 30, 0, 0) };
            ok.Children.Add(Text(o.Title, 20, "SInk", wrap: false));
            if (!string.IsNullOrWhiteSpace(o.Sub))
            {
                var sub = new TextBlock { Text = o.Sub, FontFamily = Font, FontSize = Fs(13), Foreground = Orange, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 2, 0, 0) };
                ok.Children.Add(sub);
            }
            p.Children.Add(ok);
            p.Children.Add(SpecTableGrid(new[] { ("원작 클라이언트 파일로 확인되는 것", "SInk") },
                o.Rows.Select(r => (r.Label, new[] { (r.Value, r.Est) }, r.Basis))));
            if (!string.IsNullOrWhiteSpace(o.Missing))
            {
                var m = new StackPanel();
                m.Children.Add(Kicker("NOT FOUND", "SMagenta"));
                m.Children.Add(Text(o.Missing, 14, "SInk"));
                p.Children.Add(Card(m, new Thickness(0, 12, 0, 0), B("SMagenta")));
            }
        }
        var legend = new TextBlock { FontFamily = Font, FontSize = Fs(12), Foreground = B("SMuted"), Margin = new Thickness(0, 18, 0, 0), TextWrapping = TextWrapping.Wrap };
        legend.Inlines.Add(new Run("추정") { Foreground = B("SMagenta") });
        legend.Inlines.Add(new Run(" = 실측하지 않았거나 공식 근거가 없는 값. 저장 공간은 마지막 배포 빌드 크기로 다시 만들 때마다 바뀝니다."));
        p.Children.Add(legend);
        return Scroll(p);
    }
}
