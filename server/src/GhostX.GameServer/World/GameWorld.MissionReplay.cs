using GhostX.Shared.Data;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// 이슈 #2 (2026-12-02): 클리어한 미션 다시 돌기. 사용자 제안 — 처음부터(시작 맵 · 첫 퀘스트 흐름) 시작하되 그 미션의 모든 방을 다닐 수 있고 최종장(끊긴 구역 60110 등)에도 갈 수 있게.
///  - 미션 입장 방 도착 때 이어 하기 이동(#31 ArrivalTarget)은 클리어한 미션이면 안 함 (Shared MissionFlowRules.ArrivalTarget).
///  - 다시 돌 때는 줄기 퀘스트를 다시 받지 못해 퀘스트 흐름 이동(GameWorld.MissionFlow)이 안 일어남 → 원작 첫 진행의 같은 이동을
///    「그 단계가 일어나던 일」(목표 몬스터 처치 · 방 도착)로 잇는다 (Shared MissionFlowRules.ReplayRoute — 데이터 기반, 미션별 하드코딩 없음).
///    원작 서버 규칙 없음(**추정 · 사용자 제안**, C2 문서 §2-4). 옮기는 방식 · 대기 3초 · 같은 방 사람 함께 = 퀘스트 흐름 이동과 같음.
///  - 그 방 사람이 모두 이 미션을 클리어한 경우만 (아직 안 깬 파티원이 있으면 그 사람 퀘스트 흐름 이동이 이끎).
/// </summary>
public sealed partial class GameWorld
{
    sealed class MissionReplayState
    {
        /// <summary>이 진행에서 쓴 다시 돌기 이동 (ReplayRoute 번호)</summary>
        public readonly HashSet<int> Used = new();
        /// <summary>(방, 몬스터 id) → 이 진행에서 잡은 수</summary>
        public readonly Dictionary<(int Map, int Monster), int> Kills = new();
        /// <summary>옮기기 예약된 방 (겹쳐 예약하지 않게)</summary>
        public readonly HashSet<int> Pending = new();
    }

    /// <summary>미션 진행 Id → 다시 돌기 상태 (진행이 끝나면 OnMissionRoomDestroyed 가 지움)</summary>
    readonly Dictionary<long, MissionReplayState> _missionReplay = new();
    /// <summary>미션 → (콘텐츠 단계, 다시 돌기 이동 목록) — 단계가 바뀌면 다시 만듦</summary>
    readonly Dictionary<int, (int Phase, List<MissionFlowRules.ReplayMove> Route)> _replayRoutes = new();

    List<MissionFlowRules.ReplayMove> ReplayRouteOf(MissionDef m)
    {
        int phase = Settings.ContentPhase;
        if (_replayRoutes.TryGetValue(m.Id, out var c) && c.Phase == phase) return c.Route;
        var route = MissionFlowRules.ReplayRoute(_data, m, phase);
        _replayRoutes[m.Id] = (phase, route);
        return route;
    }

    MissionReplayState ReplayStateOf(MissionRun run) =>
        _missionReplay.TryGetValue(run.Id, out var s) ? s : _missionReplay[run.Id] = new MissionReplayState();

    /// <summary>MissionOnKill 이 부름: 이 진행 · 이 방 처치 수를 세고, 처치 계기 다시 돌기 이동을 채웠으면 3초 뒤 옮김</summary>
    void MissionReplayOnKill(MissionRun run, Monster m)
    {
        var st = ReplayStateOf(run);
        var key = (m.Room.MapId, m.Def.Id);
        st.Kills[key] = st.Kills.TryGetValue(key, out var n) ? n + 1 : 1;
        MissionReplayCheck(run, m.Room, arrival: false);
    }

    /// <summary>
    /// 다시 돌기 이동 판정. arrival = 방 도착 3초 뒤(MissionFlowOnArrive) — 도착 계기 이동 · 이미 처치 계기를 채운 방(막다른 방에 다시 들어옴)은 바로 옮김,
    /// 처치 때는 3초 뒤 옮김 (퀘스트 흐름 이동과 같은 대기)
    /// </summary>
    void MissionReplayCheck(MissionRun run, Room room, bool arrival)
    {
        if (run.Over || room.Players.Count == 0) return;
        if (!room.Players.All(x => x.Quests.Loaded && MissionFlowRules.Cleared(run.Def, x.Quests))) return;
        var route = ReplayRouteOf(run.Def);
        var st = ReplayStateOf(run);
        int i = MissionFlowRules.ReplayPick(route, room.MapId, st.Used);
        if (i < 0 || st.Pending.Contains(room.MapId)) return;
        var mv = route[i];
        if (mv.Kills.Count == 0 && !arrival) return;   // 도착 계기는 도착 때만
        if (!MissionFlowRules.ReplayKillsDone(mv, id => st.Kills.TryGetValue((room.MapId, id), out var k) ? k : 0)) return;
        if (mv.Once && !mv.Visit.All(run.Rooms.ContainsKey)) return;   // 지나가는 방: 그 구역을 다 들른 뒤
        if (!_data.MissionMapAssembled(mv.To))
        {
            _log.LogError("미션 {Mission} 다시 돌기 이동: 맵 {Map} 다음 방 {To} 이 아직 조립되지 않아 남음 (원작 퀘스트 {Quest} {Stage})",
                run.Def.Id, room.MapId, mv.To, mv.Quest, StageName(mv.Stage));
            return;
        }
        _log.LogInformation("미션 {Mission} 진행 {Run} 다시 돌기(클리어한 미션): 맵 {Map} 에서 {To} 으로 이동 — 원작 퀘스트 {Quest} {Stage} 때 이동, 계기 {Why}",
            run.Def.Id, run.Id, room.MapId, mv.To, mv.Quest, StageName(mv.Stage), mv.Kills.Count > 0 ? "목표 몬스터 처치" : "도착");
        st.Pending.Add(room.MapId);
        void Go()
        {
            st.Pending.Remove(room.MapId);
            if (run.Over || !run.Rooms.TryGetValue(room.MapId, out var still) || still != room) return;
            st.Used.Add(i);
            foreach (var who in room.Players.ToList())
            {
                if (who.Dead || !who.Ready || who.Room != room || who.MissionLeaving) continue;   // 쓰러진 사람은 남음 (부활 뒤 출구 · 나가기)
                MoveInMission(who, run, mv.To);
            }
        }
        if (arrival) Go();
        else Schedule(MissionFlowDelay, Go);
    }
}
