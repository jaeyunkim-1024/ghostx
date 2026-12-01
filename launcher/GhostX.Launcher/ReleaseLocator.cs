using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GhostX.Launcher;

/// <summary>
/// releaseSource → 실제 release.json 위치 (DEPLOY 2026-11-30).
/// 문제: 사용자 결정으로 -beta 같은 SemVer 프리릴리스는 GitHub "Pre-release" 로 올린다. 그런데 GitHub 의
///   https://github.com/&lt;소유자&gt;/&lt;레포&gt;/releases/latest/download/release.json 은 사전 릴리스를 건너뛰어(정식 릴리스만) 404 가 남.
/// 그래서 releaseSource 가 이 "latest" 주소면 GitHub API(/repos/&lt;소유자&gt;/&lt;레포&gt;/releases, 로그인 없이 IP 당 시간당 60회)로
///   초안이 아닌 릴리스 중 release.json 이 붙은 것 가운데 태그 SemVer 가 가장 높은 판(사전 릴리스 포함)을 골라
///   https://github.com/&lt;소유자&gt;/&lt;레포&gt;/releases/download/&lt;태그&gt;/release.json 로 바꾼다. 같은 폴더의 런처 exe · manifest · 조각도 그 태그에서 받음.
///   한 번 찾은 결과는 60초 동안 다시 씀([다시 확인] 연타로 한도를 다 쓰지 않게).
/// 다른 출처(로컬 경로 · 다른 주소 · 태그를 박은 주소)는 그대로. 실패는 이유를 담은 IOException (몰래 다른 곳으로 바꾸지 않음).
/// </summary>
public static class ReleaseLocator
{
    static readonly Regex GitHubLatest = new(@"^https://github\.com/([^/]+)/([^/]+)/releases/latest/download/([^/?#]+)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly HttpClient Http = CreateHttp();
    static readonly object Gate = new();
    static (string From, string To, DateTime At)? _cache;

    static HttpClient CreateHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd($"GhostX-Launcher/{LauncherEnv.LauncherVersion}");   // GitHub API 는 User-Agent 필수
        h.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return h;
    }

    sealed class GhAsset { public string Name { get; set; } = ""; }
    sealed class GhRelease
    {
        public string Tag_Name { get; set; } = "";
        public string? Name { get; set; }
        public bool Draft { get; set; }
        public bool Prerelease { get; set; }
        public string? Body { get; set; }
        public DateTime? Published_At { get; set; }
        public string? Html_Url { get; set; }
        public List<GhAsset> Assets { get; set; } = new();
    }
    static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    // GitHub 릴리스 목록 한 번 받은 것 — 최신 판 찾기 · 릴리즈 노트(#40)가 같이 씀 (60초, IP 당 시간당 60회 한도 아끼기)
    static (string Api, List<GhRelease> List, DateTime At)? _listCache;

    /// <summary>/repos/{owner}/{repo}/releases 받기 (60초 캐시). 실패는 이유를 담은 IOException</summary>
    static async Task<List<GhRelease>> FetchReleasesAsync(string owner, string repo, CancellationToken ct)
    {
        var api = $"https://api.github.com/repos/{owner}/{repo}/releases?per_page=30";
        lock (Gate)
        {
            if (_listCache is { } lc && lc.Api == api && DateTime.UtcNow - lc.At < TimeSpan.FromSeconds(60)) return lc.List;
        }
        List<GhRelease> list;
        try
        {
            using var res = await Http.GetAsync(api, ct);
            if (!res.IsSuccessStatusCode)
            {
                var code = (int)res.StatusCode;
                bool limited = (code == 403 || code == 429) && res.Headers.TryGetValues("x-ratelimit-remaining", out var rem) && rem.FirstOrDefault() == "0";
                throw new IOException(limited
                    ? "GitHub 조회 한도(로그인 없이 시간당 60회)를 넘었습니다. 잠시 뒤(최대 1시간) 다시 시도해 주세요."
                    : GameUpdater.HttpReason(code));
            }
            list = JsonSerializer.Deserialize<List<GhRelease>>(await res.Content.ReadAsStringAsync(ct), Json) ?? new();
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            throw new IOException($"GitHub 릴리스 목록을 받지 못했습니다: {api}\n{e.Message}", e);
        }
        lock (Gate) _listCache = (api, list, DateTime.UtcNow);
        return list;
    }

