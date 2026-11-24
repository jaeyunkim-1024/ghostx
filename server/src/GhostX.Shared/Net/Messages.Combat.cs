using System.Collections.Generic;
using MemoryPack;

namespace GhostX.Shared.Net
{
    // 0x02xx 전투 (설계 06 §3-4, §3-5 (C)). 클라는 공격 모션을 먼저 재생하고, 판정·난수·기록은 서버만.

    /// <summary>스킬 사용. 단일 스킬은 TargetId, 원형 스킬은 0 (시전자 주변)</summary>
    [MemoryPackable]
    public partial class C2S_UseSkill
    {
        public uint Seq { get; set; }
        public int SkillId { get; set; }
        public long TargetId { get; set; }
        public short Dir { get; set; }
    }

    public enum SkillFailReason : byte
    {
        Unknown = 0,
        NoSkill = 1,
        Cooldown = 2,
        NoMp = 3,
        OutOfRange = 4,
        NoTarget = 5,
        Dead = 6,
        NotReady = 7,
    }

    /// <summary>서버가 스킬을 거부 (본인에게만). 클라는 모션을 끊거나 쿨타임 표시를 되돌림</summary>
    [MemoryPackable]
    public partial class S2C_SkillFail
    {
        public uint Seq { get; set; }
        public int SkillId { get; set; }
        public SkillFailReason Reason { get; set; }
    }

    /// <summary>시전 연출 (룸 전체, 시전자 본인 포함 — 본인은 이미 재생했으면 무시)</summary>
    [MemoryPackable]
    public partial class S2C_SkillCast
    {
        public long CasterId { get; set; }
        public int SkillId { get; set; }
        public long TargetId { get; set; }
        public short Dir { get; set; }
        public float X { get; set; }
        public float Z { get; set; }
    }

    [MemoryPackable]
    public partial class DamageHit
    {
        public long TargetId { get; set; }
        public int Damage { get; set; }
        public bool Crit { get; set; }
        /// <summary>맞은 뒤 남은 HP</summary>
        public int Hp { get; set; }
        public int MaxHp { get; set; }
    }

    /// <summary>피해 목록 (룸 전체). SkillId 0 = 몬스터 기본 공격</summary>
    [MemoryPackable]
    public partial class S2C_DamageBatch
    {
        public uint ServerTick { get; set; }
        public long SourceId { get; set; }
        public int SkillId { get; set; }
        public List<DamageHit> Hits { get; set; } = new List<DamageHit>();
    }

    [MemoryPackable]
    public partial class S2C_EntityDie
    {
        public long EntityId { get; set; }
        public long KillerId { get; set; }
    }

    /// <summary>사망한 본인이 부활 요청. ToTown = 마을로, 아니면 지금 맵 입구(던전 입구) — 설계 §6-4: HP 50%</summary>
    [MemoryPackable]
    public partial class C2S_Revive
    {
        public bool ToTown { get; set; }
    }

    /// <summary>같은 맵에서 부활 (룸 전체). 마을로 부활하면 대신 S2C_EnterMap</summary>
    [MemoryPackable]
    public partial class S2C_Respawn
    {
        public long EntityId { get; set; }
        public float X { get; set; }
        public float Z { get; set; }
        public int Hp { get; set; }
        public int MaxHp { get; set; }
    }

    /// <summary>경험치 획득 (본인). Exp = 현재 레벨에서 쌓인 양</summary>
    [MemoryPackable]
    public partial class S2C_ExpGain
    {
        public int Gained { get; set; }
        public long Exp { get; set; }
        public short Level { get; set; }
        /// <summary>다음 레벨까지 필요량 (만렙이면 0)</summary>
        public long Need { get; set; }
    }

    /// <summary>레벨업 (룸 전체 — 연출·머리 위 레벨 갱신)</summary>
    [MemoryPackable]
    public partial class S2C_LevelUp
    {
        public long EntityId { get; set; }
        public short Level { get; set; }
        public int Hp { get; set; }
        public int MaxHp { get; set; }
        public int Mp { get; set; }
        public int MaxMp { get; set; }
    }

    /// <summary>범위 공격 예고 (바닥 표시). DelayMs 뒤에 그 자리를 친다 — 설계 §6-3 보스 내려찍기 1.5초 전</summary>
    [MemoryPackable]
    public partial class S2C_SkillWarning
    {
        public long CasterId { get; set; }
        public int SkillId { get; set; }
        public float X { get; set; }
        public float Z { get; set; }
        public float Radius { get; set; }
        public int DelayMs { get; set; }
    }

    /// <summary>내 HP·MP (스킬 MP 소모·자연 회복 때, 본인에게만)</summary>
    [MemoryPackable]
    public partial class S2C_SelfStats
    {
        public int Hp { get; set; }
        public int MaxHp { get; set; }
        public int Mp { get; set; }
        public int MaxMp { get; set; }
    }
}
