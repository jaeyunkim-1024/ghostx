using System.Windows;
using System.Windows.Controls;

namespace GhostX.Launcher;

/// <summary>
/// 전시 탭 「도감」 — 아이템 드롭 찾기 (GitHub #30, 2026-12-02). 아이템 이름으로 찾으면 떨어뜨리는 몬스터(이름 · 레벨 · 나오는 곳)를 보임.
/// 계기: 「앨리오의 나무조각」 은 일반 앨리오(Lv 12)가 아니라 미션 5 징벌의 앨리오(Lv 13)만 떨어뜨림 — 같은 이름 계열 몬스터를 레벨 · 나오는 곳으로 구분.
/// 데이터 = showcase.json drop_items (tools/site/gen_showcase.py mob_dogam_block — data/drops.csv · monsters.csv · spawns.csv, 1차 · 배치된 몬스터만).
/// 확률은 싣지 않음 (운영값 live_override 로 바뀌어 틀린 숫자가 됨). 그림 없음 — 원작 아이콘을 새로 잘라 넣지 않으려고 글자 목록만.
/// 목록(검색 · 종류 칩) → 줄을 누르면 상세(떨어뜨리는 몬스터 전부) → 몬스터 이름을 누르면 몬스터 도감 상세. HTML 미리보기 gen_showcase_preview.py BuildItemDogam 과 같은 배치.
/// </summary>
public sealed partial class ShowcaseView
{
    string _itemQuery = "";
    string _itemKind = "";
    string? _itemOpen;          // 상세로 연 아이템 (이름 + 종류 — 같은 이름 다른 종류가 있을 수 있음)
    ContentControl? _itemBody;
    TextBlock? _itemCount;
    const int ItemFromPreview = 2;   // 목록 줄에 미리 보이는 몬스터 수

    static string ItemKey(Showcase.DropItem e) => e.Kind + "\u0001" + e.Name;

    UIElement BuildItemDogam()
    {
        const string kicker = "ITEM · DROP", title = "아이템 드롭 찾기";
        if (_d!.DropItems.Count == 0) return DogamEmpty(kicker, title, "drop_items");
        var root = new DockPanel();
        var kinds = _d.DropItems.Select(e => e.Kind).Distinct().ToList();
        var top = DogamTop(kicker, title, $"몬스터가 떨어뜨리는 1차 아이템 {_d.DropItems.Count}가지 — 누르면 떨어뜨리는 몬스터 · 나오는 곳", "아이템 이름 · 몬스터 이름으로 찾기", _itemQuery,
            q => { _itemQuery = q; _itemOpen = null; RefreshItemDogam(); }, out var count, "전체 종류", kinds, _itemKind, "ikind",
            k => { _itemKind = k; _itemOpen = null; RefreshItemDogam(); });
        _itemCount = count;
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        _itemBody = new ContentControl { Focusable = false };
        root.Children.Add(_itemBody);
        RefreshItemDogam();
        return root;
    }

    bool ItemMatch(Showcase.DropItem e) =>
        (_itemKind.Length == 0 || e.Kind == _itemKind) &&
        (_itemQuery.Length == 0 || e.Name.Contains(_itemQuery, StringComparison.OrdinalIgnoreCase)
            || e.From.Any(f => f.Name.Contains(_itemQuery, StringComparison.OrdinalIgnoreCase)));

    static string MobLv(Showcase.DropFrom f) => $"Lv {f.Level}" + (f.Boss ? " 보스" : "");

    static string PlacesShort(List<string> places) =>
        places.Count == 0 ? "" : places[0] + (places.Count > 1 ? $" 외 {places.Count - 1}곳" : "");

