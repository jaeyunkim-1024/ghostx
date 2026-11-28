using Dapper;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// 캐릭터 패시브 트리 (원작 U 키 · passive_skill_tree.xml). 근거 01.Rebuild/03.원작_동작_분석/29-캐릭터_패시브_트리.md
/// - 저장: character_skill 에 지금 레벨의 효과 번호(passiveskillmap) 한 줄 — 원작 0xd48 이 번호 목록을 보내는 것과 같음.
///   메모리 Player.Skills 에는 1레벨~지금 레벨 번호를 모두 넣어 요괴병기 스킬 트리 3Lv 의 REQPASSKILL(80X170001) 검사가 그대로 맞음
/// - 찍기: 원작 0xd4b(다음 레벨 효과 번호) → 성공 S2C_PassiveInfo(0xd48) · 실패 S2C_PassiveResult(0xd4c −1~−7)
/// - 초기화: 원작 아이템 「스킬의 재계약」(240000002) 한 개 → 패시브 전부 지움 + 가진 요괴병기 스킬 중 마스터리가 필요한 것은 이전 단계로 (s_01410)
/// - 효과: PassiveTreeRules.Apply(스탯) · MpCost · Cooldown · WeaponExp · GpAbsorb (GameWorld.Combat.cs 에서 부름)
/// </summary>
public sealed partial class GameWorld
{
    /// <summary>item_log.reason 16 = 캐릭터 스킬 트리 초기화 (스킬의 재계약 −1, migration 011 주석)</summary>
    const int PassiveResetLogReason = 16;

    /// <summary>접속 때 (OnJoin, 스탯 계산 전): character_skill 의 효과 번호 → 패시브 레벨 → 낮은 레벨 번호도 Skills 에, 효과 합 · 스킬트리 초기화 쓴 횟수</summary>
    void InitPassives(Player p, S2C_AuthResult auth, Player? old)
    {
        // 중복 접속으로 이어받으면 메모리 값 (DB 와 같거나 더 최신)
        p.PassiveResetUsed = old?.PassiveResetUsed ?? auth.Equip?.PassiveResetUsed ?? 0;
        p.Passives.Clear();
        foreach (var kv in PassiveTreeRules.LevelsFromSkills(_data, p.Skills, msg => _log.LogError("캐릭터 패시브 읽기 {Name}: {Msg}", p.Name, msg)))
            p.Passives[kv.Key] = kv.Value;
        foreach (var id in PassiveTreeRules.MapIdsUpTo(_data, p.Passives)) p.Skills.Add(id);
        p.PassiveBonus = PassiveTreeRules.Bonus(_data, p.Passives);
    }

    void SendPassiveInfo(Player p, PassiveInfoReason reason) => p.Session.Send(new S2C_PassiveInfo
    {
        Remaining = (short)PassiveTreeRules.Remaining(_data, p.Level, p.Passives),
        Used = (short)PassiveTreeRules.Spent(_data, p.Passives),
        MapIds = PassiveTreeRules.CurrentMapIds(_data, p.Passives),
        Reason = (byte)reason,
        ResetsLeft = (short)PassiveResetsLeft(p),
    });

    /// <summary>정보 창 [스킬트리초기화] 남은 횟수 (운영값 stat.passive_reset_* — CS 는 운영값 덮어쓴 char_stats)</summary>
    int PassiveResetsLeft(Player p) => PassiveTreeRules.ResetsLeft(CS, p.Level, p.PassiveResetUsed);

    static void PassiveResultTo(Player p, PassiveResult r, int mapId = 0) =>
        p.Session.Send(new S2C_PassiveResult { Result = (sbyte)r, MapId = mapId });

    bool OnPassiveMessage(Player p, object msg)
    {
        switch (msg)
        {
            case C2S_PassiveLearn m: OnPassiveLearn(p, m); return true;
            case C2S_PassiveReset m: OnPassiveReset(p, m); return true;
            default: return false;
        }
    }

    /// <summary>기본 공격이 맞았을 때 — 효과 14 요력흡수: 확률(원작 값 2·5·10%)로 GP + 1 (설명 20·40·60% 와 다름, 결정 필요)</summary>
    void PassiveOnBasicHit(Player p)
    {
        if (p.Mp >= p.MaxMp) return;
        int gain = PassiveTreeRules.GpAbsorb(p.PassiveBonus, _rng);
        if (gain <= 0) return;
        p.Mp = Math.Min(p.MaxMp, p.Mp + gain);
        SendSelfStats(p);
    }

