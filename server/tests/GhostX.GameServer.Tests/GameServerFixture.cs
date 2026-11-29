using System.Buffers;
using System.Net.Sockets;
using Dapper;
using GhostX.GameServer.Net;
using GhostX.Server.Core.Auth;
using GhostX.Server.Core.Db;
using GhostX.Shared.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MySqlConnector;

namespace GhostX.GameServer.Tests;

/// <summary>
/// 실제 게임 서버를 임의 포트로 띄우고 MySQL 테스트 DB(ghostx_test_game)를 쓴다.
/// 연결 문자열은 GX_TEST_DB 에서 DB 이름만 "{GX_TEST_DB 의 DB}_game" 으로 바꿔 씀 (API 테스트와 테이블이 겹치지 않게). 없으면 건너뜀.
/// 기본 ghostx_test → ghostx_test_game. 여러 작업자가 동시에 돌릴 땐 GX_TEST_DB 의 DB 를 ghostx_test_a~f 로 바꿔 각자 따로 씀.
/// </summary>
public sealed class GameServerFixture : IAsyncLifetime
{
    public const string JwtKey = "test-only-jwt-key-0123456789-abcdefghijklmnop";
    public static string? TestDb
    {
        get
        {
            var cs = Environment.GetEnvironmentVariable("GX_TEST_DB");
            if (cs == null) return null;
            var b = new MySqlConnectionStringBuilder(cs);
            b.Database = (string.IsNullOrEmpty(b.Database) ? "ghostx_test" : b.Database) + "_game";
            return b.ConnectionString;
        }
    }

    public IHost Host { get; private set; } = null!;
    public TcpGameServer Server { get; private set; } = null!;
    public int Port { get; private set; }
    public GxTokens Tokens { get; } = new(JwtKey);
    public string DataVersion { get; private set; } = "";

