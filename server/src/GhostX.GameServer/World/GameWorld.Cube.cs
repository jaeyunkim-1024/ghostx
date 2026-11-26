using Dapper;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// 큐브·요혼 연성 (원작 petMake.xml 연성 창). 근거 01.Rebuild/03.원작_동작_분석/14-큐브_요혼.md
/// - 요혼은 사냥으로 생기지 않음 (원작: 제노바 상점 아이템). 처치 보상 경로는 건드리지 않음.
/// - 충전: 고른 요혼을 넣을 수 있는 만큼 (CubeRules.Charge — 중국판 exe 0x78fdd4).
/// - 연성: 가득 찬 큐브 → 후보 중 하나(균등, 추정)가 요괴병기 창고 빈 칸으로 (원작 "관리창에서 확인" — 2026-11-26 PETMENU, 전엔 가방 칸).
/// - 순도 낮추기: 1개 → 한 단계 낮은 요혼 100개 (추정).
/// 가방 변경은 다른 인벤 작업처럼 DB 트랜잭션 성공 뒤에만 메모리·클라에 반영.
/// item_log.reason: 7 연성 · 8 요혼 충전 · 9 순도 낮추기 (migration 006 주석)
/// </summary>
public sealed partial class GameWorld
{
    static void CubeResult(Player p, CubeAction a, CubeResultCode code, long cubeUid = 0, int soul = 0, bool full = false, int weapon = 0) =>
        p.Session.Send(new S2C_CubeResult { Action = a, Code = code, CubeUid = cubeUid, Soul = soul, Full = full, WeaponItemId = weapon });

    /// <summary>가방의 큐브 (없거나 큐브가 아니면 실패 결과를 보내고 false)</summary>
    bool TryBagCube(Player p, CubeAction a, long uid, out InvItem cube, out CubeDef def)
    {
        def = null!;
        if (!p.Items.TryGetValue(uid, out cube!) || cube.Container != 0) { CubeResult(p, a, CubeResultCode.NotFound, uid); return false; }
        if (!_data.Cubes.TryGetValue(cube.ItemId, out def!))
        {
            if (_data.Items.TryGetValue(cube.ItemId, out var it) && it.Type == ItemType.Cube)
                _log.LogError("연성: 큐브 {ItemId} 가 cubes.csv 에 없음 — 데이터 확인 필요", cube.ItemId);
            CubeResult(p, a, CubeResultCode.NotCube, uid);
            return false;
        }
        return true;
    }

    void OnCubeCharge(Player p, long cubeUid, long soulUid)
    {
        const CubeAction A = CubeAction.Charge;
        if (p.Dead) { CubeResult(p, A, CubeResultCode.Dead, cubeUid); return; }
        if (p.InvBusy) { CubeResult(p, A, CubeResultCode.Busy, cubeUid); return; }
        if (!TryBagCube(p, A, cubeUid, out var cube, out var cdef)) return;
        if (!p.Items.TryGetValue(soulUid, out var soul) || soul.Container != 0 || !_data.Souls.TryGetValue(soul.ItemId, out var sdef))
        { CubeResult(p, A, CubeResultCode.NotSoul, cubeUid, cube.Soul, CubeRules.IsFull(cdef, cube.Soul)); return; }

        var check = CubeRules.Charge(cdef.SoulMax, cube.Soul, sdef.Units, soul.Count, out var n);
        if (check == CubeRules.ChargeCheck.Full) { CubeResult(p, A, CubeResultCode.Full, cubeUid, cube.Soul, true); return; }
        if (check == CubeRules.ChargeCheck.TooPure) { CubeResult(p, A, CubeResultCode.TooPure, cubeUid, cube.Soul, false); return; }

        var newSoul = cube.Soul + n * sdef.Units;
        var left = soul.Count - n;
        var charId = p.CharId; var soulItem = soul.ItemId;
        p.InvBusy = true;
        RunDb(p, "cube_charge", async (c, tx) =>
        {
            await c.ExecuteAsync("UPDATE character_item SET soul = @newSoul WHERE item_uid = @cubeUid AND char_id = @charId", new { newSoul, cubeUid, charId }, tx);
            if (left <= 0) await c.ExecuteAsync("DELETE FROM character_item WHERE item_uid = @soulUid AND char_id = @charId", new { soulUid, charId }, tx);
            else await c.ExecuteAsync("UPDATE character_item SET count = @left WHERE item_uid = @soulUid AND char_id = @charId", new { left, soulUid, charId }, tx);
            await InsertLog(c, tx, charId, soulUid, soulItem, -n, 8, cubeUid);
            return null;
        },
        (ok, _) =>
        {
            p.InvBusy = false;
            if (!ok) { CubeResult(p, A, CubeResultCode.DbError, cubeUid, cube.Soul, CubeRules.IsFull(cdef, cube.Soul)); return; }
            cube.Soul = newSoul;
            var delta = new S2C_InventoryDelta { Reason = InventoryReason.Use, Changed = { cube.ToInfo() } };
            if (left <= 0) { p.Items.Remove(soulUid); delta.Removed.Add(soulUid); }
            else { soul.Count = left; delta.Changed.Add(soul.ToInfo()); }
            p.Session.Send(delta);
            CubeResult(p, A, CubeResultCode.Ok, cubeUid, newSoul, CubeRules.IsFull(cdef, newSoul));
        });
    }