    /// <summary>효과가 바뀌면 스탯 다시 (ATK·치명 배율)</summary>
    void RefreshPassiveBonus(Player p)
    {
        p.PassiveBonus = PassiveTreeRules.Bonus(_data, p.Passives);
        RefreshEquipment(p);
        SendSelfStats(p);
    }

    void OnPassiveLearn(Player p, C2S_PassiveLearn m)
    {
        if (p.Dead) { PassiveResultTo(p, PassiveResult.Dead, m.MapId); return; }
        if (p.InvBusy) { PassiveResultTo(p, PassiveResult.Busy, m.MapId); return; }
        var r = PassiveTreeRules.Check(_data, p.Level, p.Passives, m.MapId, out var def, out int lv);
        if (r != PassiveResult.Ok)
        {
            _log.LogInformation("캐릭터 패시브 찍기 거부: {Name} 효과 {Map} ({Passive}) → {Why}", p.Name, m.MapId, def?.Name ?? "없음", PassiveReason(r));
            PassiveResultTo(p, r, m.MapId);
            return;
        }
        int pid = def!.Id, oldMap = PassiveTreeRules.MapIdOf(_data, pid, lv - 1), newMap = m.MapId;
        long charId = p.CharId;
        p.InvBusy = true;
        RunDb(p, "캐릭터 패시브 찍기", async (c, tx) =>
        {
            if (oldMap != 0)
            {
                int n = await c.ExecuteAsync("DELETE FROM character_skill WHERE char_id = @charId AND skill_id = @oldMap", new { charId, oldMap }, tx);
                if (n != 1) throw new InvalidOperationException($"지울 패시브 줄 없음 (효과 {oldMap})");
            }
            await c.ExecuteAsync("INSERT INTO character_skill (char_id, skill_id, level) VALUES (@charId, @newMap, @lv)", new { charId, newMap, lv }, tx);
            return null;
        },
        (ok, _) =>
        {
            p.InvBusy = false;
            if (!ok) { PassiveResultTo(p, PassiveResult.DbError, newMap); return; }
            p.Passives[pid] = lv;
            p.Skills.Add(newMap);
            _log.LogInformation("캐릭터 패시브 찍음: {Name} {Passive} Lv{Lv} (효과 {Map}, 남은 포인트 {Left})", p.Name, def.Name, lv, newMap,
                PassiveTreeRules.Remaining(_data, p.Level, p.Passives));
            RefreshPassiveBonus(p);
            SendPassiveInfo(p, PassiveInfoReason.Learn);
        });
    }

