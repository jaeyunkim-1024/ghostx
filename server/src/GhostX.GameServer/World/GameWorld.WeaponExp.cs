using Dapper;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// 요괴병기 경험치·레벨 (원작). 근거 01.Rebuild/03.원작_동작_분석/16-요괴병기_경험치_레벨.md
/// - 처치하면 경험치를 받은 사람마다 자기 활성 칸(장비 칸 0) 요괴병기가 같은 양을 받음 (원작 0x59de20 → 활성 칸 0x484aa0, 양은 서버 값 — 추정)
/// - 대기 칸(3·4)·가방의 요괴병기는 받지 않음. 활성 칸이 비어 있으면 아무 일 없음 (원작도 칸 &lt; 0 이면 무시)
/// - 레벨업: weapon_exp.csv, 최고 52. 레벨이 오르면 공격력 배율·스킬 개방이 바뀌므로 스탯을 다시 계산
/// - 저장: 받을 때마다 그 아이템 행 arm_level·arm_exp 를 DB 작업 큐로 (아이템 행이라 캐릭터 주기 저장과 별개, 잃지 않음)
/// </summary>
public sealed partial class GameWorld
{
    /// <summary>활성 칸 요괴병기 레벨 (없으면 1 — 공격 배율 없음, 스킬은 어차피 못 씀)</summary>
    int ActiveWeaponLevel(Player p)
    {
        var w = p.EquippedAt(BagPlanner.EquipWeapon);
        return w == null ? 1 : WeaponExpRules.LevelOf(_data, w.ItemId, w.ArmLevel);
    }

    /// <summary>경험치 × 운영 배율 (반올림, 원래 값이 1 이상이고 배율 &gt; 0 이면 최소 1 — 배율 0 이면 0)</summary>
    static long ScaleExp(long exp, float mult)
    {
        if (exp <= 0 || mult <= 0f) return 0;
        return Math.Max(1L, (long)Math.Round(exp * (double)mult, MidpointRounding.AwayFromZero));
    }

    static int ScaleExp(int exp, float mult) => (int)Math.Min(int.MaxValue, ScaleExp((long)exp, mult));

    void GrantWeaponExp(Player p, Monster m, int amount)
    {
        amount = ScaleExp(amount, Settings.ArmExpMult);   // 운영값 arm.exp.mult (12-05 — 처치 경험치 × exp.mult 다음에 곱함)
        if (amount <= 0) return;
        var w = p.EquippedAt(BagPlanner.EquipWeapon);
        if (w == null) return;
        if (!_data.WeaponLevels.ContainsKey(w.ItemId))
        {
            _log.LogError("요괴병기 경험치: {ItemId} 가 weapon_levels.csv 에 없음 — 데이터 확인 필요 (경험치 안 줌)", w.ItemId);
            return;
        }
        int fromLv = WeaponExpRules.LevelOf(_data, w.ItemId, w.ArmLevel);
        long fromExp = w.ArmLevel > 0 ? w.ArmExp : 0;
        long fromNeed = Math.Max(0, _data.WeaponExpToNext(fromLv));
        var g = WeaponExpRules.Add(_data, fromLv, fromExp, amount);
        if (g.Added <= 0) return;   // 최고 레벨 — 원작 NEXT "-" (더 쌓이지 않음, 구슬도 안 띄움 — 추정)

        w.ArmLevel = (short)g.Level;
        w.ArmExp = g.Exp;
        SaveWeaponExp(p, w);
        p.Session.Send(new S2C_WeaponExp
        {
            ItemUid = w.Uid, WeaponItemId = w.ItemId, Amount = amount, MonsterEntityId = m.EntityId,
            FromLevel = (short)fromLv, FromExp = fromExp, FromNeed = fromNeed,
            Level = (short)g.Level, Exp = g.Exp, Need = Math.Max(0, _data.WeaponExpToNext(g.Level)),
        });
        if (g.LevelsGained > 0)
        {
            _log.LogInformation("요괴병기 레벨업: {Name} 의 {Weapon} Lv{From} → Lv{To}", p.Name, w.ItemId, fromLv, g.Level);
            ApplyStats(p, EquippedIds(p));   // 공격력 배율 (14L+86)/100 · 스킬 개방 레벨
            SendSelfStats(p);
        }
    }

    void SaveWeaponExp(Player p, InvItem w)
    {
        long uid = w.Uid, charId = p.CharId;
        int lv = w.ArmLevel; long exp = w.ArmExp;
        _save.Enqueue(new SaveWorker.DbJob(charId, "요괴병기 경험치 저장", async (c, tx) =>
        {
            await c.ExecuteAsync("UPDATE character_item SET arm_level = @lv, arm_exp = @exp WHERE item_uid = @uid AND char_id = @charId",
                new { lv, exp, uid, charId }, tx);
            return null;
        }, (ok, _) => { if (!ok) _log.LogError("요괴병기 경험치 저장 실패 (캐릭터 {Char}, 아이템 {Uid})", charId, uid); }));
    }

    // ------------------------------------------------------------------ 진화

    static void EvolveResultTo(Player p, EvolveResult r, long uid = 0, int from = 0, int to = 0) =>
        p.Session.Send(new S2C_EvolveResult { Result = r, ItemUid = uid, FromItemId = from, ToItemId = to });