    /// <summary>릴리즈 노트 한 판 (런처 「릴리즈 노트」 탭 — #40)</summary>
    public sealed record ReleaseNote(string Tag, string Title, bool Prerelease, DateTime? PublishedAt, string Body, string? Url);

    /// <summary>
    /// 릴리즈 노트 목록 (#40, 2026-12-01) — releaseSource 가 GitHub 릴리스 주소면 그 레포의 공개 릴리스(초안 제외)를 SemVer 높은 순으로.
    /// 공개 레포의 공개 정보라 토큰 없이 런처가 직접 받음 (서버 · 비밀값 없음). GitHub 주소가 아니면(로컬 3-1 등) 이유를 담은 IOException.
    /// </summary>
    public static async Task<List<ReleaseNote>> ReleaseNotesAsync(string releaseSource, CancellationToken ct)
    {
        var src = GameUpdater.ResolveSource(releaseSource);
        var m = GitHubRepo.Match(src);
        if (!m.Success) throw new IOException($"릴리즈 노트는 GitHub 릴리스에서 받습니다 — 이 런처의 업데이트 출처가 GitHub 가 아닙니다: {src}");
        var list = await FetchReleasesAsync(m.Groups[1].Value, m.Groups[2].Value, ct);
        return list
            .Where(r => !r.Draft)
            .Select(r => (r, ok: GxSemVer.TryParse(r.Tag_Name, out var v), v))
            .OrderByDescending(x => x.ok).ThenByDescending(x => x.v).ThenByDescending(x => x.r.Published_At)
            .Select(x => new ReleaseNote(x.r.Tag_Name, string.IsNullOrWhiteSpace(x.r.Name) ? x.r.Tag_Name : x.r.Name!, x.r.Prerelease, x.r.Published_At, x.r.Body ?? "", x.r.Html_Url))
            .ToList();
    }

    static readonly Regex GitHubRepo = new(@"^https://github\.com/([^/]+)/([^/]+)/releases/", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>GitHub "latest" 주소면 사전 릴리스까지 포함한 최고 SemVer 판의 주소로, 아니면 GameUpdater.ResolveSource 그대로</summary>
    public static async Task<string> ResolveAsync(string releaseSource, CancellationToken ct)
    {
        var src = GameUpdater.ResolveSource(releaseSource);
        var m = GitHubLatest.Match(src);
        if (!m.Success) return src;
        lock (Gate)
        {
            if (_cache is { } c && c.From == src && DateTime.UtcNow - c.At < TimeSpan.FromSeconds(60)) return c.To;
        }
        string owner = m.Groups[1].Value, repo = m.Groups[2].Value, file = Uri.UnescapeDataString(m.Groups[3].Value);
        List<GhRelease> list;
        try
        {
            list = await FetchReleasesAsync(owner, repo, ct);
        }
        catch (IOException e)
        {
            throw new IOException($"최신 릴리스를 찾지 못했습니다.\n{e.Message}", e);
        }
        GhRelease? best = null;
        GxSemVer? bestVer = null;
        foreach (var r in list)
        {
            if (r.Draft || !r.Assets.Any(a => a.Name.Equals(file, StringComparison.OrdinalIgnoreCase))) continue;
            if (!GxSemVer.TryParse(r.Tag_Name, out var v)) continue;
            if (bestVer == null || v > bestVer) { best = r; bestVer = v; }
        }
        if (best == null)
            throw new IOException($"GitHub 릴리스 중 {file} 이 붙은 판이 없습니다 (아직 올리지 않았거나 태그가 SemVer 가 아님): https://github.com/{owner}/{repo}/releases");
        var to = $"https://github.com/{owner}/{repo}/releases/download/{Uri.EscapeDataString(best.Tag_Name)}/{Uri.EscapeDataString(file)}";
        lock (Gate)
        {
            if (_cache is not { } prev || prev.To != to)
                LauncherEnv.Info($"최신 릴리스 {best.Tag_Name}{(best.Prerelease ? " (사전 릴리스)" : "")} ← GitHub API");
            _cache = (src, to, DateTime.UtcNow);
        }
        return to;
    }
}
