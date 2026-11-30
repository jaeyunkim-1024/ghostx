using System.Collections.Generic;
using GhostX.Shared.Data;
using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

/// <summary>피드백 22 (2026-11-30): 미션 5 보스 방 1002 입장 위치 · 원작 칸 사이 z 틈 넘기 (Shared MissionArrivalRules · WalkArea.GapStep)</summary>
public class Feedback22ArrivalTests
{
    static WalkArea.Rect R(float x0, float x1, float z0, float z1, int code = 0) => new() { X0 = x0, X1 = x1, Z0 = z0, Z1 = z1, Code = code, Floor = 0 };

    [Fact]
    public void Boss_room_1002_spawn_moves_to_boss_side()
    {
        // 원작 map_1002.xml rangelist 두 칸 (게임 좌표) — 사이 x 3.8m 틈 (원작도 못 넘음)
        var a = new WalkArea(1002, new List<WalkArea.Rect> { R(-56.2f, -29.3f, -4.5f, 3f), R(-100f, -60f, -7f, 3f) }, new List<WalkArea.Box>());
        var g = a.Groups();
        Assert.NotEqual(g[0], g[1]);
        // 험비(보스) · 몬스터 배치 = 앞 칸 (spawns.csv 100201~100206)
        var content = new List<MissionArrivalRules.Point>
        {
            new(-44.58f, 0.08f, true), new(-42f, 0f, false), new(-41f, 0f, false), new(-39.61f, 0.08f, false),
        };
        // maps.csv 입장 위치 (−100, −7) = 뒤 칸 구석 → 고침: 앞 칸, 보스에서 가장 먼 모서리 안쪽 (원작 장면 es24 의 나 (−29, −1.8) 쪽 끝)
        Assert.True(MissionArrivalRules.NeedsFix(a, -100f, -7f, content, out var fx, out var fz));
        Assert.Equal(-29.8f, fx, 3);
        Assert.Equal(-4f, fz, 3);
        Assert.Equal(g[0], a.GroupAt(g, fx, fz));
        // 이미 앞 칸이면 그대로
        Assert.False(MissionArrivalRules.NeedsFix(a, -30f, -1.8f, content, out _, out _));
    }

    [Fact]
    public void Original_z_gap_is_crossed_but_x_gap_is_not()
    {
        // 원작 map_210.xml: 사원 마당 칸 z −26 ~ −21 과 큰 칸 z −20.5 ~ 1 사이 0.5m z 틈 (원작 0x558e60 z ±1.2 여유로 넘음)
        var a = new WalkArea(210, new List<WalkArea.Rect> { R(-75f, 16.5f, -20.5f, 1f), R(-47.5f, -29f, -26f, -21f) }, new List<WalkArea.Box>());
        var g = a.Groups();
        Assert.Equal(g[0], g[1]);
        Assert.False(a.IsWalkable(-40f, -20.7f));                                             // 틈 자체는 칸 밖
        Assert.True(a.GapStep(-40f, -20.45f, -40f, -20.6f, 0f, false, out var nx, out var nz));   // 큰 칸 끝 → 틈 = 마당 칸 안으로
        Assert.Equal((-40f, -21f), (nx, nz));
        Assert.True(a.GapStep(-40f, -21.05f, -40f, -20.9f, 0f, false, out _, out nz));            // 반대로도
        Assert.Equal(-20.5f, nz);
        Assert.False(a.GapStep(-20f, -20.45f, -20f, -20.6f, 0f, false, out _, out _));           // x 가 마당 칸 밖이면 막힘 (예전 그대로)
        Assert.True(a.CrossesGap(-40f, -20.45f, -40f, -21.05f));
        // x 틈은 원작도 여유 없음 (1002)
        var b = new WalkArea(1002, new List<WalkArea.Rect> { R(-56.2f, -29.3f, -4.5f, 3f), R(-100f, -60f, -7f, 3f) }, new List<WalkArea.Box>());
        Assert.False(b.GapStep(-56.1f, 0f, -56.3f, 0f, 0f, false, out _, out _));
    }
}
