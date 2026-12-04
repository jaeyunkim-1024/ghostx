using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;

namespace GhostX.Launcher;

/// <summary>
/// 런처가 쓰는 API (server/src/GhostX.Api — AuthEndpoints · Program /health). JSON 은 camelCase.
/// 요청 · 응답 형태는 GhostX.Shared.Api.ApiModels 와 같다(런처는 Shared 를 참조하지 않으므로 필요한 것만 다시 적음).
/// 실패는 서버가 준 한국어 Message 를 그대로, 연결 실패는 이유를 붙여 돌려준다.
/// </summary>
public sealed class LauncherApi
{
    // ---- DTO ----
    public sealed class HealthDb { public bool Ok { get; set; } public int Migrations { get; set; } public string? Error { get; set; } }
    public sealed class Health { public string Status { get; set; } = ""; public int Protocol { get; set; } public string DataVersion { get; set; } = ""; public HealthDb? Db { get; set; } }
    public sealed class EmailCodeResult { public int ExpiresInSeconds { get; set; } }
    public sealed class LoginResult { public string AccessToken { get; set; } = ""; public int ExpiresIn { get; set; } public string Name { get; set; } = ""; }
    sealed class ApiError { public string Code { get; set; } = ""; public string Message { get; set; } = ""; }

    public sealed class Result<T>
    {
        public bool Ok { get; init; }
        public T? Value { get; init; }
        public int Status { get; init; }
        public string Code { get; init; } = "";
        public string Message { get; init; } = "";
    }

    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    readonly HttpClient _http;
    public string BaseUrl { get; }

    public LauncherApi(HttpClient http)
    {
        _http = http;
        BaseUrl = http.BaseAddress?.ToString().TrimEnd('/') ?? "";
    }

    public static LauncherApi Create(string apiBase) =>
        new(new HttpClient { BaseAddress = new Uri(apiBase.TrimEnd('/') + "/"), Timeout = TimeSpan.FromSeconds(10) });

    public Task<Result<Health>> HealthAsync(CancellationToken ct = default) => Send<Health>(HttpMethod.Get, "health", null, ct);

    /// <summary>초대 코드(전시 피드백 W10 · 마이그레이션 025)는 메일 보내기 전에 서버가 검사</summary>
    public Task<Result<EmailCodeResult>> EmailCodeAsync(string email, string inviteCode, CancellationToken ct = default) =>
        Send<EmailCodeResult>(HttpMethod.Post, "auth/email-code", new { email, inviteCode }, ct);

    public Task<Result<LoginResult>> RegisterAsync(string inviteCode, string email, string code, string password, string name, CancellationToken ct = default) =>
        Send<LoginResult>(HttpMethod.Post, "auth/register", new { inviteCode, email, code, password, name }, ct);

    public Task<Result<LoginResult>> LoginAsync(string email, string password, CancellationToken ct = default) =>
        Send<LoginResult>(HttpMethod.Post, "auth/login", new { email, password }, ct);

