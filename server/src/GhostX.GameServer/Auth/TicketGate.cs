using System.Collections.Concurrent;
using GhostX.Server.Core.Auth;

namespace GhostX.GameServer.Auth;

/// <summary>
/// 입장 티켓 검증 + 1회용 처리 (설계 06 §3-2: 서명만 검증하고 jti 를 메모리에 기억해 재사용 차단 → API 와 따로 통신할 필요 없음).
/// 티켓은 30초짜리라 만료된 jti 는 주기적으로 버린다.
/// </summary>
public sealed class TicketGate
{
    readonly GxTokens _tokens;
    readonly ConcurrentDictionary<string, DateTime> _used = new();

    public TicketGate(GxTokens tokens) => _tokens = tokens;

    public enum Result { Ok, Invalid, Reused }

    public async Task<(Result, GxTokens.Ticket?)> CheckAsync(string token)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 2048) return (Result.Invalid, null);
        var t = await _tokens.ValidateTicketAsync(token);
        if (t == null) return (Result.Invalid, null);
        if (!_used.TryAdd(t.Jti, t.ExpiresUtc)) return (Result.Reused, null);
        return (Result.Ok, t);
    }

    /// <summary>만료 + 여유 1분 지난 jti 정리</summary>
    public int Prune()
    {
        var cut = DateTime.UtcNow.AddMinutes(-1);
        int n = 0;
        foreach (var kv in _used)
            if (kv.Value < cut && _used.TryRemove(kv.Key, out _)) n++;
        return n;
    }

    public int Count => _used.Count;
}
