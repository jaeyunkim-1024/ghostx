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
        await j.Client.SendAsync(new C2S_DungeonEnterReq { MapId = 101 });
        await j.Client.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 101);
        await j.Client.SendAsync(new C2S_MapReady { MapId = 101 });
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
    public async Task Boss_kill_gives_gold_and_drops_and_owner_picks_up_into_existing_stack()
    {
        var j = await EnterDungeonAsync();
        await using var c = j.Client;
        var boss = await World.InvokeAsync(() => World.DebugSpawn(j.CharId, 1004, 0, 1.0f, 1));
        var got = await KillAsync(c, boss);

        var gold = got.OfType<S2C_GoldDelta>().Single();
        Assert.InRange(gold.Delta, 150, 200);
        var drops = got.OfType<S2C_DropSpawn>().SelectMany(d => d.Drops).ToList();
        Assert.Contains(drops, d => d.ItemId == 2001 && d.Count == 5);
        Assert.All(drops, d => Assert.Equal(new[] { j.CharId }, d.OwnerIds));
        Assert.All(drops, d => Assert.InRange(d.OwnMsLeft, 8000, 10000));

        // 물약 5개 줍기 → 가방 0번 칸(물약 10)에 쌓여 15
        var potionUid = j.Auth.Items.Single(i => i.ItemId == 2001).ItemUid;
        var potionDrop = drops.First(d => d.ItemId == 2001);
        await c.SendAsync(new C2S_Pickup { DropId = potionDrop.DropId });
        // 서버 순서: 룸에 DropDespawn → 본인에게 InventoryDelta (둘 다 DB 성공 뒤)
        await c.ReceiveUntilAsync<S2C_DropDespawn>(d => d.DropId == potionDrop.DropId && d.PickerId == j.CharId);
        var delta = await c.ReceiveUntilAsync<S2C_InventoryDelta>();
        Assert.Equal(InventoryReason.Pickup, delta.Reason);
        var slot = delta.Changed.Single();
        Assert.Equal((potionUid, 15), (slot.ItemUid, slot.Count));
        Assert.Equal(15, await Db<int>("SELECT count FROM character_item WHERE item_uid = @potionUid", new { potionUid }));
        Assert.Equal(5, await Db<int>("SELECT delta FROM item_log WHERE char_id = @id AND reason = 1 AND item_id = 2001 AND ref = 1004", new { id = j.CharId }));

        // 같은 드롭 다시 → 없음
        await c.SendAsync(new C2S_Pickup { DropId = potionDrop.DropId });
        Assert.Equal(ItemResultCode.NotFound, (await c.ReceiveUntilAsync<S2C_ItemResult>()).Code);

        // 골드는 퇴장 때 저장
        await c.DisposeAsync();
        long saved = 0;
        for (var end = DateTime.UtcNow.AddSeconds(5); DateTime.UtcNow < end; await Task.Delay(100))
            if ((saved = await Db<long>("SELECT gold FROM `character` WHERE char_id = @id", new { id = j.CharId })) > 0) break;
        Assert.Equal(gold.Gold, saved);
    }

    [DbFact]
    public async Task Others_cannot_take_owned_drop_until_ownership_ends_and_distance_is_checked()
    {
        var j = await EnterDungeonAsync();
        await using var c = j.Client;
        var drop = await World.InvokeAsync(() => World.DebugPlaceDrop(j.CharId, 2002, 1, 0.5f, 0.5f, 999999));
        await c.SendAsync(new C2S_Pickup { DropId = drop });
        Assert.Equal(ItemResultCode.NotOwner, (await c.ReceiveUntilAsync<S2C_ItemResult>()).Code);

        await World.InvokeAsync(() => { World.DebugExpireDropOwnership(j.CharId); return 0; });
        await c.SendAsync(new C2S_Pickup { DropId = drop });
        var d = await c.ReceiveUntilAsync<S2C_InventoryDelta>();
        Assert.Equal(2002, d.Changed.Single().ItemId);
        Assert.Equal(1, d.Changed.Single().Slot);   // 새 칸 (0 번은 물약)

        var far = await World.InvokeAsync(() => World.DebugPlaceDrop(j.CharId, 2002, 1, 10f, 10f, j.CharId));
        await c.SendAsync(new C2S_Pickup { DropId = far });
        Assert.Equal(ItemResultCode.TooFar, (await c.ReceiveUntilAsync<S2C_ItemResult>()).Code);
    }

    [DbFact]
    public async Task Full_bag_refuses_pickup()
    {
        // 가방 1~29 칸을 재료 99개(가득 찬 묶음)로 채움 → 0 번 물약까지 30칸
        var j = await EnterDungeonAsync(async ch =>
        {
            await using var conn = new MySqlConnection(GameServerFixture.TestDb);
            for (int s = 1; s < 30; s++)
                await conn.ExecuteAsync("INSERT INTO character_item (char_id, item_id, container, slot, count) VALUES (@ch, 2901, 0, @s, 99)", new { ch, s });
        });
        await using var c = j.Client;
        var drop = await World.InvokeAsync(() => World.DebugPlaceDrop(j.CharId, 2201, 1, 0.5f, 0, j.CharId));
        await c.SendAsync(new C2S_Pickup { DropId = drop });
        Assert.Equal(ItemResultCode.BagFull, (await c.ReceiveUntilAsync<S2C_ItemResult>()).Code);

        // 물약은 0 번 칸 묶음에 들어가므로 됨
        var potion = await World.InvokeAsync(() => World.DebugPlaceDrop(j.CharId, 2001, 3, 0.5f, 0, j.CharId));
        await c.SendAsync(new C2S_Pickup { DropId = potion });
        Assert.Equal(13, (await c.ReceiveUntilAsync<S2C_InventoryDelta>()).Changed.Single().Count);
    }

    [DbFact]
    public async Task Equip_greatsword_changes_family_and_stats_then_unequip()
    {
        var j = await EnterDungeonAsync();
        await using var c = j.Client;
        var drop = await World.InvokeAsync(() => World.DebugPlaceDrop(j.CharId, 30001, 1, 0.5f, 0, j.CharId));
        await c.SendAsync(new C2S_Pickup { DropId = drop });
        var sword = (await c.ReceiveUntilAsync<S2C_InventoryDelta>()).Changed.Single();

        await c.SendAsync(new C2S_Equip { ItemUid = sword.ItemUid });
        var eq = await c.ReceiveUntilAsync<S2C_InventoryDelta>(d => d.Reason == InventoryReason.Equip);
        Assert.Contains(eq.Changed, x => x.ItemUid == sword.ItemUid && x.Container == 1 && x.Slot == 0);
        Assert.Contains(eq.Changed, x => x.ItemId == 10001 && x.Container == 0 && x.Slot == sword.Slot);   // 세검은 대검 자리로
        var changed = await c.ReceiveUntilAsync<S2C_EquipChanged>(e => e.EntityId == j.CharId);
        Assert.Equal((30001, 3), (changed.WeaponItemId, changed.FamilyId));
        var st = await World.InvokeAsync(() => World.DebugPlayer(j.CharId));
        Assert.Equal(3, st.FamilyId);
        Assert.Equal(21f, st.Atk, 3);          // (10 + 5) × 1.40
        Assert.Equal(105, st.MaxHp);           // 100 × 1.05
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
        // 10 + 50 (자연 회복 2%/초가 사이에 끼면 몇 더)
        Assert.InRange((await c.ReceiveUntilAsync<S2C_SelfStats>(s => s.Hp >= 60)).Hp, 60, 66);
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
        var dir = GxData.FindDataDir(new ConfigurationBuilder().Build());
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
        Assert.Equal(0.5f, s.DropGroupChance[(1001, 2)]);
        Assert.Equal(5f, s.RespawnFor(1003, 60));
        s.Apply("respawn.mult", 0.5);
        Assert.Equal(10f, s.RespawnFor(1001, 20));
        Assert.Equal(2.5f, s.RespawnFor(1003, 60));   // 설계 §4-8 순서: 몬스터별 덮어쓰기 5초 → 전체 배율 0.5

        // exp.mult 2 → 몬스터 A 12 → 24
        var j = await EnterDungeonAsync();
        await using var c = j.Client;
        await World.InvokeAsync(() => { World.Settings.ExpMult = 2f; return 0; });
        try
        {
            var a = await World.InvokeAsync(() => World.DebugSpawn(j.CharId, 1001, 0, 1.0f, 1));
            var got = await KillAsync(c, a);
            Assert.Equal(24, got.OfType<S2C_ExpGain>().Single().Gained);
        }
        finally { await World.InvokeAsync(() => { World.Settings.Reset(); return 0; }); }
    }
}
