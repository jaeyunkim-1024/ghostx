using Dapper;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// 크루 (원작 커뮤니티 25002~25504 · phone_crew · phone_mgr_crew · crew_name, NPC 트위너 [크루창설]·[크루정보]). 근거 26 문서 §7
/// 창설: 파티장이 10만원 계약(s_00132) → 이름(crew_name, 금지어 s_00144) → 파티원 동의(s_01253) → 완료(s_00138).
///       조건 = 원작 트위너 대사: LV 10 이상 · 창설비용 10만원 · 파티원 3명 (본인 포함으로 봄 — 추정).
/// 등급: 크루장 1 · 부크루장 2 (3명까지 s_01287) · 크루원 3. 등급·추방·위임 = 크루장만 (s_01284). 초대 = 크루장·부크루장 (추정, s_01273).
/// 크루장 탈퇴: 혼자면 해산, 크루원이 있으면 거절(먼저 위임) — 원작 규칙 없음, 추정.
/// 크루 채팅(/g)은 GameWorld.Social.cs 의 버스 경유.
/// </summary>
public sealed partial class GameWorld
{
    sealed class CrewMemberRow
    {
        public string Name = "";
        public short Level;
        public CrewGrade Grade;
        public int MapId;
    }

    sealed class CrewData
    {
        public long Id;
        public string Name = "";
        public string Notice = "";
        public Dictionary<long, CrewMemberRow> Members = new();
    }

    sealed class CrewCreatePending
    {
        public long Leader;
        public string Name = "";
        public HashSet<long> Members = new();
        public HashSet<long> Agreed = new();
        public DateTime Expires;
    }

    /// <summary>접속 중인 크루원이 있는 크루 (crewId → 자료)</summary>
    readonly Dictionary<long, CrewData> _crews = new();
    /// <summary>창설 동의 대기 (파티장 → 대기)</summary>
    readonly Dictionary<long, CrewCreatePending> _crewCreates = new();
    /// <summary>크루 초대 받은 사람 → (초대한 사람, 크루, 만료)</summary>
    readonly Dictionary<long, (long From, long CrewId, DateTime Expires)> _crewInvites = new();

    static void CrewResult(Player p, CrewOp op, CrewCode code, string name = "") => p.Session.Send(new S2C_CrewResult { Op = op, Code = code, Name = name });

    long CrewOf(Player p) => _social.TryGetValue(p.CharId, out var s) ? s.CrewId : 0;

    S2C_CrewState CrewStateOf(CrewData c)
    {
        var msg = new S2C_CrewState { CrewId = c.Id, Name = c.Name, Notice = c.Notice };
        foreach (var (id, m) in c.Members.OrderBy(kv => kv.Value.Grade).ThenBy(kv => kv.Value.Name))
        {
            var on = Online(id);
            msg.Members.Add(new CrewMemberInfo
            {
                CharId = id, Name = on?.Name ?? m.Name, Level = on?.Level ?? m.Level, Grade = m.Grade, MapId = on?.Room.MapId ?? m.MapId, Online = on != null,
            });
        }
        return msg;
    }

    void BroadcastCrewState(long crewId, long except = 0)
    {
        if (!_crews.TryGetValue(crewId, out var c)) return;
        var msg = CrewStateOf(c);
        foreach (var id in c.Members.Keys)
            if (id != except && Online(id) is { } m) m.Session.Send(msg);
    }

    void BroadcastCrewResult(long crewId, CrewOp op, CrewCode code, string name, long except = 0)
    {
        if (!_crews.TryGetValue(crewId, out var c)) return;
        foreach (var id in c.Members.Keys)
            if (id != except && Online(id) is { } m) CrewResult(m, op, code, name);
    }

    sealed class CrewLoad
    {
        public string Name = "", Notice = "";
        public List<(long Id, string Name, short Level, sbyte Grade, int MapId)> Members = new();
    }

