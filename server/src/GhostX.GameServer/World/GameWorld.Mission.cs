using Dapper;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// 미션 진행 (공통-5, 2026-11-28 MISSION). 근거 01.Rebuild/03.원작_동작_분석/30-미션_진행.md · 23-원작_UI_창.md §4 · 05-던전_입장_흐름.md.
/// 미션 하나 = 파티(또는 솔로) 한 번의 진행(MissionRun). 미션 안 방(맵)마다 인스턴스 룸 하나 — 출구로 다음 방에 가면 같은 진행 안의 그 방 룸으로.
/// 입장 경로: 미션 창 [시작] C2S_MissionStart(원작 0x7677) · 예전 던전 입장 C2S_DungeonEnterReq(미션 맵이면 그 미션 진행이 됨).
/// 클리어 = 원작 규칙 "클리어 퀘스트(ok_quest) 완료" (22 문서 §8 — GameWorld.Quest.cs CompleteQuest 가 OnMissionCleared 를 부름, QUEST 2026-11-28).
/// 진행 안에 ok_quest 진행자가 없으면(퀘스트 없이 들어온 던전 바로가기 · 다시 돌기) 보스 처치로 클리어 (GameWorld.cs OnDungeonCleared → MissionWaitsOkQuest, 추정).
/// </summary>
public sealed partial class GameWorld
{
    /// <summary>원작 「부활의 생령 (파티)」 (한국판 list_cashitem 150000002, 파티원 부활 party_rebirth.xml)</summary>
    public const int PartyReviveItemId = 150000002;
    /// <summary>랭킹에 싣는 줄 수 (친구 서버라 전체가 짧음 — 원작 목록 길이 제한은 못 찾음)</summary>
    const int MissionRankingLimit = 100;

    sealed class MissionStat
    {
        public int Deaths, Kills, BossKills, Combo, MaxCombo;
        public DateTime LastHitAt = DateTime.MinValue;
    }

    sealed class MissionRun
    {
        public long Id;
        public MissionDef Def = null!;
        public DateTime StartedAt = DateTime.UtcNow;
        /// <summary>미션 맵 → 그 방 룸</summary>
        public readonly Dictionary<int, Room> Rooms = new();
        public readonly Dictionary<long, MissionStat> Stats = new();
        public int PartySize;
        public bool Cleared;
        /// <summary>방 사이를 옮기는 중 (MovePlayerTo 가 빼고 넣는 사이에 진행이 비었다고 보지 않게)</summary>
        public int Moving;
        public MissionStat StatOf(long charId) => Stats.TryGetValue(charId, out var s) ? s : Stats[charId] = new MissionStat();
        public int PlayerCount => Rooms.Values.Sum(r => r.Count);
    }

    /// <summary>룸 InstanceId → 미션 진행</summary>
    readonly Dictionary<long, MissionRun> _missionByRoom = new();
    long _nextMissionRunId;

    MissionRun? MissionOf(Room room) => room.IsInstance && _missionByRoom.TryGetValue(room.InstanceId, out var r) ? r : null;

    /// <summary>
    /// 미션 입장 맵: 원작 시작 맵이 조립돼 있으면 그곳. 미궁·추가 던전(번호 ≥ 1000)은 원작이 방을 이어 붙이는 구조라(05 문서 §2) 앞 방이 조립 안 됐으면
    /// seq 순으로 첫 조립된 방부터 (악마의 발톱 = 보스 방 10010004 — 원작과 다른 점, 30 문서 §5). 본편 미션은 시작 맵이 없으면 0 (= 입장 거절)
    /// </summary>
    int MissionEntryMap(MissionDef m)
    {
        if (_data.MissionMapAssembled(m.StartMap)) return m.StartMap;
        if (!m.IsDungeon) return 0;
        return m.Maps.Select(x => x.MapId).FirstOrDefault(_data.MissionMapAssembled);
    }

