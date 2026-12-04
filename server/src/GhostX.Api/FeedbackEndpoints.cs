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
        /// <summary>첨부 그림 번호 (037, 올린 순) — 그림은 GET /feedback/images/{번호}</summary>
        public List<long> Images { get; set; } = new();
        public List<Comment> Comments { get; set; } = new();
    }

    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/feedback").RequireAuthorization().RequireRateLimiting(RateLimits.Feedback);
        g.MapGet("", List);
        g.MapPost("", Create);
        g.MapPost("/form", CreateForm);   // 사진 첨부 글쓰기 · 인게임 리포트 (multipart, 037)
        g.MapGet("/{id:long}", Get);
        g.MapPut("/{id:long}", Update);
        g.MapDelete("/{id:long}", Delete);
        g.MapPost("/{id:long}/images", AddImages);
        g.MapGet("/images/{iid:long}", GetImage);
        g.MapDelete("/images/{iid:long}", DeleteImage);
        g.MapPost("/{id:long}/comments", AddComment);
        g.MapPut("/comments/{cid:long}", UpdateComment);
        g.MapDelete("/comments/{cid:long}", DeleteComment);
    }

    // ---- 사진 첨부 (사용자 요청 2026-12-04, 마이그레이션 037) ----

    /// <summary>글 하나에 그림 최대 장수 · 한 장 최대 바이트 (런처 · 인게임 리포트는 올리기 전에 이 안으로 줄임)</summary>
    public const int ImageMax = 4;
    public const int ImageBytesMax = 3 * 1024 * 1024;
    /// <summary>multipart 요청 전체 상한 = 그림 4장 + 글 · 머리 여유 (Caddy request_body 도 이보다 크게)</summary>
    public const long FormBytesMax = (long)ImageMax * ImageBytesMax + 256 * 1024;

    /// <summary>파일 앞 바이트로 그림 형식 판정 (보낸 쪽 Content-Type · 확장자는 믿지 않음). null = 받지 않는 형식</summary>
    public static string? DetectImage(ReadOnlySpan<byte> b)
    {
        if (b.Length >= 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47 && b[4] == 0x0D && b[5] == 0x0A && b[6] == 0x1A && b[7] == 0x0A) return "image/png";
        if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return "image/jpeg";
        if (b.Length >= 6 && b[0] == (byte)'G' && b[1] == (byte)'I' && b[2] == (byte)'F' && b[3] == (byte)'8' && (b[4] == (byte)'7' || b[4] == (byte)'9') && b[5] == (byte)'a') return "image/gif";
        return null;
    }

    static IResult TooLarge() => Error(StatusCodes.Status413PayloadTooLarge, "too_large",
        $"사진은 한 장 {ImageBytesMax / (1024 * 1024)}MB, 글 하나에 {ImageMax}장까지 올릴 수 있습니다.");

    /// <summary>multipart 폼 읽기 — 크기 상한을 먼저 걸고 읽음. 실패면 (null, 오류 응답)</summary>
    static async Task<(IFormCollection? Form, IResult? Err)> ReadForm(HttpContext http, CancellationToken ct)
    {
        if (!http.Request.HasFormContentType) return (null, Bad("사진은 multipart/form-data 로 보내 주세요."));
        if (http.Request.ContentLength is { } len && len > FormBytesMax) return (null, TooLarge());
        var limit = http.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
        if (limit is { IsReadOnly: false }) limit.MaxRequestBodySize = FormBytesMax;
        try
        {
            var form = await http.Request.ReadFormAsync(new Microsoft.AspNetCore.Http.Features.FormOptions
            {
                MultipartBodyLengthLimit = FormBytesMax,
                ValueLengthLimit = 64 * 1024,
            }, ct);
            return (form, null);
        }
        catch (BadHttpRequestException e) when (e.StatusCode == StatusCodes.Status413PayloadTooLarge) { return (null, TooLarge()); }
        catch (InvalidDataException) { return (null, TooLarge()); }
        catch (IOException) { return (null, Bad("사진을 받는 중 연결이 끊겼습니다. 다시 시도해 주세요.")); }
    }

    /// <summary>폼의 그림 파일(이름 images) 검사 · 읽기. already = 이미 붙은 장수</summary>
    static async Task<(List<(string Mime, byte[] Data)>? Images, string? Err)> ReadImages(IFormCollection form, int already, CancellationToken ct)
    {
        var files = form.Files.GetFiles("images");
        if (files.Count == 0) return (new(), null);
        if (already + files.Count > ImageMax) return (null, $"사진은 글 하나에 {ImageMax}장까지 올릴 수 있습니다." + (already > 0 ? $" (이미 {already}장)" : ""));
        var list = new List<(string, byte[])>();
        foreach (var f in files)
        {
            var name = Name(f.FileName);
            if (f.Length <= 0) return (null, $"빈 파일은 올릴 수 없습니다. ({name})");
            if (f.Length > ImageBytesMax) return (null, $"사진 한 장은 {ImageBytesMax / (1024 * 1024)}MB 까지 올릴 수 있습니다. ({name})");
            var data = new byte[f.Length];
            await using (var s = f.OpenReadStream()) await s.ReadExactlyAsync(data, ct);
            var mime = DetectImage(data);
            if (mime == null) return (null, $"PNG · JPEG · GIF 그림만 올릴 수 있습니다. ({name})");
            list.Add((mime, data));
        }
        return (list, null);
    }

    static string Name(string? fileName)
    {
        var n = Path.GetFileName(fileName ?? "").Trim();
        if (n.Length == 0) return "이름 없음";
        n = new string(n.Where(ch => !char.IsControl(ch)).ToArray());
        return n.Length > 40 ? n[..39] + "…" : n;
    }

    static async Task InsertImages(System.Data.Common.DbConnection c, System.Data.Common.DbTransaction? tx, long postId, List<(string Mime, byte[] Data)> images)
    {
        foreach (var (mime, data) in images)
            await c.ExecuteAsync("INSERT INTO feedback_image (post_id, mime, size_bytes, data) VALUES (@postId, @mime, @size, @data)",
                new { postId, mime, size = data.Length, data }, tx);
    }

    /// <summary>
    /// 사진 첨부 글쓰기 (multipart: title · body · category · images 0~4장). 글과 그림을 한 트랜잭션으로 — 그림 하나라도 틀리면 글도 안 씀.
    /// 런처 「글쓰기」와 인게임 [리포트](TownController.Report — 분류 QA, 스크린샷 1장)가 씀
    /// </summary>
    static async Task<IResult> CreateForm(HttpContext http, GxDb db, CancellationToken ct)
    {
        var acc = GxTokens.AccountId(http.User);
        var (form, ferr) = await ReadForm(http, ct);
        if (ferr != null) return ferr;
        int? cat = null;
        var catText = form!["category"].ToString();
        if (catText.Length > 0)
        {
            if (!int.TryParse(catText, out var cv)) return Bad(BadCategory);
            cat = cv;
        }
        var req = new PostRequest { Title = form["title"].ToString(), Body = form["body"].ToString(), Category = cat };
        if (CheckPost(req, out var title, out var body) is { } e) return Bad(e);
        var (images, ierr) = await ReadImages(form, 0, ct);
        if (ierr != null) return Bad(ierr);

        await using var c = await db.OpenAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var id = await c.ExecuteScalarAsync<long>(
            "INSERT INTO feedback_post (account_id, title, body, category) VALUES (@acc, @title, @body, @cat); SELECT LAST_INSERT_ID();",
            new { acc, title, body, cat = req.Category ?? CategoryQa }, tx);
        await InsertImages(c, tx, id, images!);
        await tx.CommitAsync(ct);
        return Results.Json(new { id }, statusCode: 201);
    }

    /// <summary>내 글에 사진 더 붙이기 (런처 수정 폼). 합쳐 ImageMax 장까지</summary>
    static async Task<IResult> AddImages(long id, HttpContext http, GxDb db, CancellationToken ct)
    {
        var acc = GxTokens.AccountId(http.User);
        await using var c = await db.OpenAsync(ct);
        switch (await OwnsPost(c, id, acc))
        {
            case null: return NoPost();
            case false: return NotMine("글");
        }
        var (form, ferr) = await ReadForm(http, ct);
        if (ferr != null) return ferr;
        var already = await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM feedback_image WHERE post_id = @id", new { id });
        var (images, ierr) = await ReadImages(form!, already, ct);
        if (ierr != null) return Bad(ierr);
        if (images!.Count == 0) return Bad("올릴 사진이 없습니다.");
        await using var tx = await c.BeginTransactionAsync(ct);
        await InsertImages(c, tx, id, images);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    sealed class ImageRow { public string Mime { get; set; } = ""; public byte[] Data { get; set; } = Array.Empty<byte>(); }

    /// <summary>그림 받기 — 로그인한 회원 누구나 (글과 같음). 형식은 저장 때 판정한 값, 브라우저가 다른 형식으로 추측하지 않게 nosniff</summary>
    static async Task<IResult> GetImage(long iid, HttpContext http, GxDb db, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        var row = await c.QuerySingleOrDefaultAsync<ImageRow>("SELECT mime AS Mime, data AS Data FROM feedback_image WHERE image_id = @iid", new { iid });
        if (row == null) return Error(404, ApiErrorCodes.NotFound, "사진을 찾을 수 없습니다. 이미 삭제됐을 수 있습니다.");
        http.Response.Headers.CacheControl = "private, max-age=86400";
        http.Response.Headers.XContentTypeOptions = "nosniff";
        return Results.File(row.Data, row.Mime);
    }

    /// <summary>내 글의 사진 지우기 (런처 수정 폼)</summary>
    static async Task<IResult> DeleteImage(long iid, HttpContext http, GxDb db, CancellationToken ct)
    {
        var acc = GxTokens.AccountId(http.User);
        await using var c = await db.OpenAsync(ct);
        var owner = (await c.QueryAsync<long>(
            "SELECT p.account_id FROM feedback_image i JOIN feedback_post p ON p.post_id = i.post_id WHERE i.image_id = @iid", new { iid })).ToList();
        if (owner.Count == 0) return Error(404, ApiErrorCodes.NotFound, "사진을 찾을 수 없습니다. 이미 삭제됐을 수 있습니다.");
        if (owner[0] != acc) return NotMine("글의 사진");
        await c.ExecuteAsync("DELETE FROM feedback_image WHERE image_id = @iid", new { iid });
        return Results.NoContent();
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
        post.Images = (await c.QueryAsync<long>("SELECT image_id FROM feedback_image WHERE post_id = @id ORDER BY image_id", new { id })).ToList();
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
