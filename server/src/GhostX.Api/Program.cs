using System.Threading.RateLimiting;
using GhostX.Api;
using GhostX.Server.Core.Auth;
using GhostX.Server.Core.Db;
using GhostX.Server.Core.Mail;
using GhostX.Shared;
using GhostX.Shared.Api;
using GhostX.Shared.Data;
using Microsoft.AspNetCore.Authentication.JwtBearer;

// GhostX.Api — 가입·로그인·캐릭터 REST API (설계 06 §3-2)
//   시작 시 DB 마이그레이션 적용. `--migrate` 로 실행하면 적용만 하고 끝냄.
//   필수 설정(환경변수): ConnectionStrings__GhostX, Jwt__Key — 로컬은 `. deploy/dev-env.ps1`
//   선택: Mail__GmailUser / Mail__GmailAppPassword (없으면 개발 모드: 인증 코드를 로그에 출력),
//         Data__Dir, GameServer__PublicHost / GameServer__Port
var builder = WebApplication.CreateBuilder(args);
var cfg = builder.Configuration;

var cs = cfg.GetConnectionString(GxDb.ConnectionName);
if (string.IsNullOrWhiteSpace(cs))
{
    Console.Error.WriteLine($"DB 연결 문자열 없음: 환경변수 ConnectionStrings__{GxDb.ConnectionName} 를 설정하세요 (로컬: . deploy/dev-env.ps1).");
    return 2;
}
var jwtKey = cfg["Jwt:Key"];
if (string.IsNullOrWhiteSpace(jwtKey))
{
    Console.Error.WriteLine("JWT 비밀키 없음: 환경변수 Jwt__Key 를 설정하세요 (로컬: . deploy/dev-env.ps1 이 deploy/.env 의 JWT_KEY 를 넣음).");
    return 2;
}

var tokens = new GxTokens(jwtKey);
var data = GhostX.Server.Core.GxData.Load(cfg, builder.Environment.ContentRootPath);

builder.Services.AddSingleton(new GxDb(cs));
builder.Services.AddSingleton(tokens);
builder.Services.AddSingleton(data);

var gmailUser = cfg["Mail:GmailUser"];
var gmailPw = cfg["Mail:GmailAppPassword"];
var devMail = string.IsNullOrWhiteSpace(gmailUser) || string.IsNullOrWhiteSpace(gmailPw);
if (devMail) builder.Services.AddSingleton<IEmailSender, ConsoleEmailSender>();
else builder.Services.AddSingleton<IEmailSender>(sp => new GmailSmtpSender(gmailUser!, gmailPw!, sp.GetRequiredService<ILogger<GmailSmtpSender>>()));

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false;   // "sub" 그대로
        o.TokenValidationParameters = tokens.AccessValidation();
        o.Events = new JwtBearerEvents
        {
            OnChallenge = async ctx =>
            {
                ctx.HandleResponse();
                ctx.Response.StatusCode = 401;
                await ctx.Response.WriteAsJsonAsync(new ApiError { Code = "unauthorized", Message = "다시 로그인해 주세요." });
            },
        };
    });
builder.Services.AddAuthorization();
builder.Services.AddRateLimiter(RateLimits.Configure);

var app = builder.Build();

var migrated = DbMigrator.Upgrade(cs, app.Logger);
if (!migrated.Ok)
{
    app.Logger.LogCritical("DB 마이그레이션 실패: {Error}", migrated.Error);
    return 1;
}
if (args.Contains("--migrate"))
{
    Console.WriteLine(migrated.Applied.Count > 0 ? $"적용: {string.Join(", ", migrated.Applied)}" : "적용할 마이그레이션 없음 (최신)");
    return 0;
}
app.Logger.LogInformation("dataVersion {Version} · 메일 {Mode}", data.ShortVersion, devMail ? "개발 모드(콘솔 출력)" : "Gmail SMTP");

app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", async (GxDb db) =>
{
    var (ok, n, err) = await db.PingAsync();
    return Results.Ok(new { status = ok ? "ok" : "db-error", protocol = GxVersion.Protocol, dataVersion = data.Version, db = new { ok, migrations = n, error = err } });
});
AuthEndpoints.Map(app);
CharacterEndpoints.Map(app);
FeedbackEndpoints.Map(app);   // 런처 피드백 게시판 (전시 피드백 W7, 마이그레이션 024 · 분류 031)
NoticeEndpoints.Map(app);     // 런처 공지사항 읽기 (사용자 피드백 #40, 마이그레이션 031 — 쓰기는 관리자 서버)

app.Run();
return 0;

public partial class Program { }

namespace GhostX.Api
{
    /// <summary>/auth/* IP 당 분당 20회 (무차별 대입 완화, 설계 §4-7 "비용 거의 없는 것"). VM 배포 때 Caddy 뒤 실제 IP 는 ForwardedHeaders 로</summary>
    public static class RateLimits
    {
        public const string Auth = "auth";
        public static int AuthPermitPerMinute = 20;
        /// <summary>/feedback/* IP 당 분당 60회 (목록 · 읽기 · 쓰기 합 — 친구끼리 쓰는 게시판, 글 · 댓글 도배 완화)</summary>
        public const string Feedback = "feedback";
        public static int FeedbackPermitPerMinute = 60;

        public static void Configure(Microsoft.AspNetCore.RateLimiting.RateLimiterOptions o)
        {
            o.RejectionStatusCode = 429;
            o.OnRejected = async (ctx, ct) =>
                await ctx.HttpContext.Response.WriteAsJsonAsync(new ApiError { Code = ApiErrorCodes.RateLimited, Message = "요청이 너무 많습니다. 잠시 뒤 다시 시도해 주세요." }, ct);
            o.AddPolicy(Auth, http => RateLimitPartition.GetFixedWindowLimiter(
                http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = AuthPermitPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
            o.AddPolicy(Feedback, http => RateLimitPartition.GetFixedWindowLimiter(
                http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = FeedbackPermitPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
        }
    }
}