    /// <summary>미션 창 [시작] (원작 0x7677). 성공·실패 모두 S2C_DungeonEnterResult</summary>
    void OnMissionStart(Player p, int missionId)
    {
        if (!_data.Missions.TryGetValue(missionId, out var m)) { DungeonResult(p, DungeonResultCode.NoMission, "없는 미션입니다."); return; }
        // 입장 조건 = 원작 limit 퀘스트 완료 (22 문서 §8 — limit 은 늘 시작 퀘스트 − 1, 이름으로 추정). 파티면 들어갈 사람 모두 (추정 — 원작 검사 위치 못 찾음).
        // 퀘스트 완료 기록 = M1 QuestBook.IsDone (GameWorld.Quest.cs). 시험용 던전 바로가기(C2S_DungeonEnterReq)는 조건 없이 그대로.
        if (m.LimitQuest > 0)
        {
            var who = p.Party?.Members.ToList() ?? new List<Player> { p };
            var notLoaded = who.FirstOrDefault(x => !x.Quests.Loaded);
            if (notLoaded != null) { DungeonResult(p, DungeonResultCode.QuestNotDone, "잠시 후 다시 시도해 주세요."); return; }
            var notDone = who.FirstOrDefault(x => !x.Quests.IsDone(m.LimitQuest));
            if (notDone != null)
            {
                var qn = _data.Quests.TryGetValue(m.LimitQuest, out var q) ? q.Title : m.LimitQuest.ToString();
                DungeonResult(p, DungeonResultCode.QuestNotDone,
                    notDone == p ? $"아직 시작할 수 없는 미션입니다. ({qn} 퀘스트 완료 필요)" : $"{notDone.Name}님이 아직 시작할 수 없는 미션입니다. ({qn} 퀘스트 완료 필요)");
                return;
            }
        }
        int entry = MissionEntryMap(m);
        if (entry == 0)
        {
            _log.LogWarning("미션 {Mission} {Title}: 시작 맵 {Map} 이 아직 조립되지 않아 입장 거절", m.Id, m.Title, m.StartMap);
            DungeonResult(p, DungeonResultCode.NotOpen, "아직 갈 수 없는 곳입니다.");
            return;
        }
        OnDungeonEnter(p, entry);
    }

    /// <summary>OnDungeonEnter 가 인스턴스를 만들고 파티원을 옮긴 직후 부름 → 미션 진행 시작</summary>
    void OnMissionInstanceCreated(Room room, List<Player> members)
    {
        var m = _data.MissionOfMap(room.MapId);
        if (m == null)
        {
            _log.LogError("던전 맵 {Map} 이 미션 표(mission_maps.csv)에 없음 — 미션 결과·귀환 없이 진행", room.MapId);
            return;
        }
        var run = new MissionRun { Id = ++_nextMissionRunId, Def = m, PartySize = members.Count };
        run.Rooms[room.MapId] = room;
        _missionByRoom[room.InstanceId] = run;
        foreach (var p in members) run.StatOf(p.CharId);
        if (room.MapId != m.StartMap)
            _log.LogInformation("미션 {Mission} {Title} 진행 {Run}: 원작 시작 맵 {Start} 이 조립 안 돼 {Map} 부터 시작 (원작과 다름)", m.Id, m.Title, run.Id, m.StartMap, room.MapId);
        else
            _log.LogInformation("미션 {Mission} {Title} 진행 {Run} 시작 · {Count}명", m.Id, m.Title, run.Id, members.Count);
        foreach (var p in members) p.Session.Send(new S2C_MissionEnter { MissionId = m.Id, MapId = room.MapId, First = true });
    }

