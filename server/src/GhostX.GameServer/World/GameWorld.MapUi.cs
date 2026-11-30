using GhostX.Shared.Data;
using GhostX.Shared.Net;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// 시티맵(zone_seoul · zone_tibet) · 월드맵(worldzone) 이동 (MAPUI 2026-11-28, 하위 작업자 G).
/// 근거 01.Rebuild/03.원작_동작_분석/23-원작_UI_창.md §3-2·3-3 (원작 패킷 0x5ed 맵 이동 · 0x5f1 항공 이동)
/// - 원작 서버 판정은 클라에 없음 → 리메이크 규칙: 마을에 있고 · 시티맵 출구(코드 4000+) 가까이 · 지금 지역 시티맵에 있는 필드 맵 · 조립된 마을 맵(maps.csv)일 때만
/// - 아직 조립 안 된 맵은 「아직 갈 수 없는 곳입니다.」 (04 문서 기존 문구). 몰래 다른 맵으로 보내지 않음
/// </summary>
public sealed partial class GameWorld
{
    /// <summary>시티맵·월드맵을 연 자리 판정 여유 (m) — 출구 D 와 같음</summary>
    const float CityExitSlack = 1.5f;

    void MapUiNotice(Player p, string text, uint color = 0) => p.Session.Send(new S2C_SystemNotice { Text = text, Color = color });

    /// <summary>마을이고 시티맵 출구(4000+) 가까이인지 (원작: 시티맵은 출구 route tomap 0 "시티맵" 에서 열림 — exe 0x491490)</summary>
    bool AtCityExit(Player p)
    {
        if (p.Dead || !p.Ready || p.Room.IsInstance || !IsSharedMap(p.Room.Map.Kind)) return false;   // 마을 · 필드의 시티맵 출구 (C7)
        if (!_walk.TryGetValue(p.Room.MapId, out var area)) return false;
        var exit = area.ExitNear(p.X, p.Z, CityExitSlack);
        return exit != null && exit.Code >= 4000;
    }

    /// <summary>시티맵 필드 단추 (원작 0x5ed int 맵 id). 같은 맵이면 원작도 창만 닫음 → 클라가 보내지 않음, 와도 무시</summary>
    void OnCityMapMove(Player p, int mapId)
    {
        if (!AtCityExit(p)) { MapUiNotice(p, "시티맵 출구에서 너무 멀리 있습니다."); return; }
        if (mapId == p.Room.MapId) return;
        int zone = CityZones.ZoneOf(p.Room.MapId);
        if (!CityZones.IsFieldOf(zone, mapId) || !_rooms.TryGetValue(mapId, out var target) || !IsSharedMap(target.Map.Kind))
        {
            _log.LogInformation("시티맵 이동 거절: {Name} (캐릭터 {Char}) 맵 {From} → {To} (조립 안 된 맵이거나 이 지역 필드가 아님)", p.Name, p.CharId, p.Room.MapId, mapId);
            MapUiNotice(p, "아직 갈 수 없는 곳입니다.");
            return;
        }
        // 피드백 12 (2026-11-30): 지역 대표 레벨 − 5 이상만 (클라 시티맵도 같은 규칙으로 단추를 숨김 — CityZones.RegionOpen)
        var field = CityZones.FieldOfMap(mapId);
        if (field != null && !CityZones.RegionOpen(_data, field, p.Level))
        {
            _log.LogInformation("시티맵 이동 거절(레벨 부족): {Name} (캐릭터 {Char}) Lv{Lv} → {To} {Field} (대표 레벨 {Req} − {Margin})",
                p.Name, p.CharId, p.Level, mapId, field.Name, CityZones.RegionLevel(_data, field), CityZones.RegionOpenMargin);
            MapUiNotice(p, "아직 갈 수 없는 곳입니다.");
            return;
        }
        var (x, z, dir) = ArrivalAtCityExit(target);
        _log.LogInformation("시티맵 이동: {Name} (캐릭터 {Char}) 맵 {From} → {To}", p.Name, p.CharId, p.Room.MapId, mapId);
        MovePlayerTo(p, target, x, z, dir);
    }

