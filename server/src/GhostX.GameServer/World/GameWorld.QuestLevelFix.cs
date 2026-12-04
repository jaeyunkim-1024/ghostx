using Dapper;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;
using MySqlConnector;

namespace GhostX.GameServer.World;

/// <summary>
/// server_command CHAR_QUEST_LEVEL_FIX {reason?} — 레벨을 내린 캐릭터의 퀘스트를 지금 레벨에 맞게 되돌림 (2026-12-04 사용자 지시, migration 038 이 넣음).
/// 규칙 = Shared QuestLevelFixRules: 수락 레벨 &gt; 지금 레벨인 퀘스트 + 그 선행 · 진행 조건 연쇄 → 진행 줄 지움(받기 전) · 완료 비트 끔(다시 받기) ·
/// 완료를 지운 퀘스트의 보상 아이템 회수(지급 기록 item_log 70 기준, 장착 중 · 손댄 장비는 회수 안 하고 결정 필요로 기록). EXP · 원은 회수 안 함.
/// CHAR_LEVEL_ADJUST 도 같은 트랜잭션에서 이 정리를 함께 함(앞으로의 레벨 조정 — GameWorld.LevelAdjust.cs).
/// DB 만 바꾸므로 접속 중이면 먼저 접속을 끊고(끊을 때 저장이 같은 저장 줄에 먼저 들어감) 나간 뒤 처리 — CHAR_LEVEL_ADJUST 와 같은 방식.
/// 결과: server_command.result(255자 — 요약) + 게임 로그 「퀘스트 레벨 정리 (…)」(전체 목록).
/// </summary>
public sealed partial class GameWorld
{
    /// <summary>item_log reason 71 = 퀘스트 되돌림으로 보상 아이템 회수 (ref = 퀘스트 번호)</summary>
    const int QuestReclaimLogReason = 71;

    sealed class QuestFixItemDb
    {
        public long ItemUid { get; set; }
        public int ItemId { get; set; }
        public sbyte Container { get; set; }
        public short Slot { get; set; }
        public int Count { get; set; }
        public long Touched { get; set; }
        public long HasOption { get; set; }
    }

    void CmdQuestLevelFix(ServerCommandRow cmd, TaskCompletionSource<bool> done) => CmdQuestLevelFix(cmd, done, 0);

    void CmdQuestLevelFix(ServerCommandRow cmd, TaskCompletionSource<bool> done, int tries)
    {
        var cid = CharIdOf(cmd);
        string reason = "퀘스트 레벨 정리";
        if (!string.IsNullOrWhiteSpace(cmd.Payload)) reason = Str(Payload(cmd), "reason") ?? reason;

        if (_players.TryGetValue(cid, out var p))
        {
            if (tries >= LevelAdjustRetryMax)
            {
                _log.LogError("퀘스트 레벨 정리 명령 {Id}: {Name} 이(가) {Tries}번 기다려도 접속이 안 끊김 — 실패로 기록", cmd.CmdId, p.Name, tries);
                Finish(cmd, done, false, "접속이 끊기지 않아 처리 못 함 (다시 넣을 것)");
                return;
            }
            if (tries == 0)
            {
                _log.LogInformation("퀘스트 레벨 정리 명령 {Id}: {Name} 접속 중 — 접속을 끊고 처리 ({Reason})", cmd.CmdId, p.Name, reason);
                p.Session.Kick(KickReason.Admin, "퀘스트 기록 정리를 위해 접속이 종료됐습니다. 다시 접속해 주세요.");
            }
            Schedule(TimeSpan.FromSeconds(1), () => CmdQuestLevelFix(cmd, done, tries + 1));
            return;
        }

        long cmdId = cmd.CmdId;
        Finish(cmd, done, true, "", async (c, tx) =>
        {
            var r = await c.QuerySingleOrDefaultAsync<LevelRowDb>(
                "SELECT name AS Name, level AS Level FROM `character` WHERE char_id = @cid AND deleted_at IS NULL FOR UPDATE", new { cid }, tx);
            if (r == null) return new WorkResult(false, "캐릭터를 찾을 수 없습니다.");
            var summary = await QuestLevelFixDb(c, tx, cid, r.Name ?? "", r.Level, cmdId, reason);
            return new WorkResult(true, $"{r.Name} Lv{r.Level} — {summary}");
        });
    }

