using Dapper;
using GhostX.GameServer.World;
using GhostX.Server.Core;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;

namespace GhostX.GameServer.Tests;

/// <summary>
/// QA-M 2026-11-29 (3-1 QA #11 · #17): 맵 11 사다리 → 꼭대기(CA_HANG2JUMP) → → 로 위층 → 문 2014, 높은 곳 열린 가장자리 뛰어내리기.
/// Unity 없이 클라와 같은 Shared 코드(LadderClimb · WalkArea)로 좌표를 시뮬레이션 — 바닥 = keepout 상자 윗면 · 걷는 사각형 원작 바닥 높이 중 발 이하 가장 높은 것.
/// </summary>
[Collection("game")]
public class LadderDropTests
{
    readonly GameServerFixture _f;
    public LadderDropTests(GameServerFixture f) => _f = f;
    GameWorld World => _f.Host.Services.GetRequiredService<GameWorld>();

    sealed class Sim
    {
        public WalkArea A = null!;
        public List<(float X0, float X1, float Z0, float Z1, float Floor)> Rects = new();
        public float X, Y, Z;
        public bool Jumping;
        public float LastDrop;
        public readonly LadderClimb Ladder = new();

        float Floor(float x, float z, float feet)
        {
            float g = A.KeepoutFloor(x, z, feet);
            foreach (var r in Rects)
                if (x >= r.X0 && x <= r.X1 && z >= r.Z0 && z <= r.Z1 && r.Floor <= feet + WalkArea.KeepoutTopMargin && r.Floor > g) g = r.Floor;
            return g;
        }

        /// <summary>방향키 한 프레임 (원작 좌표 방향 → 게임 −x · −z). 막히면 false. 사다리를 잡으면 true 이고 Ladder.Busy</summary>
        public bool Move(float origDx, float origDz, float dt = 0.02f, float speed = 5f)
        {
            float x = X, y = Y, z = Z;
            if (Ladder.TryGrab(A.Ladders, ref x, ref y, ref z, true, !Jumping, false, 1, out _)) { X = x; Y = y; Z = z; return true; }
            float nx = X - origDx * speed * dt, nz = Z - origDz * speed * dt;
            if (!A.IsWalkable(nx, nz, Y, X, Z)) return false;   // 클라 MapWalkArea.Slide · 서버 PathWalkable 과 같은 함수 (발 높이 + 칸 높이 조건 QA-21)
            X = nx; Z = nz;
            float g = Floor(X, Z, Y);
            if (Y - g > 0.6f) LastDrop = Y - g;            // LocalPlayer.DropFallMin — 낙하 동작 후 착지
            if (!float.IsNegativeInfinity(g)) Y = g;
            return true;
        }

        public void Origin(float ox, float oy, float oz) { X = -ox; Y = oy; Z = -oz; Jumping = false; LastDrop = 0f; Ladder.Reset(); }
        public float OX => -X;
        public float OZ => -Z;
    }

    static Sim Load()
    {
        var dir = GxData.FindDataDir(new ConfigurationBuilder().AddEnvironmentVariables().Build());
        var json = File.ReadAllText(Path.Combine(dir, "maps", "map_11_walk.json"));
        var s = new Sim { A = GxData.ParseWalk(json) };
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        foreach (var r in doc.RootElement.GetProperty("rects").EnumerateArray())
            s.Rects.Add((r.GetProperty("x0").GetSingle(), r.GetProperty("x1").GetSingle(), r.GetProperty("z0").GetSingle(), r.GetProperty("z1").GetSingle(), r.GetProperty("slope").GetSingle()));
        return s;
    }

