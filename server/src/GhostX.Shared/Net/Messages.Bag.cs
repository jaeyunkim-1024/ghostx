using MemoryPack;

namespace GhostX.Shared.Net
{
    // 0x0370~0x037F 가방 창 (BAG 2026-11-28). 근거 01.Rebuild/03.원작_동작_분석/31-가방_창.md §4
    // 원작 가방 도움말 s_01475 "개수 분리: Ctrl + 왼클릭으로 빈칸 위에 드래그 / 버리기: 아이템 창 밖으로 드래그" + 끌어 옮기기
    // 원작 패킷 0x2397 {byte 보낸 칸, byte 개수, byte 받는 칸} (중국판 exe 0x712ae0 — 0x716010 에서 부름, 같은 묶음 합치기 0x712900)

    /// <summary>
    /// 가방 칸 끌어 옮기기 (원작 0x2397). 받는 칸이 비었으면 옮김(Count 가 묶음보다 적으면 나누기),
    /// 같은 아이템이고 겹칠 수 있으면 합침(넘치는 만큼은 제자리), 다른 아이템이면 서로 바꿈(나누기는 빈 칸에만 — 원작 s_02061).
    /// 결과 = S2C_InventoryDelta(Reason Move), 실패 = S2C_ItemResult
    /// </summary>
    [MemoryPackable]
    public partial class C2S_BagMove
    {
        public long ItemUid { get; set; }
        /// <summary>받는 가방 칸 (0 ~ BagPlanner.BagSlots−1)</summary>
        public short ToSlot { get; set; }
        /// <summary>옮길 개수 (0 = 묶음 전부)</summary>
        public int Count { get; set; }
    }

    /// <summary>
    /// 가방 정렬 (게시판 #54 · GitHub #15). 원작 = 중국판 [정리] 단추(inven.xml CLEANUP 5666) → 패킷 0x241f 내용 없음(exe 0x71a932) — 가방 전체를 서버가 한 번에 재배치.
    /// 리메이크 = 정렬 방식 2개(사용자 지정): Mode 1 종류별 · 2 수량 내림차순 (Rules.BagSortMode, 규칙 = Rules.BagSortRules).
    /// 결과 = S2C_InventoryDelta(Reason Sort, 자리가 바뀐 칸만), 실패 = S2C_ItemResult. 이미 정렬돼 있으면 아무것도 안 보냄
    /// </summary>
    [MemoryPackable]
    public partial class C2S_BagSort
    {
        public byte Mode { get; set; }
    }

    /// <summary>
    /// 증폭옥 → G 창 요괴병기 슬롯 (원작 한국판 phone_petinfo.xml PETEQUIP1~3, GitHub #17 · 프로토콜 37). 원작 패킷 = 자료 없음(한국판 exe 보호) → 리메이크 메시지.
    /// 가방 증폭옥을 칸 Slot(0~2, −1 = 빈 칸 자동)에 넣음. 그 칸에 다른 증폭옥이 있으면 서로 바꿈(빠진 것은 넣은 증폭옥이 있던 가방 칸으로).
    /// 검사 = Rules.JewelRules.CheckEquip (사용 레벨 범위 · 같은 종류 한 칸). 결과 = S2C_InventoryDelta(Reason Jewel), 실패 = S2C_ItemResult
    /// </summary>
    [MemoryPackable]
    public partial class C2S_JewelEquip
    {
        public long ItemUid { get; set; }
        public sbyte Slot { get; set; } = -1;
    }

    /// <summary>요괴병기 슬롯 칸 Slot(0~2)의 증폭옥을 가방으로 (ToBagSlot −1 = 빈 칸 자동). 결과 = S2C_InventoryDelta(Reason Jewel), 실패 = S2C_ItemResult</summary>
    [MemoryPackable]
    public partial class C2S_JewelUnequip
    {
        public sbyte Slot { get; set; }
        public short ToBagSlot { get; set; } = -1;
    }
}