    /// <summary>월드맵 지역 단추 (원작 0x5f1 int 지역). 항공 요금 5000원 (s_00806), 모자라면 원작 문구 s_01825</summary>
    void OnWorldMapMove(Player p, byte region)
    {
        if (!AtCityExit(p)) { MapUiNotice(p, "시티맵 출구에서 너무 멀리 있습니다."); return; }
        if (region < CityZones.WorldSeoul || region > CityZones.WorldIsland) return;
        if (region == CityZones.WorldOf(p.Room.MapId)) return;   // 지금 지역 = 원작도 확인 창을 띄우지 않음
        int to = CityZones.WorldArrival(region);
        if (!_rooms.TryGetValue(to, out var target) || !IsSharedMap(target.Map.Kind))
        {
            _log.LogInformation("월드맵 이동 거절: {Name} (캐릭터 {Char}) 지역 {Region} 도착 맵 {To} 조립 안 됨", p.Name, p.CharId, region, to);
            MapUiNotice(p, "아직 갈 수 없는 곳입니다.");
            return;
        }
        if (p.Gold < CityZones.FlightFare) { MapUiNotice(p, "항공 요금이 부족합니다.", 0xffff0000); return; }
        p.Gold -= CityZones.FlightFare;
        p.Session.Send(new S2C_GoldDelta { Delta = -CityZones.FlightFare, Gold = p.Gold });
        var (x, z, dir) = ArrivalAtCityExit(target);
        _log.LogInformation("월드맵 이동: {Name} (캐릭터 {Char}) 맵 {From} → 지역 {Region} 맵 {To} · 항공 요금 {Fare}원", p.Name, p.CharId, p.Room.MapId, region, to, CityZones.FlightFare);
        MovePlayerTo(p, target, x, z, dir);   // 돈도 이 저장(SaveCharacter)에 함께 들어감
    }

    /// <summary>테스트용: 지금 소지금</summary>
    internal long DebugGold(long charId) => _players[charId].Gold;

    /// <summary>테스트용: 내 룸의 몬스터 수 (미궁 방 원작 배치 확인)</summary>
    internal int DebugMonsterCount(long charId) => _players[charId].Room.Monsters.Count;

    /// <summary>도착 맵에서 fromMap 으로 돌아가는 출구 가운데 (원작 영상 krgsaUzze2w: 방금 온 맵으로 돌아가는 출구 앞에 섬). 없으면 입장 위치</summary>
    (float X, float Z, short Dir) ArrivalBackTo(Room target, int fromMap)
    {
        float x = target.Map.SpawnX, z = target.Map.SpawnZ;
        if (_walk.TryGetValue(target.MapId, out var dest))
        {
            var back = dest.Rects.FirstOrDefault(r => r.Code != 0 && r.Code < 4000 && (WalkArea.Destination(r) == fromMap || r.RouteAlt.Contains(fromMap)));   // RouteAlt: 1001 → 121 문 (FIN-A)
            if (back != null) { x = (back.X0 + back.X1) * 0.5f; z = (back.Z0 + back.Z1) * 0.5f; }
        }
        return (x, z, (short)target.Map.Dir);
    }

    /// <summary>
    /// 시티맵·월드맵으로 도착한 자리 = 그 맵의 시티맵 출구(4000+) 가운데 (추정: 원작 서버 값. 영상 k7JwK2qLNXw 150~165초 던전에서 돌아오면 쇼핑타운 시티맵 출구 앞).
    /// 시티맵 출구가 없는 맵이면 입장 위치
    /// </summary>
    (float X, float Z, short Dir) ArrivalAtCityExit(Room target)
    {
        float x = target.Map.SpawnX, z = target.Map.SpawnZ;
        if (_walk.TryGetValue(target.MapId, out var dest))
        {
            var city = dest.Rects.FirstOrDefault(r => r.Code >= 4000);
            if (city != null) { x = (city.X0 + city.X1) * 0.5f; z = (city.Z0 + city.Z1) * 0.5f; }
        }
        return (x, z, (short)target.Map.Dir);
    }
}