    [Fact]
    public void Ladder_top_to_door_2014_and_drop_from_open_edge()
    {
        var s = Load();
        // ---- QA #11: 턱 위(원작 x 28 · 높이 1.12 · z 4.5) → 오른쪽(→ = 원작 +x)으로 걸어 사다리를 잡음
        s.Origin(28f, 1.12f, 4.5f);
        int guard = 0;
        while (!s.Ladder.Busy && guard++ < 500) Assert.True(s.Move(1f, 0f));
        Assert.True(s.Ladder.Busy);
        Assert.Equal(TutorialRules.LadderMaxX - 0.6f, s.OX, 3);   // 사다리 앞 (원작 0x5452b3)
        Assert.Equal(6, s.Ladder.Facing);                          // 사다리 쪽 270°
        // ↑ 1.0 m/초로 위 끝까지
        float x = s.X, y = s.Y, z = s.Z;
        LadderClimb.Step st = LadderClimb.Step.None;
        for (guard = 0; guard < 2000 && st != LadderClimb.Step.ReachTop; guard++) st = s.Ladder.Climb(ref x, ref y, ref z, 1f, 0.02f, false);
        Assert.Equal(LadderClimb.Step.ReachTop, st);
        Assert.Equal(8f, y, 3);
        Assert.Equal(TutorialRules.LadderMaxX - 0.3f, -x, 3);
        // 올라서는 동작(CA_HANG2JUMP) 동안 → 를 눌러도 다시 안 잡힘 (원작 상태 0xa) — QA #11 원인
        s.Ladder.BeginTop(1.0f);
        float ty = y;
        Assert.False(s.Ladder.TryGrab(s.A.Ladders, ref x, ref ty, ref z, true, true, false, 1, out _));
        bool done = false;
        for (guard = 0; guard < 100 && !done; guard++) done = s.Ladder.TickTop(0.02f, ref x, ref z, false);
        Assert.True(done);
        Assert.Equal(TutorialRules.LadderMaxX - 0.3f + LadderClimb.Hang2JumpForward, -x, 3);   // 원작 31.10 (동작 끝 0x41b3c0)
        s.X = x; s.Y = y; s.Z = z;
        // 위층 바닥 7.65 에 섬 · 서버 판정도 받음 (keepout 건물 윗면 · 사각형 2014)
        Assert.True(s.A.IsWalkable(s.X, s.Z, 7.65f));
        Assert.Equal(7.65f, s.A.KeepoutFloor(s.X, s.Z, s.Y), 2);
        s.Y = 7.65f;
        // → 로 위층을 걸어 전기문(1103: 원작 x > 33.5 · 높이 > 7.6) → 문 2014
        Assert.True(s.Move(1f, 0f));
        Assert.False(s.Ladder.Busy);                               // 다시 안 잡힘 (잡기 상자 maxX 31.08 밖)
        for (guard = 0; guard < 500 && s.OX < 35f; guard++) Assert.True(s.Move(1f, 0f));
        Assert.True(s.OX > 33.5f && s.Y > 7.6f);
        Assert.Equal(0f, s.LastDrop);
        Assert.Equal(2014, s.A.ExitAt(s.X, s.Z)?.Code);
        Assert.Null(TutorialRules.ExitBlocked(TutorialRules.Hall1, 2014, false, 0));

        // ---- QA #17: 위층 왼쪽 열린 가장자리(원작 z 3.5 — 사다리 옆)로 걸어 나가면 아래 턱(1.12)으로 떨어짐
        s.Origin(33f, 7.65f, 3.5f);
        for (guard = 0; guard < 500 && s.OX > 29.5f; guard++) Assert.True(s.Move(-1f, 0f));
        Assert.False(s.Ladder.Busy);
        Assert.Equal(1.12f, s.Y, 2);
        Assert.InRange(s.LastDrop, 6.4f, 6.6f);
        // 앞(원작 −z) = 난간 쪽: 걷는 사각형 끝(z 3)에서 막힘 — 아래(z 1~3)는 걷는 칸이 아님
        s.Origin(35f, 7.65f, 3.5f);
        for (guard = 0; guard < 500 && s.Move(0f, -1f); guard++) { }
        Assert.InRange(s.OZ, 3f, 3.2f);
        Assert.Equal(7.65f, s.Y, 2);
        // 왼쪽이지만 아래가 걷는 칸 밖(원작 z 5.5 — 아래 사각형은 z ≤ 5) = 막힘
        s.Origin(33f, 7.65f, 5.5f);
        for (guard = 0; guard < 500 && s.Move(-1f, 0f); guard++) { }
        Assert.InRange(s.OX, 31f, 31.2f);
        Assert.Equal(7.65f, s.Y, 2);
        // 사다리 자리(원작 z 4.5)로 걸어 나가면 원작대로 사다리를 잡음(위쪽 절반 → y = maxY − 1.4), 점프로 뛰어내리면 안 잡고 떨어짐
        s.Origin(33f, 7.65f, 4.5f);
        for (guard = 0; guard < 500 && !s.Ladder.Busy; guard++) Assert.True(s.Move(-1f, 0f));
        Assert.True(s.Ladder.Busy);
        Assert.Equal(TutorialRules.LadderMaxY - 1.4f, s.Y, 3);
        s.Origin(33f, 7.65f, 4.5f);
        s.Jumping = true;
        for (guard = 0; guard < 500 && s.OX > 29.5f; guard++) Assert.True(s.Move(-1f, 0f));
        Assert.False(s.Ladder.Busy);
        Assert.Equal(1.12f, s.Y, 2);
    }

