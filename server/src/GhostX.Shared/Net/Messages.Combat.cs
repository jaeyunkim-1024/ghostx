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
        /// <summary>
        /// 기본 공격만: 동작 시작 → 타격 순간(원작 sap atk)까지 ms. 서버가 이만큼 뒤에 판정·데미지를 보냄 (0 = 바로, 최대 700).
        /// 근거: 영상 kFnlcPcfxOk 1:42.217·10:27.200 — 숫자·히트 이펙트가 찌르기 동작 시작 0.167초 뒤(세검 1타 atk) 같은 프레임에 뜸
        /// </summary>
        public ushort HitDelayMs { get; set; }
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
        /// <summary>요괴병기 합체 전(본체가 옆에 떠 있는 상태)</summary>
        NotArmed = 8,
        /// <summary>점프 중(MoveState.Jump · Jump2)에는 스킬 못 씀 — 기본 공격(점프 공격)만 (사용자 결정 2026-11-29, 글리치 방지)</summary>
        InAir = 9,
        /// <summary>사다리에 매달림 · 오르내리는 중(MoveState.Climb) — 원작 상태 9 · 0xb 에서 스킬 · A 키 처리 없음 (피드백 #37, 중국판 exe 0x41f181 · 0x41f6c7)</summary>
        Climbing = 10,
    }

    /// <summary>서버가 스킬을 거부 (본인에게만). 클라는 모션을 끊거나 쿨타임 표시를 되돌림</summary>
    [MemoryPackable]
    public partial class S2C_SkillFail
    {
        public uint Seq { get; set; }
        public int SkillId { get; set; }
        public SkillFailReason Reason { get; set; }
    }

    /// <summary>몬스터 동작 단계 (원작: 대상을 잡으면 MA_WARMODE, 공격은 MA_SIGN_n → MA_ATK_n)</summary>
    public enum MonsterActionKind : byte
    {
        /// <summary>전투 태세 해제 (복귀) → 평소 대기</summary>
        Calm = 0,
        /// <summary>대상을 잡음 → MA_WARMODE 전투 태세</summary>
        WarMode = 1,
        /// <summary>예비 동작 MA_SIGN_n</summary>
        Sign = 2,
        /// <summary>공격 동작 MA_ATK_n (데미지는 동작 안 atk 시각에 DamageBatch 로 따로)</summary>
        Attack = 3,
    }

    /// <summary>몬스터 동작 연출 (룸 전체). 판정은 서버가 원작 타이밍(monster_attacks.csv)으로</summary>
    [MemoryPackable]
    public partial class S2C_MonsterAction
    {
        public long EntityId { get; set; }
        public MonsterActionKind Kind { get; set; }
        /// <summary>Sign·Attack 의 동작 번호 n</summary>
        public byte No { get; set; }
        public long TargetId { get; set; }
        public short Dir { get; set; }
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
        /// <summary>
        /// 띄우기 (원작 데미지 패킷 +0x3d 넉백 플래그 · +0x40 높이 · +0x48 시간 ms — 중국판 exe 0x527c73 → 0x524d50).
        /// 0 = 안 띄움. 클라: MA_KB + 몸 높이 5·H·(u−u²) (최고 1.25H), 체공 중 또 맞으면 시간 연장
        /// </summary>
        public byte KnockHeight { get; set; }
        public ushort KnockMs { get; set; }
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

    /// <summary>
    /// 사망한 본인의 부활 요청 (원작 패킷 0xc85 {부활 아이템 칸, 사용 여부} — 중국판 hmzy.exe 0x4a7340).
    /// UseItem = 가방의 부활의 생령 1개를 써서 그 자리에서 일어남, 아니면 후송 (마을로).
    /// 근거: 01.Rebuild/03.원작_동작_분석/03-몬스터_전투_UI.md §7
    /// </summary>
    [MemoryPackable]
    public partial class C2S_Revive
    {
        public bool UseItem { get; set; }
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
