using Dapper;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;
using MySqlConnector;

namespace GhostX.GameServer.World;

/// <summary>
/// W10 드롭·줍기·인벤·장비·포션·골드 (설계 06 §3-5 (C), §6-5, §6-6). 전부 로직 스레드.
/// 인벤 변경은 DB 트랜잭션(SaveWorker.DbJob) 성공 뒤에만 메모리·클라에 반영 (설계: "인벤토리 변경은 DB 성공 뒤에만 클라에 통보").
/// DB 결과는 로직 큐(InvokeInput)로 돌아와 처리된다.
/// </summary>
public sealed partial class GameWorld
{
    /// <summary>줍기 거리 (m) — 설계·원작 값 미확인, 임시. 판정 여유 RangeSlack 추가</summary>
    public const float PickupRange = 2.5f;
    /// <summary>한 몬스터에서 나온 드롭을 흩어 놓는 반경 (m, 겹쳐 보이지 않게)</summary>
    const float DropScatter = 0.6f;
    public const int QuickslotCount = 10;

    static void ItemResult(Player p, ItemResultCode code, string message) =>
        p.Session.Send(new S2C_ItemResult { Code = code, Message = message });

    /// <summary>DB 작업을 큐에 넣고, 결과는 로직 스레드에서 onDone(성공, 결과)</summary>
    void RunDb(Player p, string name, Func<MySqlConnection, MySqlTransaction, Task<object?>> work, Action<bool, object?> onDone)
    {
        _save.Enqueue(new SaveWorker.DbJob(p.CharId, name, work,
            (ok, result) => _inputs.Writer.TryWrite(new InvokeInput(() => onDone(ok, result)))));
    }

    /// <summary>장비 칸에서 장착 목록·무기·계열·스탯을 다시 만든다</summary>
    void RefreshEquipment(Player p)
    {
        var eq = p.Items.Values.Where(i => i.Container == 1).OrderBy(i => i.Slot).Select(i => i.ItemId).ToList();
        p.WeaponItemId = p.EquippedAt(BagPlanner.EquipWeapon)?.ItemId ?? 0;
        if (p.WeaponItemId == 0) p.Armed = false;   // 무기를 빼면 펫도 없음 (EquipChanged 로 클라가 따라감)
        ApplyStats(p, eq);
        p.FamilyId = p.Stats.FamilyId;   // 무기를 빼면 0
        p.Hp = Math.Min(p.Hp, p.MaxHp);
        p.Mp = Math.Min(p.Mp, p.MaxMp);
    }

    static List<BagPlanner.Slot> BagSlots(Player p) =>
        p.Bag.Select(i => new BagPlanner.Slot { ItemUid = i.Uid, ItemId = i.ItemId, SlotIndex = i.Slot, Count = i.Count }).ToList();

    static Task InsertLog(MySqlConnection c, MySqlTransaction tx, long charId, long uid, int itemId, int delta, int reason, long? reference) =>
        c.ExecuteAsync(
            "INSERT INTO item_log (char_id, item_uid, item_id, delta, reason, ref) VALUES (@charId, @uid, @itemId, @delta, @reason, @reference)",
            new { charId, uid, itemId, delta, reason, reference }, tx);

    // ------------------------------------------------------------------ 드롭·골드 (몬스터 처치 때)

    partial void OnMonsterLootPartial(Monster m, Player killer)
    {
        var now = DateTime.UtcNow;
        var rng = m.Room.Rng;

        // 골드: 막타 + 30m 안 파티원 균등 (설계엔 "골드는 별도" 뿐 — 경험치 분배와 같은 범위로, 임시)
        var gold = DropRoller.RollGold(m.Def, rng, Settings.GoldMult);
        if (gold > 0)
        {
            var members = ShareMembers(m, killer);
            var parts = DropRoller.Split(gold, members.Count);
            for (int i = 0; i < members.Count; i++) GiveGold(members[i], parts[i]);
        }

        // 아이템: 1회만 굴림 (파티원 각자 따로 굴리지 않음), 막타 파티 소유 10초
        var items = DropRoller.Roll(m.Def, rng, Settings.DropMult,
            g => Settings.DropGroupChance.TryGetValue((m.Def.Id, g), out var c) ? c : (float?)null);
        if (items.Count == 0) return;

        var owners = killer.Party != null ? killer.Party.Members.Select(x => x.CharId).ToHashSet() : new HashSet<long> { killer.CharId };
        var spawned = new S2C_DropSpawn();
        for (int i = 0; i < items.Count; i++)
        {
            var a = items.Count == 1 ? 0 : Math.PI * 2 * i / items.Count;
            var r = items.Count == 1 ? 0 : DropScatter;
            var d = new Drop
            {
                ItemId = items[i].ItemId, Count = items[i].Count, SourceMonsterId = m.Def.Id,
                X = m.X + (float)(r * Math.Sin(a)), Z = m.Z + (float)(r * Math.Cos(a)),
                Owners = owners, OwnUntil = now + Drop.OwnTime, ExpireAt = now + Drop.LifeTime,
            };
            m.Room.Drops[d.DropId] = d;
            spawned.Drops.Add(d.ToInfo(now));
        }
        m.Room.Broadcast(spawned);
    }

