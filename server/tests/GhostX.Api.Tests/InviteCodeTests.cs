using System.Net;
using System.Net.Http.Json;
using GhostX.Shared.Api;

namespace GhostX.Api.Tests;

/// <summary>초대 코드 가입 기본 동작 (전시 피드백 W10, 마이그레이션 025) — 코드 없이 거절 · 맞는 코드로 가입 · 횟수 소진</summary>
[Collection("api")]
public class InviteCodeTests : IClassFixture<ApiFactory>
{
    readonly ApiFactory _f;
    public InviteCodeTests(ApiFactory f) => _f = f;

    [DbFact]
    public async Task No_code_rejected_right_code_registers_then_used_up()
    {
        _f.Sql("INSERT INTO invite_code (code, max_uses, note) VALUES ('GX-ONCE-0001', 1, '한 명')");
        var http = _f.CreateClient();
        var email = ApiFactory.NewEmail();

        // 코드 없음 → 메일 보내기 전에 거절
        var none = await http.PostAsJsonAsync("/auth/email-code", new EmailCodeRequest { Email = email });
        Assert.Equal(HttpStatusCode.BadRequest, none.StatusCode);
        Assert.Equal(ApiErrorCodes.InviteInvalid, (await none.Content.ReadFromJsonAsync<ApiError>())!.Code);

        // 맞는 코드(소문자로 넣어도 됨) → 가입, 사용 +1
        Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync("/auth/email-code", new EmailCodeRequest { Email = email, InviteCode = " gx-once-0001 " })).StatusCode);
        var reg = await http.PostAsJsonAsync("/auth/register", new RegisterRequest { InviteCode = "GX-ONCE-0001", Email = email, Code = _f.Mail.LastCode(email), Password = "password123", Name = "초대받음" });
        Assert.Equal(HttpStatusCode.Created, reg.StatusCode);
        Assert.Equal(1, _f.Scalar<int>("SELECT used_count FROM invite_code WHERE code = 'GX-ONCE-0001'"));
        Assert.Equal("GX-ONCE-0001", _f.Scalar<string>("SELECT invite_code FROM account WHERE email = @email", new { email }));

        // 다 씀 → 다음 사람 거절
        var used = await http.PostAsJsonAsync("/auth/email-code", new EmailCodeRequest { Email = ApiFactory.NewEmail(), InviteCode = "GX-ONCE-0001" });
        Assert.Equal(ApiErrorCodes.InviteUsedUp, (await used.Content.ReadFromJsonAsync<ApiError>())!.Code);
    }
}