    /// <summary>접속 때: 크루 자료가 메모리에 없으면 DB 에서 읽고, 크루원 모두에게 상태</summary>
    void LoadCrewThenSend(Player p, long crewId)
    {
        if (_crews.ContainsKey(crewId)) { BroadcastCrewState(crewId); return; }
        var charId = p.CharId;
        RunDb(p, "crew_load", async (c, tx) =>
        {
            var r = new CrewLoad();
            var head = await c.QuerySingleAsync<(string, string)>("SELECT name, notice FROM crew WHERE crew_id = @crewId", new { crewId }, tx);
            r.Name = head.Item1; r.Notice = head.Item2;
            r.Members = (await c.QueryAsync<(long, string, short, sbyte, int)>(
                "SELECT m.char_id, ch.name, ch.level, m.grade, ch.map_id FROM crew_member m JOIN `character` ch ON ch.char_id = m.char_id WHERE m.crew_id = @crewId",
                new { crewId }, tx)).ToList();
            return r;
        },
        (ok, result) =>
        {
            if (!ok) { _log.LogError("크루 {Crew} 읽기 실패 (캐릭터 {Char})", crewId, charId); return; }
            if (!_crews.ContainsKey(crewId))
            {
                var r = (CrewLoad)result!;
                var cd = new CrewData { Id = crewId, Name = r.Name, Notice = r.Notice };
                foreach (var m in r.Members) cd.Members[m.Id] = new CrewMemberRow { Name = m.Name, Level = m.Level, Grade = (CrewGrade)m.Grade, MapId = m.MapId };
                _crews[crewId] = cd;
            }
            BroadcastCrewState(crewId);
        });
    }

    /// <summary>나갈 때: 창설·초대 대기 정리 (크루 자료는 남은 크루원이 없으면 메모리에서 뺌)</summary>
    void CrewLeaveCleanup(Player p)
    {
        _crewInvites.Remove(p.CharId);
        foreach (var k in _crewInvites.Where(kv => kv.Value.From == p.CharId).Select(kv => kv.Key).ToList()) _crewInvites.Remove(k);
        foreach (var pend in _crewCreates.Values.Where(x => x.Leader == p.CharId || x.Members.Contains(p.CharId)).ToList())
            CancelCrewCreate(pend, CrewCode.Declined, p.Name, except: p.CharId);
        var crewId = CrewOf(p);
        if (crewId != 0 && _crews.TryGetValue(crewId, out var c) && !c.Members.Keys.Any(id => id != p.CharId && Online(id) != null))
            _crews.Remove(crewId);
    }

    void CrewTick(DateTime now)
    {
        foreach (var (target, inv) in _crewInvites.Where(kv => kv.Value.Expires < now).ToList())
        {
            _crewInvites.Remove(target);
            if (Online(inv.From) is { } from) CrewResult(from, CrewOp.Invite, CrewCode.Timeout, Online(target)?.Name ?? "");   // s_00429
        }
        foreach (var pend in _crewCreates.Values.Where(x => x.Expires < now).ToList())
            CancelCrewCreate(pend, CrewCode.Timeout, "");
    }

    void CancelCrewCreate(CrewCreatePending pend, CrewCode code, string name, long except = 0)
    {
        _crewCreates.Remove(pend.Leader);
        foreach (var id in pend.Members.Append(pend.Leader).Distinct())
            if (id != except && Online(id) is { } m) CrewResult(m, CrewOp.Create, code, name);   // s_01263 %s님이 크루 창설을 취소했습니다.
    }

    // ------------------------------------------------------------------ 창설 (원작 25026 · 25028 · 25030)

    CrewCode CreateCheck(Player leader, out List<Player> members)
    {
        members = new List<Player>();
        if (leader.Party == null) return CrewCode.PartyTooSmall;                                   // s_01258
        if (leader.Party.Leader != leader) return CrewCode.NotLeader;
        members = leader.Party.Members.ToList();
        if (members.Count < SocialRules.CrewMinParty) return CrewCode.PartyTooSmall;               // s_01258 (트위너: 파티원 3명)
        if (members.Any(m => m.Level < SocialRules.CrewMinLevel)) return CrewCode.LowLevel;        // s_01260
        if (members.Any(m => CrewOf(m) != 0 || !(_social.TryGetValue(m.CharId, out var s) && s.Loaded))) return CrewCode.PartyHasCrew;   // s_01257
        if (leader.Gold < SocialRules.CrewCreateFee) return CrewCode.NoGold;                       // s_01259
        return CrewCode.Ok;
    }

