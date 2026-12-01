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
///   머리 줄(버전 · 빌드 · 프로토콜)과 -Notes 로 쓴 변경 내용만 보여 줌. 표시는 글자 그대로(마크다운 ** 만 지움).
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
            var body = Text(changes.Length > 0 ? changes : "이 버전은 따로 적은 변경 내용이 없습니다.", 15, changes.Length > 0 ? "SInk" : "SMuted");
            body.Margin = new Thickness(0, 10, 0, 0);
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

    static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception e) { LauncherEnv.Error($"브라우저 열기 실패 ({url}): {e.Message}"); }
    }
}
