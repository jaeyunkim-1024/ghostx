using System.Collections.Generic;
using MemoryPack;

namespace GhostX.Shared.Net
{
    // 0x03xx 아이템 (설계 06 §3-4, §3-5 (C) 드롭 흐름). 인벤 변경은 DB 성공 뒤에만 클라에 통보한다.

    /// <summary>
    /// 바닥에 떨어진 아이템 상자 (원작 — 중국판 exe 드롭 관리자 0x88f38c, 03-몬스터_전투_UI.md §6-1).
    /// 몬스터 자리(From)에서 튀어나와 착지점(X,Z)에 떨어짐. 착지한 뒤 캐릭터가 0.8 안에 오면 서버가 자동으로 주워 가방에 넣음.
    /// 소유자(막타 파티) 10초 독점 → 이후 아무나, 60초 뒤 사라짐 (리메이크 값 — 원작 서버 값 미확인)
    /// </summary>
    [MemoryPackable]
    public partial class DropInfo
    {
        public long DropId { get; set; }
        public int ItemId { get; set; }
        public int Count { get; set; }
        /// <summary>착지점</summary>
        public float X { get; set; }
        public float Z { get; set; }
        /// <summary>튀어나오는 출발점 (쓰러진 몬스터 자리)</summary>
        public float FromX { get; set; }
        public float FromZ { get; set; }
        /// <summary>떨어뜨린 몬스터 엔티티 (0 = 없음)</summary>
        public long SourceEntityId { get; set; }
        /// <summary>착지까지 남은 ms (0 = 이미 바닥에 있음 — 늦게 들어온 사람은 바로 바닥에 놓음)</summary>
        public int LandMsLeft { get; set; }
        /// <summary>독점 중인 캐릭터 id (빈 목록 = 아무나)</summary>
        public List<long> OwnerIds { get; set; } = new List<long>();
        /// <summary>독점이 풀리기까지 남은 ms (0 = 이미 풀림)</summary>
        public int OwnMsLeft { get; set; }
    }

    [MemoryPackable]
    public partial class S2C_DropSpawn
    {
        public List<DropInfo> Drops { get; set; } = new List<DropInfo>();
    }

    /// <summary>
    /// 상자 없어짐. 원작 통보 모드: 주운 사람 본인 = 캐릭터로 빨려 들어감(모드 2), 그 밖(남이 주움·시간 지남) = 제자리에서 작아짐(모드 1)
    /// </summary>
    [MemoryPackable]
    public partial class S2C_DropDespawn
    {
        public long DropId { get; set; }
        /// <summary>주운 사람 (0 = 시간이 지나 사라짐)</summary>
        public long PickerId { get; set; }
    }

    // 0x0303 C2S_Pickup 은 프로토콜 15 에서 없앰 — 원작은 줍기 키가 없고 가까이 가면 저절로 주워짐 (서버 근접 판정)

    public enum InventoryReason : byte { Pickup = 1, Use = 2, Discard = 3, Equip = 4, Admin = 5, Buy = 6 /* NPC 상점 구입 (프로토콜 16) */, NpcFn = 7 /* NPC 기능 교환·소마·증폭옥·강화 (25-NPC_기능.md) */, Move = 8 /* 가방 칸 끌어 옮기기·나누기·합치기 (31-가방_창.md) */, Sell = 9 /* NPC 상점에 팔기 (피드백 14, 프로토콜 30) */, Sort = 10 /* 가방 정렬 — 칸 재배치 (게시판 #54 · GitHub #15) */, Jewel = 11 /* 증폭옥 요괴병기 슬롯 장착 · 해제 · 내구도 · 사라짐 (GitHub #17, 프로토콜 37) */, Trade = 20, Mail = 21, Market = 22 /* SOCIAL 거래·쪽지·마켓 */, Quest = 30 /* 퀘스트 보상 (22-퀘스트_시스템.md) */, Mission = 31 /* 미션 PERFECT CLEAR 보상 (30-미션_진행.md) */ }

    /// <summary>바뀐 칸 (Count 가 0 이면 그 칸이 비었다는 뜻 — ItemUid 로 지움)</summary>
    [MemoryPackable]
    public partial class S2C_InventoryDelta
    {
        public InventoryReason Reason { get; set; }
        public List<ItemSlotInfo> Changed { get; set; } = new List<ItemSlotInfo>();
        public List<long> Removed { get; set; } = new List<long>();
    }

    /// <summary>가방의 장비를 그 종류의 장비 칸에 (이미 있으면 서로 바꿈)</summary>
    [MemoryPackable]
    public partial class C2S_Equip
    {
        public long ItemUid { get; set; }
    }

