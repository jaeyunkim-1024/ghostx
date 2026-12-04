using Dapper;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;
using MySqlConnector;

namespace GhostX.GameServer.World;

/// <summary>
/// server_command CHAR_ARM_LEVEL_ADJUST {reason?} — 캐릭터가 가진 요괴병기(장비 · 가방 · 창고) 레벨을 지금 캐릭터 레벨에 맞게 내리기
/// (2026-12-05 사용자 결정 — 12-04 캐릭터 레벨을 내릴 때 놓친 요괴병기 레벨, 미션별_적정_레벨.md §8 · migration 039).
/// 규칙 = Shared WeaponLevelAdjustRules. CHAR_LEVEL_ADJUST 도 같은 트랜잭션에서 이걸 부름(앞으로 캐릭터 레벨을 내리면 요괴병기도 같이).
/// DB 만 바꾸므로 접속 중이면 먼저 접속을 끊고(끊을 때 저장이 먼저 들어감) 나간 뒤 처리. 내릴 게 없으면 완료(바꾼 것 없음)로 기록.
/// </summary>
public sealed partial class GameWorld
{
    sealed class ArmAdjRowDb
    {
        public long ItemUid { get; set; }
        public int ItemId { get; set; }
        public int Container { get; set; }
        public int Slot { get; set; }
        public int ArmLevel { get; set; }
        public long ArmExp { get; set; }
        public string? ArmSkills { get; set; }
    }

    void CmdArmLevelAdjust(ServerCommandRow cmd, TaskCompletionSource<bool> done) => CmdArmLevelAdjust(cmd, done, 0);

    void CmdArmLevelAdjust(ServerCommandRow cmd, TaskCompletionSource<bool> done, int tries)
    {
        var cid = CharIdOf(cmd);
        string reason = "요괴병기 레벨 조정";
        if (!string.IsNullOrWhiteSpace(cmd.Payload)) reason = Str(Payload(cmd), "reason") ?? reason;

        if (_players.TryGetValue(cid, out var p))
        {
            if (tries >= LevelAdjustRetryMax)
            {
                _log.LogError("요괴병기 레벨 조정 명령 {Id}: {Name} 이(가) {Tries}번 기다려도 접속이 안 끊김 — 실패로 기록", cmd.CmdId, p.Name, tries);
                Finish(cmd, done, false, "접속이 끊기지 않아 처리 못 함 (다시 넣을 것)");
                return;
            }
            if (tries == 0)
            {
                _log.LogInformation("요괴병기 레벨 조정 명령 {Id}: {Name} 접속 중 — 접속을 끊고 처리 ({Reason})", cmd.CmdId, p.Name, reason);
                p.Session.Kick(KickReason.Admin, "요괴병기 레벨 조정을 위해 접속이 종료됐습니다. 다시 접속해 주세요.");
            }
            Schedule(TimeSpan.FromSeconds(1), () => CmdArmLevelAdjust(cmd, done, tries + 1));
            return;
        }

        Finish(cmd, done, true, "", async (c, tx) =>
        {
            var r = await c.QuerySingleOrDefaultAsync<LevelRowDb>(
                "SELECT name AS Name, level AS Level FROM `character` WHERE char_id = @cid AND deleted_at IS NULL FOR UPDATE", new { cid }, tx);
            if (r == null) return new WorkResult(false, "캐릭터를 찾을 수 없습니다.");
            var summary = await ArmLevelAdjustDb(c, tx, cid, r.Name ?? "", r.Level, reason);
            return new WorkResult(true, $"{r.Name} Lv{r.Level} — 요괴병기 {summary}");
        });
    }

    /// <summary>
    /// 가진 요괴병기 전부에 WeaponLevelAdjustRules 적용 (같은 트랜잭션). 캐릭터는 접속 중이 아니어야 함(부르는 쪽이 끊은 뒤).
    /// 돌려주는 값 = server_command.result 용 요약 (바뀐 요괴병기마다 「이름 Lv 전→후」), 게임 로그에도 같은 내용.
    /// </summary>
    async Task<string> ArmLevelAdjustDb(MySqlConnection c, MySqlTransaction tx, long cid, string name, int charLevel, string reason)
    {
        var rows = await c.QueryAsync<ArmAdjRowDb>(
            "SELECT item_uid AS ItemUid, item_id AS ItemId, container AS Container, slot AS Slot, arm_level AS ArmLevel, arm_exp AS ArmExp, arm_skills AS ArmSkills " +
            "FROM character_item WHERE char_id = @cid FOR UPDATE", new { cid }, tx);
        var parts = new List<string>();
        foreach (var a in rows)
        {
            if (!_data.Items.TryGetValue(a.ItemId, out var idef) || idef.Type != ItemType.Weapon) continue;
            if (!_data.WeaponLevels.ContainsKey(a.ItemId))
            {
                _log.LogError("요괴병기 레벨 조정 {Name}: {ItemId} 가 weapon_levels.csv 에 없음 — 건너뜀 (데이터 확인 필요)", name, a.ItemId);
                parts.Add($"{a.ItemId} 표 없음(건너뜀)");
                continue;
            }
            var learned = SkillTreeRules.Decode(a.ArmSkills, out var err);
            if (err != null)
            {
                _log.LogError("요괴병기 레벨 조정 {Name}: 요괴병기 {Uid} 스킬 읽기 오류 — {Err} (건너뜀)", name, a.ItemUid, err);
                parts.Add($"{idef.Name} 스킬 읽기 오류(건너뜀)");
                continue;
            }
            bool carried = WeaponLevelAdjustRules.IsCarrySlot(a.Container, a.Slot);
            var plan = WeaponLevelAdjustRules.Make(_data, charLevel, a.ItemId, a.ArmLevel, a.ArmExp, carried, learned);
            if (plan == null) continue;
            string? enc = plan.SkillsReset ? null : a.ArmSkills;
            await c.ExecuteAsync("UPDATE character_item SET arm_level = @lv, arm_exp = @exp, arm_skills = @enc WHERE item_uid = @uid AND char_id = @cid",
                new { lv = (short)plan.Level, exp = plan.Exp, enc, uid = a.ItemUid, cid }, tx);
            var line = $"{idef.Name}({(carried ? "칸" : "보관")}) Lv{plan.FromLevel}→{plan.Level} · 경험치 {a.ArmExp:N0}→{plan.Exp:N0}"
                       + (plan.SkillsReset ? $" · 스킬트리 초기화({plan.SkillWhy})" : "");
            parts.Add(line);
            _log.LogInformation("요괴병기 레벨 조정 ({Reason}): {Name} Lv{Level} — {Line}", reason, name, charLevel, line);
        }
        return parts.Count == 0 ? "바꾼 것 없음" : string.Join(" / ", parts);
    }
}
