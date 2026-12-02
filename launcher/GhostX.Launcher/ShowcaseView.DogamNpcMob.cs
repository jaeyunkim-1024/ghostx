using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace GhostX.Launcher;

/// <summary>
/// 전시 탭 「도감」 — NPC · 몬스터 (피드백 #41, 2026-12-01). 요괴병기 도감(ShowcaseView.Dogam.cs)과 같은 구성: 목록(검색 · 분류 칩) → 카드 → 상세.
/// 데이터 = showcase.json npc_dogam · mob_dogam (tools/site/gen_showcase.py npc_dogam_block · mob_dogam_block — data/*.csv, 1차만).
/// 그림 = 변환 모델 렌더(docs/showcase/icons/npc · mob). 렌더가 없는 항목은 「그림 없음」 그대로 (다른 그림으로 대체 안 함).
/// 데이터가 없는 칸(있는 곳 · 기능 · 인사말 · 드롭 등)은 머리째 숨김. 드롭은 아이템 이름만 전부 (확률 · 운영 배율은 공개 안 함). 아이템 → 몬스터 역조회는 ShowcaseView.DogamItem.cs (#30).
/// HTML 미리보기 gen_showcase_preview.py 의 BuildNpcDogam · BuildMobDogam 과 같은 배치 · 값.
/// </summary>
public sealed partial class ShowcaseView
{
    /// <summary>도감 카드 · 상세 그림 칸 — 그림이 없으면 「그림 없음」 글자</summary>
    static UIElement DogamPic(string icon, double size)
    {
        if (!string.IsNullOrEmpty(icon)) return ImgOrMissing(icon, size, size);
        var t = Label("그림 없음", 12, "SMuted");
        t.HorizontalAlignment = HorizontalAlignment.Center;
        t.VerticalAlignment = VerticalAlignment.Center;
        return t;
    }

    /// <summary>도감 목록 위쪽 공용: 제목 · 안내 · 검색 · 개수 · 분류 칩</summary>
    StackPanel DogamTop(string kicker, string title, string intro, string hint, string query, Action<string> search, out TextBlock count,
        string allLabel, IEnumerable<string> chips, string chosen, string group, Action<string> pick)
    {
        var top = new StackPanel { Margin = new Thickness(24, 6, 24, 6) };
        top.Children.Add(SectionTitle(kicker, title, 4));
        var bar = new DockPanel();
        var it = Text(intro, 14, "SInk2", wrap: false);
        it.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(it, Dock.Left);
        bar.Children.Add(it);
        count = new TextBlock { FontFamily = Font, FontSize = Fs(13), Foreground = B("SMuted"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), MinWidth = 44 };
        DockPanel.SetDock(count, Dock.Right);
        bar.Children.Add(count);
        bar.Children.Add(SearchBox(hint, query, search));
        top.Children.Add(bar);
        var wrap = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        var all = new RadioButton { Content = allLabel, GroupName = group, Style = Res<Style>("Chip"), IsChecked = chosen.Length == 0 };
        all.Checked += (_, _) => pick("");
        wrap.Children.Add(all);
        foreach (var c in chips)
        {
            var v = c;
            var rb = new RadioButton { Content = v, GroupName = group, Style = Res<Style>("Chip"), IsChecked = chosen == v };
            rb.Checked += (_, _) => pick(v);
            wrap.Children.Add(rb);
        }
        top.Children.Add(wrap);
        return top;
    }

    UIElement DogamEmpty(string kicker, string title, string key)
    {
        var top = new StackPanel { Margin = new Thickness(24, 6, 24, 6) };
        top.Children.Add(SectionTitle(kicker, title, 4));
        var msg = $"전시 데이터에 {title}({key})이 없습니다 — python -I -X utf8 tools/site/gen_showcase.py 로 showcase.json 을 다시 만든 뒤 런처를 다시 빌드하세요.";
        LauncherEnv.Error(msg);
        top.Children.Add(Text(msg, 14, "SError"));
        return top;
    }

