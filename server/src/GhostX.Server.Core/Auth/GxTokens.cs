using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace GhostX.Server.Core.Auth;

/// <summary>
/// JWT 발급·검증 (설계 06 §3-2). 비밀키 하나(HS256)를 API·게임 서버가 공유한다 — 설정 Jwt:Key (환경변수 Jwt__Key, 32바이트 이상).
/// - accessToken: API 호출용 1시간 (typ=access, sub=accountId)
/// - ticket: 게임 서버 입장용 30초 1회용 (typ=ticket, aud=gameserver, accountId·charId·jti). 게임 서버는 서명만 검증하고 jti 를 기억해 재사용 차단.
/// </summary>
public sealed class GxTokens
{
    public const string Issuer = "ghostx-api";
    public const string AccessAudience = "ghostx-api";
    public const string TicketAudience = "ghostx-gameserver";
    public const string ClaimType = "typ";
    public const string ClaimCharId = "cid";

    public static readonly TimeSpan AccessLifetime = TimeSpan.FromHours(1);
    public static readonly TimeSpan TicketLifetime = TimeSpan.FromSeconds(30);

    public SymmetricSecurityKey Key { get; }
    readonly JsonWebTokenHandler _handler = new() { SetDefaultTimesOnTokenCreation = false };
    readonly TimeProvider _time;

    public GxTokens(string key, TimeProvider? time = null)
    {
        if (string.IsNullOrEmpty(key) || Encoding.UTF8.GetByteCount(key) < 32)
            throw new ArgumentException("Jwt:Key 는 32바이트 이상이어야 함 (deploy/.env 의 JWT_KEY)", nameof(key));
        Key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key));
        _time = time ?? TimeProvider.System;
    }

    public string IssueAccess(long accountId)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        return _handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = AccessAudience,
            IssuedAt = now,
            NotBefore = now,
            Expires = now + AccessLifetime,
            Claims = new Dictionary<string, object> { [JwtRegisteredClaimNames.Sub] = accountId.ToString(), [ClaimType] = "access" },
            SigningCredentials = new SigningCredentials(Key, SecurityAlgorithms.HmacSha256),
        });
    }

    public string IssueTicket(long accountId, long charId)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        return _handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = TicketAudience,
            IssuedAt = now,
            NotBefore = now,
            Expires = now + TicketLifetime,
            Claims = new Dictionary<string, object>
            {
                [JwtRegisteredClaimNames.Sub] = accountId.ToString(),
                [ClaimCharId] = charId.ToString(),
                [JwtRegisteredClaimNames.Jti] = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)),
                [ClaimType] = "ticket",
            },
            SigningCredentials = new SigningCredentials(Key, SecurityAlgorithms.HmacSha256),
        });
    }

    /// <summary>API 인증 미들웨어(JwtBearer)용 검증 설정</summary>
    public TokenValidationParameters AccessValidation() => Validation(AccessAudience);

    public TokenValidationParameters Validation(string audience) => new()
    {
        ValidIssuer = Issuer,
        ValidAudience = audience,
        IssuerSigningKey = Key,
        ValidateIssuerSigningKey = true,
        ValidateLifetime = true,
        ClockSkew = TimeSpan.FromSeconds(5),
        ValidAlgorithms = new[] { SecurityAlgorithms.HmacSha256 },
        LifetimeValidator = (nb, exp, _, _) =>
        {
            var now = _time.GetUtcNow().UtcDateTime;
            return (nb == null || nb <= now.AddSeconds(5)) && exp != null && exp > now.AddSeconds(-5);
        },
    };

    public sealed record Ticket(long AccountId, long CharId, string Jti, DateTime ExpiresUtc);

    /// <summary>게임 서버: 티켓 서명·만료·용도 검증. jti 재사용 확인은 호출한 쪽(메모리)에서.</summary>
    public async Task<Ticket?> ValidateTicketAsync(string token)
    {
        var r = await _handler.ValidateTokenAsync(token, Validation(TicketAudience));
        if (!r.IsValid) return null;
        var c = r.Claims;
        string? Get(string k) => c.TryGetValue(k, out var v) ? v?.ToString() : null;
        if (Get(ClaimType) != "ticket") return null;
        if (!long.TryParse(Get(JwtRegisteredClaimNames.Sub), out var acc)) return null;
        if (!long.TryParse(Get(ClaimCharId), out var cid)) return null;
        var jti = Get(JwtRegisteredClaimNames.Jti);
        if (string.IsNullOrEmpty(jti)) return null;
        return new Ticket(acc, cid, jti, r.SecurityToken.ValidTo);
    }

    /// <summary>API: 인증된 사용자 → accountId</summary>
    public static long AccountId(ClaimsPrincipal user)
    {
        var s = user.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        return long.TryParse(s, out var id) ? id : throw new UnauthorizedAccessException("토큰에 계정 ID 없음");
    }
}