    void OnCubeMake(Player p, long cubeUid)
    {
        const CubeAction A = CubeAction.Make;
        if (p.Dead) { CubeResult(p, A, CubeResultCode.Dead, cubeUid); return; }
        if (p.InvBusy) { CubeResult(p, A, CubeResultCode.Busy, cubeUid); return; }
        if (!TryBagCube(p, A, cubeUid, out var cube, out var cdef)) return;
        if (!CubeRules.IsFull(cdef, cube.Soul)) { CubeResult(p, A, CubeResultCode.NotFull, cubeUid, cube.Soul, false); return; }

        var weapon = CubeRules.Pick(cdef, p.Room.Rng);
        if (!_data.Items.ContainsKey(weapon))
        {
            _log.LogError("연성: 큐브 {Cube} 후보 {Weapon} 가 items.csv 에 없음 — 데이터 확인 필요", cube.ItemId, weapon);
            CubeResult(p, A, CubeResultCode.NotCube, cubeUid, cube.Soul, true);
            return;
        }
        // 결과는 요괴병기 창고 빈 칸 (원작 "연성에 성공하였습니다. 관리창에서 확인해주십시오" s_00508, 창고 가득 −8 s_01604 — 18-요괴병기_메뉴.md)
        var bankSlot = CubeBankSlot(p);
        if (bankSlot == -2) { CubeResult(p, A, CubeResultCode.NoMenu, cubeUid, cube.Soul, true); return; }
        if (bankSlot < 0) { CubeResult(p, A, CubeResultCode.BankFull, cubeUid, cube.Soul, true); return; }
        var charId = p.CharId; var slot = (short)bankSlot; var cubeItem = cube.ItemId; var bankC = ArmMenuRules.BankContainer;
        p.InvBusy = true;
        RunDb(p, "cube_make", async (c, tx) =>
        {
            await c.ExecuteAsync("DELETE FROM character_item WHERE item_uid = @cubeUid AND char_id = @charId", new { cubeUid, charId }, tx);
            var uid = await c.ExecuteScalarAsync<long>(
                "INSERT INTO character_item (char_id, item_id, container, slot, count) VALUES (@charId, @weapon, @bankC, @slot, 1); SELECT LAST_INSERT_ID();",
                new { charId, weapon, bankC, slot }, tx);
            await InsertLog(c, tx, charId, cubeUid, cubeItem, -1, 7, null);
            await InsertLog(c, tx, charId, uid, weapon, 1, 7, cubeItem);
            return uid;
        },
        (ok, result) =>
        {
            p.InvBusy = false;
            if (!ok) { CubeResult(p, A, CubeResultCode.DbError, cubeUid, cube.Soul, true); return; }
            var uid = (long)result!;
            p.Items.Remove(cubeUid);
            var made = new InvItem { Uid = uid, ItemId = weapon, Container = bankC, Slot = slot, Count = 1 };
            p.Items[uid] = made;
            p.Session.Send(new S2C_InventoryDelta { Reason = InventoryReason.Use, Removed = { cubeUid }, Changed = { made.ToInfo() } });
            CubeResult(p, A, CubeResultCode.Ok, cubeUid, 0, false, weapon);
            _log.LogInformation("연성: 캐릭터 {Char} 큐브 {Cube} → 요괴병기 {Weapon}", charId, cubeItem, weapon);
        });
    }

