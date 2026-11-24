using System.Security.Cryptography;
using System.Text;

namespace GhostX.Server.Core.Auth;

/// <summary>비밀번호 BCrypt(work 11) · 인증 코드 생성/해시 (설계 06 §2-2, §4-7)</summary>
public static class Passwords
{
    public const int WorkFactor = 11;

    public static string Hash(string password) => BCrypt.Net.BCrypt.HashPassword(password, WorkFactor);

    public static bool Verify(string password, string hash)
    {
        try { return BCrypt.Net.BCrypt.Verify(password, hash); }
        catch (BCrypt.Net.SaltParseException) { return false; }
    }

    /// <summary>6자리 숫자 (앞자리 0 포함)</summary>
    public static string NewEmailCode() => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");

    /// <summary>인증 코드 해시: SHA-256(email + ":" + code). 코드는 10분·5회라 BCrypt 까지는 불필요</summary>
    public static string HashCode(string email, string code) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(email + ":" + code)));

    public static bool CodeMatches(string email, string code, string storedHash) =>
        CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(HashCode(email, code)),
            Encoding.ASCII.GetBytes(storedHash));
}
