using System.Collections.Generic;
using MemoryPack;

namespace GhostX.Shared.Net
{
    // 0x0510~0x051F 귓속말 등 채팅 계열 · 0x0800~0x08FF 거래 · 친구 · 쪽지 · 마켓 · 크루 (2026-11-28 SOCIAL)
    // 근거 01.Rebuild/03.원작_동작_분석/26-거래_친구_마켓_크루.md. 결과 코드 숫자 = 원작 패킷 결과 코드 그대로 (중국판 exe 점프표).

    public static partial class MessageRegistry
    {
        // 0x051x 귓속말
        public const ushort WhisperFail = 0x0510;
        // 0x080x 거래
        public const ushort TradeRequest = 0x0800, TradeRequested = 0x0801, TradeAnswer = 0x0802, TradeOpen = 0x0803,
            TradeOffer = 0x0804, TradeGold = 0x0805, TradeReady = 0x0806, TradeConfirm = 0x0807, TradeCancel = 0x0808,
            TradeState = 0x0809, TradeResult = 0x080A;
        // 0x082x 친구
        public const ushort FriendAdd = 0x0820, FriendInvited = 0x0821, FriendAnswer = 0x0822, FriendResult = 0x0823,
            FriendDelete = 0x0824, FriendGroupAdd = 0x0825, FriendGroupDelete = 0x0826, FriendMove = 0x0827,
            FriendOpResult = 0x0828, FriendList = 0x0829, FriendStatus = 0x082A;
        // 0x084x 쪽지
        public const ushort MailSend = 0x0840, MailListReq = 0x0841, MailList = 0x0842, MailTake = 0x0843, MailDelete = 0x0844,
            MailRead = 0x0845, MailResult = 0x0846, MailArrived = 0x0847;
        // 0x086x 마켓
        public const ushort MarketContract = 0x0860, MarketSearch = 0x0861, MarketList = 0x0862, MarketMineReq = 0x0863,
            MarketMine = 0x0864, MarketPush = 0x0865, MarketSell = 0x0866, MarketPop = 0x0867, MarketBuy = 0x0868,
            MarketWithdraw = 0x0869, MarketResult = 0x086A, MarketSold = 0x086B;
        // 0x088x 크루
        public const ushort CrewCreate = 0x0880, CrewCreateAsk = 0x0881, CrewCreateAnswer = 0x0882, CrewInvite = 0x0883,
            CrewInvited = 0x0884, CrewInviteAnswer = 0x0885, CrewLeave = 0x0886, CrewKick = 0x0887, CrewGradeReq = 0x0888,
            CrewDelegate = 0x0889, CrewNotice = 0x088A, CrewResult = 0x088B, CrewState = 0x088C, CrewListReq = 0x088D,
            CrewList = 0x088E;

