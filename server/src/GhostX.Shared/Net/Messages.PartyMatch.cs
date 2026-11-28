using MemoryPack;

namespace GhostX.Shared.Net
{
    // 0x0A00~0x0A0F 파티 찾기 (원작 「파티매칭 시스템」). 근거 01.Rebuild/03.원작_동작_분석/36-파티_찾기.md
    // 결과 번호 = 원작 그대로 (중국판 exe 0x5bc710 결과표 — Rules/PartyMatchRules.cs 의 PartyMatchCode · 문장 s_01335~s_01346)

    public static partial class MessageRegistry
    {
        public const ushort PartyMatchApply = 0x0A00, PartyMatchCancel = 0x0A01, PartyMatchResult = 0x0A02;

        static void AddPartyMatch()
        {
            Add<C2S_PartyMatchApply>(PartyMatchApply);
            Add<C2S_PartyMatchCancel>(PartyMatchCancel);
            Add<S2C_PartyMatchResult>(PartyMatchResult);
        }
    }

    /// <summary>파티매칭 창 [신청] — 미션 번호 (본편 &lt; 1000 · 미궁 ≥ 1000). 파티 중이면 파티장만 (파티 전체가 신청됨)</summary>
    [MemoryPackable]
    public partial class C2S_PartyMatchApply
    {
        public int MissionId { get; set; }
    }

    /// <summary>진행창 [매칭신청 취소] → 확인 상자 「파티매칭을 중지하시겠습니까?」 예</summary>
    [MemoryPackable]
    public partial class C2S_PartyMatchCancel
    {
    }

    /// <summary>
    /// 신청 · 취소 · 모집 완료 결과 (그 신청에 든 사람 모두에게). Code = 원작 번호 (PartyMatchCode).
    /// 0 = 신청됨(MissionId 로 신청 중) · 1 = 취소됨(신청 해제) · −11 = 모집 완료(신청 해제, 이어서 S2C_PartyState) · 그 밖 음수 = 거절(상태 그대로)
    /// </summary>
    [MemoryPackable]
    public partial class S2C_PartyMatchResult
    {
        public sbyte Code { get; set; }
        public int MissionId { get; set; }
        /// <summary>그 미션 대기 인원 (신청 성공 때, 리메이크 — 원작 한국판 화면에 자리 없음 · 로그용)</summary>
        public int Waiting { get; set; }
    }
}
