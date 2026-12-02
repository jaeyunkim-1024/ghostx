using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// 미션 중 접속 끊김 → 다시 접속 (2026-11-30 사용자 「미션 중에 게임 종료하고 다시 들어가니 쇼핑타운이야」). 근거 01.Rebuild/03.원작_동작_분석/30-미션_진행.md §14.
/// 원작(중국판 hmzy.exe · 문자열표): 팁 s_02555 「미션은 이어지는 작은 퀘스트로 되어 있어 중간에 미션 장소를 떠날 수 없다. 접속을 끊으면 진행이 자동 저장된다」,
/// 게임 입장(0x3e4 → 0x581630)은 현재 미션을 0 으로 비우고(0x56e4c0), 미션 상태는 서버 0x582 (미션, 마지막으로 끝낸 퀘스트 → 0x49a920)로만 다시 켜짐 = 이어서 함.
/// 접속 때 원작 서버가 어느 맵에 세우는지는 클라에 없음(서버 규칙) → 리메이크:
///  (A) 유예 — 살아 있는 채로 끊기면 진행(run) · 방 · 처치 기록을 MissionRejoinGrace 동안 붙잡아 둠(포기 처리 · 실패 결과 없음). 그 안에 같은 캐릭터가 들어오면 같은 진행의 같은 방, 끊긴 자리로.
///      진행 안에 아무도 없으면 그 진행의 방들을 멈춤(몬스터 AI 안 돎 · 미션 시간 · 콤보 · 드롭 시각 미룸 — ESC 멈춤과 같은 ShiftRoomTimes). 다른 파티원이 남아 있으면 진행은 그대로 흐름.
///  (B) 유예가 지났거나 진행이 없어졌으면(서버 재시작 포함) — 저장 맵이 미션 방이면 그 미션을 시작 맵에서 새로 시작(혼자, 퀘스트 진행은 DB 에 남아 이어짐 = 원작 「진행 저장 · 이어서 함」).
///      그래서 미션 방 안에서는 맵 번호 · 위치도 저장(SavesPosition). 클리어 · 실패가 정해지면 그때 나갈 맵(클리어 = MissionLeaveTarget, 실패 = 후송 마을)을 바로 저장.
///  쓰러진 채로 끊겼으면 유예 없이 지금처럼 포기, 다시 들어오면 마을(설계 §6-4 「죽은 채로 끝났으면 마을에서 HP 50%」 · 필드 C7 과 같은 규칙).
/// 파티: 끊기면 파티에서 빠지는 규칙(설계)은 그대로 — 유예 안에 다시 들어오면 같은 진행 · 방에 합류하고, 파티는 다시 초대.
/// 튜토리얼은 이미 「끊기면 다시 11 부터」(설계 11 문서 T3)라 마을로 튕기지 않음 → 그대로. 미션이 아닌 던전 인스턴스는 없음(maps.csv 던전 = 모두 mission_maps — GameData 검사).
/// </summary>
public sealed partial class GameWorld
{
    /// <summary>끊긴 뒤 같은 진행으로 돌아올 수 있는 시간. **원작 숫자 없음** — 메인 지정 5분</summary>
    public static readonly TimeSpan MissionRejoinGrace = TimeSpan.FromMinutes(5);

    sealed class MissionHold
    {
        public long CharId;
        public string Name = "";
        public int MapId;
        public float X, Z;
        public short Dir;
        public DateTime Since, Until;
    }

    /// <summary>끊긴 캐릭터 → 붙잡아 둔 진행 (유예 중)</summary>
    readonly Dictionary<long, (MissionRun Run, MissionHold Hold)> _missionHolds = new();

    /// <summary>OnJoin 이 고른 미션 입장 (유예 복귀 = Run 있음, 새로 시작 = Fresh)</summary>
    sealed record MissionJoin(Room Room, MissionRun? Run, bool Fresh);

    /// <summary>저장할 때 위치(맵 번호)도 쓰는 방: 마을 · 필드 + 끝나지 않은 미션 진행의 방 (끊겼다 들어올 때 어느 미션인지 알게)</summary>
    bool SavesPosition(Room r) => IsSharedMap(r.Map.Kind) || MissionOf(r) is { Over: false };

    /// <summary>위치만 따로 정해 저장 (인스턴스 안에서 「나갈 곳」을 미리 — 튜토리얼 끝과 같은 방식)</summary>
    void SaveCharacterAt(Player p, Room target, string why)
    {
        var snap = p.Snapshot(true);
        _save.Enqueue(new SaveWorker.CharacterSave(p.CharId, true, target.MapId, target.Map.SpawnX, target.Map.SpawnZ, (short)target.Map.Dir,
            0, snap.Level, snap.Exp, snap.Hp, snap.Mp, snap.Gold, snap.Bp));
        _log.LogInformation("미션 {Why}: {Name} (캐릭터 {Char}) 저장 맵 = {Map} (다시 접속하면 여기)", why, p.Name, p.CharId, target.MapId);
    }

    // ------------------------------------------------------------------ 끊김

