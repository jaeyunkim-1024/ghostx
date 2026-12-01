using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace GhostX.Launcher;

/// <summary>
/// 전시 탭 「릴리즈 노트」 (2026-12-01 사용자 피드백 #40 — 배포된 각 버전의 릴리스 노트 목록).
/// 출처 = 런처가 업데이트를 받는 GitHub Releases 그대로(ReleaseLocator.ReleaseNotesAsync — 공개 레포의 공개 정보라 토큰 · 서버 없이 런처가 직접,
///   최신 판 찾기와 같은 목록 캐시(60초)를 같이 써 GitHub 조회 한도(로그인 없이 IP 당 시간당 60회)를 아낌). 로그인 없이 볼 수 있음.
/// 노트 본문 = tools/dist/publish_release.ps1 이 쓰는 릴리스 설명. 그 안의 설치 안내(모든 판에 같은 글)는 빼고
///   머리 줄(버전 · 빌드 · 프로토콜)과 -Notes / -NotesFile 로 쓴 변경 내용만 보여 줌. 마크다운 ** 는 지우고,
///   이슈 #8(12-02): ##/### 소제목 · -/* 글머리표(내어쓰기) · 빈 줄 문단 간격 · 일반 문단을 나눠 표시(RlParse). 예전 한 줄 노트는 그대로 한 문단.
/// 실패(한도 · 연결 · GitHub 출처 아님)는 이유를 화면 + launcher.log 에 (몰래 비우지 않음).
/// </summary>
public sealed partial class ShowcaseView
{
    /// <summary>launcher.json releaseSource — MainWindow 가 넣음 (없으면 설정 오류 안내)</summary>
    public string? ReleaseSource { get; init; }

    StackPanel? _rl;

    /// <summary>publish_release.ps1 본문의 설치 안내 끝 줄 — 이 줄 뒤가 -Notes(변경 내용)</summary>
    const string ReleaseBoilerplateEnd = "직접 받을 필요 없음.";

    UIElement BuildReleases()
    {
        _rl = new StackPanel { Margin = new Thickness(36, 0, 36, 32) };
        var sv = Scroll(_rl);
        _ = RlLoadAsync();
        return sv;
    }

    async Task RlLoadAsync()
    {
        _rl!.Children.Clear();
        _rl.Children.Add(SectionTitle("RELEASE NOTES", "릴리즈 노트", 24));
        var top = new DockPanel { Margin = new Thickness(0, -6, 0, 10) };
        var refresh = new Button { Style = Res<Style>("SSecondary"), Content = "새로 고침" };
        refresh.Click += (_, _) => _ = RlLoadAsync();
        DockPanel.SetDock(refresh, Dock.Right);
        top.Children.Add(refresh);
        var desc = Text("배포된 버전마다 바뀐 내용입니다. 맨 위가 최신이고, 런처는 켤 때 최신 판으로 알아서 업데이트합니다.", 14, "SInk2");
        desc.VerticalAlignment = VerticalAlignment.Center; desc.Margin = new Thickness(0, 0, 12, 0);
        top.Children.Add(desc);
        _rl.Children.Add(top);
        var status = FbStatus("불러오는 중…");
        _rl.Children.Add(status);

        if (string.IsNullOrWhiteSpace(ReleaseSource))
        {
            status.Text = "런처 설정 오류로 릴리스 정보를 받을 곳을 모릅니다 (오른쪽 위 안내 확인)."; status.Foreground = B("SError");
            LauncherEnv.Error("릴리즈 노트: launcher.json releaseSource 없음");
            return;
        }
        List<ReleaseLocator.ReleaseNote> notes;
        try
        {
            notes = await ReleaseLocator.ReleaseNotesAsync(ReleaseSource, CancellationToken.None);
        }
        catch (Exception e)
        {
            LauncherEnv.Error($"릴리즈 노트 받기 실패: {e.Message}");
            status.Text = e.Message; status.Foreground = B("SError");
            return;
        }
        _rl.Children.Remove(status);
        if (notes.Count == 0) { _rl.Children.Add(FbStatus("아직 배포된 버전이 없습니다.")); return; }

        var current = LauncherEnv.LauncherVersion;
        for (int i = 0; i < notes.Count; i++)
        {
            var n = notes[i];
            var (meta, changes) = SplitReleaseBody(n.Body);
            var sp = new StackPanel();
            var head = Text("", 20, "SInk");
            head.Inlines.Add(new Run(n.Title));
            if (i == 0) head.Inlines.Add(FbInlineChip(FbChip("최신", "SLime")));
            if (n.Prerelease) head.Inlines.Add(FbInlineChip(FbChip("베타", "SOrange")));
            if (GxSemVer.TryParse(n.Tag, out var tv) && GxSemVer.TryParse(current, out var cv) && tv.CompareTo(cv) == 0)
                head.Inlines.Add(FbInlineChip(FbChip("지금 런처", "SCyan")));
            sp.Children.Add(head);
            var sub = n.PublishedAt is { } at ? $"{n.Tag}   ·   {When(at.ToLocalTime())}" : n.Tag;
            if (meta.Length > 0) sub += $"   ·   {meta}";
            var subT = Text(sub, 13, "SMuted"); subT.Margin = new Thickness(0, 2, 0, 0);
            sp.Children.Add(subT);
            UIElement body;
            if (changes.Length > 0) body = RlBody(changes);
            else body = Text("이 버전은 따로 적은 변경 내용이 없습니다.", 15, "SMuted");
            ((FrameworkElement)body).Margin = new Thickness(0, 10, 0, 0);
            sp.Children.Add(body);
            if (!string.IsNullOrWhiteSpace(n.Url))
            {
                var url = n.Url!;
                sp.Children.Add(LinkButton("GitHub 에서 보기 ›", () => OpenUrl(url), new Thickness(0, 8, 0, 0)));
            }
            _rl.Children.Add(Card(sp, new Thickness(0, 0, 0, 10), i == 0 ? B("SLime") : null));
        }
    }

