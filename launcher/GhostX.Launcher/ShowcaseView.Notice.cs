using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace GhostX.Launcher;

/// <summary>
/// 전시 탭 「공지사항」 (2026-12-01 사용자 피드백 #40 — 관리자 대시보드에서 작성, 런처는 읽기).
/// API = server/src/GhostX.Api/NoticeEndpoints.cs (/notices, 로그인 토큰 · 읽기 전용). 쓰기 · 고치기 · 숨김 · 삭제는 관리자 웹 /notices.
/// 로그인 전 = 안내만 (피드백 게시판과 같은 규칙 — API 가 로그인한 회원에게만 열려 있음).
/// 화면: 목록(고정 먼저 · 최신순 · 15개씩 쪽) → 읽기. 모양은 피드백 게시판 목록 · 읽기와 같음. 실패는 서버 한글 문구 그대로 + launcher.log.
/// </summary>
public sealed partial class ShowcaseView
{
    StackPanel? _nt;
    ScrollViewer? _ntScroll;
    int _ntPage = 1;

    UIElement BuildNotice()
    {
        _nt = new StackPanel { Margin = new Thickness(36, 0, 36, 32) };
        _ntScroll = Scroll(_nt);
        if (_signedName == null) NtSignedOut();
        else _ = NtListAsync(_ntPage);
        return _ntScroll;
    }

    void NtReset()
    {
        _nt!.Children.Clear();
        _ntScroll?.ScrollToTop();
        _nt.Children.Add(SectionTitle("NOTICE", "공지사항", 24));
    }

    void NtSignedOut()
    {
        NtReset();
        var box = new StackPanel();
        box.Children.Add(Text("로그인하면 공지사항을 볼 수 있습니다", 20, "SInk"));
        var d = Text("오른쪽 패널에서 로그인하면 운영 공지(점검 · 배포 · 이벤트 안내)를 읽을 수 있습니다.", 14, "SInk2");
        d.Margin = new Thickness(0, 6, 0, 0);
        box.Children.Add(d);
        _nt!.Children.Add(Card(box, new Thickness(0, 4, 0, 0), B("SCyan")));
    }

