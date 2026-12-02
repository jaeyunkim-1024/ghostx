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
        var dogam = NewArmDogamTx();   // 얻은 요괴병기 도감 자동 등록 (GameWorld.ArmDogam.cs, 이슈 #9) — 결과 처리 뒤 메모리 · 칭호 · 클라
        _save.Enqueue(new SaveWorker.DbJob(p.CharId, name, WithArmDogam(work, dogam),
            (ok, result) => _inputs.Writer.TryWrite(new InvokeInput(() =>
            {
                try { onDone(ok, result); }
                finally { if (ok) AfterArmDogamRegistered(dogam); }
            }))));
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
        p.Bag.Select(i => new BagPlanner.Slot { ItemUid = i.Uid, ItemId = i.ItemId, SlotIndex = i.Slot, Count = NoMerge(p, i) ? int.MaxValue : i.Count }).ToList();

    /// <summary>
    /// 이 칸에는 같은 아이템을 겹쳐 넣지 않음 — 강화 · 충전 · 노란 옵션(character_item_option)이 있는 칸 (피드백 14, 2026-11-30 사용자 결정:
    /// 소마 · 시드는 겹치되 강화 안 한 것끼리만 — 옵션은 item_uid 마다라 합치면 섞임)
    /// </summary>
    static bool NoMerge(Player p, InvItem i) => i.Enhance != 0 || i.Soul != 0 || p.Equip.ItemOptions.ContainsKey(i.Uid);

    /// <summary>받기 계획(PlanReceive)용 가방 사본 — 옵션 있는 칸은 Enhance 를 1 로 둔 사본이라 겹치지 않음 (원본은 안 바뀜)</summary>
    static List<InvItem> BagNoMergeView(Player p) =>
        p.Bag.Select(i => p.Equip.ItemOptions.ContainsKey(i.Uid) && i.Enhance == 0
            ? new InvItem { Uid = i.Uid, ItemId = i.ItemId, Container = i.Container, Slot = i.Slot, Count = i.Count, Enhance = 1, Soul = i.Soul }
            : i).ToList();

    /// <summary>item_log 한 줄. +지급(delta &gt; 0)이면 요괴병기 도감 자동 등록도 같은 트랜잭션에서 (GameWorld.ArmDogam.cs — 지급 경로 공통 지점, 이슈 #9)</summary>
    static async Task InsertLog(MySqlConnection c, MySqlTransaction tx, long charId, long uid, int itemId, int delta, int reason, long? reference)
    {
        await c.ExecuteAsync(
            "INSERT INTO item_log (char_id, item_uid, item_id, delta, reason, ref) VALUES (@charId, @uid, @itemId, @delta, @reason, @reference)",
            new { charId, uid, itemId, delta, reason, reference }, tx);
        if (delta > 0) await ArmDogamOnGain(c, tx, charId, itemId);
    }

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
            g => Settings.DropGroupChance.TryGetValue((m.Def.Id, g), out var c) ? c : (float?)null,
            Settings.ContentPhase >= 2 ? null : id => !_data.Items.TryGetValue(id, out var it) || it.Phase <= Settings.ContentPhase,   // 운영값 content.phase: 단계 1 이면 2차(중국판 전용) 아이템은 굴리지 않음 (QUEST 2026-11-29)
            Settings.DropItemWeight.Count == 0 ? null : (g, item) => Settings.DropWeightFor(m.Def.Id, g, item));   // #29 운영값 drop.{몬스터}.g{그룹}.w{아이템} (관리자 「몬스터 드롭」)
        if (items.Count == 0) return;
        var now = DateTime.UtcNow;
        var owners = killer.Party != null ? killer.Party.Members.Select(x => x.CharId).ToHashSet() : new HashSet<long> { killer.CharId };
        var spawned = new S2C_DropSpawn();
        var lands = DropLandings(m, items.Count, rng);
        for (int i = 0; i < items.Count; i++)
        {
            var (lx, lz, dist) = lands[i];
            // 원작: 출발 지연 = 거리/2 초 (타이머 −거리, 음수일 땐 두 배로 흐름 — exe 0x4ebc7d·0x4ec123) + 튀어나옴 0.75초 — 값은 tuning.csv drop.* (QA-35)
            var popAt = now + TimeSpan.FromSeconds(DropPickupRules.PopDelaySeconds(_data.Tuning, dist));
            var d = new Drop
            {
                ItemId = items[i].ItemId, Count = items[i].Count, SourceMonsterId = m.Def.Id, SourceEntityId = m.EntityId,
                X = lx, Z = lz, FromX = m.X, FromZ = m.Z,
                PopAt = popAt, LandAt = popAt + TimeSpan.FromSeconds(DropPickupRules.PopSeconds(_data.Tuning)),
                Owners = owners, OwnUntil = now + Drop.OwnTime, ExpireAt = now + Drop.LifeTime,
            };
            m.Room.Drops[d.DropId] = d;
            spawned.Drops.Add(d.ToInfo(now));
        }
        m.Room.Broadcast(spawned);
        if (!DropPickupRules.InstantPick(_data.Tuning)) return;
        // QA-45 (사용자 지정, 이벤트 방식): 처치 순간 막타 캐릭터 몫으로 정해 "주움" 이벤트를 같은 틱에 밀어 보냄 → 클라는 DropSpawn 과 함께 받자마자
        // 몬스터 자리에서 drop.suck_ms(0.5초) 동안 빨려 오는 연출 (줍기 요청 · 응답 왕복 없음). 가방 DB 는 UpdateAutoPickup 이 뒤에서 → InventoryDelta 이벤트,
        // 가방 가득 · DB 실패면 그때 DropSpawn(바닥에 다시) + "아이템 획득 실패!" 이벤트 (TakeDrops)
        foreach (var info in spawned.Drops)
        {
            var d = m.Room.Drops[info.DropId];
            d.InstantTo = d.PendingBy = killer.CharId;
            m.Room.Broadcast(new S2C_DropDespawn { DropId = d.DropId, PickerId = killer.CharId });
        }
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

    /// <summary>
    /// 자동 줍기 (서버가 위치로 판정). 반경(tuning.csv drop.pickup_range_cm — <b>사용자 지정 2.5m</b>, 2026-11-28 · 원작 0.8 exe 0x4ebded) 안 상자 전부를
    /// 캐릭터 기준 가까운 순으로 가방에 계획 → DB 한 트랜잭션. 원작처럼 착지를 기다리지 않음 — 튀어나오는 중이라도 상자 지금 위치 · 높이(≤ 0.5)로 판정
    /// (원작 상태 ≤ 2, exe 0x4ebdaa · QA-35 — Shared DropPickupRules). 몬스터 곁이면 튀어나오자마자 주움.
    /// 가방에 안 들어가는 상자만 바닥에 남고 2초 뒤 다시 시도 (원작 실패 규칙). DB 왕복 중엔 InvBusy 라 다음 묶음은 그 뒤.
    /// </summary>
    void UpdateAutoPickup(Room room, DateTime now)
    {
        if (room.Drops.Count == 0) return;
        var tuning = _data.Tuning;
        var range = DropPickupRules.RangeM(tuning);
        foreach (var p in room.Players)
        {
            // QA-45 즉시 줍기: 이미 "주움" 이벤트를 보낸 내 몫 상자를 가방 DB 로 (화면은 기다리지 않음 — 쓰러져 있어도 넣음)
            if (!p.InvBusy)
            {
                List<Drop>? mine = null;
                foreach (var d in room.Drops.Values)
                    if (d.InstantTo == p.CharId && !d.Committing) (mine ??= new()).Add(d);
                if (mine != null) TakeDrops(p, mine, now, shown: true);
            }
            if (p.Dead || p.InvBusy || !p.Ready) continue;
            List<(Drop d, float dist)>? near = null;
            foreach (var d in room.Drops.Values)
            {
                if (d.PendingBy != 0 || now < d.PopAt || !d.CanTake(p.CharId, now)) continue;
                if (d.RetryAt.TryGetValue(p.CharId, out var r) && now < r) continue;
                var (ok, bx, bz) = DropPickupRules.PickPoint(tuning, (d.PopAt - now).TotalSeconds, (d.LandAt - now).TotalSeconds, d.FromX, d.FromZ, d.X, d.Z);
                if (!ok) continue;
                var dist = Dist(p.X, p.Z, bx, bz);
                if (dist <= range) (near ??= new()).Add((d, dist));
            }
            if (near == null) continue;
            near.Sort((a, b) => a.dist.CompareTo(b.dist));
            TakeDrops(p, near.Select(x => x.d).ToList(), now);
        }
    }

    /// <summary>줍기 한 상자분 계획 (DB 작업에서 쓰는 값만)</summary>
    sealed record PickPlan(Drop Drop, List<BagPlanner.Op> Ops);

    /// <summary>
    /// 상자 여러 개를 가방으로 — 가까운 순으로 가방 계획(앞 상자 결과를 반영한 가상 가방), DB 한 트랜잭션 성공 뒤
    /// 룸에 상자마다 DropDespawn(주운 사람) → 본인에게 InventoryDelta(Pickup) 한 번.
    /// 새 칸은 가상 가방에서 음수 임시 번호를 받고, DB 에서 실제 번호로 바꿔 같은 묶음의 다음 상자가 그 칸에 쌓을 수 있게 한다.
    /// </summary>
    /// <param name="shown">QA-45 즉시 줍기 상자 — "주움" 이벤트(DropDespawn)를 처치 순간 이미 보냄. 가방에 안 들어가면 DropSpawn 으로 바닥에 다시 보임</param>
    void TakeDrops(Player p, List<Drop> drops, DateTime now, bool shown = false)
    {
        var room = p.Room;
        var bag = BagSlots(p);
        long tempUid = -1;
        var plans = new List<PickPlan>();
        bool anyFull = false;
        S2C_DropSpawn? back0 = null;
        foreach (var d in drops)
        {
            if (!_data.Items.TryGetValue(d.ItemId, out var def))
            {
                _log.LogError("드롭 줍기: 아이템 정의 없음 {ItemId} (몬스터 {Mob}) — drops.csv 확인 필요, 상자를 치움", d.ItemId, d.SourceMonsterId);
                room.Drops.Remove(d.DropId);
                room.Broadcast(new S2C_DropDespawn { DropId = d.DropId, PickerId = 0 });
                continue;
            }
            var ops = BagPlanner.PlanAdd(bag, def, d.Count);
            if (ops == null)
            {
                // 원작: 실패 통보 → 상자는 바닥에 남고 2초 뒤 다시 줍기 (s_01983 "아이템 획득 실패!", 상태 3→7→2)
                d.RetryAt[p.CharId] = now + Drop.RetryTime;
                anyFull = true;
                if (shown)
                {
                    // QA-45: 이미 날아간 상자 → 바닥(착지점)에 다시 놓는 이벤트. 그 뒤는 원작식 근접 자동 줍기 · 파티 독점 · 60초 그대로
                    d.InstantTo = 0; d.PendingBy = 0;
                    (back0 ??= new S2C_DropSpawn()).Drops.Add(d.ToInfo(now));
                }
                continue;
            }
            foreach (var op in ops)   // 가상 가방에 반영
            {
                if (op.ItemUid == 0)
                {
                    op.ItemUid = tempUid--;
                    bag.Add(new BagPlanner.Slot { ItemUid = op.ItemUid, ItemId = op.ItemId, SlotIndex = op.SlotIndex, Count = op.NewCount });
                }
                else bag.First(s => s.ItemUid == op.ItemUid).Count = op.NewCount;
            }
            plans.Add(new PickPlan(d, ops));
        }
        if (back0 != null) { room.Broadcast(back0); _log.LogInformation("즉시 줍기: 가방 가득 — 상자 {Count}개를 바닥에 다시 놓음 (캐릭터 {Char})", back0.Drops.Count, p.CharId); }
        if (anyFull) ItemResult(p, ItemResultCode.BagFull, LootFailText);   // 한 묶음에 한 번만
        if (plans.Count == 0) return;

        var charId = p.CharId;
        foreach (var pl in plans) pl.Drop.Committing = true;
        // QA-35: 줍기로 정한 순간 룸에 DropDespawn(주운 사람) → 상자가 바로 캐릭터로 날아감 (원작: 줍기 요청 → 응답 즉시 상태 4).
        // 예전엔 DB(클라우드 터널 · 저장 큐 한 줄) 커밋 뒤에 보내 그 왕복만큼 상자가 바닥에 멈춰 있었음. 가방 반영(InventoryDelta)은 그대로 DB 성공 뒤.
        // 상자는 DB 결과까지 room.Drops 에 PendingBy 로 남아 남이 못 줍고(파티 독점 규칙 그대로), 실패하면 DropSpawn 으로 다시 보임.
        foreach (var pl in plans)
        {
            pl.Drop.PendingBy = charId;
            if (!shown) room.Broadcast(new S2C_DropDespawn { DropId = pl.Drop.DropId, PickerId = charId });   // 가까운 순서대로 날아감 (즉시 줍기는 처치 순간 이미 보냄 — QA-45)
        }
        p.InvBusy = true;
        RunDb(p, "pickup", async (c, tx) =>
        {
            var realUid = new Dictionary<long, long>();   // 음수 임시 번호 → DB 번호
            var changed = new Dictionary<long, ItemSlotInfo>();   // 같은 칸은 마지막 상태만
            foreach (var pl in plans)
                foreach (var op in pl.Ops)
                {
                    long uid = op.ItemUid;
                    if (uid < 0 && !realUid.ContainsKey(uid))
                    {
                        realUid[uid] = await c.ExecuteScalarAsync<long>(
                            "INSERT INTO character_item (char_id, item_id, container, slot, count) VALUES (@charId, @itemId, 0, @slot, @count); SELECT LAST_INSERT_ID();",
                            new { charId, itemId = op.ItemId, slot = op.SlotIndex, count = op.NewCount }, tx);
                        uid = realUid[uid];
                    }
                    else
                    {
                        if (uid < 0) uid = realUid[uid];
                        await c.ExecuteAsync("UPDATE character_item SET count = @count WHERE item_uid = @uid AND char_id = @charId",
                            new { count = op.NewCount, uid, charId }, tx);
                    }
                    await InsertLog(c, tx, charId, uid, op.ItemId, op.Added, 1, pl.Drop.SourceMonsterId);
                    changed[uid] = new ItemSlotInfo { ItemUid = uid, ItemId = op.ItemId, Container = 0, Slot = (short)op.SlotIndex, Count = op.NewCount };
                }
            return changed.Values.ToList();
        },
        (ok, result) =>
        {
            p.InvBusy = false;
            if (!ok)
            {
                var back = new S2C_DropSpawn();
                var at = DateTime.UtcNow;
                foreach (var pl in plans)
                {
                    pl.Drop.PendingBy = 0;
                    pl.Drop.InstantTo = 0;
                    pl.Drop.Committing = false;
                    pl.Drop.RetryAt[charId] = at + Drop.RetryTime;
                    if (room.Drops.ContainsKey(pl.Drop.DropId)) back.Drops.Add(pl.Drop.ToInfo(at));
                }
                _log.LogError("드롭 줍기 DB 실패 (캐릭터 {Char}, 상자 {Count}개) — 상자를 바닥에 다시 보이고 2초 뒤 다시 시도", charId, plans.Count);
                if (back.Drops.Count > 0) room.Broadcast(back);   // 먼저 날아가던 상자를 바닥에 다시 (QA-35)
                ItemResult(p, ItemResultCode.DbError, LootFailText);
                return;
            }
            // DB 에 들어갔으니 바닥에서는 무조건 치움 (주운 사람이 그 사이 나갔어도). 날아가는 연출(DropDespawn)은 줍기로 정할 때 이미 보냄 (QA-35)
            foreach (var pl in plans) room.Drops.Remove(pl.Drop.DropId);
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
        foreach (var d in p.Room.Drops.Values)
            if (d.PendingBy == 0) msg.Drops.Add(d.ToInfo(now));   // 줍는 중(이미 날아간) 상자는 빼고 (QA-35 — 실패하면 그때 DropSpawn 으로 다시 옴)
        if (msg.Drops.Count > 0) p.Session.Send(msg);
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
        // QA-45: 즉시 줍기 몫인데 가방 DB 전에 주인이 룸을 떠남 → 바닥에 다시 (몰래 지우지 않음 — 파티 독점 · 60초 규칙대로)
        S2C_DropSpawn? orphan = null;
        foreach (var d in room.Drops.Values)
            if (d.InstantTo != 0 && !d.Committing && room.FindPlayer(d.InstantTo) == null)
            {
                d.InstantTo = 0; d.PendingBy = 0;
                (orphan ??= new S2C_DropSpawn()).Drops.Add(d.ToInfo(now));
            }
        if (orphan != null) room.Broadcast(orphan);
        foreach (var d in room.Drops.Values.Where(d => d.PendingBy == 0 && now >= d.ExpireAt).ToList())
        {
            room.Drops.Remove(d.DropId);
            room.Broadcast(new S2C_DropDespawn { DropId = d.DropId, PickerId = 0 });
        }
    }

    // ------------------------------------------------------------------ 장비

    /// <param name="wantSlot">C2S_EquipTo 의 칸 (0 = 종류로 고름 — 장비 10칸 EquipRules, GameWorld.Equip.cs)</param>
    void OnEquip(Player p, long uid, int wantSlot = 0)
    {
        if (p.InvBusy) { ItemResult(p, ItemResultCode.Busy, "잠시 후 다시 시도해 주세요."); return; }
        if (!p.Items.TryGetValue(uid, out var item) || item.Container != 0) { ItemResult(p, ItemResultCode.NotFound, "가방에 없는 아이템입니다."); return; }
        if (!_data.Items.TryGetValue(item.ItemId, out var def)) { ItemResult(p, ItemResultCode.NotEquipment, "장착할 수 없는 아이템입니다."); return; }

        short slot;
        if (def.Type == ItemType.Weapon) slot = (short)BagPlanner.EquipWeapon;
        else
        {
            // 장비 10칸 (원작 칸 + 10): 칸 · 레벨 · 성별 검사 (GameWorld.Equip.cs). −2 = 장비 아님, −1 = 거절(알림 보냄)
            int gs = GearSlotFor(p, def, wantSlot);
            if (gs == -2) { ItemResult(p, ItemResultCode.NotEquipment, "장착할 수 없는 아이템입니다."); return; }
            if (gs < 0) return;
            slot = (short)gs;
        }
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
        SendCharSheet(p);   // 캐릭터 정보 창 숫자 (GameWorld.Equip.cs)
        BroadcastCostumeIfChanged(p);   // 의상 겉모습 (2026-11-30)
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
            ItemId = itemId, Count = count, X = x, Z = z, FromX = x, FromZ = z, SourceMonsterId = 0, PopAt = now, LandAt = now,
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