    void GiveGold(Player p, long amount)
    {
        if (amount <= 0) return;
        p.Gold += amount;
        p.Session.Send(new S2C_GoldDelta { Delta = amount, Gold = p.Gold });
        AfterGoldChange(p, amount);   // W11: 큰 변동은 즉시 저장, 나머지는 주기 저장
    }

    /// <summary>60초 지난 드롭 치우기 (줍는 중인 건 기다림)</summary>
    void UpdateDrops(Room room, DateTime now)
    {
        if (room.Drops.Count == 0) return;
        foreach (var d in room.Drops.Values.Where(d => d.PendingBy == 0 && now >= d.ExpireAt).ToList())
        {
            room.Drops.Remove(d.DropId);
            room.Broadcast(new S2C_DropDespawn { DropId = d.DropId, PickerId = 0 });
        }
    }

    // ------------------------------------------------------------------ 줍기

    void OnPickup(Player p, long dropId)
    {
        var now = DateTime.UtcNow;
        if (p.Dead) { ItemResult(p, ItemResultCode.Dead, "쓰러진 상태에서는 주울 수 없습니다."); return; }
        if (p.InvBusy) { ItemResult(p, ItemResultCode.Busy, "잠시 후 다시 시도해 주세요."); return; }
        var room = p.Room;
        if (!room.Drops.TryGetValue(dropId, out var d)) { ItemResult(p, ItemResultCode.NotFound, "이미 사라진 아이템입니다."); return; }
        if (d.PendingBy != 0) { ItemResult(p, ItemResultCode.Busy, "다른 사람이 줍고 있습니다."); return; }
        if (Dist(p.X, p.Z, d.X, d.Z) > PickupRange + RangeSlack) { ItemResult(p, ItemResultCode.TooFar, "너무 멉니다. 가까이 가서 주워 주세요."); return; }
        if (!d.CanTake(p.CharId, now)) { ItemResult(p, ItemResultCode.NotOwner, "아직 다른 파티의 아이템입니다."); return; }
        if (!_data.Items.TryGetValue(d.ItemId, out var def)) { ItemResult(p, ItemResultCode.NotFound, "알 수 없는 아이템입니다."); return; }

        var plan = BagPlanner.PlanAdd(BagSlots(p), def, d.Count);
        if (plan == null) { ItemResult(p, ItemResultCode.BagFull, "가방이 가득 찼습니다."); return; }

        d.PendingBy = p.CharId;
        p.InvBusy = true;
        var charId = p.CharId;
        RunDb(p, "pickup", async (c, tx) =>
        {
            var changed = new List<ItemSlotInfo>();
            foreach (var op in plan)
            {
                long uid = op.ItemUid;
                if (uid == 0)
                    uid = await c.ExecuteScalarAsync<long>(
                        "INSERT INTO character_item (char_id, item_id, container, slot, count) VALUES (@charId, @itemId, 0, @slot, @count); SELECT LAST_INSERT_ID();",
                        new { charId, itemId = op.ItemId, slot = op.SlotIndex, count = op.NewCount }, tx);
                else
                    await c.ExecuteAsync("UPDATE character_item SET count = @count WHERE item_uid = @uid AND char_id = @charId",
                        new { count = op.NewCount, uid, charId }, tx);
                await InsertLog(c, tx, charId, uid, op.ItemId, op.Added, 1, d.SourceMonsterId);
                changed.Add(new ItemSlotInfo { ItemUid = uid, ItemId = op.ItemId, Container = 0, Slot = (short)op.SlotIndex, Count = op.NewCount });
            }
            return changed;
        },
        (ok, result) =>
        {
            p.InvBusy = false;
            if (!ok)
            {
                d.PendingBy = 0;
                ItemResult(p, ItemResultCode.DbError, "아이템을 줍지 못했습니다. 다시 시도해 주세요.");
                return;
            }
            // DB 에 들어갔으니 바닥에서는 무조건 치움 (주운 사람이 그 사이 나갔어도)
            if (room.Drops.Remove(d.DropId)) room.Broadcast(new S2C_DropDespawn { DropId = d.DropId, PickerId = charId });
            var changed = (List<ItemSlotInfo>)result!;
            foreach (var it in changed) p.Items[it.ItemUid] = InvItem.From(it);
            p.Session.Send(new S2C_InventoryDelta { Reason = InventoryReason.Pickup, Changed = changed });
        });
    }

