using MemoryPack;

namespace GhostX.Shared.Net
{
    // 0x010C ESC 메뉴 멈춤 (QA 47, 2026-11-30 사용자 "ESC 누르면 게임 배경 딤 깔리고 멈춰야함")
    // 원작(중국판 hmzy.exe): ESC 시스템 메뉴 gstar_syspop(UI +0x12c)는 열려 있는 동안 키를 ESC 말고 모두 버리고(0x472b5f) 다른 창 클릭도 버림(0x47cb94),
    // 서버에 보내는 패킷은 없음(보이기 0x6bef40 — 화면 딤 · 일시정지 없음) → 원작 세계는 계속 돎. 리메이크는 사용자 지정으로
    // **나만 있는 인스턴스 방(튜토리얼 · 미션 방)** 이면 서버가 그 방 몬스터 AI · 지속 피해 · 드롭 만료 · 미션 시간을 멈춤. 공용 맵(마을 · 필드)·여럿 있는 방은 멈추지 않음.

    /// <summary>ESC 메뉴를 열고 닫음 (On = 연 상태). 서버는 나만 있는 인스턴스 방일 때만 멈춤, 답장 없음</summary>
    [MemoryPackable]
    public partial class C2S_GamePause
    {
        public bool On { get; set; }
    }

    public static partial class MessageRegistry
    {
        public const ushort GamePause = 0x010C;

        static void AddPause()
        {
            Add<C2S_GamePause>(GamePause);
        }
    }
}
