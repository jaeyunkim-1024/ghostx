using GhostX.Shared.Net;

namespace GhostX.GameServer.World;

/// <summary>
/// 바닥 드롭 (설계 06 §3-5 (C)·§6-6): 막타 친 파티 소유 10초 → 이후 아무나, 60초 뒤 사라짐. 파티원 각자 따로 굴리지 않음(1회).
/// 로직 스레드만 만진다.
/// </summary>
public sealed class Drop
{
    public static readonly TimeSpan OwnTime = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan LifeTime = TimeSpan.FromSeconds(60);
    static long s_seq;

    public long DropId { get; } = Interlocked.Increment(ref s_seq);
    public int ItemId { get; init; }
    public int Count { get; init; }
    public float X { get; init; }
    public float Z { get; init; }
    /// <summary>독점 캐릭터 (막타 파티 전원, 솔로면 본인)</summary>
    public HashSet<long> Owners { get; init; } = new();
    public DateTime OwnUntil { get; set; }
    public DateTime ExpireAt { get; set; }
    /// <summary>드롭한 몬스터 (item_log.ref)</summary>
    public int SourceMonsterId { get; init; }
    /// <summary>줍기 DB 작업 중인 플레이어 (그동안 남이 못 주움)</summary>
    public long PendingBy { get; set; }

    public bool CanTake(long charId, DateTime now) => now >= OwnUntil || Owners.Contains(charId);

    public DropInfo ToInfo(DateTime now) => new()
    {
        DropId = DropId, ItemId = ItemId, Count = Count, X = X, Z = Z,
        OwnerIds = now < OwnUntil ? Owners.ToList() : new List<long>(),
        OwnMsLeft = now < OwnUntil ? (int)(OwnUntil - now).TotalMilliseconds : 0,
    };
}

/// <summary>
/// 운영값 (관리자 대시보드 live_override → W14 가 읽어 넣음). 키 규칙은 관리자 트랙과 같음:
/// drop.mult, drop.{몬스터}.g{그룹}, gold.mult, exp.mult, respawn.mult, respawn.{몬스터}. 기본 = 원본 CSV 그대로.
/// 로직 스레드에서만 읽고 쓴다.
/// </summary>
public sealed class RuntimeSettings
{
    public float DropMult { get; set; } = 1f;
    public float GoldMult { get; set; } = 1f;
    public float ExpMult { get; set; } = 1f;
    public float RespawnMult { get; set; } = 1f;
    /// <summary>(몬스터 id, 드롭 그룹) → 그 그룹 chance (CSV 대신 이 값, 그 위에 DropMult 가 곱해짐)</summary>
    public Dictionary<(int Monster, int Group), float> DropGroupChance { get; } = new();
    /// <summary>몬스터 id → 리스폰 초 (CSV 대신 이 값, 그 위에 RespawnMult 가 곱해짐)</summary>
    public Dictionary<int, float> RespawnSeconds { get; } = new();

    public void Reset()
    {
        DropMult = GoldMult = ExpMult = RespawnMult = 1f;
        DropGroupChance.Clear();
        RespawnSeconds.Clear();
    }

    /// <summary>live_override 한 줄 적용. 모르는 키면 false</summary>
    public bool Apply(string key, double value)
    {
        var v = (float)value;
        switch (key)
        {
            case "drop.mult": DropMult = v; return true;
            case "gold.mult": GoldMult = v; return true;
            case "exp.mult": ExpMult = v; return true;
            case "respawn.mult": RespawnMult = v; return true;
        }
        var parts = key.Split('.');
        if (parts.Length == 3 && parts[0] == "drop" && int.TryParse(parts[1], out var mon) && parts[2].Length > 1 && parts[2][0] == 'g'
            && int.TryParse(parts[2].Substring(1), out var g))
        {
            DropGroupChance[(mon, g)] = v; return true;
        }
        if (parts.Length == 2 && parts[0] == "respawn" && int.TryParse(parts[1], out var rm))
        {
            RespawnSeconds[rm] = v; return true;
        }
        return false;
    }

    /// <summary>설계 06 §4-8 적용 순서: CSV → live_override(몬스터별) → 전체 배율</summary>
    public float RespawnFor(int monsterId, float csvSeconds) =>
        (RespawnSeconds.TryGetValue(monsterId, out var s) ? s : csvSeconds) * RespawnMult;
}
