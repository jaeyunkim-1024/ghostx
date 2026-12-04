using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace GhostX.Launcher;

/// <summary>
/// 전시 탭 「피드백」 게시판 (전시 피드백 W7 — 사용자: 로그인한 회원이 피드백을 남기는 메뉴, 친구끼리 기본 CRUD).
/// API = server/src/GhostX.Api/FeedbackEndpoints.cs (/feedback, 액세스 토큰). 모든 회원이 모든 글 · 댓글을 보고, 수정 · 삭제는 작성자만(서버가 계정으로 검사 → 남의 것 403).
/// 로그인 전 = 안내만 (API 가 로그인한 회원에게만 열려 있어 목록도 로그인 뒤 — 사용자 말 "로그인한 회원일 경우" 기준).
/// 화면: 목록(최신순 · 15개씩 쪽) → 읽기(댓글) · 쓰기/수정 폼 · 삭제 확인(화면 안 확인 줄). 실패는 서버 한글 문구 그대로 + launcher.log.
/// HTML 미리보기 gen_showcase_preview.py 의 BuildFeedback 은 같은 모양의 가짜 예시(동작 없음).
/// 분류 탭(2026-12-01 사용자 피드백 #42, 031): 「QA」(QA · 고칠 점 — 처리 상태 칩 있음) · 「정보공유」(회원끼리 정보 공유 — 처리 상태가 의미 없어 칩 숨김).
///   목록 · 글쓰기는 지금 고른 탭 분류로, 수정 폼에서 분류를 옮길 수 있음. 기존 글은 전부 QA.
/// 사진 첨부(2026-12-04, 037): 글쓰기 · 수정 폼 [사진 추가], 글 보기 = 본문 아래 그림 — ShowcaseView.FeedbackImages.cs. 인게임 [리포트] 글(스크린샷 1장)도 여기서 보임.
/// </summary>
public sealed partial class ShowcaseView
{
    const int FbTitleMax = 100, FbBodyMax = 4000, FbCommentMax = 1000;   // 서버 FeedbackEndpoints 와 같은 값

    /// <summary>분류 (서버 FeedbackEndpoints.CategoryLabels 와 같은 순서): 0 QA · 1 정보공유</summary>
    static readonly (string Label, string Desc)[] FbCategories =
    {
        ("QA", "고칠 점 · 버그 · 바라는 점을 남겨 주세요. 관리자가 처리 상태(요청 · 진행 중 · 처리 완료 · 거절)를 붙입니다."),
        ("정보공유", "공략 · 팁 · 알아낸 것을 나눠 주세요 (예: 미션 6 여는 방법). 처리 상태는 붙지 않습니다."),
    };
    const int FbCategoryQa = 0;

    readonly LauncherApi? _api;
    readonly Func<Task<string?>> _token;
    string? _signedName;
    StackPanel? _fb;
    ScrollViewer? _fbScroll;
    int _fbPage = 1;
    int _fbCategory = FbCategoryQa;

    /// <summary>MainWindow 가 로그인 · 로그아웃 때 부름 → 피드백 · 공지사항 탭을 그 상태로 다시 그림</summary>
    public void SetSignedIn(string? name)
    {
        _signedName = name;
        _fbPage = 1;
        _ntPage = 1;
        _pages[TabFeedback] = null;
        _pages[TabNotice] = null;
        if (_current == TabFeedback) Rebuild(TabFeedback);
        if (_current == TabNotice) Rebuild(TabNotice);
    }

    static string FbCategoryName(int c) => c >= 0 && c < FbCategories.Length ? FbCategories[c].Label : $"알 수 없음({c})";

