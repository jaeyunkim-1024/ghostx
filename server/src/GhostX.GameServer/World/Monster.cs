using GhostX.Shared.Data;
using GhostX.Shared.Net;

namespace GhostX.GameServer.World;

/// <summary>
/// 던전 몬스터 (설계 06 §6-3). 로직 스레드만 만진다.
/// FSM: Idle(스폰 지점 대기) → Chase(어그로 범위 안 플레이어 추적) → 사거리 안이면 공격 주기마다 기본 공격
///      → 스폰 지점에서 너무 멀어지면 Return(복귀·HP 회복) → Dead → respawn 초 뒤 다시 (0 이면 없음)
/// </summary>
public sealed class Monster
{
    /// <summary>플레이어 개체 id(charId)와 겹치지 않는 대역</summary>
    public const long IdBase = 1L << 40;
    static long s_seq;

    public enum Phase { Idle, Chase, Return, Dead }

    public long EntityId { get; } = IdBase + Interlocked.Increment(ref s_seq);
    public MonsterDef Def { get; }
    public SpawnDef? Spawn { get; }
    public Room Room { get; }

    public float HomeX { get; set; }
    public float HomeZ { get; set; }
    public float X { get; set; }
    public float Z { get; set; }
    public short Dir { get; set; }
    public MoveState State { get; set; }
    public bool Dirty { get; set; }

    public int Hp { get; set; }
    public int MaxHp { get; set; }
    public Phase AiPhase { get; set; } = Phase.Idle;
    public long TargetId { get; set; }
    public DateTime NextAttackAt { get; set; }
    public DateTime RespawnAt { get; set; }
    /// <summary>
    /// 띄워진 동안(스킬 띄우기 — skill_knock.csv) 이 시각까지 움직이지도 때리지도 않음.
    /// 원작 클라는 이 동안 MA_KB + 공중(exe 0x524d50). 서버 쪽 규칙은 원작 자료 없음 — 공중에선 행동 못 함 (추정)
    /// </summary>
    public DateTime AirborneUntil { get; set; }
    /// <summary>띄우기 남은 시간 계산용 (원작 체공 중 재피격 연장 r = T − r/3 를 서버에서도 같게)</summary>
    public DateTime AirborneFrom { get; set; }

    /// <summary>위협 (플레이어 charId → 준 피해). 가장 큰 쪽을 쫓는다</summary>
    public Dictionary<long, double> Threat { get; } = new();

    // 원작 공격 순서 (monster_attacks.csv): 예비 동작 SIGN → 공격 동작 ATK → atk 시각에 데미지
    public enum Swing { None, Sign, Attack }
    public Swing SwingPhase { get; set; }
    public MonsterAttackDef? SwingDef { get; set; }
    public long SwingTargetId { get; set; }
    public DateTime SwingPhaseEndAt { get; set; }
    /// <summary>공격 동작 시작 시각 (Hits 는 이 시각 기준 초)</summary>
    public DateTime SwingAttackAt { get; set; }
    /// <summary>이미 처리한 타 수</summary>
    public int SwingHitsDone { get; set; }

    public void ClearSwing()
    {
        SwingPhase = Swing.None; SwingDef = null; SwingTargetId = 0; SwingHitsDone = 0;
    }

    // 보스 패턴 (스킬 3901 내려찍기)
    public DateTime NextPatternAt { get; set; }
    public bool PatternPending { get; set; }
    public DateTime PatternHitAt { get; set; }
    public float PatternX { get; set; }
    public float PatternZ { get; set; }

    public Monster(MonsterDef def, SpawnDef? spawn, Room room, float x, float z, int maxHp)
    {
        Def = def; Spawn = spawn; Room = room;
        HomeX = X = x; HomeZ = Z = z;
        MaxHp = Hp = Math.Max(1, maxHp);
    }

    public bool Alive => AiPhase != Phase.Dead;

    /// <summary>스폰 지점에서 이만큼 넘게 끌려가면 복귀 (임시: 어그로 범위 × 2.5, 최소 20m — 원작 값 미확인)</summary>
    public float LeashRange => Math.Max(20f, Def.AggroRange * 2.5f);

    public EntityInfo ToInfo() => new()
    {
        EntityId = EntityId, Kind = EntityKind.Monster, Name = Def.Name, Level = (short)Def.Level,
        X = X, Z = Z, Dir = Dir, State = State, Hp = Hp, MaxHp = MaxHp,
        MonsterId = Def.Id, Model = Def.Model, Dead = !Alive,
    };

    public EntityMove ToMove() => new() { EntityId = EntityId, X = X, Z = Z, Dir = Dir, State = State };
}