    // ------------------------------------------------------------------ 장비

    void OnEquip(Player p, long uid)
    {
        if (p.InvBusy) { ItemResult(p, ItemResultCode.Busy, "잠시 후 다시 시도해 주세요."); return; }
        if (!p.Items.TryGetValue(uid, out var item) || item.Container != 0) { ItemResult(p, ItemResultCode.NotFound, "가방에 없는 아이템입니다."); return; }
        if (!_data.Items.TryGetValue(item.ItemId, out var def) || !def.IsEquipment) { ItemResult(p, ItemResultCode.NotEquipment, "장착할 수 없는 아이템입니다."); return; }

        var slot = (short)BagPlanner.EquipSlotOf(def);
        var cur = p.EquippedAt(slot);
        var bagSlot = item.Slot;
        var charId = p.CharId;
        var curUid = cur?.Uid ?? 0;
        p.InvBusy = true;
        RunDb(p, "equip", async (c, tx) =>
        {
            // UNIQUE(char_id, container, slot) 때문에 기존 장비를 잠시 빈 자리(-1)로 뺐다가 가방 칸으로
            if (curUid != 0) await c.ExecuteAsync("UPDATE character_item SET container = 0, slot = -1 WHERE item_uid = @curUid AND char_id = @charId", new { curUid, charId }, tx);
            await c.ExecuteAsync("UPDATE character_item SET container = 1, slot = @slot WHERE item_uid = @uid AND char_id = @charId", new { slot, uid, charId }, tx);
            if (curUid != 0) await c.ExecuteAsync("UPDATE character_item SET slot = @bagSlot WHERE item_uid = @curUid AND char_id = @charId", new { bagSlot, curUid, charId }, tx);
            return null;
        },
        (ok, _) =>
        {
            p.InvBusy = false;
            if (!ok) { ItemResult(p, ItemResultCode.DbError, "장착하지 못했습니다."); return; }
            var delta = new S2C_InventoryDelta { Reason = InventoryReason.Equip };
            item.Container = 1; item.Slot = slot; delta.Changed.Add(item.ToInfo());
            if (cur != null) { cur.Container = 0; cur.Slot = bagSlot; delta.Changed.Add(cur.ToInfo()); }
            AfterEquipmentChange(p, delta);
        });
    }

    void OnUnequip(Player p, byte equipSlot)
    {
        if (p.InvBusy) { ItemResult(p, ItemResultCode.Busy, "잠시 후 다시 시도해 주세요."); return; }
        var cur = p.EquippedAt(equipSlot);
        if (cur == null) { ItemResult(p, ItemResultCode.NotFound, "장착한 아이템이 없습니다."); return; }
        var free = BagPlanner.FirstFreeSlot(BagSlots(p));
        if (free == null) { ItemResult(p, ItemResultCode.BagFull, "가방이 가득 차서 벗을 수 없습니다."); return; }

        var charId = p.CharId; var uid = cur.Uid; var to = (short)free.Value;
        p.InvBusy = true;
        RunDb(p, "unequip", async (c, tx) =>
        {
            await c.ExecuteAsync("UPDATE character_item SET container = 0, slot = @to WHERE item_uid = @uid AND char_id = @charId", new { to, uid, charId }, tx);
            return null;
        },
        (ok, _) =>
        {
            p.InvBusy = false;
            if (!ok) { ItemResult(p, ItemResultCode.DbError, "장비를 벗지 못했습니다."); return; }
            cur.Container = 0; cur.Slot = to;
            AfterEquipmentChange(p, new S2C_InventoryDelta { Reason = InventoryReason.Equip, Changed = { cur.ToInfo() } });
        });
    }

