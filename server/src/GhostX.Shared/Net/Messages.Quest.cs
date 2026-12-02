using System.Collections.Generic;
using MemoryPack;

namespace GhostX.Shared.Net
{
    // 0x0900~0x093F 퀘스트. 근거 01.Rebuild/03.원작_동작_분석/22-퀘스트_시스템.md
    // 퀘스트 정의(제목·목표·대사·보상)는 정적 데이터(quests.csv …)라 패킷에 없음 — 클라가 같은 표로 그리고, 서버는 상태·판정·보상만.
    // 결과 코드 = 원작 번호 그대로 (Rules/QuestRules.cs 의 QuestAcceptResult · QuestCompleteResult · QuestGiveUpResult)

    public static partial class MessageRegistry
    {
        public const ushort QuestList = 0x0900, QuestAccept = 0x0901, QuestAcceptResult = 0x0902, QuestComplete = 0x0903,
            QuestCompleteResult = 0x0904, QuestGiveUp = 0x0905, QuestGiveUpResult = 0x0906, QuestProgress = 0x0907,
            QuestInvestigate = 0x0908, QuestInvestigateResult = 0x0909, QuestPhoneCall = 0x090A, QuestPhoneDecline = 0x090B;

        static void AddQuest()
        {
            Add<S2C_QuestList>(QuestList);
            Add<C2S_QuestAccept>(QuestAccept);
            Add<S2C_QuestAcceptResult>(QuestAcceptResult);
            Add<C2S_QuestComplete>(QuestComplete);
            Add<S2C_QuestCompleteResult>(QuestCompleteResult);
            Add<C2S_QuestGiveUp>(QuestGiveUp);
            Add<S2C_QuestGiveUpResult>(QuestGiveUpResult);
            Add<S2C_QuestProgress>(QuestProgress);
            Add<C2S_QuestInvestigate>(QuestInvestigate);
            Add<S2C_QuestInvestigateResult>(QuestInvestigateResult);
            Add<S2C_QuestPhoneCall>(QuestPhoneCall);
            Add<C2S_QuestPhoneDecline>(QuestPhoneDecline);
        }
    }

    /// <summary>원작 퀘스트 기록 상태값 (+0x7b4): 2 수락 가능 · 3 진행 중 · 4 목표 달성(보고 대기) · 5 실패(시간 초과). 0 = 기록 없음</summary>
    public enum QuestState : byte { None = 0, Available = 2, Progress = 3, Ready = 4, Failed = 5 }

    /// <summary>진행 중 퀘스트 한 개 (원작 기록: 상태 + 목표 칸 3개의 현재 수)</summary>
    [MemoryPackable]
    public partial class QuestProgressInfo
    {
        public int QuestId { get; set; }
        public QuestState State { get; set; }
        /// <summary>목표 칸 1~3 의 현재 수 (길이 3)</summary>
        public byte[] Counts { get; set; } = new byte[3];
        /// <summary>시간 제한 퀘스트의 남은 초 (−1 = 시간 제한 없음)</summary>
        public int RemainSeconds { get; set; } = -1;
    }

    /// <summary>접속 때 한 번 (원작: 서버가 완료 비트셋을 통째로 + 진행 중 목록 — 0x4976a4·0x59b0fb). 완료 비트 = 퀘스트 n → DoneBits[(n−1)&gt;&gt;3] 의 (n−1)&amp;7</summary>
    [MemoryPackable]
    public partial class S2C_QuestList
    {
        public byte[] DoneBits { get; set; } = System.Array.Empty<byte>();
        public List<QuestProgressInfo> Active { get; set; } = new List<QuestProgressInfo>();
        /// <summary>휴대폰으로 이미 제안받은(전화 온) 퀘스트 — 원작 상태 2 "수락 가능". 다시 전화하지 않음, 휴대폰 퀘스트 창 · NPC 대화에서 다시 받음</summary>
        public List<int> Offered { get; set; } = new List<int>();
        /// <summary>콘텐츠 단계 (서버 운영값 content.phase: 1 = 1차 공통 + 한국판, 2 = 2차 중국판 전용까지). 클라는 이보다 큰 phase 퀘스트 · 미션을 목록에서 뺌</summary>
        public byte ContentPhase { get; set; } = 1;
    }

    /// <summary>퀘스트 수락. NpcId = 말 건 NPC (0 = 휴대폰으로 온 퀘스트)</summary>
    [MemoryPackable]
    public partial class C2S_QuestAccept
    {
        public int QuestId { get; set; }
        public int NpcId { get; set; }
    }