    Border DogamCardFrame(string icon, string name, IEnumerable<(string Text, string Brush)> lines, Action open)
    {
        var sp = new StackPanel();
        sp.Children.Add(new Border
        {
            Width = 86, Height = 86, HorizontalAlignment = HorizontalAlignment.Center, Background = FieldBg, BorderBrush = B("SLine"), BorderThickness = new Thickness(1),
            Child = DogamPic(icon, 80),
        });
        var n = Text(name, 15, "SInk"); n.TextAlignment = TextAlignment.Center; n.Margin = new Thickness(0, 8, 0, 0);
        sp.Children.Add(n);
        foreach (var (t, brush) in lines)
        {
            if (string.IsNullOrEmpty(t)) continue;
            var l = Text(t, 12, brush); l.TextAlignment = TextAlignment.Center; l.LineHeight = double.NaN;
            sp.Children.Add(l);
        }
        var c = new Border { Width = 180, Margin = new Thickness(0, 0, 10, 10), Padding = new Thickness(8, 12, 8, 10), Background = CardBg, BorderBrush = B("SLine"), BorderThickness = new Thickness(1), Child = sp };
        Hover(c);
        c.MouseLeftButtonUp += (_, _) => open();
        return c;
    }

    /// <summary>상세 머리: 큰 그림 · 작은 머리 줄 · 이름 · 설명</summary>
    static Grid DogamHead(string icon, string kicker, string name, string desc, string? badge = null)
    {
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Add(head, new Border { Width = 136, Height = 136, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left, Background = FieldBg, BorderBrush = B("SCyan"), BorderThickness = new Thickness(2), Child = DogamPic(icon, 128) }, 0);
        var right = new StackPanel();
        right.Children.Add(Kicker(kicker));
        var nm = new StackPanel { Orientation = Orientation.Horizontal };
        nm.Children.Add(Text(name, 28, "SInk", wrap: false));
        if (badge != null) { var b = Badge(badge, "SMagenta"); b.Margin = new Thickness(12, 6, 0, 0); b.VerticalAlignment = VerticalAlignment.Center; nm.Children.Add(b); }
        right.Children.Add(nm);
        if (!string.IsNullOrWhiteSpace(desc)) { var d = Text(desc, 14, "SInk2"); d.Margin = new Thickness(0, 6, 0, 0); right.Children.Add(d); }
        Add(head, right, 1);
        return head;
    }

    /// <summary>테두리 글자 딱지 (기능 · 보스 표시)</summary>
    static Border Badge(string text, string brush = "SCyan") => new()
    {
        BorderBrush = B(brush), BorderThickness = new Thickness(1), Background = FieldBg, Padding = new Thickness(8, 2, 8, 3), Margin = new Thickness(0, 0, 6, 6),
        Child = new TextBlock { Text = text, FontFamily = Font, FontSize = Fs(13), Foreground = B(brush) },
    };

    static WrapPanel Badges(IEnumerable<string> texts, string brush = "SCyan")
    {
        var w = new WrapPanel();
        foreach (var t in texts) w.Children.Add(Badge(t, brush));
        return w;
    }

    static StackPanel Lines(IEnumerable<string> lines, double size = 14)
    {
        var sp = new StackPanel();
        foreach (var l in lines) { var t = Text("· " + l, size, "SInk"); t.Margin = new Thickness(0, 0, 0, 3); sp.Children.Add(t); }
        return sp;
    }

    /// <summary>재화 · 상점 탭에서 이 NPC 상점 고르기 (NPC 도감 → 상점 링크)</summary>
    void OpenShopOf(int npc)
    {
        var i = _d!.Shops.FindIndex(s => s.Npc == npc.ToString());
        if (i < 0) { LauncherEnv.Error($"상점 탭에 NPC {npc} 상점이 없음"); return; }
        _shopIndex = i;
        _shopQuery = "";
        Rebuild(TabShops);
    }

    // ================================================================ NPC 도감

    string _npcQuery = "";
    string _npcFn = "";
    string? _npcOpen;
    ContentControl? _npcBody;
    TextBlock? _npcCount;

    UIElement BuildNpcDogam()
    {
        const string kicker = "NPC · ENCYCLOPEDIA", title = "NPC 도감";
        if (_d!.NpcDogam.Count == 0) return DogamEmpty(kicker, title, "npc_dogam");
        var root = new DockPanel();
        // 기능 칩 = 데이터에 나오는 순서 (원작 대화 선택지 머리말 그대로)
        var fns = _d.NpcDogam.SelectMany(e => e.Fn).Distinct().ToList();
        var top = DogamTop(kicker, title, $"1차 NPC {_d.NpcDogam.Count}명 — 카드를 누르면 있는 곳 · 기능 · 인사말", "이름 · 맵 · 기능으로 찾기", _npcQuery,
            q => { _npcQuery = q; _npcOpen = null; RefreshNpcDogam(); }, out var count, "전체 기능", fns, _npcFn, "nfn",
            f => { _npcFn = f; _npcOpen = null; RefreshNpcDogam(); });
        _npcCount = count;
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        _npcBody = new ContentControl { Focusable = false };
        root.Children.Add(_npcBody);
        RefreshNpcDogam();
        return root;
    }

