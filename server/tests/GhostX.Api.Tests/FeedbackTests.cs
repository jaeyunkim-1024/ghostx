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
}