    void OnSoulConvert(Player p, long soulUid)
    {
        const CubeAction A = CubeAction.Convert;
        if (p.Dead) { CubeResult(p, A, CubeResultCode.Dead); return; }
        if (p.InvBusy) { CubeResult(p, A, CubeResultCode.Busy); return; }
        if (!p.Items.TryGetValue(soulUid, out var soul) || soul.Container != 0 || !_data.Souls.ContainsKey(soul.ItemId))
        { CubeResult(p, A, CubeResultCode.NotSoul); return; }
        var lower = CubeRules.LowerSoul(_data, soul.ItemId);
        if (lower == null || !_data.Items.TryGetValue(lower.ItemId, out var lowDef)) { CubeResult(p, A, CubeResultCode.CannotConvert); return; }

        // 1개 뺀 가방으로 계획 (마지막 1개면 그 칸이 비어 새 요혼이 들어갈 수 있음)
        var left = soul.Count - 1;
        var bag = BagSlots(p);
        if (left <= 0) bag.RemoveAll(s => s.ItemUid == soulUid);
        else bag.First(s => s.ItemUid == soulUid).Count = left;
        var plan = BagPlanner.PlanAdd(bag, lowDef, CubeRules.ConvertCount);
        if (plan == null) { CubeResult(p, A, CubeResultCode.BagFull); return; }

        var charId = p.CharId; var fromItem = soul.ItemId;
        p.InvBusy = true;
        RunDb(p, "soul_convert", async (c, tx) =>
        {
            if (left <= 0) await c.ExecuteAsync("DELETE FROM character_item WHERE item_uid = @soulUid AND char_id = @charId", new { soulUid, charId }, tx);
            else await c.ExecuteAsync("UPDATE character_item SET count = @left WHERE item_uid = @soulUid AND char_id = @charId", new { left, soulUid, charId }, tx);
            await InsertLog(c, tx, charId, soulUid, fromItem, -1, 9, null);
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
                await InsertLog(c, tx, charId, uid, op.ItemId, op.Added, 9, fromItem);
                changed.Add(new ItemSlotInfo { ItemUid = uid, ItemId = op.ItemId, Container = 0, Slot = (short)op.SlotIndex, Count = op.NewCount });
            }
            return changed;
        },
        (ok, result) =>
        {
            p.InvBusy = false;
            if (!ok) { CubeResult(p, A, CubeResultCode.DbError); return; }
            var delta = new S2C_InventoryDelta { Reason = InventoryReason.Use };
            if (left <= 0) { p.Items.Remove(soulUid); delta.Removed.Add(soulUid); }
            else { soul.Count = left; delta.Changed.Add(soul.ToInfo()); }
            foreach (var it in (List<ItemSlotInfo>)result!) { p.Items[it.ItemUid] = InvItem.From(it); delta.Changed.Add(it); }
            p.Session.Send(delta);
            CubeResult(p, A, CubeResultCode.Ok);
        });
    }

    // ------------------------------------------------------------------ 테스트용

    /// <summary>테스트용: 플레이어 메모리의 아이템 충전량</summary>
    internal int DebugItemSoul(long charId, long uid) => _players[charId].Items.TryGetValue(uid, out var i) ? i.Soul : -1;
}
