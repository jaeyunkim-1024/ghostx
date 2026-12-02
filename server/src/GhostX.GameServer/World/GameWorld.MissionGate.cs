using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// 미션 방 원작 닫힌 문 (GitHub #50 · #51, 2026-12-03). 원작 route flag 0 출구는 처음엔 닫혀 있고 서버가 그 캐릭터에게 열어 줌(04-포털_맵_표지.md §7-1, 0x585110).
/// 닫는 문 · 여는 조건 = Shared MissionGateRules (미션별 하드코딩 없음 — 테스트 Issue50And51MissionGateTests 가 1차 전 미션 증명).
///  - 열림은 진행(run) 단위: 진행 안 사람(퀘스트 기록 읽은 사람) 중 누구 퀘스트로든 근거가 있으면 열림, 전원 클리어한 다시 돌기는 전부 열림.
///  - 1초마다(틱) 다시 판정해 바뀐 방의 사람에게 S2C_MissionGates — 방에 들어갈 때(MissionEnter 직후)도 바로 보냄.
///  - 걸어 나가는 출구(OnMissionExit)만 막음. 흐름 이동 · [BOSS] 입장 · 다시 돌기 이동은 문과 상관없음 (MoveInMission 직접).
///  - 문 상태는 저장하지 않음 — 끊김 복귀 · 이어하기(Resume)는 퀘스트 기록으로 다시 계산.
/// </summary>
public sealed partial class GameWorld
{
    /// <summary>미션 → 닫는 문 (데이터에서 한 번 계산)</summary>
    readonly Dictionary<int, List<MissionGateRules.Gate>> _missionGates = new();
    /// <summary>진행 Id → 지금 열린 문 (출발, 도착)</summary>
    readonly Dictionary<long, HashSet<(int, int)>> _missionGateOpen = new();
    /// <summary>캐릭터 → 마지막으로 보낸 (방, 닫힌 도착 방 목록) — 같은 내용 반복 전송 안 함</summary>
    readonly Dictionary<long, (int Map, string Closed)> _missionGateSent = new();

    List<MissionGateRules.Gate> MissionGatesOf(MissionDef m)
    {
        if (_missionGates.TryGetValue(m.Id, out var list)) return list;
        list = MissionGateRules.Compute(_data, m, RouteFlagOf, Settings.ContentPhase);
        _missionGates[m.Id] = list;
        if (list.Count > 0)
            _log.LogInformation("미션 {Mission} {Title}: 원작 닫힌 문 {Count}개 — {Gates} (#50 · #51)", m.Id, m.Title, list.Count,
                string.Join(", ", list.Select(g => $"{g.From}→{g.To}")));
        return list;
    }

    /// <summary>그 출구(맵 · event = 코드 % 1000)의 원작 route 가 그 도착 맵을 가리킬 때 flag, route 없으면 null (walk json — GxData.ParseWalk)</summary>
    int? RouteFlagOf(int map, int ev, int to)
    {
        if (!_walk.TryGetValue(map, out var w)) return null;
        foreach (var r in w.Rects)
            if (r.Code != 0 && r.RouteFlag >= 0 && r.Code % 1000 == ev && (r.RouteToMap == to || r.RouteAlt.Contains(to))) return r.RouteFlag;
        return null;
    }

    /// <summary>진행 안 판정 대상 (퀘스트 기록을 읽은 사람)</summary>
    static List<MissionGateRules.Member> MissionGateMembers(MissionRun run) =>
        run.Rooms.Values.SelectMany(r => r.Players).Where(x => x.Quests.Loaded).Select(x => new MissionGateRules.Member
        {
            Book = x.Quests, Level = x.Level, Offered = x.Quests.Offered,
            Counts = q => x.Quests.Active.TryGetValue(q, out var e) ? e.Counts : null,
        }).ToList();