    /// <summary>
    /// 릴리스 본문 → (머리 줄, 변경 내용). publish_release.ps1 모양(첫 줄 = "GhostX 리메이크 · v… · 게임 빌드 … · 프로토콜 …", 설치 안내, 끝 줄 뒤 -Notes)이면
    /// 머리 줄에서 앞 "GhostX 리메이크 · v… ·" 를 떼고 설치 안내를 뺌. 모양이 다르면(손으로 쓴 노트) 본문 전체를 변경 내용으로.
    /// </summary>
    internal static (string Meta, string Changes) SplitReleaseBody(string body)
    {
        var text = body.Replace("\r\n", "\n").Replace("**", "").Trim();
        var end = text.IndexOf(ReleaseBoilerplateEnd, StringComparison.Ordinal);
        if (end < 0) return ("", text);
        var firstLine = text.Split('\n')[0].Trim();
        var meta = Regex.Replace(firstLine, @"^GhostX 리메이크\s*·\s*v\S+\s*(\([^)]*\))?\s*·\s*", "");
        var changes = text[(end + ReleaseBoilerplateEnd.Length)..].Trim();
        return (meta, changes);
    }

    /// <summary>변경 내용 한 덩어리 (이슈 #8): 소제목 · 글머리표 항목 · 일반 문단. GapBefore = 앞에 빈 줄이 있었는지(문단 간격)</summary>
    internal enum RlKind { Heading, Bullet, Paragraph }
    internal readonly record struct RlBlock(RlKind Kind, string Text, bool GapBefore);

    /// <summary>
    /// 변경 내용(간단한 마크다운) → 덩어리 (이슈 #8 — 2026-12-02).
    ///   `## 제목` / `### 제목` → 소제목, `- 항목` / `* 항목` → 글머리표, 빈 줄 → 다음 덩어리 앞 간격,
    ///   나머지 줄 → 일반 문단(이어지는 일반 줄은 한 문단에 줄바꿈으로). 예전 한 줄 노트(` · ` 구분)는 그대로 한 문단.
    /// </summary>
    internal static List<RlBlock> RlParse(string changes)
    {
        var list = new List<RlBlock>();
        bool gap = false;
        var para = new List<string>();
        bool paraGap = false;
        void FlushPara()
        {
            if (para.Count == 0) return;
            list.Add(new RlBlock(RlKind.Paragraph, string.Join("\n", para), paraGap));
            para.Clear();
        }
        foreach (var raw in changes.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.TrimEnd();
            var t = line.TrimStart();
            if (t.Length == 0) { FlushPara(); gap = list.Count > 0; continue; }
            var h = Regex.Match(t, @"^#{1,6}\s+(.*)$");
            var b = Regex.Match(t, @"^[-*]\s+(.*)$");
            if (h.Success) { FlushPara(); list.Add(new RlBlock(RlKind.Heading, h.Groups[1].Value.Trim().TrimEnd('#').TrimEnd(), gap)); gap = false; }
            else if (b.Success) { FlushPara(); list.Add(new RlBlock(RlKind.Bullet, b.Groups[1].Value.Trim(), gap)); gap = false; }
            else
            {
                if (para.Count == 0) paraGap = gap;
                para.Add(t);
                gap = false;
            }
        }
        FlushPara();
        return list;
    }

    /// <summary>덩어리 → 화면: 소제목 = 17 굵게 + 위 간격, 항목 = • + 내어쓰기(줄바꿈돼도 글 시작 줄 유지), 빈 줄 = 문단 간격</summary>
    static StackPanel RlBody(string changes)
    {
        var sp = new StackPanel();
        foreach (var blk in RlParse(changes))
        {
            bool first = sp.Children.Count == 0;
            FrameworkElement el;
            double top;
            switch (blk.Kind)
            {
                case RlKind.Heading:
                    var ht = Text(blk.Text, 17, "SInk");
                    ht.FontWeight = FontWeights.Bold;
                    el = ht; top = first ? 0 : (blk.GapBefore ? 16 : 12);
                    break;
                case RlKind.Bullet:
                    var g = new Grid();
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Fs(18)) });
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    var dot = Text("•", 15, "SCyan", false);
                    var bt = Text(blk.Text, 15, "SInk");
                    Grid.SetColumn(bt, 1);
                    g.Children.Add(dot); g.Children.Add(bt);
                    el = g; top = first ? 0 : (blk.GapBefore ? 10 : 2);
                    break;
                default:
                    el = Text(blk.Text, 15, "SInk");
                    top = first ? 0 : (blk.GapBefore ? 10 : 4);
                    break;
            }
            el.Margin = new Thickness(0, top, 0, 0);
            sp.Children.Add(el);
        }
        return sp;
    }

    static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception e) { LauncherEnv.Error($"브라우저 열기 실패 ({url}): {e.Message}"); }
    }
}