    async Task NtListAsync(int page)
    {
        _ntPage = Math.Max(1, page);
        NtReset();
        var status = FbStatus("불러오는 중…");
        _nt!.Children.Add(status);
        var tok = await FbTokenAsync(_nt);
        if (tok == null) { _nt.Children.Remove(status); return; }
        var r = await _api!.NoticeListAsync(tok, _ntPage);
        if (!r.Ok)
        {
            LauncherEnv.Error($"공지사항 목록 실패: {r.Message}");
            status.Text = r.Message; status.Foreground = B("SError");
            return;
        }
        _nt.Children.Remove(status);
        var list = r.Value!;

        var table = new Grid();
        foreach (var w in new[] { new GridLength(1, GridUnitType.Star), new GridLength(140), new GridLength(150) })
            table.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        void Row(int row, UIElement[] cells, Brush? bg, Action? click)
        {
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var line = new Border { Background = bg ?? Brushes.Transparent, BorderBrush = B("SLine"), BorderThickness = new Thickness(0, 0, 0, 1) };
            Add(table, line, 0, row); Grid.SetColumnSpan(line, 3);
            for (int i = 0; i < cells.Length; i++) Add(table, cells[i], i, row);
            if (click != null)
            {
                line.Cursor = Cursors.Hand;
                foreach (var c in cells) ((FrameworkElement)c).IsHitTestVisible = false;
                line.MouseEnter += (_, _) => line.Background = B("SCyanTint");
                line.MouseLeave += (_, _) => line.Background = bg ?? Brushes.Transparent;
                line.MouseLeftButtonUp += (_, _) => click();
            }
        }
        TextBlock Cell(string s, double size, string brush, TextAlignment align = TextAlignment.Left)
        {
            var t = Text(s, size, brush); t.Margin = new Thickness(10, 10, 10, 10); t.TextAlignment = align; t.VerticalAlignment = VerticalAlignment.Center;
            return t;
        }
        Row(0, new UIElement[] { Cell("제목", 13, "SMuted"), Cell("작성자", 13, "SMuted", TextAlignment.Center), Cell("날짜", 13, "SMuted", TextAlignment.Center) }, HeadBg, null);
        int n = 1;
        foreach (var it in list.Notices)
        {
            var id = it.Id;
            var title = Cell("", 15, "SInk");
            if (it.Pinned) { title.Inlines.Add(FbInlineChip(FbChip("고정", "SMagenta"))); title.Inlines.Add(new Run("  ")); }
            title.Inlines.Add(new Run(it.Title));
            // 고정 공지는 옅은 바탕으로 한 번 더 구분
            Row(n++, new UIElement[] { title, Cell(it.Author, 14, "SInk2", TextAlignment.Center), Cell(it.CreatedAt.ToString("yyyy.MM.dd"), 13, "SMuted", TextAlignment.Center) },
                it.Pinned ? ZebraBg : null, () => _ = NtReadAsync(id));
        }
        _nt.Children.Add(table);
        if (list.Notices.Count == 0) _nt.Children.Add(FbStatus(list.Total == 0 ? "아직 공지가 없습니다." : "이 쪽에는 공지가 없습니다."));

        int pages = Math.Max(1, (list.Total + list.PageSize - 1) / Math.Max(1, list.PageSize));
        if (pages > 1)
        {
            var pager = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 16, 0, 0) };
            var prev = new Button { Style = Res<Style>("SSecondary"), Content = "‹ 이전", IsEnabled = _ntPage > 1 };
            prev.Click += (_, _) => _ = NtListAsync(_ntPage - 1);
            var next = new Button { Style = Res<Style>("SSecondary"), Content = "다음 ›", IsEnabled = _ntPage < pages };
            next.Click += (_, _) => _ = NtListAsync(_ntPage + 1);
            var info = Label($"{_ntPage} / {pages}", 15, "SInk2"); info.VerticalAlignment = VerticalAlignment.Center; info.Margin = new Thickness(16, 0, 16, 0);
            pager.Children.Add(prev); pager.Children.Add(info); pager.Children.Add(next);
            _nt.Children.Add(pager);
        }
        var total = Text($"전체 {list.Total}개", 12, "SMuted"); total.Margin = new Thickness(0, 8, 0, 0);
        _nt.Children.Add(total);
    }

    async Task NtReadAsync(long id)
    {
        NtReset();
        _nt!.Children.Add(LinkButton("← 목록으로", () => _ = NtListAsync(_ntPage), new Thickness(0, -6, 0, 8)));
        var status = FbStatus("불러오는 중…");
        _nt.Children.Add(status);
        var tok = await FbTokenAsync(_nt);
        if (tok == null) { _nt.Children.Remove(status); return; }
        var r = await _api!.NoticeGetAsync(tok, id);
        if (!r.Ok)
        {
            LauncherEnv.Error($"공지 {id} 읽기 실패: {r.Message}");
            status.Text = r.Message; status.Foreground = B("SError");
            return;
        }
        _nt.Children.Remove(status);
        var it = r.Value!;
        var head = new Border { BorderBrush = B("SInk"), BorderThickness = new Thickness(0, 2, 0, 1), Padding = new Thickness(4, 12, 4, 12), Background = HeadBg };
        var hs = new StackPanel();
        var htitle = Text("", 22, "SInk");
        if (it.Pinned) { htitle.Inlines.Add(FbInlineChip(FbChip("고정", "SMagenta", 13))); htitle.Inlines.Add(new Run("  ")); }
        htitle.Inlines.Add(new Run(it.Title));
        hs.Children.Add(htitle);
        hs.Children.Add(Label($"{it.Author}   ·   {When(it.CreatedAt)}" + (it.UpdatedAt is { } u ? $"   ·   수정 {When(u)}" : ""), 13, "SMuted"));
        head.Child = hs;
        _nt.Children.Add(head);
        var body = Text(it.Body, 15, "SInk"); body.Margin = new Thickness(4, 16, 4, 20);
        _nt.Children.Add(body);
    }
}
