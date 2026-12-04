using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using GhostX.GameServer.Auth;
using GhostX.Server.Core.Auth;
using GhostX.Shared;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GhostX.GameServer.Net;

public sealed class GameServerOptions
{
    public string Bind { get; set; } = "0.0.0.0";
    public int Port { get; set; } = 7777;
    /// <summary>접속 후 Hello 까지</summary>
    public int HelloTimeoutSeconds { get; set; } = 10;
    /// <summary>Hello 후 Auth 까지</summary>
    public int AuthTimeoutSeconds { get; set; } = 10;
    /// <summary>아무 메시지도 없으면 끊음 (클라는 5초마다 Ping)</summary>
    public int IdleTimeoutSeconds { get; set; } = 30;
    /// <summary>세션당 초당 메시지 상한 (설계 §4-7 "초당 메시지 제한")</summary>
    public int MaxMessagesPerSecond { get; set; } = 50;

    // ---- W11 저장 정책 ----
    /// <summary>주기 저장 간격(초) — 바뀐 게 있는 캐릭터만. 원작 값 없음 → 60초 (임시). 강제 종료 시 최대 이만큼 잃음</summary>
    public double SaveIntervalSeconds { get; set; } = 60;
    /// <summary>골드가 한 번에 이만큼 이상 바뀌면 바로 저장 (보스 골드 150~200 이 걸리게, 임시)</summary>
    public long BigGoldChange { get; set; } = 100;

    // ---- W14 관리자 명령 ----
    /// <summary>server_command 대기열을 읽는 간격(초) — 설계 §4-8 "5초마다 폴링"</summary>
    public double CommandPollSeconds { get; set; } = 5;
    /// <summary>CHAR_MOVE 접속 중 캐릭터 이동 전 카운트다운(초) — 설계 예시 "10초 후 이동합니다"</summary>
    public int AdminMoveCountdownSeconds { get; set; } = 10;

    // ---- QA 12 (2026-11-29) ----
    /// <summary>
    /// 예전 '던전 바로가기' 단축 입장 C2S_DungeonEnterReq(입장 조건 · 콘텐츠 단계 검사 없음, 원작에 없음)를 받을지. 기본 false = 거절 —
    /// 던전 입장은 원작처럼 시티맵 미션 [시작] C2S_MissionStart 만. 서버 소켓 테스트(GameServerFixture)만 true 로 켜서 던전에 바로 들어가는 준비 단계로 씀
    /// </summary>
    public bool DevDungeonShortcut { get; set; }
}

/// <summary>
/// TCP 7777 소켓 서버 (W5: 접속·Hello·Auth·하트비트). W6 에서 Auth 이후 메시지를 월드 틱 루프로 넘긴다.
/// 같은 계정이 다시 들어오면 앞 세션을 DuplicateLogin 으로 끊는다.
/// </summary>
public sealed class TcpGameServer : BackgroundService
{
    readonly GameServerOptions _opt;
    readonly GameData _data;
    readonly TicketGate _tickets;
    readonly CharacterStore _store;
    readonly GhostX.GameServer.World.GameWorld _world;
    readonly ILogger<TcpGameServer> _log;
    readonly ILoggerFactory _logs;

    readonly ConcurrentDictionary<long, GameSession> _sessions = new();
    /// <summary>계정 → 게임 중 세션 (중복 접속 판정)</summary>
    readonly ConcurrentDictionary<long, GameSession> _byAccount = new();
    readonly TaskCompletionSource<int> _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    Socket? _listener;

    readonly GxTokens _jwt;

    public TcpGameServer(IOptions<GameServerOptions> opt, GameData data, TicketGate tickets, CharacterStore store,
                         GhostX.GameServer.World.GameWorld world, ILoggerFactory logs, GxTokens jwt)
    {
        _opt = opt.Value; _data = data; _tickets = tickets; _store = store; _world = world; _logs = logs; _jwt = jwt;
        _log = logs.CreateLogger<TcpGameServer>();
    }

    /// <summary>실제로 열린 포트 (설정 Port=0 이면 OS 가 고른 값 — 테스트용)</summary>
    public Task<int> Started => _started.Task;
    public int SessionCount => _sessions.Count;
    public int OnlineCount => _byAccount.Count;

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        var cleared = await _store.ClearAllOnlineAsync();
        if (cleared > 0) _log.LogWarning("이전 실행이 남긴 접속 기록 {Count}건 정리", cleared);

