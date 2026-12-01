using System.Net;
using System.Net.Http.Json;
using static GhostX.Api.NoticeEndpoints;

namespace GhostX.Api.Tests;

/// <summary>런처 공지사항 읽기 (031, 사용자 피드백 #40) — 관리자 서버가 DB 에 쓴 공지를 로그인 회원이 읽음, 숨김은 안 보임, 고정이 먼저</summary>
[Collection("api")]
public class NoticeTests : IClassFixture<ApiFactory>
{
    readonly ApiFactory _f;
    public NoticeTests(ApiFactory f) => _f = f;

    [DbFact]
    public async Task Signed_in_member_reads_visible_notices_pinned_first()
    {
        // 관리자 서버 NoticeController.create 와 같은 쓰기
        long Insert(string title, int pinned, int visible) => _f.Scalar<long>(
            "INSERT INTO notice (title, body, pinned, visible, admin_login) VALUES (@title, '본문', @pinned, @visible, 'admin'); SELECT LAST_INSERT_ID();",
            new { title, pinned, visible });
        var old = Insert("점검 안내", 1, 1);
        var latest = Insert("v1.0.9 배포", 0, 1);
        var hidden = Insert("숨긴 공지", 0, 0);

        Assert.Equal(HttpStatusCode.Unauthorized, (await _f.CreateClient().GetAsync("/notices")).StatusCode);

        var a = await _f.RegisteredClientAsync();
        var list = (await a.GetFromJsonAsync<NoticeList>("/notices"))!;
        Assert.DoesNotContain(list.Notices, n => n.Id == hidden);
        var ids = list.Notices.Select(n => n.Id).ToList();
        Assert.True(ids.IndexOf(old) < ids.IndexOf(latest), "고정 공지가 최신 공지보다 위");
        var pinned = Assert.Single(list.Notices, n => n.Id == old);
        Assert.True(pinned.Pinned);
        Assert.Equal("관리자 admin", pinned.Author);

        var n = (await a.GetFromJsonAsync<Notice>($"/notices/{latest}"))!;
        Assert.Equal("v1.0.9 배포", n.Title);
        Assert.Equal("본문", n.Body);
        Assert.False(n.Pinned);
        Assert.Equal(HttpStatusCode.NotFound, (await a.GetAsync($"/notices/{hidden}")).StatusCode);

        _f.Sql("DELETE FROM notice WHERE notice_id IN (@old, @latest, @hidden)", new { old, latest, hidden });
    }
}