    /// <summary>미션 안 출구 (원작 D 키): 출구 코드 % 1000 = event → mission_maps.csv exits 의 목적지 방. 같은 진행의 그 방 룸으로</summary>
    void OnMissionExit(Player p, int code)
    {
        void Notice(string text) => p.Session.Send(new S2C_SystemNotice { Text = text });
        if (p.Dead || !p.Ready) return;
        var run = MissionOf(p.Room);
        if (run == null || !_walk.TryGetValue(p.Room.MapId, out var area)) return;
        var exit = area.ExitNear(p.X, p.Z, ExitSlack);
        if (exit == null || exit.Code != code) { Notice("출구에서 너무 멀리 있습니다."); return; }
        var here = run.Def.MapOf(p.Room.MapId);
        int to = 0;
        if (here != null && !here.Exits.TryGetValue(code % 1000, out to) && run.Def.IsDungeon)
        {
            // 미궁 방 출구에 원작 route 가 없음 = 원작은 방 조각을 그때그때 이어 붙임(05 문서 §2, 재현 못 함) → seq 다음 방으로 (추정, MAPUI 2026-11-28 — 10010002 문 2001 → 10010003)
            to = run.Def.Maps.Where(x => x.Seq > here.Seq).OrderBy(x => x.Seq).Select(x => x.MapId).FirstOrDefault();
        }
        if (here == null || to == 0 || to / 10000 != run.Def.Id || !_data.MissionMapAssembled(to))
        {
            _log.LogInformation("미션 {Mission} 맵 {Map} 출구 {Code}: 목적지 없음 또는 미조립 ({To})", run.Def.Id, p.Room.MapId, code, here != null && here.Exits.TryGetValue(code % 1000, out var t) ? t : 0);
            Notice("아직 갈 수 없는 곳입니다.");
            return;
        }
        var map = _data.Maps[to];
        if (!run.Rooms.TryGetValue(to, out var target))
        {
            target = new Room(map, ++_nextInstanceId);
            _instances[target.InstanceId] = target;
            SpawnMonsters(target, run.PartySize);
            run.Rooms[to] = target;
            _missionByRoom[target.InstanceId] = run;
            _log.LogInformation("미션 {Mission} 진행 {Run}: 방 {Map} 인스턴스 {Id} 생성 · 몬스터 {Mobs}", run.Def.Id, run.Id, to, target.InstanceId, target.Monsters.Count);
        }
        // 도착 자리: 그 방에서 지금 방으로 돌아오는 출구 가운데 (없으면 입장 위치)
        float x = map.SpawnX, z = map.SpawnZ;
        var back = run.Def.MapOf(to)?.Exits.Where(kv => kv.Value == p.Room.MapId).Select(kv => kv.Key).ToList() ?? new List<int>();
        if (back.Count > 0 && _walk.TryGetValue(to, out var dest))
        {
            var r = dest.Rects.FirstOrDefault(q => q.Code != 0 && back.Contains(q.Code % 1000));
            if (r != null) { x = (r.X0 + r.X1) * 0.5f; z = (r.Z0 + r.Z1) * 0.5f; }
        }
        run.Moving++;
        try { MovePlayerTo(p, target, x, z, (short)map.Dir); }
        finally { run.Moving--; }
        p.Session.Send(new S2C_MissionEnter { MissionId = run.Def.Id, MapId = to, First = false });
        p.Party?.Send(p.Party.ToState());
    }

    /// <summary>RemoveFromRoom: 빈 미션 방이라도 같은 진행의 다른 방에 사람이 있으면 남김 (돌아왔을 때 처치한 몬스터가 다시 나오지 않게)</summary>
    bool MissionKeepsRoom(Room room) => MissionOf(room) is { } run && (run.Moving > 0 || run.PlayerCount > 0);

    /// <summary>RemoveFromRoom 이 빈 인스턴스를 파괴한 뒤 부름 → 진행의 남은 빈 방도 정리하고 진행 끝</summary>
    void OnMissionRoomDestroyed(Room room)
    {
        if (!_missionByRoom.Remove(room.InstanceId, out var run)) return;
        run.Rooms.Remove(room.MapId);
        foreach (var other in run.Rooms.Values.Where(r => r.Count == 0).ToList())
        {
            _instances.Remove(other.InstanceId);
            _missionByRoom.Remove(other.InstanceId);
            run.Rooms.Remove(other.MapId);
        }
        if (run.Rooms.Count == 0)
            _log.LogInformation("미션 {Mission} 진행 {Run} 끝 · 클리어 {Cleared} · {Sec:F0}초", run.Def.Id, run.Id, run.Cleared, (DateTime.UtcNow - run.StartedAt).TotalSeconds);
    }

    /// <summary>C2S_DungeonLeave 목적지: 클리어한 미션이면 원작 ok_map, 아니면 기본 마을. ok_map 이 아직 조립 안 됐으면 Error 로그 후 기본 마을</summary>
    Room MissionLeaveTarget(Player p)
    {
        var run = MissionOf(p.Room);
        if (run is not { Cleared: true }) return DefaultTown();
        if (_rooms.TryGetValue(run.Def.OkMap, out var ok)) return ok;
        _log.LogError("미션 {Mission} 귀환 맵(ok_map) {OkMap} 이 아직 조립되지 않음 — 기본 마을 {Town} 으로 보냄 (원작과 다름, 30 문서 §5)",
            run.Def.Id, run.Def.OkMap, DefaultTown().MapId);
        return DefaultTown();
    }

    // ------------------------------------------------------------------ 기록 (처치 · 사망 · 콤보)

