using Dapper;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// 증폭옥 요괴병기 슬롯 장착 (GitHub #17 · 런처 게시판 #55, 사용자 지정 2026-12-02 「이번에 구현」, 프로토콜 37 · migration 033).
/// 근거 01.Rebuild/03.원작_동작_분석/18-요괴병기_메뉴.md §9 — 원작 한국판 list_item.gml 증폭옥 240줄 (fixattr "1 종류 값" · attr "최소레벨 최대레벨 0 내구도" ·
/// comment "요괴병기 슬롯에 장착하여 사용") · G 창 phone_petinfo.xml PETEQUIP1~3 · 퀘스트 37 · 1247 대사 ("G키를 눌러 요괴병기 슬롯에 넣으면", "어느 정도 사용하면 사라져").
/// 원작 자료 없는 값은 추천안(§9 표, 추정 표시): 캐릭터 공용 3칸(container 4) · 같은 종류 한 칸 · 값 단위 ‰ · 레벨 범위 밖 = 효과 · 소모 없음 ·
/// 내구도 = 물공 내 타격마다 · 요공 스킬 타격마다 · 물방 · 요방 피해 받을 때마다 1, 0 이면 사라짐.
/// 내구도는 메모리에서 깎고 JewelRules.SaveEvery 번마다 · 사라질 때 · 캐릭터 저장 때 DB(jewel_used) 에 씀
/// </summary>
public sealed partial class GameWorld
{
    /// <summary>item_log reason 66 = 증폭옥 내구도 다해 사라짐 (60~65 NPC 기능)</summary>
    const int LogJewelBreak = 66;

    /// <summary>증폭옥 uid → 아직 DB 에 안 쓴 내구도 소모 횟수</summary>
    readonly Dictionary<long, int> _jewelUnsaved = new();

    static IEnumerable<InvItem> EquippedJewels(Player p) => p.Items.Values.Where(i => i.Container == JewelRules.Container);

    /// <summary>칸 0~2 의 증폭옥 아이템 번호 (빈 칸 0)</summary>
    static int[] JewelSlotIds(Player p)
    {
        var ids = new int[JewelRules.Slots];
        foreach (var j in EquippedJewels(p)) if (j.Slot >= 0 && j.Slot < JewelRules.Slots) ids[j.Slot] = j.ItemId;
        return ids;
    }

    /// <summary>ApplyStats 가 부름 — 장착한 증폭옥 배율 (레벨 범위 밖 · 내구도 0 은 제외, 같은 종류는 큰 값 하나)</summary>
    PlayerStats ApplyJewelStats(Player p, PlayerStats st) =>
        JewelRules.Apply(st, _data, p.Level, EquippedJewels(p).Select(i => (i.ItemId, i.JewelUsed)).ToList());

    void JewelFail(Player p, JewelCode code) =>
        ItemResult(p, code switch
        {
            JewelCode.NotFound => ItemResultCode.NotFound,
            JewelCode.Busy => ItemResultCode.Busy,
            JewelCode.Dead => ItemResultCode.Dead,
            JewelCode.BagFull => ItemResultCode.BagFull,
            JewelCode.DbError => ItemResultCode.DbError,
            JewelCode.NotJewel => ItemResultCode.NotEquipment,
            _ => ItemResultCode.BadRequest,
        }, JewelRules.Text(code));

