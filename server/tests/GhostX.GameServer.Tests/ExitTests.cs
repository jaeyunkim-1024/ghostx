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

    /// <summary>FIN-A 11-29 퀘스트 맵: 창고 1008(출구 없음) = 퀘스트 82 진행 중일 때만, 기지 121 문 2001 = 퀘스트 108 진행 중이면 1001(아니면 119) · 1001 출구 1127 → 121</summary>
    [DbFact]
    public async Task Quest_maps_1008_and_1001_open_with_their_quest()
    {
        var j = await _f.JoinAsync();
        await using var c = j.Client;
        await World.InvokeAsync(() => { World.DebugAddActiveQuest(j.CharId, 82); World.DebugMovePlayer(j.CharId, -20.8f, -20.0f); return 0; });
        await c.SendAsync(new C2S_UseExit { Code = 2001 });
        await c.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 1008);
        await c.SendAsync(new C2S_MapReady { MapId = 1008 });

        var j2 =await _f.JoinAsync();   // 다른 캐릭터로 기지 문 확인 (1008 은 출구가 없어 테스트 안에서 못 나옴)
        await using var c2 = j2.Client;
        await World.InvokeAsync(() => { World.DebugMovePlayer(j2.CharId, -53.5f, -13.5f); return 0; });
        await c2.SendAsync(new C2S_UseExit { Code = 2121 });
        await c2.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 121);
        await c2.SendAsync(new C2S_MapReady { MapId = 121 });
        await World.InvokeAsync(() => { World.DebugAddActiveQuest(j2.CharId, 108); World.DebugMovePlayer(j2.CharId, -6.45f, -17.25f); return 0; });
        await c2.SendAsync(new C2S_UseExit { Code = 2001 });
        await c2.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 1001);
        await c2.SendAsync(new C2S_MapReady { MapId = 1001 });
        await World.InvokeAsync(() => { World.DebugMovePlayer(j2.CharId, -14.0f, 0.0f); return 0; });
        await c2.SendAsync(new C2S_UseExit { Code = 1127 });
        var back = await c2.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 121);
        Assert.Equal(-6.45f, back.Self.X, 0.01f);   // 기지 코어칩 저장고 문 가운데 (route alt)
        Assert.Equal(-17.25f, back.Self.Z, 0.01f);
    }

    /// <summary>
    /// 루나의 방 122 (MAPUI 2026-11-28 — 퀘스트 800 수락 NPC 루나): 쇼핑타운 → 기지 121 → 문 2122 → 122 의 기지 출구(1121) 가운데,
    /// 다시 나가면 기지 루나의 방 문 앞
    /// </summary>
    [DbFact]   // 픽스처 서버 · DB 필요
    public async Task Luna_room_122_is_reached_from_base_door_and_back()
    {
        var j = await _f.JoinAsync();
        await using var c = j.Client;
        await World.InvokeAsync(() => { World.DebugMovePlayer(j.CharId, -53.5f, -13.5f); return 0; });   // 쇼핑타운 기지 문 2121
        await c.SendAsync(new C2S_UseExit { Code = 2121 });
        await c.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 121);
        await c.SendAsync(new C2S_MapReady { MapId = 121 });

        await World.InvokeAsync(() => { World.DebugMovePlayer(j.CharId, -85.75f, -17.25f); return 0; });   // 기지 루나의 방 문 2122
        await c.SendAsync(new C2S_UseExit { Code = 2122 });
        var room = await c.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 122);
        Assert.Equal((0f, -1f), (room.Self.X, room.Self.Z));   // 122 의 기지로 나가는 출구(1121) 가운데
        await c.SendAsync(new C2S_MapReady { MapId = 122 });

        await c.SendAsync(new C2S_UseExit { Code = 1121 });
        var back = await c.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 121);
        Assert.Equal((-85.75f, -17.25f), (back.Self.X, back.Self.Z));
    }

    /// <summary>
    /// 조립된 맵(maps.csv)의 NPC · 미션 NPC · 몬스터 배치가 모두 걷는 칸 안이거나 말 걸기 거리(NPC talk_range) 안 (MAPUI 2026-11-28).
    /// 미궁 방은 원작 배치표(중국판)와 맞는 중국판 xml (data/maps/xml_source.csv) — 한국판 xml 이면 10011016 이 46m 밖 · 몬스터 77곳이 칸 밖이었음
    /// </summary>
    [Fact]
    public void Assembled_map_npcs_and_spawns_stand_on_walkable_rects()
    {
        var data = _f.Host.Services.GetRequiredService<GhostX.Shared.Data.GameData>();
        var walk = _f.Host.Services.GetRequiredService<IReadOnlyDictionary<int, GhostX.Shared.Data.WalkArea>>();
        static float Dist(GhostX.Shared.Data.WalkArea a, float x, float z) => a.Rects.Min(r =>
            MathF.Sqrt(MathF.Pow(MathF.Max(0, MathF.Max(r.X0 - x, x - r.X1)), 2) + MathF.Pow(MathF.Max(0, MathF.Max(r.Z0 - z, z - r.Z1)), 2)));
        var bad = new List<string>();
        foreach (var n in data.Npcs.Values.Concat(data.MissionNpcs.Values))
            if (data.Maps.ContainsKey(n.MapId) && walk.TryGetValue(n.MapId, out var a) && Dist(a, n.X, n.Z) > n.TalkRange)
                bad.Add($"NPC {n.Id} {n.Name} 맵 {n.MapId} ({n.X}, {n.Z}) 칸 밖 {Dist(a, n.X, n.Z):0.0}m");
        foreach (var s in data.Spawns)
            if (walk.TryGetValue(s.MapId, out var a) && Dist(a, s.X, s.Z) > 0.01f)
                bad.Add($"배치 {s.Id} 맵 {s.MapId} ({s.X}, {s.Z}) 칸 밖 {Dist(a, s.X, s.Z):0.0}m");
        Assert.Empty(bad);
        Assert.Equal(106, data.Spawns.Count(s => s.MapId == 10010002));   // 원작 list_mapmoblist 10010002 전부
        Assert.Contains(data.MissionNpcs.Values, n => n.Id == 10011016 && n.MapId == 10010003);
    }

    /// <summary>출구 목적지 = 원작 표지 route tomap (원작 우선, MAPUI). route 가 없으면 코드로 미룬 값</summary>
    [DbFact]   // 뒤쪽 확인이 픽스처 서버(_f.Host)의 실제 맵을 씀
    public void Exit_destination_prefers_original_route_tomap()
    {
        const string json = """
        {"mapId":103,"rects":[{"x0":0,"x1":2,"z0":0,"z1":2,"code":0},{"x0":2,"x1":3,"z0":0,"z1":2,"code":1102},{"x0":-1,"x1":0,"z0":0,"z1":2,"code":1104}],
         "exits":[{"code":1102,"route":{"event":102,"toMap":101,"flag":1,"name":"x","pos":[0,0,0]}},{"code":1104}],"keepouts":[]}
        """;
        var a = GhostX.Server.Core.GxData.ParseWalk(json);
        Assert.Equal(101, a.DestinationOf(1102));   // 코드 끝자리(102)가 아니라 route tomap
        Assert.Equal(104, a.DestinationOf(1104));   // route 없음 → 코드
        // 실제 맵: 쇼핑타운 창고 출구 2001 → route tomap 1008 (코드로는 1)
        var town = _f.Host.Services.GetRequiredService<IReadOnlyDictionary<int, GhostX.Shared.Data.WalkArea>>()[120];
        Assert.Equal(1008, town.DestinationOf(2001));
        Assert.Equal(0, town.DestinationOf(4000));
    }

    /// <summary>시티맵(0x5ed 대응 C2S_CityMapMove) · 월드맵(0x5f1 대응 C2S_WorldMapMove): 출구 자리 · 조립 안 된 맵 거절, 같은 맵·같은 지역은 무시</summary>
    [DbFact]
    public async Task City_and_world_map_refuse_unassembled_destinations_and_far_players()
    {
        var j = await _f.JoinAsync();   // 시티맵 출구(4000) 가운데에서 시작
        await using var c = j.Client;
        long gold = j.Auth.Character.Gold;

        // 서울 시티맵 필드 10곳은 FIN-B 11-29 101 강남역까지 전부 조립됨 → 조립 안 된 · 필드 아닌 맵 102(원작 미사용)로 거절 확인
        await c.SendAsync(new C2S_CityMapMove { MapId = 102 });
        await c.ReceiveUntilAsync<S2C_SystemNotice>(n => n.Text == "아직 갈 수 없는 곳입니다.");
        await c.SendAsync(new C2S_CityMapMove { MapId = 210 });   // 다른 지역(티벳) 필드는 서울 시티맵에 없음
        await c.ReceiveUntilAsync<S2C_SystemNotice>(n => n.Text == "아직 갈 수 없는 곳입니다.");
        // 빼마(지역 2 · 도착 맵 210)는 2026-11-29 C4 가 빼마사원 마을을 조립해 열림, 요괴왕의 섬(지역 3 · 700)은 C6 이 열음 → 월드맵 거절은 여기서 확인하지 않음

        // 시티맵 출구에서 멀면 거절
        await World.InvokeAsync(() => { World.DebugMovePlayer(j.CharId, GameServerFixture.SpawnX, GameServerFixture.SpawnZ); return 0; });
        await c.SendAsync(new C2S_CityMapMove { MapId = 131 });
        await c.ReceiveUntilAsync<S2C_SystemNotice>(n => n.Text.Contains("멀리"));

        // 돈은 그대로 (거절된 항공 이동은 요금을 받지 않음)
        var p = await World.InvokeAsync(() => World.DebugGold(j.CharId));
        Assert.Equal(gold, p);
    }
}