    /// <summary>KillMonster 가 부름 — 막타 친 사람의 처치 수 (원작 결과 MONSTER KILLS 는 보스 포함: 61 = 30+15+15+1, 03 문서 §1-2)</summary>
    void MissionOnKill(Monster m, Player killer)
    {
        var run = MissionOf(m.Room);
        if (run == null || run.Cleared) return;
        var s = run.StatOf(killer.CharId);
        s.Kills++;
        if (m.Def.Boss) s.BossKills++;
    }

    /// <summary>KillPlayer 가 부름 — DEATH</summary>
    void MissionOnDeath(Player p)
    {
        var run = MissionOf(p.Room);
        if (run == null || run.Cleared) return;
        run.StatOf(p.CharId).Deaths++;
    }

    /// <summary>플레이어 타격 묶음이 나갈 때 부름 — 맞힌 타수로 콤보, 3초(MissionRules.ComboResetSeconds) 동안 못 맞히면 끊김</summary>
    void MissionOnHits(Player p, int hits, DateTime now)
    {
        if (hits <= 0) return;
        var run = MissionOf(p.Room);
        if (run == null || run.Cleared) return;
        var s = run.StatOf(p.CharId);
        if ((now - s.LastHitAt).TotalSeconds > MissionRules.ComboResetSeconds) s.Combo = 0;
        s.Combo += hits;
        s.LastHitAt = now;
        if (s.Combo > s.MaxCombo) s.MaxCombo = s.Combo;
    }

    // ------------------------------------------------------------------ 클리어 · 결과

    /// <summary>OnDungeonCleared(보스 처치)가 부름 → 진행 안 모두에게 결과 (원작 0x58a). 기록은 DB 에 저장한 뒤 보냄</summary>
    void OnMissionCleared(Room room)
    {
        var run = MissionOf(room);
        if (run == null || run.Cleared) return;
        run.Cleared = true;
        int seconds = (int)(DateTime.UtcNow - run.StartedAt).TotalSeconds;
        var players = run.Rooms.Values.SelectMany(r => r.Players).ToList();
        _log.LogInformation("미션 {Mission} {Title} 진행 {Run} 클리어 · {Sec}초 · {Count}명", run.Def.Id, run.Def.Title, run.Id, seconds, players.Count);
        foreach (var p in players)
        {
            var s = run.StatOf(p.CharId);
            int score = MissionRules.Score(s.Kills, s.BossKills, s.MaxCombo, seconds, s.Deaths);
            var checks = MissionRules.PerfectChecks(run.Def, score, seconds, s.Deaths);
            var res = new S2C_MissionResult
            {
                MissionId = run.Def.Id, Kind = MissionRules.Kind(true, checks),
                MaxCombo = (short)Math.Min(s.MaxCombo, short.MaxValue), Deaths = (short)Math.Min(s.Deaths, short.MaxValue),
                MonsterKills = (short)Math.Min(s.Kills, short.MaxValue), BossKills = (short)Math.Min(s.BossKills, short.MaxValue),
                Seconds = seconds, QuestPercent = 100, Score = score, Exp = 0,
                ScoreOk = checks.ScoreOk, TimeOk = checks.TimeOk, NoDeathOk = checks.NoDeathOk,
            };
            SaveMissionRecord(p, res);
            if (res.Kind == MissionRules.Perfect) GrantMissionPerfectTitle(p, run.Def);   // 원작 list_mission rewardTitle = PERFECT CLEAR 보상칭호 (GameWorld.Equip.cs)
        }
    }