    void OnCrewCreate(Player p, string name)
    {
        var n = (name ?? "").Trim();
        if (_crewCreates.ContainsKey(p.CharId)) { CrewResult(p, CrewOp.Create, CrewCode.AlreadyRequesting); return; }   // s_01254
        var code = CreateCheck(p, out var members);
        if (code != CrewCode.Ok) { CrewResult(p, CrewOp.Create, code); return; }
        if (SocialRules.CheckCrewName(n, _data.ForbiddenWords) != SocialRules.NameResult.Ok) { CrewResult(p, CrewOp.Create, CrewCode.BadName, n); return; }   // s_00141 · s_00143 · s_00144
        if (members.Any(m => _crewCreates.Values.Any(x => x.Members.Contains(m.CharId)) || _crewInvites.ContainsKey(m.CharId)))
        { CrewResult(p, CrewOp.Create, CrewCode.PartnerInvited); return; }                             // s_01255 · s_01256
        var pend = new CrewCreatePending { Leader = p.CharId, Name = n, Expires = DateTime.UtcNow + AnswerLifetime };
        foreach (var m in members) pend.Members.Add(m.CharId);
        pend.Agreed.Add(p.CharId);
        _crewCreates[p.CharId] = pend;
        foreach (var m in members.Where(m => m != p))
            m.Session.Send(new S2C_CrewCreateAsk { LeaderId = p.CharId, LeaderName = p.Name, CrewName = n });   // s_01253 (3단계)
        CrewResult(p, CrewOp.Create, CrewCode.Asked, n);
    }

