using Dapper;
using GhostX.GameServer.World;
using GhostX.Shared.Net;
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
    }
}
