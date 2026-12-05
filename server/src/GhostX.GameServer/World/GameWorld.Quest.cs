using Dapper;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// 퀘스트 (원작 흐름 그대로 — 01.Rebuild/03.원작_동작_분석/22-퀘스트_시스템.md). 정의 = data/quests.csv … (tools/data/gen_quests.py).
/// - 상태값 = 원작 (3 진행 중 · 4 목표 달성 · 5 실패). 완료하면 줄을 지우고 완료 비트셋에 켬 (migration 016).
/// - 수락 결과 · 완료 결과 · 포기 결과 = 원작 번호 (QuestRules). 원작 클라에 없는 값(동시 개수 · 처치 공유 · 조사 거리 등)은 QuestRules 상수 + 22 §9.
/// - 목표 판정 (원작은 서버가 정함 — 클라는 서버 값을 적기만 함 0x486f5c):
///   1·11 처치(code = 몬스터) · 2 드롭 수집(처치 때 prob/10000 굴림, 가방 아이템 아님) · 6 그 맵(code)의 아무 몬스터 →
///   처치 경험치를 받는 사람(막타 + 같은 룸·30 m 안 살아 있는 파티원)마다 따로 (원작 숫자 없음 — 경험치 분배와 같은 범위, 추정)
///   3 NPC 대화 = count 0 → 수락 즉시 달성(완료 NPC 에게 보고하면 끝) · 4 조사 = C2S_QuestInvestigate → triggertimesec 뒤 성공
///   12 콤보 · 15 요괴병기 합성 = 중국판 전용 훅 (QuestOnCombo · QuestOnArmCombine)
/// - 휴대폰 퀘스트(accept_phone) = 그 맵에 들어와 delay 초 뒤 전화 (S2C_QuestPhoneCall, 추정 22 §4-3). finish_auto = 달성 즉시 완료.
///   거절(C2S_QuestPhoneDecline) → 10분(QuestRules.PhoneRecallSeconds) 뒤 같은 조건(그 방 + delay 초)이면 다시 전화 (사용자 개선 2026-12-03, 22 §4-3).
///   다시 걸 시각 = 상태 2 줄의 deadline_at (상태 2 에선 시간 제한이 없어 비어 있던 칸 — 스키마 변경 없음).
/// - 시간 제한: 1초마다 검사 → 상태 5 + 실패 알림. 동시 1개 (−11).
/// - DB: 수락·완료·포기는 RunDb 트랜잭션 뒤 메모리 반영(그동안 QuestBook.Busy), 처치 수 갱신은 메모리 먼저 + 저장 큐 (같은 큐라 순서 유지).
/// item_log.reason 70 = 퀘스트 보상 (ref = 퀘스트 번호) · 71 = 레벨 정리로 완료 기록을 지운 퀘스트의 보상 회수 (GameWorld.QuestLevelFix.cs)
/// </summary>
public sealed partial class GameWorld
{
    const int QuestLogReason = 70;
    /// <summary>NPC · 조사 지점 거리 여유 (m) — 상점(NpcTalkSlack)과 같은 규칙</summary>
    const float QuestSlack = NpcTalkSlack;

    /// <summary>맵 → 그 맵에서 전화로 받는 퀘스트 (처음 쓸 때 만듦)</summary>
    Dictionary<int, List<QuestDef>>? _phoneQuests;
    bool _questMissingLogged;

    Dictionary<int, List<QuestDef>> PhoneQuests()
    {
        if (_phoneQuests != null) return _phoneQuests;
        _phoneQuests = new();
        foreach (var q in _data.Quests.Values.Where(q => q.AcceptPhone))
        {
            if (!_phoneQuests.TryGetValue(q.ActivateMap, out var l)) _phoneQuests[q.ActivateMap] = l = new();
            l.Add(q);
        }
        return _phoneQuests;
    }

    static QuestProgressInfo Info(QuestEntry e) => new()
    {
        QuestId = e.QuestId, State = e.State, Counts = (byte[])e.Counts.Clone(),
        RemainSeconds = e.Deadline.HasValue ? Math.Max(0, (int)Math.Ceiling((e.Deadline.Value - DateTime.UtcNow).TotalSeconds)) : -1,
    };

    // ------------------------------------------------------------------ 접속 (GameWorld.OnJoin 이 부름)

    /// <summary>중복 접속으로 이어받으면 메모리 기록 그대로, 아니면 DB 에서 읽어 S2C_QuestList</summary>
    void QuestOnJoin(Player p, Player? old)
    {
        if (old != null && old.Quests.Loaded)
        {
            p.Quests = old.Quests;
            p.Quests.PhoneMap = -1;
            p.Quests.Investigating = null;
            SendQuestList(p);
            return;
        }
        var charId = p.CharId;
        RunDb(p, "퀘스트 읽기", async (c, tx) =>
        {
            var rows = (await c.QueryAsync<(int QuestId, int State, int C1, int C2, int C3, DateTime? Deadline)>(
                "SELECT quest_id, state, count1, count2, count3, deadline_at FROM character_quest WHERE char_id = @charId", new { charId }, tx)).ToList();
            var bits = await c.ExecuteScalarAsync<byte[]?>("SELECT bits FROM character_quest_done WHERE char_id = @charId", new { charId }, tx);
            return (rows, bits);
        },
        (ok, res) =>
        {
            if (!_players.TryGetValue(charId, out var cur) || cur != p) return;   // 그 사이 나감
            if (!ok) { _log.LogError("퀘스트 기록 읽기 실패: {Name} (캐릭터 {Char}) — 이 접속 동안 퀘스트를 쓸 수 없음", p.Name, charId); return; }
            var (rows, bits) = ((List<(int QuestId, int State, int C1, int C2, int C3, DateTime? Deadline)>, byte[]?))res!;
            var book = p.Quests;
            book.Done = bits ?? Array.Empty<byte>();
            foreach (var r in rows)
            {
                if (!_data.Quests.ContainsKey(r.QuestId))
                {
                    _log.LogError("퀘스트 기록 {Quest} 의 정의가 quests.csv 에 없음 (캐릭터 {Char}) — 기록은 DB 에 그대로 두고 건너뜀", r.QuestId, charId);
                    continue;
                }
                var st = (QuestState)r.State;
                if (st == QuestState.Available)
                {
                    book.Offered.Add(r.QuestId);   // 휴대폰으로 이미 제안된 퀘스트 (원작 상태 2 = 수락 가능)
                    if (r.Deadline.HasValue) book.Recall[r.QuestId] = DateTime.SpecifyKind(r.Deadline.Value, DateTimeKind.Utc);   // 거절 → 다시 걸 시각 (12-03, 끊긴 사이에도 흐름)
                    continue;
                }
                if (st != QuestState.Progress && st != QuestState.Ready && st != QuestState.Failed)
                {
                    _log.LogError("퀘스트 기록 {Quest} 상태 {State} 를 모름 (캐릭터 {Char}) — 건너뜀", r.QuestId, r.State, charId);
                    continue;
                }
                book.Active[r.QuestId] = new QuestEntry
                {
                    QuestId = r.QuestId, State = st,
                    Counts = new[] { ClampCount(r.C1), ClampCount(r.C2), ClampCount(r.C3) },
                    Deadline = r.Deadline.HasValue ? DateTime.SpecifyKind(r.Deadline.Value, DateTimeKind.Utc) : null,
                };
            }
            book.Loaded = true;
            SendQuestList(p);
            CheckQuestDeadlines(p, DateTime.UtcNow);   // 끊긴 사이 시간이 다 된 것
        });
    }