    void SaveMissionRecord(Player p, S2C_MissionResult res)
    {
        long charId = p.CharId; int mid = res.MissionId;
        RunDb(p, "mission-clear", async (c, tx) =>
        {
            var before = await c.ExecuteScalarAsync<int?>("SELECT cleared FROM character_mission WHERE char_id = @charId AND mission_id = @mid FOR UPDATE", new { charId, mid }, tx);
            await c.ExecuteAsync(
                @"INSERT INTO character_mission (char_id, mission_id, cleared, score_ok, time_ok, nodeath_ok, best_score, best_seconds, clear_count)
                  VALUES (@charId, @mid, 1, @so, @to, @no, @score, @sec, 1)
                  ON DUPLICATE KEY UPDATE cleared = 1, score_ok = GREATEST(score_ok, VALUES(score_ok)), time_ok = GREATEST(time_ok, VALUES(time_ok)),
                    nodeath_ok = GREATEST(nodeath_ok, VALUES(nodeath_ok)), best_score = GREATEST(best_score, VALUES(best_score)),
                    best_seconds = IF(best_seconds = 0, VALUES(best_seconds), LEAST(best_seconds, VALUES(best_seconds))), clear_count = clear_count + 1",
                new { charId, mid, so = res.ScoreOk, to = res.TimeOk, no = res.NoDeathOk, score = res.Score, sec = res.Seconds }, tx);
            return (object?)(before is not 1);
        },
        (ok, first) =>
        {
            if (!ok) _log.LogError("미션 {Mission} 기록 저장 실패 · {Name} (캐릭터 {Char}) — 결과 창은 보냄", mid, p.Name, charId);
            res.FirstClear = ok && first is true;
            // 원작 s_01601 「새로운 맵이 열렸습니다.」 — 보스 처치 직후 화면 위 (05 문서 §5, 영상 02:30). 처음 깼을 때만 (추정: 새 미션이 열리는 때)
            if (res.FirstClear) p.Session.Send(new S2C_SystemNotice { Text = "새로운 맵이 열렸습니다." });
            p.Session.Send(res);
        });
    }

    // ------------------------------------------------------------------ 미션 창 · 랭킹

    void OnMissionRecords(Player p)
    {
        long charId = p.CharId;
        RunDb(p, "mission-records", async (c, tx) =>
        {
            var rows = await c.QueryAsync<(int MissionId, bool Cleared, bool ScoreOk, bool TimeOk, bool NoDeathOk, byte RewardGot, int BestScore, int BestSeconds, int ClearCount)>(
                "SELECT mission_id, cleared, score_ok, time_ok, nodeath_ok, reward_got, best_score, best_seconds, clear_count FROM character_mission WHERE char_id = @charId",
                new { charId }, tx);
            return rows.Select(r => new MissionRecordInfo
            {
                MissionId = r.MissionId, Cleared = r.Cleared, ScoreOk = r.ScoreOk, TimeOk = r.TimeOk, NoDeathOk = r.NoDeathOk,
                RewardGot = r.RewardGot, BestScore = r.BestScore, BestSeconds = r.BestSeconds, ClearCount = r.ClearCount,
            }).ToList();
        },
        (ok, list) =>
        {
            if (!ok) { _log.LogError("미션 기록 읽기 실패 · {Name}", p.Name); return; }
            p.Session.Send(new S2C_MissionRecords { Records = (List<MissionRecordInfo>)list! });
        });
    }

    void OnMissionRanking(Player p, int missionId)
    {
        if (!_data.Missions.ContainsKey(missionId)) return;
        long charId = p.CharId;
        RunDb(p, "mission-ranking", async (c, tx) =>
        {
            var rows = (await c.QueryAsync<(long CharId, string Name, int Score, int Seconds)>(
                @"SELECT m.char_id, c.name, m.best_score, m.best_seconds FROM character_mission m JOIN `character` c ON c.char_id = m.char_id
                  WHERE m.mission_id = @missionId AND m.cleared = 1 AND c.deleted_at IS NULL
                  ORDER BY m.best_score DESC, m.best_seconds ASC, m.updated_at ASC LIMIT @lim",
                new { missionId, lim = MissionRankingLimit }, tx)).ToList();
            var res = new S2C_MissionRanking { MissionId = missionId };
            for (int i = 0; i < rows.Count; i++)
            {
                res.Entries.Add(new MissionRankEntry { Rank = i + 1, Name = rows[i].Name, Score = rows[i].Score, Seconds = rows[i].Seconds });
                if (rows[i].CharId == charId) { res.MyRank = i + 1; res.MyScore = rows[i].Score; res.MySeconds = rows[i].Seconds; }
            }
            return res;
        },
        (ok, res) =>
        {
            if (!ok) { _log.LogError("미션 {Mission} 랭킹 읽기 실패", missionId); return; }
            p.Session.Send((S2C_MissionRanking)res!);
        });
    }

    // ------------------------------------------------------------------ 파티원 부활 (원작 party_rebirth.xml · 0xc89)

    void PartyReviveResult(Player p, PartyReviveCode code, long target, string message) =>
        p.Session.Send(new S2C_PartyReviveResult { Code = code, TargetId = target, Message = message });

