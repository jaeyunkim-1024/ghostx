using GhostX.Shared.Data;
using GhostX.Shared.Net;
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
///  - 이슈 #38 (사용자 확정 12-02, 이슈 추천안): 다음 방 조건을 화면 가운데 위 알림으로 안내 (Shared MissionReplayNotice — 문장 · 보내는 때).
///    들어왔을 때 조건이 남았으면 그 사람에게 「다음 방 '…' — 미글 3/15 처치」 · 「아직 안 들른 방: '…'」, 처치 묶음 하나 채움(묶음 여럿일 때만) · 다 채워 옮길 때 그 방 사람에게.
///    사냥마다 반복해서 보내지 않음 (사용자 규칙).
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
        /// <summary>이슈 #38: 「모든 방을 들렀습니다」 안내를 보낸 이동 (ReplayRoute 번호) — 한 번만</summary>
        public readonly HashSet<int> VisitNoticed = new();
        /// <summary>이슈 #38: 「처치 묶음 하나 채움」 안내를 보낸 (이동 번호, 묶음 번호) — 한 번만</summary>
        public readonly HashSet<(int Route, int Group)> GroupNoticed = new();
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
    void MissionReplayCheck(MissionRun run, Room room, bool arrival, Player? arriver = null)
    {
        if (run.Over || room.Players.Count == 0) return;
        if (!room.Players.All(x => x.Quests.Loaded && MissionFlowRules.Cleared(run.Def, x.Quests))) return;
        var route = ReplayRouteOf(run.Def);
        var st = ReplayStateOf(run);
        if (arrival && arriver != null) MissionReplayVisitDoneNotice(run, room, route, st, arriver);
        int i = MissionFlowRules.ReplayPick(route, room.MapId, st.Used);
        if (i < 0 || st.Pending.Contains(room.MapId)) return;
        var mv = route[i];
        if (mv.Kills.Count == 0 && !arrival) return;   // 도착 계기는 도착 때만
        int Killed(int id) => st.Kills.TryGetValue((room.MapId, id), out var k) ? k : 0;
        if (!MissionFlowRules.ReplayKillsDone(mv, Killed))
        {
            // 이슈 #38: 들어왔을 때 한 번 · 처치 묶음 하나를 채웠을 때(묶음이 여럿일 때만) — 사냥마다 보내지 않음
            if (arrival) { if (arriver != null) MissionReplayNotify(new[] { arriver }, MissionReplayKillsText(mv, Killed)); }
            else
            {
                bool groupDone = false;
                for (int g = 0; g < mv.Kills.Count; g++)
                    if (mv.Kills.Count > 1 && mv.Kills[g].Monsters.Sum(Killed) >= mv.Kills[g].Count && st.GroupNoticed.Add((i, g))) groupDone = true;
                if (groupDone) MissionReplayNotify(room.Players, MissionReplayKillsText(mv, Killed));
            }
            return;
        }
        if (mv.Once && !mv.Visit.All(run.Rooms.ContainsKey) && !MissionReplayVisitWaived(run, room, mv))   // 지나가는 방: 그 구역을 다 들른 뒤 (#49 면제 아니면)
        {
            if (arrival && arriver != null)   // 이슈 #38: 아직 안 들른 방 안내 (면제면 안 보냄 — 맞지 않는 안내)
                MissionReplayNotify(new[] { arriver }, MissionReplayNotice.Visit(MapNameOf(mv.To), mv.Visit.Where(v => !run.Rooms.ContainsKey(v)).Select(MapNameOf)));
            return;
        }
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
        else
        {
            MissionReplayNotify(room.Players, MissionReplayNotice.Moving(MapNameOf(mv.To)));   // 이슈 #38: 처치로 채움 → 3초 뒤 옮김 안내
            Schedule(MissionFlowDelay, Go);
        }
    }

    /// <summary>
    /// 이슈 #49 (2026-12-03, 이슈 추천안): 그 방 사람 중 누가 진행 중 퀘스트 목표가 이 이동 너머(미션 9 90155 → 90145 = 90145 · 90149 · 1005)에서만 되면
    /// Visit(「그 구역 방을 다 들른 뒤」 — 원작에 없는 리메이크 추정 규칙) 조건 면제 → 도착 3초 뒤 바로 옮김 (Shared MissionFlowRules.ReplayVisitWaiver, 미션별 하드코딩 없음)
    /// </summary>
    bool MissionReplayVisitWaived(MissionRun run, Room room, MissionFlowRules.ReplayMove mv)
    {
        foreach (var who in room.Players)
        {
            int wq = MissionFlowRules.ReplayVisitWaiver(_data, run.Def, mv, who.Quests);
            if (wq == 0) continue;
            _log.LogInformation("미션 {Mission} 진행 {Run} 다시 돌기: 맵 {Map} → {To} 방문 조건 면제 — {Name} (캐릭터 {Char}) 진행 중 퀘스트 {Quest} 목표가 이동 너머에 있음",
                run.Def.Id, run.Id, room.MapId, mv.To, who.Name, who.CharId, wq);
            return true;
        }
        return false;
    }

    // ------------------------------------------------------------------ 이슈 #38 다시 돌기 안내 (화면 가운데 위 알림)

    string MapNameOf(int id) => _data.Maps.TryGetValue(id, out var m) && m.Name.Length > 0 ? m.Name : id.ToString();

    string MissionReplayKillsText(MissionFlowRules.ReplayMove mv, Func<int, int> killed) =>
        MissionReplayNotice.Kills(MapNameOf(mv.To), mv.Kills.Select(k => (MissionReplayNotice.GroupName(_data, k), k.Monsters.Sum(killed), k.Count)));

    /// <summary>S2C_SystemNotice 노랑 + 머리 「[다시 돌기] 」 → 클라가 화면 가운데 위 알림으로 (TownController.Mission.MissionReplayNoticeToast)</summary>
    void MissionReplayNotify(IEnumerable<Player> who, string text)
    {
        foreach (var p in who.ToList())
        {
            if (!p.Ready || p.MissionLeaving) continue;
            p.Session.Send(new S2C_SystemNotice { Text = text, Color = MissionReplayNotice.Color });
        }
        _log.LogInformation("다시 돌기 안내: {Text}", text);
    }

    /// <summary>
    /// 이슈 #38: 「그 구역 방을 다 들른 뒤」 조건(Once + Visit, 미션 9 90155 → 90145)을 다른 방에 들어와 채웠으면 한 번 안내 —
    /// 그 방(From)으로 돌아가야 다음 방으로 가는 줄 모르고 맴돌지 않게
    /// </summary>
    void MissionReplayVisitDoneNotice(MissionRun run, Room room, List<MissionFlowRules.ReplayMove> route, MissionReplayState st, Player arriver)
    {
        for (int j = 0; j < route.Count; j++)
        {
            var mv = route[j];
            if (!mv.Once || mv.Visit.Count == 0 || mv.From == room.MapId || !mv.Visit.Contains(room.MapId)) continue;
            if (st.Used.Contains(j) || !mv.Visit.All(run.Rooms.ContainsKey) || !st.VisitNoticed.Add(j)) continue;
            MissionReplayNotify(new[] { arriver }, MissionReplayNotice.VisitDone(MapNameOf(mv.From), MapNameOf(mv.To)));
        }
    }
}