        static void AddSocial()
        {
            Add<S2C_WhisperFail>(WhisperFail);

            Add<C2S_TradeRequest>(TradeRequest);
            Add<S2C_TradeRequested>(TradeRequested);
            Add<C2S_TradeAnswer>(TradeAnswer);
            Add<S2C_TradeOpen>(TradeOpen);
            Add<C2S_TradeOffer>(TradeOffer);
            Add<C2S_TradeGold>(TradeGold);
            Add<C2S_TradeReady>(TradeReady);
            Add<C2S_TradeConfirm>(TradeConfirm);
            Add<C2S_TradeCancel>(TradeCancel);
            Add<S2C_TradeState>(TradeState);
            Add<S2C_TradeResult>(TradeResult);

            Add<C2S_FriendAdd>(FriendAdd);
            Add<S2C_FriendInvited>(FriendInvited);
            Add<C2S_FriendAnswer>(FriendAnswer);
            Add<S2C_FriendResult>(FriendResult);
            Add<C2S_FriendDelete>(FriendDelete);
            Add<C2S_FriendGroupAdd>(FriendGroupAdd);
            Add<C2S_FriendGroupDelete>(FriendGroupDelete);
            Add<C2S_FriendMove>(FriendMove);
            Add<S2C_FriendOpResult>(FriendOpResult);
            Add<S2C_FriendList>(FriendList);
            Add<S2C_FriendStatus>(FriendStatus);

            Add<C2S_MailSend>(MailSend);
            Add<C2S_MailList>(MailListReq);
            Add<S2C_MailList>(MailList);
            Add<C2S_MailTake>(MailTake);
            Add<C2S_MailDelete>(MailDelete);
            Add<C2S_MailRead>(MailRead);
            Add<S2C_MailResult>(MailResult);
            Add<S2C_MailArrived>(MailArrived);

            Add<C2S_MarketContract>(MarketContract);
            Add<C2S_MarketSearch>(MarketSearch);
            Add<S2C_MarketList>(MarketList);
            Add<C2S_MarketMine>(MarketMineReq);
            Add<S2C_MarketMine>(MarketMine);
            Add<C2S_MarketPush>(MarketPush);
            Add<C2S_MarketSell>(MarketSell);
            Add<C2S_MarketPop>(MarketPop);
            Add<C2S_MarketBuy>(MarketBuy);
            Add<C2S_MarketWithdraw>(MarketWithdraw);
            Add<S2C_MarketResult>(MarketResult);
            Add<S2C_MarketSold>(MarketSold);

            Add<C2S_CrewCreate>(CrewCreate);
            Add<S2C_CrewCreateAsk>(CrewCreateAsk);
            Add<C2S_CrewCreateAnswer>(CrewCreateAnswer);
            Add<C2S_CrewInvite>(CrewInvite);
            Add<S2C_CrewInvited>(CrewInvited);
            Add<C2S_CrewInviteAnswer>(CrewInviteAnswer);
            Add<C2S_CrewLeave>(CrewLeave);
            Add<C2S_CrewKick>(CrewKick);
            Add<C2S_CrewGrade>(CrewGradeReq);
            Add<C2S_CrewDelegate>(CrewDelegate);
            Add<C2S_CrewNotice>(CrewNotice);
            Add<S2C_CrewResult>(CrewResult);
            Add<S2C_CrewState>(CrewState);
            Add<C2S_CrewList>(CrewListReq);
            Add<S2C_CrewList>(CrewList);
        }
    }

    // ------------------------------------------------------------------ 귓속말 (원작 커뮤니티 55014 · 35014 · 25014)

    /// <summary>귓속말 실패 (원작 55014 결과: 1 접속 중 아님 s_01249 · 2 스팸 제한 s_01251)</summary>
    public enum WhisperFailCode : byte { NotOnline = 1, Spam = 2, Self = 3 }

    [MemoryPackable]
    public partial class S2C_WhisperFail
    {
        public WhisperFailCode Code { get; set; }
        public string TargetName { get; set; } = "";
    }

    // ------------------------------------------------------------------ 거래 (원작 deal.xml · 패킷 9402~9412 · 9272)

    /// <summary>
    /// 거래 결과·끝 코드 = 원작 9408 (exe 0x4887a0) · 9272 (0x5a8920). 양수·−30 대는 리메이크 안내(원작 클라 자체 문구).
    /// </summary>
    public enum TradeCode : sbyte
    {
        Done = 0,              // s_02068 거래가 완료되었습니다.
        Requesting = 1,        // s_00655 %s님께 거래를 신청중입니다. (신청한 사람에게)
        Opened = 2,            // 창 열림
        NotFound = -11,        // s_01392 사용자를 찾을 수 없습니다.
        PartnerBusy = -12,     // s_01561 지금 거래 중인 캐릭터입니다.
        Cancelled = -13,       // s_01562 %s님이 거래를 취소하였습니다. / s_01563 거래가 취소되었습니다.
        NoAnswer = -14,        // s_01579 사용자가 응답이 없습니다.
        TooFarCancel = -15,    // s_01580 거래 중인 상대와의 거리가 너무 멀어져 거래가 취소되었습니다.
        BagFull = -21,         // s_01581 인벤토리에 공간이 부족합니다.
        PartnerBagFull = 21,   // s_01582 상대방 인벤토리에 공간이 부족합니다.
        NoGold = -22,          // s_01362 소지금액이 부족합니다.
        PartnerNoGold = 22,    // s_01583 상대방의 소지금액이 부족합니다.
        Untradeable = -23,     // s_00147 거래가 불가능한 아이템입니다.
        TooFar = -30,          // s_00652 상대와의 거리가 너무 멀어 거래를 할 수 없습니다. (신청 때)
        AlreadyRequesting = -31, // s_00653 현재 거래 신청 대기가 있습니다.
        Busy = -32,            // 리메이크: 다른 인벤토리 작업 중
        Locked = -33,          // s_00151 거래 내용을 변경할 수 없습니다. (확인 뒤)
        GoldLimit = -34,       // s_00154 한번에 100억원까지 거래할 수 있습니다.
        DbError = -99,
    }