    static byte ClampCount(int v) => (byte)Math.Clamp(v, 0, 255);

    void SendQuestList(Player p) => p.Session.Send(new S2C_QuestList
    {
        DoneBits = (byte[])p.Quests.Done.Clone(),
        Active = p.Quests.Active.Values.OrderBy(e => e.QuestId).Select(Info).ToList(),
        Offered = p.Quests.Offered.OrderBy(x => x).ToList(),
        ContentPhase = (byte)Settings.ContentPhase,
    });

    // ------------------------------------------------------------------ 수락

    void QuestAcceptReply(Player p, QuestAcceptResult r, int quest, QuestEntry? e = null)
    {
        if (r != QuestAcceptResult.Ok)
            _log.LogInformation("퀘스트 수락 거절({Why}): {Name} (캐릭터 {Char}) 퀘스트 {Quest}", AcceptWhy(r), p.Name, p.CharId, quest);
        else SceneGrant(p, $"퀘스트 {quest} 수락");   // 수락 장면 보호 (GameWorld.SafeState.cs)
        p.Session.Send(new S2C_QuestAcceptResult { Result = (sbyte)r, QuestId = quest, Progress = e != null ? Info(e) : null });
    }

    static string AcceptWhy(QuestAcceptResult r) => r switch
    {
        QuestAcceptResult.AlreadyDone => "이미 완료",
        QuestAcceptResult.InProgress => "진행 중",
        QuestAcceptResult.ReqQuest => "선행 퀘스트 미완료",
        QuestAcceptResult.TimeLimitOne => "시간 제한 퀘스트 1개",
        QuestAcceptResult.Condition => "조건 안 맞음",
        QuestAcceptResult.Level => "레벨 안 맞음",
        QuestAcceptResult.ListFull => "목록 가득",
        QuestAcceptResult.NoQuest => "퀘스트 없음",
        QuestAcceptResult.TooFar => "NPC·맵 위치 아님",
        QuestAcceptResult.Busy => "처리 중",
        QuestAcceptResult.DbError => "DB 오류",
        _ => "알 수 없음",
    };

    /// <summary>
    /// 이 NPC 가 그 퀘스트 번호의 NPC 이고 말 걸 수 있는 자리인지. 마을 NPC = npcs.csv, 미션 맵 NPC = mission_npcs.csv(원작 번호 = 미션×10000 + 복제×1000 + 기본,
    /// 그 미션 맵 인스턴스 룸 안에서 — NearNpc 가 미션 NPC 는 인스턴스도 받음)
    /// </summary>
    bool QuestNpcHere(Player p, int questNpc, int npcId, out bool far)
    {
        far = false;
        var npc = npcId == 0 ? null : _data.AnyNpc(npcId);
        if (npc == null) return false;
        if (!QuestRules.NpcMatches(questNpc, npc.Id, p.Room.MapId)) return false;
        if (!NearNpc(p, npc)) { far = true; return false; }
        return true;
    }

    void OnQuestAccept(Player p, C2S_QuestAccept m)
    {
        EndPhoneRing(p, "퀘스트 수락 요청");   // 전화 대화창 보호(SafeKind.Phone)는 수락 뒤 대사가 끝나 창이 닫힐 때까지 유지 (피드백 #39 12-01)
        var book = p.Quests;
        if (!book.Loaded || book.Busy || p.Dead) { QuestAcceptReply(p, QuestAcceptResult.Busy, m.QuestId); return; }
        if (!_data.Quests.TryGetValue(m.QuestId, out var q)) { QuestAcceptReply(p, QuestAcceptResult.NoQuest, m.QuestId); return; }
        // 원작 결과 코드(완료·진행 중·레벨·선행 …)를 먼저, 그다음 받는 자리 (원작 클라는 그 NPC 앞에서만 보냄 — 위치 거절은 리메이크 사유)
        var code = QuestRules.CanAccept(_data, q, p.Level, book);
        if (code != QuestAcceptResult.Ok) { QuestAcceptReply(p, code, q.Id); return; }
        // 콘텐츠 단계 (운영값 content.phase, 기본 1): 지금 단계보다 뒤(2차 중국판 전용) 퀘스트는 새로 안 줌 → 원작 −13 "받는 조건이 맞지 않습니다"
        if (q.Phase > Settings.ContentPhase)
        {
            _log.LogInformation("퀘스트 수락 거절(콘텐츠 단계 {Phase} — {QPhase}차 퀘스트): {Name} 퀘스트 {Quest}", Settings.ContentPhase, q.Phase, p.Name, q.Id);
            QuestAcceptReply(p, QuestAcceptResult.Condition, q.Id);
            return;
        }
        if (m.NpcId == 0)
        {
            // 휴대폰 퀘스트: 그 맵에서, 또는 이미 전화로 제안받은 것(Offered — 거절했어도 휴대폰 퀘스트 창에서 다시 받기)
            if (!q.AcceptPhone || (p.Room.MapId != q.ActivateMap && !book.Offered.Contains(q.Id))) { QuestAcceptReply(p, QuestAcceptResult.TooFar, q.Id); return; }
        }
        else if (!QuestNpcHere(p, q.AcceptNpc, m.NpcId, out var far))
        {
            QuestAcceptReply(p, far ? QuestAcceptResult.TooFar : QuestAcceptResult.Condition, q.Id);
            return;
        }

        var e = new QuestEntry { QuestId = q.Id, State = QuestState.Progress, Counts = new byte[3] };
        if (QuestRules.Achieved(q, e.Counts)) e.State = QuestState.Ready;   // type 3 (count 0) → 수락 즉시 달성 (원작 0x497453)
        if (q.TimeLimit > 0) e.Deadline = DateTime.UtcNow.AddSeconds(q.TimeLimit);
        var charId = p.CharId; int qid = q.Id; int st = (int)e.State; DateTime? dl = e.Deadline;
        book.Busy = true;
        RunDb(p, "퀘스트 수락", async (c, tx) =>
        {
            await c.ExecuteAsync(
                "INSERT INTO character_quest (char_id, quest_id, state, count1, count2, count3, accepted_at, deadline_at) VALUES (@charId, @qid, @st, 0, 0, 0, UTC_TIMESTAMP(), @dl) " +
                "ON DUPLICATE KEY UPDATE state = VALUES(state), count1 = 0, count2 = 0, count3 = 0, accepted_at = UTC_TIMESTAMP(), deadline_at = VALUES(deadline_at)",   // 휴대폰 제안 줄(상태 2)을 덮음
                new { charId, qid, st, dl }, tx);
            return null;
        },
        (ok, _) =>
        {
            book.Busy = false;
            if (!ok) { _log.LogError("퀘스트 수락 DB 실패: 캐릭터 {Char} 퀘스트 {Quest}", charId, qid); QuestAcceptReply(p, QuestAcceptResult.DbError, qid); return; }
            book.Active[qid] = e;
            book.Offered.Remove(qid);
            book.Recall.Remove(qid);   // 거절 뒤 휴대폰 창 · NPC 에서 받음 → 다시 걸 전화 없음 (12-03)
            QuestAcceptReply(p, QuestAcceptResult.Ok, qid, e);
            _log.LogInformation("퀘스트 수락: {Name} (캐릭터 {Char}) {Quest} {Title}{Ready}", p.Name, charId, qid, q.Title, e.State == QuestState.Ready ? " — 수락 즉시 달성" : "");
            if (e.State == QuestState.Ready) GrantPhoneReport(p, q);   // 보고 전화 대화창 보호 인정 (GameWorld.SafeState.cs, 피드백 #39)
            if (e.State == QuestState.Ready && q.FinishAuto) CompleteQuest(p, q, e, 0, Array.Empty<byte>(), auto: true);
            else MissionFlowAfterQuest(p, q, e.State == QuestState.Ready ? MissionFlowStage.Achieved : MissionFlowStage.Accepted);   // 막다른 · 끊긴 미션 방 이어 가기 (GameWorld.MissionFlow, C2)
        });
    }

