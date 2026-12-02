using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace GhostX.Launcher;

/// <summary>
/// 전시 탭 「도감」 중 요괴병기(전시 피드백 W9 — NPC · 몬스터는 #41, ShowcaseView.DogamNpcMob.cs · 아이템 드롭 찾기는 #30, ShowcaseView.DogamItem.cs) · 「재화 · 상점」(W8). 데이터 = showcase.json dogam · currency · shops (gen_showcase.py 가 data/*.csv 에서 생성 — 1차만).
/// 도감: 카드 목록(검색 · 계열 5종) → 누르면 상세(능력치 · 스킬 · 진화 · 얻는 법 · 합성 재료), 합성표와 서로 링크.
/// 상점: 원 · BP · GP 안내 카드 + NPC 상점별 판매 목록(검색 · 상점 칩). 화면 표기 원 · BP · GP · 요괴병기.
/// HTML 미리보기 gen_showcase_preview.py 의 BuildDogam · BuildShops 와 같은 배치 · 값.
/// </summary>
public sealed partial class ShowcaseView
{
    // ================================================================ 요괴병기 도감 (W9)

    string _dogamQuery = "";
    string _dogamFamily = "";
    ContentControl? _dogamBody;
    TextBlock? _dogamCount;
    string? _dogamOpen;   // 상세로 연 요괴병기 id (null = 목록)

    /// <summary>도감 탭에서 이 요괴병기 상세 열기 (합성표 · 상세 진화 링크)</summary>
    void OpenDogam(string id)
    {
        _dogamOpen = id;
        if (_pages[TabDogam] == null || _current != TabDogam) Show(TabDogam);
        ShowDogamKind(0);
        RefreshDogam();
    }

    // ---- 도감 탭 = 요괴병기 · NPC · 몬스터 (피드백 #41) — 메뉴 탭은 하나(「도감」), 위쪽 칩으로 종류를 고름
    int _dogamKind;                                   // 0 요괴병기 · 1 NPC · 2 몬스터 · 3 아이템(#30 드롭 찾기)
    readonly UIElement?[] _dogamKindPages = new UIElement?[4];
    readonly List<RadioButton> _dogamKindChips = new();
    ContentControl? _dogamKindHost;

    UIElement BuildDogam()
    {
        var root = new DockPanel();
        var kinds = new WrapPanel { Margin = new Thickness(24, 14, 24, 0) };
        DockPanel.SetDock(kinds, Dock.Top);
        _dogamKindChips.Clear();
        var labels = new[] { $"요괴병기 {_d!.Dogam.Count}", $"NPC {_d.NpcDogam.Count}", $"몬스터 {_d.MobDogam.Count}", $"아이템 {_d.DropItems.Count}" };
        for (int i = 0; i < labels.Length; i++)
        {
            int k = i;
            var rb = new RadioButton { Content = labels[i], GroupName = "dkind", Style = Res<Style>("Chip"), IsChecked = k == _dogamKind };
            rb.Checked += (_, _) => ShowDogamKind(k);
            _dogamKindChips.Add(rb);
            kinds.Children.Add(rb);
        }
        root.Children.Add(kinds);
        _dogamKindHost = new ContentControl { Focusable = false };
        root.Children.Add(_dogamKindHost);
        ShowDogamKind(_dogamKind);
        return root;
    }

    void ShowDogamKind(int k)
    {
        _dogamKind = k;
        if (k < _dogamKindChips.Count && _dogamKindChips[k].IsChecked != true) { _dogamKindChips[k].IsChecked = true; return; }   // Checked → 다시 여기로
        if (_dogamKindHost == null) return;
        _dogamKindPages[k] ??= k switch { 0 => BuildWeaponDogam(), 1 => BuildNpcDogam(), 2 => BuildMobDogam(), _ => BuildItemDogam() };
        _dogamKindHost.Content = _dogamKindPages[k];
    }

