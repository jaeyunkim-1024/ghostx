using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shell;

namespace GhostX.Launcher;

/// <summary>
/// 런처 왼쪽 전시 영역 — 홈(대문 키 비주얼 · 특징 · 조작 키 · 1차/2차) · 원작과 다른 점 · 요괴병기 합성표(검색 · 계열 필터 · 합성/생성) · 대략적인 스토리
/// · 실행 사양(리메이크 최소 · 권장 / 원작, QA 3-1 #2).
/// 내용은 Showcase(showcase.json, 작업자 WEB 생성)를 그대로 그린다. 표 · 카드 위주라 화면은 코드로 만든다.
/// 화면 = 밝은 테마(흰 바탕 · 진한 글자, QA 3-2 #22 — 처음 만든 HTML 전시 페이지 라이트 모드 계열). 색은 App.xaml S* 키만 쓴다.
/// 어두운 그림(대문 키 비주얼 · 합성표/스토리 머리 · 바로 가기 그림)과 원작 아이콘은 그대로 둔다.
/// </summary>
public sealed class ShowcaseView
{
    readonly Grid _host;
    readonly Showcase? _d;
    readonly string? _error;
    static readonly string[] TabNames = { "홈", "원작과 다른 점", "요괴병기 합성표", "대략적인 스토리", "실행 사양" };
    readonly UIElement?[] _pages = new UIElement?[TabNames.Length];
    readonly List<RadioButton> _tabs = new();

    // 합성표 상태
    StackPanel? _combineList;
    TextBlock? _combineCount;
    string _query = "";
    string _family = "";
    bool _createMode;

