using Dapper;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// 미션 진행 (공통-5, 2026-11-28 MISSION). 근거 01.Rebuild/03.원작_동작_분석/30-미션_진행.md · 23-원작_UI_창.md §4 · 05-던전_입장_흐름.md.
/// 미션 하나 = 파티(또는 솔로) 한 번의 진행(MissionRun). 미션 안 방(맵)마다 인스턴스 룸 하나 — 출구로 다음 방에 가면 같은 진행 안의 그 방 룸으로.
/// 입장 경로: 미션 창 [시작] C2S_MissionStart(원작 0x7677). 예전 던전 바로가기 C2S_DungeonEnterReq 는 QA 12(2026-11-29)로 기본 거절 — 시험 서버(GameServer:DevDungeonShortcut)만 받고, 미션 맵이면 그 미션 진행이 됨.
/// 클리어 = 원작 규칙 "클리어 퀘스트(ok_quest) 완료" (22 문서 §8 — GameWorld.Quest.cs CompleteQuest 가 OnMissionCleared 를 부름, QUEST 2026-11-28).
/// 진행 안에 ok_quest 진행자가 없으면(퀘스트 없이 들어온 던전 바로가기 · 다시 돌기) 보스 처치로 클리어 (GameWorld.cs OnDungeonCleared → MissionWaitsOkQuest, 추정) —
/// 단 ok_quest 목표에 보스가 없는 미션(1 · 5 · 11 · 17 · 18 · 1003)은 보스 처치로 클리어하지 않음(이슈 #32, GameWorld.MissionBoss.cs · Shared MissionClearRules).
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
        /// <summary>파티 전원 사망으로 실패 결과를 보냄 (사용자 결정 M6) — 그 뒤 기록 · 클리어 없음</summary>
        public bool Failed;
        public bool Over => Cleared || Failed;
        /// <summary>방 사이를 옮기는 중 (MovePlayerTo 가 빼고 넣는 사이에 진행이 비었다고 보지 않게)</summary>
        public int Moving;
        /// <summary>접속이 끊겨 유예 중인 사람 (charId → 끊긴 방 · 자리, GameWorld.MissionRejoin.cs)</summary>
        public readonly Dictionary<long, MissionHold> Holds = new();
        /// <summary>유예만 남고 사람이 없어 멈춘 진행의 마지막 틱 시각 (시각 미루기용, 멈추지 않았으면 null)</summary>
        public DateTime? FrozenLast;
        /// <summary>미션 상세창 [BOSS] 로 보스 방부터 시작한 다시 돌기 — 점수 · 퍼펙트 · High Score · 랭킹 기록 안 함 (GameWorld.MissionBossEntry.cs, 12-03)</summary>
        public bool BossRush;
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
    void OnMissionStart(Player p, int missionId, bool boss = false)
    {
        if (!_data.Missions.TryGetValue(missionId, out var m)) { DungeonResult(p, DungeonResultCode.NoMission, "없는 미션입니다."); return; }
        // 콘텐츠 단계 (운영값 content.phase, 기본 1 — QUEST): 2차(중국판 전용) 미션은 단계 2 부터
        if (m.Phase > Settings.ContentPhase) { DungeonResult(p, DungeonResultCode.NotOpen, "아직 갈 수 없는 곳입니다."); return; }
        // 입장 조건 = 원작 limit 퀘스트 완료 (22 문서 §8 — limit 은 늘 시작 퀘스트 − 1, 이름으로 추정). 파티면 들어갈 사람 모두 (추정 — 원작 검사 위치 못 찾음).
        // 퀘스트 완료 기록 = M1 QuestBook.IsDone (GameWorld.Quest.cs). 시험용 던전 바로가기(C2S_DungeonEnterReq)는 기본 거절(QA 12), 시험 서버에서만 조건 없이.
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
        // 레벨 조건 (2026-11-30 — MissionRules.Open, 파티면 들어갈 사람 모두)
        var low = (p.Party?.Members.ToList() ?? new List<Player> { p }).FirstOrDefault(x => x.Level < m.Level);
        if (low != null)
        {
            DungeonResult(p, DungeonResultCode.QuestNotDone, low == p ? $"레벨 {m.Level} 이상만 시작할 수 있는 미션입니다." : $"{low.Name}님의 레벨이 낮아 시작할 수 없는 미션입니다. (레벨 {m.Level} 이상)");
            return;
        }
        if (boss) { MissionBossStart(p, m); return; }   // 미션 상세창 [BOSS] — 클리어 · 보스 방 검증 뒤 보스 방부터 (GameWorld.MissionBossEntry.cs)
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
    void OnMissionInstanceCreated(Room room, List<Player> members, bool bossRush = false)
    {
        var m = _data.MissionOfMap(room.MapId);
        if (m == null)
        {
            _log.LogError("던전 맵 {Map} 이 미션 표(mission_maps.csv)에 없음 — 미션 결과·귀환 없이 진행", room.MapId);
            return;
        }
        var run = new MissionRun { Id = ++_nextMissionRunId, Def = m, PartySize = members.Count, BossRush = bossRush };
        run.Rooms[room.MapId] = room;
        _missionByRoom[room.InstanceId] = run;
        foreach (var p in members) run.StatOf(p.CharId);
        if (bossRush)
            _log.LogInformation("미션 {Mission} {Title} 진행 {Run} [BOSS] 보스 방 {Map} 부터 시작 · {Count}명 — 점수 · 퍼펙트 · 랭킹 기록 안 함", m.Id, m.Title, run.Id, room.MapId, members.Count);
        else if (room.MapId != m.StartMap)
            _log.LogInformation("미션 {Mission} {Title} 진행 {Run}: 원작 시작 맵 {Start} 이 조립 안 돼 {Map} 부터 시작 (원작과 다름)", m.Id, m.Title, run.Id, m.StartMap, room.MapId);
        else
            _log.LogInformation("미션 {Mission} {Title} 진행 {Run} 시작 · {Count}명", m.Id, m.Title, run.Id, members.Count);
        foreach (var p in members)
        {
            p.Session.Send(new S2C_MissionEnter { MissionId = m.Id, MapId = room.MapId, First = true });
            MissionGateSync(p);   // #50 · #51 이 방 원작 닫힌 문 (GameWorld.MissionGate.cs)
            SendMissionOverLevelNotice(p, m);   // #16 권장 레벨 초과 안내 (GameWorld.DamageBalance.cs — 보정 없음 미션 · cap 이하는 안 보냄)
        }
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
        // 목적지 = mission_maps exits: 원작 route, 없으면 규칙 출구(본편 = 미션×10000 + 원래 맵 접두 규칙 · 미궁 = seq 다음 방 — gen_missions.py rule_exits, C2 2026-11-29).
        // 같은 미션의 맵인지는 미션 맵 표로 (4자리 보스 맵 1007 등 포함)
        if (here == null || !here.Exits.TryGetValue(code % 1000, out to) || run.Def.MapOf(to) == null || !_data.MissionMapAssembled(to))
        {
            _log.LogInformation("미션 {Mission} 맵 {Map} 출구 {Code}: 목적지 없음 또는 미조립 ({To})", run.Def.Id, p.Room.MapId, code, to);
            Notice("아직 갈 수 없는 곳입니다.");
            return;
        }
        if (MissionGateClosed(p, run, p.Room.MapId, to)) { Notice("아직 갈 수 없는 곳입니다."); return; }   // #50 · #51 원작 닫힌 문 (GameWorld.MissionGate.cs)
        MoveInMission(p, run, to);
    }

    /// <summary>
    /// 같은 진행의 다른 방으로 옮김 (출구 · 퀘스트 흐름 이동 GameWorld.MissionFlow 공용). 그 방 룸이 없으면 만들고 몬스터 배치.
    /// 도착 자리: 그 방에서 지금 방으로 돌아오는 출구 가운데, 없으면 maps.csv 입장 위치
    /// </summary>
    void MoveInMission(Player p, MissionRun run, int to)
    {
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
        MissionGateSync(p);   // #50 · #51 도착 방 닫힌 문
        p.Party?.Send(p.Party.ToState());
        MissionClearDeferCheck(p);   // 이슈 #33: 조사 지점 방을 떠났으면 미루던 결과 · 자동 퇴장 진행 (GameWorld.MissionClearDefer.cs)
    }

    /// <summary>RemoveFromRoom: 빈 미션 방이라도 같은 진행의 다른 방에 사람이 있거나 끊긴 사람이 유예 중이면 남김 (돌아왔을 때 처치한 몬스터가 다시 나오지 않게)</summary>
    bool MissionKeepsRoom(Room room) => MissionOf(room) is { } run && (run.Moving > 0 || run.PlayerCount > 0 || run.Holds.Count > 0);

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
        {
            DropMissionHolds(run);   // 남은 유예 지움 (GameWorld.MissionRejoin.cs)
            _missionBossKills.Remove(run.Id);   // 다중 보스 판정 기록 (GameWorld.MissionBoss.cs, C4)
            _missionReplay.Remove(run.Id);   // 다시 돌기 상태 (GameWorld.MissionReplay.cs, 이슈 #2)
            MissionGateDrop(run);   // #50 · #51 열린 문 기록 (GameWorld.MissionGate.cs)
            MissionClearDeferDrop(run);   // 이슈 #33 남은 미룸 (정상이면 나갈 때 이미 비어 있음)
            _log.LogInformation("미션 {Mission} 진행 {Run} 끝 · 클리어 {Cleared} · {Sec:F0}초", run.Def.Id, run.Id, run.Cleared, (DateTime.UtcNow - run.StartedAt).TotalSeconds);
        }
    }

    /// <summary>
    /// C2S_DungeonLeave 목적지: 클리어한 미션이면 원작이 클리어 장면 전에 불러오는 맵(MissionRules.ClearStageMap — 미션 1 → 120 · 28 → 235)이 게임 맵으로 있으면 그 맵,
    /// 아니면 원작 ok_map, 클리어 전이면 기본 마을. ok_map 이 아직 조립 안 됐으면 Error 로그 후 기본 마을
    /// </summary>
    Room MissionLeaveTarget(Player p)
    {
        var run = MissionOf(p.Room);
        if (run is not { Cleared: true }) return DefaultTown();
        int stage = MissionRules.ClearStageMap(run.Def.Id);
        if (stage != 0)
        {
            if (_rooms.TryGetValue(stage, out var st)) return st;
            _log.LogWarning("미션 {Mission} 클리어 뒤 원작이 불러오는 맵 {Stage} 이 리메이크 게임 맵에 없음 — 귀환 맵(ok_map) {OkMap} 으로 (원작과 다름, 30 문서 §5)",
                run.Def.Id, stage, run.Def.OkMap);
        }
        if (_rooms.TryGetValue(run.Def.OkMap, out var ok)) return ok;
        _log.LogError("미션 {Mission} 귀환 맵(ok_map) {OkMap} 이 아직 조립되지 않음 — 기본 마을 {Town} 으로 보냄 (원작과 다름, 30 문서 §5)",
            run.Def.Id, run.Def.OkMap, DefaultTown().MapId);
        return DefaultTown();
    }

    // ------------------------------------------------------------------ 기록 (처치 · 사망 · 콤보)

    /// <summary>KillMonster 가 부름 — 막타 친 사람에게 셈. 결과 창 MONSTER KILLS · BOSS KILLS 는 진행 안 모두의 합(사용자 결정 M3 — MissionTotals).
    /// 원작 결과 MONSTER KILLS 는 보스 포함: 61 = 30+15+15+1 (03 문서 §1-2)</summary>
    void MissionOnKill(Monster m, Player killer)
    {
        var run = MissionOf(m.Room);
        if (run == null || run.Over) return;
        var s = run.StatOf(killer.CharId);
        s.Kills++;
        if (m.Def.Boss) s.BossKills++;
        MissionReplayOnKill(run, m);   // 이슈 #2: 클리어한 미션 다시 돌기 처치 계기 (GameWorld.MissionReplay.cs)
        MissionReplayClearCheck(run, m.Room);   // 이슈 #32: 클리어 퀘스트 목표에 보스가 없는 미션의 다시 돌기 클리어 (GameWorld.MissionBoss.cs)
    }

    /// <summary>파티 합 처치 수 (사용자 결정 M3 2026-11-28: 처치 수 = 파티 합)</summary>
    static (int Kills, int BossKills) MissionTotals(MissionRun run) =>
        (run.Stats.Values.Sum(s => s.Kills), run.Stats.Values.Sum(s => s.BossKills));

    /// <summary>KillPlayer 가 부름 — DEATH. 진행 안 사람이 모두 쓰러졌으면 실패 결과 (사용자 결정 M6)</summary>
    void MissionOnDeath(Player p)
    {
        var run = MissionOf(p.Room);
        if (run == null || run.Over) return;
        run.StatOf(p.CharId).Deaths++;
        CheckMissionAllDead(run);
    }

    /// <summary>진행 안에 남은 사람이 모두 쓰러져 있으면 실패 (M6). 사망 때 · 누가 나간 뒤 부름</summary>
    void CheckMissionAllDead(MissionRun run)
    {
        if (run.Over) return;
        var all = run.Rooms.Values.SelectMany(r => r.Players).ToList();
        if (all.Count == 0 || !all.All(x => x.Dead)) return;
        run.Failed = true;
        _log.LogInformation("미션 {Mission} {Title} 진행 {Run} 실패 — 파티 전원 사망 ({Count}명)", run.Def.Id, run.Def.Title, run.Id, all.Count);
        var town = DefaultTown();
        foreach (var x in all)
        {
            SendMissionFail(x, run);
            SaveCharacterAt(x, town, "실패");   // 실패 뒤 끊기면 후송 마을에서 (원작 실패 = 후송, GameWorld.MissionRejoin.cs)
        }
    }

    /// <summary>
    /// 실패 결과 (원작 missionscene_fail · 결과 종류 0 — 보내는 때는 원작 근거 없음 → 사용자 결정 M6: 파티 전원 사망 또는 포기).
    /// 기록(character_mission)은 바꾸지 않음. 퀘스트 진행 % · 점수 = 0
    /// </summary>
    void SendMissionFail(Player p, MissionRun run)
    {
        var s = run.StatOf(p.CharId);
        var (kills, boss) = MissionTotals(run);
        p.Session.Send(new S2C_MissionResult
        {
            MissionId = run.Def.Id, Kind = MissionRules.Fail,
            MaxCombo = (short)Math.Min(s.MaxCombo, short.MaxValue), Deaths = (short)Math.Min(s.Deaths, short.MaxValue),
            MonsterKills = (short)Math.Min(kills, short.MaxValue), BossKills = (short)Math.Min(boss, short.MaxValue),
            Seconds = (int)(DateTime.UtcNow - run.StartedAt).TotalSeconds,
        });
    }

    /// <summary>RemoveFromRoom 이 미션 방에서 사람을 뺄 때 (방 이동 중 제외): 클리어 · 실패 전에 진행을 떠나면(나가기 · 후송 · 접속 끊김) = 포기 → 그 사람에게 실패 결과 (M6)</summary>
    void MissionOnLeave(Player p, Room room)
    {
        if (MissionOf(room) is { Moving: 0 } left) MissionClearDeferOnLeave(p, left);   // 이슈 #33: 조사로 결과를 미루던 사람이 나감 · 끊김 → 기록만 저장 (GameWorld.MissionClearDefer.cs)
        if (MissionOf(room) is not { } run || run.Over || run.Moving > 0) return;
        if (run.Holds.ContainsKey(p.CharId))   // 접속 끊김 유예 중 = 아직 포기 아님 (GameWorld.MissionRejoin.cs)
        {
            CheckMissionAllDead(run);   // 남은 사람이 모두 쓰러져 있으면 그들은 실패
            return;
        }
        _log.LogInformation("미션 {Mission} 진행 {Run}: {Name} 포기 (클리어 전에 나감)", run.Def.Id, run.Id, p.Name);
        SendMissionFail(p, run);
        CheckMissionAllDead(run);   // 남은 사람이 모두 쓰러져 있으면 그들도 실패
    }

    /// <summary>플레이어 타격 묶음이 나갈 때 부름 — 맞힌 타수로 콤보, 3초(MissionRules.ComboResetSeconds) 동안 못 맞히면 끊김</summary>
    void MissionOnHits(Player p, int hits, DateTime now)
    {
        if (hits <= 0) return;
        var run = MissionOf(p.Room);
        if (run == null || run.Over) return;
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
        if (run == null || run.Over) return;
        run.Cleared = true;
        int seconds = (int)(DateTime.UtcNow - run.StartedAt).TotalSeconds;
        var players = run.Rooms.Values.SelectMany(r => r.Players).ToList();
        var (kills, boss) = MissionTotals(run);
        _log.LogInformation("미션 {Mission} {Title} 진행 {Run} 클리어 · {Sec}초 · {Count}명", run.Def.Id, run.Def.Title, run.Id, seconds, players.Count);
        // 사용자 결정 2026-11-30: 클리어 확정 ~ 미션 밖 맵 도착(C2S_MapReady)까지 몬스터 상호작용 · 이동 · 공격 · 스킬 잠금 (Player.MissionLeaving)
        // 이슈 #33 (12-02): 지금 방에 끝나지 않은 조사 목표가 있는 사람은 조사를 끝낼 때까지 잠금 · 결과 · 자동 퇴장을 미룸 (GameWorld.MissionClearDefer.cs)
        // 이슈 #39 (12-02): 이 방에서만 잡을 수 있는 처치 · 드롭 · 맵 처치 목표가 남은 사람도 미룸 (상한 180초)
        var deferred = new Dictionary<long, int>();
        foreach (var p in players)
        {
            int inv = MissionClearDeferQuest(p);
            if (inv != 0) deferred[p.CharId] = inv;
            else p.MissionLeaving = true;
            SaveCharacterAt(p, MissionLeaveTarget(p), "클리어");   // 나가기 전에 끊겨도 다시 접속하면 나갈 맵에서 (GameWorld.MissionRejoin.cs)
        }
        ScheduleMissionAutoLeave(run, players.Where(p => !deferred.ContainsKey(p.CharId)).ToList());
        foreach (var p in players)
        {
            var s = run.StatOf(p.CharId);
            // 점수 = 사용자 결정 M1 (처치율 · 보스율은 파티 합, 콤보 · 사망은 개인 — data/tuning.csv mission.*)
            int score = MissionRules.Score(run.Def, _data.Tuning.Mission, kills, boss, s.MaxCombo, seconds, s.Deaths);
            var checks = MissionRules.PerfectChecks(run.Def, score, seconds, s.Deaths);
            if (run.BossRush) { score = 0; checks = default; }   // [BOSS] = 정상 진행 아님 → 점수 · 퍼펙트 없음 (기록도 안 함 — res.NoRecord, 12-03)
            byte kind = MissionRules.Kind(true, checks);
            // 결과 EXP = 사용자 결정 M2 (권장 레벨 필요 경험치 × 30% · 60%) — 사용자 결정 2026-11-30 피드백 19: 캐릭터마다 그 미션 첫 클리어만, 반복 클리어 0.
            // 첫 클리어인지는 character_mission.cleared (SaveMissionRecord 의 DB 트랜잭션) 로 판정 → 지급 · 결과 창 EXP 칸은 거기서
            long exp = MissionRules.Exp(_data, run.Def, kind);
            var res = new S2C_MissionResult
            {
                MissionId = run.Def.Id, Kind = kind,
                MaxCombo = (short)Math.Min(s.MaxCombo, short.MaxValue), Deaths = (short)Math.Min(s.Deaths, short.MaxValue),
                MonsterKills = (short)Math.Min(kills, short.MaxValue), BossKills = (short)Math.Min(boss, short.MaxValue),   // 파티 합 (M3)
                Seconds = seconds, QuestPercent = 100, Score = score, Exp = 0,
                ScoreOk = checks.ScoreOk, TimeOk = checks.TimeOk, NoDeathOk = checks.NoDeathOk,
                NoRecord = run.BossRush,
            };
            if (deferred.TryGetValue(p.CharId, out var inv)) { MissionClearDeferStart(p, run, res, exp, inv); continue; }
            SaveMissionRecord(p, res, exp);
            if (res.Kind == MissionRules.Perfect) GrantMissionPerfectTitle(p, run.Def);   // 원작 list_mission rewardTitle = PERFECT CLEAR 보상칭호 (GameWorld.Equip.cs)
        }
    }

    /// <summary>
    /// 클리어 뒤 자동 나가기의 서버 보증 (사용자 결정 2026-11-30): 클라는 결과 창 → 랭킹2 가 닫히면(자동으로도 닫힘) 나가기를 보냄(TownController.Mission.ReturnToStageMap).
    /// 그래도 이 시간 안에 안 나갔으면(보스 처치 장면 · 결과 연출이 멈춤, 클라 문제 등) 서버가 직접 나가기 목적지로 옮김.
    /// **원작 숫자 없음** — 가장 긴 장면 흐름도 안 끊는 MissionRules.AutoLeaveFallbackSeconds (120초)
    /// </summary>
    static readonly TimeSpan MissionAutoLeaveFallback = TimeSpan.FromSeconds(MissionRules.AutoLeaveFallbackSeconds);

    void ScheduleMissionAutoLeave(MissionRun run, List<Player> players)
    {
        Schedule(MissionAutoLeaveFallback, () =>
        {
            foreach (var p in players)
            {
                if (!_players.TryGetValue(p.CharId, out var cur) || cur != p || !p.MissionLeaving || MissionOf(p.Room) != run) continue;
                _log.LogWarning("미션 {Mission} 진행 {Run}: {Name} 이 클리어 {Sec}초 뒤에도 미션 방 {Map} 에 있음 → 서버가 자동 나가기", run.Def.Id, run.Id, p.Name, MissionAutoLeaveFallback.TotalSeconds, p.Room.MapId);
                OnDungeonLeave(p);
            }
        });
    }

    /// <summary>기록 저장 → 첫 클리어(저장 전 cleared ≠ 1)면 결과 EXP firstExp 지급(MissionRules.ExpFor) · 결과 창 EXP 칸, 반복 클리어는 0. DB 실패면 첫 클리어를 모르니 지급 안 함(Error 로그)</summary>
    /// <param name="sendResult">false = 결과 창(S2C_MissionResult)은 안 보냄 — 이슈 #33 조사를 미루던 사람이 조사 전에 나감 · 끊김(미션 밖에서 결과가 오면 클라가 입력을 잠금).
    /// 그때 이미 접속을 끊었으면 결과 EXP 를 바로 저장</param>
    void SaveMissionRecord(Player p, S2C_MissionResult res, long firstExp, bool sendResult = true)
    {
        if (res.NoRecord) { MissionBossRushResult(p, res, sendResult); return; }   // [BOSS] 진행: 기록 저장 없이 결과만 (GameWorld.MissionBossEntry.cs, 12-03)
        long charId = p.CharId; int mid = res.MissionId;
        byte earned = res.Kind == MissionRules.Perfect ? RewardEarnedBit : (byte)0;
        RunDb(p, "mission-clear", async (c, tx) =>
        {
            var before = await c.ExecuteScalarAsync<int?>("SELECT cleared FROM character_mission WHERE char_id = @charId AND mission_id = @mid FOR UPDATE", new { charId, mid }, tx);
            await c.ExecuteAsync(
                @"INSERT INTO character_mission (char_id, mission_id, cleared, score_ok, time_ok, nodeath_ok, reward_got, best_score, best_seconds, clear_count)
                  VALUES (@charId, @mid, 1, @so, @to, @no, @earned, @score, @sec, 1)
                  ON DUPLICATE KEY UPDATE cleared = 1, score_ok = GREATEST(score_ok, VALUES(score_ok)), time_ok = GREATEST(time_ok, VALUES(time_ok)),
                    nodeath_ok = GREATEST(nodeath_ok, VALUES(nodeath_ok)), reward_got = reward_got | VALUES(reward_got), best_score = GREATEST(best_score, VALUES(best_score)),
                    best_seconds = IF(best_seconds = 0, VALUES(best_seconds), LEAST(best_seconds, VALUES(best_seconds))), clear_count = clear_count + 1",
                new { charId, mid, so = res.ScoreOk, to = res.TimeOk, no = res.NoDeathOk, earned, score = res.Score, sec = res.Seconds }, tx);
            var got = await c.ExecuteScalarAsync<int>("SELECT reward_got FROM character_mission WHERE char_id = @charId AND mission_id = @mid", new { charId, mid }, tx);
            return (object?)(before is not 1, (byte)got);
        },
        (ok, r) =>
        {
            if (!ok) _log.LogError("미션 {Mission} 기록 저장 실패 · {Name} (캐릭터 {Char}) — 결과 창은 보냄, 첫 클리어를 알 수 없어 결과 EXP {Exp} 지급 안 함", mid, p.Name, charId, firstExp);
            var (first, got) = ok ? ((bool, byte))r! : (false, (byte)0);
            res.FirstClear = first;
            res.Exp = ScaleExp(MissionRules.ExpFor(firstExp, first), Settings.MissionExpMult);   // 운영값 mission.exp.mult (12-05)
            if (res.Exp > 0) AddExp(p, res.Exp);   // 파티원 각자 (레벨업 · S2C_ExpGain 은 AddExp)
            else if (ok && firstExp > 0) _log.LogInformation("미션 {Mission} 반복 클리어 · {Name} (캐릭터 {Char}) — 결과 EXP 0 (첫 클리어만, 사용자 결정 11-30)", mid, p.Name, charId);
            // 원작 s_01601 「새로운 맵이 열렸습니다.」 — 보스 처치 직후 화면 위 (05 문서 §5, 영상 02:30). 처음 깼을 때만 (추정: 새 미션이 열리는 때)
            if (res.FirstClear) p.Session.Send(new S2C_SystemNotice { Text = "새로운 맵이 열렸습니다." });
            if (sendResult) p.Session.Send(res);
            else
            {
                _log.LogInformation("미션 {Mission} 클리어 기록만 저장 · {Name} (캐릭터 {Char}) — 조사를 끝내기 전에 미션을 나가 결과 창은 안 보냄 (이슈 #33) · 결과 EXP {Exp}", mid, p.Name, charId, res.Exp);
                if (res.Exp > 0 && !_players.ContainsKey(charId)) SaveCharacter(p);   // 이미 접속을 끊었으면 받은 EXP 를 바로 저장
            }
            if (ok && earned != 0 && _data.Missions.TryGetValue(mid, out var m)) GrantMissionRewards(p, m, got, 0);   // PERFECT CLEAR 보상 아이템 (M5)
        });
    }

    // ------------------------------------------------------------------ PERFECT CLEAR 보상 (사용자 결정 M5: 원작 표 보상 실제 지급)

    /// <summary>character_mission.reward_got: 비트 0~2 = 보상 칸 1~3 받음(원작 REDCHECK1~3), 0x40 = 퍼펙트 달성(보상 받을 자격 — 열이 signed TINYINT 라 0x80 은 못 씀) — 가방이 가득해 못 받은 칸은 나중에 다시</summary>
    const byte RewardEarnedBit = 0x40;
    /// <summary>item_log reason 80 = 미션 퍼펙트 보상 (ref = 미션 번호)</summary>
    const int MissionRewardLogReason = 80;

    /// <summary>
    /// 원작 list_mission rewardItem_1~3 "번호 등급 종류 값 …"(= list_item fixattr 와 같은 꼴: 등급 · 노란 옵션 종류/값 쌍, 28 문서 §2 — 예 200000009 3 7 360 = 소마의 인 Lv 9 · 등급 3 · 옵션 7 +360)
    /// × rewardCnt 를 가방에 넣음. 칭호(rewardtitle)는 GrantMissionPerfectTitle (GameWorld.Equip.cs). 원작 표에 원 · 경험치 칸은 없음.
    /// 받은 칸은 reward_got 비트로 한 번만. 가방이 가득하면 원작 문구 「인벤토리 공간이 부족합니다.」 + 그대로 남겨 두고, 미션 창 기록을 읽을 때(원작 0x597 자리) 다시 시도
    /// </summary>
    void GrantMissionRewards(Player p, MissionDef m, byte got, int attempt)
    {
        if ((got & RewardEarnedBit) == 0 || !_players.ContainsKey(p.CharId)) return;
        var slots = new List<(int Slot, ItemDef Def, int Count, int Grade, int[] Opts)>();
        for (int i = 0; i < 3; i++)
        {
            int itemId = m.RewardItemId(i);
            if (itemId <= 0 || (got & (1 << i)) != 0) continue;
            if (!_data.Items.TryGetValue(itemId, out var def))
            {
                _log.LogError("미션 {Mission} 퍼펙트 보상 칸 {Slot} 아이템 {Item} 이 items.csv 에 없음 — 그 칸은 지급 못 함 (아이템 변환기 확인)", m.Id, i + 1, itemId);
                continue;
            }
            var nums = m.Rewards[i].Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(x => int.TryParse(x, out var v) ? v : 0).ToArray();
            int grade = nums.Length > 0 ? nums[0] : 0;
            var opts = new int[6];
            for (int k = 0; k < 3 && 2 + k * 2 < nums.Length; k++) { opts[k * 2] = nums[1 + k * 2]; opts[k * 2 + 1] = nums[2 + k * 2]; }   // [등급, 종류1, 값1, 종류2, 값2, 종류3, 값3]
            if (nums.Length > 7) _log.LogWarning("미션 {Mission} 보상 칸 {Slot} 옵션이 3줄보다 많음 ({Raw}) — 앞 3줄만", m.Id, i + 1, m.Rewards[i]);
            slots.Add((i, def, m.RewardCount(i), grade, opts));
        }
        if (slots.Count == 0) return;
        if (p.InvBusy)
        {
            if (attempt >= 50) { _log.LogError("미션 {Mission} 퍼펙트 보상: {Name} 가방 작업이 10초 넘게 안 끝나 이번엔 못 줌 — 미션 창을 열면 다시 시도", m.Id, p.Name); return; }
            Schedule(TimeSpan.FromMilliseconds(200), () => GrantMissionRewards(p, m, got, attempt + 1));
            return;
        }

        // 가방 계획 (퀘스트 보상과 같은 방식 — 새 칸 = 음수 임시 번호). 하나라도 안 들어가면 전부 보류
        var bag = BagSlots(p);
        long tempUid = -1;
        var ops = new List<(BagPlanner.Op Op, int Slot)>();
        foreach (var s in slots)
        {
            var plan = BagPlanner.PlanAdd(bag, s.Def, s.Count);
            if (plan == null)
            {
                _log.LogWarning("미션 {Mission} 퍼펙트 보상: {Name} 가방이 가득 차 보류 (미션 창을 열면 다시)", m.Id, p.Name);
                p.Session.Send(new S2C_SystemNotice { Text = "인벤토리 공간이 부족합니다." });   // 원작 문자열 (s_01601 바로 앞 줄)
                return;
            }
            foreach (var op in plan)
            {
                if (op.ItemUid == 0)
                {
                    op.ItemUid = tempUid--;
                    bag.Add(new BagPlanner.Slot { ItemUid = op.ItemUid, ItemId = op.ItemId, SlotIndex = op.SlotIndex, Count = op.NewCount });
                }
                else bag.First(x => x.ItemUid == op.ItemUid).Count = op.NewCount;
                ops.Add((op, s.Slot));
            }
        }
        byte bits = 0;
        foreach (var s in slots) bits |= (byte)(1 << s.Slot);
        long charId = p.CharId; int mid = m.Id;
        p.InvBusy = true;
        RunDb(p, "미션 퍼펙트 보상", async (c, tx) =>
        {
            var now = await c.ExecuteScalarAsync<int>("SELECT reward_got FROM character_mission WHERE char_id = @charId AND mission_id = @mid FOR UPDATE", new { charId, mid }, tx);
            if ((now & bits) != 0) return (object?)null;   // 그사이 다른 경로로 받음
            var realUid = new Dictionary<long, long>();
            var changed = new Dictionary<long, ItemSlotInfo>();
            var optioned = new List<long>();
            foreach (var (op, slot) in ops)
            {
                long uid = op.ItemUid;
                var s = slots.First(x => x.Slot == slot);
                if (uid < 0 && !realUid.ContainsKey(uid))
                {
                    realUid[uid] = await c.ExecuteScalarAsync<long>(
                        "INSERT INTO character_item (char_id, item_id, container, slot, count) VALUES (@charId, @itemId, 0, @slot, @count); SELECT LAST_INSERT_ID();",
                        new { charId, itemId = op.ItemId, slot = op.SlotIndex, count = op.NewCount }, tx);
                    uid = realUid[uid];
                    if (s.Grade > 0)
                    {
                        // 원작 등급 · 노란 옵션 (character_item_option — 013 마이그레이션, NPC 기능 강화와 같은 표)
                        await c.ExecuteAsync(
                            "INSERT INTO character_item_option (item_uid, char_id, grade, opt1_type, opt1_value, opt2_type, opt2_value, opt3_type, opt3_value) " +
                            "VALUES (@uid, @charId, @g, @t1, @v1, @t2, @v2, @t3, @v3)",
                            new { uid, charId, g = s.Grade, t1 = s.Opts[0], v1 = s.Opts[1], t2 = s.Opts[2], v2 = s.Opts[3], t3 = s.Opts[4], v3 = s.Opts[5] }, tx);
                        optioned.Add(uid);
                    }
                }
                else
                {
                    if (uid < 0) uid = realUid[uid];
                    await c.ExecuteAsync("UPDATE character_item SET count = @count WHERE item_uid = @uid AND char_id = @charId", new { count = op.NewCount, uid, charId }, tx);
                }
                await InsertLog(c, tx, charId, uid, op.ItemId, op.Added, MissionRewardLogReason, mid);
                changed[uid] = new ItemSlotInfo { ItemUid = uid, ItemId = op.ItemId, Container = 0, Slot = (short)op.SlotIndex, Count = op.NewCount };
            }
            await c.ExecuteAsync("UPDATE character_mission SET reward_got = reward_got | @bits WHERE char_id = @charId AND mission_id = @mid", new { bits, charId, mid }, tx);
            return (object?)(changed.Values.ToList(), optioned);
        },
        (ok, res) =>
        {
            p.InvBusy = false;
            if (!ok) { _log.LogError("미션 {Mission} 퍼펙트 보상 DB 실패: {Name} (캐릭터 {Char}) — 미션 창을 열면 다시 시도", mid, p.Name, charId); return; }
            if (res == null) return;
            var (changed, optioned) = ((List<ItemSlotInfo>, List<long>))res;
            foreach (var it in changed) p.Items[it.ItemUid] = InvItem.From(it);
            p.Session.Send(new S2C_InventoryDelta { Reason = InventoryReason.Mission, Changed = changed });
            if (optioned.Count > 0) OnItemOptionsChanged(p, optioned.ToArray());   // 노란 옵션 캐시 (GameWorld.Equip.cs)
            _log.LogInformation("미션 {Mission} 퍼펙트 보상 지급: {Name} (캐릭터 {Char}) · {Items}", mid, p.Name, charId,
                string.Join(", ", slots.Select(s => $"{s.Def.Id}×{s.Count}{(s.Grade > 0 ? $"(등급 {s.Grade})" : "")}")));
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
            var recs = (List<MissionRecordInfo>)list!;
            p.Session.Send(new S2C_MissionRecords { Records = recs });
            // 가방이 가득해 못 받은 PERFECT CLEAR 보상 다시 시도 (M5)
            foreach (var r in recs)
                if ((r.RewardGot & RewardEarnedBit) != 0 && _data.Missions.TryGetValue(r.MissionId, out var m)) GrantMissionRewards(p, m, r.RewardGot, 0);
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

    /// <summary>테스트용: 메모리 가방 칸 지움 (uid 범위)</summary>
    internal void DebugRemoveBagItems(long charId, long fromUid, long toUid)
    {
        var items = _players[charId].Items;
        foreach (var uid in items.Keys.Where(u => u >= fromUid && u <= toUid).ToList()) items.Remove(uid);
    }

    /// <summary>테스트용: 플레이어를 쓰러뜨림</summary>
    internal void DebugKillPlayer(long charId) => KillPlayer(_players[charId], 0);
}
