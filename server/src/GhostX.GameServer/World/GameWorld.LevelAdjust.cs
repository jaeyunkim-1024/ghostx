using Dapper;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// server_command CHAR_LEVEL_ADJUST {level, exp?, reason?} — 캐릭터 레벨 내리기 (2026-12-04 사용자 결정, B안 경험치 곡선과 함께 · migration 036 이 넣음).
/// 규칙 = Shared LevelAdjustRules (스탯 · 패시브가 새 레벨을 넘으면 초기화, 초기화 남은 횟수 유지) + 퀘스트 정리 QuestLevelFixRules(12-04 후속 — 새 레벨로 받을 수 없는 퀘스트 되돌림 · 보상 아이템 회수) + 요괴병기 레벨 WeaponLevelAdjustRules(12-05 — GameWorld.ArmLevelAdjust.cs). DB 만 바꾸므로 접속 중이면 먼저 접속을 끊고
/// (끊을 때 저장이 같은 저장 줄에 먼저 들어감) 나간 뒤 처리. 목표 레벨 이상이면 바꾸지 않고 완료(건너뜀)로 기록.
/// </summary>
public sealed partial class GameWorld
{
    const int LevelAdjustRetryMax = 30;

    sealed class LevelRowDb
    {
        public string? Name { get; set; }
        public short Level { get; set; }
        public long Exp { get; set; }
        public short S0 { get; set; }
        public short S1 { get; set; }
        public short S2 { get; set; }
        public short S3 { get; set; }
        public short S4 { get; set; }
        public int StatResetUsed { get; set; }
        public int PassiveResetUsed { get; set; }
    }

    sealed class ArmSkillRowDb
    {
        public long ItemUid { get; set; }
        public int ItemId { get; set; }
        public string? ArmSkills { get; set; }
    }

    void CmdLevelAdjust(ServerCommandRow cmd, TaskCompletionSource<bool> done) => CmdLevelAdjust(cmd, done, 0);

