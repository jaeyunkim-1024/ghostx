using System.Text.RegularExpressions;
using GhostX.Shared.Api;
using GhostX.Shared.Data;

namespace GhostX.Api;

/// <summary>오류 응답 · 입력 규칙 · 정적 데이터 찾기</summary>
public static partial class ApiSupport
{
    public static IResult Error(int status, string code, string message) =>
        Results.Json(new ApiError { Code = code, Message = message }, statusCode: status);

    public static IResult Bad(string message) => Error(StatusCodes.Status400BadRequest, ApiErrorCodes.InvalidInput, message);

    // ---- 입력 규칙 ----

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex EmailRx();

    /// <summary>캐릭터 이름: 한글·영문·숫자 2~12자</summary>
    [GeneratedRegex(@"^[가-힣A-Za-z0-9]{2,12}$")]
    private static partial Regex CharNameRx();

    public static string NormalizeEmail(string? email) => (email ?? "").Trim().ToLowerInvariant();

    public static string? CheckEmail(string email) =>
        email.Length is > 0 and <= 254 && EmailRx().IsMatch(email) ? null : "이메일 형식이 올바르지 않습니다.";

    /// <summary>비밀번호 8~64자 (BCrypt 는 72바이트까지만 보므로 UTF-8 72바이트 이하)</summary>
    public static string? CheckPassword(string? pw)
    {
        if (pw == null || pw.Length < 8) return "비밀번호는 8자 이상이어야 합니다.";
        if (pw.Length > 64 || System.Text.Encoding.UTF8.GetByteCount(pw) > 72) return "비밀번호가 너무 깁니다 (영문 기준 64자 이하).";
        return null;
    }

    /// <summary>계정 이름(가입 시) 2~20자, 앞뒤 공백 제거, 제어 문자 금지</summary>
    public static string? CheckAccountName(string name) =>
        name.Length is >= 2 and <= 20 && !name.Any(char.IsControl) ? null : "이름은 2~20자로 입력해 주세요.";

    public static string? CheckCharacterName(string name) =>
        CharNameRx().IsMatch(name) ? null : "캐릭터 이름은 한글·영문·숫자 2~12자입니다 (띄어쓰기·기호 불가).";

    // ---- 정적 데이터 ----

    public static MapDef TownMap(GameData data) =>
        data.Maps.Values.Where(m => m.Kind == MapKind.Town).OrderBy(m => m.Id).First();
}
