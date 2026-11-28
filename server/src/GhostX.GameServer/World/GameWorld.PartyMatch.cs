using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// 파티 찾기 = 원작 「파티매칭 시스템」 (한국판 partymatching.xml · progressquest.xml 단추 + 중국판 exe 0x5bc710 결과표). 근거 01.Rebuild/03.원작_동작_분석/36-파티_찾기.md.
/// - 대기열 = 미션별 신청 순서. 한 신청 = 혼자 또는 파티 전체(파티장이 신청). DB 저장 없음(서버 메모리, 끊기면 취소).
/// - 같은 미션 신청을 먼저 온 순으로 더해 PartyMatchRules.FullCount(4, 원작 숫자 없음 — 결정 필요)가 되면 첫 신청의 파티로 합침 → −11 「파티 모집이 완료되었습니다.」.
/// - 신청 중 파티 탈퇴 · 추방 · 접속 종료 = 그 신청 전체 취소(1, 추정). 신청 중엔 초대 못 함(s_01333).
/// 연결 한 줄씩: GameWorld.cs OnMessage 2 case · LeaveParty · OnPartyKick · OnPartyInvite · OnPartyAnswer.
/// </summary>
public sealed partial class GameWorld
{
    sealed class PartyMatchEntry
    {
        public long Seq;
        public int MissionId;
        public long LeaderId;
        public List<long> Members = new();
    }

    readonly List<PartyMatchEntry> _pmQueue = new();
    readonly Dictionary<long, PartyMatchEntry> _pmByChar = new();
    long _pmSeq;

    bool PartyMatching(Player p) => _pmByChar.ContainsKey(p.CharId);

    void PartyMatchSend(IEnumerable<long> charIds, PartyMatchCode code, int missionId, int waiting = 0)
    {
        var msg = new S2C_PartyMatchResult { Code = (sbyte)code, MissionId = missionId, Waiting = waiting };
        foreach (var id in charIds)
            if (_players.TryGetValue(id, out var m)) m.Session.Send(msg);
    }

    static void PartyMatchReply(Player p, PartyMatchCode code, int missionId = 0) =>
        p.Session.Send(new S2C_PartyMatchResult { Code = (sbyte)code, MissionId = missionId });

    /// <summary>파티매칭 창 [신청] (원작 신청 패킷 자리 0x7673/0x7667)</summary>
    void OnPartyMatchApply(Player p, int missionId)
    {
        if (PartyMatching(p)) { PartyMatchReply(p, PartyMatchCode.AlreadyApplied); return; }
        if (p.Party != null && p.Party.Leader != p) { PartyMatchReply(p, PartyMatchCode.LeaderOnly); return; }
        if (p.Party is { IsFull: true }) { PartyMatchReply(p, PartyMatchCode.PartyFull); return; }
        var now = DateTime.UtcNow;
        bool invitePending = _invites.Any(kv => kv.Value.Expires >= now && (kv.Key == p.CharId || kv.Value.InviterId == p.CharId
            || (p.Party != null && p.Party.Members.Any(m => m.CharId == kv.Key || m.CharId == kv.Value.InviterId))));
        if (invitePending) { PartyMatchReply(p, PartyMatchCode.Pending); return; }
        if (!_data.Missions.TryGetValue(missionId, out var m) || !PartyMatchRules.Open(_data, m))
        {
            _log.LogInformation("파티매칭 신청 거절 · {Name}: 미션 {Mission} 이 없거나 아직 열리지 않음(조립 안 됨)", p.Name, missionId);
            PartyMatchReply(p, PartyMatchCode.NoInfo, missionId);
            return;
        }
        var members = p.Party?.Members.Select(x => x.CharId).ToList() ?? new List<long> { p.CharId };
        if (members.Any(id => _pmByChar.ContainsKey(id))) { PartyMatchReply(p, PartyMatchCode.BadParty, missionId); return; }

        var e = new PartyMatchEntry { Seq = ++_pmSeq, MissionId = missionId, LeaderId = p.CharId, Members = members };
        _pmQueue.Add(e);
        foreach (var id in members) _pmByChar[id] = e;
        int waiting = _pmQueue.Where(x => x.MissionId == missionId).Sum(x => x.Members.Count);
        _log.LogInformation("파티매칭 신청 · {Name} ({Count}명) → 미션 {Mission} {Title}, 대기 {Waiting}명", p.Name, members.Count, missionId, m.Title, waiting);
        PartyMatchSend(members, PartyMatchCode.Ok, missionId, waiting);
        PartyMatchTry(missionId);
    }

