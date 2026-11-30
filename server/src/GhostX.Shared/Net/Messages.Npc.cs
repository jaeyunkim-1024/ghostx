using MemoryPack;

namespace GhostX.Shared.Net
{
    // 0x07xx NPC 상점 (원작 shop.xml). 근거 01.Rebuild/03.원작_동작_분석/15-NPC_제노바.md
    // NPC 배치·대사는 정적 데이터(npcs.csv·npc_dialogs.csv)라 패킷이 없음 — 클라가 같은 표로 그리고, 서버는 구입 때 거리·품목을 확인.

    /// <summary>NPC 상점에서 사기. Code = 그 NPC 대사 선택지 번호(상점·BP상점), Count = 개수(1 ~ 묶음 크기)</summary>
    [MemoryPackable]
    public partial class C2S_ShopBuy
    {
        public int NpcId { get; set; }
        public int Code { get; set; }
        public int ItemId { get; set; }
        public int Count { get; set; }
    }

    /// <summary>
    /// 구입 결과 = 원작 결과 코드 그대로 (중국판 exe 0x5a7990): 0 성공 "아이템을 구입했습니다." + ui_shop_01,
    /// −6 "빈 슬롯에만 넣을 수 있습니다."(가방 칸 부족), −10 "소지금이 부족합니다.", −11 "BP가 모자랍니다.", 그 밖 "#0x00000029 Error 코드 %d".
    /// 리메이크 전용 실패(거리·품목·바쁨·DB)는 원작에 없는 음수 코드 — 클라는 원작처럼 Error 코드 문구로 보여 줌
    /// </summary>
    /// <summary>
    /// 가방 아이템을 상점 NPC 에게 팔기 (피드백 14, 2026-11-30 사용자 요청 — 원작에도 팔기 있음: 결과 0x5a7e80 "아이템을 팔았습니다." s_02065).
    /// 판매가 = 원작 상점가(items.csv price) ÷ 2 (사용자 결정 — 원작 판매가는 서버 값이라 자료 없음). 값 0 인 아이템은 못 팖. 받는 돈 = 원
    /// </summary>
    [MemoryPackable]
    public partial class C2S_ShopSell
    {
        public int NpcId { get; set; }
        /// <summary>그 NPC 의 [상점]/[BP상점] 선택지 번호 (상점 창을 연 선택지)</summary>
        public int Code { get; set; }
        public long ItemUid { get; set; }
        /// <summary>팔 개수 (1 ~ 그 칸 개수)</summary>
        public int Count { get; set; }
    }

    public enum ShopResultCode : sbyte
    {
        Ok = 0,
        BagFull = -6,
        NoGold = -10,
        NoBp = -11,
        // 아래는 원작 표에 없는 리메이크 사유 (원작 클라라면 "Error 코드 %d")
        TooFar = -20,
        NotSold = -21,
        BadCount = -22,
        Busy = -23,
        Dead = -24,
        DbError = -25,
        /// <summary>팔 수 없는 아이템 (값 0 · 요괴병기 · 퀘스트 등 — 피드백 14)</summary>
        CantSell = -26,
    }

    /// <summary>구입 결과. 성공이면 같은 때 S2C_InventoryDelta(Buy) 와 돈/BP 가 바뀐 값이 옴</summary>
    [MemoryPackable]
    public partial class S2C_ShopResult
    {
        public ShopResultCode Code { get; set; }
        public int NpcId { get; set; }
        public int ItemId { get; set; }
        public int Count { get; set; }
        /// <summary>구입 뒤 소지금(원)·BP</summary>
        public long Gold { get; set; }
        public long Bp { get; set; }
        /// <summary>팔기 결과 (true) · 구입 결과 (false) — 피드백 14, 프로토콜 30</summary>
        public bool Sell { get; set; }
    }
}
