using System.Collections.Generic;
using MemoryPack;

namespace GhostX.Shared.Net
{
    // 0x00xx 시스템 메시지 (설계 06 §3-4). C2S_* = 클라→서버, S2C_* = 서버→클라.
    // Unity C# 9 이라 record 대신 partial class + 속성. 필드 순서가 직렬화 순서 — 바꾸면 Protocol 버전을 올릴 것.

    /// <summary>접속 직후 첫 메시지. 프로토콜·데이터 버전이 서버와 다르면 Kick</summary>
    [MemoryPackable]
    public partial class C2S_Hello
    {
        public int ProtocolVersion { get; set; }
        /// <summary>GameData.Version (data/*.csv 해시)</summary>
        public string DataVersion { get; set; } = "";
        public string ClientVersion { get; set; } = "";
    }

    [MemoryPackable]
    public partial class S2C_HelloAck
    {
        public int ProtocolVersion { get; set; }
        public string DataVersion { get; set; } = "";
        /// <summary>서버 시각 (Unix ms)</summary>
        public long ServerTime { get; set; }
    }

    /// <summary>API 가 준 입장 티켓 (JWT 30초, 1회용)</summary>
    [MemoryPackable]
    public partial class C2S_Auth
    {
        public string Ticket { get; set; } = "";
    }

    [MemoryPackable]
    public partial class S2C_AuthResult
    {
        public CharacterInfo Character { get; set; } = new CharacterInfo();
        public List<ItemSlotInfo> Items { get; set; } = new List<ItemSlotInfo>();
        public List<SkillInfo> Skills { get; set; } = new List<SkillInfo>();
        public List<QuickslotInfo> Quickslots { get; set; } = new List<QuickslotInfo>();
        /// <summary>스탯 · 명예칭호 (Messages.Equip.cs — migration 010, EQUIP 2026-11-28)</summary>
        public CharEquipInfo Equip { get; set; } = new CharEquipInfo();
    }

    /// <summary>하트비트. 클라가 5초마다, 서버는 바로 Pong. 30초 동안 아무 메시지가 없으면 서버가 끊음</summary>
    [MemoryPackable]
    public partial class C2S_Ping
    {
        public long ClientTime { get; set; }
    }

    [MemoryPackable]
    public partial class S2C_Pong
    {
        public long ClientTime { get; set; }
        public long ServerTime { get; set; }
    }

    /// <summary>서버가 끊기 직전에 이유를 알림</summary>
    [MemoryPackable]
    public partial class S2C_Kick
    {
        public KickReason Reason { get; set; }
        public string Message { get; set; } = "";
    }

    public enum KickReason : byte
    {
        None = 0,
        VersionMismatch = 1,
        BadTicket = 2,
        DuplicateLogin = 3,
        AccountDisabled = 4,
        Timeout = 5,
        Protocol = 6,
        TooManyMessages = 7,
        ServerShutdown = 8,
        Admin = 9,
    }

    // ---- 공용 자료형 ----

    [MemoryPackable]
    public partial class CharacterInfo
    {
        public long CharId { get; set; }
        public string Name { get; set; } = "";
        public byte Gender { get; set; }
        public int AppearanceId { get; set; }
        public short Level { get; set; }
        public long Exp { get; set; }
        public long Gold { get; set; }
        public int Hp { get; set; }
        public int Mp { get; set; }
        public int MapId { get; set; }
        public float PosX { get; set; }
        public float PosZ { get; set; }
        public short Dir { get; set; }
        /// <summary>장착 무기의 요괴병기 계열 (0 = 무기 없음)</summary>
        public int FamilyId { get; set; }
        /// <summary>BP (사냥으로 획득 — PvP 없음)</summary>
        public long Bp { get; set; }
    }

    [MemoryPackable]
    public partial class ItemSlotInfo
    {
        public long ItemUid { get; set; }
        public int ItemId { get; set; }
        /// <summary>0 가방 1 장비 3 요괴병기 창고 (원작 관리 창 petbank — ArmMenuRules.BankContainer)</summary>
        public byte Container { get; set; }
        public short Slot { get; set; }
        public int Count { get; set; }
        public byte Enhance { get; set; }
        /// <summary>큐브에 충전된 요혼 양 (큐브가 아니면 0). 원작 연성 창 "충전: %d/%d"</summary>
        public int Soul { get; set; }
        /// <summary>요괴병기 레벨 (요괴병기만, 0 = 아직 안 정함 → weapon_levels.csv base_level — WeaponExpRules.LevelOf)</summary>
        public short ArmLevel { get; set; }
        /// <summary>요괴병기 이번 레벨에서 쌓인 경험치 (weapon_exp.csv)</summary>
        public long ArmExp { get; set; }
        /// <summary>요괴병기 이름 (원작 관리 창 [이름변경] — 빈 값 = 원래 이름). 프로토콜 18</summary>
        public string ArmName { get; set; } = "";
        /// <summary>요괴병기 스킬 칸 1~8 에 스킬 트리로 배운 스킬 (빈 배열 = 전부 기본, 0 = 그 칸 기본). 21-요괴병기_스킬트리.md · SkillTreeRules.Effective</summary>
        public int[] ArmSkills { get; set; } = System.Array.Empty<int>();
        /// <summary>증폭옥 내구도를 쓴 횟수 (증폭옥만 — 남은 내구도 = 원작 attr 내구도 − 이 값, Rules.JewelRules). 프로토콜 37 · migration 033</summary>
        public int JewelUsed { get; set; }
    }

    [MemoryPackable]
    public partial class SkillInfo
    {
        public int SkillId { get; set; }
        public byte Level { get; set; }
    }
}
