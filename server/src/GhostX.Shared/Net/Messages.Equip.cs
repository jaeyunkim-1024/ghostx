using System.Collections.Generic;
using MemoryPack;

namespace GhostX.Shared.Net
{
    // 0x0360~0x036F 장비 10칸 · 스탯 포인트 · 명예칭호 (EQUIP 2026-11-28). 근거 01.Rebuild/03.원작_동작_분석/28-장비_능력치_평판_도감.md
    // 장비 칸 번호 = Rules.EquipRules (원작 칸 + 10). 벗기는 예전 C2S_Unequip(칸 번호) 그대로, 결과는 S2C_InventoryDelta(Reason Equip)

    public static partial class MessageRegistry
    {
        public const ushort EquipTo = 0x0360, StatUp = 0x0361, StatReset = 0x0362, CharSheetMsg = 0x0363, EquipResultMsg = 0x0364,
                            TitleListMsg = 0x0365, TitleSet = 0x0366, TitleDelete = 0x0367, TitlePromote = 0x0368, TitleGainedMsg = 0x0369;

        static void AddEquip()
        {
            Add<C2S_EquipTo>(EquipTo);
            Add<C2S_StatUp>(StatUp);
            Add<C2S_StatReset>(StatReset);
            Add<S2C_CharSheet>(CharSheetMsg);
            Add<S2C_EquipResult>(EquipResultMsg);
            Add<S2C_TitleList>(TitleListMsg);
            Add<C2S_TitleSet>(TitleSet);
            Add<C2S_TitleDelete>(TitleDelete);
            Add<C2S_TitlePromote>(TitlePromote);
            Add<S2C_TitleGained>(TitleGainedMsg);
        }
    }

    /// <summary>접속 때 DB 의 스탯 · 칭호 (S2C_AuthResult.Equip — migration 010)</summary>
    [MemoryPackable]
    public partial class CharEquipInfo
    {
        /// <summary>분배한 힘 · 기 · 체 · 속 · 인 (원작 phone_info STR · SPR · VIT · DEX · PAT, 시작 10)</summary>
        public short[] Stats { get; set; } = { 10, 10, 10, 10, 10 };
        /// <summary>능력치 초기화 추가 횟수 (아이템 등 — 원작 s_00688 "능력치 초기화 횟수 1회 상승", character.stat_reset_count)</summary>
        public int ResetCount { get; set; }
        /// <summary>능력치 초기화 쓴 횟수 (character.stat_reset_used — migration 018). 남은 = 받은(레벨) + 추가 − 쓴</summary>
        public int ResetUsed { get; set; }
        /// <summary>장착한 명예칭호 (0 = 없음)</summary>
        public int TitleId { get; set; }
        public List<TitleInfo> Titles { get; set; } = new List<TitleInfo>();
        /// <summary>요괴병기 도감 등록 수 (character_arm_dogam — 칭호 조건 "N레벨에 요괴병기 M개 등록")</summary>
        public int DogamCount { get; set; }
        /// <summary>서버 안에서만 (클라로 안 보냄): 옷 uid → 결합된 소마 아이템 (character_item_soma — 능력치 합산)</summary>
        [MemoryPackIgnore]
        public Dictionary<long, int> Somas { get; set; } = new Dictionary<long, int>();
        /// <summary>서버 안에서만: 아이템 uid → 노란 옵션 3줄 [종류1, 값1, 종류2, 값2, 종류3, 값3] (character_item_option)</summary>
        [MemoryPackIgnore]
        public Dictionary<long, int[]> ItemOptions { get; set; } = new Dictionary<long, int[]>();
        /// <summary>서버 안에서만 (PTREE): 스킬트리 초기화 쓴 횟수 (character.passive_reset_used — migration 023). 클라는 S2C_PassiveInfo.ResetsLeft 로 받음</summary>
        [MemoryPackIgnore]
        public int PassiveResetUsed { get; set; }
    }

    [MemoryPackable]
    public partial class TitleInfo
    {
        public int TitleId { get; set; }
        /// <summary>대기 명예칭호 (원작 HIS_STANDBY — 목록이 가득 찼을 때 들어온 것)</summary>
        public bool Standby { get; set; }
        /// <summary>기한 (유닉스 초, 0 = 무기한 — 원작 기한 길이는 서버 값, 리메이크는 무기한)</summary>
        public long ExpiresAt { get; set; }
    }

