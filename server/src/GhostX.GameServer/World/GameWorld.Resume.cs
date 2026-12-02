using System.Text.Json;
using Dapper;
using GhostX.Shared;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;
using MySqlConnector;

namespace GhostX.GameServer.World;

/// <summary>
/// 배포 안내 알림 · 10초 종료 · 접속 이어하기 (사용자 요청 2026-12-03). 설명 · 저장 대상 표: 01.Rebuild/00.설계/운영_배포안내_이어하기.md
///  - NOTICE_ALL {text, issuedAt} → 접속자 전원 S2C_ServerNotice(Text = ServerOpsNotice.Prefix + 문장) — 클라는 화면 가운데 위 알림(맵 이동 알림 자리), 채팅 X.
///  - SHUTDOWN_NOTICE {issuedAt} → 전원에게 「잠시 후 서버 배포로 인해 10초 뒤 강제 종료됩니다.」 + 새 접속 막음 → 10초 뒤 모두 저장(캐릭터 + 이어하기)
///    → S2C_Kick(ServerShutdown) → 이어하기 DB 기록이 끝나면 명령 완료(status 1) = 배포 스크립트가 이걸 보고 서버를 바꿈.
///    서버가 ReopenAfterMinutes 안에 안 바뀌면(배포 실패) 접속을 다시 받고, 저장해 둔 이어하기는 이 서버 메모리에서 그대로 씀.
///  - 서버 정상 종료(SIGTERM — ResumeStopHook 가 소켓 서버보다 먼저 부름)에도 같은 저장 (배포 종료 때 이미 했으면 건너뜀).
///  - 새 서버 시작(StartAsync) 때 player_resume_state 를 읽어 미션 진행을 다시 세우고(방 · 몬스터 · 처치 · 보스 · 다시 돌기 · 경과 시간) 파티원마다 유예(MissionHold)로 붙잡아 둠
///    → 다시 접속하면 기존 유예 복귀 흐름(GameWorld.MissionRejoin.cs (A))으로 같은 진행 · 같은 방 · 끊긴 자리. 아무도 없는 동안은 진행이 멈춤(MissionHoldTick) = 시간이 흐르지 않음.
///    나머지(시간 제한 퀘스트 남은 시간 · 입장권 문 · 요괴병기 패시브 버프)는 접속할 때 붙이고 줄을 지움(1회용).
///  - 24시간보다 오래된 줄 · 모양이 다른 줄 · 미션 · 맵 정의가 바뀐 진행은 Warn/Error 로그 후 원래 규칙(저장 맵 · 미션 시작 맵부터) — 몰래 대체하지 않음.
/// 파티: 끊기면 파티에서 빠지는 규칙(설계 · MissionRejoin)은 그대로 — 파티원 각자 같은 진행 · 방으로 돌아오고 파티는 다시 초대.
/// </summary>
public sealed partial class GameWorld
{
    /// <summary>배포 종료 안내 뒤 새 접속을 막는 중 (TcpGameServer 가 다른 스레드에서 읽음)</summary>
    volatile bool _closing;
    /// <summary>이어하기를 이미 DB 에 썼음 — SIGTERM 때 다시 쓰지 않음 (DB 스레드에서도 씀)</summary>
    volatile bool _resumeCaptured;
    /// <summary>이어하기를 찍은 뒤 끊기 전까지: 플레이어 입력 · 몬스터 AI 멈춤 (찍은 상태와 달라지지 않게)</summary>
    bool _resumeFrozen;
    bool _shutdownPending;
    /// <summary>마지막 배포 종료 때 찍은 상태 (배포가 안 끝나 접속을 다시 받을 때 _resumePending 으로)</summary>
    List<ResumeState>? _lastCaptured;

    /// <summary>시작 때 읽은(또는 배포 종료 뒤 다시 연) 이어하기 — 그 캐릭터가 접속하면 붙이고 DB 줄을 지움</summary>
    readonly Dictionary<long, ResumeState> _resumePending = new();

    /// <summary>배포 종료 중이라 새 접속을 받지 않음</summary>
    public bool Closing => _closing;

    // ------------------------------------------------------------------ 운영 명령

    void CheckStale(JsonElement pl)
    {
        long issued = LongOf(pl, "issuedAt");
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (ServerOpsNotice.Stale(issued, now))
            throw Bad(issued <= 0 ? "payload 에 issuedAt(유닉스 초)이 없습니다 — 배포 스크립트로 넣을 것." : $"오래된 명령이라 실행 안 함 ({now - issued}초 전, 상한 {ServerOpsNotice.StaleSeconds}초).");
    }

