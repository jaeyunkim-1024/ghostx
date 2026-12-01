using System.Collections.Generic;
using MemoryPack;

namespace GhostX.Shared.Net
{
    // 0x0710~0x073F NPC 기능 (교환·소마·증폭옥·아이템 강화·치유·창고·가방확장). 근거 01.Rebuild/03.원작_동작_분석/25-NPC_기능.md
    // 모든 요청은 NPC 번호(+ 대화 선택지 번호)를 실어 서버가 같은 맵·거리·그 NPC 의 그 기능·보이는 레벨을 다시 확인한다 (상점과 같은 규칙).
    // 결과 코드: 원작 값이 있으면 원작 그대로, 원작에 없는 리메이크 사유는 −20 아래 공통 값 (NpcFnCode).

    /// <summary>리메이크 공통 실패 사유 (원작 결과 표에 없는 것 — 원작 클라라면 "Error 코드 %d" 류로 보임)</summary>
    public static class NpcFnCode
    {
        public const sbyte Ok = 0;
        public const sbyte TooFar = -20;      // NPC 에서 너무 멂 · 다른 맵
        public const sbyte NoFunction = -21;  // 그 NPC 에 그 기능 선택지가 없음 · 지금 레벨에 안 보임
        public const sbyte BadRequest = -22;  // 칸·번호가 잘못됨
        public const sbyte Busy = -23;        // 다른 가방 작업 중
        public const sbyte Dead = -24;
        public const sbyte DbError = -25;
        public const sbyte NotReady = -26;    // 아이템 표에 아직 없는 원작 아이템 (아이템 변환기 대기)
        public const sbyte Level = -27;       // 레벨 조건 (원작은 클라가 먼저 막음)
        public const sbyte Decision = -40;    // 원작 숫자 없음 — 사용자 결정 뒤 구현 (25 문서 결정 필요)
    }

    // ------------------------------------------------------------------ 교환 (원작 [아이템교환] %s, 요청 0x2431 · 결과 0x2432)

    /// <summary>교환 1회 (원작 0x2431 {int NPC, int key} — 개수 입력 없음)</summary>
    [MemoryPackable]
    public partial class C2S_NpcExchange
    {
        public int NpcId { get; set; }
        public int Key { get; set; }
    }

    /// <summary>원작 0x2432: 0 "아이템을 교환하였습니다."(s_02057) · −2 "아이템이 부족하여 교환할 수 없습니다."(s_00174) · −5 "가방공간이 부족하여 교환할 수 없습니다."(s_02058) · 그 밖 "교환실패. 에러코드 %d"(s_02059)</summary>
    [MemoryPackable]
    public partial class S2C_NpcExchangeResult
    {
        public const sbyte NoItem = -2, BagFull = -5;
        public sbyte Code { get; set; }
        public int NpcId { get; set; }
        public int Key { get; set; }
    }

    // ------------------------------------------------------------------ 소마 (분리 = X-1 [소마분리] 기능 0xf, 결합 = 가방에서)

    /// <summary>분리 창에 옷을 올리면 붙은 소마·비용 문의 (원작 0x2399 {위치, 칸} → 0x239a {위치, 칸, int 값}, 비용 = 값 ÷ 4)</summary>
    [MemoryPackable]
    public partial class C2S_SomaQuery
    {
        public int NpcId { get; set; }
        public long ItemUid { get; set; }
    }

    [MemoryPackable]
    public partial class S2C_SomaInfo
    {
        public long ItemUid { get; set; }
        /// <summary>붙은 소마 (0 = 없음)</summary>
        public int SomaItemId { get; set; }
        /// <summary>분리 비용 (원)</summary>
        public long Cost { get; set; }
    }

    /// <summary>소마 분리 (원작 0x2447 {int NPC, 0, 위치, 0, 칸}). Code = 그 NPC 대화 선택지 번호 ([소마분리])</summary>
    [MemoryPackable]
    public partial class C2S_SomaDetach
    {
        public int NpcId { get; set; }
        public int Code { get; set; }
        public long ItemUid { get; set; }
    }