    bool NpcMatch(Showcase.NpcEntry e) =>
        (_npcFn.Length == 0 || e.Fn.Contains(_npcFn)) &&
        (_npcQuery.Length == 0 || new[] { e.Name }.Concat(e.Fn).Concat(e.Places.Select(p => p.Map)).Concat(e.Missions)
            .Any(n => n.Contains(_npcQuery, StringComparison.OrdinalIgnoreCase)));

    void RefreshNpcDogam()
    {
        if (_npcBody == null) return;
        ReleaseList(_npcBody);
        var open = _npcOpen != null ? _d!.NpcDogam.FirstOrDefault(e => e.Id == _npcOpen) : null;
        if (open != null) { _npcBody.Content = Scroll(NpcDetail(open)); return; }
        _npcOpen = null;
        var list = _d!.NpcDogam.Where(NpcMatch).ToList();
        if (_npcCount != null) _npcCount.Text = $"{list.Count}명";
        var wrap = new WrapPanel { Margin = new Thickness(24, 4, 14, 24) };
        foreach (var e in list)
            wrap.Children.Add(CachedCard(e, () =>
            {
                var where = e.Places.Count > 0 ? e.Places[0].Map + (e.Places.Count > 1 ? $" 외 {e.Places.Count - 1}곳" : "")
                          : e.Missions.Count > 0 ? $"미션 {e.Missions.Count}곳" : "";
                var fn = e.Fn.Count > 0 ? string.Join(" · ", e.Fn.Take(3)) + (e.Fn.Count > 3 ? " …" : "") : "";
                var id = e.Id;
                return DogamCardFrame(e.Icon, e.Name, new[] { (where, "SMuted"), (fn, "SCyan") }, () => { _npcOpen = id; RefreshNpcDogam(); });
            }));
        if (list.Count == 0) wrap.Children.Add(Text("찾는 조건에 맞는 NPC 가 없습니다.", 15, "SMuted"));
        _npcBody.Content = Scroll(wrap);
    }

    UIElement NpcDetail(Showcase.NpcEntry e)
    {
        var p = new StackPanel { Margin = new Thickness(24, 2, 24, 28) };
        p.Children.Add(LinkButton("← 목록으로", () => { _npcOpen = null; RefreshNpcDogam(); }, new Thickness(0, 0, 0, 10)));
        p.Children.Add(DogamHead(e.Icon, "NPC" + (e.Places.Count > 0 ? "  ·  " + e.Places[0].Map : ""), e.Name, e.Desc));
        if (!string.IsNullOrWhiteSpace(e.Desc))
            p.Children.Add(new TextBlock { Text = "위 글 = 원작 NPC 인사말 (○○ = 내 캐릭터 이름)", FontFamily = Font, FontSize = Fs(12), Foreground = B("SMuted"), Margin = new Thickness(150, 6, 0, 0) });

        if (e.Places.Count > 0)
        {
            p.Children.Add(SubHead("있는 곳 · 기능"));
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int i = 0; i < e.Places.Count; i++)
            {
                var pl = e.Places[i];
                g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var m = Text(pl.Map, 15, "SInk"); m.Margin = new Thickness(0, 0, 8, 10);
                Add(g, m, 0, i);
                var cell = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
                if (pl.Fn.Count > 0) cell.Children.Add(Badges(pl.Fn));
                else cell.Children.Add(Text("대화 · 퀘스트", 14, "SMuted"));
                if (pl.Shop > 0)
                {
                    var shop = pl.Shop;
                    cell.Children.Add(LinkButton("상점 판매 목록 보기 ›", () => OpenShopOf(shop)));
                }
                Add(g, cell, 1, i);
            }
            p.Children.Add(g);
            p.Children.Add(Text("기능 = 원작 NPC 대화 선택지 머리말 ([상점] · [창고] 등) 그대로.", 12, "SMuted"));
        }