    static long LongOf(JsonElement p, string name) =>
        p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : 0;

    int BroadcastOpsNotice(string text)
    {
        var msg = new S2C_ServerNotice { Text = ServerOpsNotice.Wrap(text) };
        foreach (var p in _players.Values) p.Session.Send(msg);
        return _players.Count;
    }

    /// <summary>NOTICE_ALL {text, issuedAt}: 접속자 전원에게 화면 가운데 위 알림</summary>
    void CmdNoticeAll(ServerCommandRow cmd, TaskCompletionSource<bool> done)
    {
        var pl = Payload(cmd);
        var text = Str(pl, "text")?.Trim() ?? throw Bad("payload 에 text 가 없습니다.");
        if (text.Length == 0 || text.Length > ServerOpsNotice.MaxLength) throw Bad($"알림 문장 길이가 올바르지 않습니다 ({text.Length}자, 1~{ServerOpsNotice.MaxLength}).");
        CheckStale(pl);
        int n = BroadcastOpsNotice(text);
        _log.LogInformation("[운영 알림] 접속자 {Count}명에게: {Text}", n, text);
        Finish(cmd, done, true, $"접속자 {n}명에게 알림: {text}");
    }

    /// <summary>SHUTDOWN_NOTICE {issuedAt}: 종료 안내 → 10초 뒤 저장 · 접속 끊기. 명령 완료 = 이어하기 DB 기록 끝 (배포 스크립트가 기다림)</summary>
    void CmdShutdownNotice(ServerCommandRow cmd, TaskCompletionSource<bool> done)
    {
        CheckStale(Payload(cmd));
        if (_shutdownPending || _closing) throw Bad("이미 배포 종료가 진행 중입니다.");
        _shutdownPending = true;
        _closing = true;   // 안내 순간부터 새 접속은 받지 않음 (10초 안에 들어와도 곧 끊김)
        int n = BroadcastOpsNotice(ServerOpsNotice.ShutdownText);
        _log.LogWarning("[배포 종료] 접속자 {Count}명에게 종료 안내 — {Sec}초 뒤 저장 · 접속 종료, 새 접속 막음", n, ServerOpsNotice.ShutdownDelaySeconds);
        Schedule(TimeSpan.FromSeconds(ServerOpsNotice.ShutdownDelaySeconds), () => ShutdownNow(cmd, done));
    }

    void ShutdownNow(ServerCommandRow cmd, TaskCompletionSource<bool> done)
    {
        _shutdownPending = false;
        var states = CaptureResumeStates("배포 종료");
        _resumeFrozen = true;
        _lastCaptured = states;
        var sessions = _players.Values.Select(p => p.Session).ToList();
        Finish(cmd, done, true, "", async (c, t) =>
        {
            await WriteResumeRows(c, t, states);
            return new WorkResult(true, $"이어하기 {states.Count}명 저장 · 접속 {sessions.Count}명 종료");
        },
        (ok, _) =>
        {
            if (ok) { _resumeCaptured = true; _log.LogInformation("[배포 종료] 이어하기 {Count}명 DB 기록 끝 — 서버를 바꿔도 됨", states.Count); }
            else _log.LogError("[배포 종료] 이어하기 {Count}명 DB 기록 실패 — 다시 접속하면 원래 규칙(저장 맵 · 미션 시작 맵부터). 서버 종료(SIGTERM) 때 남은 유예만 다시 저장", states.Count);
        });
        foreach (var s in sessions) s.Kick(KickReason.ServerShutdown, ServerOpsNotice.KickText);
        _log.LogWarning("[배포 종료] 접속 {Count}명 끊음 (이어하기 {States}명 저장 중) — {Min}분 안에 서버가 바뀌지 않으면 접속을 다시 받음",
            sessions.Count, states.Count, ServerOpsNotice.ReopenAfterMinutes);
        Schedule(TimeSpan.FromMinutes(ServerOpsNotice.ReopenAfterMinutes), ReopenAfterShutdown);
    }