    /// <summary>
    /// 퀘스트 되돌리기 + 보상 아이템 회수 (같은 트랜잭션). 캐릭터는 접속 중이 아니어야 함(부르는 쪽이 끊은 뒤).
    /// 돌려주는 값 = server_command.result 용 요약, 전체 목록은 게임 로그.
    /// </summary>
    async Task<string> QuestLevelFixDb(MySqlConnection c, MySqlTransaction tx, long cid, string name, int level, long cmdId, string reason)
    {
        var rows = (await c.QueryAsync<(int QuestId, int State)>(
            "SELECT quest_id, state FROM character_quest WHERE char_id = @cid FOR UPDATE", new { cid }, tx))
            .ToDictionary(x => x.QuestId, x => (QuestState)x.State);
        var bits = await c.ExecuteScalarAsync<byte[]?>("SELECT bits FROM character_quest_done WHERE char_id = @cid FOR UPDATE", new { cid }, tx) ?? Array.Empty<byte>();
        var plan = QuestLevelFixRules.Make(_data, level, bits, rows,
            q => _log.LogError("퀘스트 레벨 정리 {Name}: 기록의 퀘스트 {Quest} 정의가 quests.csv 에 없음 — 건드리지 않음", name, q));
        if (plan.Reverts.Count == 0)
        {
            _log.LogInformation("퀘스트 레벨 정리 ({Reason}): {Name} Lv{Level} — 되돌릴 퀘스트 없음", reason, name, level);
            return "되돌릴 퀘스트 없음";
        }

        // 1) 진행 · 전화 온 기록 줄 지움 (받기 전 상태)
        var rowIds = plan.Reverts.Where(x => x.Kind != QuestLevelFixRules.Kind.Done).Select(x => x.QuestId).Distinct().ToArray();
        if (rowIds.Length > 0)
            await c.ExecuteAsync("DELETE FROM character_quest WHERE char_id = @cid AND quest_id IN @rowIds", new { cid, rowIds }, tx);
        // 2) 완료 비트 끔
        var doneIds = plan.DoneIds.ToList();
        if (doneIds.Count > 0)
            await c.ExecuteAsync("UPDATE character_quest_done SET bits = @b WHERE char_id = @cid", new { b = plan.Bits, cid }, tx);

        // 3) 완료를 지운 퀘스트의 보상 아이템 회수
        var reclaim = new QuestLevelFixRules.ReclaimPlan();
        if (doneIds.Count > 0)
        {
            var grants = (await c.QueryAsync<(long Ref, long ItemUid, int ItemId, int Delta)>(
                "SELECT ref, item_uid, item_id, delta FROM item_log WHERE char_id = @cid AND reason = @r AND delta > 0 AND ref IN @doneIds",
                new { cid, r = QuestLogReason, doneIds }, tx))
                .Select(g => new QuestLevelFixRules.Grant((int)g.Ref, g.ItemUid, g.ItemId, g.Delta)).ToList();
            var itemIds = grants.Select(g => g.ItemId)
                .Concat(doneIds.SelectMany(q => _data.Quests.TryGetValue(q, out var qd) ? qd.Rewards.Select(w => w.ItemId) : Enumerable.Empty<int>()))
                .Distinct().ToArray();
            var holdings = new List<QuestLevelFixRules.Holding>();
            if (itemIds.Length > 0)
            {
                var fixItems = _data.Quests.Values.SelectMany(q => q.Rewards).Where(w => w.HasFix).Select(w => w.ItemId).ToHashSet();
                var items = await c.QueryAsync<QuestFixItemDb>(
                    "SELECT i.item_uid AS ItemUid, i.item_id AS ItemId, i.container AS Container, i.slot AS Slot, i.count AS Count, " +
                    "(i.enhance > 0 OR i.soul > 0 OR i.arm_level > 0 OR i.arm_exp > 0 OR i.arm_name IS NOT NULL OR i.arm_skills IS NOT NULL OR i.jewel_used > 0 OR IFNULL(o.enchant_used, 0) > 0) AS Touched, " +
                    "(o.item_uid IS NOT NULL) AS HasOption " +
                    "FROM character_item i LEFT JOIN character_item_option o ON o.item_uid = i.item_uid " +
                    "WHERE i.char_id = @cid AND i.item_id IN @itemIds FOR UPDATE",
                    new { cid, itemIds }, tx);
                foreach (var it in items)
                    holdings.Add(new QuestLevelFixRules.Holding
                    {
                        ItemUid = it.ItemUid, ItemId = it.ItemId, Container = (byte)it.Container, Slot = it.Slot, Count = it.Count,
                        Modified = it.Touched != 0 || (it.HasOption != 0 && !fixItems.Contains(it.ItemId)),
                    });
            }
            reclaim = QuestLevelFixRules.PlanReclaim(_data, doneIds, grants, holdings);
            foreach (var t in reclaim.Takes)
            {
                int have = t.Count + t.Left;
                int n = t.Left <= 0
                    ? await c.ExecuteAsync("DELETE FROM character_item WHERE item_uid = @uid AND char_id = @cid AND count = @have", new { uid = t.ItemUid, cid, have }, tx)
                    : await c.ExecuteAsync("UPDATE character_item SET count = @left WHERE item_uid = @uid AND char_id = @cid AND count = @have", new { left = t.Left, uid = t.ItemUid, cid, have }, tx);
                if (n != 1) throw new InvalidOperationException($"아이템 칸 {t.ItemUid} 이 없거나 개수가 다름 (회수 중단 — 전체 되돌림)");
                if (t.Left <= 0) await c.ExecuteAsync("DELETE FROM character_item_option WHERE item_uid = @uid AND char_id = @cid", new { uid = t.ItemUid, cid }, tx);
                await InsertLog(c, tx, cid, t.ItemUid, t.ItemId, -t.Count, QuestReclaimLogReason, t.QuestId);
            }
        }

        // 로그 (전체) · 결과 (요약)
        string Q(int id) => _data.Quests.TryGetValue(id, out var q) ? $"{id} '{q.Title}'" : id.ToString();
        string It(int id) => _data.Items.TryGetValue(id, out var d) ? d.Name : $"아이템 {id}";
        var cancel = plan.Reverts.Where(x => x.Kind == QuestLevelFixRules.Kind.Active).ToList();
        var offered = plan.Reverts.Where(x => x.Kind == QuestLevelFixRules.Kind.Offered).ToList();
        var doneR = plan.Reverts.Where(x => x.Kind == QuestLevelFixRules.Kind.Done).ToList();
        foreach (var x in plan.Reverts)
            _log.LogInformation("퀘스트 레벨 정리 {Name} Lv{Level}: {Kind} {Quest} — {Why}", name, level,
                x.Kind == QuestLevelFixRules.Kind.Done ? "완료 기록 삭제" : x.Kind == QuestLevelFixRules.Kind.Offered ? "전화 온 기록 삭제" : $"진행 취소({QuestRules.StateKo(x.State)})",
                Q(x.QuestId), x.Why);
        foreach (var t in reclaim.Takes)
            _log.LogInformation("퀘스트 레벨 정리 {Name}: 보상 회수 퀘스트 {Quest} · {Item} ×{Count} ({Where} 칸 {Uid}{Other}, 남음 {Left})", name, Q(t.QuestId), It(t.ItemId), t.Count,
                QuestLevelFixRules.Where(t.Container), t.ItemUid, t.OtherStack ? " · 기록 칸 아닌 같은 아이템 칸" : "", t.Left);
        foreach (var s in reclaim.Skips)
        {
            if (s.NeedsDecision)
                _log.LogWarning("퀘스트 레벨 정리 {Name}: 보상 회수 안 함 퀘스트 {Quest} · {Item} ×{Count} (칸 {Uid}) — {Why}", name, Q(s.QuestId), It(s.ItemId), s.Count, s.ItemUid, s.Why);
            else
                _log.LogInformation("퀘스트 레벨 정리 {Name}: 보상 회수 건너뜀 퀘스트 {Quest} · {Item} ×{Count} — {Why}", name, Q(s.QuestId), It(s.ItemId), s.Count, s.Why);
        }
        foreach (var q in reclaim.NoLogQuests)
            _log.LogWarning("퀘스트 레벨 정리 {Name}: 퀘스트 {Quest} 지급 기록 없음 — 퀘스트 데이터 보상으로 판단해 회수", name, Q(q));
        if (plan.MissionsReopened.Count > 0 || plan.MissionsRelocked.Count > 0)
            _log.LogInformation("퀘스트 레벨 정리 {Name}: 클리어 퀘스트 되돌림 미션 {Reopen} · 입장 조건 퀘스트 되돌림 미션 {Relock} (미션 기록 character_mission 은 그대로)", name,
                string.Join(",", plan.MissionsReopened), string.Join(",", plan.MissionsRelocked));

        var parts = new List<string>();
        if (doneR.Count > 0) parts.Add($"완료 삭제 {doneR.Count}[{string.Join(",", doneR.Select(x => x.QuestId))}]");
        if (cancel.Count > 0) parts.Add($"진행 취소 {cancel.Count}[{string.Join(",", cancel.Select(x => x.QuestId))}]");
        if (offered.Count > 0) parts.Add($"전화 기록 삭제 {offered.Count}[{string.Join(",", offered.Select(x => x.QuestId))}]");
        parts.Add(reclaim.Takes.Count == 0 ? "회수 없음"
            : "회수 " + string.Join(",", reclaim.Takes.GroupBy(t => t.ItemId).Select(g => $"{It(g.Key)}×{g.Sum(t => t.Count)}")));
        if (reclaim.Skips.Count > 0)
            parts.Add($"회수 건너뜀 {reclaim.Skips.Sum(s => s.Count)}개" + (reclaim.Skips.Any(s => s.NeedsDecision) ? "(결정 필요 있음)" : ""));
        var summary = string.Join(" · ", parts);
        _log.LogInformation("퀘스트 레벨 정리 ({Reason}): {Name} Lv{Level} — {Summary}", reason, name, level, summary);
        return summary;
    }
}
