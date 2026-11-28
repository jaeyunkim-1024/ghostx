using GhostX.Shared;
using GhostX.Shared.Net;

namespace GhostX.GameServer.Tests;

/// <summary>
/// JUMP2: 원작 2단 점프 — 공중에서 S 한 번 더 (01.Rebuild/03.원작_동작_분석/33-2단_점프.md).
/// 원작은 점프 패킷 0xbbd 의 점프 종류(0 = 1단, 1 = 2단)로 남에게도 2단을 보여 줌 (중국판 exe 0x430350 · 0x440976).
/// 리메이크는 이동 상태 MoveState.Jump2 를 그대로 중계. 높이는 클라 연출이라 서버는 평면 이동만 검사(공중 수평 속도 ≤ 3.6 m/s 로 땅보다 느림)
/// </summary>
[Collection("game")]
public class JumpTests
{
    readonly GameServerFixture _f;
    public JumpTests(GameServerFixture f) => _f = f;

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
    public async Task Second_jump_state_is_relayed_to_others()
    {
        var ja = await JoinAsync();
        await using var a = ja.Client;
        var jb = await JoinAsync();
        await using var b = jb.Client;
        await a.ReceiveUntilAsync<S2C_EntitySpawn>(s => s.Entity.EntityId == jb.CharId);

        var x = ja.Enter.Self.X; var z = ja.Enter.Self.Z;
        await Task.Delay(300);
        // 1단 점프 (제자리) → 0.3초 뒤 2단 점프 + 공중 이동 0.6m (2단 오름 수평 2.6 m/s × 0.3초 ≈ 0.78m 안쪽)
        await a.SendAsync(new C2S_Move { Seq = 1, X = x, Z = z, Dir = 0, State = MoveState.Jump });
        var j1 = await b.ReceiveUntilAsync<S2C_EntityMoveBatch>(m => m.Moves.Any(v => v.EntityId == ja.CharId && v.State == MoveState.Jump));
        Assert.Equal(MoveState.Jump, j1.Moves.Last(v => v.EntityId == ja.CharId).State);

        await Task.Delay(300);
        await a.SendAsync(new C2S_Move { Seq = 2, X = x + 0.6f, Z = z, Dir = 90, State = MoveState.Jump2 });
        var j2 = await b.ReceiveUntilAsync<S2C_EntityMoveBatch>(m => m.Moves.Any(v => v.EntityId == ja.CharId && v.State == MoveState.Jump2));
        var mv = j2.Moves.Last(v => v.EntityId == ja.CharId);
        Assert.Equal(MoveState.Jump2, mv.State);
        Assert.Equal(x + 0.6f, mv.X, 3);
        await a.ExpectNoneAsync<S2C_MoveCorrect>(c => c.Seq == 2);

        // 착지 → 대기
        await Task.Delay(300);
        await a.SendAsync(new C2S_Move { Seq = 3, X = x + 0.6f, Z = z, Dir = 90, State = MoveState.Idle });
        await b.ReceiveUntilAsync<S2C_EntityMoveBatch>(m => m.Moves.Any(v => v.EntityId == ja.CharId && v.State == MoveState.Idle));
    }

    [Fact]
    public void Jump2_value_is_appended_without_changing_old_states()
    {
        // 기존 값(Idle 0 · Run 1 · Jump 2)은 그대로, 2단 점프만 3 으로 추가 (옛 기록·다른 메시지 해석이 바뀌지 않게)
        Assert.Equal(0, (byte)MoveState.Idle);
        Assert.Equal(1, (byte)MoveState.Run);
        Assert.Equal(2, (byte)MoveState.Jump);
        Assert.Equal(3, (byte)MoveState.Jump2);
    }
}