        if (e.QuestCount > 0)
        {
            p.Children.Add(SubHead($"주는 퀘스트 {e.QuestCount}개"));
            var q = Text(string.Join(" · ", e.Quests) + (e.QuestCount > e.Quests.Count ? $" 외 {e.QuestCount - e.Quests.Count}개" : ""), 14, "SInk");
            p.Children.Add(q);
        }

        if (e.Missions.Count > 0)
        {
            p.Children.Add(SubHead("미션에서 만남"));
            p.Children.Add(Lines(e.Missions));
        }
        return p;
    }

    // ================================================================ 몬스터 도감

    string _mobQuery = "";
    string _mobKind = "";      // "" · 일반 · 보스
    string? _mobOpen;
    ContentControl? _mobBody;
    TextBlock? _mobCount;

    UIElement BuildMobDogam()
    {
        const string kicker = "MONSTER · ENCYCLOPEDIA", title = "몬스터 도감";
        if (_d!.MobDogam.Count == 0) return DogamEmpty(kicker, title, "mob_dogam");
        var root = new DockPanel();
        var top = DogamTop(kicker, title, $"1차 몬스터 {_d.MobDogam.Count}종 — 카드를 누르면 나오는 곳 · 드롭 · BP", "이름 · 맵 · 드롭 아이템으로 찾기", _mobQuery,
            q => { _mobQuery = q; _mobOpen = null; RefreshMobDogam(); }, out var count, "전체", new[] { "일반", "보스" }, _mobKind, "mkind",
            k => { _mobKind = k; _mobOpen = null; RefreshMobDogam(); });
        _mobCount = count;
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        _mobBody = new ContentControl { Focusable = false };
        root.Children.Add(_mobBody);
        RefreshMobDogam();
        return root;
    }

    bool MobMatch(Showcase.MobEntry e) =>
        (_mobKind.Length == 0 || (_mobKind == "보스") == e.Boss) &&
        (_mobQuery.Length == 0 || new[] { e.Name }.Concat(e.Places).Concat(e.Drops).Any(n => n.Contains(_mobQuery, StringComparison.OrdinalIgnoreCase)));

    static string LvText(int a, int b) => a == b ? $"Lv {a}" : $"Lv {a}~{b}";
    static string BpText(int a, int b) => a == b ? $"{a} BP" : $"{a}~{b} BP";

    void RefreshMobDogam()
    {
        if (_mobBody == null) return;
        ReleaseList(_mobBody);
        var open = _mobOpen != null ? _d!.MobDogam.FirstOrDefault(e => e.Id == _mobOpen) : null;
        if (open != null) { _mobBody.Content = Scroll(MobDetail(open)); return; }
        _mobOpen = null;
        var list = _d!.MobDogam.Where(MobMatch).ToList();
        if (_mobCount != null) _mobCount.Text = $"{list.Count}종";
        var wrap = new WrapPanel { Margin = new Thickness(24, 4, 14, 24) };
        foreach (var e in list)
            wrap.Children.Add(CachedCard(e, () =>
            {
                var id = e.Id;
                var where = e.Places.Count > 0 ? e.Places[0] + (e.Places.Count > 1 ? $" 외 {e.Places.Count - 1}곳" : "") : "";
                return DogamCardFrame(e.Icon, e.Name,
                    new[] { (LvText(e.LvMin, e.LvMax) + (e.Boss ? " · 보스" : ""), e.Boss ? "SMagenta" : "SInk2"), (where, "SMuted") },
                    () => { _mobOpen = id; RefreshMobDogam(); });
            }));
        if (list.Count == 0) wrap.Children.Add(Text("찾는 조건에 맞는 몬스터가 없습니다.", 15, "SMuted"));
        _mobBody.Content = Scroll(wrap);
    }

    UIElement MobDetail(Showcase.MobEntry e)
    {
        var p = new StackPanel { Margin = new Thickness(24, 2, 24, 28) };
        p.Children.Add(LinkButton("← 목록으로", () => { _mobOpen = null; RefreshMobDogam(); }, new Thickness(0, 0, 0, 10)));
        p.Children.Add(DogamHead(e.Icon, "MONSTER  ·  " + (e.Boss ? "보스" : "일반"), e.Name, "", e.Boss ? "보스" : null));

        p.Children.Add(SubHead("레벨 · BP"));
        var stats = new WrapPanel();
        void Box(string label, string value, string brush = "SInk")
        {
            var b = new StackPanel();
            b.Children.Add(Label(label, 12, "SMuted"));
            b.Children.Add(Label(value, 20, brush));
            stats.Children.Add(new Border { MinWidth = 72, Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 8, 8), Background = FieldBg, BorderBrush = B("SLine"), BorderThickness = new Thickness(1), Child = b });
        }
        Box("레벨", LvText(e.LvMin, e.LvMax), "SLime");
        Box("처치 BP", BpText(e.BpMin, e.BpMax), "SCyan");
        Box("종류", e.Boss ? "보스" : "일반", e.Boss ? "SMagenta" : "SInk");
        p.Children.Add(stats);
        p.Children.Add(Text("처치 BP = 잡을 때마다 이 범위 안에서 랜덤 (몬스터별 기본값).", 12, "SMuted"));

        if (e.Places.Count > 0)
        {
            p.Children.Add(SubHead($"나오는 곳 {e.Places.Count}곳"));
            p.Children.Add(Lines(e.Places));
        }

        if (e.Variants.Count > 1)
        {
            p.Children.Add(SubHead($"같은 이름 {e.Variants.Count}종류"));
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int i = 0; i < e.Variants.Count; i++)
            {
                var v = e.Variants[i];
                g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var lv = Text($"Lv {v.Level}" + (v.Boss ? " 보스" : ""), 14, v.Boss ? "SMagenta" : "SLime"); lv.Margin = new Thickness(0, 0, 8, 8);
                Add(g, lv, 0, i);
                var bp = Text(BpText(v.BpMin, v.BpMax), 14, "SCyan"); bp.Margin = new Thickness(0, 0, 8, 8);
                Add(g, bp, 1, i);
                var pl = Text(string.Join(" · ", v.Places), 14, "SInk"); pl.Margin = new Thickness(0, 0, 0, 8);
                Add(g, pl, 2, i);
            }
            p.Children.Add(g);
        }

        // ---- 드롭 (#30): 같은 이름이라도 번호(레벨 · 나오는 곳)마다 드롭이 다르면 번호별로 나눠 보임
        bool split = e.Variants.Count > 1 && e.Variants.Any(v => !v.Drops.SequenceEqual(e.Variants[0].Drops));
        if (split)
        {
            p.Children.Add(SubHead($"드롭 {e.Drops.Count}가지 — 레벨 · 나오는 곳마다 다름"));
            foreach (var v in e.Variants)
            {
                var h = Text($"Lv {v.Level}" + (v.Boss ? " 보스" : "") + (v.Places.Count > 0 ? "  ·  " + string.Join(" · ", v.Places) : ""), 14, v.Boss ? "SMagenta" : "SLime");
                h.Margin = new Thickness(0, 4, 0, 6);
                p.Children.Add(h);
                if (v.Drops.Count > 0) p.Children.Add(Badges(v.Drops, "SInk2"));
                else p.Children.Add(Text("드롭 없음", 14, "SMuted"));
            }
        }
        else if (e.Drops.Count > 0)
        {
            p.Children.Add(SubHead($"드롭 {e.Drops.Count}가지"));
            p.Children.Add(Badges(e.Drops, "SInk2"));
        }
        if (e.Drops.Count > 0)   // 드롭이 없으면 머리째 숨김 (다른 칸과 같은 규칙)
            p.Children.Add(Text("원작 드롭표에 있는 아이템 전부 (요괴병기 · GX-Seed · 장비 먼저, 재료 · 기타는 뒤). 나오는 확률은 싣지 않습니다.", 12, "SMuted"));
        return p;
    }

    /// <summary>도감 탭 몬스터 상세 열기 (아이템 드롭 찾기 → 몬스터, #30)</summary>
    void OpenMobDogam(string id)
    {
        if (_d!.MobDogam.All(m => m.Id != id)) { LauncherEnv.Error($"몬스터 도감에 몬스터 {id} 항목이 없음 — showcase.json drop_items · mob_dogam 이 서로 맞지 않습니다 (gen_showcase.py 로 다시 만드세요)"); return; }
        _mobOpen = id;
        ShowDogamKind(2);
        RefreshMobDogam();
    }
}