    public async Task InitializeAsync()
    {
        if (TestDb == null) return;
        var m = DbMigrator.Upgrade(TestDb);
        if (!m.Ok) throw new InvalidOperationException(m.Error);
        await using (var c = new MySqlConnection(TestDb))
        {
            await c.OpenAsync();   // 한 연결에서 FOREIGN_KEY_CHECKS=0 → TRUNCATE (닫힌 연결이면 Dapper 가 명령마다 새 연결을 씀)
            var tables = (await c.QueryAsync<string>("SELECT table_name FROM information_schema.tables WHERE table_schema = DATABASE() AND table_name <> 'schemaversions'")).ToList();
            await c.ExecuteAsync("SET FOREIGN_KEY_CHECKS = 0");
            foreach (var t in tables) await c.ExecuteAsync($"TRUNCATE TABLE `{t}`");
            await c.ExecuteAsync("SET FOREIGN_KEY_CHECKS = 1");
        }

        var (host, err) = GameServerApp.Build(Array.Empty<string>(), b => b.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:GhostX"] = TestDb,
            ["Jwt:Key"] = JwtKey,
            ["GameServer:Bind"] = "127.0.0.1",
            ["GameServer:Port"] = "0",
            ["GameServer:HelloTimeoutSeconds"] = "2",
            ["GameServer:AuthTimeoutSeconds"] = "2",
            ["GameServer:IdleTimeoutSeconds"] = "3",
            ["GameServer:MaxMessagesPerSecond"] = "50",
            // W11·W14: 주기 저장 2초, 명령 폴링 0.2초, 관리자 이동 카운트다운 1초 (운영값은 60초·5초·10초)
            ["GameServer:SaveIntervalSeconds"] = "2",
            ["GameServer:CommandPollSeconds"] = "0.2",
            ["GameServer:AdminMoveCountdownSeconds"] = "1",
            // QA 12: 없앤 '던전 바로가기' C2S_DungeonEnterReq 를 테스트 서버만 받음 (던전에 바로 들어가는 준비 단계 — 배포 서버는 기본 거절)
            ["GameServer:DevDungeonShortcut"] = "true",
            // GX_TEST_REDIS 가 있으면 채팅이 실제 Redis 를 거침 (테스트 전용 채널이라 개발 서버와 섞이지 않음)
            ["Redis:Connection"] = Environment.GetEnvironmentVariable("GX_TEST_REDIS"),
            ["Redis:ChatChannel"] = $"ghostx:test:chat:{Guid.NewGuid():N}",
            ["Logging:LogLevel:Default"] = "Warning",
        }));
        Host = host ?? throw new InvalidOperationException(err);
        await Host.StartAsync();
        Server = Host.Services.GetRequiredService<TcpGameServer>();
        Port = await Server.Started.WaitAsync(TimeSpan.FromSeconds(10));
        DataVersion = Host.Services.GetRequiredService<GhostX.Shared.Data.GameData>().Version;
    }

    public async Task DisposeAsync()
    {
        if (Host != null) { await Host.StopAsync(); Host.Dispose(); }
    }

    static int s_seq;

    /// <summary>계정 + 캐릭터(로렐라이 장착, 물약 10) 하나 만들기</summary>
    /// <summary>마을 = 원작 120 쇼핑타운 (data/maps.csv). 기본 시작 위치 = 던전 포털 중심 (던전 입장 테스트가 바로 되게)</summary>
    public const int TownId = 120;
    public const float PortalX = -66.25f, PortalZ = -33.0f;
    /// <summary>마을 입장 위치 — 포털에서 약 25m (포털 밖)</summary>
    public const float SpawnX = -53.5f, SpawnZ = -11.0f;

    public async Task<(long AccountId, long CharId)> SeedAsync(int status = 0, float posX = PortalX, float posZ = PortalZ)
    {
        var n = Interlocked.Increment(ref s_seq);
        await using var c = new MySqlConnection(TestDb);
        var acc = await c.ExecuteScalarAsync<long>(
            "INSERT INTO account (email, name, password_hash, status) VALUES (@e, '테스트', 'x', @status); SELECT LAST_INSERT_ID();",
            new { e = $"gs{n}_{Guid.NewGuid():N}@test.local", status });
        var ch = await c.ExecuteScalarAsync<long>(
            "INSERT INTO `character` (account_id, slot, name, gender, hp, mp, map_id, pos_x, pos_z) VALUES (@acc, 0, @name, 0, 1220, 490, 120, @posX, @posZ); SELECT LAST_INSERT_ID();",   // API 생성과 같은 Lv1 가득 (player.csv 1220·490)
            new { acc, name = $"게임{n}", posX, posZ });
        await c.ExecuteAsync("INSERT INTO character_item (char_id, item_id, container, slot, count) VALUES (@ch, 10001, 1, 0, 1), (@ch, 2001, 0, 0, 10)", new { ch });
        await c.ExecuteAsync("INSERT INTO character_skill (char_id, skill_id) VALUES (@ch, 3001)", new { ch });
        return (acc, ch);
    }

    public async Task<long?> OnlineCharAsync(long accountId)
    {
        await using var c = new MySqlConnection(TestDb);
        return await c.ExecuteScalarAsync<long?>("SELECT online_char_id FROM account WHERE account_id = @accountId", new { accountId });
    }

    public Task<TestClient> ConnectAsync() => TestClient.ConnectAsync(Port);

    public sealed record Joined(TestClient Client, long CharId, string Name, S2C_EnterMap Enter, S2C_AuthResult Auth);

    /// <summary>새 계정·캐릭터로 Hello → Auth → EnterMap (→ MapReady)</summary>
    public async Task<Joined> JoinAsync(bool ready = true, float posX = PortalX, float posZ = PortalZ, Func<long, Task>? beforeJoin = null)
    {
        var (acc, ch) = await SeedAsync(posX: posX, posZ: posZ);
        if (beforeJoin != null) await beforeJoin(ch);
        var c = await ConnectAsync();
        await c.SendAsync(new C2S_Hello { ProtocolVersion = GhostX.Shared.GxVersion.Protocol, DataVersion = DataVersion });
        await c.ReceiveAsync<S2C_HelloAck>();
        await c.SendAsync(new C2S_Auth { Ticket = Tokens.IssueTicket(acc, ch) });
        var auth = await c.ReceiveAsync<S2C_AuthResult>();
        var enter = await c.ReceiveUntilAsync<S2C_EnterMap>();
        if (ready) await c.SendAsync(new C2S_MapReady { MapId = enter.MapId });
        return new Joined(c, ch, auth.Character.Name, enter, auth);
    }

    public int DungeonInstances => Host.Services.GetRequiredService<GhostX.GameServer.World.GameWorld>().DungeonInstanceCount;
}

/// <summary>프레임 단위로 보내고 받는 테스트용 클라 (Unity 클라와 같은 FrameCodec·MessageRegistry 사용)</summary>
public sealed class TestClient : IAsyncDisposable
{
    readonly TcpClient _tcp = new() { NoDelay = true };
    NetworkStream _stream = null!;
    byte[] _buf = new byte[64 * 1024];
    int _len;

    public static async Task<TestClient> ConnectAsync(int port)
    {
        var c = new TestClient();
        await c._tcp.ConnectAsync("127.0.0.1", port);
        c._stream = c._tcp.GetStream();
        return c;
    }

