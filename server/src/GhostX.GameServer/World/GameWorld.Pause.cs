using GhostX.Shared.Net;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// ESC 메뉴 멈춤 (QA 47, 2026-11-30 사용자 "ESC 누르면 게임 배경 딤 깔리고 멈춰야함") — 근거 01.Rebuild/03.원작_동작_분석/23-원작_UI_창.md §7-1.
/// 원작(중국판 hmzy.exe)은 ESC 메뉴(gstar_syspop)를 열어도 서버에 알리지 않음(보이기 0x6bef40) → 세계는 계속 돎. 클라 쪽 키 · 창 클릭만 막음(0x472b5f · 0x47cb94).
/// 리메이크(사용자 지정): **나만 있는 인스턴스 방**(튜토리얼 · 미션 방 — 방 인원 1명)에서 ESC 메뉴가 열려 있으면 그 방을 멈춤:
///  - 몬스터 AI(추적 · 공격 · 보스 패턴 · 리스폰)를 돌리지 않음 (RunTick 의 UpdateMonsters 건너뜀)
///  - 그 방의 시각들을 매 틱 지난 시간만큼 뒤로 미룸 → 멈춘 동안 시간이 흐르지 않은 것과 같음:
///    몬스터 공격 · 예비 동작 · 띄우기 · 패턴 · 리스폰 시각, 요괴병기 지속 피해 다음 틱, 다단 스킬 남은 타, 드롭 독점 · 만료, 미션 시작 시각(결과 시간) · 콤보 시각
///  - 공용 맵(마을 · 필드)이나 다른 사람이 있는 방은 멈추지 않음(세계를 멈출 수 없음 — 보고 사항).
/// 풀림: 닫기 요청, 그 사람이 방을 떠남 · 끊김, 방에 다른 사람이 들어옴(매 틱 확인).
/// 퀘스트 시간 제한(QuestTick) · 스킬 쿨타임 · 자연 회복은 그대로 흐름(플레이어 쪽 실제 시간).
/// </summary>
public sealed partial class GameWorld
{
    sealed class PauseEntry
    {
        public long CharId;
        public DateTime Since;
        public DateTime Last;
    }

    /// <summary>멈춘 인스턴스 방 (InstanceId → 멈춘 사람 · 시각)</summary>
    readonly Dictionary<long, PauseEntry> _pauses = new();

    bool RoomPaused(Room r) => r.IsInstance && _pauses.ContainsKey(r.InstanceId);

    void OnGamePause(Player p, bool on)
    {
        var room = p.Room;
        if (!on)
        {
            foreach (var id in _pauses.Where(kv => kv.Value.CharId == p.CharId).Select(kv => kv.Key).ToList())
                Unpause(id, "ESC 메뉴 닫음");
            return;
        }
        if (room == null || !room.IsInstance) { _log.LogDebug("ESC 멈춤 안 함: {Name} 공용 맵 {Map} (세계를 멈출 수 없음)", p.Name, room?.MapId); return; }
        if (room.Count != 1) { _log.LogDebug("ESC 멈춤 안 함: {Name} 방 {Map} 에 {Count}명", p.Name, room.MapId, room.Count); return; }
        if (p.Dead) return;
        var now = DateTime.UtcNow;
        _pauses[room.InstanceId] = new PauseEntry { CharId = p.CharId, Since = now, Last = now };
        _log.LogInformation("ESC 멈춤: {Name} 혼자 있는 방 {Map} (인스턴스 {Inst}) 몬스터 · 시간 멈춤", p.Name, room.MapId, room.InstanceId);
    }

    void Unpause(long instanceId, string reason)
    {
        if (!_pauses.Remove(instanceId, out var e)) return;
        _log.LogInformation("ESC 멈춤 풀림: 인스턴스 {Inst} · {Sec:F1}초 멈췄음 · {Reason}", instanceId, (DateTime.UtcNow - e.Since).TotalSeconds, reason);
    }

    /// <summary>RunTick 이 UpdateMonsters 앞에서 매 틱 — 조건 확인 + 멈춘 방 시각 미루기</summary>
    void PauseTick(DateTime now)
    {
        if (_pauses.Count == 0) return;
        foreach (var (id, e) in _pauses.ToList())
        {
            if (!_instances.TryGetValue(id, out var room)) { Unpause(id, "방이 없어짐"); continue; }
            var p = room.FindPlayer(e.CharId);
            if (p == null) { Unpause(id, "멈춘 사람이 방을 떠남"); continue; }
            if (room.Count != 1) { Unpause(id, "방에 다른 사람이 들어옴"); continue; }
            var d = now - e.Last;
            e.Last = now;
            if (d > TimeSpan.Zero) ShiftRoomTimes(room, d);
        }
    }

    static DateTime Later(DateTime t, TimeSpan d) => t == DateTime.MinValue || t > DateTime.MaxValue - d ? t : t + d;

    /// <summary>방 시각 미루기. shiftRun = 그 방 미션 진행의 시작 · 콤보 시각도 (방 여럿을 함께 미룰 때는 false 로 하고 진행은 한 번만 — GameWorld.MissionRejoin.cs)</summary>
    void ShiftRoomTimes(Room room, TimeSpan d, bool shiftRun = true)
    {
        foreach (var m in room.Monsters)
        {
            m.NextAttackAt = Later(m.NextAttackAt, d);
            m.RespawnAt = Later(m.RespawnAt, d);
            m.AirborneUntil = Later(m.AirborneUntil, d);
            m.AirborneFrom = Later(m.AirborneFrom, d);
            m.SwingPhaseEndAt = Later(m.SwingPhaseEndAt, d);
            m.SwingAttackAt = Later(m.SwingAttackAt, d);
            m.NextPatternAt = Later(m.NextPatternAt, d);
            m.PatternHitAt = Later(m.PatternHitAt, d);
        }
        foreach (var x in _armDots)
            if (x.Room == room) x.NextAt = Later(x.NextAt, d);
        foreach (var h in _skillHits)
            if (h.Room == room) h.At = Later(h.At, d);   // 멈추기 직전에 쓴 다단 스킬의 남은 타도 멈춤
        foreach (var dr in room.Drops.Values)
        {
            dr.OwnUntil = Later(dr.OwnUntil, d);
            dr.ExpireAt = Later(dr.ExpireAt, d);
        }
        var run = shiftRun ? MissionOf(room) : null;
        if (run != null)
        {
            run.StartedAt = Later(run.StartedAt, d);
            foreach (var st in run.Stats.Values) st.LastHitAt = Later(st.LastHitAt, d);
        }
    }
}