    [MemoryPackable]
    public partial class C2S_TradeRequest
    {
        public long TargetId { get; set; }
    }

    /// <summary>받는 쪽: s_00793 "%s님이 거래를 신청하였습니다.\n수락하시겠습니까?"</summary>
    [MemoryPackable]
    public partial class S2C_TradeRequested
    {
        public long FromId { get; set; }
        public string FromName { get; set; } = "";
    }

    [MemoryPackable]
    public partial class C2S_TradeAnswer
    {
        public long FromId { get; set; }
        public bool Accept { get; set; }
    }

    /// <summary>창 열림 (원작 9402 — 양쪽 모두)</summary>
    [MemoryPackable]
    public partial class S2C_TradeOpen
    {
        public long PartnerId { get; set; }
        public string PartnerName { get; set; } = "";
    }

    /// <summary>내 칸(0~5)에 가방 아이템 올리기. ItemUid 0 = 그 칸 비우기</summary>
    [MemoryPackable]
    public partial class C2S_TradeOffer
    {
        public byte Slot { get; set; }
        public long ItemUid { get; set; }
        public int Count { get; set; }
    }

    [MemoryPackable]
    public partial class C2S_TradeGold
    {
        public long Gold { get; set; }
    }

    /// <summary>[대기] 누름(Ready=true) / 대기 풀기(s_00152 수정 — false)</summary>
    [MemoryPackable]
    public partial class C2S_TradeReady
    {
        public bool Ready { get; set; }
    }

    /// <summary>[확인] (양쪽 모두 대기일 때만)</summary>
    [MemoryPackable]
    public partial class C2S_TradeConfirm
    {
    }

    [MemoryPackable]
    public partial class C2S_TradeCancel
    {
    }

    [MemoryPackable]
    public partial class TradeItemInfo
    {
        public byte Slot { get; set; }
        public long ItemUid { get; set; }
        public int ItemId { get; set; }
        public int Count { get; set; }
        public byte Enhance { get; set; }
    }

    [MemoryPackable]
    public partial class TradeSideInfo
    {
        public List<TradeItemInfo> Items { get; set; } = new List<TradeItemInfo>();
        public long Gold { get; set; }
        /// <summary>s_00148 거래 대기중!!</summary>
        public bool Ready { get; set; }
        /// <summary>s_00149 거래 확인 완료!!</summary>
        public bool Confirmed { get; set; }
    }

    /// <summary>창 전체 상태 (원작 9412 칸 갱신 대신 매번 전체)</summary>
    [MemoryPackable]
    public partial class S2C_TradeState
    {
        public TradeSideInfo Mine { get; set; } = new TradeSideInfo();
        public TradeSideInfo Other { get; set; } = new TradeSideInfo();
    }

    /// <summary>신청 결과 · 끝 · 완료 (원작 9404 · 9408 · 9272). Name = 관련된 상대 이름</summary>
    [MemoryPackable]
    public partial class S2C_TradeResult
    {
        public TradeCode Code { get; set; }
        public string Name { get; set; } = "";
        /// <summary>true = 창이 닫힘(거래 끝)</summary>
        public bool Closed { get; set; }
    }

    // ------------------------------------------------------------------ 친구 (원작 커뮤니티 35002~35306)