    /// <summary>배포 종료 뒤 서버가 바뀌지 않음(배포 실패 등) → 접속을 다시 받음. 찍어 둔 이어하기는 이 서버 메모리에서 그대로 (유예도 24시간으로)</summary>
    void ReopenAfterShutdown()
    {
        if (!_closing) return;
        _closing = false;
        _resumeFrozen = false;
        _resumeCaptured = false;   // 다음 종료 때 다시 저장
        int n = 0;
        foreach (var s in _lastCaptured ?? new List<ResumeState>())
            if (!_players.ContainsKey(s.CharId)) { _resumePending[s.CharId] = s; n++; }
        _lastCaptured = null;
        foreach (var (_, (_, hold)) in _missionHolds)
        {
            var until = hold.Since + ResumeStateRules.MaxAge;
            if (until > hold.Until) hold.Until = until;
        }
        _log.LogWarning("[배포 종료] {Min}분이 지나도 서버가 바뀌지 않음(배포 실패?) — 접속을 다시 받음 · 이어하기 {Count}명은 이 서버에서 그대로 · 미션 유예 {Holds}명 24시간으로",
            ServerOpsNotice.ReopenAfterMinutes, n, _missionHolds.Count);
    }

    // ------------------------------------------------------------------ 서버 종료 (SIGTERM — ResumeStopHook)