    // ------------------------------------------------------------------ 진행 (처치 · 조사 · 훅)

    /// <summary>몬스터 처치 → 처치 경험치를 받는 사람마다 type 1·11·2·6 (GameWorld.Combat.cs KillMonster 가 부름)</summary>
    void QuestOnKill(Monster m, Player killer)
    {
        foreach (var p in ShareMembers(m, killer))
        {
            var book = p.Quests;
            if (!book.Loaded || book.Active.Count == 0) continue;
            foreach (var e in book.Active.Values.ToList())
            {
                if (e.State != QuestState.Progress || !_data.Quests.TryGetValue(e.QuestId, out var q)) continue;
                foreach (var o in q.Objectives)
                {
                    if (e.Counts[o.Slot - 1] >= o.Count) continue;
                    bool hit = o.Type switch
                    {
                        1 or 11 => QuestRules.MonsterMatches(q, o.Code, m.Def),
                        2 => QuestRules.MonsterMatches(q, o.Code, m.Def) && (o.Prob >= 10000 || m.Room.Rng.Next(10000) < o.Prob * (double)Settings.QuestDropMult),   // 만분율 (원작 prob, 굴림 = 서버) × 운영값 quest.drop.mult — 원작 100%(10000) 는 배율 안 곱함: 한 판에 한 번 나오는 보스 목표(101 루나의 기억 · 98 루나구출)가 0.75 에 걸려 못 깨던 것 (11-30 사용자)
                        6 => o.Code == m.Room.MapId,
                        _ => false,
                    };
                    if (!hit) continue;
                    AddQuestCount(p, q, e, o);
                    if (o.Type == 6 && e.State != QuestState.Progress) OnSceneQuestAchieved(m.Room, q);   // #55: 233325 퀘스트 661 달성 → 방 보스 처치 알림 (GameWorld.Scene.cs)
                }
            }
        }
    }

    /// <summary>목표 칸 +1 → S2C_QuestProgress (진행창 숫자만 — 사용자 확정 알림 규칙) · 저장 · 달성 처리</summary>
    void AddQuestCount(Player p, QuestDef q, QuestEntry e, QuestObjectiveDef o)
    {
        e.Counts[o.Slot - 1] = (byte)Math.Min(o.Count, e.Counts[o.Slot - 1] + 1);
        bool done = QuestRules.Achieved(q, e.Counts);
        if (done) e.State = QuestState.Ready;
        p.Session.Send(new S2C_QuestProgress { Progress = Info(e), Slot = (byte)o.Slot });
        SaveQuestRow(p, e);
        if (done)
        {
            _log.LogInformation("퀘스트 달성: {Name} (캐릭터 {Char}) {Quest} {Title}", p.Name, p.CharId, q.Id, q.Title);
            GrantPhoneReport(p, q);   // 보고 전화(QA-48) 대화창 보호 인정 (GameWorld.SafeState.cs, 피드백 #39)
            if (q.FinishAuto) CompleteQuest(p, q, e, 0, Array.Empty<byte>(), auto: true);
            else MissionFlowAfterQuest(p, q, MissionFlowStage.Achieved);   // 막다른 · 끊긴 미션 방 이어 가기 (GameWorld.MissionFlow, C2)
        }
        MissionClearDeferCheck(p);   // 이슈 #33: 클리어 뒤 조사를 기다리던 사람이면 조사가 끝났는지 (GameWorld.MissionClearDefer.cs)
    }

    /// <summary>진행 기록 한 줄 저장 (메모리가 먼저, 저장 큐는 순서대로)</summary>
    void SaveQuestRow(Player p, QuestEntry e)
    {
        long charId = p.CharId; int qid = e.QuestId, st = (int)e.State, c1 = e.Counts[0], c2 = e.Counts[1], c3 = e.Counts[2];
        _save.Enqueue(new SaveWorker.DbJob(charId, "퀘스트 진행 저장", async (c, tx) =>
        {
            await c.ExecuteAsync("UPDATE character_quest SET state = @st, count1 = @c1, count2 = @c2, count3 = @c3 WHERE char_id = @charId AND quest_id = @qid",
                new { st, c1, c2, c3, charId, qid }, tx);
            return null;
        }, (ok, _) => { if (!ok) _log.LogError("퀘스트 진행 저장 실패: 캐릭터 {Char} 퀘스트 {Quest}", charId, qid); }));
    }

    /// <summary>요괴병기 합성 성공 → 중국판 type 15 (code = 결과 요괴병기 번호) (GameWorld.ArmMenu.cs 가 부름)</summary>
    void QuestOnArmCombine(Player p, int armId)
    {
        if (!p.Quests.Loaded) return;
        foreach (var e in p.Quests.Active.Values.ToList())
        {
            if (e.State != QuestState.Progress || !_data.Quests.TryGetValue(e.QuestId, out var q)) continue;
            foreach (var o in q.Objectives)
                if (o.Type == 15 && o.Code == armId && e.Counts[o.Slot - 1] < o.Count) AddQuestCount(p, q, e, o);
        }
    }

    /// <summary>
    /// 콤보 달성 → 중국판 type 12 (count 1, 콤보 수는 dlgOrder 문장에만 "100콤보를 달성한다"). 훅만 —
    /// 콤보 수는 지금 클라만 셈(서버 판정 없음) → 아직 부르는 곳 없음 (보고: 2차 콤보 퀘스트 때 서버 콤보 판정 필요)
    /// </summary>
    internal void QuestOnCombo(Player p, int combo)
    {
        if (!p.Quests.Loaded) return;
        foreach (var e in p.Quests.Active.Values.ToList())
        {
            if (e.State != QuestState.Progress || !_data.Quests.TryGetValue(e.QuestId, out var q)) continue;
            foreach (var o in q.Objectives)
            {
                if (o.Type != 12 || e.Counts[o.Slot - 1] >= o.Count) continue;
                var mt = System.Text.RegularExpressions.Regex.Match(QuestRules.Plain(o.OrderText), @"\d+");
                if (!mt.Success || !int.TryParse(mt.Value, out var need)) { _log.LogError("콤보 퀘스트 {Quest} 목표 문장에 콤보 수가 없음: {Text}", q.Id, o.OrderText); continue; }
                if (combo >= need) AddQuestCount(p, q, e, o);
            }
        }
    }