    void OnPassiveReset(Player p, C2S_PassiveReset m)
    {
        if (p.Dead) { PassiveResultTo(p, PassiveResult.Dead); return; }
        if (p.InvBusy) { PassiveResultTo(p, PassiveResult.Busy); return; }
        InvItem? ticket = null;
        if (m.ByCount)
        {
            // 정보 창 [스킬트리초기화] (사용자 요청 2026-11-29 — 능력치 초기화와 같은 조건: 남은 횟수 · 이미 초기화 상태면 거절)
            int resets = PassiveResetsLeft(p);
            var why = resets <= 0 ? PassiveResult.NoResetCount : p.Passives.Values.All(v => v <= 0) ? PassiveResult.AlreadyReset : PassiveResult.Ok;
            if (why != PassiveResult.Ok)
            {
                _log.LogInformation("스킬트리 초기화(횟수) 거절: {Name} → {Why} (남은 횟수 {N})", p.Name, PassiveReason(why), resets);
                PassiveResultTo(p, why);
                return;
            }
        }
        else if (!p.Items.TryGetValue(m.ItemUid, out ticket) || ticket.Container != 0 || ticket.ItemId != PassiveTreeRules.ResetItemId)
        { PassiveResultTo(p, PassiveResult.NoResetItem); return; }

        // 가진 요괴병기 전부 (가방·장비·창고): 마스터리가 필요한 스킬은 이전 단계로 (원작 s_01410)
        var weapons = new List<(long Uid, int[] Skills, string? Enc)>();
        foreach (var it in p.Items.Values)
        {
            if (it.ArmSkills.Length == 0 || !_data.Items.TryGetValue(it.ItemId, out var idef) || idef.Type != ItemType.Weapon) continue;
            var s = PassiveTreeRules.StripMastery(_data, it.ItemId, it.ArmSkills);
            if (s != null) weapons.Add((it.Uid, s.All(x => x == 0) ? Array.Empty<int>() : s, SkillTreeRules.Encode(s)));
        }
        var ids = PassiveTreeRules.MapIdsUpTo(_data, p.Passives).ToList();
        var stored = PassiveTreeRules.CurrentMapIds(_data, p.Passives);
        bool byCount = ticket == null;
        long tUid = ticket?.Uid ?? 0, charId = p.CharId;
        int left = (ticket?.Count ?? 0) - 1, ticketId = ticket?.ItemId ?? 0, used = p.PassiveResetUsed;
        p.InvBusy = true;
        RunDb(p, byCount ? "스킬트리 초기화(횟수)" : "캐릭터 패시브 초기화", async (c, tx) =>
        {
            if (byCount)
            {
                // 쓴 횟수 +1 (받은 횟수는 레벨에서 계산 — 능력치 초기화와 같은 방식). 메모리 값과 다르면 거절
                int n = await c.ExecuteAsync("UPDATE `character` SET passive_reset_used = passive_reset_used + 1 WHERE char_id = @charId AND passive_reset_used = @used",
                    new { charId, used }, tx);
                if (n != 1) throw new InvalidOperationException($"passive_reset_used 가 메모리 값 {used} 과 다름");
            }
            else
            {
                if (left <= 0) await c.ExecuteAsync("DELETE FROM character_item WHERE item_uid = @tUid AND char_id = @charId", new { tUid, charId }, tx);
                else await c.ExecuteAsync("UPDATE character_item SET count = @left WHERE item_uid = @tUid AND char_id = @charId", new { left, tUid, charId }, tx);
                await InsertLog(c, tx, charId, tUid, ticketId, -1, PassiveResetLogReason, null);
            }
            if (stored.Length > 0)
                await c.ExecuteAsync("DELETE FROM character_skill WHERE char_id = @charId AND skill_id IN @stored", new { charId, stored }, tx);
            foreach (var w in weapons)
                await c.ExecuteAsync("UPDATE character_item SET arm_skills = @enc WHERE item_uid = @uid AND char_id = @charId", new { enc = w.Enc, uid = w.Uid, charId }, tx);
            return null;
        },
        (ok, _) =>
        {
            p.InvBusy = false;
            if (!ok) { PassiveResultTo(p, PassiveResult.DbError); return; }
            var delta = new S2C_InventoryDelta { Reason = InventoryReason.Use };
            if (byCount) p.PassiveResetUsed = used + 1;
            else if (left <= 0) { p.Items.Remove(tUid); delta.Removed.Add(tUid); }
            else if (p.Items.TryGetValue(tUid, out var t)) { t.Count = left; delta.Changed.Add(t.ToInfo()); }
            foreach (var w in weapons)
            {
                if (!p.Items.TryGetValue(w.Uid, out var item)) { _log.LogError("캐릭터 패시브 초기화: 메모리에 요괴병기 {Uid} 없음", w.Uid); continue; }
                item.ArmSkills = w.Skills;
                delta.Changed.Add(item.ToInfo());
            }
            if (delta.Removed.Count > 0 || delta.Changed.Count > 0) p.Session.Send(delta);
            foreach (var id in ids) p.Skills.Remove(id);
            p.Passives.Clear();
            _log.LogInformation("캐릭터 패시브 초기화{How}: {Name} (지운 효과 {Count}개, 되돌린 요괴병기 {Weapons}개, 남은 초기화 횟수 {Left})",
                byCount ? "(정보 창 횟수)" : "(스킬의 재계약)", p.Name, stored.Length, weapons.Count, PassiveResetsLeft(p));
            RefreshPassiveBonus(p);
            SendPassiveInfo(p, PassiveInfoReason.Reset);
        });
    }

    /// <summary>로그용 한글 사유 (원작 문구)</summary>
    static string PassiveReason(PassiveResult r) => r switch
    {
        PassiveResult.MaxLevel => "이미 스킬레벨이 MAX",
        PassiveResult.AlreadyHave => "이미 획득한 스킬",
        PassiveResult.NoPoints => "스킬 포인트 부족",
        PassiveResult.LowLevel => "레벨 부족",
        PassiveResult.NeedPrereq => "선행스킬 필요",
        PassiveResult.NeedUsedPoints => "선행 포인트 부족",
        PassiveResult.OneUltimate => "궁극 스킬(마스터리)은 하나만",
        PassiveResult.BadSkill => "없는 효과 번호이거나 다음 레벨 번호가 아님",
        PassiveResult.Busy => "다른 가방 작업 중",
        PassiveResult.DbError => "DB 저장 실패",
        PassiveResult.NoResetItem => "초기화 아이템 없음",
        PassiveResult.Dead => "사망 중",
        PassiveResult.NotOpen => "2차(중국판 추가) 패시브 — 아직 안 엶",
        PassiveResult.NoResetCount => "스킬트리 초기화 횟수 없음",
        PassiveResult.AlreadyReset => "이미 초기화 상태",
        _ => "성공",
    };
}