    public Task SendAsync(object msg) => SendRawAsync(FrameCodec.Encode(msg));
    public async Task SendRawAsync(byte[] bytes) => await _stream.WriteAsync(bytes);

    /// <summary>다음 메시지. 연결이 닫히면 null</summary>
    public async Task<object?> ReceiveAsync(int timeoutMs = 5000)
    {
        using var cts = new CancellationTokenSource(timeoutMs);
        while (true)
        {
            var seq = new ReadOnlySequence<byte>(_buf, 0, _len);
            var r = FrameCodec.TryRead(ref seq, out var id, out var body);
            if (r == FrameCodec.ReadResult.Frame)
            {
                var msg = MessageRegistry.Deserialize(id, body.ToArray());
                var consumed = _len - (int)seq.Length;
                Buffer.BlockCopy(_buf, consumed, _buf, 0, _len - consumed);
                _len -= consumed;
                return msg;
            }
            int n;
            try { n = await _stream.ReadAsync(_buf.AsMemory(_len), cts.Token); }
            catch (IOException) { return null; }
            if (n == 0) return null;
            _len += n;
        }
    }

    public async Task<T> ReceiveAsync<T>(int timeoutMs = 5000) where T : class
    {
        var m = await ReceiveAsync(timeoutMs);
        return m as T ?? throw new Xunit.Sdk.XunitException($"{typeof(T).Name} 를 기대했는데 {m?.GetType().Name ?? "연결 종료"} — {(m as S2C_Kick)?.Message}");
    }

    /// <summary>T 가 (조건까지 맞게) 올 때까지 다른 메시지는 건너뜀. Kick·연결 종료면 실패</summary>
    public async Task<T> ReceiveUntilAsync<T>(Func<T, bool>? match = null, int timeoutMs = 5000) where T : class
    {
        var end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (true)
        {
            var left = (int)(end - DateTime.UtcNow).TotalMilliseconds;
            if (left <= 0) throw new Xunit.Sdk.XunitException($"{typeof(T).Name} 가 {timeoutMs}ms 안에 오지 않음");
            object? m;
            try { m = await ReceiveAsync(left); }
            catch (OperationCanceledException) { throw new Xunit.Sdk.XunitException($"{typeof(T).Name} 가 {timeoutMs}ms 안에 오지 않음"); }
            if (m is T t && (match == null || match(t))) return t;
            if (m == null) throw new Xunit.Sdk.XunitException($"{typeof(T).Name} 를 기다리는 중 연결 종료");
            if (m is S2C_Kick k && typeof(T) != typeof(S2C_Kick)) throw new Xunit.Sdk.XunitException($"{typeof(T).Name} 를 기다리는 중 Kick {k.Reason}: {k.Message}");
        }
    }

    /// <summary>timeoutMs 동안 조건에 맞는 T 가 오지 않음을 확인 (다른 메시지는 건너뜀)</summary>
    public async Task ExpectNoneAsync<T>(Func<T, bool> match, int timeoutMs = 400) where T : class
    {
        var end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (true)
        {
            var left = (int)(end - DateTime.UtcNow).TotalMilliseconds;
            if (left <= 0) return;
            object? m;
            try { m = await ReceiveAsync(left); }
            catch (OperationCanceledException) { return; }
            if (m is T t && match(t)) throw new Xunit.Sdk.XunitException($"오면 안 되는 {typeof(T).Name} 를 받음");
            if (m == null) return;
        }
    }

    /// <summary>Kick 을 받고 연결이 닫히는지 (그 전에 온 다른 메시지는 건너뜀)</summary>
    public async Task<S2C_Kick> ExpectKickAsync(int timeoutMs = 5000)
    {
        var kick = await ReceiveUntilAsync<S2C_Kick>(timeoutMs: timeoutMs);
        object? rest;
        do { rest = await ReceiveAsync(timeoutMs); } while (rest != null);
        return kick;
    }

    public ValueTask DisposeAsync()
    {
        _tcp.Dispose();
        return ValueTask.CompletedTask;
    }
}

/// <summary>소켓 테스트는 서버·DB 하나를 같이 쓰므로 한 묶음(순서대로 실행)</summary>
[CollectionDefinition("game")]
public sealed class GameCollection : ICollectionFixture<GameServerFixture> { }

public sealed class DbFactAttribute : FactAttribute
{
    public DbFactAttribute()
    {
        if (GameServerFixture.TestDb == null) Skip = "GX_TEST_DB 없음 (. deploy/dev-env.ps1 실행 후 테스트)";
    }
}
