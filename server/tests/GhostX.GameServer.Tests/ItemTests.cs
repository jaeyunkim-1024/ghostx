using Dapper;
using GhostX.GameServer.World;
using GhostX.Server.Core;
using GhostX.Shared.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;

namespace GhostX.GameServer.Tests;

/// <summary>W10: 드롭·줍기·인벤·장비·포션·골드 + 원작 마을 120 이동 판정 (실제 서버·소켓·MySQL)</summary>
[Collection("game")]
public class ItemTests
{
    readonly GameServerFixture _f;
    public ItemTests(GameServerFixture f) => _f = f;

    GameWorld World => _f.Host.Services.GetRequiredService<GameWorld>();

    async Task<GameServerFixture.Joined> EnterDungeonAsync(Func<long, Task>? beforeJoin = null)
    {
        var j = await _f.JoinAsync(beforeJoin: beforeJoin);
        await j.Client.SendAsync(new C2S_DungeonEnterReq { MapId = 10010004 });
        await j.Client.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 10010004);
        await j.Client.SendAsync(new C2S_MapReady { MapId = 10010004 });
        await World.InvokeAsync(() => { World.DebugClearMonsters(j.CharId); return 0; });
        return j;
    }

    static async Task<T> Db<T>(string sql, object args)
    {
        await using var c = new MySqlConnection(GameServerFixture.TestDb);
        return (await c.ExecuteScalarAsync<T>(sql, args))!;
    }

    /// <summary>쿨타임마다 기본 공격 — 대상이 죽고 0.5초 뒤까지 받은 메시지 전부</summary>
    static async Task<List<object>> KillAsync(TestClient c, long target)
    {
        var got = new List<object>();
        uint seq = 500;
        await c.SendAsync(new C2S_SetArmed { Armed = true });   // 합체해야 공격 가능
        for (int i = 0; i < 12; i++)
        {
            await c.SendAsync(new C2S_UseSkill { Seq = seq++, SkillId = 3001, TargetId = target });
            var end = DateTime.UtcNow.AddMilliseconds(850);
            bool dead = false;
            while (!dead)
            {
                var left = (int)(end - DateTime.UtcNow).TotalMilliseconds;
                if (left <= 0) break;
                object? m;
                try { m = await c.ReceiveAsync(left); } catch (OperationCanceledException) { break; }
                if (m == null) break;
                got.Add(m);
                dead = m is S2C_EntityDie d && d.EntityId == target;
            }
            if (dead) break;
        }
        var tail = DateTime.UtcNow.AddMilliseconds(500);
        while (DateTime.UtcNow < tail)
        {
            try { var m = await c.ReceiveAsync((int)Math.Max(1, (tail - DateTime.UtcNow).TotalMilliseconds)); if (m == null) break; got.Add(m); }
            catch (OperationCanceledException) { break; }
        }
        Assert.Contains(got, m => m is S2C_EntityDie d && d.EntityId == target);
        return got;
    }

    [DbFact]
    public async Task Boss_kill_drops_boxes_that_pop_out_and_are_auto_picked_up_when_walked_over()
    {
        var j = await EnterDungeonAsync();
        await using var c = j.Client;
        var potionUid = j.Auth.Items.Single(i => i.ItemId == 2001).ItemUid;
        var boss = await World.InvokeAsync(() => World.DebugSpawn(j.CharId, 1004, 0, 1.0f, 1));
        var got = await KillAsync(c, boss);

        var gold = got.OfType<S2C_GoldDelta>().Single();
        Assert.InRange(gold.Delta, 150, 200);
        // 처치 BP (2026-11-25: BP = 사냥): 보스 1004 (원작 Lv12) = 10~30 (B안), 서버 랜덤
        var bp = got.OfType<S2C_BpDelta>().Single();
        Assert.InRange(bp.Delta, 10, 30);
        Assert.Equal(bp.Delta, bp.Bp);   // 새 캐릭터는 0 에서 시작
        Assert.Equal(1004, bp.MonsterId);
        // 원작 (03-몬스터_전투_UI.md §6-1): 몬스터 자리에서 상자가 튀어나와 반경 1.0(상자 3개 이하)~2.0 안에 떨어짐
        var spawn = got.OfType<S2C_DropSpawn>().Single();
        var potionDrop = spawn.Drops.First(d => d.ItemId == 2001);
        Assert.Equal(5, potionDrop.Count);
        Assert.Equal(boss, potionDrop.SourceEntityId);
        Assert.All(spawn.Drops, d => Assert.Equal(new[] { j.CharId }, d.OwnerIds));
        Assert.All(spawn.Drops, d => Assert.InRange(d.OwnMsLeft, 8000, 10000));
        float radius = spawn.Drops.Count <= 3 ? 1.0f : spawn.Drops.Count <= 6 ? 1.4f : 2.0f;
        Assert.All(spawn.Drops, d => Assert.True(MathF.Sqrt((d.X - d.FromX) * (d.X - d.FromX) + (d.Z - d.FromZ) * (d.Z - d.FromZ)) < radius + 0.001f));
        Assert.All(spawn.Drops, d => Assert.InRange(d.LandMsLeft, 0, 750 + (int)(radius * 500) + 1));

        // 상자 가까이 가면(반경 AutoPickupRange 안) 서버가 저절로 주움 → 룸에 DropDespawn(주운 사람) → 본인에게 InventoryDelta(Pickup).
        // 착지점이 처음부터 반경 안이면 이미 주워졌을 수 있음
        S2C_InventoryDelta? delta = got.OfType<S2C_InventoryDelta>().FirstOrDefault(d => d.Changed.Any(x => x.ItemUid == potionUid));
        if (delta == null)
        {
            await World.InvokeAsync(() => { World.DebugMovePlayer(j.CharId, potionDrop.X + 0.3f, potionDrop.Z); return 0; });
            if (!got.OfType<S2C_DropDespawn>().Any(d => d.DropId == potionDrop.DropId))
                await c.ReceiveUntilAsync<S2C_DropDespawn>(d => d.DropId == potionDrop.DropId && d.PickerId == j.CharId, 5000);
            delta = await c.ReceiveUntilAsync<S2C_InventoryDelta>(d => d.Changed.Any(x => x.ItemUid == potionUid), 5000);
        }
        Assert.Equal(InventoryReason.Pickup, delta.Reason);
        var slot = delta.Changed.Single(x => x.ItemUid == potionUid);
        Assert.Equal(15, slot.Count);
        Assert.Equal(15, await Db<int>("SELECT count FROM character_item WHERE item_uid = @potionUid", new { potionUid }));
        Assert.Equal(5, await Db<int>("SELECT delta FROM item_log WHERE char_id = @id AND reason = 1 AND item_id = 2001 AND ref = 1004", new { id = j.CharId }));

        // 골드는 퇴장 때 저장
        await c.DisposeAsync();
        long saved = 0;
        for (var end = DateTime.UtcNow.AddSeconds(5); DateTime.UtcNow < end; await Task.Delay(100))
            if ((saved = await Db<long>("SELECT gold FROM `character` WHERE char_id = @id", new { id = j.CharId })) > 0) break;
        Assert.Equal(gold.Gold, saved);
        Assert.Equal(bp.Bp, await Db<long>("SELECT bp FROM `character` WHERE char_id = @id", new { id = j.CharId }));   // BP 도 같이 저장
    }

    [DbFact]
    public async Task Auto_pickup_respects_ownership_and_range()
    {
        var j = await EnterDungeonAsync();
        await using var c = j.Client;
        // 남의 파티 독점 상자는 발밑이어도 안 주워짐
        var drop = await World.InvokeAsync(() => World.DebugPlaceDrop(j.CharId, 2002, 1, 0.3f, 0.3f, 999999));
        await c.ExpectNoneAsync<S2C_DropDespawn>(d => d.DropId == drop, 400);

        // 독점이 풀리면 저절로 주워짐 (줍기 요청 없음)
        await World.InvokeAsync(() => { World.DebugExpireDropOwnership(j.CharId); return 0; });
        await c.ReceiveUntilAsync<S2C_DropDespawn>(d => d.DropId == drop && d.PickerId == j.CharId);
        var d = await c.ReceiveUntilAsync<S2C_InventoryDelta>();
        Assert.Equal(2002, d.Changed.Single().ItemId);
        Assert.Equal(1, d.Changed.Single().Slot);   // 새 칸 (0 번은 물약)

        // 반경(2.5, 사용자 지정 — 원작 0.8 과 다름) 밖(3.0)은 안 주워지고, 반경 안으로 걸어가면 주워짐
        Assert.Equal(2.5f, GameWorld.AutoPickupRange);
        var far = await World.InvokeAsync(() => World.DebugPlaceDrop(j.CharId, 2002, 1, 3.0f, 0f, j.CharId));
        await c.ExpectNoneAsync<S2C_DropDespawn>(x => x.DropId == far, 400);
        var at = (await World.InvokeAsync(() => World.DebugDrops(j.CharId))).Single(x => x.Id == far);
        await World.InvokeAsync(() => { World.DebugMovePlayer(j.CharId, at.X - 2.3f, at.Z); return 0; });
        await c.ReceiveUntilAsync<S2C_DropDespawn>(x => x.DropId == far && x.PickerId == j.CharId);
        Assert.Equal(2, (await c.ReceiveUntilAsync<S2C_InventoryDelta>()).Changed.Single().Count);
    }

    [DbFact]
    public async Task Auto_pickup_takes_every_box_in_range_at_once_nearest_first()
    {
        var j = await EnterDungeonAsync();
        await using var c = j.Client;
        // 독점(999999) 으로 깔아 두고 한 번에 풀어서, 같은 틱에 반경 안 세 상자가 다 후보가 되게 함
        var (d20, d10, d15) = await World.InvokeAsync(() => (
            World.DebugPlaceDrop(j.CharId, 2002, 1, 2.0f, 0f, 999999),
            World.DebugPlaceDrop(j.CharId, 2002, 1, 1.0f, 0f, 999999),
            World.DebugPlaceDrop(j.CharId, 2201, 1, 0f, 1.5f, 999999)));
        await World.InvokeAsync(() => { World.DebugExpireDropOwnership(j.CharId); return 0; });

        // 가까운 순서로 치워짐 (1.0 → 1.5 → 2.0), 인벤 변경은 한 번
        var order = new List<long>();
        while (order.Count < 3)
            order.Add((await c.ReceiveUntilAsync<S2C_DropDespawn>(x => x.PickerId == j.CharId && x.DropId is var id && (id == d20 || id == d10 || id == d15))).DropId);
        Assert.Equal(new[] { d10, d15, d20 }, order);
        var delta = await c.ReceiveUntilAsync<S2C_InventoryDelta>();
        Assert.Equal(InventoryReason.Pickup, delta.Reason);
        // 마력 물약 두 상자는 같은 묶음 안에서 새 칸 하나에 쌓임 (2개), 방어구는 다른 새 칸
        Assert.Equal(2, delta.Changed.Single(x => x.ItemId == 2002).Count);
        Assert.Single(delta.Changed, x => x.ItemId == 2201);
        Assert.Equal(1, await Db<int>("SELECT COUNT(*) FROM character_item WHERE char_id = @id AND item_id = 2002", new { id = j.CharId }));
        Assert.Equal(2, await Db<int>("SELECT SUM(delta) FROM item_log WHERE char_id = @id AND reason = 1 AND item_id = 2002", new { id = j.CharId }));
    }

    [DbFact]
    public async Task Drops_on_the_floor_are_sent_again_on_map_ready()
    {
        var a = await EnterDungeonAsync();
        await using var ca = a.Client;
        var drop = await World.InvokeAsync(() => World.DebugPlaceDrop(a.CharId, 2002, 1, 5f, 5f, a.CharId));
        var seen = await ca.ReceiveUntilAsync<S2C_DropSpawn>(s => s.Drops.Any(x => x.DropId == drop));
        Assert.Equal(0, seen.Drops.Single(x => x.DropId == drop).LandMsLeft);   // 이미 바닥
        // 같은 인스턴스에 새로 들어온 사람은 C2S_MapReady 때 지금 바닥 상자를 받음
        var again = new C2S_MapReady { MapId = 10010004 };
        await World.InvokeAsync(() => { World.DebugResetReady(a.CharId); return 0; });
        await ca.SendAsync(again);
        await ca.ReceiveUntilAsync<S2C_DropSpawn>(s => s.Drops.Any(x => x.DropId == drop));
    }

    [DbFact]
    public async Task Full_bag_refuses_pickup()
    {
        // 가방 1~89 칸을 재료 99개(가득 찬 묶음)로 채움 → 0 번 물약까지 90칸 (BagPlanner.BagSlots)
        var j = await EnterDungeonAsync(async ch =>
        {
            await using var conn = new MySqlConnection(GameServerFixture.TestDb);
            for (int s = 1; s < GhostX.Shared.Rules.BagPlanner.BagSlots; s++)
                await conn.ExecuteAsync("INSERT INTO character_item (char_id, item_id, container, slot, count) VALUES (@ch, 2901, 0, @s, 99)", new { ch, s });
        });
        await using var c = j.Client;
        var drop = await World.InvokeAsync(() => World.DebugPlaceDrop(j.CharId, 2201, 1, 0.5f, 0, j.CharId));
        // 원작: 실패 통보 s_01983 "아이템 획득 실패!" → 상자는 바닥에 남고 2초 뒤 다시 시도 (상태 7)
        var fail = await c.ReceiveUntilAsync<S2C_ItemResult>();
        Assert.Equal((ItemResultCode.BagFull, GameWorld.LootFailText), (fail.Code, fail.Message));
        Assert.Contains(await World.InvokeAsync(() => World.DebugDrops(j.CharId)), x => x.Id == drop);
        await c.ExpectNoneAsync<S2C_ItemResult>(_ => true, 1500);   // 2초 안엔 다시 안 함
        Assert.Equal(ItemResultCode.BagFull, (await c.ReceiveUntilAsync<S2C_ItemResult>(timeoutMs: 2000)).Code);

        // 물약은 0 번 칸 묶음에 들어가므로 됨 (방어구 상자는 계속 남아 있음)
        await World.InvokeAsync(() => { World.DebugClearDrops(j.CharId); return 0; });
        var potion = await World.InvokeAsync(() => World.DebugPlaceDrop(j.CharId, 2001, 3, 0.5f, 0, j.CharId));
        Assert.Equal(13, (await c.ReceiveUntilAsync<S2C_InventoryDelta>()).Changed.Single().Count);
    }

    [DbFact]
    public async Task Equip_greatsword_changes_family_and_stats_then_unequip()
    {
        var j = await EnterDungeonAsync();
        await using var c = j.Client;
        await World.InvokeAsync(() => World.DebugPlaceDrop(j.CharId, 30001, 1, 0.5f, 0, j.CharId));   // 발밑 → 자동 줍기
        var sword = (await c.ReceiveUntilAsync<S2C_InventoryDelta>()).Changed.Single();

        await c.SendAsync(new C2S_Equip { ItemUid = sword.ItemUid });
        var eq = await c.ReceiveUntilAsync<S2C_InventoryDelta>(d => d.Reason == InventoryReason.Equip);
        Assert.Contains(eq.Changed, x => x.ItemUid == sword.ItemUid && x.Container == 1 && x.Slot == 0);
        Assert.Contains(eq.Changed, x => x.ItemId == 10001 && x.Container == 0 && x.Slot == sword.Slot);   // 세검은 대검 자리로
        var changed = await c.ReceiveUntilAsync<S2C_EquipChanged>(e => e.EntityId == j.CharId);
        Assert.Equal((30001, 3), (changed.WeaponItemId, changed.FamilyId));
        var st = await World.InvokeAsync(() => World.DebugPlayer(j.CharId));
        Assert.Equal(3, st.FamilyId);
        Assert.Equal(106f, st.Atk, 3);         // 10 + 모비딕 원작 공격 93 (계열 배율 없음 — 원작) + 모비딕 stat 힘 1 × str_atk 3 (2026-11-28 EQUIP — 요괴병기 힘기체속인이 스탯에 더해짐, 28 문서 §5)
        Assert.Equal(1281, st.MaxHp);          // 1220 × 1.05
        Assert.Equal(1, await Db<int>("SELECT container FROM character_item WHERE item_uid = @u", new { u = sword.ItemUid }));

        await c.SendAsync(new C2S_Unequip { EquipSlot = 0 });
        await c.ReceiveUntilAsync<S2C_InventoryDelta>(d => d.Reason == InventoryReason.Equip && d.Changed.Any(x => x.ItemUid == sword.ItemUid && x.Container == 0));
        var bare = await World.InvokeAsync(() => World.DebugPlayer(j.CharId));
        Assert.Equal(0, bare.FamilyId);
        Assert.Equal(10f, bare.Atk, 3);

        // 물약은 장착 못 함
        await c.SendAsync(new C2S_Equip { ItemUid = j.Auth.Items.Single(i => i.ItemId == 2001).ItemUid });
        Assert.Equal(ItemResultCode.NotEquipment, (await c.ReceiveUntilAsync<S2C_ItemResult>()).Code);
    }

    [DbFact]
    public async Task Carried_weapons_wait_slots_and_swap()
    {
        // 원작 userbar: 활성 1 + 대기 2 (11-요괴병기_교체.md). 대기 칸은 스탯에 안 들어가고, 교체하면 활성 무기·계열이 바뀜
        var j = await EnterDungeonAsync();
        await using var c = j.Client;
        await World.InvokeAsync(() => World.DebugPlaceDrop(j.CharId, 30001, 1, 0.5f, 0, j.CharId));   // 발밑 → 자동 줍기
        var big = (await c.ReceiveUntilAsync<S2C_InventoryDelta>()).Changed.Single();

        // 대기 칸이 비었으면 교체 거절
        await c.SendAsync(new C2S_SwapWeapon { WaitSlot = 0 });
        Assert.Equal(ItemResultCode.NotFound, (await c.ReceiveUntilAsync<S2C_ItemResult>()).Code);

        await c.SendAsync(new C2S_SetWaitWeapon { ItemUid = big.ItemUid, WaitSlot = 1 });
        var put = await c.ReceiveUntilAsync<S2C_InventoryDelta>(d => d.Reason == InventoryReason.Equip);
        Assert.Contains(put.Changed, x => x.ItemUid == big.ItemUid && x.Container == 1 && x.Slot == 3);
        var st = await World.InvokeAsync(() => World.DebugPlayer(j.CharId));
        Assert.Equal(1, st.FamilyId);   // 대기 칸 대검은 스탯·계열에 안 들어감

        await c.SendAsync(new C2S_SwapWeapon { WaitSlot = 0 });
        var sw = await c.ReceiveUntilAsync<S2C_InventoryDelta>(d => d.Reason == InventoryReason.Equip && d.Changed.Any(x => x.ItemUid == big.ItemUid && x.Slot == 0));
        Assert.Contains(sw.Changed, x => x.ItemId == 10001 && x.Container == 1 && x.Slot == 4);   // 돌려 바꾸기: 활성 → 대기2
        var changed = await c.ReceiveUntilAsync<S2C_EquipChanged>(e => e.EntityId == j.CharId);
        Assert.Equal((30001, 3), (changed.WeaponItemId, changed.FamilyId));
        Assert.Equal(0, await Db<int>("SELECT slot FROM character_item WHERE item_uid = @u", new { u = big.ItemUid }));

        await c.SendAsync(new C2S_SwapWeapon { WaitSlot = 2 });
        await c.ReceiveUntilAsync<S2C_EquipChanged>(e => e.EntityId == j.CharId && e.WeaponItemId == 10001);
    }

    [DbFact]
    public async Task Potion_heals_consumes_and_has_cooldown_and_discard_logs()
    {
        var j = await _f.JoinAsync();
        await using var c = j.Client;
        var uid = j.Auth.Items.Single(i => i.ItemId == 2001).ItemUid;
        await World.InvokeAsync(() => { World.DebugSetPlayer(j.CharId, hp: 10); return 0; });

        await c.SendAsync(new C2S_UseItem { ItemUid = uid });
        await c.SendAsync(new C2S_UseItem { ItemUid = uid });
        Assert.Equal(ItemResultCode.Cooldown, (await c.ReceiveUntilAsync<S2C_ItemResult>()).Code);
        Assert.Equal(9, (await c.ReceiveUntilAsync<S2C_InventoryDelta>(d => d.Reason == InventoryReason.Use)).Changed.Single().Count);
        // 10 + 1200 (원작 삼각김밥 값). 자연 회복 25/초가 끼어도 최대 1220 에서 멈춤
        Assert.InRange((await c.ReceiveUntilAsync<S2C_SelfStats>(s => s.Hp >= 1210)).Hp, 1210, 1220);
        Assert.Equal(1, await Db<int>("SELECT COUNT(*) FROM item_log WHERE char_id = @id AND reason = 2 AND delta = -1", new { id = j.CharId }));

        // 버리기 4개 → 5 남음, 나머지 전부 → 칸 삭제
        await c.SendAsync(new C2S_DiscardItem { ItemUid = uid, Count = 4 });
        Assert.Equal(5, (await c.ReceiveUntilAsync<S2C_InventoryDelta>(d => d.Reason == InventoryReason.Discard)).Changed.Single().Count);
        await c.SendAsync(new C2S_DiscardItem { ItemUid = uid, Count = 0 });
        Assert.Equal(uid, (await c.ReceiveUntilAsync<S2C_InventoryDelta>(d => d.Reason == InventoryReason.Discard)).Removed.Single());
        Assert.Equal(0, await Db<int>("SELECT COUNT(*) FROM character_item WHERE item_uid = @uid", new { uid }));

        // 퀵슬롯 저장 → 다시 접속하면 AuthResult 에
        await c.SendAsync(new C2S_SetQuickslot { Slot = 2, Kind = QuickslotKind.Skill, RefId = 3001 });
        for (var end = DateTime.UtcNow.AddSeconds(3); DateTime.UtcNow < end; await Task.Delay(50))
            if (await Db<int>("SELECT COUNT(*) FROM character_quickslot WHERE char_id = @id", new { id = j.CharId }) == 1) break;
        Assert.Equal(3001L, await Db<long>("SELECT ref_id FROM character_quickslot WHERE char_id = @id AND slot = 2", new { id = j.CharId }));
    }

    [DbFact]
    public async Task Town_120_walk_area_blocks_moves_off_the_original_rangelist()
    {
        // 포털(원작 시티맵 출구) 위: 안쪽 한 걸음은 되고, 맵 밖(z < −34)은 MoveCorrect
        var j = await _f.JoinAsync();
        await using var c = j.Client;
        Assert.Equal(GameServerFixture.TownId, j.Enter.MapId);
        await Task.Delay(400);
        await c.SendAsync(new C2S_Move { Seq = 1, X = GameServerFixture.PortalX, Z = GameServerFixture.PortalZ + 1.0f });
        await c.ExpectNoneAsync<S2C_MoveCorrect>(m => m.Seq == 1, 300);
        await Task.Delay(400);
        await c.SendAsync(new C2S_Move { Seq = 2, X = GameServerFixture.PortalX, Z = -34.5f });
        var corr = await c.ReceiveUntilAsync<S2C_MoveCorrect>(m => m.Seq == 2);
        Assert.Equal(GameServerFixture.PortalZ + 1.0f, corr.Z, 3);
    }

    [DbFact]
    public async Task Old_coordinates_outside_walk_area_start_at_town_spawn()
    {
        var j = await _f.JoinAsync(posX: 0, posZ: 0);   // 예전 임시 마을 원점 — 120 의 걷는 곳 밖
        await using var c = j.Client;
        Assert.Equal(GameServerFixture.SpawnX, j.Enter.Self.X, 3);
        Assert.Equal(GameServerFixture.SpawnZ, j.Enter.Self.Z, 3);
    }

    [Fact]
    public void Walk_json_parses_and_spawn_and_portal_are_walkable()
    {
        var dir = GxData.FindDataDir(new ConfigurationBuilder().AddEnvironmentVariables().Build());   // Data__Dir (artifacts 경로 빌드)
        var a = GxData.ParseWalk(File.ReadAllText(Path.Combine(dir, "maps", "map_120_walk.json")));
        Assert.Equal(120, a.MapId);
        Assert.True(a.IsWalkable(GameServerFixture.SpawnX, GameServerFixture.SpawnZ));
        Assert.True(a.IsWalkable(GameServerFixture.PortalX, GameServerFixture.PortalZ));
        Assert.Equal(4000, a.ExitAt(GameServerFixture.PortalX, GameServerFixture.PortalZ)!.Code);
        Assert.False(a.IsWalkable(0, 0));
        Assert.False(a.IsWalkable(-118.5f, -16f));   // keepout (계단·단차 추정)
        Assert.Equal(2, a.Keepouts.Count);
    }

    [DbFact]
    public async Task Runtime_settings_scale_exp_and_respawn()
    {
        var s = new RuntimeSettings();
        Assert.True(s.Apply("drop.1001.g2", 0.5));
        Assert.True(s.Apply("respawn.1003", 5));
        Assert.True(s.Apply("exp.mult", 2));
        Assert.False(s.Apply("nope", 1));
        // BP: 몬스터별 min/max 덮어쓰기 (한쪽만 있으면 다른 쪽은 CSV), min > max 면 max 로
        Assert.True(s.Apply("bp.1001.max", 10));
        Assert.Equal((1, 10), s.BpRangeFor(1001, 1, 2));
        Assert.True(s.Apply("bp.1001.min", 20));
        Assert.Equal((10, 10), s.BpRangeFor(1001, 1, 2));
        Assert.True(s.Apply("bp.mult", 3));
        Assert.Equal(3f, s.BpMult);
        Assert.False(s.Apply("bp.1001", 1));
        Assert.Equal((3, 6), s.BpRangeFor(1003, 3, 6));
        Assert.Equal(0.5f, s.DropGroupChance[(1001, 2)]);
        Assert.Equal(5f, s.RespawnFor(1003, 60));
        s.Apply("respawn.mult", 0.5);
        Assert.Equal(10f, s.RespawnFor(1001, 20));
        Assert.Equal(2.5f, s.RespawnFor(1003, 60));   // 설계 §4-8 순서: 몬스터별 덮어쓰기 5초 → 전체 배율 0.5

        // exp.mult 2 → 미글 exp(표 값 17 × k) × 2
        int migExp = _f.Host.Services.GetRequiredService<GhostX.Shared.Data.GameData>().Monsters[1001].Exp;
        var j = await EnterDungeonAsync();
        await using var c = j.Client;
        await World.InvokeAsync(() => { World.Settings.ExpMult = 2f; return 0; });
        try
        {
            var a = await World.InvokeAsync(() => World.DebugSpawn(j.CharId, 1001, 0, 1.0f, 1));
            var got = await KillAsync(c, a);
            Assert.Equal(migExp * 2, got.OfType<S2C_ExpGain>().Single().Gained);
        }
        finally { await World.InvokeAsync(() => { World.Settings.Reset(); return 0; }); }
    }
}
