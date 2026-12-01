using System.Collections.Generic;

namespace GhostX.Shared.Api
{
    // REST API 요청·응답 (설계 06 §3-2). 서버(System.Text.Json, camelCase)와 Unity 클라가 같은 클래스를 쓴다.
    // Unity C# 9 / netstandard2.1 이라 record 대신 일반 클래스.

    /// <summary>모든 실패 응답 본문. Code 는 기계용, Message 는 사용자에게 보여줄 한국어.</summary>
    public sealed class ApiError
    {
        public string Code { get; set; } = "";
        public string Message { get; set; } = "";
    }

    public static class ApiErrorCodes
    {
        public const string InvalidInput = "invalid_input";
        public const string EmailTaken = "email_taken";
        public const string TooSoon = "too_soon";
        public const string CodeInvalid = "code_invalid";
        public const string CodeExpired = "code_expired";
        public const string LoginFailed = "login_failed";
        public const string AccountDisabled = "account_disabled";
        public const string SlotTaken = "slot_taken";
        public const string NameTaken = "name_taken";
        public const string NotFound = "not_found";
        public const string CharacterOnline = "character_online";
        public const string RateLimited = "rate_limited";
        public const string MailFailed = "mail_failed";
        /// <summary>원작 s_01798 "크루에 소속된 캐릭터는 삭제할 수 없습니다." (26-거래_친구_마켓_크루.md §7)</summary>
        public const string CrewMember = "crew_member";
        /// <summary>초대 코드 없음 · 틀림 · 막힘 (어느 쪽인지 밝히지 않음) — 마이그레이션 025</summary>
        public const string InviteInvalid = "invite_invalid";
        public const string InviteExpired = "invite_expired";
        public const string InviteUsedUp = "invite_used_up";
    }

    // ---- 가입·로그인 ----

    public sealed class EmailCodeRequest
    {
        public string Email { get; set; } = "";
        /// <summary>초대 코드 (2026-11-29 BOARD · 전시 피드백 W10 — 친구만 가입, 메일 보내기 전에 검사). 마이그레이션 025</summary>
        public string InviteCode { get; set; } = "";
    }

    public sealed class RegisterRequest
    {
        /// <summary>초대 코드 (필수, 가입 성공 때 사용 횟수 +1). 마이그레이션 025</summary>
        public string InviteCode { get; set; } = "";
        public string Email { get; set; } = "";
        public string Code { get; set; } = "";
        public string Password { get; set; } = "";
        public string Name { get; set; } = "";
    }

    public sealed class LoginRequest
    {
        public string Email { get; set; } = "";
        public string Password { get; set; } = "";
    }

    public sealed class LoginResponse
    {
        public string AccessToken { get; set; } = "";
        /// <summary>만료까지 초 (설계: 1시간)</summary>
        public int ExpiresIn { get; set; }
        public string Name { get; set; } = "";
    }

    // ---- 캐릭터 ----

    public sealed class CharacterSummary
    {
        public long Id { get; set; }
        public int Slot { get; set; }
        public string Name { get; set; } = "";
        /// <summary>0 남 1 여</summary>
        public int Gender { get; set; }
        public int AppearanceId { get; set; }
        public int Level { get; set; }
        /// <summary>장착 무기의 요괴병기 계열 (data/families.csv). 무기가 없으면 0</summary>
        public int FamilyId { get; set; }
        public int WeaponItemId { get; set; }
        public int MapId { get; set; }
        /// <summary>
        /// 입은 의상 아이템 번호 (EquipRules.CostumeSlots 순서 = 머리 · 상의 · 하의 · 장갑 · 신발, 빈 칸 0) — 캐릭터 선택 로비 겉모습 (2026-12-01).
        /// 인게임 EntityInfo.Costumes 와 같은 규칙. 원작 캐릭터 목록도 장비 11칸을 캐릭터마다 보내 같은 부위 모델을 입힘 (중국판 hmzy.exe 0x581a87 · 0x412540)
        /// </summary>
        public List<int> Costumes { get; set; } = new List<int>();
    }

    public sealed class CharacterListResponse
    {
        public int MaxSlots { get; set; }
        public List<CharacterSummary> Characters { get; set; } = new List<CharacterSummary>();
    }

    /// <summary>직업 없음 — 성별·외형 + 시작 요괴병기 계열(그 계열 T1 무기 지급)</summary>
    public sealed class CreateCharacterRequest
    {
        public int Slot { get; set; }
        public string Name { get; set; } = "";
        public int Gender { get; set; }
        public int AppearanceId { get; set; }
    }

    public sealed class EnterResponse
    {
        /// <summary>게임 서버 입장 티켓 (JWT 30초, 1회용)</summary>
        public string Ticket { get; set; } = "";
        public string Host { get; set; } = "";
        public int Port { get; set; }
    }
}
