using GhostX.Shared.Data;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// 필드 맵 (maps.csv kind = field, C7 2026-11-29). 근거 01.Rebuild/03.원작_동작_분석/C7-필드맵_섬_기타맵.md §1
/// - 원작 지역 필드(빼마 거리 · 남겔고성 · 히말라야 · 마천루 …) = 미션 밖 맵인데 중국판 list_mapmoblist 에 몬스터 배치가 있고
///   다시 나오는 시간이 20~45초(mobregentime 20000 등) — 미션 방(보스 100000000 = 안 나옴)과 달리 계속 다시 나옴 (확인)
/// - 들어가는 길 = 마을 출구 D 로 바로 이동(04 문서) · 시티맵 필드 단추(23 문서) — 미션처럼 시작 창 · 파티 인스턴스를 만들지 않음 (확인)
///   → 마을처럼 서버에 상시 있는 공유 룸 하나, 들어온 사람 모두 같은 몬스터를 봄 (추정: 원작 서버 자료 없음, 출입 방식 · 리스폰으로 판단)
/// - 전투 · 드롭(자동 줍기) · 경험치 · BP · 퀘스트 처치 · 사망(부활 아이템 / 후송 = 마을) 은 던전과 같은 코드 그대로
/// </summary>
public sealed partial class GameWorld
{
    /// <summary>마을 · 필드 = 서버 상시 공유 룸 (_rooms). 던전 = 파티 인스턴스</summary>
    static bool IsSharedMap(MapKind k) => k == MapKind.Town || k == MapKind.Field;

    /// <summary>생성자에서: 필드 맵 상시 룸 + spawns.csv 몬스터 배치 (마을 룸은 생성자가 이미 만듦)</summary>
    void InitFieldRooms()
    {
        foreach (var m in _data.Maps.Values.Where(m => m.Kind == MapKind.Field))
        {
            var room = new Room(m);
            _rooms[m.Id] = room;
            SpawnMonsters(room, 1);
        }
    }

    /// <summary>틱마다: 필드 룸 몬스터 AI · 리스폰 · 드롭 만료 · 자동 줍기 (던전 인스턴스와 같은 함수)</summary>
    void UpdateFieldRooms(DateTime now)
    {
        foreach (var r in _rooms.Values)
        {
            if (r.Map.Kind != MapKind.Field) continue;
            if (_tick % 5 == 0) UpdateDrops(r, now);
            UpdateAutoPickup(r, now);
            UpdateMonsters(r, now);
        }
    }

    /// <summary>시작 로그용: 필드 룸 수 · 몬스터 수</summary>
    void LogFieldRooms()
    {
        var fields = _rooms.Values.Where(r => r.Map.Kind == MapKind.Field).ToList();
        if (fields.Count > 0)
            _log.LogInformation("필드 맵 {Count}개 · 몬스터 {Mobs}마리 상시 배치", fields.Count, fields.Sum(r => r.Monsters.Count));
    }

    /// <summary>테스트용: 필드(상시) 룸의 살아 있는 몬스터 수</summary>
    internal int DebugFieldAlive(int mapId) => _rooms.TryGetValue(mapId, out var r) ? r.Monsters.Count(m => m.Alive) : -1;
}
