using GhostX.Shared.Data;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// W11 저장 정책 (설계 06 일정표 "저장 정책(이벤트+주기)·재접속 검증", §4-2 틱 8 "주기 저장 체크").
///
/// | 언제 | 무엇을 |
/// |------|--------|
/// | 퇴장·서버 정상 종료 | 위치(마을만)·레벨·경험치·HP·MP·골드·플레이 시간 |
/// | 레벨업 | 같음 (즉시) |
/// | 맵 이동 (던전 입장·퇴장·부활로 마을 이동·관리자 이동) | 같음 (던전으로 들어가면 위치는 빼고) |
/// | 골드 한 번에 BigGoldChange(100) 이상 | 같음 (즉시) |
/// | 사망·부활 | 같음 (즉시) |
/// | 장비 변경 | 같음 — 아이템 칸 자체는 DbJob 트랜잭션으로 이미 즉시 |
/// | 주기 SaveIntervalSeconds(60) | 위 값이 마지막 저장과 다를 때만 |
/// | 줍기·사용·버리기·장착·관리자 지급 | 아이템 행은 그때그때 트랜잭션 (이 표와 별개) |
///
/// 강제 종료(프로세스 kill·정전): 마지막 저장 뒤의 위치·경험치·골드·HP 변화는 최대 SaveIntervalSeconds 만큼 잃는다.
/// 아이템은 DB 가 먼저라 잃지 않는다. 다음 기동 때 online_char_id 는 TcpGameServer 가 정리한다.
/// 저장 순서: SaveWorker 소비자가 하나라 같은 캐릭터 저장은 넣은 순서대로 들어간다.
/// </summary>
public sealed partial class GameWorld
{
    /// <summary>지금 상태를 저장 큐에 (위치는 마을일 때만). 플레이 시간은 마지막으로 더한 뒤의 몫만</summary>
    void SaveCharacter(Player p)
    {
        FlushJewelWear(p);   // #17 증폭옥 내구도 (GameWorld.Jewel.cs)
        var now = DateTime.UtcNow;
        var played = (int)Math.Floor((now - p.PlayAccountedAt).TotalSeconds);
        if (played > 0) p.PlayAccountedAt = p.PlayAccountedAt.AddSeconds(played);   // 남은 소수점은 다음 번에
        var snap = p.Snapshot(SavesPosition(p.Room));   // 마을 · 필드 = 위치 저장 (C7), 끝나지 않은 미션 방도 (끊겼다 들어올 때 그 미션 — GameWorld.MissionRejoin.cs)
        _save.Enqueue(new SaveWorker.CharacterSave(p.CharId, snap.HasPosition, snap.MapId, snap.X, snap.Z, snap.Dir,
            Math.Max(0, played), snap.Level, snap.Exp, snap.Hp, snap.Mp, snap.Gold, snap.Bp));
        p.LastSaved = snap;
        p.LastSavedAt = now;
    }

    /// <summary>1초마다: 주기가 지났고 마지막 저장과 값이 달라진 캐릭터만</summary>
    void PeriodicSave(DateTime now)
    {
        var interval = TimeSpan.FromSeconds(Math.Max(0.5, _opt.SaveIntervalSeconds));
        foreach (var p in _players.Values)
        {
            if (now - p.LastSavedAt < interval) continue;
            if (p.Snapshot(SavesPosition(p.Room)) == p.LastSaved) { p.LastSavedAt = now; continue; }
            SaveCharacter(p);
        }
    }

    /// <summary>골드 변동 후: 큰 변동이면 바로 저장</summary>
    void AfterGoldChange(Player p, long delta)
    {
        if (Math.Abs(delta) >= _opt.BigGoldChange) SaveCharacter(p);
    }

    // ------------------------------------------------------------------ 예약 실행

    void Schedule(TimeSpan after, Action act) => _scheduled.Add((DateTime.UtcNow + after, act));

    void RunScheduled(DateTime now)
    {
        if (_scheduled.Count == 0) return;
        var due = _scheduled.Where(s => s.At <= now).ToList();
        if (due.Count == 0) return;
        _scheduled.RemoveAll(s => s.At <= now);
        foreach (var (_, act) in due)
        {
            try { act(); }
            catch (Exception ex) { _log.LogError(ex, "예약 작업 실패"); }
        }
    }

    // ------------------------------------------------------------------ 테스트용

    internal (short Level, long Exp, long Gold, int Hp, float X, float Z, int MapId, string Name) DebugState(long charId)
    {
        var p = _players[charId];
        return (p.Level, p.Exp, p.Gold, p.Hp, p.X, p.Z, p.Room.MapId, p.Name);
    }

    internal void DebugSetGold(long charId, long gold) => _players[charId].Gold = gold;
    internal void DebugAddExp(long charId, long amount) => AddExp(_players[charId], amount);
    internal void DebugGiveGold(long charId, long amount) => GiveGold(_players[charId], amount);
    internal bool IsOnline(long charId) => _players.ContainsKey(charId);
}
