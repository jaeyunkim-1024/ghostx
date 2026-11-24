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

    public Room(MapDef map, long instanceId = 0) { Map = map; InstanceId = instanceId; }

    public IReadOnlyCollection<Player> Players => _players.Values;
    public int Count => _players.Count;

    public void Add(Player p) { _players[p.CharId] = p; p.Room = this; }
    public bool Remove(Player p) => _players.Remove(p.CharId);

    /// <summary>룸 안 모두에게 (except 제외)</summary>
    public void Broadcast(object msg, Player? except = null)
    {
        foreach (var p in _players.Values)
            if (p != except) p.Session.Send(msg);
    }

    /// <summary>틱 끝: 움직인 개체를 모아 각자에게 (자기 이동은 빼고) 보낸다</summary>
    public void FlushMoves(uint tick)
    {
        List<Player>? moved = null;
        foreach (var p in _players.Values)
            if (p.Dirty) { (moved ??= new List<Player>()).Add(p); p.Dirty = false; }
        if (moved == null) return;

        var all = moved.Select(m => m.ToMove()).ToList();
        foreach (var p in _players.Values)
        {
            var list = moved.Contains(p) ? all.Where(m => m.EntityId != p.CharId).ToList() : all;
            if (list.Count > 0) p.Session.Send(new S2C_EntityMoveBatch { ServerTick = tick, Moves = list });
        }
    }
}
