using Dapper;
using GhostX.Server.Core.Auth;
using GhostX.Server.Core.Db;
using GhostX.Shared.Api;
using static GhostX.Api.ApiSupport;

namespace GhostX.Api;

/// <summary>
/// 런처 전시 페이지 「피드백」 게시판 (전시 피드백 W7, 2026-11-29 BOARD — 마이그레이션 024).
/// 로그인한 회원(액세스 토큰)만: 모든 회원이 모든 글 · 댓글을 보고, 수정 · 삭제는 작성자만(남의 것 403). 댓글만(대댓글 없음).
/// 작성자 표시 = account.name. 요청 · 응답 형태는 런처 LauncherApi 의 Feedback* DTO 와 같음(camelCase JSON).
/// 런처 전용 기능이라 DTO 는 이 파일에 둠 (Shared = Unity 플러그인 DLL 이라 건드리지 않음).
/// </summary>
public static class FeedbackEndpoints
{
    public const int TitleMax = 100;
    public const int BodyMax = 4000;
    public const int CommentMax = 1000;
    public const int PageSize = 15;

    /// <summary>처리 상태 (028 feedback_post.status) — 관리자 메뉴 「피드백」이 바꿈, 런처는 제목 옆 칩으로 보여 줌</summary>
    public static readonly string[] StatusLabels = { "요청", "진행 중", "처리 완료", "거절" };

    /// <summary>분류 (031 feedback_post.category, 사용자 피드백 #42): 0 QA(처리 상태 있음) · 1 정보공유(상태 없음 — 런처 칩 숨김)</summary>
    public static readonly string[] CategoryLabels = { "QA", "정보공유" };
    public const int CategoryQa = 0, CategoryInfo = 1;

    // ---- DTO ----
    /// <summary>Category 없음(null) = 쓰기는 0 QA(예전 런처 호환), 수정은 그대로 둠</summary>
    public sealed class PostRequest { public string? Title { get; set; } public string? Body { get; set; } public int? Category { get; set; } }
    public sealed class CommentRequest { public string? Body { get; set; } }

    public sealed class PostSummary
    {
        public long Id { get; set; }
        public string Title { get; set; } = "";
        public string Author { get; set; } = "";
        public int Comments { get; set; }
        /// <summary>분류 0 QA · 1 정보공유 (031)</summary>
        public int Category { get; set; }
        /// <summary>처리 상태 0 요청 · 1 진행 중 · 2 처리 완료 · 3 거절 (028)</summary>
        public int Status { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public bool Mine { get; set; }
    }

    public sealed class PostList
    {
        public int Page { get; set; }
        public int PageSize { get; set; }
        public int Total { get; set; }
        public List<PostSummary> Posts { get; set; } = new();
    }

    public sealed class Comment
    {
        public long Id { get; set; }
        public string Body { get; set; } = "";
        public string Author { get; set; } = "";
        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public bool Mine { get; set; }
        /// <summary>관리자 댓글 (거절 사유 등 — 028). 런처에서 고치거나 지울 수 없음</summary>
        public bool Admin { get; set; }
    }