    /// <summary>소마 결합 (원작 가방에서 소마를 옷 위로 → 확인 s_01489/s_01490 → 0x2445). 이미 붙은 소마는 사라짐 (원작 s_01490)</summary>
    [MemoryPackable]
    public partial class C2S_SomaAttach
    {
        public long SomaUid { get; set; }
        public long ClothUid { get; set; }
    }

    /// <summary>
    /// Detach = true: 원작 0x2448 — 0 "%s가\n추출 되었습니다."(s_02074) + ui_perfect_clear + ui_detach_soma · −3 "인벤토리에 공간이 없습니다."(s_02010) · −10 "돈이 모자랍니다."(s_02081) · 그 밖 "Error Code: %d".
    /// Detach = false: 원작 0x2446 — 0 "%s에\n%s이(가)\n결합되었습니다."(s_02070) + ask_3_0_0 · −13 소마 레벨이 높음(s_02071) · 그 밖 "소마가 결합에 실패하였습니다."(s_02073)
    /// </summary>
    [MemoryPackable]
    public partial class S2C_SomaResult
    {
        public const sbyte BagFull = -3, NoGold = -10, LevelHigh = -13;
        public bool Detach { get; set; }
        public sbyte Code { get; set; }
        public long ClothUid { get; set; }
        public int ClothItemId { get; set; }
        public int SomaItemId { get; set; }
        public long Gold { get; set; }
    }

    // ------------------------------------------------------------------ 증폭옥 생성 (한국판 전용 makejewel.xml — 원작 패킷 못 찾음)

    /// <summary>증폭옥 생성. JewelId = jewels.csv id(하급 번호), CatalystItemId = 촉매(250000101~104, 0 = 없음)</summary>
    [MemoryPackable]
    public partial class C2S_JewelMake
    {
        public int NpcId { get; set; }
        public int Code { get; set; }
        public int JewelId { get; set; }
        public int CatalystItemId { get; set; }
    }

    /// <summary>결과 코드·문구 = 원작 자료 없음 → 교환 결과와 같은 값(0 · −2 재료 부족 · −5 가방 부족)을 씀 (추정)</summary>
    [MemoryPackable]
    public partial class S2C_JewelResult
    {
        public sbyte Code { get; set; }
        public int JewelId { get; set; }
        public int ResultItemId { get; set; }
    }

    // ------------------------------------------------------------------ 아이템 강화 (한국판 itemenchant.xml — 리매로 옵션 추출·강화, 기능 0x10, 요청 0x2449 · 결과 0x244a)

    /// <summary>원작 0x2449 [모드 u8][장비 칸][리매 칸][0][옵션 줄 0~2]. Mode 0 = 추출, 1 = 강화</summary>
    [MemoryPackable]
    public partial class C2S_Enchant
    {
        public int NpcId { get; set; }
        public int Code { get; set; }
        public byte Mode { get; set; }
        public long ItemUid { get; set; }
        public long RimaeUid { get; set; }
        public byte Line { get; set; }
    }

    /// <summary>원작 0x244a: 0 성공 · 1 "강화에 실패하여 능력치가 하락하였습니다."(s_02077) · −10 "소지금액이 부족합니다."(s_01362) · −12 "잘못된 아이템타입."(s_02080) · −29 "능력치선택이 잘못되었습니다."(s_02083) · −30 내구력 소진(s_02084) · 그 밖 "인챈트에러."(s_02085)</summary>
    [MemoryPackable]
    public partial class S2C_EnchantResult
    {
        public const sbyte Fail = 1, NoGold = -10, BadType = -12, BadLine = -29, NoDurability = -30;
        public byte Mode { get; set; }
        public sbyte Code { get; set; }
        public long ItemUid { get; set; }
        public long RimaeUid { get; set; }
        public long Gold { get; set; }
    }

    /// <summary>강화 창에 올린 아이템의 노란 옵션 3줄 (리메이크: 옵션은 character_item_option 표 — 원작 아이템 +0x514~516, 등급 +0x278)</summary>
    [MemoryPackable]
    public partial class C2S_ItemOptionQuery
    {
        public long ItemUid { get; set; }
        /// <summary>
        /// 아이템 설명창(가방 · 장비 칸)이 묻는 것 — 답(S2C_ItemOptions.Tip)은 설명창 캐시로만 가고 강화 창에는 안 감. 프로토콜 32 (피드백 16).
        /// 원작 설명창(중국판 exe 0x7245da~0x725aa4)은 아이템 +0x2a4 덩어리(옷 = 박힌 소마, 반지 · 목걸이 · 율패 · 소마 = 자기)의 등급 · 노란 옵션을 그림
        /// </summary>
        public bool Tip { get; set; }
    }

