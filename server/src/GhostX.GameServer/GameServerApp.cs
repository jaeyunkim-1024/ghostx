using GhostX.GameServer.Auth;
using GhostX.GameServer.Net;
using GhostX.GameServer.World;
using GhostX.Server.Core;
using GhostX.Server.Core.Auth;
using GhostX.Server.Core.Db;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer;

/// <summary>호스트 구성 (Program 과 테스트가 같이 씀)</summary>
public static class GameServerApp
{
    /// <summary>설정을 읽어 호스트를 만든다. 문제가 있으면 (null, 오류 메시지)</summary>
    public static (IHost? Host, string? Error) Build(string[] args, Action<IConfigurationBuilder>? extraConfig = null)
    {
        var builder = Host.CreateApplicationBuilder(args);
        extraConfig?.Invoke(builder.Configuration);
        var cfg = builder.Configuration;

        var cs = cfg.GetConnectionString(GxDb.ConnectionName);
        if (string.IsNullOrWhiteSpace(cs)) return (null, $"DB 연결 문자열 없음: 환경변수 ConnectionStrings__{GxDb.ConnectionName} (로컬: . deploy/dev-env.ps1)");
        var jwtKey = cfg["Jwt:Key"];
        if (string.IsNullOrWhiteSpace(jwtKey)) return (null, "JWT 비밀키 없음: 환경변수 Jwt__Key (API 와 같은 값)");

        var data = GxData.Load(cfg, builder.Environment.ContentRootPath);
        var tokens = new GxTokens(jwtKey);

        builder.Services.AddSingleton(new GxDb(cs));
        builder.Services.AddSingleton(tokens);
        builder.Services.AddSingleton(data);
        // 원작 맵 이동 판정 (L2, data/maps/map_<id>_walk.json)
        builder.Services.AddSingleton<IReadOnlyDictionary<int, GhostX.Shared.Data.WalkArea>>(
            GxData.LoadWalkAreas(cfg, builder.Environment.ContentRootPath));
        builder.Services.AddSingleton<TicketGate>();
        builder.Services.AddSingleton<CharacterStore>();
        builder.Services.Configure<GameServerOptions>(cfg.GetSection("GameServer"));

        // 월드: 먼저 시작하고 소켓 서버보다 나중에 멈춤 (호스트는 등록 역순으로 멈춤 → 남은 플레이어 저장)
        builder.Services.AddSingleton<SaveWorker>();
        var redis = cfg["Redis:Connection"];
        builder.Services.AddSingleton<IChatBus>(sp => string.IsNullOrWhiteSpace(redis)
            ? new InMemoryChatBus()
            : new RedisChatBus(redis, sp.GetRequiredService<ILoggerFactory>().CreateLogger<RedisChatBus>(), cfg["Redis:ChatChannel"]));
        builder.Services.AddSingleton<GameWorld>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<GameWorld>());

        builder.Services.AddSingleton<TcpGameServer>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<TcpGameServer>());

        // 접속 이어하기 (2026-12-03): 서버 종료 때 소켓 서버가 접속자를 끊기 전에 이어하기 저장 (호스트는 등록 역순으로 멈춤 — GameWorld.Resume.cs)
        builder.Services.AddHostedService<ResumeStopHook>();

        // W14 관리자 명령 폴링 — 월드·소켓 뒤에 시작하고 가장 먼저 멈춤
        builder.Services.AddSingleton<CommandPoller>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<CommandPoller>());

        var host = builder.Build();
        var log = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("GhostX.GameServer");
        var migrated = DbMigrator.Upgrade(cs, log);
        if (!migrated.Ok) return (null, $"DB 마이그레이션 실패: {migrated.Error}");
        return (host, null);
    }

    public static async Task<int> RunAsync(string[] args)
    {
        var (host, error) = Build(args);
        if (host == null)
        {
            Console.Error.WriteLine(error);
            return 2;
        }
        await host.RunAsync();
        return 0;
    }
}
