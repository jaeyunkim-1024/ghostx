using System.Runtime.CompilerServices;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// GitHub #23 · 게시판 #61 (2026-12-02): 요괴병기 형태 전환 — 이도 「이도류합체/해제」(활 형태) · 대검 「건슬링거」(총 형태).
/// 원작 (중국판 hmzy.exe): 형태 = 요괴병기 상태 1(보통 합체) ↔ 3(이도) · 5(대검), 내 클라가 상태를 서버로 보냄(0x484ac0) · 맵을 옮겨도 서버 상태로 다시 그림(0x432090 갈래 3 · 5).
/// 형태에 따라 쓸 수 있는 스킬이 갈림(보통 ↔ 형태 전용) — Shared WeaponFormRules. 예전엔 형태 전환 · 형태 전용 스킬을 모두 거절해 레드윙 · 매그넘 등 13종의 스킬 일부를 못 썼음.
/// 알림 = 기존 S2C_SkillCast(형태 전환 스킬 번호, TargetId = WeaponFormRules.Cast*) — 프로토콜 모양 그대로.
/// 형태는 합체(Tab) 할 때마다 보통으로 시작(원작 tran_arm → 상태 1, 0x41d588), 해제하면 끝. 무기를 바꾸려면 해제가 먼저라(GameWorld.Items 교체 검사) 무기 번호도 같이 봄.
/// </summary>
public sealed partial class GameWorld
{
    sealed class WeaponFormState { public int WeaponItemId; }

    /// <summary>형태 중인 플레이어 → 그때 무기 번호 (Player 개체가 없어지면 같이 사라짐 — 재접속은 새 개체라 보통 형태)</summary>
    readonly ConditionalWeakTable<Player, WeaponFormState> _weaponForm = new();

    bool InWeaponForm(Player p) =>
        p.Armed && _weaponForm.TryGetValue(p, out var s) && s.WeaponItemId == p.WeaponItemId && WeaponFormRules.HasForms(p.FamilyId);

    /// <summary>합체 · 해제 (SetArmed) — 원작 합체 = 상태 1(보통)에서 시작, 해제 = 형태 끝</summary>
    void ResetWeaponForm(Player p) => _weaponForm.Remove(p);

    /// <summary>
    /// 형태 전환 스킬 (form 9). 이미 OnUseSkill 이 합체 · 칸 · 습득 레벨 · 점프 · 사다리 검사를 했음. 쿨타임 · GP 는 skills.csv (원작 skill.csv 값).
    /// 판정 · 타격 없음. 성공하면 같은 방 모두에게 S2C_SkillCast(TargetId = CastOn / CastOff)
    /// </summary>
    void OnWeaponFormChange(Player p, C2S_UseSkill u, SkillDef sk, DateTime now)
    {
        if (!WeaponFormRules.HasForms(p.FamilyId) || sk.Id / 100000000 != p.FamilyId)
        {
            _log.LogError("형태 전환 거절: {Name} (캐릭터 {Char}) 계열 {Family} 요괴병기 {Weapon} 에 맞지 않는 형태 전환 스킬 {Skill} (weapon_skills.csv 확인)",
                p.Name, p.CharId, p.FamilyId, p.WeaponItemId, sk.Id);
            Fail(p, u, SkillFailReason.NoSkill);
            return;
        }
        var cooldown = PassiveTreeRules.Cooldown(sk.Cooldown, p.PassiveBonus);
        int mpCost = PassiveTreeRules.MpCost(sk.Mp, p.PassiveBonus);
        if (p.NextSkillAt.TryGetValue(sk.Id, out var next) && now < next.AddMilliseconds(-100)) { Fail(p, u, SkillFailReason.Cooldown); return; }
        if (p.Mp < mpCost) { Fail(p, u, SkillFailReason.NoMp); return; }
        p.NextSkillAt[sk.Id] = now.AddSeconds(cooldown);
        if (mpCost > 0) { p.Mp -= mpCost; SendSelfStats(p); }
        p.Dir = (short)(((u.Dir % 360) + 360) % 360);
        p.LastCombatAt = now;
        bool on = !InWeaponForm(p);
        if (on) _weaponForm.AddOrUpdate(p, new WeaponFormState { WeaponItemId = p.WeaponItemId });
        else _weaponForm.Remove(p);
        p.Room.Broadcast(new S2C_SkillCast { CasterId = p.CharId, SkillId = sk.Id, TargetId = on ? WeaponFormRules.CastOn : WeaponFormRules.CastOff, Dir = p.Dir, X = p.X, Z = p.Z });
    }

    /// <summary>
    /// 맵 도착(C2S_MapReady) — 원작은 맵을 옮겨도 요괴병기 상태(형태)를 서버 값으로 다시 그림(0x432090 갈래 3 · 5). 리메이크 클라는 맵마다 캐릭터를 새로 만듦 →
    /// 나에게 내 형태(켜짐 · 꺼짐) + 같은 방의 형태 중인 사람들, 방 사람들에게 내 형태(켜짐일 때만)를 동작 없이 맞춤(Sync*)
    /// </summary>
    void WeaponFormOnMapReady(Player p)
    {
        if (p.Room == null) return;
        int skill = p.FamilyId == WeaponFormRules.FamilyGreat ? WeaponFormRules.Gunslinger : WeaponFormRules.DualCombine;
        bool mine = InWeaponForm(p);
        if (WeaponFormRules.HasForms(p.FamilyId))
            p.Session.Send(new S2C_SkillCast { CasterId = p.CharId, SkillId = skill, TargetId = mine ? WeaponFormRules.SyncOn : WeaponFormRules.SyncOff, Dir = p.Dir, X = p.X, Z = p.Z });
        if (mine) p.Room.Broadcast(new S2C_SkillCast { CasterId = p.CharId, SkillId = skill, TargetId = WeaponFormRules.SyncOn, Dir = p.Dir, X = p.X, Z = p.Z }, except: p);
        foreach (var o in p.Room.Players)
        {
            if (o == p || !InWeaponForm(o)) continue;
            int os = o.FamilyId == WeaponFormRules.FamilyGreat ? WeaponFormRules.Gunslinger : WeaponFormRules.DualCombine;
            p.Session.Send(new S2C_SkillCast { CasterId = o.CharId, SkillId = os, TargetId = WeaponFormRules.SyncOn, Dir = o.Dir, X = o.X, Z = o.Z });
        }
    }
}