    /// <summary>QA · 정보공유 탭 줄 (합성표 합성/생성 칩과 같은 Chip 모양). 누르면 그 분류 1쪽</summary>
    StackPanel FbCategoryTabs()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, -4, 0, 10) };
        for (int i = 0; i < FbCategories.Length; i++)
        {
            int cat = i;
            var rb = new RadioButton { Content = FbCategories[i].Label, GroupName = "fbcat", Style = Res<Style>("Chip"), IsChecked = _fbCategory == cat, Margin = new Thickness(0, 0, 6, 0) };
            rb.Checked += (_, _) => { if (_fbCategory == cat) return; _fbCategory = cat; _ = FbListAsync(1); };
            row.Children.Add(rb);
        }
        return row;
    }

    UIElement BuildFeedback()
    {
        _fb = new StackPanel { Margin = new Thickness(36, 0, 36, 32) };
        _fbScroll = Scroll(_fb);
        if (_signedName == null) FbSignedOut();
        else _ = FbListAsync(_fbPage);
        return _fbScroll;
    }

    void FbReset(string kicker, string title)
    {
        _fb!.Children.Clear();
        _fbScroll?.ScrollToTop();
        _fb.Children.Add(SectionTitle(kicker, title, 24));
    }

    TextBlock FbStatus(string text, string brush = "SMuted")
    {
        var t = Text(text, 14, brush); t.Margin = new Thickness(0, 4, 0, 8);
        return t;
    }

    void FbSignedOut()
    {
        FbReset("FEEDBACK", "피드백");
        var box = new StackPanel();
        box.Children.Add(Text("로그인하면 피드백을 남길 수 있습니다", 20, "SInk"));
        var d = Text("오른쪽 패널에서 로그인하면 피드백 글을 읽고 쓸 수 있습니다. 게시판은 로그인한 회원만 볼 수 있고, 내가 쓴 글 · 댓글만 고치거나 지울 수 있습니다.", 14, "SInk2");
        d.Margin = new Thickness(0, 6, 0, 0);
        box.Children.Add(d);
        _fb!.Children.Add(Card(box, new Thickness(0, 4, 0, 0), B("SCyan")));
    }

    /// <summary>토큰 받기 — 실패면 화면에 이유</summary>
    async Task<string?> FbTokenAsync(Panel errorHost)
    {
        if (_api == null) { errorHost.Children.Add(FbStatus("런처 설정 오류로 서버에 연결할 수 없습니다 (위쪽 안내 확인).", "SError")); return null; }
        var t = await _token();
        if (t == null) errorHost.Children.Add(FbStatus("로그인 정보를 확인하지 못했습니다 — 오른쪽에서 다시 로그인해 주세요.", "SError"));
        return t;
    }

    static string When(DateTime t) => t.ToString("yyyy.MM.dd HH:mm");

    /// <summary>처리 상태 칩 (028 — 관리자 메뉴 「피드백」이 바꿈): 0 요청 · 1 진행 중 · 2 처리 완료 · 3 거절. 제목 옆에 붙임</summary>
    static readonly (string Label, string Brush)[] FbStatusChips = { ("요청", "SMuted"), ("진행 중", "SOrange"), ("처리 완료", "SLime"), ("거절", "SError") };

    static Border FbChip(string label, string brush, double size = 12) => new()
    {
        BorderBrush = B(brush), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(2),
        Padding = new Thickness(7, 1, 7, 1), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = label, FontFamily = Font, FontSize = Fs(size), Foreground = B(brush) },
    };

    static Border FbStatusChip(int status, double size = 12)
    {
        if (status < 0 || status >= FbStatusChips.Length)
        {
            LauncherEnv.Error($"피드백 처리 상태 값이 이상함: {status} (0~3 이어야 함) — '알 수 없음' 칩으로 표시");
            return FbChip($"알 수 없음({status})", "SMuted", size);
        }
        var (label, brush) = FbStatusChips[status];
        return FbChip(label, brush, size);
    }

    static InlineUIContainer FbInlineChip(Border chip) => new(chip) { BaselineAlignment = BaselineAlignment.Center };

    // ---------------------------------------------------------------- 목록

    async Task FbListAsync(int page)
    {
        _fbPage = Math.Max(1, page);
        FbReset("FEEDBACK", "피드백");
        _fb!.Children.Add(FbCategoryTabs());
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var write = new Button { Style = Res<Style>("SPrimary"), Content = "글쓰기" };
        write.Click += (_, _) => FbForm(null);
        DockPanel.SetDock(write, Dock.Right);
        top.Children.Add(write);
        var desc = Text(FbCategories[_fbCategory].Desc + " 수정 · 삭제는 쓴 사람만 할 수 있습니다.", 14, "SInk2");
        desc.VerticalAlignment = VerticalAlignment.Center; desc.Margin = new Thickness(0, 0, 12, 0);
        top.Children.Add(desc);
        _fb!.Children.Add(top);
        var status = FbStatus("불러오는 중…");
        _fb.Children.Add(status);

        var tok = await FbTokenAsync(_fb);
        if (tok == null) { _fb.Children.Remove(status); return; }
        var r = await _api!.FeedbackListAsync(tok, _fbPage, _fbCategory);
        if (!r.Ok)
        {
            LauncherEnv.Error($"피드백 목록 실패: {r.Message}");
            status.Text = r.Message; status.Foreground = B("SError");
            return;
        }
        _fb.Children.Remove(status);
        var list = r.Value!;

        var table = new Grid();
        foreach (var w in new[] { new GridLength(70), new GridLength(1, GridUnitType.Star), new GridLength(140), new GridLength(150) })
            table.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        void Row(int row, UIElement[] cells, Brush? bg, Action? click)
        {
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var line = new Border { Background = bg ?? Brushes.Transparent, BorderBrush = B("SLine"), BorderThickness = new Thickness(0, 0, 0, 1) };
            Add(table, line, 0, row); Grid.SetColumnSpan(line, 4);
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
        Row(0, new UIElement[] { Cell("번호", 13, "SMuted", TextAlignment.Center), Cell("제목", 13, "SMuted"), Cell("작성자", 13, "SMuted", TextAlignment.Center), Cell("날짜", 13, "SMuted", TextAlignment.Center) }, HeadBg, null);
        int n = 1;
        foreach (var post in list.Posts)
        {
            var id = post.Id;
            var title = Cell(post.Title, 15, "SInk");
            if (post.Category == FbCategoryQa) title.Inlines.Add(FbInlineChip(FbStatusChip(post.Status)));   // 정보공유 = 처리 상태 없음 (#42)
            if (post.Comments > 0) title.Inlines.Add(new Run($"  [{post.Comments}]") { Foreground = B("SCyan") });
            if (post.Mine) title.Inlines.Add(new Run("  내 글") { Foreground = B("SLime"), FontSize = Fs(12) });
            Row(n++, new UIElement[] { Cell(id.ToString(), 13, "SMuted", TextAlignment.Center), title, Cell(post.Author, 14, "SInk2", TextAlignment.Center), Cell(post.CreatedAt.ToString("yyyy.MM.dd"), 13, "SMuted", TextAlignment.Center) },
                null, () => _ = FbPostAsync(id));
        }
        _fb.Children.Add(table);
        if (list.Posts.Count == 0) _fb.Children.Add(FbStatus(list.Total == 0 ? $"아직 {FbCategoryName(_fbCategory)} 글이 없습니다. 첫 글을 남겨 주세요." : "이 쪽에는 글이 없습니다."));

        int pages = Math.Max(1, (list.Total + list.PageSize - 1) / Math.Max(1, list.PageSize));
        var pager = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 16, 0, 0) };
        var prev = new Button { Style = Res<Style>("SSecondary"), Content = "‹ 이전", IsEnabled = _fbPage > 1 };
        prev.Click += (_, _) => _ = FbListAsync(_fbPage - 1);
        var next = new Button { Style = Res<Style>("SSecondary"), Content = "다음 ›", IsEnabled = _fbPage < pages };
        next.Click += (_, _) => _ = FbListAsync(_fbPage + 1);
        var info = Label($"{_fbPage} / {pages}", 15, "SInk2"); info.VerticalAlignment = VerticalAlignment.Center; info.Margin = new Thickness(16, 0, 16, 0);
        pager.Children.Add(prev); pager.Children.Add(info); pager.Children.Add(next);
        _fb.Children.Add(pager);
        _fb.Children.Add(Text($"전체 {list.Total}개", 12, "SMuted"));
    }

    // ---------------------------------------------------------------- 읽기 · 댓글

    async Task FbPostAsync(long id)
    {
        FbReset("FEEDBACK", "피드백");
        _fb!.Children.Add(LinkButton("← 목록으로", () => _ = FbListAsync(_fbPage), new Thickness(0, -6, 0, 8)));
        var status = FbStatus("불러오는 중…");
        _fb.Children.Add(status);
        var tok = await FbTokenAsync(_fb);
        if (tok == null) { _fb.Children.Remove(status); return; }
        var r = await _api!.FeedbackGetAsync(tok, id);
        if (!r.Ok)
        {
            LauncherEnv.Error($"피드백 글 {id} 읽기 실패: {r.Message}");
            status.Text = r.Message; status.Foreground = B("SError");
            return;
        }
        _fb.Children.Remove(status);
        var post = r.Value!;

        var head = new Border { BorderBrush = B("SInk"), BorderThickness = new Thickness(0, 2, 0, 1), Padding = new Thickness(4, 12, 4, 12), Background = HeadBg };
        var hs = new StackPanel();
        var htitle = Text(post.Title, 22, "SInk");
        htitle.Inlines.Add(FbInlineChip(FbChip(FbCategoryName(post.Category), "SCyan", 13)));
        if (post.Category == FbCategoryQa) htitle.Inlines.Add(FbInlineChip(FbStatusChip(post.Status, 13)));   // 정보공유 = 처리 상태 없음 (#42)
        hs.Children.Add(htitle);
        hs.Children.Add(Label($"{post.Author}   ·   {When(post.CreatedAt)}" + (post.UpdatedAt is { } u ? $"   ·   수정 {When(u)}" : ""), 13, "SMuted"));
        head.Child = hs;
        _fb.Children.Add(head);
        var body = Text(post.Body, 15, "SInk"); body.Margin = new Thickness(4, 16, 4, 20);
        _fb.Children.Add(body);
        _ = FbShowImagesAsync(_fb, post.Id, post.Images);   // 첨부 사진 (037) — 자리는 지금 바로, 그림은 받는 대로 (ShowcaseView.FeedbackImages.cs)

        var msg = FbStatus("");
        if (post.Mine)
        {
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var edit = new Button { Style = Res<Style>("SSecondary"), Content = "수정", Margin = new Thickness(0, 0, 8, 0) };
            edit.Click += (_, _) => FbForm(post);
            var del = DangerButton("삭제");
            del.Click += (_, _) => FbConfirm(actions, "이 글을 삭제할까요? 댓글도 함께 지워집니다.", async () =>
            {
                var t = await _token();
                if (t == null) { msg.Text = "로그인 정보를 확인하지 못했습니다 — 다시 로그인해 주세요."; msg.Foreground = B("SError"); return; }
                var d = await _api.FeedbackDeleteAsync(t, post.Id);
                if (!d.Ok) { LauncherEnv.Error($"피드백 글 {post.Id} 삭제 실패: {d.Message}"); msg.Text = d.Message; msg.Foreground = B("SError"); return; }
                LauncherEnv.Info($"피드백 글 삭제: {post.Id}");
                await FbListAsync(_fbPage);
            });
            actions.Children.Add(edit); actions.Children.Add(del);
            _fb.Children.Add(actions);
        }
        _fb.Children.Add(msg);

        // ---- 댓글
        _fb.Children.Add(SubHead($"댓글 {post.Comments.Count}", 10));
        foreach (var c in post.Comments) _fb.Children.Add(FbComment(post.Id, c));
        if (post.Comments.Count == 0) _fb.Children.Add(FbStatus("아직 댓글이 없습니다."));

        var box = new TextBox { Style = Res<Style>("SArea"), Height = 96, MaxLength = FbCommentMax, Margin = new Thickness(0, 10, 0, 0) };
        _fb.Children.Add(box);
        var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var send = new Button { Style = Res<Style>("SPrimary"), Content = "댓글 쓰기" };
        DockPanel.SetDock(send, Dock.Right);
        row.Children.Add(send);
        var count = Label($"0 / {FbCommentMax}", 12, "SMuted"); count.VerticalAlignment = VerticalAlignment.Center;
        box.TextChanged += (_, _) => count.Text = $"{box.Text.Length} / {FbCommentMax}";
        row.Children.Add(count);
        _fb.Children.Add(row);
        var cmsg = FbStatus("");
        _fb.Children.Add(cmsg);
        send.Click += async (_, _) =>
        {
            var text = box.Text.Trim();
            if (text.Length == 0) { cmsg.Text = "댓글 내용을 입력해 주세요."; cmsg.Foreground = B("SError"); box.Focus(); return; }
            send.IsEnabled = false;
            var t = await _token();
            var res = t == null ? null : await _api.CommentCreateAsync(t, post.Id, text);
            send.IsEnabled = true;
            if (res == null || !res.Ok)
            {
                var m = res?.Message ?? "로그인 정보를 확인하지 못했습니다 — 다시 로그인해 주세요.";
                LauncherEnv.Error($"피드백 댓글 쓰기 실패 (글 {post.Id}): {m}");
                cmsg.Text = m; cmsg.Foreground = B("SError");
                return;
            }
            await FbPostAsync(post.Id);
        };
    }

    static Button DangerButton(string text) =>
        new() { Style = Res<Style>("SSecondary"), Content = text, Foreground = B("SError"), BorderBrush = B("SError") };

    /// <summary>삭제 확인 — 버튼 줄을 "정말 …? [삭제] [취소]" 로 바꿈 (창 띄우지 않음)</summary>
    static void FbConfirm(Panel actions, string question, Func<Task> yes)
    {
        var saved = actions.Children.Cast<UIElement>().ToList();
        actions.Children.Clear();
        var q = Text(question, 14, "SError", wrap: false); q.VerticalAlignment = VerticalAlignment.Center; q.Margin = new Thickness(0, 0, 10, 0);
        var ok = DangerButton("삭제");
        var cancel = new Button { Style = Res<Style>("SSecondary"), Content = "취소", Margin = new Thickness(8, 0, 0, 0) };
        ok.Click += async (_, _) => { ok.IsEnabled = cancel.IsEnabled = false; await yes(); ok.IsEnabled = cancel.IsEnabled = true; };
        cancel.Click += (_, _) => { actions.Children.Clear(); foreach (var s in saved) actions.Children.Add(s); };
        actions.Children.Add(q); actions.Children.Add(ok); actions.Children.Add(cancel);
    }

    UIElement FbComment(long postId, LauncherApi.FeedbackComment c)
    {
        var sp = new StackPanel();
        var head = new DockPanel();
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(actions, Dock.Right);
        head.Children.Add(actions);
        var who = new TextBlock { FontFamily = Font, FontSize = Fs(14), Foreground = B("SInk"), VerticalAlignment = VerticalAlignment.Center };
        who.Inlines.Add(new Run(c.Author) { Foreground = c.Admin ? B("SCyan") : B("SInk") });
        if (c.Admin) who.Inlines.Add(FbInlineChip(FbChip("관리자", "SCyan", 11)));
        who.Inlines.Add(new Run($"   {When(c.CreatedAt)}" + (c.UpdatedAt is { } u ? $" · 수정 {When(u)}" : "")) { Foreground = B("SMuted"), FontSize = Fs(12) });
        head.Children.Add(who);
        sp.Children.Add(head);
        var body = Text(c.Body, 14, "SInk2"); body.Margin = new Thickness(0, 4, 0, 0);
        sp.Children.Add(body);
        var msg = FbStatus("");
        msg.Visibility = Visibility.Collapsed;
        sp.Children.Add(msg);
        void Fail(string m) { LauncherEnv.Error($"피드백 댓글 {c.Id} 실패: {m}"); msg.Text = m; msg.Foreground = B("SError"); msg.Visibility = Visibility.Visible; }

        if (c.Mine)
        {
            var edit = LinkButton("수정", () => { });
            var del = LinkButton("삭제", () => { }, new Thickness(12, 0, 0, 0));
            del.Foreground = B("SError");
            edit.Click += (_, _) =>
            {
                // 본문 자리에 입력칸 + [저장] [취소]
                var idx = sp.Children.IndexOf(body);
                var box = new TextBox { Style = Res<Style>("SArea"), Height = 80, MaxLength = FbCommentMax, Text = c.Body, Margin = new Thickness(0, 6, 0, 0) };
                var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 0) };
                var save = new Button { Style = Res<Style>("SPrimary"), Content = "저장" };
                var cancel = new Button { Style = Res<Style>("SSecondary"), Content = "취소", Margin = new Thickness(8, 0, 0, 0) };
                row.Children.Add(save); row.Children.Add(cancel);
                sp.Children.RemoveAt(idx);
                sp.Children.Insert(idx, box);
                sp.Children.Insert(idx + 1, row);
                actions.Visibility = Visibility.Collapsed;
                cancel.Click += (_, _) => { sp.Children.Remove(box); sp.Children.Remove(row); sp.Children.Insert(idx, body); actions.Visibility = Visibility.Visible; };
                save.Click += async (_, _) =>
                {
                    var text = box.Text.Trim();
                    if (text.Length == 0) { Fail("댓글 내용을 입력해 주세요."); return; }
                    save.IsEnabled = false;
                    var t = await _token();
                    var res = t == null ? null : await _api!.CommentUpdateAsync(t, c.Id, text);
                    save.IsEnabled = true;
                    if (res == null || !res.Ok) { Fail(res?.Message ?? "로그인 정보를 확인하지 못했습니다 — 다시 로그인해 주세요."); return; }
                    await FbPostAsync(postId);
                };
            };
            del.Click += (_, _) => FbConfirm(actions, "이 댓글을 삭제할까요?", async () =>
            {
                var t = await _token();
                var res = t == null ? null : await _api!.CommentDeleteAsync(t, c.Id);
                if (res == null || !res.Ok) { Fail(res?.Message ?? "로그인 정보를 확인하지 못했습니다 — 다시 로그인해 주세요."); return; }
                await FbPostAsync(postId);
            });
            actions.Children.Add(edit); actions.Children.Add(del);
        }
        // 관리자 댓글(거절 사유 등)은 왼쪽 시안 줄 + 옅은 바탕으로 구분 — 회원은 고치거나 지울 수 없음(Mine = false)
        return c.Admin
            ? new Border { BorderBrush = B("SCyan"), BorderThickness = new Thickness(3, 0, 0, 1), Background = B("SCyanTint"), Padding = new Thickness(10, 10, 4, 10), Child = sp }
            : new Border { BorderBrush = B("SLine"), BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(4, 10, 4, 10), Child = sp };
    }

    // ---------------------------------------------------------------- 쓰기 · 수정

    void FbForm(LauncherApi.FeedbackPost? post)
    {
        FbReset("FEEDBACK", post == null ? "피드백 쓰기" : "피드백 수정");
        // 분류 (#42): 새 글 = 지금 보던 탭, 수정 = 그 글 분류 — 여기서 옮길 수 있음
        int category = post?.Category ?? _fbCategory;
        _fb!.Children.Add(Label("분류", 14, "SInk2"));
        var cats = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        var catDesc = Label(FbCategories[Math.Clamp(category, 0, FbCategories.Length - 1)].Desc, 12, "SMuted");
        catDesc.TextWrapping = TextWrapping.Wrap; catDesc.Margin = new Thickness(0, 0, 0, 12);
        for (int i = 0; i < FbCategories.Length; i++)
        {
            int cat = i;
            var rb = new RadioButton { Content = FbCategories[i].Label, GroupName = "fbformcat", Style = Res<Style>("Chip"), IsChecked = category == cat, Margin = new Thickness(0, 0, 6, 0) };
            rb.Checked += (_, _) => { category = cat; catDesc.Text = FbCategories[cat].Desc; };
            cats.Children.Add(rb);
        }
        _fb.Children.Add(cats);
        _fb.Children.Add(catDesc);
        _fb.Children.Add(Label("제목", 14, "SInk2"));
        var title = new TextBox { Style = Res<Style>("SBox"), Height = 42, MaxLength = FbTitleMax, Text = post?.Title ?? "", Margin = new Thickness(0, 6, 0, 0) };
        _fb.Children.Add(title);
        var tcount = Label("", 12, "SMuted"); tcount.HorizontalAlignment = HorizontalAlignment.Right; tcount.Margin = new Thickness(0, 4, 0, 10);
        _fb.Children.Add(tcount);
        _fb.Children.Add(Label("내용", 14, "SInk2"));
        var body = new TextBox { Style = Res<Style>("SArea"), Height = 300, MaxLength = FbBodyMax, Text = post?.Body ?? "", Margin = new Thickness(0, 6, 0, 0) };
        _fb.Children.Add(body);
        var bcount = Label("", 12, "SMuted"); bcount.HorizontalAlignment = HorizontalAlignment.Right; bcount.Margin = new Thickness(0, 4, 0, 0);
        _fb.Children.Add(bcount);
        void Counts() { tcount.Text = $"{title.Text.Length} / {FbTitleMax}"; bcount.Text = $"{body.Text.Length} / {FbBodyMax}"; }
        title.TextChanged += (_, _) => Counts();
        body.TextChanged += (_, _) => Counts();
        Counts();

        var msg = FbStatus("");
        var att = new FbAttach();
        _fb.Children.Add(FbAttachEditor(att, post, msg));   // 사진 첨부 (037, ShowcaseView.FeedbackImages.cs)
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var ok = new Button { Style = Res<Style>("SPrimary"), Content = post == null ? "등록" : "수정 완료" };
        var cancel = new Button { Style = Res<Style>("SSecondary"), Content = "취소", Margin = new Thickness(8, 0, 0, 0) };
        cancel.Click += (_, _) => { if (post == null) _ = FbListAsync(_fbPage); else _ = FbPostAsync(post.Id); };
        ok.Click += async (_, _) =>
        {
            var t1 = title.Text.Trim(); var t2 = body.Text.Trim();
            if (t1.Length == 0) { msg.Text = "제목을 입력해 주세요."; msg.Foreground = B("SError"); title.Focus(); return; }
            if (t2.Length == 0) { msg.Text = "내용을 입력해 주세요."; msg.Foreground = B("SError"); body.Focus(); return; }
            ok.IsEnabled = false;
            msg.Text = "보내는 중…"; msg.Foreground = B("SMuted");
            var tok = await _token();
            if (tok == null) { ok.IsEnabled = true; msg.Text = "로그인 정보를 확인하지 못했습니다 — 다시 로그인해 주세요."; msg.Foreground = B("SError"); return; }
            var files = att.Added.Select(a => a.File).ToList();
            if (post == null)
            {
                // 사진이 있으면 글과 사진을 한 번에(multipart — 하나라도 틀리면 글도 안 써짐), 없으면 예전 JSON 그대로
                var r = files.Count > 0 ? await _api!.FeedbackCreateFormAsync(tok, t1, t2, category, files) : await _api!.FeedbackCreateAsync(tok, t1, t2, category);
                ok.IsEnabled = true;
                if (!r.Ok) { LauncherEnv.Error($"피드백 글 쓰기 실패: {r.Message}"); msg.Text = r.Message; msg.Foreground = B("SError"); return; }
                LauncherEnv.Info($"피드백 글 씀: {r.Value!.Id} ({FbCategoryName(category)}, 사진 {files.Count}장)");
                _fbCategory = category;   // 목록으로 돌아가면 쓴 글의 분류 탭
                await FbPostAsync(r.Value.Id);
            }
            else
            {
                var r = await _api!.FeedbackUpdateAsync(tok, post.Id, t1, t2, category);
                if (!r.Ok) { ok.IsEnabled = true; LauncherEnv.Error($"피드백 글 {post.Id} 수정 실패: {r.Message}"); msg.Text = r.Message; msg.Foreground = B("SError"); return; }
                // 글은 고쳐졌음 → 뺀 사진 지우고 새 사진 붙이기. 실패하면 그 자리에서 알리고 폼을 닫지 않음 (몰래 넘기지 않음)
                foreach (var iid in att.Removed.ToList())
                {
                    var d = await _api.FeedbackImageDeleteAsync(tok, iid);
                    if (!d.Ok && d.Status != 404) { ok.IsEnabled = true; LauncherEnv.Error($"피드백 글 {post.Id} 사진 {iid} 지우기 실패: {d.Message}"); msg.Text = "글은 고쳤지만 사진을 지우지 못했습니다: " + d.Message; msg.Foreground = B("SError"); return; }
                    att.Removed.Remove(iid);
                }
                if (files.Count > 0)
                {
                    var a = await _api.FeedbackAddImagesAsync(tok, post.Id, files);
                    if (!a.Ok) { ok.IsEnabled = true; LauncherEnv.Error($"피드백 글 {post.Id} 사진 붙이기 실패: {a.Message}"); msg.Text = "글은 고쳤지만 사진을 올리지 못했습니다: " + a.Message; msg.Foreground = B("SError"); return; }
                }
                ok.IsEnabled = true;
                _fbCategory = category;
                await FbPostAsync(post.Id);
            }
        };
        row.Children.Add(ok); row.Children.Add(cancel);
        _fb.Children.Add(row);
        _fb.Children.Add(msg);
        title.Focus();
    }
}