    /// <summary>친구 신청 결과 = 원작 35002 (exe 0x5b9430)</summary>
    public enum FriendCode : sbyte
    {
        Declined = 0,        // s_01311 %s가 친구신청제의를 거절했습니다.
        NotFound = 1,        // s_01312 %s를 찾을 수 없습니다.
        Requested = 3,       // s_01313 %s에게 친구신청을 하였습니다.
        NoAnswer = 4,        // s_01314 %s님이 응답이 없습니다.
        Timeout = 5,         // s_01315 친구초대 응답 시간이 초과하였습니다.
        Added = 6,           // 리메이크: 친구가 됨 (목록 갱신과 함께)
        PartnerBusy = -42,   // s_01317 상대방이 다른 친구초대에 응하고 있습니다.
        AlreadyFriend = -44, // s_01318 %s는 이미 친구관계입니다.
        MyListFull = -45,    // s_01319 친구목록이 가득차서 더이상 친구관계를 맺을수없습니다.
        TheirListFull = -46, // s_01320 %s의 친구목록이 가득차서 친구신청이 불가능합니다.
        Self = -47,          // s_01321 자신은 초대할 수 없습니다.
        Twice = -48,         // s_01316 동시에 두사람에게 친구초대를 할 수 없습니다.
        Offline = -49,       // 리메이크: 접속 중인 사람에게만 신청 (s_01312 와 같은 문구)
    }

    /// <summary>친구·그룹 작업 종류 (원작 35222 삭제 · 35302 그룹 추가 · 35304 그룹 삭제 · 35306 이동)</summary>
    public enum FriendOp : byte { Request = 1, Delete = 2, GroupAdd = 3, GroupDelete = 4, Move = 5 }

    /// <summary>그룹·삭제 결과 (원작 문구 번호)</summary>
    public enum FriendOpCode : sbyte
    {
        Ok = 0,
        GroupExists = -1,     // s_01303 이미 존재하는 그룹명입니다.
        GroupLimit = -2,      // s_01304 그룹은 10개까지만 생성이 가능합니다.
        DefaultGroup = -3,    // s_01306 [친구] 그룹은 삭제할 수 없습니다.
        GroupNotEmpty = -4,   // s_01307 해당 그룹의 친구를 먼저 삭제하십시오.
        NotFriend = -5,       // s_01308 친구목록에 존재하지 않는 친구입니다.
        SameGroup = -6,       // s_01309 같은 그룹 내에선 이동불가.
        BadName = -7,         // s_00369 그룹 이름을 입력해주세요
        NoGroup = -8,         // 없는 그룹
        DbError = -99,
    }

    [MemoryPackable]
    public partial class C2S_FriendAdd
    {
        public string Name { get; set; } = "";
        public string Group { get; set; } = "";
    }

    /// <summary>받는 쪽: s_00790 "%s님이 친구초대를 하였습니다. 수락하시겠습니까?"</summary>
    [MemoryPackable]
    public partial class S2C_FriendInvited
    {
        public long FromId { get; set; }
        public string FromName { get; set; } = "";
    }

    [MemoryPackable]
    public partial class C2S_FriendAnswer
    {
        public long FromId { get; set; }
        public bool Accept { get; set; }
    }

    [MemoryPackable]
    public partial class S2C_FriendResult
    {
        public FriendCode Code { get; set; }
        public string Name { get; set; } = "";
    }

    [MemoryPackable]
    public partial class C2S_FriendDelete
    {
        public long CharId { get; set; }
    }

    [MemoryPackable]
    public partial class C2S_FriendGroupAdd
    {
        public string Name { get; set; } = "";
    }

    [MemoryPackable]
    public partial class C2S_FriendGroupDelete
    {
        public string Name { get; set; } = "";
    }

    [MemoryPackable]
    public partial class C2S_FriendMove
    {
        public long CharId { get; set; }
        public string Group { get; set; } = "";
    }

    [MemoryPackable]
    public partial class S2C_FriendOpResult
    {
        public FriendOp Op { get; set; }
        public FriendOpCode Code { get; set; }
        public string Name { get; set; } = "";
    }

    [MemoryPackable]
    public partial class FriendInfo
    {
        public long CharId { get; set; }
        public string Name { get; set; } = "";
        public string Group { get; set; } = "";
        public short Level { get; set; }
        public int MapId { get; set; }
        public bool Online { get; set; }
    }

    /// <summary>친구 목록 전체 (그룹 이름 목록 — 첫째는 항상 기본 "친구")</summary>
    [MemoryPackable]
    public partial class S2C_FriendList
    {
        public List<string> Groups { get; set; } = new List<string>();
        public List<FriendInfo> Friends { get; set; } = new List<FriendInfo>();
    }