    /// <summary>가방의 증폭옥을 칸에 장착 (Slot −1 = 빈 칸 자동). 차 있는 칸이면 서로 바꿈 — 빠진 증폭옥은 넣은 증폭옥이 있던 가방 칸으로</summary>
    void OnJewelEquip(Player p, C2S_JewelEquip m)
    {
        if (p.Dead) { JewelFail(p, JewelCode.Dead); return; }
        if (p.InvBusy) { JewelFail(p, JewelCode.Busy); return; }
        if (!p.Items.TryGetValue(m.ItemUid, out var it) || it.Container != 0) { JewelFail(p, JewelCode.NotFound); return; }
        var code = JewelRules.CheckEquip(_data, it.ItemId, p.Level, JewelSlotIds(p), m.Slot, out int to);
        if (code != JewelCode.Ok) { JewelFail(p, code); return; }
        var old = EquippedJewels(p).FirstOrDefault(j => j.Slot == to);
        var charId = p.CharId; long uid = it.Uid, oldUid = old?.Uid ?? 0;
        short bagSlot = it.Slot, slot = (short)to;
        int used = it.JewelUsed, oldUsed = old?.JewelUsed ?? 0;
        byte cont = JewelRules.Container;
        p.InvBusy = true;
        RunDb(p, "jewel_equip", async (c, tx) =>
        {
            // UNIQUE(char_id, container, slot): 넣을 증폭옥을 잠시 칸 −1 로 → 빠질 증폭옥을 가방 칸으로 → 넣을 증폭옥을 제 칸으로
            int a = await c.ExecuteAsync("UPDATE character_item SET container = @cont, slot = -1, jewel_used = @used WHERE item_uid = @uid AND char_id = @charId AND container = 0",
                new { cont, used, uid, charId }, tx);
            if (a != 1) throw new InvalidOperationException($"증폭옥 {uid} 가 가방에 없음");
            if (oldUid != 0)
                await c.ExecuteAsync("UPDATE character_item SET container = 0, slot = @bagSlot, jewel_used = @oldUsed WHERE item_uid = @oldUid AND char_id = @charId",
                    new { bagSlot, oldUsed, oldUid, charId }, tx);
            await c.ExecuteAsync("UPDATE character_item SET slot = @slot WHERE item_uid = @uid AND char_id = @charId", new { slot, uid, charId }, tx);
            return null;
        },
        (ok, _) =>
        {
            p.InvBusy = false;
            if (!ok) { _log.LogError("증폭옥 장착 DB 실패: 캐릭터 {Char} 증폭옥 {Uid}", charId, uid); JewelFail(p, JewelCode.DbError); return; }
            var changed = new List<ItemSlotInfo>();
            _jewelUnsaved.Remove(uid);
            it.Container = cont; it.Slot = slot; changed.Add(it.ToInfo());
            if (old != null) { _jewelUnsaved.Remove(oldUid); old.Container = 0; old.Slot = bagSlot; changed.Add(old.ToInfo()); }
            p.Session.Send(new S2C_InventoryDelta { Reason = InventoryReason.Jewel, Changed = changed, Removed = new List<long>() });
            _log.LogInformation("증폭옥 장착: 캐릭터 {Char} 칸 {Slot} ← {Item}{Old}", charId, slot + 1, it.ItemId, old != null ? $" (뺀 증폭옥 {old.ItemId})" : "");
            AfterCharStatsChange(p);
        });
    }

    /// <summary>칸의 증폭옥을 가방으로 (ToBagSlot −1 또는 차 있는 칸 = 첫 빈 칸)</summary>
    void OnJewelUnequip(Player p, C2S_JewelUnequip m)
    {
        if (p.Dead) { JewelFail(p, JewelCode.Dead); return; }
        if (p.InvBusy) { JewelFail(p, JewelCode.Busy); return; }
        if (m.Slot < 0 || m.Slot >= JewelRules.Slots) { JewelFail(p, JewelCode.BadSlot); return; }
        var it = EquippedJewels(p).FirstOrDefault(j => j.Slot == m.Slot);
        if (it == null) { JewelFail(p, JewelCode.Empty); return; }
        var usedSlots = p.Bag.Select(i => (int)i.Slot).ToHashSet();
        short to = -1;
        if (m.ToBagSlot >= 0 && m.ToBagSlot < BagPlanner.BagSlots && !usedSlots.Contains(m.ToBagSlot)) to = m.ToBagSlot;
        else for (short s = 0; s < BagPlanner.BagSlots; s++) if (!usedSlots.Contains(s)) { to = s; break; }
        if (to < 0) { JewelFail(p, JewelCode.BagFull); return; }
        var charId = p.CharId; long uid = it.Uid; int used = it.JewelUsed;
        p.InvBusy = true;
        RunDb(p, "jewel_unequip", async (c, tx) =>
        {
            int a = await c.ExecuteAsync("UPDATE character_item SET container = 0, slot = @to, jewel_used = @used WHERE item_uid = @uid AND char_id = @charId",
                new { to, used, uid, charId }, tx);
            if (a != 1) throw new InvalidOperationException($"증폭옥 {uid} 줄이 없음");
            return null;
        },
        (ok, _) =>
        {
            p.InvBusy = false;
            if (!ok) { _log.LogError("증폭옥 해제 DB 실패: 캐릭터 {Char} 증폭옥 {Uid}", charId, uid); JewelFail(p, JewelCode.DbError); return; }
            _jewelUnsaved.Remove(uid);
            it.Container = 0; it.Slot = to;
            p.Session.Send(new S2C_InventoryDelta { Reason = InventoryReason.Jewel, Changed = new List<ItemSlotInfo> { it.ToInfo() }, Removed = new List<long>() });
            _log.LogInformation("증폭옥 해제: 캐릭터 {Char} 칸 {Slot} → 가방 {Bag}", charId, m.Slot + 1, to);
            AfterCharStatsChange(p);
        });
    }