    /// <summary>소켓 서버가 접속자를 끊기 전에 부름: 아직 이어하기를 안 썼으면 로직 스레드에서 찍고 DB 에 씀. true = 썼거나 쓸 것 없음</summary>
    public Task<bool> CaptureOnStopAsync()
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (_thread == null || !_thread.IsAlive || _stopping) { tcs.TrySetResult(false); return tcs.Task; }
        _inputs.Writer.TryWrite(new InvokeInput(() =>
        {
            if (_resumeCaptured) { _log.LogInformation("[서버 종료] 이어하기는 배포 종료 때 이미 저장함 — 건너뜀"); tcs.TrySetResult(true); return; }
            _closing = true;
            var states = CaptureResumeStates("서버 종료");
            _resumeFrozen = true;
            if (states.Count == 0) { _log.LogInformation("[서버 종료] 이어하기 저장할 캐릭터 없음"); tcs.TrySetResult(true); return; }
            _save.Enqueue(new SaveWorker.DbJob(0, "이어하기 저장 (서버 종료)", async (c, t) => { await WriteResumeRows(c, t, states); return null; },
                (ok, _) =>
                {
                    if (ok) { _resumeCaptured = true; _log.LogInformation("[서버 종료] 이어하기 {Count}명 DB 기록 끝", states.Count); }
                    else _log.LogError("[서버 종료] 이어하기 {Count}명 DB 기록 실패 — 다시 접속하면 원래 규칙(저장 맵 · 미션 시작 맵부터)", states.Count);
                    tcs.TrySetResult(ok);
                }));
        }));
        return tcs.Task;
    }

    // ------------------------------------------------------------------ 찍기

    /// <summary>
    /// 접속 중인 캐릭터(캐릭터 저장도 같이 큐에) + 미션 유예 중인 캐릭터의 이어하기 상태. 로직 스레드(또는 멈춘 뒤)에서만.
    /// 시작 때 읽고 아직 안 들어온 캐릭터(유예도 없음)는 DB 줄을 그대로 둠
    /// </summary>
    List<ResumeState> CaptureResumeStates(string reason)
    {
        var now = DateTime.UtcNow;
        var ver = $"protocol {GxVersion.Protocol} · data {_data.ShortVersion}";
        var runs = new Dictionary<MissionRun, ResumeMission>();
        var list = new List<ResumeState>();
        int inMission = 0;

        ResumeState New(long cid) => new() { CharId = cid, SavedAtUtc = now, ServerVersion = ver, Reason = reason };

        foreach (var p in _players.Values)
        {
            SaveCharacter(p);   // 위치(마을 · 필드 · 끝나지 않은 미션 방) · 레벨 · 경험치 · HP · GP · 원 · BP · 증폭옥 내구도
            var st = New(p.CharId);
            CaptureExtras(st, p.CharId, now);
            if (p.Quests.Loaded)
                foreach (var e in p.Quests.Active.Values)
                    if (e.Deadline.HasValue && (e.State == QuestState.Progress || e.State == QuestState.Ready))
                        st.QuestTimers.Add(new ResumeQuestTimer { QuestId = e.QuestId, RemainMs = ResumeStateRules.Remain(e.Deadline.Value, now) });
            // 쓰러진 사람은 미션에 붙잡지 않음 — 기존 규칙 「쓰러진 채 끊기면 유예 없음, 다시 들어오면 마을 HP 50%」(접속 끊기로 무료 부활 방지, GameWorld.MissionRejoin.cs)
            if (MissionOf(p.Room) is { Over: false } run && !p.Dead)
            {
                st.Mission = MemberMission(runs, run, now, p.Room.MapId, p.X, p.Z, p.Dir);
                inMission++;
            }
            list.Add(st);
        }
        foreach (var (cid, (run, hold)) in _missionHolds)
        {
            if (_players.ContainsKey(cid) || run.Over) continue;
            var st = New(cid);
            if (_resumePending.TryGetValue(cid, out var prev)) st.QuestTimers = prev.QuestTimers;   // 시작 때 읽고 아직 안 들어온 사람 — 남은 시간 그대로
            CaptureExtras(st, cid, now);
            st.Mission = MemberMission(runs, run, now, hold.MapId, hold.X, hold.Z, hold.Dir);
            inMission++;
            list.Add(st);
        }
        _log.LogInformation("[{Reason}] 이어하기 찍음: {Count}명 (미션 안 {InMission}명 · 미션 진행 {Runs}개)", reason, list.Count, inMission, runs.Count);
        return list;
    }

    /// <summary>입장권 문 · 요괴병기 패시브 버프 (캐릭터 번호로 든 서버 메모리)</summary>
    void CaptureExtras(ResumeState st, long cid, DateTime now)
    {
        if (_gateTickets.TryGetValue(cid, out var gates)) st.GateTickets = gates.OrderBy(x => x).ToList();
        if (_armPassive.TryGetValue(cid, out var a))
        {
            var b = new ResumeArmBuffs
            {
                CritMs = ResumeStateRules.Remain(a.CritUntil, now), CritPct = a.CritPct,
                PhysMs = ResumeStateRules.Remain(a.PhysUntil, now), PhysPct = a.PhysPct,
                AllMs = ResumeStateRules.Remain(a.AllUntil, now), AllPct = a.AllPct,
                WallMs = ResumeStateRules.Remain(a.WallUntil, now),
            };
            foreach (var (skill, at) in a.ReadyAt)
            {
                var ms = ResumeStateRules.Remain(at, now);
                if (ms > 0) b.ReadyAt.Add(new ResumeCooldown { SkillId = skill, RemainMs = ms });
            }
            if (b.CritMs > 0 || b.PhysMs > 0 || b.AllMs > 0 || b.WallMs > 0 || b.ReadyAt.Count > 0) st.ArmBuffs = b;
        }
    }

    /// <summary>진행 전체는 한 번만 찍고(같은 RunKey · 같은 목록), 사람마다 방 · 자리만 다르게</summary>
    ResumeMission MemberMission(Dictionary<MissionRun, ResumeMission> runs, MissionRun run, DateTime now, int mapId, float x, float z, short dir)
    {
        if (!runs.TryGetValue(run, out var b)) runs[run] = b = SnapshotRun(run, now);
        return new ResumeMission
        {
            RunKey = b.RunKey, MissionId = b.MissionId, ElapsedMs = b.ElapsedMs, PartySize = b.PartySize, BossRush = b.BossRush,
            MapId = mapId, X = x, Z = z, Dir = dir,
            Rooms = b.Rooms, Stats = b.Stats, BossKills = b.BossKills, Replay = b.Replay,
        };
    }

    ResumeMission SnapshotRun(MissionRun run, DateTime now)
    {
        var m = new ResumeMission
        {
            RunKey = Guid.NewGuid().ToString("N"), MissionId = run.Def.Id, PartySize = run.PartySize, BossRush = run.BossRush,
            ElapsedMs = Math.Max(0, (long)(now - run.StartedAt).TotalMilliseconds),
        };
        foreach (var (mapId, room) in run.Rooms)
        {
            var rr = new ResumeRoom { MapId = mapId, Cleared = room.Cleared };
            foreach (var mon in room.Monsters)
                rr.Monsters.Add(new ResumeMonster
                {
                    MonsterId = mon.Def.Id, SpawnIndex = mon.Spawn != null ? room.Map.Spawns.IndexOf(mon.Spawn) : -1,
                    X = mon.X, Z = mon.Z, HomeX = mon.HomeX, HomeZ = mon.HomeZ, Dir = mon.Dir,
                    Hp = mon.Hp, MaxHp = mon.MaxHp, Dead = !mon.Alive,
                    RespawnMs = mon.Alive ? ResumeStateRules.None : ResumeStateRules.Remain(mon.RespawnAt, now),
                });
            foreach (var d in room.Drops.Values)
            {
                if (d.PendingBy != 0 && (d.InstantTo == 0 || d.Committing)) continue;   // 줍기 DB 중 = 곧 가방에 들어감
                rr.Drops.Add(new ResumeDrop
                {
                    ItemId = d.ItemId, Count = d.Count, X = d.X, Z = d.Z, SourceMonsterId = d.SourceMonsterId,
                    Owners = d.InstantTo != 0 ? new List<long> { d.InstantTo } : d.Owners.ToList(),
                    OwnMs = d.InstantTo != 0 ? ResumeStateRules.Remain(now.Add(Drop.OwnTime), now) : ResumeStateRules.Remain(d.OwnUntil, now),
                    ExpireMs = ResumeStateRules.Remain(d.ExpireAt, now),
                });
            }
            m.Rooms.Add(rr);
        }
        foreach (var (cid, s) in run.Stats)
            m.Stats.Add(new ResumeMissionStat { CharId = cid, Deaths = s.Deaths, Kills = s.Kills, BossKills = s.BossKills, Combo = s.Combo, MaxCombo = s.MaxCombo });
        if (_missionBossKills.TryGetValue(run.Id, out var bk)) m.BossKills = bk.OrderBy(x => x).ToList();
        if (_missionReplay.TryGetValue(run.Id, out var rp))
            m.Replay = new ResumeReplay
            {
                Used = rp.Used.OrderBy(x => x).ToList(),
                Kills = rp.Kills.Select(kv => new ResumeReplayKill { MapId = kv.Key.Map, MonsterId = kv.Key.Monster, Count = kv.Value }).ToList(),
                VisitNoticed = rp.VisitNoticed.OrderBy(x => x).ToList(),
                GroupNoticed = rp.GroupNoticed.Select(g => new ResumeReplayGroup { Route = g.Route, Group = g.Group }).ToList(),
            };
        return m;
    }

    static async Task WriteResumeRows(MySqlConnection c, MySqlTransaction t, List<ResumeState> states)
    {
        foreach (var s in states)
            await c.ExecuteAsync(
                "INSERT INTO player_resume_state (char_id, state, saved_at, server_version, reason) VALUES (@cid, @json, @at, @ver, @why) " +
                "ON DUPLICATE KEY UPDATE state = VALUES(state), saved_at = VALUES(saved_at), server_version = VALUES(server_version), reason = VALUES(reason)",
                new { cid = s.CharId, json = ResumeStateCodec.Serialize(s), at = s.SavedAtUtc, ver = s.ServerVersion, why = s.Reason }, t);
    }

    // ------------------------------------------------------------------ 시작 때 읽기 · 미션 진행 다시 세우기

    sealed record ResumeRow(long CharId, string State, string? Name);

    /// <summary>StartAsync 가 로직 스레드 시작 전에 부름</summary>
    async Task LoadResumeStatesAsync()
    {
        List<ResumeRow> rows;
        try
        {
            await using var c = await _db.OpenAsync();
            rows = (await c.QueryAsync<ResumeRow>(
                "SELECT r.char_id AS CharId, CAST(r.state AS CHAR) AS State, ch.name AS Name FROM player_resume_state r LEFT JOIN `character` ch ON ch.char_id = r.char_id")).ToList();
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "[이어하기] player_resume_state 를 읽지 못함 — 이번 실행은 이어하기 없이 (다시 접속하면 원래 규칙: 저장 맵 · 미션 시작 맵부터)");
            return;
        }
        if (rows.Count == 0) { _log.LogInformation("[이어하기] 저장된 상태 없음"); return; }

        var now = DateTime.UtcNow;
        var drop = new List<long>();
        var names = new Dictionary<long, string>();
        foreach (var r in rows)
        {
            names[r.CharId] = r.Name ?? "";
            var st = ResumeStateCodec.Deserialize(r.State, out var why);
            if (st == null) { _log.LogWarning("[이어하기] 캐릭터 {Char} {Name} 상태를 읽을 수 없어 버림 ({Why}) — 원래 규칙으로", r.CharId, r.Name, why); drop.Add(r.CharId); continue; }
            var saved = DateTime.SpecifyKind(st.SavedAtUtc, DateTimeKind.Utc);
            if (ResumeStateRules.Expired(saved, now))
            {
                _log.LogWarning("[이어하기] 캐릭터 {Char} {Name} 상태가 {Hours:F1}시간 전 것(상한 {Max}시간)이라 버림 — 원래 규칙(저장 맵 · 미션 시작 맵부터)으로",
                    r.CharId, r.Name, (now - saved).TotalHours, ResumeStateRules.MaxAge.TotalHours);
                drop.Add(r.CharId);
                continue;
            }
            st.SavedAtUtc = saved;
            st.CharId = r.CharId;
            _resumePending[r.CharId] = st;
        }

        int runs = 0;
        foreach (var g in _resumePending.Values.Where(s => s.Mission != null).GroupBy(s => s.Mission!.RunKey).ToList())
            if (RestoreMissionRun(g.ToList(), names, now)) runs++;

        if (drop.Count > 0)
        {
            try
            {
                await using var c = await _db.OpenAsync();
                await c.ExecuteAsync("DELETE FROM player_resume_state WHERE char_id IN @drop", new { drop });
            }
            catch (Exception ex) { _log.LogError(ex, "[이어하기] 버린 상태 {Count}줄 지우기 실패 (다음 시작 때 다시 버림)", drop.Count); }
        }
        _log.LogInformation("[이어하기] 저장된 상태 {Rows}줄 → 이어하기 {Count}명 대기 · 미션 진행 {Runs}개 다시 세움 (유예 {Holds}명) · 버림 {Drop}줄",
            rows.Count, _resumePending.Count, runs, _missionHolds.Count, drop.Count);
    }

    /// <summary>같은 RunKey 의 파티원들 → 미션 진행 하나 + 각자 유예. 실패하면 Error 로그 후 그 사람들 Mission 을 비움(원래 규칙으로)</summary>
    bool RestoreMissionRun(List<ResumeState> members, Dictionary<long, string> names, DateTime now)
    {
        var snap = members.OrderByDescending(s => s.SavedAtUtc).First().Mission!;
        string who = string.Join(", ", members.Select(s => $"{names.GetValueOrDefault(s.CharId)}({s.CharId})"));
        void Abandon(string why)
        {
            _log.LogError("[이어하기] 미션 {Mission} 진행을 다시 세우지 못함 ({Why}) — {Who} 은 원래 규칙(그 미션 시작 맵부터)으로", snap.MissionId, why, who);
            foreach (var s in members) s.Mission = null;
        }
        if (!_data.Missions.TryGetValue(snap.MissionId, out var def)) { Abandon("미션 정의가 없음"); return false; }
        if (def.Phase > Settings.ContentPhase) { Abandon($"콘텐츠 단계 {def.Phase} > 지금 {Settings.ContentPhase}"); return false; }

        var run = new MissionRun
        {
            Id = ++_nextMissionRunId, Def = def, PartySize = Math.Max(1, snap.PartySize), BossRush = snap.BossRush,
            StartedAt = now - TimeSpan.FromMilliseconds(Math.Max(0, snap.ElapsedMs)),
        };
        int mobs = 0, drops = 0;
        foreach (var rs in snap.Rooms)
        {
            if (!_data.MissionMapAssembled(rs.MapId) || def.MapOf(rs.MapId) == null)
            {
                _log.LogError("[이어하기] 미션 {Mission} 방 {Map} 이 지금 데이터에서 그 미션의 조립된 방이 아님 — 그 방은 빼고 세움", def.Id, rs.MapId);
                continue;
            }
            var map = _data.Maps[rs.MapId];
            var room = new Room(map, ++_nextInstanceId) { Cleared = rs.Cleared };
            foreach (var rm in rs.Monsters)
            {
                if (!_data.Monsters.TryGetValue(rm.MonsterId, out var md))
                {
                    _log.LogWarning("[이어하기] 미션 {Mission} 방 {Map}: 몬스터 {Monster} 정의가 없어 뺌", def.Id, rs.MapId, rm.MonsterId);
                    continue;
                }
                var sp = rm.SpawnIndex >= 0 && rm.SpawnIndex < map.Spawns.Count && map.Spawns[rm.SpawnIndex].MonsterId == md.Id ? map.Spawns[rm.SpawnIndex] : null;
                if (rm.SpawnIndex >= 0 && sp == null)
                    _log.LogWarning("[이어하기] 미션 {Mission} 방 {Map}: 몬스터 {Monster} 배치 {Idx} 가 지금 데이터와 달라 배치 없이 (다시 나오기는 몬스터 기본값)", def.Id, rs.MapId, md.Id, rm.SpawnIndex);
                var mon = new Monster(md, sp, room, rm.X, rm.Z, Math.Max(1, rm.MaxHp)) { Dir = rm.Dir, HomeX = rm.HomeX, HomeZ = rm.HomeZ };
                mon.Hp = Math.Clamp(rm.Hp, 1, mon.MaxHp);
                if (md.Boss) mon.NextPatternAt = DateTime.MaxValue;   // 전투 시작 때 정함 (SpawnMonsters 와 같음)
                if (rm.Dead)
                {
                    mon.Hp = 0;
                    mon.AiPhase = Monster.Phase.Dead;
                    mon.RespawnAt = ResumeStateRules.Restore(rm.RespawnMs, now, DateTime.MaxValue);
                }
                room.AddMonster(mon);
                mobs++;
            }
            foreach (var rd in rs.Drops)
            {
                if (!_data.Items.ContainsKey(rd.ItemId)) { _log.LogWarning("[이어하기] 미션 {Mission} 방 {Map}: 바닥 아이템 {Item} 정의가 없어 뺌", def.Id, rs.MapId, rd.ItemId); continue; }
                var d = new Drop
                {
                    ItemId = rd.ItemId, Count = rd.Count, X = rd.X, Z = rd.Z, FromX = rd.X, FromZ = rd.Z,
                    SourceMonsterId = rd.SourceMonsterId, PopAt = now, LandAt = now, Owners = rd.Owners.ToHashSet(),
                };
                d.OwnUntil = ResumeStateRules.Restore(rd.OwnMs, now, now);
                d.ExpireAt = ResumeStateRules.Restore(rd.ExpireMs, now, now + Drop.LifeTime);
                room.Drops[d.DropId] = d;
                drops++;
            }
            _instances[room.InstanceId] = room;
            _missionByRoom[room.InstanceId] = run;
            run.Rooms[rs.MapId] = room;
        }
        if (run.Rooms.Count == 0) { Abandon("다시 세울 방이 없음"); return false; }

        foreach (var s in snap.Stats)
            run.Stats[s.CharId] = new MissionStat { Deaths = s.Deaths, Kills = s.Kills, BossKills = s.BossKills, Combo = s.Combo, MaxCombo = s.MaxCombo };
        if (snap.BossKills.Count > 0) _missionBossKills[run.Id] = snap.BossKills.ToHashSet();
        if (snap.Replay is { } rp)
        {
            var st = ReplayStateOf(run);
            foreach (var u in rp.Used) st.Used.Add(u);
            foreach (var k in rp.Kills) st.Kills[(k.MapId, k.MonsterId)] = k.Count;
            foreach (var v in rp.VisitNoticed) st.VisitNoticed.Add(v);
            foreach (var g in rp.GroupNoticed) st.GroupNoticed.Add((g.Route, g.Group));
        }

        foreach (var s in members)
        {
            var mm = s.Mission!;
            if (!run.Rooms.ContainsKey(mm.MapId))
            {
                _log.LogError("[이어하기] 미션 {Mission}: {Name}({Char}) 이 있던 방 {Map} 을 다시 세우지 못해 그 사람은 원래 규칙(그 미션 시작 맵부터)으로", def.Id, names.GetValueOrDefault(s.CharId), s.CharId, mm.MapId);
                s.Mission = null;
                continue;
            }
            var hold = new MissionHold
            {
                CharId = s.CharId, Name = names.GetValueOrDefault(s.CharId) ?? "", MapId = mm.MapId, X = mm.X, Z = mm.Z, Dir = mm.Dir,
                Since = now, Until = s.SavedAtUtc + ResumeStateRules.MaxAge,
            };
            if (_missionHolds.Remove(s.CharId, out var prev)) prev.Run.Holds.Remove(s.CharId);
            run.Holds[s.CharId] = hold;
            _missionHolds[s.CharId] = (run, hold);
            Schedule(hold.Until > now ? hold.Until - now : TimeSpan.Zero, () => MissionHoldExpire(hold));
        }
        if (run.Holds.Count == 0)
        {
            foreach (var room in run.Rooms.Values) { _instances.Remove(room.InstanceId); _missionByRoom.Remove(room.InstanceId); }
            _missionBossKills.Remove(run.Id);
            _missionReplay.Remove(run.Id);
            return false;
        }
        _log.LogInformation("[이어하기] 미션 {Mission} {Title} 진행 {Run} 다시 세움 — 방 {Rooms}개 · 몬스터 {Mobs} · 바닥 아이템 {Drops} · 경과 {Sec:F0}초 · 유예 {Holds}명 ({Who})",
            def.Id, def.Title, run.Id, run.Rooms.Count, mobs, drops, snap.ElapsedMs / 1000.0, run.Holds.Count, who);
        return true;
    }

    // ------------------------------------------------------------------ 접속 때 붙이기

    /// <summary>OnJoin 이 퀘스트 읽기(QuestOnJoin) 직전에 부름 — 미션 진행은 이미 유예 복귀(MissionJoinRoom)로 붙었고, 나머지를 붙인 뒤 DB 줄을 지움</summary>
    void ResumeOnJoin(Player p)
    {
        if (!_resumePending.Remove(p.CharId, out var st)) return;
        var now = DateTime.UtcNow;
        if (st.GateTickets.Count > 0)
        {
            if (!_gateTickets.TryGetValue(p.CharId, out var set)) _gateTickets[p.CharId] = set = new HashSet<int>();
            foreach (var g in st.GateTickets) set.Add(g);
        }
        if (st.ArmBuffs is { } b)
        {
            var a = ArmState(p);
            if (b.CritMs > 0) { a.CritUntil = now.AddMilliseconds(b.CritMs); a.CritPct = b.CritPct; }
            if (b.PhysMs > 0) { a.PhysUntil = now.AddMilliseconds(b.PhysMs); a.PhysPct = b.PhysPct; }
            if (b.AllMs > 0) { a.AllUntil = now.AddMilliseconds(b.AllMs); a.AllPct = b.AllPct; }
            if (b.WallMs > 0) a.WallUntil = now.AddMilliseconds(b.WallMs);
            foreach (var r in b.ReadyAt) a.ReadyAt[r.SkillId] = now.AddMilliseconds(r.RemainMs);
        }
        // 시간 제한 퀘스트: 마감을 「지금 + 남은 시간」으로 (꺼져 있던 시간 제외). 같은 저장 큐라 바로 뒤 퀘스트 읽기가 고친 마감을 읽음
        var timers = st.QuestTimers.Where(t => t.RemainMs >= 0).ToList();
        long charId = p.CharId;
        string name = p.Name;
        int progress = (int)QuestState.Progress, ready = (int)QuestState.Ready;
        _save.Enqueue(new SaveWorker.DbJob(charId, "이어하기 적용", async (c, tx) =>
        {
            foreach (var t in timers)
                await c.ExecuteAsync(
                    "UPDATE character_quest SET deadline_at = DATE_ADD(UTC_TIMESTAMP(), INTERVAL @sec SECOND) " +
                    "WHERE char_id = @charId AND quest_id = @qid AND state IN (@progress, @ready) AND deadline_at IS NOT NULL",
                    new { sec = (long)Math.Ceiling(t.RemainMs / 1000.0), charId, qid = t.QuestId, progress, ready }, tx);
            await c.ExecuteAsync("DELETE FROM player_resume_state WHERE char_id = @charId", new { charId }, tx);
            return null;
        },
        (ok, _) =>
        {
            if (!ok) _log.LogError("[이어하기] {Name}({Char}) 시간 제한 퀘스트 마감 고치기 · 줄 지우기 실패 — 퀘스트 마감은 저장 때 그대로 흐름", name, charId);
        }));
        _log.LogInformation("[이어하기] {Name}({Char}) 접속 — {Why} {Ago:F0}초 전 상태: 미션 {Mission} · 시간 제한 퀘스트 {Timers}개 · 입장권 문 {Gates}개 · 요괴병기 버프 {Buffs}",
            p.Name, p.CharId, st.Reason, (now - st.SavedAtUtc).TotalSeconds, st.Mission != null ? $"{st.Mission.MissionId} 방 {st.Mission.MapId}" : "없음",
            timers.Count, st.GateTickets.Count, st.ArmBuffs != null ? "있음" : "없음");
    }
}

