using MemoryPack;

namespace GhostX.Shared.Net
{
    // 0x022x 캐릭터 패시브 트리. 근거 01.Rebuild/03.원작_동작_분석/29-캐릭터_패시브_트리.md §2

    public static partial class MessageRegistry
    {
        public const ushort PassiveLearn = 0x0220, PassiveReset = 0x0221, PassiveInfo = 0x0222, PassiveResultMsg = 0x0223;

        static void AddPassiveTree()
        {
            Add<C2S_PassiveLearn>(PassiveLearn);
            Add<C2S_PassiveReset>(PassiveReset);
            Add<S2C_PassiveInfo>(PassiveInfo);
            Add<S2C_PassiveResult>(PassiveResultMsg);
        }
    }

    /// <summary>찍기 (원작 0xd4b: int = 다음 레벨의 passiveskillmap 효과 번호 — 중국판 exe 0x6f6fb0)</summary>
    [MemoryPackable]
    public partial class C2S_PassiveLearn
    {
        public int MapId { get; set; }
    }

    /// <summary>
    /// 초기화 — 원작 아이템 「스킬의 재계약」(240000002) 사용 (확인 s_01410). ItemUid = 가방의 그 아이템.
    /// ByCount = 캐릭터 정보 창 [스킬트리초기화] (사용자 요청 2026-11-29 — 아이템 대신 횟수 1 사용, ItemUid 무시)
    /// </summary>
    [MemoryPackable]
    public partial class C2S_PassiveReset
    {
        public long ItemUid { get; set; }
        public bool ByCount { get; set; }
    }

    /// <summary>
    /// 패시브 상태 (원작 0xd48: short 남은 · short 사용 · byte n · int×n 배운 효과 번호 — exe 0x5aafd0).
    /// 접속 때 · 찍기 성공(Reason Learn → 원작 소리 ui_btn_02) · 초기화(Reason Reset → 원작 0xd4d 처럼 창 엶)
    /// MapIds = 패시브마다 지금 레벨의 효과 번호
    /// </summary>
    [MemoryPackable]
    public partial class S2C_PassiveInfo
    {
        public short Remaining { get; set; }
        public short Used { get; set; }
        public int[] MapIds { get; set; } = System.Array.Empty<int>();
        /// <summary>Rules.PassiveInfoReason</summary>
        public byte Reason { get; set; }
        /// <summary>남은 스킬트리 초기화 횟수 (정보 창 [스킬트리초기화] — 받은(레벨) − 쓴, PassiveTreeRules.ResetsLeft)</summary>
        public short ResetsLeft { get; set; }
    }

    /// <summary>찍기·초기화 실패 (원작 0xd4c: sbyte 결과 — Rules.PassiveResult)</summary>
    [MemoryPackable]
    public partial class S2C_PassiveResult
    {
        public sbyte Result { get; set; }
        public int MapId { get; set; }
    }
}
