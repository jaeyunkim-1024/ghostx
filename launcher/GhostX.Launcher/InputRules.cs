using System.Text;
using System.Text.RegularExpressions;

namespace GhostX.Launcher;

/// <summary>
/// 가입 입력 규칙 — 서버 ApiSupport(CheckEmail · CheckPassword · CheckAccountName)와 같은 규칙 · 같은 문구.
/// 화면에서 먼저 막아 줄 뿐, 최종 판정은 서버. 서버 규칙이 바뀌면 여기도 맞춘다.
/// </summary>
public static partial class InputRules
{
    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex EmailRx();

    public static string NormalizeEmail(string? email) => (email ?? "").Trim().ToLowerInvariant();

    public static string? CheckEmail(string email) =>
        email.Length is > 0 and <= 254 && EmailRx().IsMatch(email) ? null : "이메일 형식이 올바르지 않습니다.";

    public static string? CheckPassword(string? pw)
    {
        if (pw == null || pw.Length < 8) return "비밀번호는 8자 이상이어야 합니다.";
        if (pw.Length > 64 || Encoding.UTF8.GetByteCount(pw) > 72) return "비밀번호가 너무 깁니다 (영문 기준 64자 이하).";
        return null;
    }

    public static string? CheckAccountName(string name) =>
        name.Length is >= 2 and <= 20 && !name.Any(char.IsControl) ? null : "이름은 2~20자로 입력해 주세요.";

    /// <summary>초대 코드 (전시 피드백 W10 · 서버 AuthEndpoints.NormalizeInvite — 앞뒤 공백 제거 · 대문자). 맞는지는 서버가 판정</summary>
    public static string NormalizeInvite(string? code) => (code ?? "").Trim().ToUpperInvariant();

    public static string? CheckInvite(string code) =>
        code.Length is > 0 and <= 32 ? null : "친구에게 받은 초대 코드를 넣어 주세요.";

    public static string? CheckCode(string code) =>
        code.Length == 6 && code.All(char.IsAsciiDigit) ? null : "인증 코드는 숫자 6자리입니다.";
}