/// <summary>
/// 서버 정상 종료(SIGTERM) 때 소켓 서버(TcpGameServer — 접속자를 끊음)보다 먼저 멈추며 이어하기를 저장 (GameServerApp 등록 순서: 소켓 서버 뒤 · 명령 폴링 앞).
/// 10초 안에 안 끝나면 Error 로그 후 그대로 종료.
/// </summary>
public sealed class ResumeStopHook : Microsoft.Extensions.Hosting.IHostedService
{
    readonly GameWorld _world;
    readonly ILogger<ResumeStopHook> _log;

    public ResumeStopHook(GameWorld world, ILogger<ResumeStopHook> log) { _world = world; _log = log; }

    public Task StartAsync(CancellationToken ct) => Task.CompletedTask;

    public async Task StopAsync(CancellationToken ct)
    {
        var t = _world.CaptureOnStopAsync();
        var first = await Task.WhenAny(t, Task.Delay(TimeSpan.FromSeconds(10)));
        if (first != t) _log.LogError("[서버 종료] 이어하기 저장이 10초 안에 끝나지 않음 — 그대로 종료 (다시 접속하면 원래 규칙: 저장 맵 · 미션 시작 맵부터)");
        else if (!t.Result) _log.LogError("[서버 종료] 이어하기를 저장하지 못함 — 다시 접속하면 원래 규칙");
    }
}
