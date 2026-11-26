using System.Threading.Channels;
using Dapper;
using GhostX.Server.Core.Db;
using Microsoft.Extensions.Logging;
using MySqlConnector;

namespace GhostX.GameServer.World;

/// <summary>
/// DB 워커 (설계 §4-1): 저장 요청 큐 → Dapper 로 기록. 소비자 하나라 같은 캐릭터의 저장 순서가 보장된다.
/// W9: 위치 + 레벨·경험치·HP·MP, W10: 골드 + 인벤 트랜잭션(DbJob — 결과는 로직 큐로 돌아감). 정식 저장 정책(이벤트+주기)은 W11.
/// </summary>
public sealed class SaveWorker
{
    /// <summary>HasPosition = false 면 위치(맵·좌표)는 건드리지 않음 (던전 안 — 다시 들어오면 마을)</summary>
    public sealed record CharacterSave(long CharId, bool HasPosition, int MapId, float X, float Z, short Dir, int PlayedSeconds,
                                       int Level, long Exp, int Hp, int Mp, long Gold, long Bp);

    /// <summary>
    /// 트랜잭션 하나로 실행할 작업. Work 가 결과를 돌려주면 커밋, 예외면 롤백.
    /// Done(성공 여부, 결과) 는 DB 스레드에서 불리므로 받는 쪽(월드)이 로직 큐로 넘겨야 한다.
    /// </summary>
    public sealed record DbJob(long CharId, string Name, Func<MySqlConnection, MySqlTransaction, Task<object?>> Work, Action<bool, object?> Done);

    readonly Channel<object> _queue = Channel.CreateUnbounded<object>(new UnboundedChannelOptions { SingleReader = true });
    readonly GxDb _db;
    readonly ILogger<SaveWorker> _log;
    Task? _run;

    public SaveWorker(GxDb db, ILogger<SaveWorker> log) { _db = db; _log = log; }

    public void Start() => _run = Task.Run(RunAsync);

    public void Enqueue(CharacterSave s) => _queue.Writer.TryWrite(s);
    public void Enqueue(DbJob j)
    {
        if (!_queue.Writer.TryWrite(j)) j.Done(false, null);   // 종료 중
    }

    /// <summary>남은 저장을 다 쓰고 끝냄 (서버 종료 시)</summary>
    public async Task DrainAsync()
    {
        _queue.Writer.TryComplete();
        if (_run != null) await _run;
    }

    const string WithPosition =
        "UPDATE `character` SET map_id = @MapId, pos_x = @X, pos_z = @Z, dir = @Dir, play_seconds = play_seconds + @PlayedSeconds, " +
        "level = @Level, exp = @Exp, hp = @Hp, mp = @Mp, gold = @Gold, bp = @Bp WHERE char_id = @CharId";
    const string StatsOnly =
        "UPDATE `character` SET play_seconds = play_seconds + @PlayedSeconds, level = @Level, exp = @Exp, hp = @Hp, mp = @Mp, gold = @Gold, bp = @Bp WHERE char_id = @CharId";

    async Task RunAsync()
    {
        await foreach (var item in _queue.Reader.ReadAllAsync())
        {
            if (item is CharacterSave s) await SaveAsync(s);
            else if (item is DbJob j) await RunJobAsync(j);
        }
    }

    async Task SaveAsync(CharacterSave s)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                await using var c = await _db.OpenAsync();
                await c.ExecuteAsync(s.HasPosition ? WithPosition : StatsOnly, s);
                return;
            }
            catch (Exception ex) when (attempt < 3)
            {
                _log.LogWarning(ex, "캐릭터 저장 실패 (캐릭터 {Char}), 다시 시도 {Attempt}", s.CharId, attempt);
                await Task.Delay(200 * attempt);
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "캐릭터 저장 포기 (캐릭터 {Char})", s.CharId);
                return;
            }
        }
    }

    /// <summary>인벤 작업: 한 번만 시도 (실패하면 클라에 실패로 알리고 상태는 그대로 — 아이템이 두 번 생기는 일 방지)</summary>
    async Task RunJobAsync(DbJob j)
    {
        object? result = null;
        bool ok = false;
        try
        {
            await using var c = await _db.OpenAsync();
            await using var tx = await c.BeginTransactionAsync();
            result = await j.Work(c, tx);
            await tx.CommitAsync();
            ok = true;
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "DB 작업 실패: {Job} (캐릭터 {Char})", j.Name, j.CharId);
        }
        try { j.Done(ok, result); }
        catch (Exception ex) { _log.LogError(ex, "DB 작업 결과 처리 오류: {Job}", j.Name); }
    }
}
