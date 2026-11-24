using System.Threading.Channels;
using Dapper;
using GhostX.Server.Core.Db;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// DB 워커 (설계 §4-1): 저장 요청 큐 → Dapper 로 기록. 소비자 하나라 같은 캐릭터의 저장 순서가 보장된다.
/// W9: 위치 + 레벨·경험치·HP·MP. 정식 저장 정책(이벤트+주기)은 W11.
/// </summary>
public sealed class SaveWorker
{
    /// <summary>HasPosition = false 면 위치(맵·좌표)는 건드리지 않음 (던전 안 — 다시 들어오면 마을)</summary>
    public sealed record CharacterSave(long CharId, bool HasPosition, int MapId, float X, float Z, short Dir, int PlayedSeconds,
                                       int Level, long Exp, int Hp, int Mp);

    readonly Channel<CharacterSave> _queue = Channel.CreateUnbounded<CharacterSave>(new UnboundedChannelOptions { SingleReader = true });
    readonly GxDb _db;
    readonly ILogger<SaveWorker> _log;
    Task? _run;

    public SaveWorker(GxDb db, ILogger<SaveWorker> log) { _db = db; _log = log; }

    public void Start() => _run = Task.Run(RunAsync);

    public void Enqueue(CharacterSave s) => _queue.Writer.TryWrite(s);

    /// <summary>남은 저장을 다 쓰고 끝냄 (서버 종료 시)</summary>
    public async Task DrainAsync()
    {
        _queue.Writer.TryComplete();
        if (_run != null) await _run;
    }

    const string WithPosition =
        "UPDATE `character` SET map_id = @MapId, pos_x = @X, pos_z = @Z, dir = @Dir, play_seconds = play_seconds + @PlayedSeconds, " +
        "level = @Level, exp = @Exp, hp = @Hp, mp = @Mp WHERE char_id = @CharId";
    const string StatsOnly =
        "UPDATE `character` SET play_seconds = play_seconds + @PlayedSeconds, level = @Level, exp = @Exp, hp = @Hp, mp = @Mp WHERE char_id = @CharId";

    async Task RunAsync()
    {
        await foreach (var s in _queue.Reader.ReadAllAsync())
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    await using var c = await _db.OpenAsync();
                    await c.ExecuteAsync(s.HasPosition ? WithPosition : StatsOnly, s);
                    break;
                }
                catch (Exception ex) when (attempt < 3)
                {
                    _log.LogWarning(ex, "캐릭터 저장 실패 (캐릭터 {Char}), 다시 시도 {Attempt}", s.CharId, attempt);
                    await Task.Delay(200 * attempt);
                }
                catch (Exception ex)
                {
                    _log.LogError(ex, "캐릭터 저장 포기 (캐릭터 {Char})", s.CharId);
                    break;
                }
            }
        }
    }
}
