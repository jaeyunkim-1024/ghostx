using GhostX.Shared;

// GhostX.Api — 로그인·인증·캐릭터 목록 REST API (설계 06 §3-2). W4에서 채움.
var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.MapGet("/health", () => Results.Ok(new { status = "ok", protocol = GxVersion.Protocol }));

app.Run();

public partial class Program { }