    /// <summary>진행의 열린 문을 다시 판정. 바뀐 문은 한글 로그</summary>
    HashSet<(int, int)> MissionGateRefresh(MissionRun run)
    {
        var gates = MissionGatesOf(run.Def);
        var open = new HashSet<(int, int)>();
        if (gates.Count == 0) return open;
        var members = MissionGateMembers(run);
        _missionGateOpen.TryGetValue(run.Id, out var before);
        foreach (var g in gates)
        {
            var why = MissionGateRules.OpenReason(_data, run.Def, g, members, Settings.ContentPhase);
            if (why != null) open.Add((g.From, g.To));
            bool was = before != null && before.Contains((g.From, g.To));
            if (why != null && !was)
                _log.LogInformation("미션 {Mission} 진행 {Run}: 문 {From} → {To} 열림 — {Why}", run.Def.Id, run.Id, g.From, g.To, why);
            else if (why == null && was)
                _log.LogInformation("미션 {Mission} 진행 {Run}: 문 {From} → {To} 다시 닫힘 (여는 근거 없음 — 사람이 바뀌었거나 이쪽에서 할 일이 생김)", run.Def.Id, run.Id, g.From, g.To);
        }
        _missionGateOpen[run.Id] = open;
        return open;
    }

    /// <summary>한 사람에게 지금 방의 닫힌 문을 보냄 (내용이 같으면 안 보냄, force = 방에 막 들어옴)</summary>
    void MissionGateSend(Player p, MissionRun run, HashSet<(int, int)> open, bool force)
    {
        int map = p.Room.MapId;
        var closed = MissionGatesOf(run.Def).Where(g => g.From == map && !open.Contains((g.From, g.To))).Select(g => g.To).Distinct().OrderBy(x => x).ToList();
        string key = string.Join(",", closed);
        if (!force && _missionGateSent.TryGetValue(p.CharId, out var last) && last.Map == map && last.Closed == key) return;
        _missionGateSent[p.CharId] = (map, key);
        p.Session.Send(new S2C_MissionGates { MapId = map, ClosedTo = closed });
    }

    /// <summary>방에 들어간 직후(S2C_MissionEnter 다음) — 그 방 닫힌 문을 바로 보냄</summary>
    void MissionGateSync(Player p)
    {
        if (MissionOf(p.Room) is not { } run) return;
        MissionGateSend(p, run, MissionGateRefresh(run), true);
    }

    /// <summary>틱(1초마다): 진행마다 다시 판정, 바뀐 사람에게만 보냄</summary>
    void MissionGateTick()
    {
        foreach (var run in _missionByRoom.Values.Distinct().ToList())
        {
            if (run.PlayerCount == 0) continue;
            var open = MissionGateRefresh(run);
            foreach (var p in run.Rooms.Values.SelectMany(r => r.Players).ToList()) MissionGateSend(p, run, open, false);
        }
        if (_missionGateSent.Count > 0)
            foreach (var id in _missionGateSent.Keys.ToList())
                if (!_players.TryGetValue(id, out var p) || MissionOf(p.Room) == null) _missionGateSent.Remove(id);
    }

    /// <summary>OnMissionExit: 닫힌 문이면 true (한글 로그 — 클라는 닫힌 문 표지 · 안내를 안 띄워 보통 오지 않음)</summary>
    bool MissionGateClosed(Player p, MissionRun run, int from, int to)
    {
        var g = MissionGatesOf(run.Def).FirstOrDefault(x => x.From == from && x.To == to);
        if (g == null) return false;
        if (MissionGateRefresh(run).Contains((from, to))) return false;
        _log.LogWarning("미션 {Mission} 진행 {Run}: {Name} 이(가) 닫힌 문 {From} → {To} 로 나가려 함 — 거절 (여는 근거 없음, #50 · #51)", run.Def.Id, run.Id, p.Name, from, to);
        return true;
    }

    /// <summary>진행이 끝나면 열림 기록 지움 (OnMissionRoomDestroyed)</summary>
    void MissionGateDrop(MissionRun run) => _missionGateOpen.Remove(run.Id);
}