    void OnQuestInvestigate(Player p, C2S_QuestInvestigate m)
    {
        void Reply(QuestInvestigateResult r, int ms = 0, bool done = false) =>
            p.Session.Send(new S2C_QuestInvestigateResult { Result = (sbyte)r, QuestId = m.QuestId, Code = m.Code, Ms = ms, Done = done });
        var book = p.Quests;
        if (!book.Loaded || book.Investigating != null || p.Dead) { Reply(QuestInvestigateResult.Busy); return; }
        if (!book.Active.TryGetValue(m.QuestId, out var e) || e.State != QuestState.Progress || !_data.Quests.TryGetValue(m.QuestId, out var q))
        { Reply(QuestInvestigateResult.NotQuest); return; }
        var o = q.Objectives.FirstOrDefault(x => x.Type == 4 && x.Code == m.Code);
        if (o == null) { Reply(QuestInvestigateResult.NotQuest); return; }
        if (e.Counts[o.Slot - 1] >= o.Count) { Reply(QuestInvestigateResult.AlreadyDone); return; }
        var tp = q.TriggerPoints.FirstOrDefault(t => t.Code == m.Code);
        if (tp == null || !tp.HasPos)
        {
            _log.LogError("조사 거절: 퀘스트 {Quest} code {Code} 의 조사 지점이 원작 자료에 없음 (위치 없음 — quest_trigger_points.csv has_pos 0)", q.Id, m.Code);
            Reply(QuestInvestigateResult.NoPoint);
            return;
        }
        if (tp.MapId != p.Room.MapId || !NearPoint(p, tp)) { Reply(QuestInvestigateResult.TooFar); return; }
        int ms = Math.Max(0, tp.TimeMs);
        book.Investigating = (q.Id, m.Code);
        Reply(QuestInvestigateResult.Ok, ms);
        SafeInvestigateStart(p, ms);   // 조사 중(입력 잠금) 몬스터 상호작용 없음 — 서버가 직접 (GameWorld.SafeState.cs, 사용자 지정 2026-11-30)
        var room = p.Room;
        Schedule(TimeSpan.FromMilliseconds(ms), () =>
        {
            book.Investigating = null;
            if (!_players.TryGetValue(p.CharId, out var cur) || cur != p) return;
            SafeInvestigateEnd(p);
            if (p.Room != room || p.Dead || !NearPoint(p, tp)) { Reply(QuestInvestigateResult.Moved); return; }
            if (!book.Active.TryGetValue(q.Id, out var e2) || e2.State != QuestState.Progress || e2.Counts[o.Slot - 1] >= o.Count) { Reply(QuestInvestigateResult.NotQuest); return; }
            SceneGrant(p, $"퀘스트 {q.Id} 조사 성공");   // 조사 성공 카메라 · 장면 보호 (GameWorld.SafeState.cs)
            Reply(QuestInvestigateResult.Ok, 0, done: true);
            AddQuestCount(p, q, e2, o);
        });
    }

    static bool NearPoint(Player p, QuestTriggerPointDef t)
    {
        var dx = p.X - t.X; var dz = p.Z - t.Z;
        var r = QuestRules.InvestigateRange + QuestSlack;
        return dx * dx + dz * dz <= r * r;
    }

    // ------------------------------------------------------------------ 완료 · 보상

    void QuestCompleteReply(Player p, QuestCompleteResult r, int quest, S2C_QuestCompleteResult? ok = null)
    {
        if (r != QuestCompleteResult.Ok)
            _log.LogInformation("퀘스트 완료 거절({Why}): {Name} (캐릭터 {Char}) 퀘스트 {Quest}", CompleteWhy(r), p.Name, p.CharId, quest);
        else SceneGrant(p, $"퀘스트 {quest} 완료");   // 완료 장면 보호 (GameWorld.SafeState.cs)
        p.Session.Send(ok ?? new S2C_QuestCompleteResult { Result = (sbyte)r, QuestId = quest });
    }

    static string CompleteWhy(QuestCompleteResult r) => r switch
    {
        QuestCompleteResult.NotDone => "목표 미달성",
        QuestCompleteResult.NoSpace => "가방 공간 부족",
        QuestCompleteResult.TimeOver => "시간 초과",
        QuestCompleteResult.NoQuest => "진행 중 아님",
        QuestCompleteResult.TooFar => "완료 NPC·휴대폰 아님",
        QuestCompleteResult.Busy => "처리 중",
        QuestCompleteResult.DbError => "DB 오류",
        QuestCompleteResult.RewardMissing => "보상 아이템 정의 없음",
        QuestCompleteResult.BadPick => "선택 보상 잘못됨",
        _ => "알 수 없음",
    };

    void OnQuestComplete(Player p, C2S_QuestComplete m)
    {
        var book = p.Quests;
        // 원작 −100 "거래중 일때는 퀘스트 완료를 할 수 없습니다." (s_01948) — 거래 창이 열려 있으면 (GameWorld.Trade.cs)
        if (_trades.ContainsKey(p.CharId)) { QuestCompleteReply(p, QuestCompleteResult.Trading, m.QuestId); return; }
        if (!book.Loaded || book.Busy || p.InvBusy || p.Dead) { QuestCompleteReply(p, QuestCompleteResult.Busy, m.QuestId); return; }
        if (!book.Active.TryGetValue(m.QuestId, out var e) || !_data.Quests.TryGetValue(m.QuestId, out var q)) { QuestCompleteReply(p, QuestCompleteResult.NoQuest, m.QuestId); return; }
        if (m.NpcId == 0)
        {
            if (!q.FinishPhone) { QuestCompleteReply(p, QuestCompleteResult.TooFar, q.Id); return; }
        }
        else if (!QuestNpcHere(p, q.FinishNpc, m.NpcId, out _)) { QuestCompleteReply(p, QuestCompleteResult.TooFar, q.Id); return; }
        CompleteQuest(p, q, e, m.NpcId, m.Picks ?? Array.Empty<byte>(), auto: false);
    }