    /// <summary>스탯 다시 계산 → 본인에게 인벤·스탯, 무기가 바뀌었으면 룸에 외형 갱신 (계열이 바뀜)</summary>
    void AfterEquipmentChange(Player p, S2C_InventoryDelta delta)
    {
        var oldWeapon = p.WeaponItemId;
        RefreshEquipment(p);
        p.Session.Send(delta);
        SendSelfStats(p);
        if (p.WeaponItemId != oldWeapon)
            p.Room.Broadcast(new S2C_EquipChanged { EntityId = p.CharId, WeaponItemId = p.WeaponItemId, FamilyId = p.FamilyId });
        SaveCharacter(p);   // W11 이벤트 저장: 장비 변경 (최대 HP 등이 바뀜 — 아이템 칸은 이미 트랜잭션으로 저장됨)
    }

    // ------------------------------------------------------------------ 소비·버리기

    void OnUseItem(Player p, long uid)
    {
        var now = DateTime.UtcNow;
        if (p.Dead) { ItemResult(p, ItemResultCode.Dead, "쓰러진 상태에서는 사용할 수 없습니다."); return; }
        if (!p.Items.TryGetValue(uid, out var item) || item.Container != 0) { ItemResult(p, ItemResultCode.NotFound, "가방에 없는 아이템입니다."); return; }
        if (!_data.Items.TryGetValue(item.ItemId, out var def) || def.Type != ItemType.Consumable) { ItemResult(p, ItemResultCode.NotUsable, "사용할 수 없는 아이템입니다."); return; }
        // 쿨타임을 바쁨보다 먼저 (연타하면 '쿨타임' 이 맞는 안내)
        if (p.NextItemAt.TryGetValue(def.Id, out var next) && now < next) { ItemResult(p, ItemResultCode.Cooldown, "아직 다시 사용할 수 없습니다."); return; }
        if (p.InvBusy) { ItemResult(p, ItemResultCode.Busy, "잠시 후 다시 시도해 주세요."); return; }

        p.NextItemAt[def.Id] = now.AddSeconds(def.Cooldown);   // 요청 순간부터 쿨타임 (연타 방지)
        var charId = p.CharId; var left = item.Count - 1;
        p.InvBusy = true;
        RunDb(p, "use", async (c, tx) =>
        {
            if (left <= 0) await c.ExecuteAsync("DELETE FROM character_item WHERE item_uid = @uid AND char_id = @charId", new { uid, charId }, tx);
            else await c.ExecuteAsync("UPDATE character_item SET count = @left WHERE item_uid = @uid AND char_id = @charId", new { left, uid, charId }, tx);
            await InsertLog(c, tx, charId, uid, def.Id, -1, 2, null);
            return null;
        },
        (ok, _) =>
        {
            p.InvBusy = false;
            if (!ok) { p.NextItemAt.Remove(def.Id); ItemResult(p, ItemResultCode.DbError, "사용하지 못했습니다."); return; }
            var delta = new S2C_InventoryDelta { Reason = InventoryReason.Use };
            if (left <= 0) { p.Items.Remove(uid); delta.Removed.Add(uid); }
            else { item.Count = left; delta.Changed.Add(item.ToInfo()); }
            p.Session.Send(delta);
            if (!p.Dead)
            {
                p.Hp = Math.Min(p.MaxHp, p.Hp + def.Hp);
                p.Mp = Math.Min(p.MaxMp, p.Mp + def.Mp);
                SendSelfStats(p);
            }
        });
    }

