using Dapper;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// 요괴병기 스킬 트리 (원작). 근거 01.Rebuild/03.원작_동작_분석/21-요괴병기_스킬트리.md
/// - 배우기: 원작 0xFD7(요괴병기 칸·스킬 칸·스킬) → 결과 0xFD8 (중국판 exe 0x591310, 결과 코드 = SkillTreeResult)
/// - 대상: 데리고 다니는 3칸(장비 칸 0 활성·3·4 대기) — 원작 창은 속성 창(G) 탭 Slot1~3 의 요괴병기 트리를 보여 줌
/// - 선행 캐릭터 스킬(무기형태 최종 마스터리 80X170001) = character_skill 에 그 번호가 있는지. 리메이크엔 캐릭터 패시브 트리(U)가 아직 없어
///   지금은 아무도 없음 → 3Lv 는 원작 결과 −27 "해당 마스터리가 습득되지 않았습니다" (결정 필요 — 21 문서 §8)
/// - 초기화: 원작 아이템 「요괴병기 스킬의 재계약」(240000003) 한 개 → 활성 요괴병기만 (s_01411)
/// </summary>
public sealed partial class GameWorld
{
    static readonly int[] CarriedSlots = { BagPlanner.EquipWeapon, BagPlanner.WeaponWait1, BagPlanner.WeaponWait2 };

    static void ArmSkillResultTo(Player p, SkillTreeResult r, long uid = 0, byte slot = 0, int skill = 0) =>
        p.Session.Send(new S2C_ArmSkillResult { Result = (sbyte)r, ItemUid = uid, Slot = slot, SkillId = skill });

    void OnArmSkillLearn(Player p, C2S_ArmSkillLearn m)
    {
        if (p.Dead) { ArmSkillResultTo(p, SkillTreeResult.Dead, m.ItemUid, m.Slot, m.SkillId); return; }
        if (p.InvBusy) { ArmSkillResultTo(p, SkillTreeResult.Busy, m.ItemUid, m.Slot, m.SkillId); return; }
        if (!p.Items.TryGetValue(m.ItemUid, out var w) || w.Container != 1 || Array.IndexOf(CarriedSlots, (int)w.Slot) < 0
            || !_data.Items.TryGetValue(w.ItemId, out var def) || def.Type != ItemType.Weapon)
        { ArmSkillResultTo(p, SkillTreeResult.BadWeaponSlot, m.ItemUid, m.Slot, m.SkillId); return; }

        int lv = WeaponExpRules.LevelOf(_data, w.ItemId, w.ArmLevel);
        var r = SkillTreeRules.Check(_data, w.ItemId, lv, w.ArmSkills, m.Slot, m.SkillId, id => p.Skills.Contains(id), out var node);
        if (r != SkillTreeResult.Ok)
        {
            _log.LogInformation("요괴병기 스킬 배우기 거부: {Name} {Weapon} 칸 {Slot} 스킬 {Skill} → {Why}", p.Name, w.ItemId, m.Slot + 1, m.SkillId, SkillTreeReason(r));
            ArmSkillResultTo(p, r, m.ItemUid, m.Slot, m.SkillId);
            return;
        }

        var learned = SkillTreeRules.Learn(w.ArmSkills, m.Slot, m.SkillId);
        string? enc = SkillTreeRules.Encode(learned);
        long uid = w.Uid, charId = p.CharId;
        int itemId = w.ItemId;
        p.InvBusy = true;
        RunDb(p, "요괴병기 스킬 배우기", async (c, tx) =>
        {
            int n = await c.ExecuteAsync("UPDATE character_item SET arm_skills = @enc WHERE item_uid = @uid AND char_id = @charId AND item_id = @itemId",
                new { enc, uid, charId, itemId }, tx);
            if (n != 1) throw new InvalidOperationException($"스킬을 저장할 요괴병기 행 없음 ({uid})");
            return null;
        },
        (ok, _) =>
        {
            p.InvBusy = false;
            if (!ok) { ArmSkillResultTo(p, SkillTreeResult.DbError, uid, m.Slot, m.SkillId); return; }
            if (!p.Items.TryGetValue(uid, out var item)) { _log.LogError("요괴병기 스킬 배우기: DB 는 바뀌었는데 메모리에 아이템 {Uid} 없음", uid); return; }
            item.ArmSkills = learned;
            int left = SkillTreeRules.Remaining(_data, item.ItemId, lv, learned);
            _log.LogInformation("요괴병기 스킬 배움: {Name} {Weapon} 칸 {Slot} → {Skill} (소모 {Cost}, 남은 포인트 {Left})", p.Name, item.ItemId, m.Slot + 1, m.SkillId, node!.Cost, left);
            p.Session.Send(new S2C_ArmSkillResult
            {
                Result = (sbyte)SkillTreeResult.Ok, ItemUid = uid, Slot = m.Slot, SkillId = m.SkillId, Points = (short)left, ArmSkills = learned,
            });
        });
    }