    /// <summary>PlayerRoll 이 부름 — 내 타격 한 번 (물공옥 = 모든 타격, 요공옥 = 기본 공격이 아닌 스킬 타격)</summary>
    void JewelOnDeal(Player p, SkillDef sk)
    {
        bool basic = PlayerDamageRules.IsBasic(sk.Id);
        WearJewels(p, k => JewelRules.WearsOnDeal(k, basic));
    }

    /// <summary>MonsterHit 이 부름 — 피해(1 이상)를 받음 (물방옥 · 요방옥)</summary>
    void JewelOnHurt(Player p) => WearJewels(p, JewelRules.WearsOnHurt);

    void WearJewels(Player p, Func<JewelKind, bool> wears)
    {
        if (p.InvBusy) return;   // 장착 · 해제 DB 작업 중 (잠깐) — 그 사이 소모 없음
        List<InvItem>? broken = null;
        foreach (var it in EquippedJewels(p))
        {
            if (!JewelRules.TryGet(_data, it.ItemId, out var j) || !JewelRules.InLevel(j, p.Level) || !wears(j.Kind)) continue;
            if (JewelRules.Left(j, it.JewelUsed) <= 0) continue;
            it.JewelUsed++;
            int n = (_jewelUnsaved.TryGetValue(it.Uid, out var u) ? u : 0) + 1;
            if (JewelRules.Left(j, it.JewelUsed) <= 0) { (broken ??= new()).Add(it); continue; }
            if (n >= JewelRules.SaveEvery) { _jewelUnsaved.Remove(it.Uid); SaveJewelUsed(p, it); p.Session.Send(new S2C_InventoryDelta { Reason = InventoryReason.Jewel, Changed = new List<ItemSlotInfo> { it.ToInfo() }, Removed = new List<long>() }); }
            else _jewelUnsaved[it.Uid] = n;
        }
        if (broken != null) foreach (var it in broken) BreakJewel(p, it);
    }

    void SaveJewelUsed(Player p, InvItem it)
    {
        var charId = p.CharId; long uid = it.Uid; int used = it.JewelUsed;
        RunDb(p, "jewel_wear", async (c, tx) =>
        {
            await c.ExecuteAsync("UPDATE character_item SET jewel_used = GREATEST(jewel_used, @used) WHERE item_uid = @uid AND char_id = @charId", new { used, uid, charId }, tx);
            return null;
        },
        (ok, _) => { if (!ok) _log.LogError("증폭옥 내구도 저장 DB 실패: 캐릭터 {Char} 증폭옥 {Uid} 쓴 횟수 {Used}", charId, uid, used); });
    }

    /// <summary>내구도 0 — 줄을 지우고(item_log 66) 메모리 · 클라 · 능력치. 원작 퀘스트 37 "어느 정도 사용하면 사라져 버리니까"</summary>
    void BreakJewel(Player p, InvItem it)
    {
        var charId = p.CharId; long uid = it.Uid; int itemId = it.ItemId;
        string name = _data.Items.TryGetValue(itemId, out var d) ? d.Name : "증폭옥";
        _jewelUnsaved.Remove(uid);
        p.Items.Remove(uid);   // 먼저 메모리에서 — 같은 타격에서 또 깎이지 않게. DB 실패면 Error 로그 (다음 접속 때 남은 줄이 다시 보임)
        RunDb(p, "jewel_break", async (c, tx) =>
        {
            await c.ExecuteAsync("DELETE FROM character_item WHERE item_uid = @uid AND char_id = @charId", new { uid, charId }, tx);
            await InsertLog(c, tx, charId, uid, itemId, -1, LogJewelBreak, null);
            return null;
        },
        (ok, _) => { if (!ok) _log.LogError("증폭옥 소멸 DB 실패: 캐릭터 {Char} 증폭옥 {Uid}({Item}) — DB 줄이 남음", charId, uid, itemId); });
        p.Session.Send(new S2C_InventoryDelta { Reason = InventoryReason.Jewel, Changed = new List<ItemSlotInfo>(), Removed = new List<long> { uid } });
        p.Session.Send(new S2C_SystemNotice { Text = $"{name}의 내구도가 다해 사라졌습니다." });
        _log.LogInformation("증폭옥 소멸: 캐릭터 {Char} {Name}({Item}) 내구도 다함", charId, name, itemId);
        AfterCharStatsChange(p);
    }

    /// <summary>SaveCharacter 가 부름 — 아직 안 쓴 내구도 소모를 DB 에</summary>
    void FlushJewelWear(Player p)
    {
        if (_jewelUnsaved.Count == 0) return;
        foreach (var it in EquippedJewels(p).ToList())
            if (_jewelUnsaved.Remove(it.Uid)) SaveJewelUsed(p, it);
    }
}
