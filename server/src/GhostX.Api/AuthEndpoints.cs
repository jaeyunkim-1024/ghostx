using Dapper;
using GhostX.Server.Core.Auth;
using GhostX.Server.Core.Db;
using GhostX.Server.Core.Mail;
using GhostX.Shared.Api;
using MySqlConnector;
using static GhostX.Api.ApiSupport;

namespace GhostX.Api;

/// <summary>가입·로그인 (설계 06 §3-2). 시간 비교는 전부 DB 의 NOW() 기준.</summary>
public static class AuthEndpoints
{
    public const int CodeTtlMinutes = 10;
    public const int ResendSeconds = 60;
    public const int MaxAttempts = 5;

    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/auth").RequireRateLimiting(RateLimits.Auth);
        g.MapPost("/email-code", EmailCode);
        g.MapPost("/register", Register);
        g.MapPost("/login", Login);
    }

    // ---- 초대 코드 (마이그레이션 025, 전시 피드백 W10 — 친구만 가입) ----

    sealed class InviteRow
    {
        public int MaxUses { get; set; }
        public int UsedCount { get; set; }
        public int Expired { get; set; }
        public int Disabled { get; set; }
    }

    public static string NormalizeInvite(string? code) => (code ?? "").Trim().ToUpperInvariant();

    /// <summary>
    /// 초대 코드 검사. 없음 · 틀림 · 막힘은 같은 문구(코드가 있는지 흘리지 않음), 기한 지남 · 횟수 다 씀은 구분.
    /// tx 가 있으면 FOR UPDATE 로 잠금 (가입 때 used_count +1 과 같은 트랜잭션 — 동시에 가입해도 max_uses 를 넘지 않음).
    /// </summary>
    static async Task<IResult?> CheckInvite(System.Data.Common.DbConnection c, string code, System.Data.Common.DbTransaction? tx)
    {
        if (code.Length is 0 or > 32) return Error(400, ApiErrorCodes.InviteInvalid, "초대 코드가 올바르지 않습니다. 친구에게 받은 초대 코드를 넣어 주세요.");
        var r = await c.QuerySingleOrDefaultAsync<InviteRow>(
            "SELECT max_uses AS MaxUses, used_count AS UsedCount, IF(expires_at IS NOT NULL AND expires_at < NOW(), 1, 0) AS Expired, disabled AS Disabled FROM invite_code WHERE code = @code"
            + (tx != null ? " FOR UPDATE" : ""), new { code }, tx);
        if (r == null || r.Disabled != 0) return Error(400, ApiErrorCodes.InviteInvalid, "초대 코드가 올바르지 않습니다. 친구에게 받은 초대 코드를 넣어 주세요.");
        if (r.Expired != 0) return Error(400, ApiErrorCodes.InviteExpired, "기한이 지난 초대 코드입니다. 새 초대 코드를 받아 주세요.");
        if (r.UsedCount >= r.MaxUses) return Error(400, ApiErrorCodes.InviteUsedUp, "가입 인원이 다 찬 초대 코드입니다. 새 초대 코드를 받아 주세요.");
        return null;
    }

    /// <summary>6자리 인증 코드 발송 (초대 코드가 쓸 수 없으면 메일 보내기 전에 거부, 이미 가입된 이메일이면 거부, 60초 안 재발송 거부)</summary>
    static async Task<IResult> EmailCode(EmailCodeRequest req, GxDb db, IEmailSender mail, ILogger<Program> log, CancellationToken ct)
    {
        var email = NormalizeEmail(req.Email);
        if (CheckEmail(email) is { } e) return Bad(e);

        await using var c = await db.OpenAsync(ct);
        if (await CheckInvite(c, NormalizeInvite(req.InviteCode), null) is { } inviteErr) return inviteErr;
        if (await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM account WHERE email = @email", new { email }) > 0)
            return Error(409, ApiErrorCodes.EmailTaken, "이미 가입된 이메일입니다.");

        var recent = await c.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM email_verification WHERE email = @email AND sent_at > NOW() - INTERVAL @sec SECOND",
            new { email, sec = ResendSeconds });
        if (recent > 0) return Error(429, ApiErrorCodes.TooSoon, $"인증 코드는 {ResendSeconds}초 뒤에 다시 받을 수 있습니다.");

        var code = Passwords.NewEmailCode();
        await c.ExecuteAsync(
            """
            INSERT INTO email_verification (email, code_hash, expires_at, attempts, sent_at)
            VALUES (@email, @hash, NOW() + INTERVAL @ttl MINUTE, 0, NOW())
            ON DUPLICATE KEY UPDATE code_hash = VALUES(code_hash), expires_at = VALUES(expires_at), attempts = 0, sent_at = VALUES(sent_at)
            """,
            new { email, hash = Passwords.HashCode(email, code), ttl = CodeTtlMinutes });

        try
        {
            await mail.SendVerificationCodeAsync(email, code, ct);
        }
        catch (Exception ex)
        {
            log.LogError(ex, "인증 메일 발송 실패");
            await c.ExecuteAsync("DELETE FROM email_verification WHERE email = @email", new { email });
            return Error(502, ApiErrorCodes.MailFailed, "인증 메일을 보내지 못했습니다. 잠시 뒤 다시 시도해 주세요.");
        }
        return Results.Ok(new { expiresInSeconds = CodeTtlMinutes * 60 });
    }

    /// <summary>코드 확인 후 계정 생성 → 바로 로그인 토큰 발급</summary>
    static async Task<IResult> Register(RegisterRequest req, GxDb db, GxTokens tokens, CancellationToken ct)
    {
        var email = NormalizeEmail(req.Email);
        var name = (req.Name ?? "").Trim();
        var code = (req.Code ?? "").Trim();
        if (CheckEmail(email) is { } e1) return Bad(e1);
        if (CheckPassword(req.Password) is { } e2) return Bad(e2);
        if (CheckAccountName(name) is { } e3) return Bad(e3);
        if (code.Length != 6 || !code.All(char.IsAsciiDigit)) return Bad("인증 코드는 숫자 6자리입니다.");

        // 비밀번호 해시는 트랜잭션 밖에서 (BCrypt work 11 ≈ 수십 ms)
        var pwHash = Passwords.Hash(req.Password);

        var invite = NormalizeInvite(req.InviteCode);
        await using var c = await db.OpenAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        if (await CheckInvite(c, invite, tx) is { } inviteErr) return inviteErr;   // 잠금 — 가입 끝(커밋)까지 같은 코드 동시 가입 대기
        var v = await c.QuerySingleOrDefaultAsync<(string CodeHash, int Attempts, int Expired)>(
            "SELECT code_hash, attempts, IF(expires_at < NOW(), 1, 0) FROM email_verification WHERE email = @email FOR UPDATE",
            new { email }, tx);
        if (v.CodeHash == null) return Error(400, ApiErrorCodes.CodeInvalid, "인증 코드를 먼저 받아 주세요.");
        if (v.Expired == 1 || v.Attempts >= MaxAttempts)
            return Error(400, ApiErrorCodes.CodeExpired, "인증 코드가 만료됐습니다. 다시 받아 주세요.");
        if (!Passwords.CodeMatches(email, code, v.CodeHash))
        {
            await c.ExecuteAsync("UPDATE email_verification SET attempts = attempts + 1 WHERE email = @email", new { email }, tx);
            await tx.CommitAsync(ct);
            var left = MaxAttempts - v.Attempts - 1;
            return Error(400, ApiErrorCodes.CodeInvalid, left > 0 ? $"인증 코드가 틀렸습니다. ({left}번 남음)" : "인증 코드가 만료됐습니다. 다시 받아 주세요.");
        }

        long accountId;
        try
        {
            accountId = await c.ExecuteScalarAsync<long>(
                "INSERT INTO account (email, name, password_hash, last_login_at, invite_code) VALUES (@email, @name, @pwHash, NOW(), @invite); SELECT LAST_INSERT_ID();",
                new { email, name, pwHash, invite }, tx);
        }
        catch (MySqlException ex) when (ex.ErrorCode == MySqlErrorCode.DuplicateKeyEntry)
        {
            return Error(409, ApiErrorCodes.EmailTaken, "이미 가입된 이메일입니다.");
        }
        await c.ExecuteAsync("UPDATE invite_code SET used_count = used_count + 1 WHERE code = @invite", new { invite }, tx);
        await c.ExecuteAsync("DELETE FROM email_verification WHERE email = @email", new { email }, tx);
        await tx.CommitAsync(ct);

        return Results.Json(new LoginResponse
        {
            AccessToken = tokens.IssueAccess(accountId),
            ExpiresIn = (int)GxTokens.AccessLifetime.TotalSeconds,
            Name = name,
        }, statusCode: 201);
    }

    static async Task<IResult> Login(LoginRequest req, GxDb db, GxTokens tokens, CancellationToken ct)
    {
        var email = NormalizeEmail(req.Email);
        await using var c = await db.OpenAsync(ct);
        var a = await c.QuerySingleOrDefaultAsync<(long Id, string Name, string Hash, int Status)>(
            "SELECT account_id, name, password_hash, status FROM account WHERE email = @email", new { email });

        // 없는 이메일과 틀린 비밀번호를 같은 응답으로 (가입 여부 노출 방지)
        if (a.Hash == null || !Passwords.Verify(req.Password ?? "", a.Hash))
            return Error(401, ApiErrorCodes.LoginFailed, "이메일 또는 비밀번호가 맞지 않습니다.");
        if (a.Status != 0) return Error(403, ApiErrorCodes.AccountDisabled, "비활성화된 계정입니다. 관리자에게 문의해 주세요.");

        await c.ExecuteAsync("UPDATE account SET last_login_at = NOW() WHERE account_id = @id", new { id = a.Id });
        return Results.Ok(new LoginResponse
        {
            AccessToken = tokens.IssueAccess(a.Id),
            ExpiresIn = (int)GxTokens.AccessLifetime.TotalSeconds,
            Name = a.Name,
        });
    }
}
