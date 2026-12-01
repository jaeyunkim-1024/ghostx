using System.Collections.Generic;
using MemoryPack;

namespace GhostX.Shared.Net
{
    // 0x01xx 필드·이동, 0x05xx 채팅 (설계 06 §3-4, §3-5 (A)(B)). 좌표는 맵 평면 x,z (m), 높이는 클라가 지형에서 계산.

    public enum EntityKind : byte { Player = 1, Monster = 2, Npc = 3 }

    /// <summary>
    /// Jump = 원작 점프(키 S). 서버는 평면 x·z 만 보고 높이는 클라 연출.
    /// Jump2 = 공중에서 S 한 번 더 = 원작 2단 점프 (중국판 exe 점프 패킷 0xbbd 의 점프 종류 1 — 남에게도 2단으로 보임, 01.Rebuild/03.원작_동작_분석/33-2단_점프.md)
    /// Dash = 방향키 같은 쪽 두 번(0.2초 안) = 원작 대쉬 이동 CA_X_DASH (중국판 exe 이동 패킷 종류 2 → 0x421e70, 달리기 속도 × 2 — QA-25, 01.Rebuild/03.원작_동작_분석/37-조작법_키_대조.md §3)
    /// Climb = 사다리에 매달림 · 오르내림 · 올라서기 (피드백 #37 2026-12-01 — 원작 상태 9 · 0xb · 0xa, 이 동안 공격 · 스킬 없음. 클라 TownController.Ladder 가 잡을 때 알림)
    /// </summary>
    public enum MoveState : byte { Idle = 0, Run = 1, Jump = 2, Jump2 = 3, Dash = 4, Climb = 5 }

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
        /// <summary>장착 명예칭호 (플레이어만, 0 = 없음) — 머리 위 이름표 칭호 줄 (피드백 5 후속, 프로토콜 30)</summary>
        public int TitleId { get; set; }
        /// <summary>입은 의상 아이템 번호 (머리 · 상의 · 하의 · 장갑 · 신발 = 장비 칸 11~15 순서, 0 = 빈 칸) — 겉모습 (2026-11-30, 프로토콜 31)</summary>
        public int[] Costumes { get; set; } = System.Array.Empty<int>();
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
        /// <summary>발 높이 (바닥 + 점프 · 사다리 높이, m) — 서버가 원작 keepout 높이 규칙(WalkArea.IsWalkable(x, z, feetY), 0x68adc0)으로 검사 (QA-T 2026-11-29)</summary>
        public float Y { get; set; }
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
    /// <summary>Whisper = 귓속말, Crew = 크루 채팅 (/g) — 2026-11-28 SOCIAL, 26-거래_친구_마켓_크루.md §3. 모두 Redis 버스 경유, 저장 없음</summary>
    public enum ChatChannel : byte { World = 1, Party = 2, Whisper = 3, Crew = 4 }

    [MemoryPackable]
    public partial class C2S_Chat
    {
        public ChatChannel Channel { get; set; }
        public string Text { get; set; } = "";
        /// <summary>귓속말 받는 캐릭터 이름 (Whisper 만)</summary>
        public string Target { get; set; } = "";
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
        /// <summary>귓속말 받는 캐릭터 (Whisper 만 — 버스를 돈 뒤 보낸 사람·받는 사람에게만 전달)</summary>
        public long TargetId { get; set; }
        public string TargetName { get; set; } = "";
        /// <summary>크루 채팅의 크루 (Crew 만)</summary>
        public long CrewId { get; set; }
        /// <summary>귓속말 머리말: 0 일반 (s_01250) · 1 [친구] (s_01324·s_01326) · 2 [길드] (s_01277·s_01279)</summary>
        public byte WhisperKind { get; set; }
    }

    /// <summary>시스템 알림 (채팅 제한 안내 등)</summary>
    [MemoryPackable]
    public partial class S2C_SystemNotice
    {
        public string Text { get; set; } = "";
        /// <summary>원작 sysmsg 글자색 ARGB (0 = 흰색 −1 과 같게 봄). 원작 예: 0xffffff00 노랑 · 0xffff0000 빨강(실패) — 23-원작_UI_창.md §1-3</summary>
        public uint Color { get; set; }
    }
}
