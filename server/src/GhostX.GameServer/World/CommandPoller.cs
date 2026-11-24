using System.Collections.Concurrent;
using Dapper;
using GhostX.GameServer.Net;
using GhostX.Server.Core.Db;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GhostX.GameServer.World;

/// <summary>
/// server_command 대기열 폴링 (설계 06 §4-8: 관리자 서버와 게임 서버는 직접 연결하지 않고 DB 로만 만난다).
/// CommandPollSeconds(5초)마다 status 0 행을 cmd_id 순으로 읽어 월드 로직 큐로 넘긴다.
/// 처리 중인 cmd_id 는 기억해 두고 다시 넘기지 않음 (카운트다운이 있는 이동 명령이 다음 폴링까지 걸쳐도 한 번만).
/// 게임 서버는 하나라는 전제 (설계 MVP). 여럿이 되면 행 잠금(SELECT … FOR UPDATE SKIP LOCKED)으로 바꿀 자리.
/// </summary>
public sealed class CommandPoller : BackgroundService
{
    readonly GxDb _db;
    readonly GameWorld _world;
    readonly GameServerOptions _opt;
    readonly ILogger<CommandPoller> _log;
    readonly ConcurrentDictionary<long, byte> _inflight = new();

    public CommandPoller(GxDb db, GameWorld world, IOptions<GameServerOptions> opt, ILogger<CommandPoller> log)
    {
        _db = db; _world = world; _opt = opt.Value; _log = log;
    }

    public int InFlight => _inflight.Count;

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        var interval = TimeSpan.FromSeconds(Math.Max(0.05, _opt.CommandPollSeconds));
        _log.LogInformation("관리자 명령 폴링 시작 · {Sec}초마다", interval.TotalSeconds);
        while (!stop.IsCancellationRequested)
        {
            try { await PollOnceAsync(stop); }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { _log.LogError(ex, "server_command 읽기 실패"); }
            try { await Task.Delay(interval, stop); } catch (OperationCanceledException) { break; }
        }
    }

    async Task PollOnceAsync(CancellationToken ct)
    {
        await using var c = await _db.OpenAsync(ct);
        var rows = (await c.QueryAsync<ServerCommandRow>(new CommandDefinition(
            """
            SELECT cmd_id AS CmdId, type AS Type, account_id AS AccountId, char_id AS CharId, CAST(payload AS CHAR) AS Payload
            FROM server_command WHERE status = 0 ORDER BY cmd_id LIMIT 100
            """, cancellationToken: ct))).ToList();

        foreach (var row in rows)
        {
            if (!_inflight.TryAdd(row.CmdId, 0)) continue;
            _ = RunAsync(row);
        }
    }

    async Task RunAsync(ServerCommandRow row)
    {
        try { await _world.ExecuteCommandAsync(row); }
        catch (Exception ex) { _log.LogError(ex, "명령 {Id} 실행 오류", row.CmdId); }
        finally { _inflight.TryRemove(row.CmdId, out _); }
    }
}