    /// <summary>친구 한 명 상태 바뀜 (접속·종료·레벨·맵) — 목록만 갱신, 채팅 알림 없음</summary>
    [MemoryPackable]
    public partial class S2C_FriendStatus
    {
        public FriendInfo Friend { get; set; } = new FriendInfo();
    }

    // ------------------------------------------------------------------ 쪽지 (원작 9602 보내기 · 9606 아이템 받기 · 메시지 탭)

    /// <summary>원작 9602 (exe 0x5a0ea0) · 9606 (0x5a1e20) 결과 코드</summary>
    public enum MailCode : sbyte
    {
        Ok = 0,
        System = -1,       // s_01995 시스템 이상
        BadItem = -2,      // s_01998 정상적인 쪽지 아이템이 아닙니다. / s_02008 잘못된 아이템 입니다.
        NoText = -3,       // s_01996 쪽지 내용이 없습니다.
        NoTarget = -4,     // s_02000 대상 유저가 없거나 정상적이지 않습니다.
        BoxFull = -5,      // s_02001 수신자의 쪽지함이 꽉 찼습니다.
        Self = -6,         // s_01997 본인에겐 쪽지를 보낼수 없습니다.
        NoItem = -7,       // s_02009 존재하지 않는 아이템 입니다. / s_02004 쪽지에 아이템이 존재하지 않습니다.
        BagFull = -8,      // s_02010 인벤토리에 공간이 없습니다.
        NotAttachable = -9, // s_01999 쪽지에 첨부 할 수 없는 아이템 입니다.
        NoFee = -10,       // s_02002 아이템 첨부 수수료가 부족합니다.
        TooLong = -11,     // 리메이크: 글자 수 초과
        InTrade = -100,    // s_02016 거래 중에 아이템을 받을 수 없습니다.
        Busy = -101,
        DbError = -99,
    }

    public enum MailOp : byte { Send = 1, Take = 2, Delete = 3 }

    [MemoryPackable]
    public partial class C2S_MailSend
    {
        public string To { get; set; } = "";
        public string Text { get; set; } = "";
        /// <summary>첨부 가방 아이템 (0 = 첨부 없음)</summary>
        public long ItemUid { get; set; }
        public int Count { get; set; }
    }

    [MemoryPackable]
    public partial class C2S_MailList
    {
    }

    [MemoryPackable]
    public partial class MailInfo
    {
        public long MailId { get; set; }
        public string FromName { get; set; } = "";
        public string Text { get; set; } = "";
        /// <summary>받은 시각 (Unix ms)</summary>
        public long SentAt { get; set; }
        /// <summary>자동 삭제 시각 (Unix ms) — 글만 3일 s_00394 · 아이템 31일 s_00395</summary>
        public long ExpireAt { get; set; }
        public int ItemId { get; set; }
        public int Count { get; set; }
        public byte Enhance { get; set; }
        public bool Read { get; set; }
    }

    [MemoryPackable]
    public partial class S2C_MailList
    {
        public List<MailInfo> Mails { get; set; } = new List<MailInfo>();
        /// <summary>첨부 수수료 (원) — 보내기 창 TXT_PRICE</summary>
        public long AttachFee { get; set; }
    }

    [MemoryPackable]
    public partial class C2S_MailTake
    {
        public long MailId { get; set; }
    }

    [MemoryPackable]
    public partial class C2S_MailDelete
    {
        public long MailId { get; set; }
    }

    [MemoryPackable]
    public partial class C2S_MailRead
    {
        public long MailId { get; set; }
    }

    [MemoryPackable]
    public partial class S2C_MailResult
    {
        public MailOp Op { get; set; }
        public MailCode Code { get; set; }
        public long MailId { get; set; }
    }

    /// <summary>s_00393 "새 메시지 %d 개" (접속 때 · 도착 때 한 번)</summary>
    [MemoryPackable]
    public partial class S2C_MailArrived
    {
        public int Unread { get; set; }
    }

    // ------------------------------------------------------------------ 마켓 (원작 마켓 서버 9712~9732 · 게임 서버 9724~9740)