    void RefreshItemDogam()
    {
        if (_itemBody == null) return;
        ReleaseList(_itemBody);
        var open = _itemOpen != null ? _d!.DropItems.FirstOrDefault(e => ItemKey(e) == _itemOpen) : null;
        if (open != null) { _itemBody.Content = Scroll(ItemDetail(open)); return; }
        _itemOpen = null;
        var list = _d!.DropItems.Where(ItemMatch).ToList();
        if (_itemCount != null) _itemCount.Text = $"{list.Count}가지";
        var sp = new StackPanel { Margin = new Thickness(24, 4, 24, 24) };
        foreach (var e in list) sp.Children.Add(CachedCard(e, () => ItemRow(e)));
        if (list.Count == 0) sp.Children.Add(Text("찾는 조건에 맞는 아이템이 없습니다. 몬스터가 떨어뜨리지 않는 아이템(상점 · 퀘스트 보상 등)은 여기 없습니다.", 15, "SMuted"));
        _itemBody.Content = Scroll(sp);
    }

    Border ItemRow(Showcase.DropItem e)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 12, 0) };
        left.Children.Add(Text(e.Name, 15, "SInk"));
        left.Children.Add(Label($"{e.Kind} · 몬스터 {e.From.Count}종", 12, "SMuted"));
        Add(g, left, 0);
        var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        foreach (var f in e.From.Take(ItemFromPreview))
        {
            var t = Text($"{f.Name}  {MobLv(f)}" + (f.Places.Count > 0 ? "  ·  " + PlacesShort(f.Places) : ""), 14, f.Boss ? "SMagenta" : "SInk2");
            t.LineHeight = double.NaN;
            t.Margin = new Thickness(0, 0, 0, 2);
            right.Children.Add(t);
        }
        if (e.From.Count > ItemFromPreview) right.Children.Add(Label($"외 {e.From.Count - ItemFromPreview}종 — 누르면 전부", 12, "SMuted"));
        Add(g, right, 1);
        var c = new Border { Margin = new Thickness(0, 0, 0, 8), Padding = new Thickness(14, 10, 14, 10), Background = CardBg, BorderBrush = B("SLine"), BorderThickness = new Thickness(1), Child = g };
        Hover(c);
        var key = ItemKey(e);
        c.MouseLeftButtonUp += (_, _) => { _itemOpen = key; RefreshItemDogam(); };
        return c;
    }

    UIElement ItemDetail(Showcase.DropItem e)
    {
        var p = new StackPanel { Margin = new Thickness(24, 2, 24, 28) };
        p.Children.Add(LinkButton("← 목록으로", () => { _itemOpen = null; RefreshItemDogam(); }, new Thickness(0, 0, 0, 10)));
        p.Children.Add(Kicker($"ITEM  ·  {e.Kind}"));
        p.Children.Add(Text(e.Name, 28, "SInk"));

        p.Children.Add(SubHead($"떨어뜨리는 몬스터 {e.From.Count}종"));
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int i = 0; i < e.From.Count; i++)
        {
            var f = e.From[i];
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var mob = f.Mob;
            var link = LinkButton($"{f.Name} ›", () => OpenMobDogam(mob), new Thickness(0, 0, 8, 10));
            link.VerticalAlignment = VerticalAlignment.Top;
            Add(g, link, 0, i);
            var lv = Text(MobLv(f), 14, f.Boss ? "SMagenta" : "SLime"); lv.Margin = new Thickness(0, 0, 8, 10);
            Add(g, lv, 1, i);
            var pl = Text(f.Places.Count > 0 ? string.Join("\n", f.Places) : "-", 14, "SInk"); pl.Margin = new Thickness(0, 0, 0, 10);
            Add(g, pl, 2, i);
        }
        p.Children.Add(g);
        p.Children.Add(Text("이름이 비슷해도 레벨 · 나오는 곳이 다르면 다른 몬스터입니다 (예: 앨리오 · 징벌의 앨리오 · 미궁의 앨리오). 몬스터 이름을 누르면 몬스터 도감 상세. 나오는 확률은 싣지 않습니다.", 12, "SMuted"));
        return p;
    }
}