    public sealed class Post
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
        public List<Comment> Comments { get; set; } = new();
    }

    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/feedback").RequireAuthorization().RequireRateLimiting(RateLimits.Feedback);
        g.MapGet("", List);
        g.MapPost("", Create);
        g.MapGet("/{id:long}", Get);
        g.MapPut("/{id:long}", Update);
        g.MapDelete("/{id:long}", Delete);
        g.MapPost("/{id:long}/comments", AddComment);
        g.MapPut("/comments/{cid:long}", UpdateComment);
        g.MapDelete("/comments/{cid:long}", DeleteComment);
    }

    // ---- 입력 규칙 (앞뒤 공백 제거 · 빈 값 거절 · 길이) ----

    static string? CheckPost(PostRequest req, out string title, out string body)
    {
        title = (req.Title ?? "").Trim();
        body = (req.Body ?? "").Trim();
        if (title.Length == 0) return "제목을 입력해 주세요.";
        if (title.Length > TitleMax) return $"제목은 {TitleMax}자까지 쓸 수 있습니다.";
        if (title.Any(char.IsControl)) return "제목에 줄바꿈 · 제어 문자는 쓸 수 없습니다.";
        if (body.Length == 0) return "내용을 입력해 주세요.";
        if (body.Length > BodyMax) return $"내용은 {BodyMax}자까지 쓸 수 있습니다.";
        if (req.Category is { } cat && !ValidCategory(cat)) return BadCategory;
        return null;
    }

    static bool ValidCategory(int c) => c >= 0 && c < CategoryLabels.Length;
    const string BadCategory = "분류는 0 QA · 1 정보공유 중 하나입니다.";

    static string? CheckComment(CommentRequest req, out string body)
    {
        body = (req.Body ?? "").Trim();
        if (body.Length == 0) return "댓글 내용을 입력해 주세요.";
        if (body.Length > CommentMax) return $"댓글은 {CommentMax}자까지 쓸 수 있습니다.";
        return null;
    }

    static IResult NoPost() => Error(404, ApiErrorCodes.NotFound, "글을 찾을 수 없습니다. 이미 삭제됐을 수 있습니다.");
    static IResult NoComment() => Error(404, ApiErrorCodes.NotFound, "댓글을 찾을 수 없습니다. 이미 삭제됐을 수 있습니다.");
    static IResult NotMine(string what) => Error(403, "forbidden", $"내가 쓴 {what}만 고치거나 지울 수 있습니다.");

    // ---- 글 ----

    /// <summary>목록 — category 없음 = 전체(분류 나누기 전 런처 호환), 0 QA · 1 정보공유 = 그 분류만</summary>
    static async Task<IResult> List(HttpContext http, GxDb db, int? page, int? category, CancellationToken ct)
    {
        var acc = GxTokens.AccountId(http.User);
        var p = Math.Max(1, page ?? 1);
        if (category is { } cat && !ValidCategory(cat)) return Bad(BadCategory);
        var cf = category ?? -1;
        await using var c = await db.OpenAsync(ct);
        var total = await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM feedback_post WHERE (@cf < 0 OR category = @cf)", new { cf });
        var rows = await c.QueryAsync<PostSummary>(
            """
            SELECT p.post_id AS Id, p.title AS Title, a.name AS Author, p.category AS Category, p.status AS Status, p.created_at AS CreatedAt, p.updated_at AS UpdatedAt,
                   (SELECT COUNT(*) FROM feedback_comment fc WHERE fc.post_id = p.post_id) AS Comments,
                   (p.account_id = @acc) AS Mine
            FROM feedback_post p JOIN account a ON a.account_id = p.account_id
            WHERE (@cf < 0 OR p.category = @cf)
            ORDER BY p.post_id DESC
            LIMIT @size OFFSET @skip
            """, new { acc, cf, size = PageSize, skip = (p - 1) * PageSize });
        return Results.Ok(new PostList { Page = p, PageSize = PageSize, Total = total, Posts = rows.ToList() });
    }

    static async Task<IResult> Get(long id, HttpContext http, GxDb db, CancellationToken ct)
    {
        var acc = GxTokens.AccountId(http.User);
        await using var c = await db.OpenAsync(ct);
        var post = await c.QuerySingleOrDefaultAsync<Post>(
            """
            SELECT p.post_id AS Id, p.title AS Title, p.body AS Body, a.name AS Author, p.category AS Category, p.status AS Status, p.created_at AS CreatedAt, p.updated_at AS UpdatedAt,
                   (p.account_id = @acc) AS Mine
            FROM feedback_post p JOIN account a ON a.account_id = p.account_id
            WHERE p.post_id = @id
            """, new { acc, id });
        if (post == null) return NoPost();
        post.Comments = (await c.QueryAsync<Comment>(
            """
            SELECT fc.comment_id AS Id, fc.body AS Body, COALESCE(a.name, CONCAT('관리자 ', fc.admin_login)) AS Author,
                   fc.created_at AS CreatedAt, fc.updated_at AS UpdatedAt,
                   COALESCE(fc.account_id = @acc, 0) AS Mine, (fc.admin_login IS NOT NULL) AS Admin
            FROM feedback_comment fc LEFT JOIN account a ON a.account_id = fc.account_id
            WHERE fc.post_id = @id
            ORDER BY fc.comment_id
            """, new { acc, id })).ToList();
        return Results.Ok(post);
    }

    static async Task<IResult> Create(PostRequest req, HttpContext http, GxDb db, CancellationToken ct)
    {
        var acc = GxTokens.AccountId(http.User);
        if (CheckPost(req, out var title, out var body) is { } e) return Bad(e);
        await using var c = await db.OpenAsync(ct);
        var id = await c.ExecuteScalarAsync<long>(
            "INSERT INTO feedback_post (account_id, title, body, category) VALUES (@acc, @title, @body, @cat); SELECT LAST_INSERT_ID();",
            new { acc, title, body, cat = req.Category ?? CategoryQa });
        return Results.Json(new { id }, statusCode: 201);
    }

    /// <summary>작성자 확인: null = 글 없음, false = 남의 글</summary>
    static async Task<bool?> OwnsPost(System.Data.Common.DbConnection c, long id, long acc)
    {
        var owner = await c.ExecuteScalarAsync<long?>("SELECT account_id FROM feedback_post WHERE post_id = @id", new { id });
        return owner == null ? null : owner == acc;
    }

    static async Task<IResult> Update(long id, PostRequest req, HttpContext http, GxDb db, CancellationToken ct)
    {
        var acc = GxTokens.AccountId(http.User);
        if (CheckPost(req, out var title, out var body) is { } e) return Bad(e);
        await using var c = await db.OpenAsync(ct);
        switch (await OwnsPost(c, id, acc))
        {
            case null: return NoPost();
            case false: return NotMine("글");
        }
        // 분류는 줬을 때만 바꿈 (예전 런처의 수정 요청은 분류를 안 보냄 → 그대로)
        await c.ExecuteAsync("UPDATE feedback_post SET title = @title, body = @body, category = COALESCE(@cat, category), updated_at = NOW() WHERE post_id = @id AND account_id = @acc",
            new { id, acc, title, body, cat = req.Category });
        return Results.NoContent();
    }

    static async Task<IResult> Delete(long id, HttpContext http, GxDb db, CancellationToken ct)
    {
        var acc = GxTokens.AccountId(http.User);
        await using var c = await db.OpenAsync(ct);
        switch (await OwnsPost(c, id, acc))
        {
            case null: return NoPost();
            case false: return NotMine("글");
        }
        await c.ExecuteAsync("DELETE FROM feedback_post WHERE post_id = @id AND account_id = @acc", new { id, acc });   // 댓글은 CASCADE
        return Results.NoContent();
    }

    // ---- 댓글 ----

    static async Task<IResult> AddComment(long id, CommentRequest req, HttpContext http, GxDb db, CancellationToken ct)
    {
        var acc = GxTokens.AccountId(http.User);
        if (CheckComment(req, out var body) is { } e) return Bad(e);
        await using var c = await db.OpenAsync(ct);
        if (await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM feedback_post WHERE post_id = @id", new { id }) == 0) return NoPost();
        var cid = await c.ExecuteScalarAsync<long>(
            "INSERT INTO feedback_comment (post_id, account_id, body) VALUES (@id, @acc, @body); SELECT LAST_INSERT_ID();",
            new { id, acc, body });
        return Results.Json(new { id = cid }, statusCode: 201);
    }

    /// <summary>작성자 확인: null = 댓글 없음, false = 남의 댓글 (관리자 댓글 = account_id NULL 도 남의 것)</summary>
    static async Task<bool?> OwnsComment(System.Data.Common.DbConnection c, long cid, long acc)
    {
        var rows = (await c.QueryAsync<long?>("SELECT account_id FROM feedback_comment WHERE comment_id = @cid", new { cid })).ToList();
        if (rows.Count == 0) return null;
        return rows[0] == acc;
    }

    static async Task<IResult> UpdateComment(long cid, CommentRequest req, HttpContext http, GxDb db, CancellationToken ct)
    {
        var acc = GxTokens.AccountId(http.User);
        if (CheckComment(req, out var body) is { } e) return Bad(e);
        await using var c = await db.OpenAsync(ct);
        switch (await OwnsComment(c, cid, acc))
        {
            case null: return NoComment();
            case false: return NotMine("댓글");
        }
        await c.ExecuteAsync("UPDATE feedback_comment SET body = @body, updated_at = NOW() WHERE comment_id = @cid AND account_id = @acc", new { cid, acc, body });
        return Results.NoContent();
    }

    static async Task<IResult> DeleteComment(long cid, HttpContext http, GxDb db, CancellationToken ct)
    {
        var acc = GxTokens.AccountId(http.User);
        await using var c = await db.OpenAsync(ct);
        switch (await OwnsComment(c, cid, acc))
        {
            case null: return NoComment();
            case false: return NotMine("댓글");
        }
        await c.ExecuteAsync("DELETE FROM feedback_comment WHERE comment_id = @cid AND account_id = @acc", new { cid, acc });
        return Results.NoContent();
    }
}
