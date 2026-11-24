using GhostX.Server.Core.Auth;

namespace GhostX.Api.Tests;

/// <summary>DB 없이 도는 토큰·비밀번호 단위 테스트</summary>
public class TokenTests
{
    sealed class FakeTime : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public async Task Ticket_roundtrip_and_expiry()
    {
        var time = new FakeTime();
        var t = new GxTokens(ApiFactory.JwtKey, time);
        var token = t.IssueTicket(11, 22);

        var ok = await t.ValidateTicketAsync(token);
        Assert.Equal(11, ok!.AccountId);
        Assert.Equal(22, ok.CharId);
        Assert.False(string.IsNullOrEmpty(ok.Jti));
        Assert.NotEqual(ok.Jti, (await t.ValidateTicketAsync(t.IssueTicket(11, 22)))!.Jti);   // 매번 다른 jti

        time.Now += TimeSpan.FromSeconds(40);   // 30초 + 여유 5초 넘김
        Assert.Null(await t.ValidateTicketAsync(token));
    }

    [Fact]
    public async Task Ticket_signed_with_other_key_or_tampered_is_rejected()
    {
        var t = new GxTokens(ApiFactory.JwtKey);
        var other = new GxTokens("another-key-another-key-another-key-0000");
        Assert.Null(await t.ValidateTicketAsync(other.IssueTicket(1, 2)));

        var token = t.IssueTicket(1, 2);
        var tampered = token[..^3] + (token[^3] == 'A' ? "BBB" : "AAA");
        Assert.Null(await t.ValidateTicketAsync(tampered));
    }

    [Fact]
    public void Short_key_is_refused() =>
        Assert.Throws<ArgumentException>(() => new GxTokens("too-short"));

    [Fact]
    public void Password_and_code_hashing()
    {
        var h = Passwords.Hash("password123");
        Assert.True(Passwords.Verify("password123", h));
        Assert.False(Passwords.Verify("password124", h));
        Assert.False(Passwords.Verify("x", "not-a-bcrypt-hash"));

        for (int i = 0; i < 50; i++) Assert.Matches("^[0-9]{6}$", Passwords.NewEmailCode());
        var ch = Passwords.HashCode("a@b.c", "123456");
        Assert.True(Passwords.CodeMatches("a@b.c", "123456", ch));
        Assert.False(Passwords.CodeMatches("a@b.c", "123457", ch));
        Assert.False(Passwords.CodeMatches("x@b.c", "123456", ch));   // 다른 이메일의 같은 코드
    }
}