    /// <summary>
    /// 완료: 상태 확인 → 보상 아이템 계획(선택 보상) → 메모리 먼저(돈·목록·완료 비트) → DB 한 트랜잭션(아이템·item_log·돈·진행 줄·비트셋) →
    /// 성공이면 InventoryDelta · GoldDelta · 경험치(AddExp) · 결과(원작 보상 문장용 값 + linkQuest), 실패면 되돌림
    /// </summary>
    void CompleteQuest(Player p, QuestDef q, QuestEntry e, int npcId, byte[] picks, bool auto)
    {
        var book = p.Quests;
        if (book.Busy || p.InvBusy)
        {
            if (!auto) { QuestCompleteReply(p, QuestCompleteResult.Busy, q.Id); return; }
            RetryAutoComplete(p, q, 1);   // 자동 완료는 줍기·다른 퀘스트 DB 작업이 끝나면 다시 (몰래 빠뜨리지 않음)
            return;
        }
        if (e.State == QuestState.Failed) { QuestCompleteReply(p, QuestCompleteResult.TimeOver, q.Id); return; }
        if (e.State != QuestState.Ready || !QuestRules.Achieved(q, e.Counts)) { QuestCompleteReply(p, QuestCompleteResult.NotDone, q.Id); return; }

        // 선택 보상 (한국판 dlg.xml 보상 칸 "아이템 중 보상을 N개 선택" — sel_count 가 아이템 수보다 적을 때만 고름, 추정 22 §2-6)
        var rewards = q.Rewards;
        if (q.SelCount > 0 && q.SelCount < q.Rewards.Count)
        {
            var chosen = picks.Distinct().ToList();
            if (auto)
            {
                _log.LogError("자동 완료 퀘스트 {Quest} 에 선택 보상이 있음 (sel_count {Sel}) — 고를 수 없어 자동 완료하지 않음, NPC 보고로", q.Id, q.SelCount);
                return;
            }
            if (chosen.Count != q.SelCount || chosen.Any(s => q.Rewards.All(r => r.Slot != s))) { QuestCompleteReply(p, QuestCompleteResult.BadPick, q.Id); return; }
            rewards = q.Rewards.Where(r => chosen.Contains((byte)r.Slot)).ToList();
        }
        foreach (var r in rewards)
            if (!_data.Items.ContainsKey(r.ItemId))
            {
                _log.LogError("퀘스트 {Quest} {Title} 보상 아이템 {Item} 이 items.csv 에 없음 → 완료 거절 (아이템 변환기 대기 — 몰래 빼지 않음)", q.Id, q.Title, r.ItemId);
                QuestCompleteReply(p, QuestCompleteResult.RewardMissing, q.Id);
                return;
            }

        // 가방 계획 (앞 아이템 결과를 반영한 가상 가방, 새 칸 = 음수 임시 번호)
        var bag = BagSlots(p);
        long tempUid = -1;
        var ops = new List<BagPlanner.Op>();
        var fixOf = new Dictionary<long, QuestRewardDef>();   // 새 칸 임시 번호 → 원작 고정 속성 있는 보상 (list_quest_item, 피드백 18)
        foreach (var r in rewards)
        {
            var plan = BagPlanner.PlanAdd(bag, _data.Items[r.ItemId], r.Count);
            if (plan == null) { QuestCompleteReply(p, QuestCompleteResult.NoSpace, q.Id); return; }
            foreach (var op in plan)
            {
                if (op.ItemUid == 0)
                {
                    op.ItemUid = tempUid--;
                    bag.Add(new BagPlanner.Slot { ItemUid = op.ItemUid, ItemId = op.ItemId, SlotIndex = op.SlotIndex, Count = op.NewCount });
                    if (r.HasFix) fixOf[op.ItemUid] = r;
                }
                else
                {
                    bag.First(s => s.ItemUid == op.ItemUid).Count = op.NewCount;
                    if (r.HasFix) _log.LogError("퀘스트 {Quest} 보상 칸 {Slot} 아이템 {Item} 은 고정 속성이 있는데 기존 칸에 겹쳐짐 — 옵션 저장 못 함 (데이터 검사 확인)", q.Id, r.Slot, r.ItemId);
                }
            }
            ops.AddRange(plan);
        }

        // 메모리 먼저 (DB 실패면 되돌림)
        long money = q.Money;
        p.Gold += money;
        var oldBits = book.Done;
        book.Done = QuestRules.SetDone((byte[])book.Done.Clone(), q.Id);
        book.Active.Remove(q.Id);
        book.Busy = true;
        book.Completing = q.Id;
        if (ops.Count > 0) p.InvBusy = true;
        long charId = p.CharId, gold = p.Gold; int qid = q.Id; var bits = book.Done;
        RunDb(p, "퀘스트 완료", async (c, tx) =>
        {
            var realUid = new Dictionary<long, long>();
            var changed = new Dictionary<long, ItemSlotInfo>();
            var optioned = new List<long>();
            foreach (var op in ops)
            {
                long uid = op.ItemUid;
                if (uid < 0 && !realUid.ContainsKey(uid))
                {
                    long temp = uid;
                    realUid[uid] = await c.ExecuteScalarAsync<long>(
                        "INSERT INTO character_item (char_id, item_id, container, slot, count) VALUES (@charId, @itemId, 0, @slot, @count); SELECT LAST_INSERT_ID();",
                        new { charId, itemId = op.ItemId, slot = op.SlotIndex, count = op.NewCount }, tx);
                    uid = realUid[uid];
                    if (fixOf.TryGetValue(temp, out var fr))
                    {
                        // 원작 보상 고정 속성 = 칸 등급 · 노란 옵션 (character_item_option — 미션 퍼펙트 보상 GrantMissionRewards 와 같은 표)
                        (int T, int V) L(int k) => k < fr.FixLines.Count ? fr.FixLines[k] : (0, 0);
                        await c.ExecuteAsync(
                            "INSERT INTO character_item_option (item_uid, char_id, grade, opt1_type, opt1_value, opt2_type, opt2_value, opt3_type, opt3_value) " +
                            "VALUES (@uid, @charId, @g, @t1, @v1, @t2, @v2, @t3, @v3)",
                            new { uid, charId, g = fr.FixGrade, t1 = L(0).T, v1 = L(0).V, t2 = L(1).T, v2 = L(1).V, t3 = L(2).T, v3 = L(2).V }, tx);
                        optioned.Add(uid);
                    }
                }
                else
                {
                    if (uid < 0) uid = realUid[uid];
                    await c.ExecuteAsync("UPDATE character_item SET count = @count WHERE item_uid = @uid AND char_id = @charId", new { count = op.NewCount, uid, charId }, tx);
                }
                await InsertLog(c, tx, charId, uid, op.ItemId, op.Added, QuestLogReason, qid);
                changed[uid] = new ItemSlotInfo { ItemUid = uid, ItemId = op.ItemId, Container = 0, Slot = (short)op.SlotIndex, Count = op.NewCount };
            }
            if (money != 0) await c.ExecuteAsync("UPDATE `character` SET gold = @gold WHERE char_id = @charId", new { gold, charId }, tx);
            await c.ExecuteAsync("DELETE FROM character_quest WHERE char_id = @charId AND quest_id = @qid", new { charId, qid }, tx);
            await c.ExecuteAsync("INSERT INTO character_quest_done (char_id, bits) VALUES (@charId, @bits) ON DUPLICATE KEY UPDATE bits = VALUES(bits)", new { charId, bits }, tx);
            return (changed.Values.ToList(), optioned);
        },
        (ok, res) =>
        {
            book.Busy = false;
            book.Completing = 0;
            if (ops.Count > 0) p.InvBusy = false;
            if (!ok)
            {
                p.Gold -= money;
                book.Done = oldBits;
                book.Active[qid] = e;
                _log.LogError("퀘스트 완료 DB 실패: 캐릭터 {Char} 퀘스트 {Quest} — 돈·목록 되돌림", charId, qid);
                QuestCompleteReply(p, QuestCompleteResult.DbError, qid);
                return;
            }
            var (changed, optioned) = ((List<ItemSlotInfo>, List<long>))res!;
            foreach (var it in changed) p.Items[it.ItemUid] = InvItem.From(it);
            if (changed.Count > 0) p.Session.Send(new S2C_InventoryDelta { Reason = InventoryReason.Quest, Changed = changed });
            if (optioned.Count > 0) OnItemOptionsChanged(p, optioned.ToArray());   // 노란 옵션 캐시 (GameWorld.Equip.cs — 미션 퍼펙트 보상과 같음)
            if (money != 0) { p.Session.Send(new S2C_GoldDelta { Delta = money, Gold = p.Gold }); AfterGoldChange(p, money); }
            long qexp = ScaleExp(q.Exp, Settings.QuestExpMult);   // 운영값 quest.exp.mult (12-05)
            if (qexp > 0) AddExp(p, qexp);
            QuestCompleteReply(p, QuestCompleteResult.Ok, qid, new S2C_QuestCompleteResult
            {
                Result = 0, QuestId = qid, Exp = qexp, Money = money,
                Items = rewards.Select(r => new QuestRewardItem { ItemId = r.ItemId, Count = r.Count }).ToList(),
                NextQuest = q.LinkQuest, AutoNext = q.AutoNext,
            });
            _log.LogInformation("퀘스트 완료{Auto}: {Name} (캐릭터 {Char}) {Quest} {Title} · 경험치 {Exp} · {Money}원 · 아이템 {Items}",
                auto ? "(자동)" : npcId == 0 ? "(휴대폰)" : "", p.Name, charId, qid, q.Title, q.Exp, money,
                rewards.Count == 0 ? "없음" : string.Join(", ", rewards.Select(r => $"{r.ItemId}×{r.Count}")));
            // 원작 미션 클리어 = 클리어 퀘스트(list_mission okquest) 완료 (22 §8 · 30 §1). 진행당 한 번, 결과는 진행 안 모두에게 (GameWorld.Mission.cs)
            if (MissionOf(p.Room) is { } run && run.Def.OkQuest == qid) OnMissionCleared(p.Room);
            else MissionFlowAfterQuest(p, q, MissionFlowStage.Completed);   // 막다른 · 끊긴 미션 방 이어 가기 (GameWorld.MissionFlow, C2)
        });
    }

