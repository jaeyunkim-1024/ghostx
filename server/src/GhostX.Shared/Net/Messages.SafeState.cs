using MemoryPack;

namespace GhostX.Shared.Net
{
    // 0x010F 퀘스트 대화 · 이벤트 장면 동안 몬스터 상호작용 없음 (사용자 지정 2026-11-30, 프로토콜 33).
    // 원작(중국판 hmzy.exe)은 장면 · 대화를 서버에 알리지 않음(클라 입력 잠금 0x4316e0 만) → 리메이크 추가 패킷. 판정 기준 = Rules/SafeStateRules.cs

    /// <summary>보호 종류</summary>
    public enum SafeKind : byte
    {
        /// <summary>NPC 대화 세션 (D 로 말 건 뒤 그 NPC 에서 연 창이 모두 닫힐 때까지) — Id = NPC 번호</summary>
        Talk = 1,
        /// <summary>이벤트 장면 · 장면 입력 잠금(맵 입장 장면 전 대기 · 조사 성공 카메라) — Id = 장면 번호(0 = 장면 없는 잠금),
        /// 음수 = 리메이크 연출(SafeStateRules.EvolveSceneId −1 요괴병기 진화 장면 · TutorialLockId −2 튜토리얼 입력 잠금)</summary>
        Scene = 2,
        /// <summary>휴대폰 전화 대화창 (수락 제안 · 수락 뒤 대사 · 거절 대사 · 보고 대화 — 창이 닫힐 때까지) — Id = 퀘스트 번호 (피드백 #39 2026-12-01, 프로토콜 35).
        /// 서버가 건 전화(S2C_QuestPhoneCall · FinishPhone 달성)에만 인정, 한 번 쓰면 끝 (SafeStateRules.PhoneMaxSeconds)</summary>
        Phone = 3,
        /// <summary>인게임 [리포트] 창 (단추를 누른 순간부터 창이 닫힐 때까지 — 보내기 완료 · 취소 · Esc · 실패 후 닫기) — Id 안 씀 (사용자 지정 2026-12-04, 프로토콜 44).
        /// 원작에 없는 리메이크 기능 → 원작 근거 없음, NPC 대화 보호와 같은 수준 (SafeStateRules.ReportMaxSeconds)</summary>
        Report = 4,
    }

    /// <summary>대화 · 장면 시작/끝 알림 (답장 없음 — 서버가 인정하지 않으면 Warning 로그, 보호 없음)</summary>
    [MemoryPackable]
    public partial class C2S_SafeState
    {
        public SafeKind Kind { get; set; }
        public bool On { get; set; }
        public int Id { get; set; }
        /// <summary>장면: 남은 예상 초 (서버가 SafeStateRules.SceneSeconds 로 자름). 대화는 안 씀</summary>
        public float Seconds { get; set; }
    }

    public static partial class MessageRegistry
    {
        public const ushort SafeState = 0x010F;

        static void AddSafeState()
        {
            Add<C2S_SafeState>(SafeState);
        }
    }
}
