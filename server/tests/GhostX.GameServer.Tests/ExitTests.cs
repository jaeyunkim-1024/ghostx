using GhostX.GameServer.World;
using GhostX.Shared;
using GhostX.Shared.Net;
using Microsoft.Extensions.DependencyInjection;

namespace GhostX.GameServer.Tests;

/// <summary>원작 맵 출구 (D 키): 출구 안에서 C2S_UseExit → 바로 그 맵, 도착 맵의 돌아가는 출구 앞에 섬 (영상 krgsaUzze2w)</summary>
[Collection("game")]
public class ExitTests
{
    readonly GameServerFixture _f;
    public ExitTests(GameServerFixture f) => _f = f;
    GameWorld World => _f.Host.Services.GetRequiredService<GameWorld>();

    [DbFact]
    public async Task Door_exit_moves_to_indoor_town_and_back_to_the_same_door()
    {
        var j = await _f.JoinAsync();
        await using var c = j.Client;

        // 출구에서 멀면 거절
        await c.SendAsync(new C2S_UseExit { Code = 2128 });
        await c.ReceiveUntilAsync<S2C_SystemNotice>(n => n.Text.Contains("멀리"));

        // 쇼핑타운 보석상점 문(2128) 앞 → 보석상점 128, 쇼핑타운으로 나가는 출구(1120) 가운데에 섬
        await World.InvokeAsync(() => { World.DebugMovePlayer(j.CharId, -101.75f, -17.5f); return 0; });
        await c.SendAsync(new C2S_UseExit { Code = 2128 });
        var shop = await c.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 128);
        Assert.Equal((-20.0f, -1.15f), (shop.Self.X, shop.Self.Z));
        await c.SendAsync(new C2S_MapReady { MapId = 128 });

        // 다시 나가면 쇼핑타운 보석상점 문 앞
        await c.SendAsync(new C2S_UseExit { Code = 1120 });
        var town = await c.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 120);
        Assert.Equal((-101.75f, -17.5f), (town.Self.X, town.Self.Z));
        await c.SendAsync(new C2S_MapReady { MapId = 120 });

        // 갈 맵이 없는 출구(창고 1008 = 코드 2001 로비 등)는 거절
        await World.InvokeAsync(() => { World.DebugMovePlayer(j.CharId, -20.8f, -20.0f); return 0; });
        await c.SendAsync(new C2S_UseExit { Code = 2001 });
        await c.ReceiveUntilAsync<S2C_SystemNotice>(n => n.Text.Contains("갈 수 없는"));
    }
}
