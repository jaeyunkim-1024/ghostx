using GhostX.Shared.Data;
using GhostX.Shared.Net;

namespace GhostX.GameServer.World;

/// <summary>
/// 맵 하나의 인스턴스 (MVP: 마을 = 상시 룸, 던전 = W8 파티별 인스턴스). AOI = 룸 전체 (설계 §4-2, ★AOI 격자는 나중).
/// 로직 스레드만 만진다.
/// </summary>
public sealed class Room
{
    public MapDef Map { get; }
    public int MapId => Map.Id;
    /// <summary>0 = 마을 상시 룸, 1 이상 = 던전 인스턴스 (맵 정의 + 인스턴스 id 로 구분)</summary>
    public long InstanceId { get; }
    public bool IsInstance => InstanceId != 0;
    public DateTime CreatedAt { get; } = DateTime.UtcNow;
    /// <summary>W9: 보스 처치 후 true (클리어 알림을 한 번만)</summary>
    public bool Cleared { get; set; }
    readonly Dictionary<long, Player> _players = new();
    readonly Dictionary<long, Monster> _monsters = new();

    /// <summary>인스턴스 전용 난수 (시드는 생성 때 로그로 남김 → 재현용)</summary>
    public Random Rng { get; }
    public int Seed { get; }

    public Room(MapDef map, long instanceId = 0, int? seed = null)
    {
        Map = map; InstanceId = instanceId;
        Seed = seed ?? Random.Shared.Next();
        Rng = new Random(Seed);
    }

    public IReadOnlyCollection<Player> Players => _players.Values;
    public int Count => _players.Count;
    public IReadOnlyCollection<Monster> Monsters => _monsters.Values;

    public void Add(Player p) { _players[p.CharId] = p; p.Room = this; }
    public bool Remove(Player p) => _players.Remove(p.CharId);

    /// <summary>바닥 드롭 (dropId → 드롭)</summary>
    public Dictionary<long, Drop> Drops { get; } = new();

    public void AddMonster(Monster m) => _monsters[m.EntityId] = m;
    public bool RemoveMonster(Monster m) => _monsters.Remove(m.EntityId);
    public Monster? FindMonster(long id) => _monsters.TryGetValue(id, out var m) ? m : null;
    public Player? FindPlayer(long id) => _players.TryGetValue(id, out var p) ? p : null;

    /// <summary>EnterMap 에 실을 개체: 준비된 다른 플레이어 + 살아 있는 몬스터</summary>
    public List<EntityInfo> VisibleFor(Player self) =>
        _players.Values.Where(o => o != self && o.Ready).Select(o => o.ToInfo())
            .Concat(_monsters.Values.Where(m => m.Alive).Select(m => m.ToInfo()))
            .ToList();

    /// <summary>룸 안 모두에게 (except 제외)</summary>
    public void Broadcast(object msg, Player? except = null)
    {
        foreach (var p in _players.Values)
            if (p != except) p.Session.Send(msg);
    }

    /// <summary>틱 끝: 움직인 개체(플레이어·몬스터)를 모아 각자에게 (자기 이동은 빼고) 보낸다</summary>
    public void FlushMoves(uint tick)
    {
        List<EntityMove>? moves = null;
        foreach (var p in _players.Values)
            if (p.Dirty) { (moves ??= new List<EntityMove>()).Add(p.ToMove()); p.Dirty = false; }
        foreach (var m in _monsters.Values)
            if (m.Dirty) { (moves ??= new List<EntityMove>()).Add(m.ToMove()); m.Dirty = false; }
        if (moves == null) return;

        foreach (var p in _players.Values)
        {
            var own = moves.Any(x => x.EntityId == p.CharId);
            var list = own ? moves.Where(m => m.EntityId != p.CharId).ToList() : moves;
            if (list.Count > 0) p.Session.Send(new S2C_EntityMoveBatch { ServerTick = tick, Moves = list });
        }
    }
}