    /// <summary>
    /// finish_auto 퀘스트가 달성됐는데 가방·퀘스트 DB 작업 중이면 0.2초 뒤 다시 (최대 50번 = 10초, 넘으면 Error — 상태 4 로 남아 NPC 보고는 가능).
    /// 자동 완료 시점은 원작 클라에 없음 → "달성 즉시" (22 §9 추정)
    /// </summary>
    void RetryAutoComplete(Player p, QuestDef q, int attempt)
    {
        Schedule(TimeSpan.FromMilliseconds(200), () =>
        {
            if (!_players.TryGetValue(p.CharId, out var cur) || cur != p) return;
            if (!p.Quests.Active.TryGetValue(q.Id, out var e) || e.State != QuestState.Ready) return;
            if (p.Quests.Busy || p.InvBusy)
            {
                if (attempt >= 50) { _log.LogError("자동 완료 퀘스트 {Quest} {Title}: 10초 동안 가방·퀘스트 처리 중이라 자동 완료 못 함 (캐릭터 {Char}) — 상태 4 로 남김", q.Id, q.Title, p.CharId); return; }
                RetryAutoComplete(p, q, attempt + 1);
                return;
            }
            CompleteQuest(p, q, e, 0, Array.Empty<byte>(), auto: true);
        });
    }

    /// <summary>
    /// 보스 처치(OnDungeonCleared) 때 미션 클리어를 미룰지: 진행 안 누군가가 그 미션의 클리어 퀘스트(okquest)를 진행 중·달성·완료 처리 중이면 그 완료가 클리어
    /// (원작 규칙). 아무도 없으면(퀘스트 없이 들어온 던전 바로가기 · 다시 돌기) 보스 처치로 클리어 — 리메이크 규칙(30 §4 의 예전 판정, 추정)
    /// </summary>
    bool MissionWaitsOkQuest(Room room)
    {
        if (MissionOf(room) is not { } run || run.Def.OkQuest == 0) return false;
        int ok = run.Def.OkQuest;
        foreach (var r in run.Rooms.Values)
            foreach (var p in r.Players)
                if (p.Quests.Active.ContainsKey(ok) || p.Quests.Completing == ok) return true;
        return false;
    }

    // ------------------------------------------------------------------ 포기

    void OnQuestGiveUp(Player p, C2S_QuestGiveUp m)
    {
        var book = p.Quests;
        void Reply(QuestGiveUpResult r) => p.Session.Send(new S2C_QuestGiveUpResult { Result = (sbyte)r, QuestId = m.QuestId });
        // 원작: 실패(상태 5)한 퀘스트만 포기 가능 (s_00595 "실패한 퀘스트만 포기가 가능합니다." · 서버 −8)
        // 사용자 결정(12-01, 피드백 #32): 원작은 실패 시에만 → 언제든 포기 가능 (진행 · 달성 · 실패 구분 없음, QuestRules.CanGiveUp)
        if (!book.Loaded || book.Busy || !book.Active.TryGetValue(m.QuestId, out var e) || !QuestRules.CanGiveUp(e.State)) { Reply(QuestGiveUpResult.NotAllowed); return; }
        GiveUpQuest(p, e, "포기 단추");
    }

    /// <summary>
    /// 퀘스트 포기 공통 경로 — [포기] 단추(OnQuestGiveUp)와 실패 자동 포기(CheckQuestDeadlines, GitHub #69)가 같이 씀.
    /// 결과(S2C_QuestGiveUpResult Ok)도 같아 클라는 포기 알림(s_01611 빨강, 화면 가운데 위)을 띄움. 부르기 전에 Loaded · !Busy · Active 확인할 것.
    /// </summary>
    void GiveUpQuest(Player p, QuestEntry e, string why)
    {
        var book = p.Quests;
        void Reply(QuestGiveUpResult r) => p.Session.Send(new S2C_QuestGiveUpResult { Result = (sbyte)r, QuestId = e.QuestId });
        long charId = p.CharId; int qid = e.QuestId;
        string before = QuestRules.StateKo(e.State);
        var room = p.Room;   // 미션 클리어 퀘스트 포기 뒤 다시 판정할 방 (DB 끝날 때 이미 옮겼을 수 있어 요청 때 방)
        // 휴대폰 퀘스트는 포기해도 "전화 온 퀘스트"(상태 2)로 남김 → 전화가 다시 오지 않고 휴대폰 퀘스트 창에서 다시 받음
        bool keepOffered = _data.Quests.TryGetValue(qid, out var gq) && gq.AcceptPhone;
        book.Busy = true;
        RunDb(p, "퀘스트 포기", async (c, tx) =>
        {
            if (keepOffered)
                await c.ExecuteAsync("UPDATE character_quest SET state = 2, count1 = 0, count2 = 0, count3 = 0, deadline_at = NULL WHERE char_id = @charId AND quest_id = @qid", new { charId, qid }, tx);
            else
                await c.ExecuteAsync("DELETE FROM character_quest WHERE char_id = @charId AND quest_id = @qid", new { charId, qid }, tx);
            return null;
        },
        (ok, _) =>
        {
            book.Busy = false;
            if (!ok) { _log.LogError("퀘스트 포기 DB 실패: 캐릭터 {Char} 퀘스트 {Quest}", charId, qid); Reply(QuestGiveUpResult.NotAllowed); return; }
            book.Active.Remove(qid);
            if (keepOffered) book.Offered.Add(qid);
            Reply(QuestGiveUpResult.Ok);
            _log.LogInformation("퀘스트 포기({Why}): {Name} (캐릭터 {Char}) {Quest} (포기 전 상태 {State})", why, p.Name, charId, qid, before);
            RecheckMissionClearAfterGiveUp(room, qid);   // 클리어 퀘스트를 포기해 보스 처치 뒤 기다리던 미션이 멈추지 않게 (GameWorld.MissionBoss.cs)
            MissionClearDeferCheck(p);   // 이슈 #33: 조사 퀘스트를 포기하면 미루던 결과 · 자동 퇴장 진행 (GameWorld.MissionClearDefer.cs)
        });
    }

    // ------------------------------------------------------------------ 1초마다 (RunTick)

    void QuestTick(DateTime now)
    {
        if (!_questMissingLogged)
        {
            _questMissingLogged = true;
            var miss = _data.QuestMissingItems();
            if (miss.Count > 0)
                _log.LogError("퀘스트 보상 아이템이 items.csv 에 없음 {Count}칸 (아이템 {Kinds}종) — 그 퀘스트는 완료 거절: {List}", miss.Count,
                    miss.Select(x => x.ItemId).Distinct().Count(), string.Join(" ", miss.Select(x => $"{x.Quest}:{x.ItemId}")));
        }
        foreach (var p in _players.Values)
        {
            if (!p.Quests.Loaded) continue;
            CheckQuestDeadlines(p, now);
            CheckPhoneQuests(p, now);
        }
    }