    /// <summary>
    /// 접속 끊김(RemovePlayer) · 중복 접속으로 밀려남(OnJoin) 직전, 아직 미션 방에 있을 때 부름 → 유예 등록.
    /// 등록하면 MissionOnLeave 는 포기(실패 결과)로 보지 않고, MissionKeepsRoom 은 방을 남김
    /// </summary>
    void MissionHoldOnDisconnect(Player p)
    {
        var run = MissionOf(p.Room);
        if (run == null || run.Over || p.MissionLeaving) return;
        if (p.Dead)
        {
            _log.LogInformation("미션 {Mission} 진행 {Run}: {Name} 쓰러진 채 접속 끊김 — 유예 없이 포기 (다시 접속하면 마을)", run.Def.Id, run.Id, p.Name);
            return;
        }
        var now = DateTime.UtcNow;
        var hold = new MissionHold { CharId = p.CharId, Name = p.Name, MapId = p.Room.MapId, X = p.X, Z = p.Z, Dir = p.Dir, Since = now, Until = now + MissionRejoinGrace };
        if (_missionHolds.Remove(p.CharId, out var prev)) prev.Run.Holds.Remove(p.CharId);
        run.Holds[p.CharId] = hold;
        _missionHolds[p.CharId] = (run, hold);
        _log.LogInformation("미션 {Mission} 진행 {Run}: {Name} 접속 끊김 — {Sec:F0}초 동안 진행 · 방 {Map} 유지 (다시 들어오면 이어서, 남은 사람 {Left}명)",
            run.Def.Id, run.Id, p.Name, MissionRejoinGrace.TotalSeconds, hold.MapId, run.PlayerCount - (p.Room.FindPlayer(p.CharId) != null ? 1 : 0));
        Schedule(MissionRejoinGrace, () => MissionHoldExpire(hold));
    }

    /// <summary>유예가 끝남 → 지금처럼 포기 (본인은 접속해 있지 않아 결과는 안 보냄). 진행 안에 아무도 없으면 방 정리</summary>
    void MissionHoldExpire(MissionHold hold)
    {
        if (!_missionHolds.TryGetValue(hold.CharId, out var e) || e.Hold != hold) return;   // 이미 돌아왔거나 새 유예로 바뀜
        var left = hold.Until - DateTime.UtcNow;
        if (left > TimeSpan.FromSeconds(1)) { Schedule(left, () => MissionHoldExpire(hold)); return; }   // 유예가 늘어남 (배포 종료 뒤 접속 다시 받음 — GameWorld.Resume.cs)
        _missionHolds.Remove(hold.CharId);
        var run = e.Run;
        run.Holds.Remove(hold.CharId);
        _log.LogInformation("미션 {Mission} 진행 {Run}: {Name} 유예 {Sec:F0}초 지남 — 포기 (다시 접속하면 저장 맵의 미션을 시작 맵부터)", run.Def.Id, run.Id, hold.Name, MissionRejoinGrace.TotalSeconds);
        if (!run.Over) CheckMissionAllDead(run);
        EndMissionRunIfEmpty(run);
    }

    /// <summary>사람도 유예도 없는 진행의 방을 모두 정리 (RemoveFromRoom 의 빈 방 파괴와 같은 끝)</summary>
    void EndMissionRunIfEmpty(MissionRun run)
    {
        if (run.PlayerCount > 0 || run.Holds.Count > 0 || run.Moving > 0 || run.Rooms.Count == 0) return;
        var room = run.Rooms.Values.First();
        _instances.Remove(room.InstanceId);
        _log.LogInformation("던전 인스턴스 {Id} (맵 {Map}) 파괴 · {Sec:F0}초 유지 (미션 유예 끝)", room.InstanceId, room.MapId, (DateTime.UtcNow - room.CreatedAt).TotalSeconds);
        OnMissionRoomDestroyed(room);   // 같은 진행의 나머지 빈 방도 정리
    }

    /// <summary>OnMissionRoomDestroyed 가 진행을 끝낼 때 — 남은 유예 지움</summary>
    void DropMissionHolds(MissionRun run)
    {
        foreach (var id in run.Holds.Keys.ToList()) _missionHolds.Remove(id);
        run.Holds.Clear();
    }

    // ------------------------------------------------------------------ 멈춤 (진행 안에 아무도 없을 때)

    /// <summary>유예만 남고 사람은 없는 진행의 방 = 몬스터 AI 를 돌리지 않음 (RunTick)</summary>
    bool MissionHoldFrozen(Room r) => MissionOf(r) is { } run && run.Holds.Count > 0 && run.PlayerCount == 0;