    void OnDiscard(Player p, long uid, int count)
    {
        if (p.InvBusy) { ItemResult(p, ItemResultCode.Busy, "잠시 후 다시 시도해 주세요."); return; }
        if (!p.Items.TryGetValue(uid, out var item) || item.Container != 0) { ItemResult(p, ItemResultCode.NotFound, "가방에 없는 아이템입니다 (장착 중이면 먼저 벗어 주세요)."); return; }
        if (count < 0) { ItemResult(p, ItemResultCode.BadRequest, "개수가 올바르지 않습니다."); return; }
        var n = count == 0 || count >= item.Count ? item.Count : count;
        var left = item.Count - n;
        var charId = p.CharId; var itemId = item.ItemId;
        p.InvBusy = true;
        RunDb(p, "discard", async (c, tx) =>
        {
            if (left <= 0) await c.ExecuteAsync("DELETE FROM character_item WHERE item_uid = @uid AND char_id = @charId", new { uid, charId }, tx);
            else await c.ExecuteAsync("UPDATE character_item SET count = @left WHERE item_uid = @uid AND char_id = @charId", new { left, uid, charId }, tx);
            await InsertLog(c, tx, charId, uid, itemId, -n, 3, null);
            return null;
        },
        (ok, _) =>
        {
            p.InvBusy = false;
            if (!ok) { ItemResult(p, ItemResultCode.DbError, "버리지 못했습니다."); return; }
            var delta = new S2C_InventoryDelta { Reason = InventoryReason.Discard };
            if (left <= 0) { p.Items.Remove(uid); delta.Removed.Add(uid); }
            else { item.Count = left; delta.Changed.Add(item.ToInfo()); }
            p.Session.Send(delta);
        });
    }

    // ------------------------------------------------------------------ 퀵슬롯 (표시용 — 저장만)

    void OnSetQuickslot(Player p, C2S_SetQuickslot q)
    {
        if (q.Slot >= QuickslotCount) { ItemResult(p, ItemResultCode.BadRequest, "퀵슬롯 번호가 올바르지 않습니다."); return; }
        if (q.Kind == QuickslotKind.Skill && !p.Skills.Contains((int)q.RefId)) { ItemResult(p, ItemResultCode.BadRequest, "배우지 않은 스킬입니다."); return; }
        if (q.Kind == QuickslotKind.Item && !_data.Items.ContainsKey((int)q.RefId)) { ItemResult(p, ItemResultCode.BadRequest, "알 수 없는 아이템입니다."); return; }
        var charId = p.CharId; var slot = q.Slot; var kind = (byte)q.Kind; var refId = q.RefId;
        RunDb(p, "quickslot", async (c, tx) =>
        {
            if (kind == (byte)QuickslotKind.Empty)
                await c.ExecuteAsync("DELETE FROM character_quickslot WHERE char_id = @charId AND slot = @slot", new { charId, slot }, tx);
            else
                await c.ExecuteAsync(
                    "INSERT INTO character_quickslot (char_id, slot, kind, ref_id) VALUES (@charId, @slot, @kind, @refId) ON DUPLICATE KEY UPDATE kind = VALUES(kind), ref_id = VALUES(ref_id)",
                    new { charId, slot, kind, refId }, tx);
            return null;
        },
        (ok, _) => { if (!ok) ItemResult(p, ItemResultCode.DbError, "퀵슬롯을 저장하지 못했습니다."); });
    }

    // ------------------------------------------------------------------ 테스트용

    /// <summary>테스트용: 플레이어 룸의 드롭 독점을 지금 풀기</summary>
    internal void DebugExpireDropOwnership(long charId)
    {
        var p = _players[charId];
        foreach (var d in p.Room.Drops.Values) d.OwnUntil = DateTime.UtcNow.AddSeconds(-1);
    }

    /// <summary>테스트용: 플레이어 룸 (x,z) 에 드롭 하나 (독점자 지정) → dropId</summary>
    internal long DebugPlaceDrop(long charId, int itemId, int count, float x, float z, params long[] owners)
    {
        var p = _players[charId];
        var now = DateTime.UtcNow;
        var d = new Drop
        {
            ItemId = itemId, Count = count, X = x, Z = z, SourceMonsterId = 0,
            Owners = owners.ToHashSet(), OwnUntil = now + Drop.OwnTime, ExpireAt = now + Drop.LifeTime,
        };
        p.Room.Drops[d.DropId] = d;
        p.Room.Broadcast(new S2C_DropSpawn { Drops = { d.ToInfo(now) } });
        return d.DropId;
    }

    internal (float X, float Z, int Hp, int MaxHp, long Gold, int FamilyId, float Atk) DebugPlayer(long charId)
    {
        var p = _players[charId];
        return (p.X, p.Z, p.Hp, p.MaxHp, p.Gold, p.FamilyId, p.Stats.Atk);
    }
}
