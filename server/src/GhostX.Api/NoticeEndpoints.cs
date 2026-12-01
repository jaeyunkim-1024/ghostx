using Dapper;
using GhostX.Server.Core.Db;
using GhostX.Shared.Api;
using static GhostX.Api.ApiSupport;

namespace GhostX.Api;

/// <summary>
/// 런처 전시 탭 「공지사항」 (2026-12-01 사용자 피드백 #40 — 마이그레이션 031 notice).
/// 쓰기 · 고치기 · 숨김 · 삭제는 관리자 서버(admin-server NoticeController, 관리자 웹 /notices)만. 여기는 로그인한 회원 읽기 전용.
/// 숨긴 공지(visible = 0)는 목록에도 상세에도 없음(404). 정렬 = 고정(pinned) 먼저, 그다음 최신순. 작성자 표시 = "관리자 {login_id}".
/// 요청 · 응답 형태는 런처 LauncherApi 의 Notice* DTO 와 같음(camelCase JSON). 런처 전용이라 DTO 는 이 파일에 둠 (Shared 안 건드림).
/// </summary>
public static class NoticeEndpoints
{
    public const int PageSize = 15;

    public sealed class NoticeSummary
    {
        public long Id { get; set; }
        public string Title { get; set; } = "";
        public string Author { get; set; } = "";
        public bool Pinned { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
    }

    public sealed class NoticeList
    {
        public int Page { get; set; }
        public int PageSize { get; set; }
        public int Total { get; set; }
        public List<NoticeSummary> Notices { get; set; } = new();
    }

    public sealed class Notice
    {
        public long Id { get; set; }
        public string Title { get; set; } = "";
        public string Body { get; set; } = "";
        public string Author { get; set; } = "";
        public bool Pinned { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
    }

    public static void Map(WebApplication app)
    {
        // 게시판과 같은 IP 당 분당 한도(RateLimits.Feedback)를 같이 씀 — 읽기만이라 따로 둘 이유 없음
        var g = app.MapGroup("/notices").RequireAuthorization().RequireRateLimiting(RateLimits.Feedback);
        g.MapGet("", List);
        g.MapGet("/{id:long}", Get);
    }

    static async Task<IResult> List(GxDb db, int? page, CancellationToken ct)
    {
        var p = Math.Max(1, page ?? 1);
        await using var c = await db.OpenAsync(ct);
        var total = await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM notice WHERE visible = 1");
        var rows = await c.QueryAsync<NoticeSummary>(
            """
            SELECT notice_id AS Id, title AS Title, CONCAT('관리자 ', admin_login) AS Author, (pinned <> 0) AS Pinned,
                   created_at AS CreatedAt, updated_at AS UpdatedAt
            FROM notice
            WHERE visible = 1
            ORDER BY pinned DESC, notice_id DESC
            LIMIT @size OFFSET @skip
            """, new { size = PageSize, skip = (p - 1) * PageSize });
        return Results.Ok(new NoticeList { Page = p, PageSize = PageSize, Total = total, Notices = rows.ToList() });
    }

    static async Task<IResult> Get(long id, GxDb db, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        var n = await c.QuerySingleOrDefaultAsync<Notice>(
            """
            SELECT notice_id AS Id, title AS Title, body AS Body, CONCAT('관리자 ', admin_login) AS Author, (pinned <> 0) AS Pinned,
                   created_at AS CreatedAt, updated_at AS UpdatedAt
            FROM notice
            WHERE notice_id = @id AND visible = 1
            """, new { id });
        return n == null ? Error(404, ApiErrorCodes.NotFound, "공지를 찾을 수 없습니다. 내려졌거나 삭제됐을 수 있습니다.") : Results.Ok(n);
    }
}
