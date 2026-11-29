using MemoryPack;

namespace GhostX.Shared.Net
{
    // 0x0605~0x0607 튜토리얼 (C1 2026-11-29). 근거 01.Rebuild/00.설계/11-튜토리얼_시작_스토리.md
    // 원작: 튜토리얼 시작 = 서버 패킷 0x606 (중국판 hmzy.exe 0x585f90 → 맵 11). 튜토리얼 안의 진행(맵 이동 · 고르기)은 원작 클라 혼자 했지만
    // 리메이크는 서버 인스턴스 방이라 고르기 · 끝만 메시지로 (맵 이동은 기존 C2S_UseExit).

    public static partial class MessageRegistry
    {
        public const ushort TutorialChoose = 0x0605, TutorialResult = 0x0606, TutorialFinish = 0x0607;

        static void AddTutorial()
        {
            Add<C2S_TutorialChoose>(TutorialChoose);
            Add<S2C_TutorialResult>(TutorialResult);
            Add<C2S_TutorialFinish>(TutorialFinish);
        }
    }

    /// <summary>통제구역에서 데리고 나갈 요괴병기 고르기 (TutorialRules.ChoiceWeapons 순번 0~2)</summary>
    [MemoryPackable]
    public partial class C2S_TutorialChoose
    {
        public byte Index { get; set; }
    }

    public enum TutorialResultCode : byte { Ok = 0, NotHere = 1, Already = 2, Far = 3, NoWeapon = 4, Busy = 5, DbError = 6 }

    /// <summary>고르기 결과 (Ok 면 장착 요괴병기가 바뀐 S2C_InventoryDelta · 외형 알림이 따로 감)</summary>
    [MemoryPackable]
    public partial class S2C_TutorialResult
    {
        public TutorialResultCode Code { get; set; }
        public int ArmItemId { get; set; }
        public string Message { get; set; } = "";
    }

    /// <summary>옥상 끝 장면(es5)이 끝남 → 서버가 튜토리얼을 마치고 미션 1 로</summary>
    [MemoryPackable]
    public partial class C2S_TutorialFinish
    {
    }
}