    /// <summary>매 틱 (PauseTick 옆): 멈춘 진행의 시각을 지난 만큼 미룸 → 끊긴 동안 시간이 흐르지 않은 것과 같음 (결과 시간 · 퍼펙트 시간 · 콤보 · 몬스터 공격/리스폰 · 드롭)</summary>
    void MissionHoldTick(DateTime now)
    {
        if (_missionHolds.Count == 0) return;
        foreach (var run in _missionHolds.Values.Select(v => v.Run).Distinct().ToList())
        {
            if (run.PlayerCount > 0 || run.Over) { run.FrozenLast = null; continue; }
            if (run.FrozenLast is not { } last) { run.FrozenLast = now; continue; }
            var d = now - last;
            run.FrozenLast = now;
            if (d <= TimeSpan.Zero) continue;
            foreach (var room in run.Rooms.Values) ShiftRoomTimes(room, d, shiftRun: false);
            run.StartedAt = Later(run.StartedAt, d);
            foreach (var st in run.Stats.Values) st.LastHitAt = Later(st.LastHitAt, d);
        }
    }

    // ------------------------------------------------------------------ 다시 접속

    /// <summary>
    /// OnJoin 이 입장 맵을 고를 때 (튜토리얼 · 퀘스트 맵 규칙 뒤). null = 미션과 상관없음(지금 규칙대로).
    /// c 의 맵 · 위치를 고친 입장 정보로 바꿈
    /// </summary>
    MissionJoin? MissionJoinRoom(CharacterInfo c)
    {
        // (A) 유예 안 — 같은 진행 · 같은 방 · 끊긴 자리
        if (_missionHolds.Remove(c.CharId, out var e))
        {
            var (run, hold) = e;
            run.Holds.Remove(c.CharId);
            if (!run.Over && run.Rooms.TryGetValue(hold.MapId, out var room) && _instances.ContainsKey(room.InstanceId))
            {
                c.MapId = room.MapId; c.PosX = hold.X; c.PosZ = hold.Z; c.Dir = hold.Dir;
                _log.LogInformation("미션 {Mission} 진행 {Run}: {Name} 다시 접속 ({Sec:F0}초 만) — 같은 진행 · 방 {Map} 끊긴 자리로 (남은 사람 {Left}명)",
                    run.Def.Id, run.Id, c.Name, (DateTime.UtcNow - hold.Since).TotalSeconds, room.MapId, run.PlayerCount);
                return new MissionJoin(room, run, false);
            }
            _log.LogInformation("미션 {Mission} 진행 {Run}: {Name} 다시 접속했지만 진행이 이미 끝남(클리어 {Cleared} · 실패 {Failed}) — 저장 맵 규칙으로",
                run.Def.Id, run.Id, c.Name, run.Cleared, run.Failed);
            EndMissionRunIfEmpty(run);
        }

        // (B) 저장 맵이 미션 방 = 끝나지 않은 진행 중에 끊김 → 그 미션을 시작 맵부터 새로 (퀘스트 진행은 DB 그대로)
        if (TutorialRules.IsTutorialMap(c.MapId) || _data.MissionOfMap(c.MapId) is not { } m) return null;
        if (c.Hp <= 0)
        {
            _log.LogInformation("미션 {Mission} 방 {Map} 에서 쓰러진 채 끝난 {Name} — 마을로 (설계 §6-4)", m.Id, c.MapId, c.Name);
            return null;
        }
        int entry = m.Phase <= Settings.ContentPhase ? MissionEntryMap(m) : 0;
        if (entry == 0 || !_data.Maps.TryGetValue(entry, out var map) || map.Kind != MapKind.Dungeon)
        {
            _log.LogWarning("미션 {Mission} {Title}: {Name} 이 미션 방 {Map} 에서 끊겼지만 다시 시작할 시작 맵이 없음(단계 {Phase} · 조립 안 됨) — 기본 마을로",
                m.Id, m.Title, c.Name, c.MapId, m.Phase);
            return null;
        }
        var fresh = new Room(map, ++_nextInstanceId);
        _instances[fresh.InstanceId] = fresh;
        SpawnMonsters(fresh, 1);
        _log.LogInformation("미션 {Mission} {Title}: {Name} 이 미션 방 {Saved} 에서 끊겼던 진행이 없어 시작 맵 {Map} 부터 다시 (인스턴스 {Id} · 몬스터 {Mobs}, 퀘스트 진행 유지)",
            m.Id, m.Title, c.Name, c.MapId, entry, fresh.InstanceId, fresh.Monsters.Count);
        c.MapId = entry; c.PosX = map.SpawnX; c.PosZ = map.SpawnZ; c.Dir = (short)map.Dir;
        return new MissionJoin(fresh, null, true);
    }

    /// <summary>OnJoin 이 EnterMap 을 보낸 뒤: 미션 상태 알림 (유예 복귀 = S2C_MissionEnter First false, 새로 시작 = 진행 시작 → First true · 미션 제목)</summary>
    void MissionAfterJoin(Player p, MissionJoin j)
    {
        if (j.Fresh) { OnMissionInstanceCreated(j.Room, new List<Player> { p }); return; }
        if (j.Run is { } run)
        {
            run.StatOf(p.CharId);
            p.Session.Send(new S2C_MissionEnter { MissionId = run.Def.Id, MapId = j.Room.MapId, First = false });
            MissionGateSync(p);   // #50 · #51 끊김 복귀 · 이어하기 — 퀘스트 기록으로 다시 계산한 닫힌 문
        }
    }
}