    /// <summary>진행창 [매칭신청 취소] → 확인 상자 예 (원작 0x7675). 파티 신청이면 파티장만</summary>
    void OnPartyMatchCancel(Player p)
    {
        if (!_pmByChar.TryGetValue(p.CharId, out var e)) { PartyMatchReply(p, PartyMatchCode.NotApplied); return; }
        if (e.LeaderId != p.CharId && e.Members.Count > 1) { PartyMatchReply(p, PartyMatchCode.LeaderOnly, e.MissionId); return; }
        PartyMatchDrop(e, "취소 요청");
    }

    /// <summary>신청 하나를 대기열에서 빼고 그 사람들에게 「파티매칭이 취소되었습니다.」</summary>
    void PartyMatchDrop(PartyMatchEntry e, string why)
    {
        _pmQueue.Remove(e);
        foreach (var id in e.Members) _pmByChar.Remove(id);
        _log.LogInformation("파티매칭 취소 · 미션 {Mission} 신청 {Seq} ({Count}명) — {Why}", e.MissionId, e.Seq, e.Members.Count, why);
        PartyMatchSend(e.Members, PartyMatchCode.Canceled, e.MissionId);
    }

    /// <summary>파티를 떠나거나(탈퇴 · 추방 · 끊김) 접속이 끊길 때 — 그 사람이 든 신청 전체 취소 (추정, 36 문서 §3-2)</summary>
    void PartyMatchOnLeave(Player p)
    {
        if (_pmByChar.TryGetValue(p.CharId, out var e)) PartyMatchDrop(e, $"{p.Name} 파티 탈퇴/접속 종료");
    }

    /// <summary>같은 미션 신청으로 FullCount 를 채울 수 있으면 한 파티로 합침</summary>
    void PartyMatchTry(int missionId)
    {
        var list = _pmQueue.Where(x => x.MissionId == missionId).OrderBy(x => x.Seq).ToList();
        // 접속이 없는 사람이 든 신청은 정리 (끊김은 RemovePlayer → LeaveParty 로 이미 빠지지만 혹시 남은 것)
        foreach (var bad in list.Where(x => x.Members.Any(id => !_players.ContainsKey(id))).ToList())
        {
            _log.LogError("파티매칭 대기열에 접속 없는 캐릭터가 남아 있음 — 미션 {Mission} 신청 {Seq} 취소", bad.MissionId, bad.Seq);
            PartyMatchDrop(bad, "접속 없는 캐릭터");
            list.Remove(bad);
        }
        var pick = PartyMatchRules.Pick(list.Select(x => x.Members.Count).ToList());
        if (pick == null) return;
        var picked = pick.Select(i => list[i]).ToList();

        var leader = _players[picked[0].LeaderId];
        var party = leader.Party ?? new Party(leader);
        foreach (var e in picked)
        {
            _pmQueue.Remove(e);
            foreach (var id in e.Members)
            {
                _pmByChar.Remove(id);
                var m = _players[id];
                if (m.Party != null && m.Party != party) m.Party.Remove(m);   // 다른 신청의 파티는 새 파티로 합쳐 없어짐
                party.Add(m);
            }
        }
        var all = party.Members.Select(x => x.CharId).ToList();
        _log.LogInformation("파티매칭 모집 완료 · 미션 {Mission}: {Names} (파티장 {Leader})", missionId, string.Join(", ", party.Members.Select(x => x.Name)), party.Leader.Name);
        PartyMatchSend(all, PartyMatchCode.Complete, missionId);   // 「파티 모집이 완료되었습니다.」 → 이어서 파티 상태
        party.Send(party.ToState());
    }
}
