using MemoryPack;

namespace GhostX.Shared.Net
{
    // 0x0115 ~ 0x0116 인게임 리포트(사용자 요청 2026-12-04 — 원작에 없는 리메이크 기능): 화면 왼쪽 아래 [리포트] → 스크린샷 + 본문 → 피드백 게시판 QA 글.
    // 글 등록은 API(/feedback/form)가 하고, 게임 클라는 런처가 넘긴 1시간짜리 액세스 토큰이 이미 만료됐을 수 있으므로
    // 지금 접속한 게임 세션(입장 티켓으로 인증된 계정)으로 게임 서버에게 새 액세스 토큰을 받아 씀. 같은 비밀키(Jwt:Key) · 같은 계정이라 권한이 늘지 않음.

    /// <summary>API 액세스 토큰 요청 (게임 중에만). 서버는 S2C_ApiToken 으로 답함 — 너무 잦으면(세션당 3초에 1번) Token 빈 값 + Error</summary>
    [MemoryPackable]
    public partial class C2S_ApiTokenReq
    {
    }

    [MemoryPackable]
    public partial class S2C_ApiToken
    {
        /// <summary>API 액세스 토큰 (JWT, typ=access). 빈 값 = 실패 (Error 에 한글 사유)</summary>
        public string Token { get; set; } = "";
        public int ExpiresInSeconds { get; set; }
        public string Error { get; set; } = "";
    }

    public static partial class MessageRegistry
    {
        public const ushort ApiTokenReq = 0x0115, ApiToken = 0x0116;

        static void AddReport()
        {
            Add<C2S_ApiTokenReq>(ApiTokenReq);
            Add<S2C_ApiToken>(ApiToken);
        }
    }
}