    /// <summary>원작 9722 구입 (exe 0x5cef40) · 9712 올리기 (0x5cd4e0) · 9734 계약 (0x5a2d00) 결과 코드</summary>
    public enum MarketCode : sbyte
    {
        Ok = 0,
        BadSlot = -1,          // s_01351 잘못된 슬롯입니다.
        Gone = -2,             // s_01358 판매목록에서 없어진 아이템입니다.
        NotSelling = -6,       // s_01359 판매등록중이 아닌 아이템입니다.
        NotEnough = -7,        // s_01360 살 수 있는 아이템 수가 모자랍니다.
        BagFull = -8,          // s_01361 해당 인벤토리에 이미 다른 아이템이 있습니다. / s_01352 이미 판매 슬롯에 아이템이 등록되어 있습니다.
        NoGold = -9,           // s_01362 소지금액이 부족합니다. / s_02081 돈이 모자랍니다. / s_00344 수수료가 부족합니다.
        Untradeable = -10,     // s_01363 거래 불가능한 아이템입니다.
        AlreadyContracted = -11, // s_02023 이미 계약되어 있습니다.
        PriceChanged = -12,    // s_01364 아이템의 가격이 변동되었습니다.
        OwnItem = -13,         // s_01365 자신의 상품은 구입할 수 없습니다.
        NotContracted = -20,   // 리메이크: [마켓등록] 계약 먼저 (s_02022)
        SlotsFull = -21,       // 리메이크: 판매 칸이 가득 (s_01352)
        BadPrice = -22,        // s_00276 금액 입력을 완료한 후에 판매시작해주세요.
        NoGains = -23,         // 인출할 판매수익 없음
        Busy = -32,
        DbError = -99,
    }

    public enum MarketOp : byte { Contract = 1, Push = 2, Sell = 3, Pop = 4, Buy = 5, Withdraw = 6 }

    [MemoryPackable]
    public partial class C2S_MarketContract
    {
    }

    /// <summary>검색 (빈 Query = 전체). 한 쪽 5줄 (원작 market.xml LISTITEM1~5)</summary>
    [MemoryPackable]
    public partial class C2S_MarketSearch
    {
        public string Query { get; set; } = "";
        public int Page { get; set; }
        /// <summary>가격 머리 단추 (BTN_TITLE_PRICE) — 0 최근 순 · 1 싼 순 · 2 비싼 순</summary>
        public byte Sort { get; set; }
    }

    [MemoryPackable]
    public partial class MarketEntryInfo
    {
        public long ListingId { get; set; }
        public string SellerName { get; set; } = "";
        public int ItemId { get; set; }
        public int Count { get; set; }
        public byte Enhance { get; set; }
        /// <summary>개당 값 (s_00787 "판매액: 개당 %s")</summary>
        public long Price { get; set; }
        /// <summary>판매 시작함 (아니면 올려만 둔 칸)</summary>
        public bool Selling { get; set; }
    }

    [MemoryPackable]
    public partial class S2C_MarketList
    {
        public int Page { get; set; }
        public int Total { get; set; }
        public List<MarketEntryInfo> Entries { get; set; } = new List<MarketEntryInfo>();
    }

    [MemoryPackable]
    public partial class C2S_MarketMine
    {
    }

    /// <summary>판매 현황 (원작 market_mypage "%s님의 판매현황" s_00270)</summary>
    [MemoryPackable]
    public partial class S2C_MarketMine
    {
        public bool Contracted { get; set; }
        public int Slots { get; set; }
        /// <summary>인출 가능 판매수익 (s_00348 · s_02027)</summary>
        public long Gains { get; set; }
        public int FeePercent { get; set; }
        public List<MarketEntryInfo> Entries { get; set; } = new List<MarketEntryInfo>();
    }

    /// <summary>[올리기] 가방 → 내 판매 칸 (원작 9712)</summary>
    [MemoryPackable]
    public partial class C2S_MarketPush
    {
        public long ItemUid { get; set; }
        public int Count { get; set; }
    }

    /// <summary>판매 시작 — 개당 값 · 수수료 5% 차감 (s_00279)</summary>
    [MemoryPackable]
    public partial class C2S_MarketSell
    {
        public long ListingId { get; set; }
        public long Price { get; set; }
    }

