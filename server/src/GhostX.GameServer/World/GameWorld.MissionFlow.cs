using GhostX.Shared.Data;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// 미션 퀘스트 흐름 이동 (C2 2026-11-29, 메인 결정 1): 출구 없는 막다른 방(보스 방 1011 · 「미궁」 방 915 · 회관 내부 240240 …) · 출구로 닿지 않는 끊긴 방(60110 · 90145 …)을
/// 퀘스트 단계(수락 · 달성 · 완료)가 바뀔 때 서버가 옮겨 잇는다. 판정 = Shared MissionFlowRules (데이터 기반, 미션별 하드코딩 없음).
/// 원작 자료에 그 길이 없음 → 원작 서버가 맵 입장 패킷으로 옮긴 것으로 봄(**추정**). 근거 01.Rebuild/03.원작_동작_분석/C2-미션_출구_방이어가기.md §2
/// </summary>
public sealed partial class GameWorld
{
    /// <summary>퀘스트 단계가 바뀐 뒤 옮기기까지 (보스 처치 연출 · 드롭 자동 줍기를 볼 시간). **원작 숫자 없음 — 추정 3초**</summary>
    static readonly TimeSpan MissionFlowDelay = TimeSpan.FromSeconds(3);

    /// <summary>GameWorld.Quest.cs 가 수락 · 달성 · 완료 직후 부름. 미션 방 안이고 필요한 방이 지금 방에서 출구로 닿지 않으면 잠시 뒤 같은 방 사람과 함께 옮김</summary>
    void MissionFlowAfterQuest(Player p, QuestDef q, MissionFlowStage stage)
    {
        QuestRouteAfterQuest(p, q, stage);   // 출구 없는 퀘스트 맵(1008 창고) 목표 달성 뒤 돌려보내기 (GameWorld.QuestRoute.cs — FIN-A)
        var room = p.Room;
        if (room == null || MissionOf(room) is not { } run || run.Over) return;
        int to = MissionFlowRules.MoveTarget(_data, run.Def, room.MapId, q, stage);
        if (to == 0) return;
        if (!_data.MissionMapAssembled(to))
        {
            _log.LogError("미션 {Mission} 퀘스트 흐름 이동: 퀘스트 {Quest} {Title} ({Stage}) 다음 방 {To} 이 아직 조립되지 않아 맵 {Map} 에 남음",
                run.Def.Id, q.Id, q.Title, StageName(stage), to, room.MapId);
            return;
        }
        _log.LogInformation("미션 {Mission} 진행 {Run}: 퀘스트 {Quest} {Title} {Stage} — 맵 {Map} 에서 다음 방 {To} 으로 {Sec}초 뒤 이동 (출구로 닿지 않음)",
            run.Def.Id, run.Id, q.Id, q.Title, StageName(stage), room.MapId, to, MissionFlowDelay.TotalSeconds);
        Schedule(MissionFlowDelay, () =>
        {
            if (run.Over || !run.Rooms.TryGetValue(room.MapId, out var still) || still != room) return;
            foreach (var who in room.Players.ToList())
            {
                if (who.Dead || !who.Ready || who.Room != room) continue;   // 쓰러진 사람은 남음 (부활 뒤 출구 · 포기로)
                MoveInMission(who, run, to);
            }
        });
    }

    /// <summary>
    /// 피드백 #31 (2026-12-01): 미션 입장 방 도착(C2S_MapReady — [시작] · 포기 뒤 다시 시작 · 유예 지난 재접속) 뒤, 이 미션 줄기 퀘스트가 필요로 하는 방이
    /// 지금 방에서 출구로 하나도 닿지 않으면 잠시 뒤 그 사람만 옮김 (Shared MissionFlowRules.ArrivalTarget). 예: 미션 6 포기 → 다시 시작, 퀘스트 122(목표 1003 세에르 —
    /// 끊긴 방 60110 너머)를 들고 시작 맵 60133 → 60110 으로. 퀘스트 기록은 접속 직후 DB 에서 읽으므로 판정은 대기 시간 뒤에 함. 원작 서버 규칙 없음(**추정**, C2 문서 §2-3)
    /// </summary>
    void MissionFlowOnArrive(Player p)
    {
        var room = p.Room;
        if (room == null || MissionOf(room) is not { } run || run.Over) return;
        Schedule(MissionFlowDelay, () =>
        {
            if (run.Over || p.Room != room || p.Dead || !p.Ready || p.MissionLeaving || !p.Quests.Loaded) return;
            if (!run.Rooms.TryGetValue(room.MapId, out var still) || still != room) return;
            int to = MissionFlowRules.ArrivalTarget(_data, run.Def, room.MapId, p.Level, p.Quests, entryRoom: room.MapId == MissionEntryMap(run.Def));
            if (to == 0) { MissionReplayCheck(run, room, arrival: true, arriver: p); return; }   // 이슈 #2: 클리어한 미션 다시 돌기 도착 계기 (GameWorld.MissionReplay.cs)
            if (!_data.MissionMapAssembled(to))
            {
                _log.LogError("미션 {Mission} 도착 흐름 이동: {Name} 의 진행 중 퀘스트가 필요한 방 {To} 이 아직 조립되지 않아 맵 {Map} 에 남음", run.Def.Id, p.Name, to, room.MapId);
                return;
            }
            _log.LogInformation("미션 {Mission} 진행 {Run}: {Name} 맵 {Map} 도착 — 진행 중인 미션 퀘스트가 필요한 방이 출구로 닿지 않아 {To} 으로 이동 (다시 시작 · 이어 하기)",
                run.Def.Id, run.Id, p.Name, room.MapId, to);
            MoveInMission(p, run, to);
        });
    }

    readonly HashSet<int> _trapLogged = new();

    /// <summary>
    /// 미션 밖 막다른 맵: 마을 · 필드인데 원작 xml 에 출구 사각형이 하나도 없는 맵(예 240 회관 내부 — 237 · 241 의 route 없는 출구 1240 이 가리킴, 메라 1곳).
    /// 원작 자료에 나가는 길이 없고(같은 xml 의 미션 방 240240 은 퀘스트 흐름 이동으로 빠져나감) 공유 맵엔 미션 나가기도 없음 → 들어가면 갇히므로 그 맵으로 가는 출구는 막음
    /// (**추정** — 원작 서버 규칙 없음, C2-미션_출구_방이어가기.md §2-2). 처음 막을 때 Error 로그 한 번
    /// </summary>
    bool SharedMapTraps(int mapId)
    {
        if (!_walk.TryGetValue(mapId, out var a) || QuestMapExitRules.HasOriginalExit(a)) return false;   // 원작 출구만 (QA 52 들어온 자리 돌아가는 출구는 빼고 — 들어가는 조건은 예전 그대로)
        if (_trapLogged.Add(mapId))
            _log.LogError("맵 {Map}: 출구가 하나도 없는 마을 · 필드라 들어가면 나올 수 없음 → 그 맵으로 가는 출구를 막음 (원작 나가는 길 자료 없음)", mapId);
        return true;
    }

    static string StageName(MissionFlowStage s) => s switch
    {
        MissionFlowStage.Accepted => "수락",
        MissionFlowStage.Achieved => "달성",
        _ => "완료",
    };
}
