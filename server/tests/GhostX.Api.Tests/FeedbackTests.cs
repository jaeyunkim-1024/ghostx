using System.Net;
using System.Net.Http.Json;
using static GhostX.Api.FeedbackEndpoints;

namespace GhostX.Api.Tests;

/// <summary>런처 피드백 게시판 기본 동작 (전시 피드백 W7, 마이그레이션 024) — 글 쓰기 → 남의 수정 403 → 작성자 수정 · 댓글</summary>
[Collection("api")]
public class FeedbackTests : IClassFixture<ApiFactory>
{
    readonly ApiFactory _f;
    public FeedbackTests(ApiFactory f) => _f = f;

    sealed class Created { public long Id { get; set; } }

    [DbFact]
    public async Task Write_other_cannot_edit_author_edits_and_comments()
    {
        var a = await _f.RegisteredClientAsync();
        var b = await _f.RegisteredClientAsync();

        var res = await a.PostAsJsonAsync("/feedback", new PostRequest { Title = "  점프가 높아요 ", Body = "2단 점프가 조금 낮습니다." });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var id = (await res.Content.ReadFromJsonAsync<Created>())!.Id;
        Assert.Equal(HttpStatusCode.BadRequest, (await a.PostAsJsonAsync("/feedback", new PostRequest { Title = " ", Body = "x" })).StatusCode);

        // 모든 회원이 봄, 남의 글 수정 · 삭제 = 403
        var list = (await b.GetFromJsonAsync<PostList>("/feedback"))!;
        var s = Assert.Single(list.Posts, p => p.Id == id);
        Assert.Equal("점프가 높아요", s.Title);
        Assert.False(s.Mine);
        Assert.Equal(HttpStatusCode.Forbidden, (await b.PutAsJsonAsync($"/feedback/{id}", new PostRequest { Title = "남이 고침", Body = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await b.DeleteAsync($"/feedback/{id}")).StatusCode);

        // 작성자 수정 · 댓글 (다른 회원 댓글 → 작성자는 그 댓글 못 고침)
        Assert.Equal(HttpStatusCode.NoContent, (await a.PutAsJsonAsync($"/feedback/{id}", new PostRequest { Title = "점프가 낮아요", Body = "고침" })).StatusCode);
        var cr = await b.PostAsJsonAsync($"/feedback/{id}/comments", new CommentRequest { Body = "저도요" });
        Assert.Equal(HttpStatusCode.Created, cr.StatusCode);
        var cid = (await cr.Content.ReadFromJsonAsync<Created>())!.Id;
        Assert.Equal(HttpStatusCode.Forbidden, (await a.PutAsJsonAsync($"/feedback/comments/{cid}", new CommentRequest { Body = "x" })).StatusCode);

        var post = (await a.GetFromJsonAsync<Post>($"/feedback/{id}"))!;
        Assert.Equal("점프가 낮아요", post.Title);
        Assert.True(post.Mine);
        Assert.NotNull(post.UpdatedAt);
        var c = Assert.Single(post.Comments);
        Assert.Equal("저도요", c.Body);
        Assert.False(c.Mine);

        // 작성자 삭제 → 댓글도 같이
        Assert.Equal(HttpStatusCode.NoContent, (await a.DeleteAsync($"/feedback/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync($"/feedback/{id}")).StatusCode);
        Assert.Equal(0, _f.Scalar<int>("SELECT COUNT(*) FROM feedback_comment WHERE comment_id = @cid", new { cid }));
    }

    /// <summary>처리 상태 · 관리자 댓글 (028) — 관리자 서버가 DB 에 쓴 것을 런처 API 가 그대로 보여 줌, 관리자 댓글은 회원이 못 고침</summary>
    [DbFact]
    public async Task Status_and_admin_comment_are_shown_and_admin_comment_is_read_only()
    {
        var a = await _f.RegisteredClientAsync();
        var res = await a.PostAsJsonAsync("/feedback", new PostRequest { Title = "창고에서 못 나가요", Body = "미션 끝나고 갇힘" });
        var id = (await res.Content.ReadFromJsonAsync<Created>())!.Id;
        Assert.Equal(0, (await a.GetFromJsonAsync<Post>($"/feedback/{id}"))!.Status);   // 새 글 = 요청

        // 관리자 서버의 거절 처리와 같은 쓰기 (FeedbackController.updateStatus)
        var cid = _f.Scalar<long>(
            "UPDATE feedback_post SET status = 3, status_updated_at = NOW(), status_admin = 'admin' WHERE post_id = @id; " +
            "INSERT INTO feedback_comment (post_id, account_id, admin_login, body) VALUES (@id, NULL, 'admin', '원작과 같아서 그대로 둡니다.'); SELECT LAST_INSERT_ID();",
            new { id });

        var list = (await a.GetFromJsonAsync<PostList>("/feedback"))!;
        Assert.Equal(3, Assert.Single(list.Posts, p => p.Id == id).Status);
        var post = (await a.GetFromJsonAsync<Post>($"/feedback/{id}"))!;
        Assert.Equal(3, post.Status);
        var c = Assert.Single(post.Comments);
        Assert.True(c.Admin);
        Assert.False(c.Mine);
        Assert.Equal("관리자 admin", c.Author);
        Assert.Equal(HttpStatusCode.Forbidden, (await a.PutAsJsonAsync($"/feedback/comments/{cid}", new CommentRequest { Body = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await a.DeleteAsync($"/feedback/comments/{cid}")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await a.DeleteAsync($"/feedback/{id}")).StatusCode);
    }

    /// <summary>분류 QA / 정보공유 (031, 사용자 피드백 #42) — 분류 없이 쓰면 QA, 분류 필터, 작성자 수정으로 분류 이동, 이상한 분류 400</summary>
    [DbFact]
    public async Task Category_defaults_to_qa_filters_and_moves()
    {
        var a = await _f.RegisteredClientAsync();
        var qa = (await (await a.PostAsJsonAsync("/feedback", new PostRequest { Title = "분류 없이 씀", Body = "예전 런처" })).Content.ReadFromJsonAsync<Created>())!.Id;
        var info = (await (await a.PostAsJsonAsync("/feedback", new PostRequest { Title = "미션 6 여는 법", Body = "퀘스트 먼저", Category = CategoryInfo })).Content.ReadFromJsonAsync<Created>())!.Id;
        Assert.Equal(HttpStatusCode.BadRequest, (await a.PostAsJsonAsync("/feedback", new PostRequest { Title = "x", Body = "x", Category = 2 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.GetAsync("/feedback?category=5")).StatusCode);

        Assert.Equal(CategoryQa, (await a.GetFromJsonAsync<Post>($"/feedback/{qa}"))!.Category);
        var qaList = (await a.GetFromJsonAsync<PostList>("/feedback?category=0"))!;
        Assert.Contains(qaList.Posts, p => p.Id == qa);
        Assert.DoesNotContain(qaList.Posts, p => p.Id == info);
        Assert.All(qaList.Posts, p => Assert.Equal(CategoryQa, p.Category));
        var infoList = (await a.GetFromJsonAsync<PostList>("/feedback?category=1"))!;
        Assert.Equal(CategoryInfo, Assert.Single(infoList.Posts, p => p.Id == info).Category);
        Assert.DoesNotContain(infoList.Posts, p => p.Id == qa);
        var all = (await a.GetFromJsonAsync<PostList>("/feedback"))!;   // 분류 없음 = 전체 (예전 런처)
        Assert.Contains(all.Posts, p => p.Id == qa);
        Assert.Contains(all.Posts, p => p.Id == info);

        // 수정: 분류 안 보내면 그대로, 보내면 이동
        Assert.Equal(HttpStatusCode.NoContent, (await a.PutAsJsonAsync($"/feedback/{info}", new PostRequest { Title = "미션 6 여는 법", Body = "고침" })).StatusCode);
        Assert.Equal(CategoryInfo, (await a.GetFromJsonAsync<Post>($"/feedback/{info}"))!.Category);
        Assert.Equal(HttpStatusCode.NoContent, (await a.PutAsJsonAsync($"/feedback/{info}", new PostRequest { Title = "미션 6 여는 법", Body = "고침", Category = CategoryQa })).StatusCode);
        Assert.Equal(CategoryQa, (await a.GetFromJsonAsync<Post>($"/feedback/{info}"))!.Category);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.PutAsJsonAsync($"/feedback/{info}", new PostRequest { Title = "x", Body = "x", Category = -1 })).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await a.DeleteAsync($"/feedback/{qa}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await a.DeleteAsync($"/feedback/{info}")).StatusCode);
    }

    // ---- 사진 첨부 (037, 사용자 요청 2026-12-04) ----

    static readonly byte[] Png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52 };
    static readonly byte[] Jpg = { 0xFF, 0xD8, 0xFF, 0xE0, 0, 16, 0x4A, 0x46, 0x49, 0x46 };

    static MultipartFormDataContent Form(string? title, string? body, int? category, params (string Name, byte[] Data)[] files)
    {
        var f = new MultipartFormDataContent();
        if (title != null) f.Add(new StringContent(title), "title");
        if (body != null) f.Add(new StringContent(body), "body");
        if (category != null) f.Add(new StringContent(category.Value.ToString()), "category");
        foreach (var (name, data) in files)
        {
            var b = new ByteArrayContent(data);
            b.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");   // 보낸 쪽 형식은 믿지 않음 — 앞 바이트로 판정
            f.Add(b, "images", name);
        }
        return f;
    }

    /// <summary>사진 첨부 글쓰기(인게임 리포트도 같은 길) → 읽기 · 그림 받기 → 남은 못 지움 → 더 붙이기 · 장수 제한 → 지우기 → 글 삭제 = 그림도 CASCADE</summary>
    [DbFact]
    public async Task Images_attach_view_limit_and_cascade()
    {
        var a = await _f.RegisteredClientAsync();
        var b = await _f.RegisteredClientAsync();

        var res = await a.PostAsync("/feedback/form", Form("미션 1 상가를 구해라 - 루나의 방(10122)", "벽에 끼었어요", CategoryQa, ("shot.png", Png), ("shot2.jpg", Jpg)));
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var id = (await res.Content.ReadFromJsonAsync<Created>())!.Id;

        var post = (await b.GetFromJsonAsync<Post>($"/feedback/{id}"))!;
        Assert.Equal(CategoryQa, post.Category);
        Assert.Equal(2, post.Images.Count);
        var img = await b.GetAsync($"/feedback/images/{post.Images[0]}");
        Assert.Equal(HttpStatusCode.OK, img.StatusCode);
        Assert.Equal("image/png", img.Content.Headers.ContentType!.MediaType);
        Assert.Equal(Png, await img.Content.ReadAsByteArrayAsync());
        Assert.Equal("image/jpeg", (await b.GetAsync($"/feedback/images/{post.Images[1]}")).Content.Headers.ContentType!.MediaType);

        // 그림이 아닌 파일 · 빈 제목 = 글도 안 씀 (한 트랜잭션)
        int before = _f.Scalar<int>("SELECT COUNT(*) FROM feedback_post");
        Assert.Equal(HttpStatusCode.BadRequest, (await a.PostAsync("/feedback/form", Form("x", "x", CategoryQa, ("a.png", System.Text.Encoding.UTF8.GetBytes("<html>"))))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.PostAsync("/feedback/form", Form(" ", "x", CategoryQa, ("a.png", Png)))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.PostAsync("/feedback/form", Form("x", "x", CategoryQa, ("1.png", Png), ("2.png", Png), ("3.png", Png), ("4.png", Png), ("5.png", Png)))).StatusCode);
        var big = new byte[ImageBytesMax + 1]; Png.CopyTo(big, 0);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.PostAsync("/feedback/form", Form("x", "x", CategoryQa, ("big.png", big)))).StatusCode);
        Assert.Equal(before, _f.Scalar<int>("SELECT COUNT(*) FROM feedback_post"));

        // 남의 글에 붙이기 · 남의 그림 지우기 = 403
        Assert.Equal(HttpStatusCode.Forbidden, (await b.PostAsync($"/feedback/{id}/images", Form(null, null, null, ("x.png", Png)))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await b.DeleteAsync($"/feedback/images/{post.Images[0]}")).StatusCode);

        // 작성자: 2장 더 = 4장, 1장 더 = 거절, 1장 지움
        Assert.Equal(HttpStatusCode.NoContent, (await a.PostAsync($"/feedback/{id}/images", Form(null, null, null, ("3.png", Png), ("4.jpg", Jpg)))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.PostAsync($"/feedback/{id}/images", Form(null, null, null, ("5.png", Png)))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await a.DeleteAsync($"/feedback/images/{post.Images[0]}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await a.GetAsync($"/feedback/images/{post.Images[0]}")).StatusCode);
        Assert.Equal(3, (await a.GetFromJsonAsync<Post>($"/feedback/{id}"))!.Images.Count);

        // 사진 없는 폼 글쓰기도 됨, 글 삭제 = 그림도 지움
        var plain = await a.PostAsync("/feedback/form", Form("사진 없음", "본문", null));
        Assert.Equal(HttpStatusCode.Created, plain.StatusCode);
        Assert.Empty((await a.GetFromJsonAsync<Post>($"/feedback/{(await plain.Content.ReadFromJsonAsync<Created>())!.Id}"))!.Images);
        Assert.Equal(HttpStatusCode.NoContent, (await a.DeleteAsync($"/feedback/{id}")).StatusCode);
        Assert.Equal(0, _f.Scalar<int>("SELECT COUNT(*) FROM feedback_image WHERE post_id = @id", new { id }));
    }
}