    void OnArmSkillReset(Player p, C2S_ArmSkillReset m)
    {
        if (p.Dead) { ArmSkillResultTo(p, SkillTreeResult.Dead); return; }
        if (p.InvBusy) { ArmSkillResultTo(p, SkillTreeResult.Busy); return; }
        if (!p.Items.TryGetValue(m.ItemUid, out var ticket) || ticket.Container != 0 || ticket.ItemId != SkillTreeRules.ResetItemId)
        { ArmSkillResultTo(p, SkillTreeResult.NoResetItem); return; }
        var w = p.EquippedAt(BagPlanner.EquipWeapon);
        if (w == null) { ArmSkillResultTo(p, SkillTreeResult.BadWeaponSlot); return; }

        long tUid = ticket.Uid, wUid = w.Uid, charId = p.CharId;
        int left = ticket.Count - 1, ticketId = ticket.ItemId;
        p.InvBusy = true;
        RunDb(p, "요괴병기 스킬 트리 초기화", async (c, tx) =>
        {
            if (left <= 0) await c.ExecuteAsync("DELETE FROM character_item WHERE item_uid = @tUid AND char_id = @charId", new { tUid, charId }, tx);
            else await c.ExecuteAsync("UPDATE character_item SET count = @left WHERE item_uid = @tUid AND char_id = @charId", new { left, tUid, charId }, tx);
            await InsertLog(c, tx, charId, tUid, ticketId, -1, 15, wUid);
            await c.ExecuteAsync("UPDATE character_item SET arm_skills = NULL WHERE item_uid = @wUid AND char_id = @charId", new { wUid, charId }, tx);
            return null;
        },
        (ok, _) =>
        {
            p.InvBusy = false;
            if (!ok) { ArmSkillResultTo(p, SkillTreeResult.DbError); return; }
            var delta = new S2C_InventoryDelta { Reason = InventoryReason.Use };
            if (left <= 0) { p.Items.Remove(tUid); delta.Removed.Add(tUid); }
            else if (p.Items.TryGetValue(tUid, out var t)) { t.Count = left; delta.Changed.Add(t.ToInfo()); }
            p.Session.Send(delta);
            if (!p.Items.TryGetValue(wUid, out var item)) { _log.LogError("스킬 트리 초기화: 메모리에 요괴병기 {Uid} 없음", wUid); return; }
            item.ArmSkills = Array.Empty<int>();
            int lv = WeaponExpRules.LevelOf(_data, item.ItemId, item.ArmLevel);
            _log.LogInformation("요괴병기 스킬 트리 초기화: {Name} {Weapon}", p.Name, item.ItemId);
            p.Session.Send(new S2C_ArmSkillResult
            {
                Result = (sbyte)SkillTreeResult.Ok, Reset = true, ItemUid = wUid, Points = (short)SkillTreeRules.PointsTotal(lv),
            });
        });
    }

    /// <summary>로그용 한글 사유 (원작 문구)</summary>
    static string SkillTreeReason(SkillTreeResult r) => r switch
    {
        SkillTreeResult.SystemError => "요괴병기 스킬 시스템 에러",
        SkillTreeResult.BadWeaponSlot => "잘못된 요괴병기 슬롯",
        SkillTreeResult.LowLevel => "요괴병기 레벨 부족",
        SkillTreeResult.BadSkill => "잘못된 스킬번호 (그 칸 트리에 없음)",
        SkillTreeResult.NoTree => "그 스킬 칸에 트리 없음",
        SkillTreeResult.Undefined => "정의되지 않은 스킬",
        SkillTreeResult.AlreadyHave => "이미 등록된 스킬",
        SkillTreeResult.NoPoints => "포인트 부족",
        SkillTreeResult.CannotUpgrade => "선행 스킬이 아님 (업그레이드 불가)",
        SkillTreeResult.NoMastery => "무기형태 최종 마스터리(캐릭터 스킬) 없음",
        SkillTreeResult.Busy => "다른 가방 작업 중",
        SkillTreeResult.DbError => "DB 저장 실패",
        SkillTreeResult.NoResetItem => "초기화 아이템 없음",
        SkillTreeResult.Dead => "사망 중",
        _ => "성공",
    };

    /// <summary>활성 요괴병기의 지금 스킬 8칸 (배운 스킬 + 기본)</summary>
    int[] ActiveWeaponSkills(Player p)
    {
        // 무기 = p.WeaponItemId (장비 칸 0 과 같음 — 테스트 DebugSetWeapon 도 이 값만 바꿈). 배운 스킬은 그 칸 아이템이 같은 요괴병기일 때만
        var w = p.EquippedAt(BagPlanner.EquipWeapon);
        return SkillTreeRules.Effective(_data, p.WeaponItemId, w != null && w.ItemId == p.WeaponItemId ? w.ArmSkills : null);
    }
}
