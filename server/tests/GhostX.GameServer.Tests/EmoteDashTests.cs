using GhostX.Shared;
using GhostX.Shared.Net;

namespace GhostX.GameServer.Tests;

/// <summary>
/// QA-25 조작법 키: F5~F8 감정 표현 중계 · →→ 대쉬 이동 속도 (01.Rebuild/03.원작_동작_분석/37-조작법_키_대조.md §3 · §4). 기본 동작만
/// </summary>
[Collection("game")]
public class EmoteDashTests
{
    readonly GameServerFixture _f;
    public EmoteDashTests(GameServerFixture f) => _f = f;

    [DbFact]
    public async Task Emote_is_echoed_and_dash_move_is_accepted()
    {
        var (acc, ch) = await _f.SeedAsync();
        await using var c = await _f.ConnectAsync();
        await c.SendAsync(new C2S_Hello { ProtocolVersion = GxVersion.Protocol, DataVersion = _f.DataVersion });
        await c.ReceiveAsync<S2C_HelloAck>();
        await c.SendAsync(new C2S_Auth { Ticket = _f.Tokens.IssueTicket(acc, ch) });
        await c.ReceiveAsync<S2C_AuthResult>();
        var enter = await c.ReceiveUntilAsync<S2C_EnterMap>();
        await c.SendAsync(new C2S_MapReady { MapId = enter.MapId });

        // 감정 표현 2(감사) → 보낸 사람에게도 돌아옴 (원작: 받은 클라 모두 동작)
        await c.SendAsync(new C2S_Emote { No = 2 });
        var em = await c.ReceiveUntilAsync<S2C_Emote>();
        Assert.Equal(ch, em.EntityId);
        Assert.Equal(2, em.No);

        // 대쉬: 0.2초 뒤 1.8m (달리기 5 m/s 검증 한도 1.5m 를 넘지만 대쉬 × 2 한도 2.7m 안)
        var x = enter.Self.X; var z = enter.Self.Z;
        await c.SendAsync(new C2S_Move { Seq = 1, X = x, Z = z, Dir = 90, State = MoveState.Idle });
        await Task.Delay(200);
        await c.SendAsync(new C2S_Move { Seq = 2, X = x + 1.8f, Z = z, Dir = 90, State = MoveState.Dash });
        await c.ExpectNoneAsync<S2C_MoveCorrect>(m => m.Seq == 2);
    }
}
