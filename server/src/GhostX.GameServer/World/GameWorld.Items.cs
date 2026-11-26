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
    /// <summary>줍기 실패 문구 = 원작 s_01983 "아이템 획득 실패!" (클라 TownController.Items LootFailText 와 같아야 함)</summary>
    public const string LootFailText = "아이템 획득 실패!";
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
        // 대기 요괴병기 칸(3·4)은 스탯에 안 들어감 — 활성 무기·방어구·장신구(0~2)만
        var eq = p.Items.Values.Where(i => i.Container == 1 && !BagPlanner.IsWaitSlot(i.Slot)).OrderBy(i => i.Slot).Select(i => i.ItemId).ToList();
        p.WeaponItemId = p.EquippedAt(BagPlanner.EquipWeapon)?.ItemId ?? 0;
        if (p.WeaponItemId == 0) p.Armed = false;   // 요괴병기를 빼면 본체도 없음 (EquipChanged 로 클라가 따라감)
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
        var rng = m.Room.Rng;

        // 골드: 막타 + 30m 안 파티원 균등 (설계엔 "골드는 별도" 뿐 — 경험치 분배와 같은 범위로, 임시)
        var gold = DropRoller.RollGold(m.Def, rng, Settings.GoldMult);
        if (gold > 0)
        {
            var members = ShareMembers(m, killer);
            var parts = DropRoller.Split(gold, members.Count);
            for (int i = 0; i < members.Count; i++) GiveGold(members[i], parts[i]);
        }

        // 아이템: 1회만 굴림 (파티원 각자 따로 굴리지 않음) → 바닥 상자 (원작 — 03-몬스터_전투_UI.md §6-1).
        var items = DropRoller.Roll(m.Def, rng, Settings.DropMult,
            g => Settings.DropGroupChance.TryGetValue((m.Def.Id, g), out var c) ? c : (float?)null);
        if (items.Count == 0) return;
        var now = DateTime.UtcNow;
        var owners = killer.Party != null ? killer.Party.Members.Select(x => x.CharId).ToHashSet() : new HashSet<long> { killer.CharId };
        var spawned = new S2C_DropSpawn();
        var lands = DropLandings(m, items.Count, rng);
        for (int i = 0; i < items.Count; i++)
        {
            var (lx, lz, dist) = lands[i];
            var d = new Drop
            {
                ItemId = items[i].ItemId, Count = items[i].Count, SourceMonsterId = m.Def.Id, SourceEntityId = m.EntityId,
                X = lx, Z = lz, FromX = m.X, FromZ = m.Z,
                // 원작: 출발 지연 = 거리/2 초 (타이머 −거리, 음수일 땐 두 배로 흐름 — exe 0x4ebc7d·0x4ec123) + 튀어나옴 0.75초
                LandAt = now + TimeSpan.FromSeconds(dist / 2f) + Drop.PopTime,
                Owners = owners, OwnUntil = now + Drop.OwnTime, ExpireAt = now + Drop.LifeTime,
            };
            m.Room.Drops[d.DropId] = d;
            spawned.Drops.Add(d.ToInfo(now));
        }
        m.Room.Broadcast(spawned);
    }

    /// <summary>
    /// 착지점 — 원작 exe 0x4eb910 그대로: 한 몬스터 상자 수 n 이 3 이하면 반경 50, 6 이하면 70, 그 이상 100 (단위 /50 → 1.0·1.4·2.0 m).
    /// 거리 = (rand % 반경)/50, 각도 = rand % 100 (라디안). 먼저 떨어진 상자와 거리² 0.03 미만이면 다시 뽑음(상자 10개 미만일 때).
    /// 리메이크 추가: 걸을 수 없는 곳이면 몇 번 다시 뽑고, 그래도 안 되면 몬스터 자리 (원작은 검사 안 함 — 벽 속에 떨어지면 못 주움)
    /// </summary>
    List<(float X, float Z, float Dist)> DropLandings(Monster m, int n, Random rng)
    {
        int radius = n <= 3 ? 50 : n <= 6 ? 70 : 100;
        var list = new List<(float, float, float)>();
        for (int i = 0; i < n; i++)
        {
            (float X, float Z, float Dist) best = (m.X, m.Z, 0f);
            for (int tries = 0; tries < 12; tries++)
            {
                float dist = rng.Next(radius) / 50f;
                float ang = rng.Next(100);
                float x = m.X + MathF.Cos(ang) * dist, z = m.Z + MathF.Sin(ang) * dist;
                if (!Walkable(m.Room.MapId, x, z)) continue;
                bool close = n < 10 && list.Any(o => (o.Item1 - x) * (o.Item1 - x) + (o.Item2 - z) * (o.Item2 - z) < 0.03f);
                best = (x, z, dist);
                if (!close) break;
            }
            list.Add(best);
        }
        return list;
    }

    /// <summary>원작 자동 줍기 판정 수평 거리 (exe 0x4ebded, 0.8). 높이 차 0.5(0x4ebdfd)는 서버에 높이가 없어 생략</summary>
    public const float AutoPickupRange = 0.8f;

    /// <summary>
    /// 자동 줍기 (원작: 착지한 상자와 캐릭터 수평 0.8 안 → 줍기). 원작은 클라가 판정해 요청했지만 리메이크는 서버가 위치로 판정.
    /// 가장 가까운 상자부터, 한 사람당 한 번에 하나 (DB 왕복 중엔 InvBusy).
    /// </summary>
    void UpdateAutoPickup(Room room, DateTime now)
    {
        if (room.Drops.Count == 0) return;
        foreach (var p in room.Players)
        {
            if (p.Dead || p.InvBusy || !p.Ready) continue;
            Drop? best = null; float bestD = float.MaxValue;
            foreach (var d in room.Drops.Values)
            {
                if (d.PendingBy != 0 || now < d.LandAt || !d.CanTake(p.CharId, now)) continue;
                if (d.RetryAt.TryGetValue(p.CharId, out var r) && now < r) continue;
                var dist = Dist(p.X, p.Z, d.X, d.Z);
                if (dist <= AutoPickupRange && dist < bestD) { best = d; bestD = dist; }
            }
            if (best != null) TakeDrop(p, best, now);
        }
    }

    /// <summary>상자를 가방으로 — DB 성공 뒤 룸에 DropDespawn(주운 사람) → 본인에게 InventoryDelta(Pickup)</summary>
    void TakeDrop(Player p, Drop d, DateTime now)
    {
        var room = p.Room;
        if (!_data.Items.TryGetValue(d.ItemId, out var def))
        {
            _log.LogError("드롭 줍기: 아이템 정의 없음 {ItemId} (몬스터 {Mob}) — drops.csv 확인 필요, 상자를 치움", d.ItemId, d.SourceMonsterId);
            room.Drops.Remove(d.DropId);
            room.Broadcast(new S2C_DropDespawn { DropId = d.DropId, PickerId = 0 });
            return;
        }
        var plan = BagPlanner.PlanAdd(BagSlots(p), def, d.Count);
        if (plan == null)
        {
            // 원작: 실패 통보 → 상자는 바닥에 남고 2초 뒤 다시 줍기 (s_01983 "아이템 획득 실패!", 상태 3→7→2)
            d.RetryAt[p.CharId] = now + Drop.RetryTime;
            ItemResult(p, ItemResultCode.BagFull, LootFailText);
            return;
        }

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
                d.RetryAt[charId] = DateTime.UtcNow + Drop.RetryTime;
                ItemResult(p, ItemResultCode.DbError, LootFailText);
                return;
            }
            // DB 에 들어갔으니 바닥에서는 무조건 치움 (주운 사람이 그 사이 나갔어도)
            if (room.Drops.Remove(d.DropId)) room.Broadcast(new S2C_DropDespawn { DropId = d.DropId, PickerId = charId });
            var changed = (List<ItemSlotInfo>)result!;
            foreach (var it in changed) p.Items[it.ItemUid] = InvItem.From(it);
            p.Session.Send(new S2C_InventoryDelta { Reason = InventoryReason.Pickup, Changed = changed });
        });
    }

    /// <summary>늦게 들어온 사람에게 지금 바닥에 있는 상자 (C2S_MapReady 때)</summary>
    void SendRoomDrops(Player p)
    {
        if (p.Room.Drops.Count == 0) return;
        var now = DateTime.UtcNow;
        var msg = new S2C_DropSpawn();
        foreach (var d in p.Room.Drops.Values) msg.Drops.Add(d.ToInfo(now));
        p.Session.Send(msg);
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

    // ------------------------------------------------------------------ 데리고 다니는 요괴병기 3칸 (활성 1 + 대기 2)
    // 원작: userbar PETSELECT(활성)·PETWAIT1·PETWAIT2 (확인), 교체 함수 중국판 exe 0x431360 — **합체 중(0x432460)**·특정 맵 상태면 안 함,
    // 서버로 칸 번호 1바이트(패킷 0xfa5), 효과음 c_pet_change (확인). 근거: 01.Rebuild/03.원작_동작_분석/11-요괴병기_교체.md §3

    /// <summary>합체 중 교체 거절 문구 (원작 클라는 Space 를 그냥 무시 — 리메이크 서버 검증용, 정상 클라는 보내지 않음)</summary>
    public const string SwapArmedText = "합체 중에는 요괴병기를 바꿀 수 없습니다.";

    void OnSwapWeapon(Player p, byte waitSlot)
    {
        if (p.InvBusy) { ItemResult(p, ItemResultCode.Busy, "잠시 후 다시 시도해 주세요."); return; }
        if (p.Dead) { ItemResult(p, ItemResultCode.Dead, "쓰러진 상태에서는 바꿀 수 없습니다."); return; }
        // 원작 (확인: 중국판 hmzy.exe 0x431372): 교체 함수 첫 검사 0x432460 = "합체 중인가"(요괴병기 개체 상태 1·0xb) → 참이면 아무것도 안 함.
        // 같은 함수를 Tab(0x431490, 보낼 값 = !합체중)·합체(0x4328e9, 이미 합체면 끝)·해제(0x432b89, 합체 아니면 끝)·A 공격(0x41f6a2, 합체 아니면 끝)이 씀.
        // 그래서 합체 중 무기가 바뀌는 일이 원작엔 없음 → 서버도 거절 (스킬·스탯·경험치가 늘 합체한 무기 하나를 따름)
        if (p.Armed) { ItemResult(p, ItemResultCode.BadRequest, SwapArmedText); return; }
        var act = p.EquippedAt(BagPlanner.EquipWeapon);
        var w1 = p.EquippedAt(BagPlanner.WeaponWait1);
        var w2 = p.EquippedAt(BagPlanner.WeaponWait2);
        // 바뀔 결과: 칸 → 아이템
        InvItem? nAct, n1, n2;
        if (waitSlot == 1) { nAct = w1; n1 = act; n2 = w2; }
        else if (waitSlot == 2) { nAct = w2; n1 = w1; n2 = act; }
        else if (waitSlot == 0)
        {
            // 돌려 바꾸기: 비어 있지 않은 칸만 순서대로 (활성 → 대기1 → 대기2 → 활성)
            if (w1 != null) { nAct = w1; n1 = w2; n2 = act; }
            else if (w2 != null) { nAct = w2; n1 = null; n2 = act; }
            else { ItemResult(p, ItemResultCode.NotFound, "데리고 다니는 다른 요괴병기가 없습니다."); return; }
        }
        else { ItemResult(p, ItemResultCode.NotFound, "잘못된 칸입니다."); return; }
        if (nAct == null) { ItemResult(p, ItemResultCode.NotFound, "그 칸에 요괴병기가 없습니다."); return; }
        MoveWeaponSlots(p, "swap_weapon", (BagPlanner.EquipWeapon, nAct), (BagPlanner.WeaponWait1, n1), (BagPlanner.WeaponWait2, n2));
    }

    void OnSetWaitWeapon(Player p, long uid, byte waitSlot)
    {
        if (p.InvBusy) { ItemResult(p, ItemResultCode.Busy, "잠시 후 다시 시도해 주세요."); return; }
        if (waitSlot != 1 && waitSlot != 2) { ItemResult(p, ItemResultCode.NotFound, "잘못된 칸입니다."); return; }
        var slot = waitSlot == 1 ? BagPlanner.WeaponWait1 : BagPlanner.WeaponWait2;
        var cur = p.EquippedAt(slot);
        if (uid == 0)
        {
            if (cur == null) return;
            OnUnequip(p, (byte)slot);   // 대기 칸 → 가방 빈 칸 (일반 장비 벗기와 같은 처리)
            return;
        }
        if (!p.Items.TryGetValue(uid, out var item) || item.Container != 0) { ItemResult(p, ItemResultCode.NotFound, "가방에 없는 아이템입니다."); return; }
        if (!_data.Items.TryGetValue(item.ItemId, out var def) || BagPlanner.EquipSlotOf(def) != BagPlanner.EquipWeapon)
        { ItemResult(p, ItemResultCode.NotEquipment, "요괴병기만 넣을 수 있습니다."); return; }

        var bagSlot = item.Slot; var charId = p.CharId; var curUid = cur?.Uid ?? 0; var s = (short)slot;
        p.InvBusy = true;
        RunDb(p, "wait_weapon", async (c, tx) =>
        {
            if (curUid != 0) await c.ExecuteAsync("UPDATE character_item SET container = 0, slot = -1 WHERE item_uid = @curUid AND char_id = @charId", new { curUid, charId }, tx);
            await c.ExecuteAsync("UPDATE character_item SET container = 1, slot = @s WHERE item_uid = @uid AND char_id = @charId", new { s, uid, charId }, tx);
            if (curUid != 0) await c.ExecuteAsync("UPDATE character_item SET slot = @bagSlot WHERE item_uid = @curUid AND char_id = @charId", new { bagSlot, curUid, charId }, tx);
            return null;
        },
        (ok, _) =>
        {
            p.InvBusy = false;
            if (!ok) { ItemResult(p, ItemResultCode.DbError, "요괴병기를 넣지 못했습니다."); return; }
            var delta = new S2C_InventoryDelta { Reason = InventoryReason.Equip };
            item.Container = 1; item.Slot = s; delta.Changed.Add(item.ToInfo());
            if (cur != null) { cur.Container = 0; cur.Slot = bagSlot; delta.Changed.Add(cur.ToInfo()); }
            AfterEquipmentChange(p, delta);
        });
    }

    /// <summary>요괴병기 칸 재배치 (UNIQUE(char_id, container, slot) 때문에 먼저 전부 임시 칸 -1·-2·-3 으로 뺐다가 제자리로)</summary>
    void MoveWeaponSlots(Player p, string job, params (int Slot, InvItem? Item)[] plan)
    {
        var charId = p.CharId;
        var moves = plan.Where(x => x.Item != null).Select(x => (Uid: x.Item!.Uid, Slot: (short)x.Slot)).ToList();
        p.InvBusy = true;
        RunDb(p, job, async (c, tx) =>
        {
            short tmp = -1;
            foreach (var m in moves) { var uid = m.Uid; var t = tmp--; await c.ExecuteAsync("UPDATE character_item SET slot = @t WHERE item_uid = @uid AND char_id = @charId", new { t, uid, charId }, tx); }
            foreach (var m in moves) { var uid = m.Uid; var s = m.Slot; await c.ExecuteAsync("UPDATE character_item SET container = 1, slot = @s WHERE item_uid = @uid AND char_id = @charId", new { s, uid, charId }, tx); }
            return null;
        },
        (ok, _) =>
        {
            p.InvBusy = false;
            if (!ok) { ItemResult(p, ItemResultCode.DbError, "요괴병기를 바꾸지 못했습니다."); return; }
            var delta = new S2C_InventoryDelta { Reason = InventoryReason.Equip };
            foreach (var (slot, item) in plan)
            {
                if (item == null) continue;
                item.Container = 1; item.Slot = (short)slot; delta.Changed.Add(item.ToInfo());
            }
            AfterEquipmentChange(p, delta);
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
    /// <summary>테스트용: 플레이어 룸 상자 전부 치움</summary>
    internal void DebugClearDrops(long charId) => _players[charId].Room.Drops.Clear();

    /// <summary>테스트용: C2S_MapReady 를 다시 받을 수 있게</summary>
    internal void DebugResetReady(long charId) => _players[charId].Ready = false;

    /// <summary>테스트용: 플레이어 룸의 상자 (id, 아이템, 착지 x·z, 출발 x·z) — 입장 위치 기준 좌표가 아니라 맵 좌표</summary>
    internal List<(long Id, int ItemId, float X, float Z, float FromX, float FromZ)> DebugDrops(long charId) =>
        _players[charId].Room.Drops.Values.Select(d => (d.DropId, d.ItemId, d.X, d.Z, d.FromX, d.FromZ)).ToList();

    /// <summary>테스트용: 플레이어 룸 (x,z) 에 이미 착지한 드롭 하나 (독점자 지정, 입장 위치 기준) → dropId</summary>
    internal long DebugPlaceDrop(long charId, int itemId, int count, float x, float z, params long[] owners)
    {
        var p = _players[charId];
        var now = DateTime.UtcNow;
        x += p.Room.Map.SpawnX; z += p.Room.Map.SpawnZ;   // 입장 위치 기준 (DebugSpawn 과 같음)
        var d = new Drop
        {
            ItemId = itemId, Count = count, X = x, Z = z, FromX = x, FromZ = z, SourceMonsterId = 0, LandAt = now,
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