    [MemoryPackable]
    public partial class S2C_ItemOptions
    {
        public long ItemUid { get; set; }
        /// <summary>등급 (원작 +0x278: 1 일반 · 2 고급 · 3 희귀 · 4 궁극 · 5 전설 — s_00774~777). 0 = 정보 없음(일반)</summary>
        public byte Grade { get; set; }
        /// <summary>옵션 3줄 (종류 0 = 빈 줄). 종류 = 도감 option_names 번호</summary>
        public List<ItemOptionLine> Lines { get; set; } = new List<ItemOptionLine>();
        /// <summary>요청의 Tip 을 그대로 (설명창이 물은 답)</summary>
        public bool Tip { get; set; }
        /// <summary>
        /// 옷(분류 1~5)에 박힌 소마 아이템 (0 = 없음 — character_item_soma). 원작 아이템 +0x2a4. 프로토콜 32.
        /// 박은 소마의 등급 · 노란 옵션은 결합 때 옷 줄(character_item_option)로 옮겨지므로 Grade · Lines 가 곧 그 소마의 것
        /// </summary>
        public int SomaItemId { get; set; }
    }

    [MemoryPackable]
    public partial class ItemOptionLine
    {
        public byte Type { get; set; }
        public short Value { get; set; }
    }

    // ------------------------------------------------------------------ 치유 (오버귀·셰랍 [치유] 기능 0xd)

    [MemoryPackable]
    public partial class C2S_NpcHeal
    {
        public int NpcId { get; set; }
        public int Code { get; set; }
    }

    [MemoryPackable]
    public partial class S2C_NpcHealResult
    {
        public sbyte Code { get; set; }
        public long Gold { get; set; }
    }

    // ------------------------------------------------------------------ 입장권 문 ([입장] — 비샤포 16 차원의 문, 700 → 701 요천교. 프로토콜 34, 2026-12-01 사용자 결정 BP 입장)
    // 원작 [입장] 패킷 · 비용 · 결과 문구는 한국판 exe 보호로 못 봄(중국판엔 기능 없음) → 리메이크 패킷. 문 열림 자체는 원작 서버 → 클라 문 열기(0x585110, 04 문서 §7-1)와 같은 뜻

    /// <summary>[입장]. Buy = false: 비용 · 지금 열림만 물음(확인 창용, BP 안 씀) / true: BP 를 내고 문을 엶</summary>
    [MemoryPackable]
    public partial class C2S_GateTicket
    {
        public int NpcId { get; set; }
        public int Code { get; set; }
        public bool Buy { get; set; }
    }

    /// <summary>
    /// Code: 0 성공(Buy false = 물음 답) · AlreadyOpen 이미 열림(BP 안 씀) · NoBp BP 부족(원작 상점 −11 "BP가 모자랍니다." s_02063 과 같은 값) · 그 밖 NpcFnCode.
    /// Cost = 지금 비용(BP, 운영값), Bp = 남은 BP, ToMap = 여는 문의 도착 맵
    /// </summary>
    [MemoryPackable]
    public partial class S2C_GateTicketResult
    {
        public const sbyte AlreadyOpen = 1, NoBp = -11;
        public sbyte Code { get; set; }
        public bool Buy { get; set; }
        public int NpcId { get; set; }
        public int ToMap { get; set; }
        public long Cost { get; set; }
        public long Bp { get; set; }
    }

    /// <summary>지금 그 캐릭터에게 열린 입장권 문 (도착 맵 번호들) — 접속 · 열림 · 닫힘(섬 안에서 쓰러져 후송) 때 서버가 보냄. 클라 표지 · 「D 들어간다」 안내 판정(RouteGateRules.Open tickets)</summary>
    [MemoryPackable]
    public partial class S2C_GateTickets
    {
        public List<int> Open { get; set; } = new List<int>();
    }
}