    void OnCrewCreateAnswer(Player p, long leaderId, bool accept)
    {
        if (!_crewCreates.TryGetValue(leaderId, out var pend) || !pend.Members.Contains(p.CharId)) { CrewResult(p, CrewOp.Create, CrewCode.Timeout); return; }
        if (!accept) { CancelCrewCreate(pend, CrewCode.Declined, p.Name); return; }   // s_01263
        pend.Agreed.Add(p.CharId);
        if (!pend.Members.All(pend.Agreed.Contains)) return;

        _crewCreates.Remove(leaderId);
        var leader = Online(leaderId);
        if (leader == null) { CancelCrewCreate(pend, CrewCode.Declined, ""); return; }
        var code = CreateCheck(leader, out var members);
        if (code == CrewCode.Ok && !pend.Members.SetEquals(members.Select(m => m.CharId))) code = CrewCode.PartyTooSmall;   // 그 사이 파티가 바뀜
        if (code != CrewCode.Ok) { foreach (var m in members.Where(m => pend.Members.Contains(m.CharId))) CrewResult(m, CrewOp.Create, code); return; }

        leader.Gold -= SocialRules.CrewCreateFee;
        long gold = leader.Gold;
        var ids = members.Select(m => m.CharId).ToList();
        var crewName = pend.Name;
        RunDb(leader, "crew_create", async (c, tx) =>
        {
            if (await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM crew WHERE name = @crewName", new { crewName }, tx) > 0) return (object?)0L;   // −38
            var crewId = await c.ExecuteScalarAsync<long>("INSERT INTO crew (name) VALUES (@crewName); SELECT LAST_INSERT_ID();", new { crewName }, tx);
            foreach (var id in ids)
                await c.ExecuteAsync("INSERT INTO crew_member (char_id, crew_id, grade) VALUES (@id, @crewId, @grade)",
                    new { id, crewId, grade = id == leaderId ? (int)CrewGrade.Master : (int)CrewGrade.Member }, tx);
            await c.ExecuteAsync("UPDATE `character` SET gold = @gold WHERE char_id = @leaderId", new { gold, leaderId }, tx);
            return crewId;
        },
        (ok, result) =>
        {
            long crewId = ok ? (long)result! : 0;
            if (crewId == 0)
            {
                leader.Gold += SocialRules.CrewCreateFee;
                var why = ok ? CrewCode.NameTaken : CrewCode.DbError;   // s_01261 · s_01262
                foreach (var id in ids) if (Online(id) is { } m) CrewResult(m, CrewOp.Create, why, crewName);
                return;
            }
            var cd = new CrewData { Id = crewId, Name = crewName };
            foreach (var id in ids)
            {
                var m = Online(id);
                cd.Members[id] = new CrewMemberRow { Name = m?.Name ?? "", Level = m?.Level ?? 1, Grade = id == leaderId ? CrewGrade.Master : CrewGrade.Member, MapId = m?.Room.MapId ?? 0 };
                if (m != null && _social.TryGetValue(id, out var s)) s.CrewId = crewId;
            }
            _crews[crewId] = cd;
            if (Online(leaderId) == leader) leader.Session.Send(new S2C_GoldDelta { Delta = -SocialRules.CrewCreateFee, Gold = leader.Gold });
            BroadcastCrewState(crewId);
            BroadcastCrewResult(crewId, CrewOp.Create, CrewCode.Ok, crewName);   // s_01294 · s_00138
            _log.LogInformation("크루 창설: [{Crew}] (번호 {Id}) 크루장 {Leader} · {Count}명", crewName, crewId, leader.Name, ids.Count);
        });
    }

    // ------------------------------------------------------------------ 초대 · 가입 (원작 25002 · 25222)

    void OnCrewInvite(Player p, long targetId)
    {
        var crewId = CrewOf(p);
        if (crewId == 0 || !_crews.TryGetValue(crewId, out var c)) { CrewResult(p, CrewOp.Invite, CrewCode.NotInCrew); return; }   // s_01285
        var grade = c.Members.TryGetValue(p.CharId, out var me) ? me.Grade : CrewGrade.None;
        if (grade != CrewGrade.Master && grade != CrewGrade.SubMaster) { CrewResult(p, CrewOp.Invite, CrewCode.NoPermission); return; }   // s_01273
        if (targetId == p.CharId) { CrewResult(p, CrewOp.Invite, CrewCode.Self); return; }                                  // s_01274
        var target = Online(targetId);
        if (target == null) { CrewResult(p, CrewOp.Invite, CrewCode.Offline); return; }                                     // s_01265
        if (CrewOf(target) != 0) { CrewResult(p, CrewOp.Invite, CrewCode.PartyHasCrew, target.Name); return; }              // s_01271
        if (c.Members.Count >= SocialRules.CrewMaxMembers) { CrewResult(p, CrewOp.Invite, CrewCode.MemberLimit, target.Name); return; }   // s_01272
        if (_crewInvites.Values.Any(v => v.From == p.CharId)) { CrewResult(p, CrewOp.Invite, CrewCode.AlreadyRequesting, target.Name); return; }   // s_01269
        if (_crewInvites.ContainsKey(target.CharId) || _crewCreates.Values.Any(x => x.Members.Contains(target.CharId)))
        { CrewResult(p, CrewOp.Invite, CrewCode.PartnerInvited, target.Name); return; }                                       // s_01270 · s_01268
        _crewInvites[target.CharId] = (p.CharId, crewId, DateTime.UtcNow + AnswerLifetime);
        target.Session.Send(new S2C_CrewInvited { FromId = p.CharId, FromName = p.Name, CrewName = c.Name });   // s_00789
        CrewResult(p, CrewOp.Invite, CrewCode.Invited, target.Name);   // s_01266
    }

    void OnCrewInviteAnswer(Player p, long fromId, bool accept)
    {
        if (!_crewInvites.TryGetValue(p.CharId, out var inv) || inv.From != fromId) { CrewResult(p, CrewOp.Invite, CrewCode.Timeout); return; }
        _crewInvites.Remove(p.CharId);
        var from = Online(fromId);
        if (!accept) { if (from != null) CrewResult(from, CrewOp.Invite, CrewCode.Declined, p.Name); return; }   // s_01264
        if (CrewOf(p) != 0) { CrewResult(p, CrewOp.Invite, CrewCode.PartyHasCrew); return; }
        if (!_crews.TryGetValue(inv.CrewId, out var c)) { CrewResult(p, CrewOp.Invite, CrewCode.NotInCrew); return; }
        if (c.Members.Count >= SocialRules.CrewMaxMembers) { CrewResult(p, CrewOp.Invite, CrewCode.MemberLimit); return; }
        long crewId = inv.CrewId, charId = p.CharId;
        RunDb(p, "crew_join", async (cn, tx) =>
        {
            await cn.ExecuteAsync("INSERT INTO crew_member (char_id, crew_id, grade) VALUES (@charId, @crewId, 3)", new { charId, crewId }, tx);
            return null;
        },
        (ok, _) =>
        {
            if (!ok) { if (Online(charId) == p) CrewResult(p, CrewOp.Invite, CrewCode.DbError); return; }
            c.Members[charId] = new CrewMemberRow { Name = p.Name, Level = p.Level, Grade = CrewGrade.Member, MapId = p.Room.MapId };
            if (_social.TryGetValue(charId, out var s)) s.CrewId = crewId;
            BroadcastCrewState(crewId);
            BroadcastCrewResult(crewId, CrewOp.Invite, CrewCode.Ok, p.Name);   // s_01291 님이 크루에 가입하였습니다. / 본인 s_01290
        });
    }

    // ------------------------------------------------------------------ 탈퇴 · 추방 · 등급 · 위임 · 알림말 (원작 25208 · 25210 · 25240)

    /// <summary>크루원 하나를 빼는 DB + 메모리 (탈퇴·추방 공용). 마지막 사람이면 크루 해산</summary>
    void RemoveCrewMember(Player requester, CrewData c, long memberId, CrewOp op)
    {
        long crewId = c.Id;
        bool disband = c.Members.Count <= 1;
        string memberName = c.Members.TryGetValue(memberId, out var row) ? row.Name : "";
        RunDb(requester, op == CrewOp.Leave ? "crew_leave" : "crew_kick", async (cn, tx) =>
        {
            await cn.ExecuteAsync("DELETE FROM crew_member WHERE char_id = @memberId AND crew_id = @crewId", new { memberId, crewId }, tx);
            if (disband) await cn.ExecuteAsync("DELETE FROM crew WHERE crew_id = @crewId", new { crewId }, tx);
            return null;
        },
        (ok, _) =>
        {
            if (!ok) { if (Online(requester.CharId) == requester) CrewResult(requester, op, CrewCode.DbError); return; }
            c.Members.Remove(memberId);
            if (Online(memberId) is { } gone)
            {
                if (_social.TryGetValue(memberId, out var s)) s.CrewId = 0;
                gone.Session.Send(new S2C_CrewState());
                CrewResult(gone, op, CrewCode.Ok, memberName);   // s_00360 탈퇴 · s_00359 추방
            }
            if (disband) { _crews.Remove(crewId); _log.LogInformation("크루 해산: [{Crew}] (번호 {Id})", c.Name, crewId); return; }
            BroadcastCrewState(crewId);
            BroadcastCrewResult(crewId, op, CrewCode.Ok, memberName);
        });
    }

    void OnCrewLeave(Player p)
    {
        var crewId = CrewOf(p);
        if (crewId == 0 || !_crews.TryGetValue(crewId, out var c)) { CrewResult(p, CrewOp.Leave, CrewCode.NotInCrew); return; }
        if (c.Members.TryGetValue(p.CharId, out var me) && me.Grade == CrewGrade.Master && c.Members.Count > 1)
        { CrewResult(p, CrewOp.Leave, CrewCode.MasterLeave); return; }   // 추정: 먼저 위임 (원작 규칙 없음)
        RemoveCrewMember(p, c, p.CharId, CrewOp.Leave);
    }

    void OnCrewKick(Player p, long memberId)
    {
        var crewId = CrewOf(p);
        if (crewId == 0 || !_crews.TryGetValue(crewId, out var c)) { CrewResult(p, CrewOp.Kick, CrewCode.NotInCrew); return; }
        if (!c.Members.TryGetValue(p.CharId, out var me) || me.Grade != CrewGrade.Master) { CrewResult(p, CrewOp.Kick, CrewCode.NoPermission); return; }
        if (memberId == p.CharId) { CrewResult(p, CrewOp.Kick, CrewCode.Self); return; }
        if (!c.Members.ContainsKey(memberId)) { CrewResult(p, CrewOp.Kick, CrewCode.NotMember); return; }   // s_01286
        RemoveCrewMember(p, c, memberId, CrewOp.Kick);
    }

    void SetGrades(Player p, CrewData c, CrewOp op, params (long Id, CrewGrade Grade)[] changes)
    {
        long crewId = c.Id;
        RunDb(p, "crew_grade", async (cn, tx) =>
        {
            foreach (var (id, g) in changes)
                await cn.ExecuteAsync("UPDATE crew_member SET grade = @g WHERE char_id = @id AND crew_id = @crewId", new { g = (int)g, id, crewId }, tx);
            return null;
        },
        (ok, _) =>
        {
            if (!ok) { if (Online(p.CharId) == p) CrewResult(p, op, CrewCode.DbError); return; }
            foreach (var (id, g) in changes) if (c.Members.TryGetValue(id, out var m)) m.Grade = g;
            BroadcastCrewState(crewId);
            var (lastId, _) = changes[0];
            BroadcastCrewResult(crewId, op, CrewCode.Ok, c.Members.TryGetValue(lastId, out var r) ? r.Name : "");   // s_00383~385
        });
    }

    void OnCrewGrade(Player p, long memberId, bool up)
    {
        var crewId = CrewOf(p);
        if (crewId == 0 || !_crews.TryGetValue(crewId, out var c)) { CrewResult(p, CrewOp.Grade, CrewCode.NotInCrew); return; }   // s_01285
        if (!c.Members.TryGetValue(p.CharId, out var me) || me.Grade != CrewGrade.Master) { CrewResult(p, CrewOp.Grade, CrewCode.NoPermission); return; }   // s_01284
        if (!c.Members.TryGetValue(memberId, out var t)) { CrewResult(p, CrewOp.Grade, CrewCode.NotMember); return; }   // s_01286
        if (up)
        {
            if (t.Grade != CrewGrade.Member) { CrewResult(p, CrewOp.Grade, CrewCode.CannotPromote, t.Name); return; }   // s_01288
            if (c.Members.Values.Count(m => m.Grade == CrewGrade.SubMaster) >= SocialRules.CrewSubMasterMax) { CrewResult(p, CrewOp.Grade, CrewCode.SubMasterLimit, t.Name); return; }   // s_01287
            SetGrades(p, c, CrewOp.Grade, (memberId, CrewGrade.SubMaster));
        }
        else
        {
            if (t.Grade != CrewGrade.SubMaster) { CrewResult(p, CrewOp.Grade, CrewCode.CannotDemote, t.Name); return; }   // s_01289
            SetGrades(p, c, CrewOp.Grade, (memberId, CrewGrade.Member));
        }
    }

    void OnCrewDelegate(Player p, long memberId)
    {
        var crewId = CrewOf(p);
        if (crewId == 0 || !_crews.TryGetValue(crewId, out var c)) { CrewResult(p, CrewOp.Delegate, CrewCode.NotInCrew); return; }
        if (!c.Members.TryGetValue(p.CharId, out var me) || me.Grade != CrewGrade.Master) { CrewResult(p, CrewOp.Delegate, CrewCode.NoPermission); return; }
        if (memberId == p.CharId) { CrewResult(p, CrewOp.Delegate, CrewCode.Self); return; }
        if (!c.Members.ContainsKey(memberId)) { CrewResult(p, CrewOp.Delegate, CrewCode.NotMember); return; }
        SetGrades(p, c, CrewOp.Delegate, (memberId, CrewGrade.Master), (p.CharId, CrewGrade.Member));   // s_00378 → s_00383 님이 크루장이 되었습니다.
    }

    void OnCrewNotice(Player p, string text)
    {
        var crewId = CrewOf(p);
        if (crewId == 0 || !_crews.TryGetValue(crewId, out var c)) { CrewResult(p, CrewOp.Notice, CrewCode.NotInCrew); return; }
        var g = c.Members.TryGetValue(p.CharId, out var me) ? me.Grade : CrewGrade.None;
        if (g != CrewGrade.Master && g != CrewGrade.SubMaster) { CrewResult(p, CrewOp.Notice, CrewCode.NoPermission); return; }
        var notice = SocialRules.CleanText(text);
        if (notice.Length > SocialRules.CrewNoticeMax) notice = notice.Substring(0, SocialRules.CrewNoticeMax);
        RunDb(p, "crew_notice", async (cn, tx) =>
        {
            await cn.ExecuteAsync("UPDATE crew SET notice = @notice WHERE crew_id = @crewId", new { notice, crewId }, tx);
            return null;
        },
        (ok, _) =>
        {
            if (!ok) { if (Online(p.CharId) == p) CrewResult(p, CrewOp.Notice, CrewCode.DbError); return; }
            c.Notice = notice;
            BroadcastCrewState(crewId);
            if (Online(p.CharId) == p) CrewResult(p, CrewOp.Notice, CrewCode.Ok);
        });
    }

    void OnCrewList(Player p)
    {
        var charId = p.CharId;
        RunDb(p, "crew_list", async (cn, tx) =>
            (await cn.QueryAsync<(long, string, string, int)>(
                "SELECT c.crew_id, c.name, COALESCE(MAX(CASE WHEN m.grade = 1 THEN ch.name END), ''), COUNT(m.char_id) " +
                "FROM crew c LEFT JOIN crew_member m ON m.crew_id = c.crew_id LEFT JOIN `character` ch ON ch.char_id = m.char_id " +
                "GROUP BY c.crew_id, c.name ORDER BY COUNT(m.char_id) DESC, c.crew_id", null, tx)).ToList(),
        (ok, result) =>
        {
            if (Online(charId) != p || !ok) return;
            var msg = new S2C_CrewList();
            foreach (var (id, name, master, count) in (List<(long, string, string, int)>)result!)
                msg.Crews.Add(new CrewSummaryInfo { CrewId = id, Name = name, MasterName = master, Members = count });
            p.Session.Send(msg);
        });
    }
}