    /// <summary>
    /// 원작 진화 (단추 → 0x101b). 활성 칸 요괴병기가 진화 레벨이면 같은 아이템 행의 item_id 를 진화 결과로 바꿈 —
    /// 레벨·경험치는 그대로 (진화 레벨 = 진화 후 병기의 원작 level 이라 레벨이 이어짐). item_log reason 10 = 진화 (−1 / +1)
    /// </summary>
    void OnEvolveWeapon(Player p)
    {
        if (p.Dead) { EvolveResultTo(p, EvolveResult.Dead); return; }
        if (p.InvBusy) { EvolveResultTo(p, EvolveResult.Busy); return; }
        var w = p.EquippedAt(BagPlanner.EquipWeapon);
        if (w == null) { EvolveResultTo(p, EvolveResult.NoWeapon); return; }
        int lv = WeaponExpRules.LevelOf(_data, w.ItemId, w.ArmLevel);
        int to = WeaponExpRules.EvolveTarget(_data, w.ItemId, lv);
        if (to == 0) { EvolveResultTo(p, EvolveResult.NotEvolvable, w.Uid, w.ItemId); return; }

        long uid = w.Uid, charId = p.CharId;
        int from = w.ItemId; short armLv = (short)lv; long armExp = w.ArmLevel > 0 ? w.ArmExp : 0;
        // 스킬 트리로 배운 스킬: 진화 후 같은 칸 트리에 있으면 그대로, 없으면 그 칸은 기본으로 (원작 처리 자료 없음 — 추정, 21 문서 §7)
        var armSkills = SkillTreeRules.CarryOver(_data, to, w.ArmSkills, out var droppedSkills) ?? Array.Empty<int>();
        string? armSkillsEnc = SkillTreeRules.Encode(armSkills);
        p.InvBusy = true;
        // 진화가 판정된 순간부터 서버가 바로 보호 (사용자 지정 2026-11-30 「진화할 때 맞아 죽음」 — 클라 알림을 기다리지 않음):
        // DB 처리 + 진화 장면 21초 + 여유. 실패 답장이면 바로 풂, 장면이 끝나면 클라 알림(−1 끝)으로 풂
        SafeServerStart(p, SafeStateRules.EvolveSceneId, SafeStateRules.EvolveSceneSeconds + SafeStateRules.SceneSlackSeconds);
        RunDb(p, "요괴병기 진화", async (c, tx) =>
        {
            int n = await c.ExecuteAsync("UPDATE character_item SET item_id = @to, arm_level = @armLv, arm_exp = @armExp, arm_skills = @armSkillsEnc WHERE item_uid = @uid AND char_id = @charId AND item_id = @from",
                new { to, armLv, armExp, armSkillsEnc, uid, charId, from }, tx);
            if (n != 1) throw new InvalidOperationException($"진화할 아이템 행 없음 ({uid})");
            await InsertLog(c, tx, charId, uid, from, -1, 10, null);
            await InsertLog(c, tx, charId, uid, to, 1, 10, null);
            return null;
        },
        (ok, _) =>
        {
            p.InvBusy = false;
            if (!ok) { SafeServerEnd(p, SafeStateRules.EvolveSceneId, "진화 실패(DB)"); EvolveResultTo(p, EvolveResult.DbError, uid, from); return; }
            if (!p.Items.TryGetValue(uid, out var item)) { _log.LogError("진화: DB 는 바뀌었는데 메모리에 아이템 {Uid} 없음", uid); return; }
            item.ItemId = to; item.ArmLevel = armLv; item.ArmExp = armExp; item.ArmSkills = armSkills;
            _log.LogInformation("요괴병기 진화: {Name} {From} → {To} (Lv{Lv})", p.Name, from, to, armLv);
            if (droppedSkills.Count > 0)
                _log.LogInformation("요괴병기 진화: 새 트리에 없는 배운 스킬 {Skills} 은 기본으로 되돌림 (포인트 돌려받음)", string.Join(",", droppedSkills));
            var delta = new S2C_InventoryDelta { Reason = InventoryReason.Equip };
            delta.Changed.Add(item.ToInfo());
            AfterEquipmentChange(p, delta);   // 스탯·계열·외형(EquipChanged) 다시
            SceneGrant(p, "요괴병기 진화 성공");   // 진화 장면(21초) 보호 인정 (GameWorld.SafeState.cs, 사용자 지정 2026-11-30)
            EvolveResultTo(p, EvolveResult.Ok, uid, from, to);
        });
    }

    // ------------------------------------------------------------------ 테스트용

    internal (int Level, long Exp) DebugWeaponExp(long charId)
    {
        var p = _players[charId];
        var w = p.EquippedAt(BagPlanner.EquipWeapon);
        return w == null ? (0, 0) : (WeaponExpRules.LevelOf(_data, w.ItemId, w.ArmLevel), w.ArmLevel > 0 ? w.ArmExp : 0);
    }

    internal float DebugAtk(long charId) => _players[charId].Stats.Atk;

    internal void DebugSetWeaponLevel(long charId, short level, long exp)
    {
        var w = _players[charId].EquippedAt(BagPlanner.EquipWeapon);
        if (w != null) { w.ArmLevel = level; w.ArmExp = exp; }
    }
}