    void CmdLevelAdjust(ServerCommandRow cmd, TaskCompletionSource<bool> done, int tries)
    {
        var cid = CharIdOf(cmd);
        var pl = Payload(cmd);
        var target = NumL(pl, "level") ?? throw Bad("payload 에 level 이 없습니다.");
        if (target < 1 || target > _data.Player.MaxLevel) throw Bad($"레벨은 1~{_data.Player.MaxLevel} 입니다.");
        long wantExp = NumL(pl, "exp") ?? 0;
        if (wantExp < 0) throw Bad("경험치는 0 이상입니다.");
        var reason = Str(pl, "reason") ?? "레벨 조정";

        if (_players.TryGetValue(cid, out var p))
        {
            if (tries >= LevelAdjustRetryMax)
            {
                _log.LogError("레벨 조정 명령 {Id}: {Name} 이(가) {Tries}번 기다려도 접속이 안 끊김 — 실패로 기록", cmd.CmdId, p.Name, tries);
                Finish(cmd, done, false, "접속이 끊기지 않아 처리 못 함 (다시 넣을 것)");
                return;
            }
            if (tries == 0)
            {
                _log.LogInformation("레벨 조정 명령 {Id}: {Name} 접속 중 — 접속을 끊고 처리 ({Reason})", cmd.CmdId, p.Name, reason);
                p.Session.Kick(KickReason.Admin, "캐릭터 레벨 조정을 위해 접속이 종료됐습니다. 다시 접속해 주세요.");
            }
            Schedule(TimeSpan.FromSeconds(1), () => CmdLevelAdjust(cmd, done, tries + 1));
            return;
        }

        int lvTarget = (int)target;
        var cs = CS;
        Finish(cmd, done, true, "", async (c, tx) =>
        {
            var r = await c.QuerySingleOrDefaultAsync<LevelRowDb>(
                "SELECT name AS Name, level AS Level, exp AS Exp, stat_str AS S0, stat_spr AS S1, stat_vit AS S2, stat_dex AS S3, stat_pat AS S4, " +
                "stat_reset_used AS StatResetUsed, passive_reset_used AS PassiveResetUsed FROM `character` WHERE char_id = @cid AND deleted_at IS NULL FOR UPDATE",
                new { cid }, tx);
            if (r == null) return new WorkResult(false, "캐릭터를 찾을 수 없습니다.");
            var skills = (await c.QueryAsync<int>("SELECT skill_id FROM character_skill WHERE char_id = @cid", new { cid }, tx)).ToList();
            var passives = PassiveTreeRules.LevelsFromSkills(_data, skills, msg => _log.LogError("레벨 조정 {Name}: {Msg}", r.Name, msg));
            var stats = new[] { r.S0, r.S1, r.S2, r.S3, r.S4 };
            var plan = LevelAdjustRules.Make(_data, cs, r.Level, stats, r.StatResetUsed, passives, r.PassiveResetUsed, lvTarget, wantExp);
            if (plan == null) return new WorkResult(true, $"건너뜀 — {r.Name} 지금 레벨 {r.Level} ≤ 목표 {lvTarget} ({reason})");

            int stripped = 0;
            if (plan.PassivesReset)
            {
                var stored = PassiveTreeRules.CurrentMapIds(_data, passives);
                if (stored.Length > 0)
                    await c.ExecuteAsync("DELETE FROM character_skill WHERE char_id = @cid AND skill_id IN @stored", new { cid, stored }, tx);
                // 원작 s_01410: 가진 요괴병기(가방 · 장비 · 창고) 스킬 중 캐릭터 선행 스킬(마스터리)이 필요한 단계는 이전 단계로 — 접속 중 초기화(OnPassiveReset)와 같은 규칙
                var arms = await c.QueryAsync<ArmSkillRowDb>(
                    "SELECT item_uid AS ItemUid, item_id AS ItemId, arm_skills AS ArmSkills FROM character_item WHERE char_id = @cid AND arm_skills IS NOT NULL FOR UPDATE",
                    new { cid }, tx);
                foreach (var a in arms)
                {
                    if (!_data.Items.TryGetValue(a.ItemId, out var idef) || idef.Type != ItemType.Weapon) continue;
                    var cur = SkillTreeRules.Decode(a.ArmSkills, out var err);
                    if (err != null) { _log.LogError("레벨 조정 {Name}: 요괴병기 {Uid} 스킬 읽기 오류 — {Err}", r.Name, a.ItemUid, err); continue; }
                    var s = PassiveTreeRules.StripMastery(_data, a.ItemId, cur);
                    if (s == null) continue;
                    await c.ExecuteAsync("UPDATE character_item SET arm_skills = @enc WHERE item_uid = @uid AND char_id = @cid",
                        new { enc = SkillTreeRules.Encode(s), uid = a.ItemUid, cid }, tx);
                    stripped++;
                }
            }
            await c.ExecuteAsync(
                "UPDATE `character` SET level = @Level, exp = @Exp, stat_str = @S0, stat_spr = @S1, stat_vit = @S2, stat_dex = @S3, stat_pat = @S4, " +
                "stat_reset_used = @Sr, passive_reset_used = @Pr WHERE char_id = @cid",
                new { plan.Level, plan.Exp, S0 = plan.Stats[0], S1 = plan.Stats[1], S2 = plan.Stats[2], S3 = plan.Stats[3], S4 = plan.Stats[4],
                      Sr = plan.StatResetUsed, Pr = plan.PassiveResetUsed, cid }, tx);

            var parts = new List<string> { $"{r.Name} 레벨 {r.Level}→{plan.Level} · 경험치 {r.Exp:N0}→{plan.Exp:N0}" };
            parts.Add(plan.StatsReset ? $"스탯 초기화 {string.Join("/", stats)}→{string.Join("/", plan.Stats)}" : "스탯 그대로");
            parts.Add(plan.PassivesReset ? $"스킬트리 초기화({plan.PassiveWhy}" + (stripped > 0 ? $", 요괴병기 스킬 {stripped}개 이전 단계" : "") + ")" : "스킬트리 그대로");
            parts.Add($"초기화 쓴 횟수 능력치 {r.StatResetUsed}→{plan.StatResetUsed} · 스킬트리 {r.PassiveResetUsed}→{plan.PassiveResetUsed}");
            // 새 레벨로는 받을 수 없는 퀘스트 되돌리기 + 보상 아이템 회수 (12-04 사용자 지시 — 같은 트랜잭션, GameWorld.QuestLevelFix.cs · 전체 목록은 게임 로그)
            parts.Add("퀘스트 " + await QuestLevelFixDb(c, tx, cid, r.Name ?? "", plan.Level, cmd.CmdId, reason));
            // 가진 요괴병기도 새 레벨에 맞게 내리기 (12-05 사용자 결정 — 12-04 에 놓친 것, GameWorld.ArmLevelAdjust.cs · WeaponLevelAdjustRules)
            parts.Add("요괴병기 " + await ArmLevelAdjustDb(c, tx, cid, r.Name ?? "", plan.Level, reason));
            var msgAll = string.Join(" · ", parts);
            _log.LogInformation("레벨 조정 ({Reason}): {Summary}", reason, msgAll);
            return new WorkResult(true, msgAll);
        });
    }
}