    /// <summary>[판매취소] 내 판매 칸 → 가방 (원작 9716)</summary>
    [MemoryPackable]
    public partial class C2S_MarketPop
    {
        public long ListingId { get; set; }
    }

    /// <summary>구입 (원작 market_buy — 살 개수 ▲▼). Price = 본 개당 값 (바뀌었으면 −12)</summary>
    [MemoryPackable]
    public partial class C2S_MarketBuy
    {
        public long ListingId { get; set; }
        public int Count { get; set; }
        public long Price { get; set; }
    }

    [MemoryPackable]
    public partial class C2S_MarketWithdraw
    {
    }

    [MemoryPackable]
    public partial class S2C_MarketResult
    {
        public MarketOp Op { get; set; }
        public MarketCode Code { get; set; }
        public long Gold { get; set; }
        /// <summary>인출·팔림 금액 (s_02020 "%s을 인출하였습니다.")</summary>
        public long Amount { get; set; }
    }

    /// <summary>판매자에게: s_02026 "판매된 아이템 : %s" · s_02027 "인출 가능 금액 : %s" · s_02028 "%d개 판매목록이 모두 팔렸습니다"</summary>
    [MemoryPackable]
    public partial class S2C_MarketSold
    {
        public int ItemId { get; set; }
        public int Count { get; set; }
        public long Gains { get; set; }
        public bool AllSold { get; set; }
    }

    // ------------------------------------------------------------------ 크루 (원작 커뮤니티 25002~25504 · phone_crew*)

    /// <summary>크루 등급 (s_00390 크루장 · s_00391 부크루장 · s_00392 크루원)</summary>
    public enum CrewGrade : byte { None = 0, Master = 1, SubMaster = 2, Member = 3 }

    public enum CrewOp : byte { Create = 1, Invite = 2, Leave = 3, Kick = 4, Grade = 5, Delegate = 6, Notice = 7 }

    /// <summary>원작 25026 창설 (exe 0x5b15f0) · 25002 초대 (0x5b1f30) · 25240 등급 (0x5b3b40) 결과 코드</summary>
    public enum CrewCode : sbyte
    {
        Ok = 0,
        Declined = 10,           // s_01264 %s님이 크루 초대를 거부했습니다. / s_01263 %s님이 크루 창설을 취소했습니다.
        Offline = 11,            // s_01265 %s님이 현재 오프라인입니다.
        Invited = 13,            // s_01266 %s님에게 크루가입을 제의하였습니다.
        Timeout = 15,            // s_00429 응답시간이 초과되었습니다.
        Asked = 16,              // 리메이크: 파티원에게 창설 동의를 물었음 (3단계)
        AlreadyRequesting = -21, // s_01254 이미 크루개설 요청중입니다. / s_01268
        PartnerInvited = -23,    // s_01256 크루 초대에 응답중입니다. / s_01270
        PartyHasCrew = -24,      // s_01257 파티원중에 이미 크루에 가입된 사람이 있습니다. / s_01271 이미 소속된 크루
        MemberLimit = -25,       // s_01272 크루인원이 한계치에 도달해 더이상 가입이 불가능합니다.
        NoPermission = -26,      // s_01273 크루초대권한이 없습니다. / s_01284 크루장만 등급을 설정할 수 있습니다.
        Self = -27,              // s_01274 자기자신은 초대할 수 없습니다.
        PartyTooSmall = -30,     // s_01258 파티원이 부족합니다.
        NoGold = -31,            // s_01259 소지금이 부족합니다.
        LowLevel = -32,          // s_01260 파티원이 레벨10 이상이어야 합니다.
        NotInCrew = -33,         // s_01285 크루에 소속되어 있지 않습니다.
        NotMember = -34,         // s_01286 크루원이 아닙니다.
        SubMasterLimit = -35,    // s_01287 부크루장은 3명까지만 설정할 수 있습니다.
        CannotPromote = -36,     // s_01288 더이상 진급이 불가능합니다.
        CannotDemote = -37,      // s_01289 더이상 강등이 불가능합니다.
        NameTaken = -38,         // s_01261 이미 존재하는 크루이름 입니다.
        BadName = -39,           // s_00141 · s_00143 · s_00144 (빈 이름 · 김 · 금지어)
        MasterLeave = -40,       // 리메이크: 크루원이 남아 있으면 크루장은 탈퇴 불가 (먼저 위임)
        NotLeader = -41,         // 리메이크: 창설은 파티장이
        DbError = -99,
    }

