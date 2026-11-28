using GhostX.Shared;
using GhostX.Shared.Net;

namespace GhostX.GameServer.Tests;

/// <summary>
/// MOVE360: 부드러운 이동 + 게임패드 360도 (사용자 개편 2026-11-28 — 01.Rebuild/03.원작_동작_분석/35-360도_이동_개편.md).
/// 클라가 가속·감속하고 스틱으로 아무 각도 · 느린 속도로 움직여도 서버 이동 검증(속도 상한 · 걷는 칸)은 그대로 통과하고,
/// 방향(0~359, 1도 단위)이 남에게 그대로 중계되는지 확인. 서버 코드는 바꾸지 않음 (프로토콜 그대로)
/// </summary>
[Collection("game")]
public class Move360Tests
{
    readonly GameServerFixture _f;
    public Move360Tests(GameServerFixture f) => _f = f;

    async Task<(TestClient Client, long CharId, S2C_EnterMap Enter)> JoinAsync()
    {
        var (acc, ch) = await _f.SeedAsync();
        var c = await _f.ConnectAsync();
        await c.SendAsync(new C2S_Hello { ProtocolVersion = GxVersion.Protocol, DataVersion = _f.DataVersion });
        await c.ReceiveAsync<S2C_HelloAck>();
        await c.SendAsync(new C2S_Auth { Ticket = _f.Tokens.IssueTicket(acc, ch) });
        await c.ReceiveAsync<S2C_AuthResult>();
        var enter = await c.ReceiveUntilAsync<S2C_EnterMap>();
        await c.SendAsync(new C2S_MapReady { MapId = enter.MapId });
        return (c, ch, enter);
    }

    [DbFact]
    public async Task Analog_angle_and_accelerating_steps_are_accepted_and_relayed()
    {
        var ja = await JoinAsync();
        await using var a = ja.Client;
        var jb = await JoinAsync();
        await using var b = jb.Client;
        await a.ReceiveUntilAsync<S2C_EntitySpawn>(s => s.Entity.EntityId == jb.CharId);

        // 37도(스틱 대각선 사이 각) 방향으로 가속하며 0.1초마다: 0.05 → 0.15 → 0.3 → 0.5 m (5 m/s 상한 안)
        const short dir = 37;
        var rad = dir * MathF.PI / 180f;
        float ux = MathF.Sin(rad), uz = MathF.Cos(rad);   // Dir 규칙: 0 = +Z, 시계 방향 (+X = 90)
        float x = ja.Enter.Self.X, z = ja.Enter.Self.Z, walked = 0f;
        uint seq = 0;
        await Task.Delay(300);
        foreach (var step in new[] { 0.05f, 0.15f, 0.3f, 0.5f })
        {
            walked += step;
            await a.SendAsync(new C2S_Move { Seq = ++seq, X = x + ux * walked, Z = z + uz * walked, Dir = dir, State = MoveState.Run });
            await Task.Delay(100);
        }
        var run = await b.ReceiveUntilAsync<S2C_EntityMoveBatch>(m => m.Moves.Any(v => v.EntityId == ja.CharId && v.Dir == dir && v.State == MoveState.Run));
        var mv = run.Moves.Last(v => v.EntityId == ja.CharId);
        Assert.Equal(dir, mv.Dir);
        await a.ExpectNoneAsync<S2C_MoveCorrect>(_ => true);   // 어느 걸음도 되돌려지지 않음

        // 감속하며 멈춤 (0.2 → 0.05 m) → 대기, 마지막 자리 그대로
        foreach (var step in new[] { 0.2f, 0.05f })
        {
            walked += step;
            await a.SendAsync(new C2S_Move { Seq = ++seq, X = x + ux * walked, Z = z + uz * walked, Dir = dir, State = MoveState.Run });
            await Task.Delay(100);
        }
        await a.SendAsync(new C2S_Move { Seq = ++seq, X = x + ux * walked, Z = z + uz * walked, Dir = dir, State = MoveState.Idle });
        var idle = await b.ReceiveUntilAsync<S2C_EntityMoveBatch>(m => m.Moves.Any(v => v.EntityId == ja.CharId && v.State == MoveState.Idle));
        var last = idle.Moves.Last(v => v.EntityId == ja.CharId);
        Assert.Equal(x + ux * walked, last.X, 3);
        Assert.Equal(z + uz * walked, last.Z, 3);
        await a.ExpectNoneAsync<S2C_MoveCorrect>(_ => true);
    }

    [DbFact]
    public async Task Turning_in_place_relays_each_angle_and_wraps_to_0_359()
    {
        var ja = await JoinAsync();
        await using var a = ja.Client;
        var jb = await JoinAsync();
        await using var b = jb.Client;
        await a.ReceiveUntilAsync<S2C_EntitySpawn>(s => s.Entity.EntityId == jb.CharId);

        // 제자리에서 천천히 도는 동안(클라는 3도 이상 바뀌면 10Hz 로 알림) 각이 그대로 중계, 범위 밖 값은 0~359 로
        float x = ja.Enter.Self.X, z = ja.Enter.Self.Z;
        await Task.Delay(300);
        uint seq = 0;
        foreach (var (sent, want) in new (short, short)[] { (350, 350), (365, 5), (-23, 337) })
        {
            await a.SendAsync(new C2S_Move { Seq = ++seq, X = x, Z = z, Dir = sent, State = MoveState.Idle });
            var batch = await b.ReceiveUntilAsync<S2C_EntityMoveBatch>(m => m.Moves.Any(v => v.EntityId == ja.CharId && v.Dir == want));
            Assert.Equal(want, batch.Moves.Last(v => v.EntityId == ja.CharId).Dir);
            await a.ExpectNoneAsync<S2C_MoveCorrect>(_ => true);
        }
    }
}
