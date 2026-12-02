using System.Collections.Generic;
using MemoryPack;

namespace GhostX.Shared.Net
{
    // 0x0610~0x063F 미션 (2026-11-28 MISSION). 근거 01.Rebuild/03.원작_동작_분석/30-미션_진행.md · 23-원작_UI_창.md §4
    // 원작 패킷 대응: 0x597/0x598 미션 조회 · 0x7677 미션 시작 · 0x58a 결과 · 0x588 랭킹 · 0xc89 파티원 부활 (중국판 hmzy.exe)

    public static partial class MessageRegistry
    {
        public const ushort MissionRecordsReq = 0x0610, MissionRecords = 0x0611, MissionStart = 0x0612, MissionResult = 0x0613,
            MissionRankingReq = 0x0614, MissionRanking = 0x0615, MissionEnter = 0x0616, PartyRevive = 0x0617, PartyReviveResult = 0x0618,
            MissionGates = 0x0619;

        static void AddMission()
        {
            Add<C2S_MissionRecordsReq>(MissionRecordsReq);
            Add<S2C_MissionRecords>(MissionRecords);
            Add<C2S_MissionStart>(MissionStart);
            Add<S2C_MissionResult>(MissionResult);
            Add<C2S_MissionRankingReq>(MissionRankingReq);
            Add<S2C_MissionRanking>(MissionRanking);
            Add<S2C_MissionEnter>(MissionEnter);
            Add<C2S_PartyRevive>(PartyRevive);
            Add<S2C_PartyReviveResult>(PartyReviveResult);
            Add<S2C_MissionGates>(MissionGates);
        }
    }

    /// <summary>미션 기록 조회 (원작 0x597 은 미션 하나씩 — 리메이크 미션 창은 목록이 있어 내 기록 전부를 한 번에)</summary>
    [MemoryPackable]
    public partial class C2S_MissionRecordsReq
    {
    }

    /// <summary>미션 하나의 내 기록 (원작 0x598: 클리어 · 점수 · 시간 · 노데쓰 달성 byte×4 + 보상 체크 byte×3)</summary>
    [MemoryPackable]
    public partial class MissionRecordInfo
    {
        public int MissionId { get; set; }
        public bool Cleared { get; set; }
        public bool ScoreOk { get; set; }
        public bool TimeOk { get; set; }
        public bool NoDeathOk { get; set; }
        /// <summary>받은 보상 칸 비트 (1·2·4 = 보상 1~3, 원작 REDCHECK1~3)</summary>
        public byte RewardGot { get; set; }
        public int BestScore { get; set; }
        /// <summary>가장 빠른 클리어 시간(초), 0 = 없음</summary>
        public int BestSeconds { get; set; }
        public int ClearCount { get; set; }
    }

    [MemoryPackable]
    public partial class S2C_MissionRecords
    {
        public List<MissionRecordInfo> Records { get; set; } = new List<MissionRecordInfo>();
    }

    /// <summary>미션 창 [시작] (원작 0x7677 int 미션 키). 결과는 S2C_DungeonEnterResult (던전 입장과 같은 길)</summary>
    [MemoryPackable]
    public partial class C2S_MissionStart
    {
        public int MissionId { get; set; }
        /// <summary>
        /// 미션 상세창 [BOSS] (2026-12-03 사용자 요청, 원작에 없음 — 프로토콜 40): 클리어한 미션을 시작 방 대신 보스 방부터 다시 돌기.
        /// 서버가 클리어 여부 · 보스 방(Shared MissionBossEntryRules)을 검증. 점수 · 퍼펙트 · High Score · 랭킹은 기록 안 함
        /// </summary>
        public bool Boss { get; set; }
    }

    /// <summary>미션 맵(방)에 들어감 — 미션 시작 첫 방이면 First (클라가 mission_title 을 띄움, 원작은 입장 트리거)</summary>
    [MemoryPackable]
    public partial class S2C_MissionEnter
    {
        public int MissionId { get; set; }
        public int MapId { get; set; }
        public bool First { get; set; }
    }

