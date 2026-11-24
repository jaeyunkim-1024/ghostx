using GhostX.Shared;
using GhostX.Shared.Net;

namespace GhostX.GameServer.Tests;

public class SessionTests : IClassFixture<GameServerFixture>
{
    readonly GameServerFixture _f;
    public SessionTests(GameServerFixture f) => _f = f;

    C2S_Hello Hello() => new() { ProtocolVersion = GxVersion.Protocol, DataVersion = _f.DataVersion, ClientVersion = "test" };

    async Task<TestClient> EnterAsync(long acc, long ch)
    {
        var c = await _f.ConnectAsync();
        await c.SendAsync(Hello());
        await c.ReceiveAsync<S2C_HelloAck>();
        await c.SendAsync(new C2S_Auth { Ticket = _f.Tokens.IssueTicket(acc, ch) });
        return c;
    }

    async Task WaitUntilAsync(Func<Task<bool>> cond, int ms = 5000)
    {
        var end = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < end) { if (await cond()) return; await Task.Delay(50); }
        Assert.Fail("조건이 시간 안에 맞지 않음");
    }

    [DbFact]
    public async Task Hello_auth_ping_and_disconnect_clears_online()
    {
        var (acc, ch) = await _f.SeedAsync();
        await using var c = await _f.ConnectAsync();

        await c.SendAsync(Hello());
        var ack = await c.ReceiveAsync<S2C_HelloAck>();
        Assert.Equal(_f.DataVersion, ack.DataVersion);

        await c.SendAsync(new C2S_Auth { Ticket = _f.Tokens.IssueTicket(acc, ch) });
        var r = await c.ReceiveAsync<S2C_AuthResult>();
        Assert.Equal(ch, r.Character.CharId);
        Assert.Equal(1, r.Character.FamilyId);   // 세검 T1(2111) 장착
        Assert.Contains(r.Items, i => i.ItemId == 2001 && i.Count == 10 && i.Container == 0);
        Assert.Single(r.Skills);
        Assert.Equal(ch, await _f.OnlineCharAsync(acc));

        await c.SendAsync(new C2S_Ping { ClientTime = 1234 });
        Assert.Equal(1234, (await c.ReceiveAsync<S2C_Pong>()).ClientTime);

        await c.DisposeAsync();
        await WaitUntilAsync(async () => await _f.OnlineCharAsync(acc) == null);
    }

    [DbFact]
    public async Task Version_mismatch_is_kicked()
    {
        await using var c = await _f.ConnectAsync();
        await c.SendAsync(new C2S_Hello { ProtocolVersion = GxVersion.Protocol, DataVersion = "old-data" });
        Assert.Equal(KickReason.VersionMismatch, (await c.ExpectKickAsync()).Reason);

        await using var c2 = await _f.ConnectAsync();
        await c2.SendAsync(new C2S_Hello { ProtocolVersion = GxVersion.Protocol + 1, DataVersion = _f.DataVersion });
        Assert.Equal(KickReason.VersionMismatch, (await c2.ExpectKickAsync()).Reason);
    }

    [DbFact]
    public async Task Ticket_is_single_use_and_must_match_account()
    {
        var (acc, ch) = await _f.SeedAsync();
        var ticket = _f.Tokens.IssueTicket(acc, ch);

        await using var first = await _f.ConnectAsync();
        await first.SendAsync(Hello()); await first.ReceiveAsync<S2C_HelloAck>();
        await first.SendAsync(new C2S_Auth { Ticket = ticket });
        await first.ReceiveAsync<S2C_AuthResult>();

        await using var replay = await _f.ConnectAsync();
        await replay.SendAsync(Hello()); await replay.ReceiveAsync<S2C_HelloAck>();
        await replay.SendAsync(new C2S_Auth { Ticket = ticket });
        Assert.Equal(KickReason.BadTicket, (await replay.ExpectKickAsync()).Reason);

        // 남의 캐릭터 id 로 만든 티켓
        var (other, _) = await _f.SeedAsync();
        await using var wrong = await EnterAsync(other, ch);
        Assert.Equal(KickReason.BadTicket, (await wrong.ExpectKickAsync()).Reason);

        // 다른 키로 서명한 티켓
        await using var forged = await _f.ConnectAsync();
        await forged.SendAsync(Hello()); await forged.ReceiveAsync<S2C_HelloAck>();
        await forged.SendAsync(new C2S_Auth { Ticket = new GhostX.Server.Core.Auth.GxTokens("another-key-another-key-another-key-0000").IssueTicket(acc, ch) });
        Assert.Equal(KickReason.BadTicket, (await forged.ExpectKickAsync()).Reason);
    }

    [DbFact]
    public async Task Second_login_kicks_first_and_keeps_online_record()
    {
        var (acc, ch) = await _f.SeedAsync();
        await using var a = await EnterAsync(acc, ch);
        await a.ReceiveAsync<S2C_AuthResult>();

        await using var b = await EnterAsync(acc, ch);
        await b.ReceiveAsync<S2C_AuthResult>();

        Assert.Equal(KickReason.DuplicateLogin, (await a.ExpectKickAsync()).Reason);
        await Task.Delay(300);   // 밀려난 세션 정리가 새 세션의 접속 기록을 지우지 않아야 함
        Assert.Equal(ch, await _f.OnlineCharAsync(acc));

        await b.SendAsync(new C2S_Ping { ClientTime = 7 });
        Assert.Equal(7, (await b.ReceiveAsync<S2C_Pong>()).ClientTime);
    }

    [DbFact]
    public async Task Disabled_account_is_kicked()
    {
        var (acc, ch) = await _f.SeedAsync(status: 1);
        await using var c = await EnterAsync(acc, ch);
        Assert.Equal(KickReason.AccountDisabled, (await c.ExpectKickAsync()).Reason);
        Assert.Null(await _f.OnlineCharAsync(acc));
    }

    [DbFact]
    public async Task Protocol_violations_are_kicked()
    {
        // Hello 전에 Auth
        await using var early = await _f.ConnectAsync();
        await early.SendAsync(new C2S_Auth { Ticket = "x" });
        Assert.Equal(KickReason.Protocol, (await early.ExpectKickAsync()).Reason);

        // 최대보다 큰 프레임 헤더
        await using var big = await _f.ConnectAsync();
        await big.SendRawAsync(new byte[] { 0xFF, 0xFF, 0x01, 0x00 });
        Assert.Equal(KickReason.Protocol, (await big.ExpectKickAsync()).Reason);

        // 모르는 msgId
        await using var unknown = await _f.ConnectAsync();
        await unknown.SendRawAsync(FrameCodec.Encode(0x7EEE, new byte[] { 1, 2, 3 }));
        Assert.Equal(KickReason.Protocol, (await unknown.ExpectKickAsync()).Reason);

        // 초당 메시지 제한 (50)
        await using var spam = await _f.ConnectAsync();
        var many = Enumerable.Range(0, 80).SelectMany(i => FrameCodec.Encode(new C2S_Ping { ClientTime = i })).ToArray();
        await spam.SendRawAsync(many);
        object? m;
        do { m = await spam.ReceiveAsync(); } while (m is S2C_Pong);
        Assert.Equal(KickReason.TooManyMessages, Assert.IsType<S2C_Kick>(m).Reason);
    }

    [DbFact]
    public async Task Silent_connection_times_out()
    {
        await using var c = await _f.ConnectAsync();   // Hello 를 안 보냄 (제한 2초)
        var kick = await c.ExpectKickAsync(timeoutMs: 6000);
        Assert.Equal(KickReason.Timeout, kick.Reason);
    }
}