    /// <summary>가방 아이템을 장비 칸에 (Slot = EquipRules 칸 11~20 · 0 = 종류로 고름). 결과 S2C_InventoryDelta(Equip) + S2C_CharSheet, 실패 S2C_EquipResult</summary>
    [MemoryPackable]
    public partial class C2S_EquipTo
    {
        public long ItemUid { get; set; }
        public byte Slot { get; set; }
    }

    /// <summary>스탯 + 단추 (원작: 남은 포인트가 있을 때만, 1포인트씩). Stat 0 힘 · 1 기 · 2 체 · 3 속 · 4 인</summary>
    [MemoryPackable]
    public partial class C2S_StatUp
    {
        public byte Stat { get; set; }
    }

    /// <summary>[능력치초기화] (원작 확인 s_00800 → 패킷 0xbe4 추정) — 다섯 스탯 10, 횟수 −1</summary>
    [MemoryPackable]
    public partial class C2S_StatReset
    {
    }

    /// <summary>
    /// 캐릭터 정보 창 숫자 (원작 phone_info — 창 값 = 서버가 보낸 값 그대로, 중국판 exe 0x6ee731).
    /// 접속 · 레벨업 · 장비 · 스탯 · 칭호가 바뀔 때.
    /// </summary>
    [MemoryPackable]
    public partial class S2C_CharSheet
    {
        /// <summary>분배한 스탯 (막대 1겹)</summary>
        public short[] Base { get; set; } = System.Array.Empty<short>();
        /// <summary>최종 스탯 = 분배 + 요괴병기 + 옵션 (숫자 · 막대 2겹)</summary>
        public short[] Total { get; set; } = System.Array.Empty<short>();
        public int Points { get; set; }
        /// <summary>남은 능력치 초기화 횟수 (원작 "남은 횟수 %d회" s_00798)</summary>
        public int ResetCount { get; set; }
        /// <summary>스탯 시작 · 초기화 값 (운영값 stat.start_stat — 클라가 "이미 초기화 상태" s_00799 판단에 씀)</summary>
        public short StartStat { get; set; } = 10;
        public int PhysAtk { get; set; }
        public int PhysDef { get; set; }
        public int MagAtk { get; set; }
        public int MagDef { get; set; }
        /// <summary>크리티컬 · 방어율 (천분율 — 화면 "%d%%" 는 ÷10)</summary>
        public short CritPermille { get; set; }
        public short DefRatePermille { get; set; }
        public int MaxHp { get; set; }
        public int MaxMp { get; set; }
        public int TitleId { get; set; }
    }

    /// <summary>장비 · 스탯 · 칭호 요청 결과 (Op = Rules.EquipOp, Code = Rules.EquipCode — 문구 EquipRules.Text)</summary>
    [MemoryPackable]
    public partial class S2C_EquipResult
    {
        public byte Op { get; set; }
        public byte Code { get; set; }
        public int Arg { get; set; }
    }

    /// <summary>명예칭호 목록 (원작 reputation.xml "명예칭호 변경" — 목록 · 대기 명예칭호)</summary>
    [MemoryPackable]
    public partial class S2C_TitleList
    {
        public List<TitleInfo> Titles { get; set; } = new List<TitleInfo>();
        public int Current { get; set; }
    }

    /// <summary>[변경] (TitleId 0 = 해제 — 원작 s_00599 "없음 (명예칭호 장착 해제)")</summary>
    [MemoryPackable]
    public partial class C2S_TitleSet
    {
        public int TitleId { get; set; }
    }

    /// <summary>[삭제] (원작 확인 s_00598)</summary>
    [MemoryPackable]
    public partial class C2S_TitleDelete
    {
        public int TitleId { get; set; }
    }

    /// <summary>[정식] 대기 명예칭호 → 목록</summary>
    [MemoryPackable]
    public partial class C2S_TitlePromote
    {
        public int TitleId { get; set; }
    }

    /// <summary>
    /// 명예칭호 획득 (원작 패킷 = 결과 byte 0 성공 · 0xf8 이미 있음 s_01839 · 0xfb 가득 s_01838 + 칭호 + byte 대기열 + 기한 — 중국판 exe 0x587190).
    /// Dropped = 대기열이 차 있어 지운 칭호 (원작 s_01926 "대기열의 칭호가 삭제 됩니다")
    /// </summary>
    [MemoryPackable]
    public partial class S2C_TitleGained
    {
        public byte Result { get; set; }
        public int TitleId { get; set; }
        public bool Standby { get; set; }
        public long ExpiresAt { get; set; }
        public int Dropped { get; set; }
    }
}