    /// <summary>
    /// QA-21: 낮은 칸 → 높은 칸(keepout 상자 없음)은 걸어서 못 들어가고 발이 원작 바닥 − 0.32 를 넘으면(점프) 들어감, 높은 칸 → 낮은 칸은 들어감 (원작 0x558e60).
    /// 182 = 바닥 0 → 18m 단(예전엔 걸어 들어가 30m 위 레이로 단 위에 올라섬) · 216 경사로 끝(메시 9.07 ↔ 원작 바닥 9.38) · 121 경사로(0.74 ↔ 0.85) 는 그대로 걸어감
    /// </summary>
    [Fact]
    public void High_rect_needs_jump_low_rect_drop_and_ramps_stay()
    {
        var dir = GxData.FindDataDir(new ConfigurationBuilder().AddEnvironmentVariables().Build());
        WalkArea Map(int id) => GxData.ParseWalk(File.ReadAllText(Path.Combine(dir, "maps", $"map_{id}_walk.json")));
        var a = Map(182);
        Assert.False(a.IsWalkable(-30f, -11f, 0f, -30f, -10.5f));                 // 걸어서 18m 단으로 = 막힘
        Assert.False(a.PathWalkable(-30f, -9f, -30f, -11.5f, 0f));                 // 서버 검증도 거절
        Assert.True(a.IsWalkable(-30f, -11f, 17.8f, -30f, -10.5f));               // 발이 18 − 0.32 위 (점프 높이) = 들어감
        Assert.True(a.IsWalkable(-30f, -10.5f, 18f, -30f, -11f));                 // 18m 단 → 바닥 0 = 뛰어내리기 (QA 17)
        Assert.True(a.ClimbsInto(-30f, -10.5f, -30f, -11f));                       // 클라가 그 순간 바로 서버에 알림
        Assert.True(Map(216).IsWalkable(-66f, -18f, 9.071f, -66.5f, -18f));           // 216 경사로 끝 → 9.38 단
        Assert.True(Map(121).IsWalkable(-51.5f, -60.5f, 0.739f, -51.5f, -60f));       // 121 경사로 → 0.85 단
    }

