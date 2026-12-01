using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// 퀘스트 맵 출입 (FIN-A 2026-11-29, 1차 마무리) — 마을 · 필드에서 퀘스트 목표 몬스터가 원작 배치로 서 있는 "퀘스트 맵" 두 경우:
/// ① 같은 출구에 원작 route 가 목적지를 둘 가리킴(한국판 121 기지 event 1 → 119 코어칩 저장고 · 1001 코어칩 저장고) → 진행 중(달성 전) 퀘스트의
///    처치 · 드롭 목표가 서 있는 판으로 보냄(퀘스트 108 「그건 내 거라니까」 캐체트 14 ×50 = 1001 에만 원작 배치), 아니면 첫 route(119).
/// ② 출구가 하나도 없는 공유 맵(1008 창고 = 1006 미션 1 창고와 같은 방) → 들어가는 건 그 맵 목표 퀘스트가 진행 중일 때만(아니면 C2 규칙대로 막음),
///    그 맵을 필요로 하는 퀘스트가 더 없게 되면(달성 · 완료) 3초 뒤 그 맵으로 오는 출구가 있는 맵(120)으로 돌려보냄. 접속할 때 그 맵이면 그 맵으로 오는 맵 입장 위치로.
/// 원작 서버 규칙 자료 없음(클라 자료에 route 두 줄 · 출구 없는 방만 있음) → **추정**, 데이터 기반(맵 · 퀘스트 하드코딩 없음).
/// </summary>
public sealed partial class GameWorld
{
    /// <summary>출구 없는 퀘스트 맵에서 목표 달성 뒤 돌려보내기까지. **원작 숫자 없음 — C2 퀘스트 흐름 이동과 같은 3초(추정)**</summary>
    static readonly TimeSpan QuestRouteBackDelay = TimeSpan.FromSeconds(3);

    /// <summary>
    /// 진행 중(달성 전) 퀘스트 중 이 맵이 목표 맵인 것이 있는지: 처치 · 드롭(1 · 2 · 11) 목표 몬스터가 이 맵 spawns 에 있음 / 지정 맵(6) = 이 맵 /
    /// 조사(4) 지점이 이 맵 (피드백 #27 — 판정은 Shared RouteGateRules.QuestTargetsMap, 클라 닫힌 문 판정과 공용)
    /// </summary>
    bool QuestNeedsMap(Player p, int mapId)
    {
        foreach (var e in p.Quests.Active.Values)
            if (e.State == QuestState.Progress && _data.Quests.TryGetValue(e.QuestId, out var q) && RouteGateRules.QuestTargetsMap(_data, q, mapId)) return true;
        return false;
    }

    /// <summary>진행 중(달성 전) 퀘스트 번호들 — 원작 닫힌 문 여는 판정(RouteGateRules.Open)에 넘김</summary>
    IEnumerable<int> ProgressQuests(Player p)
    {
        foreach (var e in p.Quests.Active.Values)
            if (e.State == QuestState.Progress) yield return e.QuestId;
    }

    /// <summary>달성(보고 전, State Ready) 퀘스트 번호들 — 닫힌 문 ③ 보고 NPC 자리 판정 (12-01 비밀사당)</summary>
    IEnumerable<int> ReadyQuests(Player p)
    {
        foreach (var e in p.Quests.Active.Values)
            if (e.State == QuestState.Ready) yield return e.QuestId;
    }

    /// <summary>출구가 실제로 보낼 맵: route alt 가 있으면 진행 중 퀘스트 목표가 있는 조립된 판, 없으면 원작 첫 route (WalkArea.Destination)</summary>
    int QuestRouteDestination(Player p, WalkArea.Rect exit)
    {
        int to = WalkArea.Destination(exit);
        foreach (var alt in exit.RouteAlt)
        {
            if (!_rooms.ContainsKey(alt) || !QuestNeedsMap(p, alt)) continue;
            _log.LogInformation("퀘스트 맵 출입: {Name} (캐릭터 {Char}) 맵 {Map} 출구 {Code} → 진행 중 퀘스트 목표가 있는 {Alt} (원작 route 첫 목적지 {To} 대신)",
                p.Name, p.CharId, p.Room.MapId, exit.Code, alt, to);
            return alt;
        }
        return to;
    }