    /// <summary>
    /// 데리고 다니는 요괴병기 교체 (원작: userbar 활성 1 + 대기 2칸, 중국판 exe 0x431360 이 패킷 0xfa5 에 1바이트 칸 번호를 실어 보냄 — 확인).
    /// WaitSlot 1·2 = 그 대기 칸과 활성 무기를 맞바꿈, 0 = 돌려 바꾸기(대기1 → 활성, 활성 → 대기2, 대기2 → 대기1 — Space 키, 추정)
    /// </summary>
    [MemoryPackable]
    public partial class C2S_SwapWeapon
    {
        public byte WaitSlot { get; set; }
    }

    /// <summary>가방의 요괴병기를 대기 칸(1·2)에 넣기 (ItemUid 0 = 그 대기 칸을 비워 가방으로). 원작 요괴병기 관리 창(petbank)의 최소 기능</summary>
    [MemoryPackable]
    public partial class C2S_SetWaitWeapon
    {
        public long ItemUid { get; set; }
        public byte WaitSlot { get; set; }
    }

    /// <summary>장비 칸(0 무기 1 방어구 2 장신구) → 가방 빈 칸</summary>
    [MemoryPackable]
    public partial class C2S_Unequip
    {
        public byte EquipSlot { get; set; }
    }

    /// <summary>소비 아이템 사용 (물약)</summary>
    [MemoryPackable]
    public partial class C2S_UseItem
    {
        public long ItemUid { get; set; }
    }

    /// <summary>버리기 (가방 아이템만, Count 개 — 0 이면 전부)</summary>
    [MemoryPackable]
    public partial class C2S_DiscardItem
    {
        public long ItemUid { get; set; }
        public int Count { get; set; }
    }

    [MemoryPackable]
    public partial class S2C_GoldDelta
    {
        public long Delta { get; set; }
        public long Gold { get; set; }
    }

    /// <summary>BP 변동 (몬스터 처치 등). Bp = 바뀐 뒤 총량</summary>
    [MemoryPackable]
    public partial class S2C_BpDelta
    {
        public long Delta { get; set; }
        public long Bp { get; set; }
        /// <summary>준 몬스터 id (처치 보상이면). 0 = 그 밖</summary>
        public int MonsterId { get; set; }
    }

    public enum ItemResultCode : byte
    {
        Ok = 0, NotFound = 1, TooFar = 2, NotOwner = 3, BagFull = 4, Busy = 5, NotEquipment = 6,
        NotUsable = 7, Cooldown = 8, Dead = 9, DbError = 10, BadRequest = 11,
    }

    /// <summary>아이템 요청 실패·안내</summary>
    [MemoryPackable]
    public partial class S2C_ItemResult
    {
        public ItemResultCode Code { get; set; }
        public string Message { get; set; } = "";
    }

    /// <summary>룸에 외형 갱신 (무기를 바꾸면 계열·모션이 바뀜)</summary>
    [MemoryPackable]
    public partial class S2C_EquipChanged
    {
        public long EntityId { get; set; }
        public int WeaponItemId { get; set; }
        public int FamilyId { get; set; }
    }

    /// <summary>
    /// 요괴병기 소환·회수 (원작 Tab). 소환 = 요괴병기 본체(xp)가 사라지고 손에 무기(xa) — 캐릭터 CA_X_ARMS,
    /// 회수 = 반대로 CA_X_PET. 근거: 02.Content/00.Blender/02-무기_부착_분석.md §소환·회수
    /// </summary>
    [MemoryPackable]
    public partial class C2S_SetArmed
    {
        public bool Armed { get; set; }
    }

    /// <summary>룸에 소환 상태 변경 (보낸 사람 포함)</summary>
    [MemoryPackable]
    public partial class S2C_ArmedChanged
    {
        public long EntityId { get; set; }
        public bool Armed { get; set; }
    }

    public enum QuickslotKind : byte { Empty = 0, Skill = 1, Item = 2 }

    [MemoryPackable]
    public partial class QuickslotInfo
    {
        public byte Slot { get; set; }
        public QuickslotKind Kind { get; set; }
        /// <summary>skill_id 또는 item_id</summary>
        public long RefId { get; set; }
    }

    /// <summary>퀵슬롯 저장 (클라 표시용, 서버는 DB 에 저장만). Kind=Empty 면 비움</summary>
    [MemoryPackable]
    public partial class C2S_SetQuickslot
    {
        public byte Slot { get; set; }
        public QuickslotKind Kind { get; set; }
        public long RefId { get; set; }
    }
}
