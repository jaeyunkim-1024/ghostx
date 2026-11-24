using GhostX.Shared.Net;

namespace GhostX.GameServer.World;

/// <summary>
/// 파티 (설계 06 §1: 초대·수락·탈퇴·추방, 최대 4명, 파티장이 던전 입장). 로직 스레드만 만진다.
/// 파티원이 1명만 남으면 해산.
/// </summary>
public sealed class Party
{
    public const int MaxMembers = 4;
    static long s_nextId;

    public long Id { get; } = ++s_nextId;
    public Player Leader { get; set; }
    readonly List<Player> _members = new();
    public IReadOnlyList<Player> Members => _members;
    public bool IsFull => _members.Count >= MaxMembers;

    public Party(Player leader)
    {
        Leader = leader;
        Add(leader);
    }

    public void Add(Player p)
    {
        if (_members.Contains(p)) return;
        _members.Add(p);
        p.Party = this;
    }

    /// <summary>빼고, 파티장이었으면 다음 사람(먼저 들어온 순)에게 위임</summary>
    public void Remove(Player p)
    {
        if (!_members.Remove(p)) return;
        p.Party = null;
        if (Leader == p && _members.Count > 0) Leader = _members[0];
    }

    /// <summary>중복 접속: 같은 캐릭터의 새 플레이어 개체가 자리를 이어받음 (순서·파티장 유지)</summary>
    public void Replace(Player oldP, Player newP)
    {
        var i = _members.IndexOf(oldP);
        if (i < 0) return;
        _members[i] = newP;
        oldP.Party = null;
        newP.Party = this;
        if (Leader == oldP) Leader = newP;
    }

    public void Send(object msg)
    {
        foreach (var m in _members) m.Session.Send(msg);
    }

    public S2C_PartyState ToState() => new()
    {
        PartyId = Id,
        LeaderId = Leader.CharId,
        Members = _members.Select(m => new PartyMemberInfo
        {
            CharId = m.CharId, Name = m.Name, Level = m.Level, FamilyId = m.FamilyId, Hp = m.Hp, MaxHp = m.MaxHp, MapId = m.Room.MapId,
        }).ToList(),
    };

    public static readonly S2C_PartyState None = new() { PartyId = 0, LeaderId = 0 };
}