    /// <summary>출구가 하나도 없는 마을 · 필드 (C2 SharedMapTraps 와 같은 판정, 로그 없음)</summary>
    bool IsExitlessSharedMap(int mapId) => _walk.TryGetValue(mapId, out var a) && !QuestMapExitRules.HasOriginalExit(a);   // 원작 출구만 — QA 52 돌아가는 출구(GameWorld.QuestExit)는 빼고 봄

    /// <summary>출구 없는 맵이지만 그 맵이 목표인 퀘스트가 진행 중이면 들어가도 됨 (나올 때는 QuestRouteAfterQuest)</summary>
    bool QuestOpensExitlessMap(Player p, int mapId) => IsExitlessSharedMap(mapId) && QuestNeedsMap(p, mapId);

    /// <summary>그 맵으로 오는 출구가 있는 마을 · 필드 (원작 route 출발 맵 — 1008 ← 120). 여러 개면 번호 작은 것</summary>
    Room? QuestRouteReturnRoom(int mapId) =>
        _rooms.Values.Where(r => !r.IsInstance && IsSharedMap(r.Map.Kind) && r.MapId != mapId && _walk.TryGetValue(r.MapId, out var w)
                                 && w.Rects.Any(x => x.Code != 0 && x.Code < 4000 && (WalkArea.Destination(x) == mapId || x.RouteAlt.Contains(mapId))))
                     .OrderBy(r => r.MapId).FirstOrDefault();

    /// <summary>접속: 저장 맵이 출구 없는 공유 맵이면(퀘스트 기록은 아직 안 읽음) 그 맵으로 오는 맵으로 — 갇힘 방지</summary>
    Room QuestRouteJoinRoom(Room room)
    {
        if (room.IsInstance || !IsSharedMap(room.Map.Kind) || !IsExitlessSharedMap(room.MapId)) return room;
        var back = QuestRouteReturnRoom(room.MapId) ?? DefaultTown();
        _log.LogInformation("퀘스트 맵 출입: 출구 없는 맵 {Map} 에서 접속 → 그 맵으로 오는 맵 {Back} 입장 위치로", room.MapId, back.MapId);
        return back;
    }

    /// <summary>퀘스트 수락 · 달성 · 완료 뒤 (GameWorld.MissionFlow.MissionFlowAfterQuest 첫 줄에서): 출구 없는 공유 맵 안이고 그 맵을 필요로 하는 퀘스트가 더 없으면 잠시 뒤 돌려보냄</summary>
    void QuestRouteAfterQuest(Player p, QuestDef q, MissionFlowStage stage)
    {
        var room = p.Room;
        if (room == null || room.IsInstance || !IsSharedMap(room.Map.Kind) || !IsExitlessSharedMap(room.MapId) || QuestNeedsMap(p, room.MapId)) return;
        var back = QuestRouteReturnRoom(room.MapId);
        if (back == null)
        {
            _log.LogError("퀘스트 맵 출입: 출구 없는 맵 {Map} 으로 오는 출구가 있는 마을 · 필드가 조립되지 않아 {Name} 을 돌려보내지 못함", room.MapId, p.Name);
            return;
        }
        _log.LogInformation("퀘스트 맵 출입: {Name} 퀘스트 {Quest} {Title} {Stage} — 출구 없는 맵 {Map} 에서 {Sec}초 뒤 {Back} 으로",
            p.Name, q.Id, q.Title, StageName(stage), room.MapId, QuestRouteBackDelay.TotalSeconds, back.MapId);
        void Go()
        {
            if (p.Room != room || !_players.ContainsKey(p.CharId)) return;
            if (p.Dead || !p.Ready) { Schedule(QuestRouteBackDelay, Go); return; }   // 쓰러졌다 그 자리 부활하면 그 뒤에 (후송이면 이미 나감)
            var (x, z, dir) = ArrivalBackTo(back, room.MapId);
            MovePlayerTo(p, back, x, z, dir);
        }
        Schedule(QuestRouteBackDelay, Go);
    }

    /// <summary>테스트용: 진행 중 퀘스트 한 줄을 메모리에만 넣음 (DB 안 씀)</summary>
    internal void DebugAddActiveQuest(long charId, int quest) =>
        _players[charId].Quests.Active[quest] = new QuestEntry { QuestId = quest, State = QuestState.Progress };
}