    /// <summary>
    /// 시간 제한이 다 된 진행·달성 퀘스트 → 상태 5 (원작 s_01555 "시간 제한 퀘스트를 실패하였습니다.") → 바로 자동 포기 (GitHub #69).
    /// 원작은 실패(5)로 남겨 두고 휴대폰 창 [포기]로만 풀었음(22 §4-9). 실패로 남은 퀘스트는 완료 · 다시 받기가 안 되고 미션 방 닫힌 문도
    /// 그 퀘스트에 붙잡혀(게시판 #97 · #85 미션 5 95 「지하철 역사 → 승강장」) 진행이 막힘 → 사용자 지시(12-05): 실패하면 자동 포기.
    /// 포기는 [포기] 단추와 같은 경로(GiveUpQuest — 휴대폰 퀘스트는 상태 2 로 남아 휴대폰 창 · 다시 전화로 다시 받음).
    /// 접속 전에 시간이 다 됐거나 예전에 실패로 저장된 줄(상태 5)도 접속 뒤 첫 검사에서 같이 포기(운영 DB 정리 — 마이그레이션 없음).
    /// </summary>
    void CheckQuestDeadlines(Player p, DateTime now)
    {
        var book = p.Quests;
        foreach (var e in book.Active.Values)
        {
            if (e.Deadline == null || e.State == QuestState.Failed || e.Deadline.Value > now) continue;
            e.State = QuestState.Failed;
            p.Session.Send(new S2C_QuestProgress { Progress = Info(e), Slot = 0 });
            SaveQuestRow(p, e);
            _log.LogInformation("시간 제한 퀘스트 실패: {Name} (캐릭터 {Char}) 퀘스트 {Quest}", p.Name, p.CharId, e.QuestId);
        }
        // 실패 자동 포기 — 한 번에 하나(포기 DB 동안 Busy), 화면에 들어온 뒤(Ready)에만 (포기 알림이 보이게)
        if (book.Busy || !p.Ready) return;
        foreach (var e in book.Active.Values)
        {
            if (e.State != QuestState.Failed) continue;
            GiveUpQuest(p, e, "실패 자동 포기");
            return;
        }
    }

    /// <summary>휴대폰 퀘스트: 그 맵(activate_map)에 들어와 delay 초가 지나면 전화 (추정, 22 §4-3). 퀘스트마다 한 번만 — 기록 = Offered(상태 2 줄)</summary>
    void CheckPhoneQuests(Player p, DateTime now)
    {
        var book = p.Quests;
        if (!p.Ready || p.Dead) return;
        if (book.PhoneMap != p.Room.MapId)
        {
            book.PhoneMap = p.Room.MapId;
            book.PhoneArrivedAt = now;
        }
        if (!PhoneQuests().TryGetValue(p.Room.MapId, out var list)) return;
        int fullQuest = 0;
        foreach (var q in list)
        {
            // 한 번 건 전화는 다시 걸지 않음 (사용자 지정 2026-11-28 — 원작 재통화 규칙은 클라에 없음, 22 §4-3).
            // 기록 = character_quest 상태 2(원작 "수락 가능") 줄 → 다시 접속해도 유지. 거절해도 NPC 대화 · 휴대폰 퀘스트 창에서 다시 받음
            if (q.Phase > Settings.ContentPhase) continue;   // 콘텐츠 단계 밖(2차) 퀘스트는 전화 안 함
            // 사용자 개선 2026-12-03: 거절한 전화(Recall)는 10분 뒤 다시 — 조건은 첫 전화와 같음(이 방 + delay 초 머묾). 거절 안 한(닫기 전 · 포기) 전화는 위 규칙대로 한 번만
            bool recall = false;
            if (book.Offered.Contains(q.Id))
            {
                if (!book.Recall.TryGetValue(q.Id, out var at) || now < at) continue;
                recall = true;
            }
            if ((now - book.PhoneArrivedAt).TotalSeconds < q.Delay) continue;
            var can = QuestRules.CanAccept(_data, q, p.Level, book);
            if (can == QuestAcceptResult.ListFull)
            {
                // 이슈 #21: 목록이 꽉 차 전화를 못 거는 때 — 원작 "전화 옴(퀘스트, 결과)" 결과 −16 → 클라 「퀘스트 목록이 가득찼습니다.」(s_01961, 22 §4-3).
                // 반복 알림 금지(추천 12-02): 퀘스트마다 접속 중 한 번(저장 안 함 — 다시 접속하면 한 번 더), 같은 때 여러 개면 알림 하나.
                // 전화(Offered)는 기록하지 않음 → 목록에 자리가 나면 원래대로 전화가 옴
                if (book.PhoneFullNotified.Add(q.Id) && fullQuest == 0) fullQuest = q.Id;
                continue;
            }
            if (can != QuestAcceptResult.Ok)
            {
                if (recall && (can == QuestAcceptResult.AlreadyDone || can == QuestAcceptResult.InProgress))
                {
                    book.Recall.Remove(q.Id);   // 그 사이 받았거나 끝냄 — 다시 걸 일 없음 (DB 줄은 수락 · 완료가 이미 덮음)
                    _log.LogInformation("휴대폰 퀘스트 다시 전화 취소({Why}): {Name} (캐릭터 {Char}) 퀘스트 {Quest}", AcceptWhy(can), p.Name, p.CharId, q.Id);
                }
                continue;
            }
            if (recall)
            {
                book.Recall.Remove(q.Id);
                SaveQuestRecall(p, q.Id, null);
            }
            else
            {
                book.Offered.Add(q.Id);
                SaveQuestOffered(p, q.Id);
            }
            p.Session.Send(new S2C_QuestPhoneCall { QuestId = q.Id });
            BeginPhoneRing(p, q.Id);   // 전화 울림 ~ 전화 대화창이 닫힐 때까지 몬스터 상호작용 없음 (GameWorld.SafeState.cs)
            _log.LogInformation("휴대폰 퀘스트 {Kind}: {Name} (캐릭터 {Char}) 퀘스트 {Quest} {Title}", recall ? "다시 전화(거절 10분 뒤)" : "전화", p.Name, p.CharId, q.Id, q.Title);
        }
        if (fullQuest != 0)
        {
            // 프로토콜 변경 없이 기존 수락 결과(−16)로 알림 — 클라는 수락 요청 없이 온 −16 을 전화 목록 가득(s_01961)으로 띄움
            _log.LogInformation("휴대폰 퀘스트 전화 못 함(목록 가득 {Max}개): {Name} (캐릭터 {Char}) 퀘스트 {Quest}", QuestRules.MaxActive, p.Name, p.CharId, fullQuest);
            p.Session.Send(new S2C_QuestAcceptResult { Result = (sbyte)QuestAcceptResult.ListFull, QuestId = fullQuest });
        }
    }

    /// <summary>전화로 제안한 퀘스트 기록 (상태 2 줄, 이미 줄이 있으면 그대로 — 저장 큐)</summary>
    void SaveQuestOffered(Player p, int qid)
    {
        long charId = p.CharId; int st = (int)QuestState.Available;
        _save.Enqueue(new SaveWorker.DbJob(charId, "퀘스트 전화 기록", async (c, tx) =>
        {
            await c.ExecuteAsync("INSERT IGNORE INTO character_quest (char_id, quest_id, state) VALUES (@charId, @qid, @st)", new { charId, qid, st }, tx);
            return null;
        }, (ok, _) => { if (!ok) _log.LogError("퀘스트 전화 기록 저장 실패: 캐릭터 {Char} 퀘스트 {Quest} — 다시 접속하면 전화가 또 올 수 있음", charId, qid); }));
    }

