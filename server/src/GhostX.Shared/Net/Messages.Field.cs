using System.Collections.Generic;
using MemoryPack;

namespace GhostX.Shared.Net
{
    // 0x01xx 필드·이동, 0x05xx 채팅 (설계 06 §3-4, §3-5 (A)(B)). 좌표는 맵 평면 x,z (m), 높이는 클라가 지형에서 계산.

    public enum EntityKind : byte { Player = 1, Monster = 2, Npc = 3 }

    /// <summary>Jump = 원작 점프(키 S). 서버는 평면 x·z 만 보고 높이는 클라 연출</summary>
    public enum MoveState : byte { Idle = 0, Run = 1, Jump = 2 }

    /// <summary>룸에 보이는 개체 하나 (EnterMap 의 주변 목록, EntitySpawn)</summary>
    [MemoryPackable]
    public partial class EntityInfo
    {
        /// <summary>플레이어 = charId</summary>
        public long EntityId { get; set; }
        public EntityKind Kind { get; set; }
        public string Name { get; set; } = "";
        public byte Gender { get; set; }
        public int AppearanceId { get; set; }
        public short Level { get; set; }
        /// <summary>장착 무기 계열 (외형·모션 선택용)</summary>
        public int FamilyId { get; set; }
        public int WeaponItemId { get; set; }
        public float X { get; set; }
        public float Z { get; set; }
        public short Dir { get; set; }
        public MoveState State { get; set; }
        public int Hp { get; set; }
        public int MaxHp { get; set; }
        /// <summary>몬스터: monsters.csv id (플레이어 0)</summary>
        public int MonsterId { get; set; }
        /// <summary>몬스터 외형 모델 (monsters.csv model, 예 "m00062"). 플레이어는 빈 값</summary>
        public string Model { get; set; } = "";
        /// <summary>죽어 있음 (부활 대기 플레이어 등)</summary>
        public bool Dead { get; set; }
        /// <summary>플레이어: 요괴병기를 손에 든 상태(소환). false = 요괴병기 본체가 옆에서 따라다님 (원작 Tab "Switch state")</summary>
        public bool Armed { get; set; }
    }

    [MemoryPackable]
    public partial class EntityMove
    {
        public long EntityId { get; set; }
        public float X { get; set; }
        public float Z { get; set; }
        public short Dir { get; set; }
        public MoveState State { get; set; }
    }

    /// <summary>맵 입장: 내 개체 + 이미 있는 개체들. 클라는 씬을 다 불러오면 C2S_MapReady</summary>
    [MemoryPackable]
    public partial class S2C_EnterMap
    {
        public int MapId { get; set; }
        public uint ServerTick { get; set; }
        public EntityInfo Self { get; set; } = new EntityInfo();
        public List<EntityInfo> Entities { get; set; } = new List<EntityInfo>();
    }

    /// <summary>
    /// 맵 출구 사용 (원작: 출구 사각형 안에서 D 키 — 화면에 "[D] 들어간다/나간다").
    /// Code = 원작 rangelist 출구 코드 (2000+맵 문 · 1000+맵 걸어 나감). 서버가 위치·대상 맵을 확인하고 S2C_EnterMap, 안 되면 S2C_SystemNotice
    /// </summary>
    [MemoryPackable]
    public partial class C2S_UseExit
    {
        public int Code { get; set; }
    }

    /// <summary>씬 준비 끝 → 서버가 다른 인원에게 나를 Spawn</summary>
    [MemoryPackable]
    public partial class C2S_MapReady
    {
        public int MapId { get; set; }
    }

    [MemoryPackable]
    public partial class S2C_EntitySpawn
    {
        public EntityInfo Entity { get; set; } = new EntityInfo();
    }

    [MemoryPackable]
    public partial class S2C_EntityDespawn
    {
        public long EntityId { get; set; }
    }

    /// <summary>클라 이동 (이동 중 10Hz + 상태가 바뀌는 순간). Seq 는 클라가 1씩 올림</summary>
    [MemoryPackable]
    public partial class C2S_Move
    {
        public uint Seq { get; set; }
        public float X { get; set; }
        public float Z { get; set; }
        public short Dir { get; set; }
        public MoveState State { get; set; }
    }

    /// <summary>틱마다 룸 안에서 움직인 개체만 (본인 제외)</summary>
    [MemoryPackable]
    public partial class S2C_EntityMoveBatch
    {
        public uint ServerTick { get; set; }
        public List<EntityMove> Moves { get; set; } = new List<EntityMove>();
    }

    /// <summary>서버가 이동을 거부 → 이 위치로 되돌림. Seq = 거부된 이동</summary>
    [MemoryPackable]
    public partial class S2C_MoveCorrect
    {
        public uint Seq { get; set; }
        public float X { get; set; }
        public float Z { get; set; }
    }

    // ---- 0x05xx 채팅 ----

    /// <summary>World = 서버 전체, Party = 파티 (W8). DB 에 저장하지 않음</summary>
    public enum ChatChannel : byte { World = 1, Party = 2 }

    [MemoryPackable]
    public partial class C2S_Chat
    {
        public ChatChannel Channel { get; set; }
        public string Text { get; set; } = "";
    }

    [MemoryPackable]
    public partial class S2C_ChatBroadcast
    {
        public ChatChannel Channel { get; set; }
        public long SenderId { get; set; }
        public string SenderName { get; set; } = "";
        public string Text { get; set; } = "";
        /// <summary>Unix ms</summary>
        public long Time { get; set; }
    }

    /// <summary>시스템 알림 (채팅 제한 안내 등)</summary>
    [MemoryPackable]
    public partial class S2C_SystemNotice
    {
        public string Text { get; set; } = "";
    }
}