        _listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        _listener.Bind(new IPEndPoint(IPAddress.Parse(_opt.Bind), _opt.Port));
        _listener.Listen(128);
        var port = ((IPEndPoint)_listener.LocalEndPoint!).Port;
        _log.LogInformation("GameServer 대기 {Bind}:{Port} · protocol {Protocol} · dataVersion {Data}", _opt.Bind, port, GxVersion.Protocol, _data.ShortVersion);
        _started.TrySetResult(port);

        var watchdog = WatchdogAsync(stop);
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var sock = await _listener.AcceptAsync(stop);
                var s = new GameSession(sock, _logs.CreateLogger<GameSession>());
                _sessions[s.Id] = s;
                _ = RunSessionAsync(s);
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            foreach (var s in _sessions.Values) s.Kick(KickReason.ServerShutdown, "서버 점검으로 연결을 종료합니다.");
            _listener.Dispose();
            await watchdog;
        }
    }

    async Task RunSessionAsync(GameSession s)
    {
        _log.LogDebug("세션 {Id} 접속 {Remote}", s.Id, s.Remote);
        try
        {
            await s.RunAsync(HandleAsync, _opt.MaxMessagesPerSecond);
        }
        finally
        {
            _sessions.TryRemove(s.Id, out _);
            if (s.CharId != 0) _world.Leave(s);   // 월드가 룸에서 빼고 위치 저장 (밀려난 세션이면 월드가 무시)
            // 이 세션이 아직 그 계정의 대표일 때만 접속 기록 해제 (중복 접속으로 밀려난 세션은 건드리지 않음)
            if (s.AccountId != 0 && _byAccount.TryRemove(new KeyValuePair<long, GameSession>(s.AccountId, s)))
            {
                try { await _store.ClearOnlineAsync(s.AccountId, s.CharId); }
                catch (Exception ex) { _log.LogError(ex, "접속 기록 해제 실패 (계정 {Account})", s.AccountId); }
                _log.LogInformation("퇴장 {Name} (계정 {Account}, 캐릭터 {Char})", s.CharName, s.AccountId, s.CharId);
            }
        }
    }

    ValueTask HandleAsync(GameSession s, ushort msgId, object msg)
    {
        switch (msg)
        {
            case C2S_Ping p:
                s.Send(new S2C_Pong { ClientTime = p.ClientTime, ServerTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() });
                return default;

            case C2S_Hello h when s.State == GameSession.Phase.Connected:
                OnHello(s, h);
                return default;

            case C2S_Auth a when s.State == GameSession.Phase.HelloDone:
                return new ValueTask(OnAuthAsync(s, a));

            case C2S_ApiTokenReq when s.State == GameSession.Phase.InGame:
                OnApiToken(s);   // 인게임 리포트 (2026-12-04) — 월드 상태와 무관해 소켓 스레드에서 바로 답함
                return default;

            default:
                if (s.State == GameSession.Phase.InGame)
                {
                    // 게임 중 메시지는 월드 입력 큐로 (로직 스레드가 다음 틱에 처리)
                    _world.Post(s, msg);
                    return default;
                }
                s.Kick(KickReason.Protocol, $"지금 단계({s.State})에서 보낼 수 없는 메시지입니다.");
                return default;
        }
    }

    void OnHello(GameSession s, C2S_Hello h)
    {
        if (h.ProtocolVersion != GxVersion.Protocol || h.DataVersion != _data.Version)
        {
            s.Kick(KickReason.VersionMismatch, "게임 버전이 서버와 다릅니다. 클라이언트를 업데이트해 주세요.");
            return;
        }
        s.State = GameSession.Phase.HelloDone;
        s.Send(new S2C_HelloAck { ProtocolVersion = GxVersion.Protocol, DataVersion = _data.Version, ServerTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() });
    }

    async Task OnAuthAsync(GameSession s, C2S_Auth a)
    {
        // 배포 종료 안내(SHUTDOWN_NOTICE) 뒤 = 새 접속 안 받음 (서버가 바뀌면 새 프로세스라 자연히 풀림 — GameWorld.Resume.cs)
        if (_world.Closing) { s.Kick(KickReason.ServerShutdown, ServerOpsNotice.ClosedText); return; }
        var (result, ticket) = await _tickets.CheckAsync(a.Ticket);
        if (result != TicketGate.Result.Ok)
        {
            s.Kick(KickReason.BadTicket, result == TicketGate.Result.Reused ? "이미 사용한 입장권입니다. 다시 접속해 주세요." : "입장권이 올바르지 않거나 만료됐습니다.");
            return;
        }

        var loaded = await _store.LoadAsync(ticket!.AccountId, ticket.CharId);
        if (loaded == null) { s.Kick(KickReason.BadTicket, "캐릭터를 찾을 수 없습니다."); return; }
        if (loaded.AccountStatus != 0) { s.Kick(KickReason.AccountDisabled, "비활성화된 계정입니다."); return; }
        if (s.IsClosed) return;

        s.AccountId = ticket.AccountId;
        s.CharId = ticket.CharId;
        s.CharName = loaded.Result.Character.Name;

        // 같은 계정의 기존 세션은 밀어냄 (설계 §3-5: 기존 접속 있으면 Kick)
        GameSession? old = null;
        _byAccount.AddOrUpdate(s.AccountId, s, (_, prev) => { old = prev; return s; });
        if (old != null && old != s) old.Kick(KickReason.DuplicateLogin, "다른 곳에서 같은 계정으로 접속했습니다.");

        await _store.SetOnlineAsync(s.AccountId, s.CharId);
        s.State = GameSession.Phase.InGame;
        s.Send(loaded.Result);
        _world.Join(s, loaded.Result);   // → 다음 틱에 S2C_EnterMap
        _log.LogInformation("입장 {Name} (계정 {Account}, 캐릭터 {Char}){Dup}", s.CharName, s.AccountId, s.CharId, old != null ? " — 기존 세션 밀어냄" : "");
    }

    /// <summary>
    /// 인게임 리포트 (사용자 요청 2026-12-04): 피드백 게시판 글은 API 가 받는데, 런처가 넘긴 액세스 토큰은 1시간이라 오래 플레이하면 만료돼 있음 →
    /// 입장 티켓으로 인증된 지금 세션의 계정으로 새 액세스 토큰을 내줌 (같은 Jwt:Key · 같은 계정 → 클라가 이미 가진 권한 그대로). 세션당 3초에 1번
    /// </summary>
    void OnApiToken(GameSession s)
    {
        var now = DateTime.UtcNow;
        if (now - s.LastApiToken < ApiTokenCooldown)
        {
            _log.LogInformation("API 토큰 요청 거절: {Name} (계정 {Account}) — 3초 안에 다시 요청", s.CharName, s.AccountId);
            s.Send(new S2C_ApiToken { Error = "잠시 뒤 다시 시도해 주세요." });
            return;
        }
        s.LastApiToken = now;
        s.Send(new S2C_ApiToken { Token = _jwt.IssueAccess(s.AccountId), ExpiresInSeconds = (int)GxTokens.AccessLifetime.TotalSeconds });
        _log.LogInformation("API 토큰 발급 (인게임 리포트): {Name} (계정 {Account}, 캐릭터 {Char})", s.CharName, s.AccountId, s.CharId);
    }

    static readonly TimeSpan ApiTokenCooldown = TimeSpan.FromSeconds(3);

    /// <summary>1초마다: 단계별 시간 초과·무응답 끊기, 사용한 티켓 정리</summary>
    async Task WatchdogAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        int tick = 0;
        try
        {
            while (await timer.WaitForNextTickAsync(stop))
            {
                var now = DateTime.UtcNow;
                foreach (var s in _sessions.Values)
                {
                    if (s.IsClosed) continue;
                    if (s.State == GameSession.Phase.Connected && now - s.ConnectedAt > TimeSpan.FromSeconds(_opt.HelloTimeoutSeconds))
                        s.Kick(KickReason.Timeout, "접속 확인 시간이 지났습니다.");
                    else if (s.State == GameSession.Phase.HelloDone && now - s.ConnectedAt > TimeSpan.FromSeconds(_opt.HelloTimeoutSeconds + _opt.AuthTimeoutSeconds))
                        s.Kick(KickReason.Timeout, "인증 시간이 지났습니다.");
                    else if (now - s.LastReceived > TimeSpan.FromSeconds(_opt.IdleTimeoutSeconds))
                        s.Kick(KickReason.Timeout, "응답이 없어 연결을 종료합니다.");
                }
                if (++tick % 30 == 0) _tickets.Prune();
            }
        }
        catch (OperationCanceledException) { }
    }
}