    UIElement BuildWeaponDogam()
    {
        var root = new DockPanel();
        var top = new StackPanel { Margin = new Thickness(24, 6, 24, 6) };
        DockPanel.SetDock(top, Dock.Top);
        top.Children.Add(SectionTitle("YOKAI WEAPON · ENCYCLOPEDIA", "요괴병기 도감", 4));
        if (_d!.Dogam.Count == 0)
        {
            const string msg = "전시 데이터에 요괴병기 도감(dogam)이 없습니다 — python -I -X utf8 tools/site/gen_showcase.py 로 showcase.json 을 다시 만든 뒤 런처를 다시 빌드하세요.";
            LauncherEnv.Error(msg);
            top.Children.Add(Text(msg, 14, "SError"));
            root.Children.Add(top);
            return root;
        }
        var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 0) };
        var intro = Text($"1차 요괴병기 {_d.Dogam.Count}종 — 카드를 누르면 능력치 · 스킬 · 얻는 법", 14, "SInk2", wrap: false);
        intro.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(intro, Dock.Left);
        bar.Children.Add(intro);
        _dogamCount = new TextBlock { FontFamily = Font, FontSize = Fs(13), Foreground = B("SMuted"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), MinWidth = 44 };
        DockPanel.SetDock(_dogamCount, Dock.Right);
        bar.Children.Add(_dogamCount);
        bar.Children.Add(SearchBox("이름 · 코드 · 스킬로 찾기", _dogamQuery, q => { _dogamQuery = q; _dogamOpen = null; RefreshDogam(); }));
        top.Children.Add(bar);

        var fams = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        var all = new RadioButton { Content = "전체 계열", GroupName = "dfam", Style = Res<Style>("Chip"), IsChecked = _dogamFamily.Length == 0 };
        all.Checked += (_, _) => { _dogamFamily = ""; _dogamOpen = null; RefreshDogam(); };
        fams.Children.Add(all);
        foreach (var f in _d.Families)
        {
            var id = f.Id;
            var rb = new RadioButton { Content = f.Name, GroupName = "dfam", Style = Res<Style>("Chip"), IsChecked = _dogamFamily == id };
            rb.Checked += (_, _) => { _dogamFamily = id; _dogamOpen = null; RefreshDogam(); };
            fams.Children.Add(rb);
        }
        top.Children.Add(fams);
        root.Children.Add(top);
        _dogamBody = new ContentControl { Focusable = false };
        root.Children.Add(_dogamBody);
        RefreshDogam();
        return root;
    }

    bool DogamMatch(Showcase.DogamEntry e) =>
        (_dogamFamily.Length == 0 || e.Family == _dogamFamily) &&
        (_dogamQuery.Length == 0 || new[] { e.Name, e.Code, e.Type }.Concat(e.Skills.Select(s => s.Name)).Any(n => n.Contains(_dogamQuery, StringComparison.OrdinalIgnoreCase)));

    void RefreshDogam()
    {
        if (_dogamBody == null) return;
        ReleaseList(_dogamBody);
        var open = _dogamOpen != null ? _d!.Dogam.FirstOrDefault(e => e.Id == _dogamOpen) : null;
        if (open != null) { _dogamBody.Content = Scroll(DogamDetail(open)); return; }
        _dogamOpen = null;
        var list = _d!.Dogam.Where(DogamMatch).ToList();
        if (_dogamCount != null) _dogamCount.Text = $"{list.Count}종";
        var wrap = new WrapPanel { Margin = new Thickness(24, 4, 14, 24) };
        foreach (var e in list) wrap.Children.Add(CachedCard(e, () => DogamCard(e)));
        if (list.Count == 0) wrap.Children.Add(Text("찾는 조건에 맞는 요괴병기가 없습니다.", 15, "SMuted"));
        _dogamBody.Content = Scroll(wrap);
    }

    Border DogamCard(Showcase.DogamEntry e)
    {
        var sp = new StackPanel();
        sp.Children.Add(new Border
        {
            Width = 86, Height = 86, HorizontalAlignment = HorizontalAlignment.Center, Background = FieldBg, BorderBrush = B("SLine"), BorderThickness = new Thickness(1),
            Child = ImgOrMissing(e.Icon, 80, 80),
        });
        var name = Text(e.Name, 15, "SInk"); name.TextAlignment = TextAlignment.Center; name.Margin = new Thickness(0, 8, 0, 0);
        sp.Children.Add(name);
        var sub = Label($"{e.Code} · {FamilyName(e.Family)}", 12, "SMuted"); sub.HorizontalAlignment = HorizontalAlignment.Center;
        sp.Children.Add(sub);
        var st = Label($"공격 {e.Atk}" + (e.Def > 0 ? $" · 방어 {e.Def}" : "") + $" · Lv {e.ReqLevel}", 12, "SInk2"); st.HorizontalAlignment = HorizontalAlignment.Center; st.Margin = new Thickness(0, 2, 0, 0);
        sp.Children.Add(st);
        var c = new Border { Width = 180, Margin = new Thickness(0, 0, 10, 10), Padding = new Thickness(8, 12, 8, 10), Background = CardBg, BorderBrush = B("SLine"), BorderThickness = new Thickness(1), Child = sp };
        Hover(c);
        c.MouseLeftButtonUp += (_, _) => { _dogamOpen = e.Id; RefreshDogam(); };
        return c;
    }

    UIElement DogamDetail(Showcase.DogamEntry e)
    {
        var p = new StackPanel { Margin = new Thickness(24, 2, 24, 28) };
        p.Children.Add(LinkButton("← 목록으로", () => { _dogamOpen = null; RefreshDogam(); }, new Thickness(0, 0, 0, 10)));

        // ---- 머리: 초상 · 이름 · 코드 · 계열 · 설명
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Add(head, new Border { Width = 136, Height = 136, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left, Background = FieldBg, BorderBrush = B("SCyan"), BorderThickness = new Thickness(2), Child = ImgOrMissing(e.Icon, 128, 128) }, 0);
        var right = new StackPanel();
        right.Children.Add(Kicker($"{e.Code}  ·  {e.Type}  ·  {FamilyName(e.Family)} 계열"));
        right.Children.Add(Text(e.Name, 28, "SInk"));
        if (!string.IsNullOrWhiteSpace(e.Desc)) { var d = Text(e.Desc, 14, "SInk2"); d.Margin = new Thickness(0, 6, 0, 0); right.Children.Add(d); }
        Add(head, right, 1);
        p.Children.Add(head);

        // ---- 능력치
        p.Children.Add(SubHead("능력치"));
        var stats = new WrapPanel();
        void Box(string label, string value, string brush = "SInk")
        {
            var b = new StackPanel();
            b.Children.Add(Label(label, 12, "SMuted"));
            b.Children.Add(Label(value, 20, brush));
            stats.Children.Add(new Border { MinWidth = 72, Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 8, 8), Background = FieldBg, BorderBrush = B("SLine"), BorderThickness = new Thickness(1), Child = b });
        }
        Box("공격", e.Atk.ToString(), "SCyan");
        Box("방어", e.Def.ToString());
        Box("생성 Lv", e.ReqLevel > 0 ? $"{e.ReqLevel}" : "-", "SLime");
        Box("얻을 때 Lv", $"{e.BaseLevel}");
        foreach (var s in e.Stat) Box(s.Name, s.Value.ToString());
        p.Children.Add(stats);
        p.Children.Add(Text("공격 · 방어 = 장착 때 더하는 값, 힘 · 기 · 체 · 속 · 인 = 정보창 능력치 (원작 list_arm). 생성 Lv = 이 캐릭터 레벨부터 생성, 얻을 때 Lv = 요괴병기 자신의 처음 레벨.", 12, "SMuted"));

        // ---- 스킬
        if (e.Skills.Count > 0)
        {
            p.Children.Add(SubHead("스킬"));
            var sk = new WrapPanel();
            foreach (var s in e.Skills)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Width = 380, Margin = new Thickness(0, 0, 8, 8) };
                row.Children.Add(KeyCap(s.Key, 15));
                var t = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                t.Children.Add(Label(s.Name, 15, "SInk"));
                t.Children.Add(Label($"GP {s.Gp} · 재사용 {s.Cooldown:0.#}초", 12, "SMuted"));
                row.Children.Add(t);
                sk.Children.Add(row);
            }
            p.Children.Add(sk);
        }

        // ---- 진화
        if (e.EvolveTo != null && !string.IsNullOrWhiteSpace(e.EvolveTo.Name))
        {
            p.Children.Add(SubHead("진화"));
            var ev = e.EvolveTo;
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(Text($"요괴병기 Lv {ev.Level} 에 진화 →  ", 15, "SInk", wrap: false));
            var target = _d!.Dogam.FirstOrDefault(x => x.Id == ev.Id);
            if (target != null) row.Children.Add(LinkButton($"{ev.Name} ›", () => { _dogamOpen = ev.Id; RefreshDogam(); }));
            else row.Children.Add(Text($"{ev.Name} (2차)", 15, "SMuted", wrap: false));
            p.Children.Add(row);
        }

        // ---- 얻는 법
        p.Children.Add(SubHead("얻는 법"));
        if (e.Get.Count == 0) p.Children.Add(Text("1차 자료에 얻는 곳이 없습니다.", 14, "SMuted"));
        var gets = new Grid();
        gets.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
        gets.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int i = 0; i < e.Get.Count; i++)
        {
            var g = e.Get[i];
            gets.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var how = Text(g.How, 14, g.How.Contains("BP") ? "SCyan" : g.How.StartsWith("생성") || g.How.StartsWith("합성") ? "SLime" : "SMagenta");
            how.Margin = new Thickness(0, 0, 8, 8);
            Add(gets, how, 0, i);
            var cell = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            cell.Children.Add(Text(g.Text, 14, "SInk"));
            if (g.Tab == "combine" || g.Tab == "create")
            {
                bool create = g.Tab == "create";
                cell.Children.Add(LinkButton(create ? "생성표에서 보기 ›" : "합성표에서 보기 ›", () => OpenCombine(e.Name, create)));
            }
            else if (!string.IsNullOrEmpty(g.Weapon) && _d!.Dogam.Any(x => x.Id == g.Weapon))
            {
                var wid = g.Weapon;
                cell.Children.Add(LinkButton("진화 전 요괴병기 보기 ›", () => { _dogamOpen = wid; RefreshDogam(); }));
            }
            Add(gets, cell, 1, i);
        }
        p.Children.Add(gets);

        // ---- 합성 재료로
        if (e.UsedIn.Count > 0)
        {
            p.Children.Add(SubHead("합성 재료로"));
            foreach (var u in e.UsedIn) p.Children.Add(Text($"{e.Name} ＋ {u.With} → {u.Result}", 14, "SInk"));
            p.Children.Add(LinkButton("합성표에서 보기 ›", () => OpenCombine(e.Name, false), new Thickness(0, 4, 0, 0)));
        }
        return p;
    }

    // ================================================================ 재화 · 상점 (W8)

    string _shopQuery = "";
    int _shopIndex;          // -1 = 전체
    StackPanel? _shopList;
    TextBlock? _shopCount;
    const int ShopShowMax = 200;
    /// <summary>상점 줄 재사용 — 상점 이름이 붙는 판(전체 상점 · 검색)은 글자가 달라 따로 둠 (12-02)</summary>
    readonly Dictionary<object, Border> _shopRowShopCache = new(ReferenceEqualityComparer.Instance);

    UIElement BuildShops()
    {
        var p = new StackPanel { Margin = new Thickness(36, 0, 36, 32) };
        p.Children.Add(SectionTitle("CURRENCY", "재화 — 원 · BP · GP", 24));
        var cur = _d!.Currency;
        if (cur == null)
        {
            const string msg = "전시 데이터에 재화 안내(currency)가 없습니다 — python -I -X utf8 tools/site/gen_showcase.py 로 showcase.json 을 다시 만든 뒤 런처를 다시 빌드하세요.";
            LauncherEnv.Error(msg);
            p.Children.Add(Text(msg, 14, "SError"));
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(cur.Note)) { var n = Text(cur.Note, 14, "SInk2"); n.Margin = new Thickness(0, 0, 0, 12); p.Children.Add(n); }
            foreach (var c in cur.Cards)
            {
                var box = new StackPanel();
                var top = new StackPanel { Orientation = Orientation.Horizontal };
                top.Children.Add(Label(c.Name, 30, c.Brush));
                var k = Kicker(c.Kicker, c.Brush); k.VerticalAlignment = VerticalAlignment.Center; k.Margin = new Thickness(12, 6, 0, 0);
                top.Children.Add(k);
                box.Children.Add(top);
                box.Children.Add(Text(c.What, 14, "SInk2"));
                var cols = new Grid { Margin = new Thickness(0, 10, 0, 0) };
                cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
                cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                Add(cols, Bullets("얻는 곳", c.Earn), 0);
                Add(cols, Bullets("쓰는 곳", c.Spend), 2);
                box.Children.Add(cols);
                p.Children.Add(new Border
                {
                    Background = CardBg, BorderBrush = B("SLine"), BorderThickness = new Thickness(1), Padding = new Thickness(16, 12, 16, 14), Margin = new Thickness(0, 0, 0, 10),
                    Child = new Border { BorderBrush = B(c.Brush), BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(14, 0, 0, 0), Child = box },
                });
            }
        }

        p.Children.Add(SectionTitle("NPC SHOP", "상점 판매 목록"));
        if (_d.Shops.Count == 0)
        {
            const string msg = "전시 데이터에 상점 목록(shops)이 없습니다 — gen_showcase.py 로 다시 만드세요.";
            LauncherEnv.Error(msg);
            p.Children.Add(Text(msg, 14, "SError"));
            return Scroll(p);
        }
        p.Children.Add(Text("원작 NPC 대화의 [상점] · [BP상점] 품목 그대로 (1차 · 한국판 NPC). 값은 1개 기준.", 14, "SInk2"));
        var bar = new DockPanel { Margin = new Thickness(-10, 10, 0, 0) };
        _shopCount = new TextBlock { FontFamily = Font, FontSize = Fs(13), Foreground = B("SMuted"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), MinWidth = 44 };
        DockPanel.SetDock(_shopCount, Dock.Right);
        bar.Children.Add(_shopCount);
        bar.Children.Add(SearchBox("아이템 이름으로 찾기 (전체 상점에서)", _shopQuery, q => { _shopQuery = q; RefreshShops(); }));
        p.Children.Add(bar);
        var chips = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        var all = new RadioButton { Content = "전체 상점", GroupName = "shop", Style = Res<Style>("Chip"), IsChecked = _shopIndex < 0 };
        all.Checked += (_, _) => { _shopIndex = -1; RefreshShops(); };
        chips.Children.Add(all);
        for (int i = 0; i < _d.Shops.Count; i++)
        {
            int idx = i;
            var s = _d.Shops[i];
            var rb = new RadioButton { Content = string.IsNullOrEmpty(s.Chip) ? $"{s.Name} · {s.Label}" : s.Chip, GroupName = "shop", Style = Res<Style>("Chip"), IsChecked = _shopIndex == i, ToolTip = $"{s.Name} ({s.Map}) · {s.Label} {s.Items.Count}가지" };
            rb.Checked += (_, _) => { _shopIndex = idx; RefreshShops(); };
            chips.Children.Add(rb);
        }
        p.Children.Add(chips);
        _shopList = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        p.Children.Add(_shopList);
        RefreshShops();
        return Scroll(p);
    }

    static StackPanel Bullets(string title, List<string> lines)
    {
        var sp = new StackPanel();
        sp.Children.Add(Label(title, 13, "SMuted"));
        foreach (var l in lines)
        {
            var t = Text("· " + l, 14, "SInk"); t.Margin = new Thickness(0, 3, 0, 0);
            sp.Children.Add(t);
        }
        return sp;
    }

    void RefreshShops()
    {
        if (_shopList == null) return;
        foreach (var old in _shopList.Children.OfType<Panel>()) old.Children.Clear();   // 재사용 줄 떼어 두기
        _shopList.Children.Clear();
        // 검색어가 있으면 전체 상점에서, 없으면 고른 상점(또는 전체)
        var shops = _shopIndex >= 0 && _shopQuery.Length == 0 ? new[] { _d!.Shops[_shopIndex] } : _d!.Shops.ToArray();
        var rows = new List<(Showcase.Shop Shop, Showcase.ShopItem Item)>();
        foreach (var s in shops)
            foreach (var it in s.Items)
                if (_shopQuery.Length == 0 || it.Name.Contains(_shopQuery, StringComparison.OrdinalIgnoreCase) || it.Kind.Contains(_shopQuery, StringComparison.OrdinalIgnoreCase))
                    rows.Add((s, it));
        if (_shopCount != null) _shopCount.Text = $"{rows.Count}가지";
        if (shops.Length == 1)
        {
            var s = shops[0];
            var h = Text($"{s.Name} ({s.Map}) · {s.Label}", 17, "SInk"); h.Margin = new Thickness(0, 4, 0, 8);
            _shopList.Children.Add(h);
        }
        if (rows.Count == 0) { _shopList.Children.Add(Text("찾는 조건에 맞는 물건이 없습니다.", 15, "SMuted")); return; }
        var wrap = new WrapPanel();
        bool showShop = shops.Length > 1;
        foreach (var (s, it) in rows.Take(ShopShowMax)) wrap.Children.Add(CachedCard(it, () => ShopRow(s, it, showShop), showShop ? _shopRowShopCache : null));
        _shopList.Children.Add(wrap);
        if (rows.Count > ShopShowMax)
            _shopList.Children.Add(Text($"{rows.Count}가지 중 {ShopShowMax}가지만 보입니다 — 상점을 고르거나 검색으로 좁혀 주세요.", 14, "SMagenta"));
    }

    static Border ShopRow(Showcase.Shop s, Showcase.ShopItem it, bool showShop)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(58) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Add(g, new Border { Width = 50, Height = 50, VerticalAlignment = VerticalAlignment.Center, Background = FieldBg, BorderBrush = B("SLine"), BorderThickness = new Thickness(1), Child = ImgOrMissing(it.Icon, 46, 46) }, 0);
        var mid = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        mid.Children.Add(Text(it.Name, 14, "SInk"));
        mid.Children.Add(Label(showShop ? $"{it.Kind} · {s.Name} {s.Label}" : it.Kind, 12, "SMuted"));
        Add(g, mid, 1);
        bool bp = s.Currency == "bp";
        var price = Label(bp ? $"{it.Price:N0} BP" : $"{it.Price:N0}원", 15, bp ? "SCyan" : "SLime");
        price.VerticalAlignment = VerticalAlignment.Center;
        Add(g, price, 2);
        return new Border { Width = 374, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(8, 6, 12, 6), Background = CardBg, BorderBrush = B("SLine"), BorderThickness = new Thickness(1), Child = g };
    }
}
