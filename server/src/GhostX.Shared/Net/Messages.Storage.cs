using System.Collections.Generic;
using MemoryPack;

namespace GhostX.Shared.Net
{
    // 0x0720~ NPC [창고] · [창고확장] · [가방확장] (히파히파 14 · 꾼상 20 · X-S 32 · 앨런 45). 근거 01.Rebuild/03.원작_동작_분석/25-NPC_기능.md §창고
    // 캐릭터 창고 = character_item container 2 (slot 0~89), 열린 칸 = character.storage_slots (migration 012)

    /// <summary>[창고] 열기 (원작 기능 0xc → 0x23a3). Code = 그 NPC 대화 선택지 번호</summary>
    [MemoryPackable]
    public partial class C2S_StorageOpen
    {
        public int NpcId { get; set; }
        public int Code { get; set; }
    }

    /// <summary>
    /// 원작 0x23a4: 0 = 창고·가방 함께 열기 + ui_eft_06 · −3 = 계약 안 함 → 확인 "창고를 계약하는데, 150원이 필요합니다. 계약하시겠습니까?"(s_01988) ·
    /// 그 밖 "#0x00000025 Error 코드 %d"(s_01989). 0 이면 Slots·Items 채움
    /// </summary>
    [MemoryPackable]
    public partial class S2C_StorageInfo
    {
        public const sbyte NoContract = -3;
        public sbyte Code { get; set; }
        public int NpcId { get; set; }
        /// <summary>열린 칸 수 (계약 30 → 확장 최대 45)</summary>
        public byte Slots { get; set; }
        public List<ItemSlotInfo> Items { get; set; } = new List<ItemSlotInfo>();
    }

    /// <summary>창고 계약 (원작 0x23a5, 150원)</summary>
    [MemoryPackable]
    public partial class C2S_StorageContract
    {
        public int NpcId { get; set; }
        public int Code { get; set; }
    }

    /// <summary>
    /// 가방 ↔ 창고 (원작 0x23a1 {1 가방→창고 / 2 창고→가방, 칸, 칸} — 묶음째, 개수 창 없음). ToSlot −1 = 오른쪽 클릭 자동 자리(같은 묶음 → 빈 칸, 원작 0x799400·0x717f80)
    /// </summary>
    [MemoryPackable]
    public partial class C2S_StorageMove
    {
        public int NpcId { get; set; }
        public long ItemUid { get; set; }
        /// <summary>true = 가방 → 창고, false = 창고 → 가방</summary>
        public bool ToStorage { get; set; }
        public short ToSlot { get; set; } = -1;
    }

    /// <summary>
    /// 창고 정렬 (GitHub #18 · 게시판 #56, 프로토콜 37). 원작: 한국판 bank.xml 에 정렬 없음, 중국판 bank.xml [정리] ID_BANK_BTN_CLEANUP 8893(303,342) — 패킷 자료 없음.
    /// 리메이크 = 가방 정렬과 같은 규칙(Rules.BagSortRules, Mode 1 종류별 · 2 수량순)으로 창고 전체를 서버가 재배치. 창고를 연 NPC 옆에서만.
    /// 결과 = S2C_StorageResult(Op 5 OpSort)
    /// </summary>
    [MemoryPackable]
    public partial class C2S_StorageSort
    {
        public int NpcId { get; set; }
        public byte Mode { get; set; }
    }

    /// <summary>[창고확장] (원작 기능 0x15 → 확인 s_01398~s_01400 → 0x23b3) · [가방확장] (기능 0x16 → 확인 s_01402·s_01403 → 0x2417)</summary>
    [MemoryPackable]
    public partial class C2S_NpcExpand
    {
        public int NpcId { get; set; }
        public int Code { get; set; }
        /// <summary>true = 가방, false = 창고</summary>
        public bool Bag { get; set; }
    }

    /// <summary>
    /// 창고·계약·확장 결과. Op: 1 계약(원작 0x23a6: 0 "창고 이용 자격을 획득하였습니다." s_01588 · −4 "소지 금액이 부족합니다." s_01589) ·
    /// 2 넣기·빼기(0x23a2: −120 s_00146, 자리 없음 "옮길 공간이 부족합니다." s_01407) ·
    /// 3 창고 확장(0x23b4: 0 "창고 확장 완료." s_01990 · −1 "돈이 모자랍니다." s_02081 · −2 "더 이상 확장이 불가능 합니다." s_01992 · 그 밖 "창고 확장에러 #%d" s_01993) ·
    /// 4 가방 확장(0x2418: −1 s_02081 · −2 "더이상 확장이 불가능합니다." s_01557) ·
    /// 5 창고 정렬(GitHub #18 — 원작 한국판 bank.xml 엔 없음, 중국판 [정리] CLEANUP 8893. Changed = 자리가 바뀐 창고 칸만, 이미 정렬됐으면 Ok + 빈 목록)
    /// </summary>
    [MemoryPackable]
    public partial class S2C_StorageResult
    {
        public const byte OpContract = 1, OpMove = 2, OpExpand = 3, OpBagExpand = 4, OpSort = 5;
        public const sbyte NoGold = -1, Max = -2, NoContractGold = -4, NoRoom = -7;
        public byte Op { get; set; }
        public sbyte Code { get; set; }
        public byte Slots { get; set; }
        public long Gold { get; set; }
        /// <summary>넣기·빼기로 바뀐 아이템 (Container 0 가방 / 2 창고). 빈 칸은 Removed</summary>
        public List<ItemSlotInfo> Changed { get; set; } = new List<ItemSlotInfo>();
        public List<long> Removed { get; set; } = new List<long>();
    }
}