    public ShowcaseView(Grid host, StackPanel nav)
    {
        _host = host;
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
            1 => BuildChanges(),
            2 => BuildCombine(),
            3 => BuildStory(),
            _ => BuildSpecs(),
        };
        _host.Children.Clear();
        _host.Children.Add(_pages[i]!);
        if (_pages[i] is ScrollViewer sv) sv.ScrollToTop();
    }

    // ================================================================ 공용

    static T Res<T>(string key) => (T)Application.Current.FindResource(key);
    static Brush B(string key) => Res<Brush>(key);
    static FontFamily Font => Res<FontFamily>("GxFont");
    static FontFamily Tech => Res<FontFamily>("GxTech");
    // 전시 영역 = 밝은 테마(QA 3-2 #22): 색은 App.xaml 의 S* 키(흰 바탕 대비 4.5:1 이상). 대문 키 비주얼 위 글자만 어두운 테마 키(Text · Lime · Muted).
    static Brush Orange => B("SOrange");
    static Brush CardBg => B("SPage");
    static Brush FieldBg => B("SSub");
    static Brush HeadBg => B("SHead");
    static Brush ZebraBg => B("SSub");

    /// <summary>데이터가 준 색(showcase.json changes.color — 게임 화면용 밝은 색, 예: [메인스토리] #FF5CD6)을
    /// 흰 바탕에서 읽히게(4.5:1 이상) 같은 색조로 어둡게 맞춤</summary>
    static Color ReadableOnWhite(Color c)
    {
        static double Lum(Color x)
        {
            static double F(byte v) { double s = v / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
            return 0.2126 * F(x.R) + 0.7152 * F(x.G) + 0.0722 * F(x.B);
        }
        for (int i = 0; i < 40 && 1.05 / (Lum(c) + 0.05) < 4.5; i++)
            c = Color.FromRgb((byte)(c.R * 0.93), (byte)(c.G * 0.93), (byte)(c.B * 0.93));
        return c;
    }

    static TextBlock Text(string s, double size = 15, string brush = "SInk", bool wrap = true) => new()
    {
        Text = s,
        FontSize = size,
        Foreground = B(brush),
        FontFamily = Font,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
        LineHeight = Math.Round(size * 1.5),
    };

    static TextBlock Kicker(string s, string brush = "SCyan") => new() { Text = s, FontFamily = Tech, FontSize = 11, Foreground = B(brush), Margin = new Thickness(0, 0, 0, 4) };

    static StackPanel SectionTitle(string kicker, string title, double top = 30)
    {
        var p = new StackPanel { Margin = new Thickness(0, top, 0, 14) };
        p.Children.Add(Kicker(kicker));
        p.Children.Add(Text(title, 26));
        p.Children.Add(new Border { Height = 3, Width = 56, HorizontalAlignment = HorizontalAlignment.Left, Background = B("SCyan"), Margin = new Thickness(0, 6, 0, 0) });
        return p;
    }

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

    static void Add(Grid g, UIElement e, int col, int row = 0) { Grid.SetColumn(e, col); Grid.SetRow(e, row); g.Children.Add(e); }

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

        // ---- 대문: 키 비주얼(launcher_hero.png, 글자 없는 판) + 제목 · 문구 · 지표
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
        var title = new TextBlock { FontFamily = Font, FontSize = 46, Foreground = B("Text"), TextWrapping = TextWrapping.Wrap };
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
        // 소개 줄(lead)은 QA 3-1 #5 로 생성기에서 지움 — 비어 있으면 자리를 만들지 않고 지표를 제목 바로 아래로
        if (!string.IsNullOrWhiteSpace(h.Lead))
        {
            var lead = Text(h.Lead, 16, "Text"); lead.Margin = new Thickness(0, 8, 0, 0); lead.Opacity = 0.85; lead.MaxWidth = 620; lead.HorizontalAlignment = HorizontalAlignment.Left;
            over.Children.Add(lead);
        }
        if (h.Meta.Count > 0)
        {
            var meta = new WrapPanel { Margin = new Thickness(0, string.IsNullOrWhiteSpace(h.Lead) ? 12 : 18, 0, 0) };
            meta.Children.Add(new Border { Width = 10, Height = 10, Background = B("Lime"), Margin = new Thickness(0, 0, 18, 0), VerticalAlignment = VerticalAlignment.Center });
            foreach (var m in h.Meta)
            {
                var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 26, 4) };
                sp.Children.Add(new TextBlock { Text = m.Label, FontFamily = Tech, FontSize = 11, Foreground = B("Muted"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
                sp.Children.Add(Text(m.Value, 17, "Text", wrap: false));
                meta.Children.Add(sp);
            }
            over.Children.Add(meta);
        }
        hero.Children.Add(over);
        root.Children.Add(hero);

        var body = new StackPanel { Margin = new Thickness(36, 0, 36, 32) };
        if (!string.IsNullOrWhiteSpace(h.About))
        {
            body.Children.Add(SectionTitle("ABOUT", "고스트X 리메이크"));
            body.Children.Add(Text(h.About, 15, "SInk2"));
        }

        // ---- 특징
        if (h.Features.Count > 0)
        {
            body.Children.Add(SectionTitle("FEATURES", "이런 게임입니다"));
            var grid = new UniformGrid { Columns = Math.Min(3, h.Features.Count), Margin = new Thickness(-5, 0, -5, 0) };
            foreach (var f in h.Features)
            {
                var sp = new StackPanel();
                var top = new DockPanel();
                var no = new TextBlock { Text = f.No, FontFamily = Tech, FontSize = 13, Foreground = B("SMuted") };
                DockPanel.SetDock(no, Dock.Right);
                top.Children.Add(no);
                top.Children.Add(Kicker(f.En));
                sp.Children.Add(top);
                sp.Children.Add(Text(f.Title, 19));
                if (!string.IsNullOrEmpty(f.Image))
                {
                    var img = Img(f.Image);
                    if (img != null) { img.Margin = new Thickness(0, 8, 0, 4); img.MaxHeight = 110; img.HorizontalAlignment = HorizontalAlignment.Left; sp.Children.Add(img); }
                    else sp.Children.Add(Text($"그림 없음: {f.Image}", 11, "SError"));
                }
                if (f.Icons.Count > 0)
                {
                    var icons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 4) };
                    foreach (var ic in f.Icons) { var e = ImgOrMissing(ic, 44, 44); if (e is FrameworkElement fe) fe.Margin = new Thickness(0, 0, 6, 0); icons.Children.Add(e); }
                    sp.Children.Add(icons);
                }
                sp.Children.Add(Text(f.Text, 13, "SInk2"));
                grid.Children.Add(Card(sp, new Thickness(5, 0, 5, 10)));
            }
            body.Children.Add(grid);
        }

        // ---- 바로 가기 (합성표 · 스토리 안내 그림)
        var tiles = new UniformGrid { Columns = 2, Margin = new Thickness(-5, 10, -5, 0) };
        foreach (var (key, tab) in new[] { ("combine", 2), ("story", 3) })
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
                var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 18, 10), Width = 360 };
                sp.Children.Add(new Border
                {
                    // 키캡: 밝은 회색 칸 + 진한 글자, 아래 테두리 두껍게(눌리는 키 모양)
                    MinWidth = 64, Padding = new Thickness(10, 4, 10, 4), BorderBrush = B("SEdge"), BorderThickness = new Thickness(1, 1, 1, 3),
                    Background = FieldBg, Child = new TextBlock { Text = k.Name, FontFamily = Font, FontSize = 15, Foreground = B("SInk"), HorizontalAlignment = HorizontalAlignment.Center },
                });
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

    // ================================================================ 원작과 다른 점

    UIElement BuildChanges()
    {
        var c = _d!.Changes;
        var p = new StackPanel { Margin = new Thickness(36, 0, 36, 32) };
        p.Children.Add(SectionTitle("ORIGINAL → REMAKE", "원작과 다른 점", 24));
        if (!string.IsNullOrWhiteSpace(c.Note)) p.Children.Add(Text(c.Note, 15, "SInk2"));

        var grid = new UniformGrid { Columns = 2, Margin = new Thickness(-5, 14, -5, 0) };
        for (int i = 0; i < c.Highlights.Count; i++)
        {
            var hl = c.Highlights[i];
            var accent = i % 2 == 0 ? "SCyan" : "SMagenta";
            var sp = new StackPanel();
            sp.Children.Add(new Border { Height = 3, Width = 40, HorizontalAlignment = HorizontalAlignment.Left, Background = B(accent), Margin = new Thickness(0, 0, 0, 10) });
            var top = new DockPanel();
            var no = new TextBlock { Text = $"{i + 1:00}", FontFamily = Tech, FontSize = 13, Foreground = B("SMuted") };
            DockPanel.SetDock(no, Dock.Right);
            top.Children.Add(no);
            var orig = new TextBlock { FontFamily = Font, FontSize = 13, Foreground = B("SMuted") };
            orig.Inlines.Add(new Run("원작  "));
            orig.Inlines.Add(new Run(hl.Before) { TextDecorations = TextDecorations.Strikethrough, Foreground = Orange });
            top.Children.Add(orig);
            sp.Children.Add(top);
            var t = Text(hl.Title, 23, accent); t.Margin = new Thickness(0, 4, 0, 2);
            if (!string.IsNullOrWhiteSpace(hl.Color))
            {
                try { t.Foreground = new SolidColorBrush(ReadableOnWhite((Color)ColorConverter.ConvertFromString(hl.Color))); }
                catch (FormatException) { LauncherEnv.Error($"전시 데이터 색 값이 잘못됨: {hl.Color} ({hl.Title})"); }
            }
            sp.Children.Add(t);
            sp.Children.Add(Text(hl.Text, 14, "SInk2"));
            grid.Children.Add(Card(sp, new Thickness(5, 0, 5, 10)));
        }
        p.Children.Add(grid);

        if (c.Details.Count > 0) p.Children.Add(SectionTitle("DETAILS", "바뀐 점 전체"));
        foreach (var g in c.Details)
        {
            p.Children.Add(Text(g.Group, 18, "SInk"));
            var table = new Grid { Margin = new Thickness(0, 6, 0, 18) };
            table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.4, GridUnitType.Star) });
            table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.6, GridUnitType.Star) });
            int r = 0;
            void Row(string a, string b, bool head)
            {
                table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var bg = new Border
                {
                    Background = head ? HeadBg : (r % 2 == 0 ? ZebraBg : Brushes.Transparent),
                    BorderBrush = B("SLine"), BorderThickness = new Thickness(0, 0, 0, 1),
                };
                Add(table, bg, 0, r); Grid.SetColumnSpan(bg, 2);
                var ta = Text(a, head ? 13 : 14, head ? "SCyan" : "SInk2"); ta.Margin = new Thickness(12, 9, 12, 9);
                var tb = Text(b, head ? 13 : 14, head ? "SCyan" : "SInk"); tb.Margin = new Thickness(12, 9, 12, 9);
                Add(table, ta, 0, r); Add(table, tb, 1, r);
                r++;
            }
            Row("원작", "리메이크", true);
            foreach (var row in g.Rows) Row(row.Before, row.After, false);
            p.Children.Add(table);
        }

        if (c.Decided != null)
        {
            var sp = new StackPanel();
            sp.Children.Add(Kicker("NEW NUMBERS", "SMagenta"));
            sp.Children.Add(Text(c.Decided.Title, 18));
            sp.Children.Add(Text(c.Decided.Text, 14, "SInk2"));
            foreach (var it in c.Decided.Items) { var t = Text("·  " + it, 14, "SInk"); t.Margin = new Thickness(0, 6, 0, 0); sp.Children.Add(t); }
            p.Children.Add(Card(sp, new Thickness(0, 6, 0, 0), B("SMagenta")));
        }
        return Scroll(p);
    }

    // ================================================================ 합성표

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
            var rb = new RadioButton { Content = label, GroupName = "cmode", Style = Res<Style>("Chip"), IsChecked = create == _createMode };
            rb.Checked += (_, _) => { _createMode = create; RefreshCombine(); };
            modes.Children.Add(rb);
        }
        DockPanel.SetDock(modes, Dock.Left);
        bar.Children.Add(modes);
        _combineCount = new TextBlock { FontFamily = Font, FontSize = 13, Foreground = B("SMuted"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), MinWidth = 36 };
        DockPanel.SetDock(_combineCount, Dock.Right);
        bar.Children.Add(_combineCount);
        var search = new TextBox { Style = Res<Style>("SBox"), Height = 32, Margin = new Thickness(10, 0, 0, 0) };
        var hint = new TextBlock { Text = "요괴병기 · 재료 이름으로 찾기", FontFamily = Font, FontSize = 14, Foreground = B("SMuted"), IsHitTestVisible = false, Margin = new Thickness(22, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        search.TextChanged += (_, _) => { _query = search.Text.Trim(); hint.Visibility = _query.Length == 0 ? Visibility.Visible : Visibility.Collapsed; RefreshCombine(); };
        var sg = new Grid();
        sg.Children.Add(search);
        sg.Children.Add(hint);
        bar.Children.Add(sg);
        top.Children.Add(bar);

        var fams = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        var all = new RadioButton { Content = "전체 계열", GroupName = "cfam", Style = Res<Style>("Chip"), IsChecked = true };
        all.Checked += (_, _) => { _family = ""; RefreshCombine(); };
        fams.Children.Add(all);
        foreach (var f in _d.Families)
        {
            var id = f.Id;
            var rb = new RadioButton { Content = f.Name, GroupName = "cfam", Style = Res<Style>("Chip") };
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
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(62) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                Add(g, WeaponCell(r.Weapon, 48, true), 0);
                Add(g, new TextBlock { Text = $"Lv {r.ReqLevel}", FontFamily = Tech, FontSize = 13, Foreground = B("SLime"), VerticalAlignment = VerticalAlignment.Center }, 1);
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

    static TextBlock Sym(string s) => new() { Text = s, FontSize = 18, Foreground = B("SCyan"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontFamily = Font };

    UIElement WeaponCell(Showcase.Thing w, double size, bool strong = false)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        // 아이콘 칸: 밝은 회색 칸 + 옅은 테두리, 결과(strong) = 진한 청록 2px (흰 바탕에선 네온 빛 대신 선 굵기로 강조)
        var frame = new Border { Width = size + 6, Height = size + 6, BorderBrush = strong ? B("SCyan") : B("SLine"), BorderThickness = new Thickness(strong ? 2 : 1), Background = FieldBg, Child = ImgOrMissing(w.Icon, size, size) };
        sp.Children.Add(frame);
        var txt = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 4, 0), MaxWidth = 130 };
        txt.Children.Add(Text(w.Name, strong ? 15 : 14, "SInk"));
        var fam = FamilyName(w.Family);
        if (fam.Length > 0) txt.Children.Add(new TextBlock { Text = fam, FontFamily = Font, FontSize = 11, Foreground = B("SMuted") });
        sp.Children.Add(txt);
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
                var tb = new TextBlock { FontFamily = Font, FontSize = 14, Foreground = B("SInk2"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8), LineHeight = 21 };
                tb.Inlines.Add(new Run(term.Name + "   ") { Foreground = B("SCyan"), FontSize = 15 });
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
            right.Children.Add(new TextBlock { Text = $"CHAPTER {i + 1:00}  ·  {ch.Level}  ·  {ch.Range}", FontFamily = Font, FontSize = 12, Foreground = B("SLime") });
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
                var head = new TextBlock { FontFamily = Font, FontSize = 15, Foreground = B("SInk"), TextWrapping = TextWrapping.Wrap };
                head.Inlines.Add(new Run(m.Maze ? $"미궁 {m.Id}.  " : $"{m.Id}.  ") { Foreground = m.Maze ? B("SMagenta") : B("SCyan") });
                head.Inlines.Add(new Run(m.Title));
                head.Inlines.Add(new Run($"    Lv {m.Level}") { Foreground = B("SMuted"), FontSize = 13 });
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
                Child = new TextBlock { Text = "추정", FontFamily = Font, FontSize = 11, Foreground = B("SMagenta"), LineHeight = double.NaN },
            }) { BaselineAlignment = BaselineAlignment.Center });
        }
        return tb;
    }

    /// <summary>항목 | 값 칸들 표 — 줄마다 아래에 근거 한 줄(작은 글자)</summary>
    static Grid SpecTableGrid(IReadOnlyList<(string Head, string Brush)> heads, IEnumerable<(string Label, (string V, bool Est)[] Cells, string Basis)> rows)
    {
        var table = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(112) });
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
            rk.Children.Add(new TextBlock { Text = sp.Remake.Sub, FontFamily = Font, FontSize = 13, Foreground = B("SLime"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 2, 0, 0) });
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
                ok.Children.Add(new TextBlock { Text = o.Sub, FontFamily = Font, FontSize = 13, Foreground = Orange, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 2, 0, 0) });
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
        var legend = new TextBlock { FontFamily = Font, FontSize = 12, Foreground = B("SMuted"), Margin = new Thickness(0, 18, 0, 0), TextWrapping = TextWrapping.Wrap };
        legend.Inlines.Add(new Run("추정") { Foreground = B("SMagenta") });
        legend.Inlines.Add(new Run(" = 실측하지 않았거나 공식 근거가 없는 값. 저장 공간은 마지막 배포 빌드 크기로 다시 만들 때마다 바뀝니다."));
        p.Children.Add(legend);
        return Scroll(p);
    }
}
