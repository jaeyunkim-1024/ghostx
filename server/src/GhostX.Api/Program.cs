using GhostX.Server.Core.Db;
using GhostX.Shared;

// GhostX.Api — 로그인·인증·캐릭터 목록 REST API (설계 06 §3-2). W4에서 채움.
//   시작 시 DB 마이그레이션 적용 (W3). `--migrate` 로 실행하면 적용만 하고 끝냄.
var builder = WebApplication.CreateBuilder(args);

var cs = builder.Configuration.GetConnectionString(GxDb.ConnectionName);
if (string.IsNullOrWhiteSpace(cs))
{
    Console.Error.WriteLine($"DB 연결 문자열 없음: 환경변수 ConnectionStrings__{GxDb.ConnectionName} 를 설정하세요 (로컬: . deploy/dev-env.ps1).");
    return 2;
}
builder.Services.AddSingleton(new GxDb(cs));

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

app.MapGet("/health", async (GxDb db) =>
{
    var (ok, n, err) = await db.PingAsync();
    return Results.Ok(new { status = ok ? "ok" : "db-error", protocol = GxVersion.Protocol, db = new { ok, migrations = n, error = err } });
});

app.Run();
return 0;

public partial class Program { }