    /// <summary>
    /// 원작 0xc89 {int 대상}: 파티원 부활 창(같은 맵의 쓰러진 파티원 최대 3명 중 하나 선택 — exe 0x6c1c20) 또는 파티 창의 쓰러진 파티원 칸(exe 0x6c3176).
    /// 「부활의 생령 (파티)」 150000002 를 가방에 가지고 있어야 함 (exe 0x6c38ce 개수 검사). 대상은 그 자리에서 일어남 (HP 비율은 원작 서버 값이라 DeathRules 50%)
    /// </summary>
    void OnPartyRevive(Player p, long targetId)
    {
        if (p.Dead) { PartyReviveResult(p, PartyReviveCode.Dead, targetId, "쓰러진 상태에서는 쓸 수 없습니다."); return; }
        var target = p.Party?.Members.FirstOrDefault(m => m.CharId == targetId && m != p);
        if (target == null || target.Room != p.Room || !target.Dead) { PartyReviveResult(p, PartyReviveCode.BadTarget, targetId, "부활시킬 파티원이 없습니다."); return; }
        var item = p.Items.Values.Where(i => i.Container == 0 && i.ItemId == PartyReviveItemId).OrderBy(i => i.Slot).FirstOrDefault();
        if (item == null) { PartyReviveResult(p, PartyReviveCode.NoItem, targetId, "부활의 생령 (파티)가 없습니다."); return; }
        if (p.InvBusy) { PartyReviveResult(p, PartyReviveCode.Busy, targetId, "잠시 후 다시 시도해 주세요."); return; }

        var charId = p.CharId; var uid = item.Uid; var left = item.Count - 1;
        p.InvBusy = true;
        RunDb(p, "party-revive", async (c, tx) =>
        {
            if (left <= 0) await c.ExecuteAsync("DELETE FROM character_item WHERE item_uid = @uid AND char_id = @charId", new { uid, charId }, tx);
            else await c.ExecuteAsync("UPDATE character_item SET count = @left WHERE item_uid = @uid AND char_id = @charId", new { left, uid, charId }, tx);
            await InsertLog(c, tx, charId, uid, PartyReviveItemId, -1, 2, targetId);   // reason 2 = 사용 (ref = 살린 파티원)
            return null;
        },
        (ok, _) =>
        {
            p.InvBusy = false;
            if (!ok) { PartyReviveResult(p, PartyReviveCode.DbError, targetId, "부활의 생령 (파티)를 쓰지 못했습니다."); return; }
            var delta = new S2C_InventoryDelta { Reason = InventoryReason.Use };
            if (left <= 0) { p.Items.Remove(uid); delta.Removed.Add(uid); }
            else { item.Count = left; delta.Changed.Add(item.ToInfo()); }
            p.Session.Send(delta);
            PartyReviveResult(p, PartyReviveCode.Ok, targetId, $"{target.Name}님을 부활시켰습니다.");
            if (!target.Dead || target.Room != p.Room || !_players.ContainsKey(target.CharId)) return;   // 그사이 일어났거나 나감 (아이템은 이미 씀)
            StandUp(target);
            target.Room.Broadcast(new S2C_Respawn { EntityId = target.CharId, X = target.X, Z = target.Z, Hp = target.Hp, MaxHp = target.MaxHp });
            SendSelfStats(target);
            SaveCharacter(target);
            target.Party?.Send(target.Party.ToState());
        });
    }

    // ------------------------------------------------------------------ 테스트용

    /// <summary>테스트용: 플레이어가 있는 미션 진행 번호 (없으면 0)</summary>
    internal int DebugMissionOf(long charId) => _players.TryGetValue(charId, out var p) && MissionOf(p.Room) is { } r ? r.Def.Id : 0;

    /// <summary>테스트용: 퀘스트 완료 비트만 켬 (메모리, 저장 안 함)</summary>
    internal void DebugSetQuestDone(long charId, int quest)
    {
        var b = _players[charId].Quests;
        b.Done = QuestRules.SetDone(b.Done, quest);
        b.Loaded = true;
    }

    /// <summary>테스트용: DB 에 이미 넣은 가방 칸을 메모리에도</summary>
    internal void DebugAddBagItem(long charId, long uid, int itemId, short slot, int count) =>
        _players[charId].Items[uid] = new InvItem { Uid = uid, ItemId = itemId, Container = 0, Slot = slot, Count = count };

    /// <summary>테스트용: 플레이어를 쓰러뜨림</summary>
    internal void DebugKillPlayer(long charId) => KillPlayer(_players[charId], 0);
}