    /// <summary>
    /// 지금 미션 방의 닫힌 문 (GitHub #50 · #51, 프로토콜 42 — 원작 0x585110 처럼 서버가 그 캐릭터의 문 상태를 알려 줌, 04-포털_맵_표지.md §7-1 · §9).
    /// ClosedTo = 이 방에서 아직 못 가는 같은 미션 방(도착 맵). 방에 들어갈 때 · 진행이 바뀌어 열리고 닫힘이 달라질 때 보냄.
    /// 클라는 그 출구의 표지 · 「D 들어간다」 안내 · 이동을 안 함 (원작 닫힌 route). 판정 = 서버 Shared MissionGateRules
    /// </summary>
    [MemoryPackable]
    public partial class S2C_MissionGates
    {
        public int MapId { get; set; }
        public List<int> ClosedTo { get; set; } = new List<int>();
    }

    /// <summary>
    /// 미션 결과 (원작 0x58a: [byte][int 키][short 콤보][short 사망][short 몬스터][short 보스][int 시간(초)][short 팀][short 친구][short 크루][int 합계][byte 클리어]).
    /// 팀·친구·크루 보너스는 중국판 칸이라 뺌(크루 보너스 없음). 한국판 오른쪽 칸(최초 클리어 · 퀘스트 진행 % · 미션 점수 · EXP)은 패킷 위치를 못 찾아 리메이크 칸으로 더함
    /// </summary>
    [MemoryPackable]
    public partial class S2C_MissionResult
    {
        public int MissionId { get; set; }
        /// <summary>0 Fail · 1 Complete · 2 Perfect (MissionRules)</summary>
        public byte Kind { get; set; }
        public short MaxCombo { get; set; }
        public short Deaths { get; set; }
        public short MonsterKills { get; set; }
        public short BossKills { get; set; }
        public int Seconds { get; set; }
        public bool FirstClear { get; set; }
        /// <summary>퀘스트 진행 % (한국판 [퀘스트 진행] — 클리어 퀘스트 완료 = 100)</summary>
        public byte QuestPercent { get; set; }
        /// <summary>미션 점수 — 원작 계산식 없음 (MissionRules.Score)</summary>
        public int Score { get; set; }
        /// <summary>미션 경험치 — 원작 값은 서버(퀘스트 보상)라 클라에 없음. 퀘스트 연결 전까지 0</summary>
        public long Exp { get; set; }
        public bool ScoreOk { get; set; }
        public bool TimeOk { get; set; }
        public bool NoDeathOk { get; set; }
        /// <summary>서버 안에서만 (보내지 않음): [BOSS] 로 들어온 진행의 결과 — 기록(character_mission 점수 · 퍼펙트 · High Score · 랭킹 · 클리어 수)을 저장하지 않음</summary>
        [MemoryPackIgnore]
        public bool NoRecord { get; set; }
    }

    [MemoryPackable]
    public partial class C2S_MissionRankingReq
    {
        public int MissionId { get; set; }
    }

    [MemoryPackable]
    public partial class MissionRankEntry
    {
        public int Rank { get; set; }
        public string Name { get; set; } = "";
        public int Score { get; set; }
        public int Seconds { get; set; }
    }

    /// <summary>미션 랭킹 (원작 0x588: [int 키] 다음 [int 순위][char 이름[14]][int 점수] 반복, 순위 0 = 내 항목)</summary>
    [MemoryPackable]
    public partial class S2C_MissionRanking
    {
        public int MissionId { get; set; }
        public List<MissionRankEntry> Entries { get; set; } = new List<MissionRankEntry>();
        /// <summary>내 순위 (0 = 기록 없음)</summary>
        public int MyRank { get; set; }
        public int MyScore { get; set; }
        public int MySeconds { get; set; }
    }

    /// <summary>파티원 부활 (원작 0xc89 int 대상) — 부활의 생령 (파티) 150000002 를 하나 써서 쓰러진 파티원을 그 자리에서 일으킴</summary>
    [MemoryPackable]
    public partial class C2S_PartyRevive
    {
        public long TargetId { get; set; }
    }

    public enum PartyReviveCode : byte
    {
        Ok = 0,
        /// <summary>대상이 같은 파티·같은 맵의 쓰러진 사람이 아님</summary>
        BadTarget = 1,
        /// <summary>부활의 생령 (파티) 없음</summary>
        NoItem = 2,
        /// <summary>내가 쓰러져 있음</summary>
        Dead = 3,
        Busy = 4,
        DbError = 5,
    }

    [MemoryPackable]
    public partial class S2C_PartyReviveResult
    {
        public PartyReviveCode Code { get; set; }
        public long TargetId { get; set; }
        public string Message { get; set; } = "";
    }
}
