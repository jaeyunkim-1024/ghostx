using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Dapper;
using GhostX.Server.Core.Mail;
using GhostX.Shared.Api;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;

namespace GhostX.Api.Tests;

/// <summary>
/// 실제 MySQL 테스트 DB(ghostx_test)에 붙는 API. 연결 문자열은 환경변수 GX_TEST_DB —
/// 없으면 DB 테스트는 건너뜀 (로컬: . deploy/dev-env.ps1 이 설정).
/// 테스트 시작 때 모든 테이블을 비운다. 메일은 보내지 않고 코드를 메모리에 받아 둔다.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    public static string? TestDb => Environment.GetEnvironmentVariable("GX_TEST_DB");
    public const string JwtKey = "test-only-jwt-key-0123456789-abcdefghijklmnop";

    public CapturingSender Mail { get; } = new();

    public ApiFactory()
    {
        RateLimits.AuthPermitPerMinute = 100_000;
        RateLimits.FeedbackPermitPerMinute = 100_000;   // 테스트 서버는 접속 IP 가 없어 한 칸(unknown)에 모임 — 사진 테스트가 요청이 많음
        ResetDatabase();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:GhostX", TestDb);
        builder.UseSetting("Jwt:Key", JwtKey);
        builder.UseSetting("Mail:GmailUser", "");
        builder.UseSetting("Mail:GmailAppPassword", "");
        builder.ConfigureTestServices(s => s.AddSingleton<IEmailSender>(Mail));
    }

    void ResetDatabase()
    {
        if (TestDb == null) return;
        // 초대 코드 시드가 새 표(025)를 쓰므로 비우기 전에 마이그레이션부터 (API 시작 때 다시 불러도 적용할 것 없음)
        var m = GhostX.Server.Core.Db.DbMigrator.Upgrade(TestDb);
        if (!m.Ok) throw new InvalidOperationException("테스트 DB 마이그레이션 실패: " + m.Error);
        using var c = new MySqlConnection(TestDb);
        c.Open();
        var tables = c.Query<string>("SELECT table_name FROM information_schema.tables WHERE table_schema = DATABASE() AND table_name <> 'schemaversions'").ToList();
        c.Execute("SET FOREIGN_KEY_CHECKS = 0");
        foreach (var t in tables) c.Execute($"TRUNCATE TABLE `{t}`");
        c.Execute("SET FOREIGN_KEY_CHECKS = 1");
        // 초대 코드 가입 (마이그레이션 025) — 기존 가입 흐름 테스트가 쓰는 넉넉한 코드
        c.Execute("INSERT INTO invite_code (code, max_uses, note) VALUES (@code, 1000000, '테스트')", new { code = Invite });
    }

    /// <summary>테스트 가입용 초대 코드 (ResetDatabase 가 넣음)</summary>
    public const string Invite = "GX-TEST-0000";

    public void Sql(string sql, object? args = null)
    {
        using var c = new MySqlConnection(TestDb);
        c.Execute(sql, args);
    }

    public T Scalar<T>(string sql, object? args = null)
    {
        using var c = new MySqlConnection(TestDb);
        return c.ExecuteScalar<T>(sql, args)!;
    }

    // ---- 편의 ----

    static int _seq;
    public static string NewEmail() => $"user{Interlocked.Increment(ref _seq)}_{Guid.NewGuid():N}"[..20] + "@test.local";

    /// <summary>가입까지 마치고 토큰이 붙은 클라이언트</summary>
    public async Task<HttpClient> RegisteredClientAsync(string? email = null, string password = "password123")
    {
        email ??= NewEmail();
        var http = CreateClient();
        (await http.PostAsJsonAsync("/auth/email-code", new EmailCodeRequest { Email = email, InviteCode = Invite })).EnsureSuccessStatusCode();
        var res = await http.PostAsJsonAsync("/auth/register", new RegisterRequest { InviteCode = Invite, Email = email, Code = Mail.LastCode(email), Password = password, Name = "테스터" });
        res.EnsureSuccessStatusCode();
        var login = (await res.Content.ReadFromJsonAsync<LoginResponse>())!;
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return http;
    }
}

public sealed class CapturingSender : IEmailSender
{
    readonly ConcurrentDictionary<string, string> _codes = new();
    public Task SendVerificationCodeAsync(string to, string code, CancellationToken ct = default)
    {
        _codes[to] = code;
        return Task.CompletedTask;
    }
    public string LastCode(string email) => _codes[email.ToLowerInvariant()];
}

/// <summary>GX_TEST_DB 가 없으면 건너뛰는 Fact</summary>
public sealed class DbFactAttribute : FactAttribute
{
    public DbFactAttribute()
    {
        if (ApiFactory.TestDb == null) Skip = "GX_TEST_DB 없음 (. deploy/dev-env.ps1 실행 후 테스트)";
    }
}