    // ---- 피드백 게시판 (전시 피드백 W7 — server/src/GhostX.Api/FeedbackEndpoints.cs, 로그인 토큰 필요) ----
    public sealed class FeedbackSummary { public long Id { get; set; } public string Title { get; set; } = ""; public string Author { get; set; } = ""; public int Comments { get; set; } /** 분류 0 QA · 1 정보공유 (031) */ public int Category { get; set; } /** 처리 상태 0 요청 · 1 진행 중 · 2 처리 완료 · 3 거절 (028) */ public int Status { get; set; } public DateTime CreatedAt { get; set; } public DateTime? UpdatedAt { get; set; } public bool Mine { get; set; } }
    public sealed class FeedbackList { public int Page { get; set; } public int PageSize { get; set; } public int Total { get; set; } public List<FeedbackSummary> Posts { get; set; } = new(); }
    public sealed class FeedbackComment { public long Id { get; set; } public string Body { get; set; } = ""; public string Author { get; set; } = ""; public DateTime CreatedAt { get; set; } public DateTime? UpdatedAt { get; set; } public bool Mine { get; set; } /** 관리자 댓글 (거절 사유 등 — 028) */ public bool Admin { get; set; } }
    public sealed class FeedbackPost
    {
        public long Id { get; set; }
        public string Title { get; set; } = "";
        public string Body { get; set; } = "";
        public string Author { get; set; } = "";
        /// <summary>분류 0 QA · 1 정보공유 (031)</summary>
        public int Category { get; set; }
        /// <summary>처리 상태 0 요청 · 1 진행 중 · 2 처리 완료 · 3 거절 (028)</summary>
        public int Status { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public bool Mine { get; set; }
        /// <summary>첨부 그림 번호 (037, 올린 순) — FeedbackImageAsync 로 받음</summary>
        public List<long> Images { get; set; } = new();
        public List<FeedbackComment> Comments { get; set; } = new();
    }
    public sealed class Created { public long Id { get; set; } }
    public sealed class Empty { }

    public Task<Result<FeedbackList>> FeedbackListAsync(string token, int page, int category, CancellationToken ct = default) => Send<FeedbackList>(HttpMethod.Get, $"feedback?page={page}&category={category}", null, ct, token);
    public Task<Result<FeedbackPost>> FeedbackGetAsync(string token, long id, CancellationToken ct = default) => Send<FeedbackPost>(HttpMethod.Get, $"feedback/{id}", null, ct, token);
    public Task<Result<Created>> FeedbackCreateAsync(string token, string title, string body, int category, CancellationToken ct = default) => Send<Created>(HttpMethod.Post, "feedback", new { title, body, category }, ct, token);
    public Task<Result<Empty>> FeedbackUpdateAsync(string token, long id, string title, string body, int category, CancellationToken ct = default) => Send<Empty>(HttpMethod.Put, $"feedback/{id}", new { title, body, category }, ct, token);
    public Task<Result<Empty>> FeedbackDeleteAsync(string token, long id, CancellationToken ct = default) => Send<Empty>(HttpMethod.Delete, $"feedback/{id}", null, ct, token);
    // ---- 사진 첨부 (037, 사용자 요청 2026-12-04 — 서버 FeedbackEndpoints CreateForm · AddImages · GetImage · DeleteImage) ----
    public sealed record ImageFile(string Name, byte[] Data, string Mime);