    /// <summary>
    /// QA-26: 원작 tpglist 판정 개체 (walk json ladders · stands · slopes) — 156 헬기착륙장 사다리(회전 2)로 6.64 칸 위에 섬 · 147 숨은 경사로(7.95 → 12.29) ·
    /// 184 숨은 판정 상자 18m 단 윗면 · 110 다리 홈(메시 2.9 ↔ 칸 4.0)은 칸 바닥이 받침 · 다리 끝 너머(아래가 0 칸)는 그대로 떨어짐 (QA 17)
    /// </summary>
    [Fact]
    public void Original_judge_objects_ladder_slope_stand_and_rect_support()
    {
        var dir = GxData.FindDataDir(new ConfigurationBuilder().AddEnvironmentVariables().Build());
        WalkArea Map(int id) => GxData.ParseWalk(File.ReadAllText(Path.Combine(dir, "maps", $"map_{id}_walk.json")));
        // 156 사다리 (판정 개체 70 w_ladder_01, 원작 x 43.23~43.45 · y −0.03~7.47 · 회전 2) → 위 끝 y 7 → 앞으로 0.32 = 6.64 칸
        var a = Map(156);
        Assert.Equal(2, a.Ladders.Count);
        var lad = new LadderClimb();
        float x = -42.8f, y = 0f, z = -24.2f;
        Assert.True(lad.TryGrab(a.Ladders, ref x, ref y, ref z, true, true, false, 1, out _));
        LadderClimb.Step st = LadderClimb.Step.None;
        for (int i = 0; i < 2000 && st != LadderClimb.Step.ReachTop; i++) st = lad.Climb(ref x, ref y, ref z, 1f, 0.02f, false);
        Assert.Equal(LadderClimb.Step.ReachTop, st);
        Assert.Equal(7f, y, 3);
        lad.BeginTop(0f);
        Assert.True(lad.TickTop(0.02f, ref x, ref z, false));
        Assert.True(a.IsWalkable(x, z, y, x, z));
        Assert.Equal(6.64f, a.HiddenFloor(x, z, y), 2);                       // 헬기착륙장 덩어리 keepout 윗면에 섬 (원작 x 43.47)
        Assert.True(a.IsWalkable(x - 1.2f, z, 6.64f, x, z));                   // → 6.64 칸(사각형 4)으로 걸어 들어감
        // 147 숨은 경사로 (판정 개체 192, 투명도 0): 낮은 끝 7.95 → 높은 끝 12.29, 위층 11.4 칸 경계 x −36.5 에서 ≥ 11.4 − 0.32
        var b = Map(147);
        Assert.Single(b.Slopes);
        Assert.InRange(b.TpgFloor(-31.2f, -30f, 7.95f), 7.95f, 8.1f);
        Assert.True(b.TpgFloor(-36.4f, -30f, 11.9f) >= 11.4f - WalkArea.RectFloorSlack);
        Assert.True(b.IsWalkable(-36.6f, -30f, b.TpgFloor(-36.4f, -30f, 11.9f), -36.4f, -30f));
        // 184 숨은 판정 상자 31 = 18m 단 윗면 (보이는 면 없음) — 점프로 발이 18 − 0.3 위면 착지
        Assert.Equal(18.008f, Map(184).TpgFloor(-20f, -20f, 17.8f), 2);
        // 110 다리 홈: 다리 칸 4.0 위에서 홈(메시 2.9)으로 = 칸 바닥 4.0 이 받침 · 다리 끝 너머 0 칸(메시 0) = 떨어짐 (QA 17)
        var c = Map(110);
        Assert.Equal(4f, c.SupportFloor(-116.75f, 1f, 4f, 2.9f), 2);
        Assert.Equal(0f, c.SupportFloor(-118.5f, 1f, 4f, 0f), 2);
    }

    /// <summary>서버 이동 검증(C2S_Move.Y): 사다리 꼭대기 올라선 자리 · 위층 · 뛰어내리는 중은 받고, 위층 건물 밑(땅 높이)은 거절</summary>
    [DbFact]
    public async Task Server_accepts_ladder_top_and_drop_positions()
    {
        var j = await _f.JoinAsync(beforeJoin: async ch =>
        {
            await using var c2 = new MySqlConnection(GameServerFixture.TestDb);
            await c2.ExecuteAsync("UPDATE `character` SET map_id = 11 WHERE char_id = @ch", new { ch });
        });
        await using var c = j.Client;
        Assert.Equal(11, j.Enter.MapId);
        await World.InvokeAsync(() => { World.DebugMovePlayer(j.CharId, -30.477f, -4.5f); return 0; });   // 사다리 앞
        await Task.Delay(300);
        await c.SendAsync(new C2S_Move { Seq = 1, X = -31.097f, Z = -4.5f, Y = 8f });                        // 올라서기 끝 (원작 31.10, y 8)
        await c.ExpectNoneAsync<S2C_MoveCorrect>(m => m.Seq == 1, 300);
        await c.SendAsync(new C2S_Move { Seq = 2, X = -32.5f, Z = -4.5f, Y = 7.65f, State = MoveState.Run });   // 위층
        await c.ExpectNoneAsync<S2C_MoveCorrect>(m => m.Seq == 2, 300);
        await World.InvokeAsync(() => { World.DebugMovePlayer(j.CharId, -31.2f, -3.5f); return 0; });
        await Task.Delay(300);
        await c.SendAsync(new C2S_Move { Seq = 3, X = -30.4f, Z = -3.5f, Y = 4f, State = MoveState.Jump });      // 왼쪽 가장자리에서 떨어지는 중
        await c.ExpectNoneAsync<S2C_MoveCorrect>(m => m.Seq == 3, 300);
        await World.InvokeAsync(() => { World.DebugMovePlayer(j.CharId, -30.4f, -4.5f); return 0; });
        await Task.Delay(300);
        await c.SendAsync(new C2S_Move { Seq = 4, X = -31.5f, Z = -4.5f, Y = 1.12f });                        // 위층 건물 밑 (턱 높이) = 벽
        await c.ReceiveUntilAsync<S2C_MoveCorrect>(m => m.Seq == 4);
    }
}
