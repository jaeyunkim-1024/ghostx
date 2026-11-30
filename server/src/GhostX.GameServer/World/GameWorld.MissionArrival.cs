using GhostX.Shared.Data;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// 미션 방 입장 위치 검사 (피드백 22, 2026-11-30 — 미션 5 보스 방 1002 에 들어가면 루나 · 험비가 없는 뒤 칸 구석 (−100, −7)에 갇힘).
/// 서버 시작 때 미션 방(mission_maps.csv · 조립된 dungeon 맵)마다 maps.csv 입장 위치가 그 방 몬스터 · 미션 NPC · 출구와 걸어서 이어지는지 보고,
/// 안 이어지면 Shared MissionArrivalRules 로 고친 자리를 이 서버의 맵 정의에 넣고 Error 로그 (maps.csv spawn 을 그 값으로 고치면 Error 사라짐).
/// 입장 위치를 쓰는 곳(미션 [시작] · 방 이동 MoveInMission 에서 돌아가는 출구가 없을 때 · 퀘스트 흐름 이동 · 끊김 복귀)이 모두 MapDef.SpawnX/Z 를 읽으므로 한 곳에서 고침.
/// 클라는 입장 자리를 서버에서 받음(maps.csv spawn 을 미션 방에 안 씀) → 서버만 배포해도 됨. 근거 · 규칙: Shared Rules/MissionArrivalRules.cs
/// </summary>
public sealed partial class GameWorld
{
    void FixMissionArrivals()
    {
        int bad = 0;
        foreach (var m in _data.Missions.Values)
            foreach (var mm in m.Maps)
            {
                if (!_data.MissionMapAssembled(mm.MapId) || !_walk.TryGetValue(mm.MapId, out var area)) continue;
                var map = _data.Maps[mm.MapId];
                var content = new List<MissionArrivalRules.Point>();
                foreach (var s in _data.Spawns.Where(s => s.MapId == map.Id))
                    content.Add(new MissionArrivalRules.Point(s.X, s.Z, _data.Monsters.TryGetValue(s.MonsterId, out var md) && md.Boss));
                foreach (var n in _data.MissionNpcs.Values.Where(n => n.MapId == map.Id))
                    content.Add(new MissionArrivalRules.Point(n.X, n.Z, false));
                foreach (var r in area.Rects.Where(r => r.Code != 0))
                    content.Add(new MissionArrivalRules.Point((r.X0 + r.X1) * 0.5f, (r.Z0 + r.Z1) * 0.5f, false));
                if (!MissionArrivalRules.NeedsFix(area, map.SpawnX, map.SpawnZ, content, out var fx, out var fz)) continue;
                bad++;
                _log.LogError("미션 {Mission} 방 {Map} {Name}: 입장 위치 ({X:0.##}, {Z:0.##}) 가 그 방 몬스터 · NPC · 출구와 이어지지 않은 걷는 칸(원작 칸 끊김)이라 갇힘 → 보스 쪽 칸의 보스에서 가장 먼 자리 ({FX:0.##}, {FZ:0.##}) 로 고쳐 씀 (피드백 22 — data/maps.csv spawn 을 이 값으로 고칠 것)",
                    m.Id, map.Id, map.Name, map.SpawnX, map.SpawnZ, fx, fz);
                map.SpawnX = fx;
                map.SpawnZ = fz;
            }
        if (bad == 0) _log.LogInformation("미션 방 입장 위치 검사: 갇히는 방 없음");
    }
}
