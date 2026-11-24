using GhostX.GameServer.Net;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;

namespace GhostX.GameServer.World;

/// <summary>룸 안의 플레이어 개체. 로직 스레드만 읽고 쓴다.</summary>
public sealed class Player
{
    public GameSession Session { get; }
    public long CharId { get; }
    public string Name { get; }
    public byte Gender { get; }
    public int AppearanceId { get; }
    public short Level { get; set; }
    public int FamilyId { get; set; }
    public int WeaponItemId { get; set; }
    public int Hp { get; set; }
    public int MaxHp { get; set; }
    public int Mp { get; set; }
    public int MaxMp { get; set; }
    /// <summary>현재 레벨에서 쌓인 경험치 (ExpRules)</summary>
    public long Exp { get; set; }
    /// <summary>최종 전투 스탯 (StatCalc, 레벨업·장비 변경 때 다시 계산)</summary>
    public PlayerStats Stats { get; set; } = new PlayerStats();
    /// <summary>장착 중인 아이템 id (무기·방어구·장신구) — 스탯 계산용. 장비 변경은 W10</summary>
    public List<int> Equipped { get; } = new();
    /// <summary>배운 스킬 id</summary>
    public HashSet<int> Skills { get; } = new();
    /// <summary>스킬별 다음 사용 가능 시각</summary>
    public Dictionary<int, DateTime> NextSkillAt { get; } = new();
    public bool Dead { get; set; }
    /// <summary>마지막으로 때리거나 맞은 시각 (비전투 5초 뒤 자연 회복)</summary>
    public DateTime LastCombatAt { get; set; } = DateTime.MinValue;
    /// <summary>m/s (기본 × 계열 배율)</summary>
    public float MoveSpeed { get; set; }

    public Room Room { get; set; } = null!;
    /// <summary>들어가 있는 파티 (없으면 null)</summary>
    public Party? Party { get; set; }
    public float X { get; set; }
    public float Z { get; set; }
    public short Dir { get; set; }
    public MoveState State { get; set; }

    /// <summary>C2S_MapReady 를 받았는지. 받기 전에는 남에게 안 보이고 이동도 무시</summary>
    public bool Ready { get; set; }
    /// <summary>이번 틱에 움직였는지 (MoveBatch 대상)</summary>
    public bool Dirty { get; set; }
    public DateTime LastMoveAt { get; set; } = DateTime.UtcNow;
    public DateTime JoinedAt { get; } = DateTime.UtcNow;

    /// <summary>채팅 속도 제한 (토큰 버킷: 최대 3개, 1초에 1개 충전)</summary>
    public double ChatTokens { get; set; } = 3;
    public DateTime ChatRefillAt { get; set; } = DateTime.UtcNow;

    public Player(GameSession session, CharacterInfo c)
    {
        Session = session;
        CharId = c.CharId;
        Name = c.Name;
        Gender = c.Gender;
        AppearanceId = c.AppearanceId;
        Level = c.Level;
        FamilyId = c.FamilyId;
        Hp = c.Hp;
        Mp = c.Mp;
        Exp = c.Exp;
        X = c.PosX;
        Z = c.PosZ;
        Dir = c.Dir;
    }

    public EntityInfo ToInfo() => new()
    {
        EntityId = CharId, Kind = EntityKind.Player, Name = Name, Gender = Gender, AppearanceId = AppearanceId,
        Level = Level, FamilyId = FamilyId, WeaponItemId = WeaponItemId, X = X, Z = Z, Dir = Dir, State = State,
        Hp = Hp, MaxHp = MaxHp, Dead = Dead,
    };

    public EntityMove ToMove() => new() { EntityId = CharId, X = X, Z = Z, Dir = Dir, State = State };
}