    /// <summary>수락 결과 (원작 0x5974d0). 성공이면 Progress = 새 기록 (type 3 처럼 수락 즉시 달성이면 State 4)</summary>
    [MemoryPackable]
    public partial class S2C_QuestAcceptResult
    {
        public sbyte Result { get; set; }
        public int QuestId { get; set; }
        public QuestProgressInfo? Progress { get; set; }
    }

    /// <summary>퀘스트 완료 보고. NpcId = 완료 NPC (0 = 휴대폰 보고 finish/phone=1). Picks = 선택 보상 칸 번호(1~3, sel_count 개 — 한국판 대화창 보상 칸)</summary>
    [MemoryPackable]
    public partial class C2S_QuestComplete
    {
        public int QuestId { get; set; }
        public int NpcId { get; set; }
        public byte[] Picks { get; set; } = System.Array.Empty<byte>();
    }

    [MemoryPackable]
    public partial class QuestRewardItem
    {
        public int ItemId { get; set; }
        public int Count { get; set; }
    }

    /// <summary>
    /// 완료 결과 (원작 0x5986d0 + 보상 알림 0x599090). 성공이면 같은 때 S2C_ExpGain · S2C_GoldDelta · S2C_InventoryDelta(Quest) 가 오고,
    /// Exp·Money·Items 는 원작 보상 문장(s_01951~01954)용. NextQuest = linkQuest (0 = 없음), AutoNext = autoQstFlg
    /// </summary>
    [MemoryPackable]
    public partial class S2C_QuestCompleteResult
    {
        public sbyte Result { get; set; }
        public int QuestId { get; set; }
        public long Exp { get; set; }
        public long Money { get; set; }
        public List<QuestRewardItem> Items { get; set; } = new List<QuestRewardItem>();
        public int NextQuest { get; set; }
        public bool AutoNext { get; set; }
    }

    /// <summary>포기 (원작: 실패 상태 5 만 — 휴대폰 퀘스트 창 BTN_GIVEUP)</summary>
    [MemoryPackable]
    public partial class C2S_QuestGiveUp
    {
        public int QuestId { get; set; }
    }

    [MemoryPackable]
    public partial class S2C_QuestGiveUpResult
    {
        public sbyte Result { get; set; }
        public int QuestId { get; set; }
    }

    /// <summary>
    /// 진행 변화 (원작: 서버가 (퀘스트, 칸, 현재 수) 를 보냄 0x486f5c / 달성 0x48757b / 실패 0x70c6d3).
    /// Slot = 바뀐 목표 칸 1~3 (0 = 상태만 바뀜). 리메이크 알림 규칙(사용자 확정): 처치·수집마다 채팅·머리 위 "(현재/목표)" 는 띄우지 않고 진행창 숫자만 갱신
    /// </summary>
    [MemoryPackable]
    public partial class S2C_QuestProgress
    {
        public QuestProgressInfo Progress { get; set; } = new QuestProgressInfo();
        public byte Slot { get; set; }
    }

    /// <summary>조사(type 4) 시작 요청 — 조사 지점 가까이에서 D (원작 안내 「D 조사한다」)</summary>
    [MemoryPackable]
    public partial class C2S_QuestInvestigate
    {
        public int QuestId { get; set; }
        public int Code { get; set; }
    }

    /// <summary>
    /// 조사 결과. Result 0 + Done false = 조사 시작(Ms 동안 그 자리에 있어야 함), 0 + Done true = 성공(목표 +1 은 S2C_QuestProgress 로).
    /// Result ≠ 0 = 원작 "조사할 수 없는 물체입니다."(s_01958) — 리메이크 사유 코드는 QuestInvestigateResult
    /// </summary>
    [MemoryPackable]
    public partial class S2C_QuestInvestigateResult
    {
        public sbyte Result { get; set; }
        public int QuestId { get; set; }
        public int Code { get; set; }
        public int Ms { get; set; }
        public bool Done { get; set; }
    }

    /// <summary>휴대폰 퀘스트 전화 옴 (원작 0x59ad20 → 휴대폰 울림 0x487720). 클라가 수락 대화를 보여 주고 수락하면 C2S_QuestAccept(NpcId 0)</summary>
    [MemoryPackable]
    public partial class S2C_QuestPhoneCall
    {
        public int QuestId { get; set; }
    }

    /// <summary>
    /// 전화로 온 퀘스트 수락 대화(NPC 0)를 [거절] · 닫기로 끝냄 (리메이크 사용자 개선 2026-12-03 — 원작엔 없는 알림).
    /// 서버는 QuestRules.PhoneRecallSeconds(10분) 뒤 그 방(activate_map) 조건이 맞으면 다시 전화. 휴대폰 퀘스트 창 [다시 받기]는 그대로
    /// </summary>
    [MemoryPackable]
    public partial class C2S_QuestPhoneDecline
    {
        public int QuestId { get; set; }
    }
}