    /// <summary>[크루창설] 2단계 이름까지 정한 뒤 (파티장). 서버가 파티원에게 3단계 동의를 물음</summary>
    [MemoryPackable]
    public partial class C2S_CrewCreate
    {
        public string Name { get; set; } = "";
    }

    /// <summary>파티원: s_01253 "%s님이 [%s] 크루 창설을\n신청하였습니다. 크루 창설에 동의하십니까?"</summary>
    [MemoryPackable]
    public partial class S2C_CrewCreateAsk
    {
        public long LeaderId { get; set; }
        public string LeaderName { get; set; } = "";
        public string CrewName { get; set; } = "";
    }

    [MemoryPackable]
    public partial class C2S_CrewCreateAnswer
    {
        public long LeaderId { get; set; }
        public bool Accept { get; set; }
    }

    [MemoryPackable]
    public partial class C2S_CrewInvite
    {
        public long TargetId { get; set; }
    }

    /// <summary>받는 쪽: s_00789 "%s님이 [%s] 크루에\n초대했습니다. 수락하시겠습니까?"</summary>
    [MemoryPackable]
    public partial class S2C_CrewInvited
    {
        public long FromId { get; set; }
        public string FromName { get; set; } = "";
        public string CrewName { get; set; } = "";
    }

    [MemoryPackable]
    public partial class C2S_CrewInviteAnswer
    {
        public long FromId { get; set; }
        public bool Accept { get; set; }
    }

    [MemoryPackable]
    public partial class C2S_CrewLeave
    {
    }

    [MemoryPackable]
    public partial class C2S_CrewKick
    {
        public long CharId { get; set; }
    }

    /// <summary>[진급](Up) · [강등]</summary>
    [MemoryPackable]
    public partial class C2S_CrewGrade
    {
        public long CharId { get; set; }
        public bool Up { get; set; }
    }

    /// <summary>크루장 위임 (s_00378)</summary>
    [MemoryPackable]
    public partial class C2S_CrewDelegate
    {
        public long CharId { get; set; }
    }

    /// <summary>크루 알림말 [수정] (phone_crew EDT_MESSAGE)</summary>
    [MemoryPackable]
    public partial class C2S_CrewNotice
    {
        public string Text { get; set; } = "";
    }

    [MemoryPackable]
    public partial class S2C_CrewResult
    {
        public CrewOp Op { get; set; }
        public CrewCode Code { get; set; }
        public string Name { get; set; } = "";
    }

    [MemoryPackable]
    public partial class CrewMemberInfo
    {
        public long CharId { get; set; }
        public string Name { get; set; } = "";
        public short Level { get; set; }
        public CrewGrade Grade { get; set; }
        public int MapId { get; set; }
        public bool Online { get; set; }
    }

    /// <summary>내 크루 전체 (CrewId 0 = 소속 없음)</summary>
    [MemoryPackable]
    public partial class S2C_CrewState
    {
        public long CrewId { get; set; }
        public string Name { get; set; } = "";
        public string Notice { get; set; } = "";
        public List<CrewMemberInfo> Members { get; set; } = new List<CrewMemberInfo>();
    }

    /// <summary>[크루정보] 크루 목록 (원작 phone_crew_info — 대전 순위 칸은 PvP 없음으로 인원만)</summary>
    [MemoryPackable]
    public partial class C2S_CrewList
    {
    }

    [MemoryPackable]
    public partial class CrewSummaryInfo
    {
        public long CrewId { get; set; }
        public string Name { get; set; } = "";
        public string MasterName { get; set; } = "";
        public int Members { get; set; }
    }

    [MemoryPackable]
    public partial class S2C_CrewList
    {
        public List<CrewSummaryInfo> Crews { get; set; } = new List<CrewSummaryInfo>();
    }
}