    /// <summary>사진 첨부 글쓰기 (multipart title · body · category · images) — 글과 그림을 서버가 한 번에 씀</summary>
    public Task<Result<Created>> FeedbackCreateFormAsync(string token, string title, string body, int category, IReadOnlyList<ImageFile> images, CancellationToken ct = default)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(title), "title" },
            { new StringContent(body), "body" },
            { new StringContent(category.ToString()), "category" },
        };
        AddImages(form, images);
        return SendUpload<Created>($"feedback/form", form, token, ct);
    }

    /// <summary>내 글에 사진 더 붙이기 (204)</summary>
    public Task<Result<Empty>> FeedbackAddImagesAsync(string token, long postId, IReadOnlyList<ImageFile> images, CancellationToken ct = default)
    {
        var form = new MultipartFormDataContent();
        AddImages(form, images);
        return SendUpload<Empty>($"feedback/{postId}/images", form, token, ct);
    }

    public Task<Result<Empty>> FeedbackImageDeleteAsync(string token, long imageId, CancellationToken ct = default) => Send<Empty>(HttpMethod.Delete, $"feedback/images/{imageId}", null, ct, token);

    static void AddImages(MultipartFormDataContent form, IReadOnlyList<ImageFile> images)
    {
        foreach (var img in images)
        {
            var part = new ByteArrayContent(img.Data);
            part.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(img.Mime);
            form.Add(part, "images", img.Name);
        }
    }

    /// <summary>그림 바이트 받기 (로그인 토큰 필요 — WPF Image 가 직접 못 받으므로 여기서 받아 넘김)</summary>
    public async Task<Result<byte[]>> FeedbackImageAsync(string token, long imageId, CancellationToken ct = default)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"feedback/images/{imageId}");
            req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
            using var res = await Upload.SendAsync(req, ct);
            if (res.IsSuccessStatusCode) return new Result<byte[]> { Ok = true, Value = await res.Content.ReadAsByteArrayAsync(ct), Status = (int)res.StatusCode };
            return await ErrorOf<byte[]>(res, ct);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return Fail<byte[]>(0, "timeout", $"서버 응답 시간이 초과됐습니다 ({BaseUrl})."); }
        catch (HttpRequestException e) { return Fail<byte[]>(0, "connect", $"서버에 연결할 수 없습니다 ({BaseUrl}). [{e.Message}]"); }
    }

    /// <summary>사진 올리기 · 받기용 — 몇 MB 를 보내므로 기본 10초보다 긴 90초 (같은 주소)</summary>
    HttpClient Upload => _upload ??= new HttpClient { BaseAddress = _http.BaseAddress, Timeout = TimeSpan.FromSeconds(90) };
    HttpClient? _upload;

    async Task<Result<T>> SendUpload<T>(string path, MultipartFormDataContent form, string token, CancellationToken ct)
    {
        try
        {
            using (form)
            using (var req = new HttpRequestMessage(HttpMethod.Post, path) { Content = form })
            {
                req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
                using var res = await Upload.SendAsync(req, ct);
                if (!res.IsSuccessStatusCode) return await ErrorOf<T>(res, ct);
                var text = await res.Content.ReadAsStringAsync(ct);
                if (res.StatusCode == System.Net.HttpStatusCode.NoContent || text.Length == 0) return new Result<T> { Ok = true, Status = (int)res.StatusCode };
                try
                {
                    var v = JsonSerializer.Deserialize<T>(text, Json);
                    return v == null ? Fail<T>((int)res.StatusCode, "bad_response", "서버 응답이 비어 있습니다.") : new Result<T> { Ok = true, Value = v, Status = (int)res.StatusCode };
                }
                catch (JsonException e) { return Fail<T>((int)res.StatusCode, "bad_response", $"서버 응답을 읽지 못했습니다: {e.Message}"); }
            }
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return Fail<T>(0, "timeout", $"사진을 보내는 중 시간이 초과됐습니다 ({BaseUrl})."); }
        catch (HttpRequestException e) { return Fail<T>(0, "connect", $"서버에 연결할 수 없습니다 ({BaseUrl}). 서버가 켜져 있는지 확인해 주세요. [{e.Message}]"); }
    }

    static async Task<Result<T>> ErrorOf<T>(HttpResponseMessage res, CancellationToken ct)
    {
        var text = await res.Content.ReadAsStringAsync(ct);
        ApiError? err = null;
        try { err = JsonSerializer.Deserialize<ApiError>(text, Json); } catch (JsonException) { }
        if (err != null && !string.IsNullOrWhiteSpace(err.Message)) return Fail<T>((int)res.StatusCode, err.Code, err.Message);
        if (res.StatusCode == System.Net.HttpStatusCode.RequestEntityTooLarge) return Fail<T>(413, "too_large", "사진이 너무 큽니다. 한 장 3MB · 글 하나에 4장까지 올릴 수 있습니다.");
        return Fail<T>((int)res.StatusCode, "http", $"서버 오류 (HTTP {(int)res.StatusCode}).");
    }

    public Task<Result<Created>> CommentCreateAsync(string token, long postId, string body, CancellationToken ct = default) => Send<Created>(HttpMethod.Post, $"feedback/{postId}/comments", new { body }, ct, token);
    public Task<Result<Empty>> CommentUpdateAsync(string token, long id, string body, CancellationToken ct = default) => Send<Empty>(HttpMethod.Put, $"feedback/comments/{id}", new { body }, ct, token);
    public Task<Result<Empty>> CommentDeleteAsync(string token, long id, CancellationToken ct = default) => Send<Empty>(HttpMethod.Delete, $"feedback/comments/{id}", null, ct, token);

    // ---- 공지사항 (#40 — server/src/GhostX.Api/NoticeEndpoints.cs, 로그인 토큰 필요 · 읽기 전용, 쓰기는 관리자 웹) ----
    public sealed class NoticeSummary { public long Id { get; set; } public string Title { get; set; } = ""; public string Author { get; set; } = ""; public bool Pinned { get; set; } public DateTime CreatedAt { get; set; } public DateTime? UpdatedAt { get; set; } }
    public sealed class NoticeList { public int Page { get; set; } public int PageSize { get; set; } public int Total { get; set; } public List<NoticeSummary> Notices { get; set; } = new(); }
    public sealed class Notice { public long Id { get; set; } public string Title { get; set; } = ""; public string Body { get; set; } = ""; public string Author { get; set; } = ""; public bool Pinned { get; set; } public DateTime CreatedAt { get; set; } public DateTime? UpdatedAt { get; set; } }

    public Task<Result<NoticeList>> NoticeListAsync(string token, int page, CancellationToken ct = default) => Send<NoticeList>(HttpMethod.Get, $"notices?page={page}", null, ct, token);
    public Task<Result<Notice>> NoticeGetAsync(string token, long id, CancellationToken ct = default) => Send<Notice>(HttpMethod.Get, $"notices/{id}", null, ct, token);

    async Task<Result<T>> Send<T>(HttpMethod method, string path, object? body, CancellationToken ct, string? token = null)
    {
        HttpResponseMessage res;
        try
        {
            using var req = new HttpRequestMessage(method, path);
            if (token != null) req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
            if (body != null) req.Content = JsonContent.Create(body, options: Json);
            res = await _http.SendAsync(req, ct);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return Fail<T>(0, "timeout", $"서버 응답 시간이 초과됐습니다 ({BaseUrl}).");
        }
        catch (HttpRequestException e)
        {
            return Fail<T>(0, "connect", $"서버에 연결할 수 없습니다 ({BaseUrl}). 서버가 켜져 있는지 확인해 주세요. [{e.Message}]");
        }

        using (res)
        {
            var text = await res.Content.ReadAsStringAsync(ct);
            if (res.IsSuccessStatusCode)
            {
                if (res.StatusCode == System.Net.HttpStatusCode.NoContent || text.Length == 0)   // 204 (수정 · 삭제) — 본문 없음
                    return new Result<T> { Ok = true, Value = default, Status = (int)res.StatusCode };
                try
                {
                    var v = JsonSerializer.Deserialize<T>(text, Json);
                    if (v == null) return Fail<T>((int)res.StatusCode, "bad_response", "서버 응답이 비어 있습니다.");
                    return new Result<T> { Ok = true, Value = v, Status = (int)res.StatusCode };
                }
                catch (JsonException e)
                {
                    return Fail<T>((int)res.StatusCode, "bad_response", $"서버 응답을 읽지 못했습니다: {e.Message}");
                }
            }

            ApiError? err = null;
            try { err = JsonSerializer.Deserialize<ApiError>(text, Json); } catch (JsonException) { }
            if (err != null && !string.IsNullOrWhiteSpace(err.Message))
                return Fail<T>((int)res.StatusCode, err.Code, err.Message);
            return Fail<T>((int)res.StatusCode, "http", $"서버 오류 (HTTP {(int)res.StatusCode}).");
        }
    }

    static Result<T> Fail<T>(int status, string code, string message) => new() { Ok = false, Status = status, Code = code, Message = message };
}