    /// <summary>
    /// 전화 거절 (사용자 개선 2026-12-03): 전화로 온 퀘스트 수락 대화(NPC 0)를 [거절] · 닫기 → QuestRules.PhoneRecallSeconds 뒤 다시 전화 (CheckPhoneQuests).
    /// 다시 거절하면 그때부터 다시 10분. 이미 받았거나 끝낸 퀘스트 · 전화 안 온 퀘스트는 Warning 로그만 (클라 안내는 클라가 거절 순간 띄움)
    /// </summary>
    void OnQuestPhoneDecline(Player p, C2S_QuestPhoneDecline m)
    {
        var book = p.Quests;
        _data.Quests.TryGetValue(m.QuestId, out var q);
        string? why = !book.Loaded ? "퀘스트 기록 읽기 전"
            : q == null ? "퀘스트 없음"
            : !q.AcceptPhone ? "전화 퀘스트 아님"
            : book.IsDone(q.Id) ? "이미 완료"
            : book.Active.ContainsKey(q.Id) ? "이미 진행 중"
            : !book.Offered.Contains(q.Id) ? "전화 온 기록 없음"
            : null;
        if (why != null)
        {
            _log.LogWarning("전화 거절 무시({Why}): {Name} (캐릭터 {Char}) 퀘스트 {Quest} — 다시 전화 예약 안 함", why, p.Name, p.CharId, m.QuestId);
            return;
        }
        var at = DateTime.UtcNow.AddSeconds(QuestRules.PhoneRecallSeconds);
        book.Recall[m.QuestId] = at;
        SaveQuestRecall(p, m.QuestId, at);
        _log.LogInformation("전화 거절: {Name} (캐릭터 {Char}) 퀘스트 {Quest} — {Sec}초 뒤(UTC {At:HH:mm:ss}) 전화 오는 방(맵 {Map})에 있으면 다시 전화",
            p.Name, p.CharId, m.QuestId, QuestRules.PhoneRecallSeconds, at, q!.ActivateMap);
    }

    /// <summary>다시 걸 시각 저장 (상태 2 줄의 deadline_at, null = 지움 — 저장 큐). 상태 2 줄이 없으면(전화 기록 저장 실패 등) 새로 만듦</summary>
    void SaveQuestRecall(Player p, int qid, DateTime? at)
    {
        long charId = p.CharId; int st = (int)QuestState.Available;
        _save.Enqueue(new SaveWorker.DbJob(charId, "퀘스트 다시 전화 시각", async (c, tx) =>
        {
            await c.ExecuteAsync(
                "INSERT INTO character_quest (char_id, quest_id, state, deadline_at) VALUES (@charId, @qid, @st, @at) " +
                "ON DUPLICATE KEY UPDATE deadline_at = IF(state = @st, VALUES(deadline_at), deadline_at)",   // 그 사이 수락한 줄(상태 3~5)의 시간 제한은 건드리지 않음
                new { charId, qid, st, at }, tx);
            return null;
        }, (ok, _) => { if (!ok) _log.LogError("퀘스트 다시 전화 시각 저장 실패: 캐릭터 {Char} 퀘스트 {Quest} — 다시 접속하면 {What}", charId, qid, at.HasValue ? "다시 전화가 안 옴(휴대폰 퀘스트 창에서 받기는 됨)" : "전화가 한 번 더 올 수 있음"); }));
    }

    // ------------------------------------------------------------------ 테스트용

    /// <summary>테스트용 퀘스트 정의 넣기 (로직 스레드에서)</summary>
    internal void DebugPutQuest(QuestDef q)
    {
        _data.Quests[q.Id] = q;
        _phoneQuests = null;
    }

    /// <summary>테스트용 미션 맵 NPC 넣기 (조립된 미션 맵 10010004 에 원작 배치가 없어서 — 로직 스레드에서)</summary>
    internal void DebugPutMissionNpc(NpcDef n) => _data.MissionNpcs[n.Id] = n;

    /// <summary>테스트용: 맵 입장 위치</summary>
    internal (float X, float Z) DebugMapSpawn(int mapId) => (_data.Maps[mapId].SpawnX, _data.Maps[mapId].SpawnZ);

    internal (bool Loaded, QuestState State, byte[] Counts, bool Done) DebugQuest(long charId, int quest)
    {
        var b = _players[charId].Quests;
        return b.Active.TryGetValue(quest, out var e) ? (b.Loaded, e.State, (byte[])e.Counts.Clone(), b.IsDone(quest)) : (b.Loaded, QuestState.None, new byte[3], b.IsDone(quest));
    }

    internal void DebugQuestDeadline(long charId, int quest, DateTime at) => _players[charId].Quests.Active[quest].Deadline = at;
}

/// <summary>한 캐릭터의 퀘스트 기록 (로직 스레드만)</summary>
public sealed class QuestBook : QuestRules.IQuestBook
{
    /// <summary>DB 에서 읽었는지 (읽기 전엔 퀘스트 요청 = Busy)</summary>
    public bool Loaded { get; set; }
    /// <summary>수락·완료·포기 DB 작업 중</summary>
    public bool Busy { get; set; }
    /// <summary>완료 DB 작업 중인 퀘스트 (0 = 없음) — 미션 클리어 퀘스트 판정용 (MissionWaitsOkQuest)</summary>
    public int Completing { get; set; }
    public byte[] Done { get; set; } = Array.Empty<byte>();
    public Dictionary<int, QuestEntry> Active { get; } = new();
    /// <summary>휴대폰 퀘스트 전화 판정 — 지금 맵 · 들어온 때 · 이 맵에서 이미 건 퀘스트</summary>
    public int PhoneMap { get; set; } = -1;
    public DateTime PhoneArrivedAt { get; set; }
    /// <summary>휴대폰으로 이미 제안한 퀘스트 (DB character_quest 상태 2 줄 — 다시 전화하지 않음, 거절했어도 다시 받을 수 있음)</summary>
    public HashSet<int> Offered { get; } = new();
    /// <summary>거절한 전화 → 다시 걸 시각 UTC (사용자 개선 2026-12-03 — DB 상태 2 줄의 deadline_at). 수락하면 지움</summary>
    public Dictionary<int, DateTime> Recall { get; } = new();
    /// <summary>목록이 꽉 차 전화를 못 건다고 이미 알린 휴대폰 퀘스트 (접속 중만, 저장 안 함 — 이슈 #21 반복 알림 금지)</summary>
    public HashSet<int> PhoneFullNotified { get; } = new();
    /// <summary>조사 중인 (퀘스트, code)</summary>
    public (int Quest, int Code)? Investigating { get; set; }

    public bool IsDone(int quest) => QuestRules.IsDone(Done, quest);
    public QuestState StateOf(int quest) => Active.TryGetValue(quest, out var e) ? e.State : QuestState.None;
    public int ActiveCount => Active.Count;
    public bool HasTimed(GameData d) => Active.Values.Any(e => d.Quests.TryGetValue(e.QuestId, out var q) && q.TimeLimit > 0);
}

public sealed class QuestEntry
{
    public int QuestId { get; set; }
    public QuestState State { get; set; }
    public byte[] Counts { get; set; } = new byte[3];
    public DateTime? Deadline { get; set; }
}
