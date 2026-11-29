using Dapper;
using GhostX.GameServer.World;
using GhostX.Server.Core;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;

namespace GhostX.GameServer.Tests;

/// <summary>튜토리얼 기본 (C1 2026-11-29, 01.Rebuild/00.설계/11-튜토리얼_시작_스토리.md): 저장 맵 11 = 튜토리얼 방 → 위층 문 2014 → 14 → 요괴병기 고르기</summary>
[Collection("game")]
public class TutorialTests
{
    readonly GameServerFixture _f;
    public TutorialTests(GameServerFixture f) => _f = f;
    GameWorld World => _f.Host.Services.GetRequiredService<GameWorld>();

    [DbFact]
    public async Task New_character_starts_tutorial_and_chooses_weapon_in_control_room()
    {
        var j = await _f.JoinAsync(beforeJoin: async ch =>
        {
            await using var c2 = new MySqlConnection(GameServerFixture.TestDb);
            await c2.ExecuteAsync("UPDATE `character` SET map_id = 11 WHERE char_id = @ch", new { ch });
        });
        await using var c = j.Client;
        Assert.Equal(11, j.Enter.MapId);

        await World.InvokeAsync(() => { World.DebugMovePlayer(j.CharId, -35f, -4.5f); return 0; });   // 위층 문 2014
        await c.SendAsync(new C2S_UseExit { Code = 2014 });
        await c.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 14);
        await c.SendAsync(new C2S_MapReady { MapId = 14 });

        await World.InvokeAsync(() => { World.DebugMovePlayer(j.CharId, -13f, -15f); return 0; });   // 가운데 요괴병기 (30001 모비딕)
        await c.SendAsync(new C2S_TutorialChoose { Index = 1 });
        var r = await c.ReceiveUntilAsync<S2C_TutorialResult>();
        Assert.Equal(TutorialResultCode.Ok, r.Code);
        Assert.Equal(30001, r.ArmItemId);

        // QA #20: 14 → 11 → 12 — 튜토리얼 몬스터 = 원작 62 모습 · HP 10(0x56f820) · Lv1 (Lv23 블러디 탕 능력치 아님)
        await World.InvokeAsync(() => { World.DebugMovePlayer(j.CharId, -14f, 0f); return 0; });   // 출구 1127
        await c.SendAsync(new C2S_UseExit { Code = 1127 });
        await c.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 11);
        await c.SendAsync(new C2S_MapReady { MapId = 11 });
        await World.InvokeAsync(() => { World.DebugMovePlayer(j.CharId, -61f, 2f); return 0; });   // 출구 2012
        await c.SendAsync(new C2S_UseExit { Code = 2012 });
        var e12 = await c.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 12);
        var mob = e12.Entities.First(x => x.Kind == EntityKind.Monster);
        Assert.Equal(TutorialRules.MonsterId, mob.MonsterId);
        Assert.Equal(TutorialRules.MonsterLevel, mob.Level);
        Assert.Equal(TutorialRules.MonsterHp, mob.MaxHp);
    }

    /// <summary>QA-T 2026-11-29: 튜토리얼 keepout 예외 없앰 → 원작 높이 규칙(0x68adc0) — 턱은 땅에서 벽 · 점프로 올라섬, 위층 건물은 땅에서 벽 · 위층(7.65) 위는 걸음</summary>
    [Fact]
    public void Tutorial_keepout_is_original_3d_box_step_and_upper_floor()
    {
        var dir = GxData.FindDataDir(new ConfigurationBuilder().AddEnvironmentVariables().Build());
        var a = GxData.ParseWalk(File.ReadAllText(Path.Combine(dir, "maps", "map_11_walk.json")));
        Assert.False(a.IsWalkable(-25f, 2f, 0f));        // 턱(높이 1.12) — 땅에서는 벽
        Assert.True(a.IsWalkable(-25f, 2f, 1.0f));       // 점프로 발이 1.12 − 0.3 을 넘으면 들어감
        Assert.Equal(1.12f, a.KeepoutFloor(-25f, 2f, 1.0f), 2);   // 그 윗면에 섬
        Assert.False(a.IsWalkable(-33f, -4.5f, 1.12f));  // 위층 건물 밑(출구 2014 사각형 xz) — 벽 (QA #8)
        Assert.True(a.IsWalkable(-33f, -4.5f, 7.65f));   // 위층 위는 걸음
        float ox = 30.5f, oy = 1.125f, oz = 4.5f; int d = 0;   // 원작 좌표 턱 위 사다리 앞
        Assert.True(TutorialRules.LadderTest(ref ox, ref oy, ref oz, ref d, false));
        Assert.Equal(6, d);                               // 사다리 쪽(270°)을 봄
        Assert.Equal(TutorialRules.LadderMaxX - 0.6f, ox, 3);
    }
}
