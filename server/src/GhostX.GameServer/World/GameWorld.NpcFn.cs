using Dapper;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;
using MySqlConnector;

namespace GhostX.GameServer.World;

/// <summary>
/// NPC 기능 서버 규칙 — 교환 · 소마 결합/분리 · 증폭옥 생성 · 아이템 강화(리매) · 치유. 근거 01.Rebuild/03.원작_동작_분석/25-NPC_기능.md
/// - 모든 요청: 살아 있음 · 다른 가방 작업 없음 · 같은 마을 맵 거리(talk_range + 1.5 m) · 그 NPC 에 그 기능 선택지가 지금 레벨에 보임 (상점과 같은 규칙 — CheckNpcFn).
/// - 돈은 요청 때 메모리에서 먼저 빼고 DB 트랜잭션이 실패하면 되돌림 (상점과 같음). 아이템은 DB 성공 뒤 메모리·클라에 반영.
/// - item_log.reason 60 교환 · 61 소마 결합 · 62 소마 분리 · 63 증폭옥 생성 · 64 아이템 강화 (migration 013)
/// </summary>
public sealed partial class GameWorld
{
    const int LogExchange = 60, LogSomaAttach = 61, LogSomaDetach = 62, LogJewel = 63, LogEnchant = 64;

    /// <summary>NPC 기능 공통 확인. code &lt; 0 = 그 종류 선택지 아무거나. 성공이면 NpcFnCode.Ok</summary>
    sbyte CheckNpcFn(Player p, int npcId, int code, string kind, out NpcDef npc)
    {
        npc = null!;
        if (p.Dead) return NpcFnCode.Dead;
        if (p.InvBusy) return NpcFnCode.Busy;
        if (!_data.Npcs.TryGetValue(npcId, out var n)) return NpcFnCode.NoFunction;
        npc = n;
        if (!NearNpc(p, n))
        {
            _log.LogInformation("NPC 기능 거절(너무 멂): {Name} (캐릭터 {Char}) 맵 {Map} → NPC {Npc} {NpcName} 맵 {NpcMap} [{Kind}]", p.Name, p.CharId, p.Room.MapId, n.Id, n.Name, n.MapId, kind);
            return NpcFnCode.TooFar;
        }
        var ok = n.Dialogs.Any(d => d.Kind == kind && (code < 0 || d.Code == code) && d.VisibleAt(p.Level));
        return ok ? NpcFnCode.Ok : NpcFnCode.NoFunction;
    }

    // ------------------------------------------------------------------ 아이템 빼기·넣기 공통

    /// <summary>가방(container 0)에서 재료를 낮은 칸부터 뺄 계획. 모자라면 null</summary>
    static List<(InvItem It, int Take)>? PlanTake(Player p, IEnumerable<(int ItemId, int Count)> req)
    {
        var plan = new List<(InvItem, int)>();
        foreach (var g in req.GroupBy(r => r.ItemId))
        {
            int need = g.Sum(r => r.Count);
            foreach (var it in p.Bag.Where(i => i.ItemId == g.Key).OrderBy(i => i.Slot))
            {
                if (need <= 0) break;
                int t = Math.Min(need, it.Count);
                plan.Add((it, t));
                need -= t;
            }
            if (need > 0) return null;
        }
        return plan;
    }

    /// <summary>뺀 뒤의 가방 칸 (넣기 계획용)</summary>
    static List<BagPlanner.Slot> BagAfterTake(Player p, List<(InvItem It, int Take)> takes)
    {
        var bag = BagSlots(p);
        foreach (var (it, t) in takes)
        {
            var s = bag.First(x => x.ItemUid == it.Uid);
            if (s.Count - t <= 0) bag.Remove(s); else s.Count -= t;
        }
        return bag;
    }

    sealed record ItemChange(List<ItemSlotInfo> Changed, List<long> Removed);

    /// <summary>DB 안에서 빼기·넣기 + item_log. 반환 = 클라에 보낼 바뀐 칸</summary>
    static async Task<ItemChange> ApplyItems(MySqlConnection c, MySqlTransaction tx, long charId,
        List<(InvItem It, int Take)> takes, List<BagPlanner.Op>? adds, int reason, long reference)
    {
        var changed = new List<ItemSlotInfo>();
        var removed = new List<long>();
        foreach (var (it, t) in takes)
        {
            long uid = it.Uid; int left = it.Count - t;
            if (left <= 0)
            {
                await c.ExecuteAsync("DELETE FROM character_item WHERE item_uid = @uid AND char_id = @charId", new { uid, charId }, tx);
                removed.Add(uid);
            }
            else
            {
                await c.ExecuteAsync("UPDATE character_item SET count = @left WHERE item_uid = @uid AND char_id = @charId", new { left, uid, charId }, tx);
                var info = it.ToInfo(); info.Count = left; changed.Add(info);
            }
            await InsertLog(c, tx, charId, uid, it.ItemId, -t, reason, reference);
        }
        if (adds != null)
            foreach (var op in adds)
            {
                long uid = op.ItemUid;
                if (uid == 0)
                    uid = await c.ExecuteScalarAsync<long>(
                        "INSERT INTO character_item (char_id, item_id, container, slot, count) VALUES (@charId, @itemId, 0, @slot, @count); SELECT LAST_INSERT_ID();",
                        new { charId, itemId = op.ItemId, slot = op.SlotIndex, count = op.NewCount }, tx);
                else
                    await c.ExecuteAsync("UPDATE character_item SET count = @count WHERE item_uid = @uid AND char_id = @charId", new { count = op.NewCount, uid, charId }, tx);
                await InsertLog(c, tx, charId, uid, op.ItemId, op.Added, reason, reference);
                changed.RemoveAll(x => x.ItemUid == uid);
                changed.Add(new ItemSlotInfo { ItemUid = uid, ItemId = op.ItemId, Container = 0, Slot = (short)op.SlotIndex, Count = op.NewCount });
            }
        return new ItemChange(changed, removed);
    }

    /// <summary>DB 성공 뒤 메모리 반영 + S2C_InventoryDelta</summary>
    static void ApplyItemChange(Player p, ItemChange ch)
    {
        foreach (var uid in ch.Removed) p.Items.Remove(uid);
        foreach (var it in ch.Changed)
        {
            if (p.Items.TryGetValue(it.ItemUid, out var cur)) { cur.Count = it.Count; cur.Slot = it.Slot; cur.Container = it.Container; }
            else p.Items[it.ItemUid] = InvItem.From(it);
        }
        if (ch.Changed.Count > 0 || ch.Removed.Count > 0)
            p.Session.Send(new S2C_InventoryDelta { Reason = InventoryReason.NpcFn, Changed = ch.Changed, Removed = ch.Removed });
    }

    bool ItemsReady(IEnumerable<int> ids, string what)
    {
        var missing = ids.Where(i => !_data.Items.ContainsKey(i)).ToList();
        if (missing.Count == 0) return true;
        _log.LogWarning("NPC 기능 {What}: 아이템 표에 아직 없는 원작 아이템 {Items} — 아이템 변환기 대기", what, string.Join(",", missing));
        return false;
    }

    // ------------------------------------------------------------------ 교환 (원작 [아이템교환] — 0x2431 / 0x2432)

    void OnNpcExchange(Player p, C2S_NpcExchange m)
    {
        void R(sbyte code) => p.Session.Send(new S2C_NpcExchangeResult { Code = code, NpcId = m.NpcId, Key = m.Key });
        if (p.Dead) { R(NpcFnCode.Dead); return; }
        if (p.InvBusy) { R(NpcFnCode.Busy); return; }
        if (!_data.NpcExchanges.TryGetValue(m.Key, out var x) || x.Npc != m.NpcId || !_data.Npcs.TryGetValue(m.NpcId, out var npc)) { R(NpcFnCode.NoFunction); return; }
        if (!NearNpc(p, npc)) { R(NpcFnCode.TooFar); return; }
        if (!x.LevelOk(p.Level)) { R(NpcFnCode.Level); return; }   // 원작은 클라가 먼저 막음 (교환 레벨 %d~%d)
        if (!ItemsReady(x.Req.Select(r => r.ItemId).Append(x.Reward), $"교환 {x.Key}")) { R(NpcFnCode.NotReady); return; }
        var takes = PlanTake(p, x.Req);
        if (takes == null) { R(S2C_NpcExchangeResult.NoItem); return; }   // 원작 −2 s_00174
        var adds = BagPlanner.PlanAdd(BagAfterTake(p, takes), _data.Items[x.Reward], x.RewardCount);
        if (adds == null) { R(S2C_NpcExchangeResult.BagFull); return; }   // 원작 −5 s_02058
        var charId = p.CharId; long key = x.Key;
        p.InvBusy = true;
        RunDb(p, "npc_exchange", async (c, tx) => await ApplyItems(c, tx, charId, takes, adds, LogExchange, key),
            (ok, result) =>
            {
                p.InvBusy = false;
                if (!ok) { _log.LogError("교환 DB 실패: 캐릭터 {Char} 교환 {Key}", charId, key); R(NpcFnCode.DbError); return; }
                ApplyItemChange(p, (ItemChange)result!);
                R(NpcFnCode.Ok);
                _log.LogInformation("교환: 캐릭터 {Char} NPC {Npc} 교환 {Key} → 아이템 {Item} ×{Count}", charId, m.NpcId, key, x.Reward, x.RewardCount);
            });
    }

    // ------------------------------------------------------------------ 소마 (분리 = [소마분리] 기능 0xf · 결합 = 가방)

    /// <summary>캐릭터별 옷 uid → 붙은 소마 (DB character_item_soma 를 처음 쓸 때 한 번 읽음 — 이 서버만 고침)</summary>
    readonly Dictionary<long, Dictionary<long, int>> _somas = new();

    void WithSomas(Player p, Action<Dictionary<long, int>> act)
    {
        if (_somas.TryGetValue(p.CharId, out var map)) { act(map); return; }
        var charId = p.CharId;
        RunDb(p, "soma_load", async (c, tx) =>
            (await c.QueryAsync<(long Uid, int Soma)>("SELECT item_uid, soma_item_id FROM character_item_soma WHERE char_id = @charId", new { charId }, tx))
                .ToDictionary(r => r.Uid, r => r.Soma),
            (ok, result) =>
            {
                if (!ok) { _log.LogError("소마 목록 DB 읽기 실패: 캐릭터 {Char}", charId); p.Session.Send(new S2C_SomaResult { Detach = true, Code = NpcFnCode.DbError, Gold = p.Gold }); return; }
                var m = _somas.TryGetValue(charId, out var had) ? had : (Dictionary<long, int>)result!;
                _somas[charId] = m;
                act(m);
            });
    }

    InvItem? ClothOf(Player p, long uid) =>
        p.Items.TryGetValue(uid, out var it) && (it.Container == 0 || it.Container == 1) && NpcFnRules.IsCloth(it.ItemId) ? it : null;

    void OnSomaQuery(Player p, C2S_SomaQuery m)
    {
        var cloth = ClothOf(p, m.ItemUid);
        if (cloth == null) { p.Session.Send(new S2C_SomaInfo { ItemUid = m.ItemUid }); return; }
        WithSomas(p, map =>
        {
            int soma = map.TryGetValue(cloth.Uid, out var s) ? s : 0;
            long cost = soma != 0 && _data.Somas.TryGetValue(soma, out var sd) ? NpcFnRules.SomaDetachCost(sd) : 0;
            p.Session.Send(new S2C_SomaInfo { ItemUid = cloth.Uid, SomaItemId = soma, Cost = cost });
        });
    }

    void OnSomaDetach(Player p, C2S_SomaDetach m)
    {
        void R(sbyte code, int clothItem = 0, int soma = 0) => p.Session.Send(new S2C_SomaResult { Detach = true, Code = code, ClothUid = m.ItemUid, ClothItemId = clothItem, SomaItemId = soma, Gold = p.Gold });
        var chk = CheckNpcFn(p, m.NpcId, m.Code, "soma", out _);
        if (chk != NpcFnCode.Ok) { R(chk); return; }
        var cloth = ClothOf(p, m.ItemUid);
        if (cloth == null) { R(NpcFnCode.BadRequest); return; }
        WithSomas(p, map =>
        {
            if (p.InvBusy) { R(NpcFnCode.Busy); return; }
            if (!map.TryGetValue(cloth.Uid, out var soma)) { R(NpcFnCode.BadRequest, cloth.ItemId); return; }   // 원작은 클라가 "해제할 소마가 없습니다."(s_01520)
            if (!_data.Somas.TryGetValue(soma, out var sd) || !ItemsReady(new[] { soma }, "소마 분리")) { R(NpcFnCode.NotReady, cloth.ItemId, soma); return; }
            long cost = NpcFnRules.SomaDetachCost(sd);
            if (p.Gold < cost) { R(S2C_SomaResult.NoGold, cloth.ItemId, soma); return; }   // 원작 −10 s_02081
            // 피드백 16: 옷 줄(character_item_option)에 소마 등급 · 노란 옵션이 있으면 빼낸 소마로 다시 옮김 → 그 소마는 다른 소마와 겹치지 않게 빈 칸에 (NoMerge 와 같은 규칙)
            bool withOpt = p.Equip.ItemOptions.ContainsKey(cloth.Uid);
            var bag = BagSlots(p);
            if (withOpt) foreach (var s in bag) if (s.ItemId == soma) s.Count = int.MaxValue;
            var adds = BagPlanner.PlanAdd(bag, _data.Items[soma], 1);
            if (adds == null) { R(S2C_SomaResult.BagFull, cloth.ItemId, soma); return; }   // 원작 −3 s_02010
            p.Gold -= cost;
            long gold = p.Gold; var charId = p.CharId; long clothUid = cloth.Uid;
            p.InvBusy = true;
            RunDb(p, "soma_detach", async (c, tx) =>
            {
                await c.ExecuteAsync("UPDATE `character` SET gold = @gold WHERE char_id = @charId", new { gold, charId }, tx);
                var n = await c.ExecuteAsync("DELETE FROM character_item_soma WHERE item_uid = @clothUid AND char_id = @charId", new { clothUid, charId }, tx);
                if (n != 1) throw new InvalidOperationException($"소마 분리: 옷 {clothUid} 에 붙은 소마가 DB 에 없음");
                var change = await ApplyItems(c, tx, charId, new(), adds, LogSomaDetach, clothUid);
                long newUid = 0;
                if (withOpt)
                {
                    var got = change.Changed.LastOrDefault(x => x.ItemId == soma && x.Slot == adds[0].SlotIndex)
                              ?? throw new InvalidOperationException($"소마 분리: 빼낸 소마 {soma} 의 새 칸을 못 찾음 (옷 {clothUid})");
                    newUid = got.ItemUid;
                    await c.ExecuteAsync("UPDATE character_item_option SET item_uid = @newUid WHERE item_uid = @clothUid AND char_id = @charId", new { newUid, clothUid, charId }, tx);
                }
                return (change, newUid);
            },
            (ok, result) =>
            {
                p.InvBusy = false;
                if (!ok) { p.Gold += cost; _log.LogError("소마 분리 DB 실패: 캐릭터 {Char} 옷 {Cloth} — 돈 되돌림", charId, clothUid); R(NpcFnCode.DbError, cloth.ItemId, soma); return; }
                var (change, newUid) = ((ItemChange, long))result!;
                map.Remove(clothUid);
                // 옵션 캐시도 DB 와 똑같이 옷 → 빼낸 소마로 (피드백 16 — NoMerge · 능력치가 바로 따라감)
                if (withOpt && p.Equip.ItemOptions.Remove(clothUid, out var ov)) p.Equip.ItemOptions[newUid] = ov;
                OnSomaChanged(p, clothUid);   // 입은 옷이면 능력치 다시 (GameWorld.Equip.cs)
                ApplyItemChange(p, change);
                if (cost > 0) p.Session.Send(new S2C_GoldDelta { Delta = -cost, Gold = p.Gold });
                R(NpcFnCode.Ok, cloth.ItemId, soma);
                _log.LogInformation("소마 분리: 캐릭터 {Char} 옷 {Cloth}({ClothItem}) 소마 {Soma} 비용 {Cost}원", charId, clothUid, cloth.ItemId, soma, cost);
            });
        });
    }

    void OnSomaAttach(Player p, C2S_SomaAttach m)
    {
        void R(sbyte code, int clothItem = 0, int soma = 0) => p.Session.Send(new S2C_SomaResult { Detach = false, Code = code, ClothUid = m.ClothUid, ClothItemId = clothItem, SomaItemId = soma, Gold = p.Gold });
        if (p.Dead) { R(NpcFnCode.Dead); return; }
        if (p.InvBusy) { R(NpcFnCode.Busy); return; }
        if (!p.Items.TryGetValue(m.SomaUid, out var somaIt) || somaIt.Container != 0 || !_data.Somas.TryGetValue(somaIt.ItemId, out var sd)) { R(NpcFnCode.BadRequest); return; }
        var cloth = ClothOf(p, m.ClothUid);
        if (cloth == null || !NpcFnRules.SomaFits(sd.ItemId, cloth.ItemId)) { R(NpcFnCode.BadRequest, cloth?.ItemId ?? 0, sd.ItemId); return; }
        if (sd.Level > p.Level) { R(S2C_SomaResult.LevelHigh, cloth.ItemId, sd.ItemId); return; }   // 원작 −13 s_02071 (클라 s_01486)
        WithSomas(p, map =>
        {
            if (p.InvBusy) { R(NpcFnCode.Busy); return; }
            var charId = p.CharId; long clothUid = cloth.Uid; int soma = sd.ItemId; long somaUid = somaIt.Uid; bool somaLeft = somaIt.Count > 1;
            var takes = new List<(InvItem, int)> { (somaIt, 1) };
            p.InvBusy = true;
            RunDb(p, "soma_attach", async (c, tx) =>
            {
                // 이미 붙은 소마는 사라짐 (원작 s_01490)
                await c.ExecuteAsync("INSERT INTO character_item_soma (item_uid, char_id, soma_item_id) VALUES (@clothUid, @charId, @soma) ON DUPLICATE KEY UPDATE soma_item_id = @soma, created_at = CURRENT_TIMESTAMP",
                    new { clothUid, charId, soma }, tx);
                await MoveSomaOptionsToCloth(c, tx, charId, somaUid, clothUid, somaLeft);
                return await ApplyItems(c, tx, charId, takes, null, LogSomaAttach, clothUid);
            },
            (ok, result) =>
            {
                p.InvBusy = false;
                if (!ok) { _log.LogError("소마 결합 DB 실패: 캐릭터 {Char} 옷 {Cloth} 소마 {Soma}", charId, clothUid, soma); R(NpcFnCode.DbError, cloth.ItemId, soma); return; }
                var old = map.TryGetValue(clothUid, out var o) ? o : 0;
                map[clothUid] = soma;
                // 옵션 캐시도 DB(MoveSomaOptionsToCloth)와 똑같이: 소마 줄 → 옷 줄, 옵션 없는 소마면 옷 줄(전 소마 것) 지움 (피드백 16)
                if (p.Equip.ItemOptions.TryGetValue(somaUid, out var so))
                {
                    p.Equip.ItemOptions[clothUid] = (int[])so.Clone();
                    if (!somaLeft) p.Equip.ItemOptions.Remove(somaUid);
                }
                else p.Equip.ItemOptions.Remove(clothUid);
                OnSomaChanged(p, clothUid);   // 입은 옷이면 능력치 다시 (GameWorld.Equip.cs)
                ApplyItemChange(p, (ItemChange)result!);
                R(NpcFnCode.Ok, cloth.ItemId, soma);
                _log.LogInformation("소마 결합: 캐릭터 {Char} 옷 {Cloth}({ClothItem}) ← 소마 {Soma}{Old}", charId, clothUid, cloth.ItemId, soma, old != 0 ? $" (전 소마 {old} 사라짐)" : "");
            });
        });
    }

    // ------------------------------------------------------------------ 증폭옥 생성 ([증폭옥생성] — 한국판 makejewel.xml)

    void OnJewelMake(Player p, C2S_JewelMake m)
    {
        void R(sbyte code, int result = 0) => p.Session.Send(new S2C_JewelResult { Code = code, JewelId = m.JewelId, ResultItemId = result });
        var chk = CheckNpcFn(p, m.NpcId, m.Code, "jewel", out _);
        if (chk != NpcFnCode.Ok) { R(chk); return; }
        if (!_data.JewelRecipes.TryGetValue(m.JewelId, out var recipe)) { R(NpcFnCode.BadRequest); return; }
        if (m.CatalystItemId != 0 && NpcFnRules.CatalystGrade(m.CatalystItemId) == 0) { R(NpcFnCode.BadRequest); return; }
        // 등급 = data/tuning.csv jewel.grade_pct 굴림, 촉매 = 그 등급 이상 (원작 촉매 설명) · 실패 없음 · 비용 jewel.cost (2026-11-28 PROPOSE 추천안 — 원작 숫자 없음)
        int grade = NpcFnRules.JewelRollGrade(_data.Tuning, m.CatalystItemId, _rng);
        int resultItem = recipe.Id + grade - 1;
        long cost = _data.Tuning.JewelCost;
        var req = recipe.Req.ToList();
        if (m.CatalystItemId != 0) req.Add((m.CatalystItemId, 1));
        if (!ItemsReady(req.Select(r => r.ItemId).Append(resultItem), $"증폭옥 {recipe.Id}")) { R(NpcFnCode.NotReady); return; }
        var takes = PlanTake(p, req);
        if (takes == null) { R(S2C_NpcExchangeResult.NoItem); return; }
        if (p.Gold < cost) { R(S2C_EnchantResult.NoGold); return; }
        var adds = BagPlanner.PlanAdd(BagAfterTake(p, takes), _data.Items[resultItem], 1);
        if (adds == null) { R(S2C_NpcExchangeResult.BagFull); return; }
        var charId = p.CharId; long rid = recipe.Id;
        p.Gold -= cost;
        long gold = p.Gold;
        p.InvBusy = true;
        RunDb(p, "jewel_make", async (c, tx) =>
            {
                if (cost > 0) await c.ExecuteAsync("UPDATE `character` SET gold = @gold WHERE char_id = @charId", new { gold, charId }, tx);
                return await ApplyItems(c, tx, charId, takes, adds, LogJewel, rid);
            },
            (ok, result) =>
            {
                p.InvBusy = false;
                if (!ok) { p.Gold += cost; _log.LogError("증폭옥 생성 DB 실패: 캐릭터 {Char} 증폭옥 {Jewel} — 돈 되돌림", charId, rid); R(NpcFnCode.DbError); return; }
                if (cost > 0) p.Session.Send(new S2C_GoldDelta { Delta = -cost, Gold = p.Gold });
                ApplyItemChange(p, (ItemChange)result!);
                R(NpcFnCode.Ok, resultItem);
                _log.LogInformation("증폭옥 생성: 캐릭터 {Char} {Jewel} 촉매 {Cat} → {Result} (등급 {Grade}) · 비용 {Cost}원", charId, rid, m.CatalystItemId, resultItem, grade, cost);
            });
    }

    // ------------------------------------------------------------------ 아이템 강화 ([아이템강화] 기능 0x10 — 리매로 옵션 추출·강화)

    /// <summary>character_item_option 한 줄 (MySQL TINYINT·SMALLINT → Dapper 가 int 로 받게 SELECT 에서 CAST)</summary>
    sealed class OptionRow
    {
        public int Grade { get; set; }
        public int T1 { get; set; }
        public int V1 { get; set; }
        public int T2 { get; set; }
        public int V2 { get; set; }
        public int T3 { get; set; }
        public int V3 { get; set; }
        /// <summary>리매 강화를 시도한 횟수 (내구력 사용량, migration 020)</summary>
        public int Used { get; set; }
        public (byte T, short V) Line(int i) => i == 0 ? ((byte)T1, (short)V1) : i == 1 ? ((byte)T2, (short)V2) : ((byte)T3, (short)V3);
    }

    static Task<OptionRow?> ReadOptions(MySqlConnection c, MySqlTransaction? tx, long uid, long charId) =>
        c.QueryFirstOrDefaultAsync<OptionRow?>(
            "SELECT CAST(grade AS SIGNED) AS Grade, CAST(opt1_type AS SIGNED) AS T1, CAST(opt1_value AS SIGNED) AS V1, CAST(opt2_type AS SIGNED) AS T2, CAST(opt2_value AS SIGNED) AS V2, " +
            "CAST(opt3_type AS SIGNED) AS T3, CAST(opt3_value AS SIGNED) AS V3, CAST(enchant_used AS SIGNED) AS Used FROM character_item_option WHERE item_uid = @uid AND char_id = @charId",
            new { uid, charId }, tx);

    /// <summary>
    /// 소마 결합 때 소마의 등급 · 노란 옵션 줄을 옷 줄로 (피드백 16, 2026-11-30). 원작 설명창(중국판 exe 0x7248e6~0x725aa4)은 옷의 +0x2a4 덩어리 =
    /// 박힌 소마의 등급(+0x511) · 옵션(+0x514~) 을 그리고, 옷은 강화 대상이 아님(0x761ec8) → 옷의 옵션 = 박힌 소마의 옵션.
    /// 소마에 줄이 없으면 옷 줄을 지움(전에 박힌 소마의 옵션은 그 소마와 함께 사라짐 — 원작 s_01490). 겹친 소마(somaLeft)면 남은 묶음에도 줄을 남김
    /// </summary>
    static async Task MoveSomaOptionsToCloth(MySqlConnection c, MySqlTransaction tx, long charId, long somaUid, long clothUid, bool somaLeft)
    {
        var so = await ReadOptions(c, tx, somaUid, charId);
        if (so == null)
        {
            await c.ExecuteAsync("DELETE FROM character_item_option WHERE item_uid = @clothUid AND char_id = @charId", new { clothUid, charId }, tx);
            return;
        }
        await c.ExecuteAsync(
            "INSERT INTO character_item_option (item_uid, char_id, grade, opt1_type, opt1_value, opt2_type, opt2_value, opt3_type, opt3_value, enchant_used) " +
            "VALUES (@clothUid, @charId, @g, @t1, @v1, @t2, @v2, @t3, @v3, @used) " +
            "ON DUPLICATE KEY UPDATE grade = @g, opt1_type = @t1, opt1_value = @v1, opt2_type = @t2, opt2_value = @v2, opt3_type = @t3, opt3_value = @v3, enchant_used = @used",
            new { clothUid, charId, g = so.Grade, t1 = so.T1, v1 = so.V1, t2 = so.T2, v2 = so.V2, t3 = so.T3, v3 = so.V3, used = so.Used }, tx);
        if (!somaLeft)
            await c.ExecuteAsync("DELETE FROM character_item_option WHERE item_uid = @somaUid AND char_id = @charId", new { somaUid, charId }, tx);
    }

    void OnItemOptionQuery(Player p, C2S_ItemOptionQuery m)
    {
        if (!p.Items.ContainsKey(m.ItemUid)) { p.Session.Send(new S2C_ItemOptions { ItemUid = m.ItemUid, Tip = m.Tip }); return; }
        var charId = p.CharId; long uid = m.ItemUid; bool tip = m.Tip;
        RunDb(p, "item_option", async (c, tx) => await ReadOptions(c, tx, uid, charId),
            (ok, result) =>
            {
                var r = ok ? (OptionRow?)result : null;
                if (!ok) _log.LogError("아이템 옵션 DB 읽기 실패: 캐릭터 {Char} 아이템 {Uid}", charId, uid);
                // 옷에 박힌 소마 (원작 설명창 +0x2a4 — 피드백 16). p.Equip.Somas = 소마 캐시(_somas)와 같은 사전 (InitEquip)
                int soma = p.Equip.Somas.TryGetValue(uid, out var s) ? s : 0;
                var msg = new S2C_ItemOptions { ItemUid = uid, Grade = (byte)(r?.Grade ?? 0), Tip = tip, SomaItemId = soma };
                for (int i = 0; i < 3; i++) { var (t, v) = r?.Line(i) ?? ((byte)0, (short)0); msg.Lines.Add(new ItemOptionLine { Type = t, Value = v }); }
                p.Session.Send(msg);
            });
    }

    void OnEnchant(Player p, C2S_Enchant m)
    {
        void R(sbyte code) => p.Session.Send(new S2C_EnchantResult { Mode = m.Mode, Code = code, ItemUid = m.ItemUid, RimaeUid = m.RimaeUid, Gold = p.Gold });
        var chk = CheckNpcFn(p, m.NpcId, m.Code, "enhance", out _);
        if (chk != NpcFnCode.Ok) { R(chk); return; }
        if (m.Mode > 1) { R(NpcFnCode.BadRequest); return; }
        if (m.Line > 2) { R(S2C_EnchantResult.BadLine); return; }   // 원작 −29 s_02083
        // 장비 칸 = 가방 칸 (원작 요청에 가방 칸 번호), 반지·목걸이·소마 (원작 0x761ec8), 고유 아이템 불가 (s_00248·s_00249)
        if (!p.Items.TryGetValue(m.ItemUid, out var target) || target.Container != 0 || !NpcFnRules.EnchantTarget(target.ItemId) || NpcFnRules.IsNamed(target.ItemId)) { R(S2C_EnchantResult.BadType); return; }
        // 피드백 14: 소마가 겹쳐 있으면(2개 이상) 옵션이 묶음 전체에 붙으므로 1개로 나눈 뒤 강화 (가방에서 끌어 나누기)
        if (target.Count > 1) { ItemResult(p, ItemResultCode.BadRequest, "겹친 아이템은 가방에서 Ctrl + 끌기로 1개를 나눈 뒤 강화해 주세요."); R(S2C_EnchantResult.BadType); return; }
        // 리매 1개 (s_00264 "리매를 올려야 합니다." · s_00260 "하나의 리매만 올려야합니다.")
        if (!p.Items.TryGetValue(m.RimaeUid, out var rimae) || rimae.Container != 0 || rimae.ItemId != NpcFnRules.Rimae || rimae.Count != 1) { R(S2C_EnchantResult.BadType); return; }
        int level = _data.Items.TryGetValue(target.ItemId, out var tdef) ? tdef.Level : 0;
        long cost = NpcFnRules.EnchantCost(level);
        if (p.Gold < cost) { R(S2C_EnchantResult.NoGold); return; }   // 원작 −10 s_01362
        var charId = p.CharId; long tUid = target.Uid, rUid = rimae.Uid; int line = m.Line; byte mode = m.Mode;
        var tune = _data.Tuning;
        int roll = _rng.Next(100);   // 강화 성공 굴림 (난수는 로직 스레드에서 — 성공률은 DB 의 내구력 사용량을 읽은 뒤 비교)
        var rimaeTake = new List<(InvItem It, int Take)> { (rimae, 1) };
        p.Gold -= cost;
        long gold = p.Gold;
        p.InvBusy = true;
        RunDb(p, "enchant", async (c, tx) =>
        {
            var to = await ReadOptions(c, tx, tUid, charId);
            var ro = await ReadOptions(c, tx, rUid, charId);
            if (mode == 0)
            {
                // 추출: 일반 등급 불가(s_00250) · 고른 줄이 비면 불가(s_00251) · 쓰지 않은 리매만(s_00259)
                if (to == null || to.Grade < 2) return new EnchantOutcome(S2C_EnchantResult.BadType);
                var (t, v) = to.Line(line);
                if (t == 0) return new EnchantOutcome(S2C_EnchantResult.BadLine);
                if (ro != null && ro.T1 != 0) return new EnchantOutcome(S2C_EnchantResult.BadType);
                await c.ExecuteAsync("UPDATE `character` SET gold = @gold WHERE char_id = @charId", new { gold, charId }, tx);
                // 리매에 옵션을 담고(등급 = 원래 장비 등급), 원래 장비의 그 줄은 비움 (원작 숫자 없음 — 중국판 번역 s_00248 "원래 능력치는 사라진다" 근거, 추정)
                await c.ExecuteAsync("INSERT INTO character_item_option (item_uid, char_id, grade, opt1_type, opt1_value) VALUES (@rUid, @charId, @g, @t, @v) " +
                                     "ON DUPLICATE KEY UPDATE grade = @g, opt1_type = @t, opt1_value = @v, opt2_type = 0, opt2_value = 0, opt3_type = 0, opt3_value = 0",
                    new { rUid, charId, g = to.Grade, t, v }, tx);
                await c.ExecuteAsync($"UPDATE character_item_option SET opt{line + 1}_type = 0, opt{line + 1}_value = 0 WHERE item_uid = @tUid AND char_id = @charId", new { tUid, charId }, tx);
                await InsertLog(c, tx, charId, rUid, NpcFnRules.Rimae, 0, LogEnchant, tUid);
                return new EnchantOutcome(NpcFnCode.Ok);
            }
            // 강화: 추출된 리매(s_00261) · (−) 리매 불가(s_00262) · 같은 종류 줄(s_00256) · (−) 장비 줄 불가(s_00263)
            if (ro == null || ro.T1 == 0 || ro.V1 < 0) return new EnchantOutcome(S2C_EnchantResult.BadType);
            if (to == null || to.Grade < 2) return new EnchantOutcome(S2C_EnchantResult.BadLine);
            var (lt, lv) = to.Line(line);
            if (lt != ro.T1 || lv < 0) return new EnchantOutcome(S2C_EnchantResult.BadLine);
            // 내구력 = 등급별 시도 횟수 (원작 −30 s_02084 — 원작 숫자 없음 → data/tuning.csv enchant.durability, 2026-11-28 PROPOSE). 돈은 빼지 않음
            if (to.Used >= NpcFnRules.EnchantDurability(tune, to.Grade)) return new EnchantOutcome(S2C_EnchantResult.NoDurability);
            // 성공률 = n 번째 시도 표 · 성공 + 리매 값 × up% / 실패 − 리매 값 × down% (원작 1 "강화에 실패하여 능력치가 하락하였습니다." s_02077) · 파괴 없음 · 리매는 성공·실패 모두 소모
            bool success = roll < NpcFnRules.EnchantRate(tune, to.Used);
            short nv = NpcFnRules.EnchantApply(tune, lv, ro.V1, success);
            await c.ExecuteAsync("UPDATE `character` SET gold = @gold WHERE char_id = @charId", new { gold, charId }, tx);
            await c.ExecuteAsync($"UPDATE character_item_option SET opt{line + 1}_value = @nv, enchant_used = enchant_used + 1 WHERE item_uid = @tUid AND char_id = @charId", new { nv, tUid, charId }, tx);
            await c.ExecuteAsync("DELETE FROM character_item_option WHERE item_uid = @rUid AND char_id = @charId", new { rUid, charId }, tx);
            var change = await ApplyItems(c, tx, charId, rimaeTake, null, LogEnchant, tUid);
            return new EnchantOutcome(success ? NpcFnCode.Ok : S2C_EnchantResult.Fail, change, lv, nv, to.Used + 1, NpcFnRules.EnchantDurability(tune, to.Grade));
        },
        (ok, result) =>
        {
            p.InvBusy = false;
            var o = ok ? (EnchantOutcome)result! : new EnchantOutcome(NpcFnCode.DbError);
            var code = o.Code;
            bool spent = code == NpcFnCode.Ok || (mode == 1 && code == S2C_EnchantResult.Fail);
            if (!spent) p.Gold += cost;   // 거절이면 돈 되돌림 (트랜잭션은 추출 · 강화 성공 · 강화 실패 때만 돈을 씀)
            if (!ok) _log.LogError("아이템 강화 DB 실패: 캐릭터 {Char} 장비 {Item} 리매 {Rimae} — 돈 되돌림", charId, tUid, rUid);
            else if (spent)
            {
                if (cost > 0) p.Session.Send(new S2C_GoldDelta { Delta = -cost, Gold = p.Gold });
                if (o.Change != null) ApplyItemChange(p, o.Change);   // 강화 = 리매 1개 소모
                OnItemOptionsChanged(p, mode == 0 ? new[] { tUid, rUid } : new[] { tUid });   // 노란 옵션 캐시 · 능력치 (GameWorld.Equip.cs)
                if (mode == 0) _log.LogInformation("아이템 강화 추출: 캐릭터 {Char} 장비 {Item} 줄 {Line} → 리매 {Rimae} · 비용 {Cost}원", charId, tUid, line + 1, rUid, cost);
                else _log.LogInformation("아이템 강화 {Result}: 캐릭터 {Char} 장비 {Item} 줄 {Line} {Old} → {New} · 내구력 {Used}/{Max} · 비용 {Cost}원",
                    code == NpcFnCode.Ok ? "성공" : "실패(하락)", charId, tUid, line + 1, o.Old, o.New, o.Used, o.Max, cost);
            }
            else if (code == S2C_EnchantResult.NoDurability)
                _log.LogInformation("아이템 강화 거절(내구력 소진): 캐릭터 {Char} 장비 {Item}", charId, tUid);
            R(code);
        });
    }

    /// <summary>아이템 강화 DB 작업 결과 (코드 · 리매 소모 · 강화 전후 값 · 내구력)</summary>
    sealed record EnchantOutcome(sbyte Code, ItemChange? Change = null, int Old = 0, int New = 0, int Used = 0, int Max = 0);

    // ------------------------------------------------------------------ 치유 ([치유] 기능 0xd → 0x17d7)

    void OnNpcHeal(Player p, C2S_NpcHeal m)
    {
        var chk = CheckNpcFn(p, m.NpcId, m.Code, "heal", out var npc);
        if (chk != NpcFnCode.Ok) { p.Session.Send(new S2C_NpcHealResult { Code = chk, Gold = p.Gold }); return; }
        // HP·GP 를 가득 (원작 클라: 둘 다 가득이면 요청을 안 보냄 → 둘 다 채우는 기능으로 봄, 추정). 비용 = 원작 문구 없음 → 무료 (추정)
        p.Hp = p.MaxHp; p.Mp = p.MaxMp;
        SendSelfStats(p);
        p.Session.Send(new S2C_NpcHealResult { Code = NpcFnCode.Ok, Gold = p.Gold });
        _log.LogInformation("치유: {Name} (캐릭터 {Char}) NPC {Npc} {NpcName}", p.Name, p.CharId, npc.Id, npc.Name);
    }

    /// <summary>GameWorld.OnMessage 가 부름 — NPC 기능 메시지면 처리하고 true</summary>
    bool OnNpcFnMessage(Player p, object msg)
    {
        switch (msg)
        {
            case C2S_NpcExchange x: OnNpcExchange(p, x); return true;
            case C2S_SomaQuery x: OnSomaQuery(p, x); return true;
            case C2S_SomaDetach x: OnSomaDetach(p, x); return true;
            case C2S_SomaAttach x: OnSomaAttach(p, x); return true;
            case C2S_JewelMake x: OnJewelMake(p, x); return true;
            case C2S_ItemOptionQuery x: OnItemOptionQuery(p, x); return true;
            case C2S_Enchant x: OnEnchant(p, x); return true;
            case C2S_NpcHeal x: OnNpcHeal(p, x); return true;
            case C2S_StorageOpen x: OnStorageOpen(p, x); return true;
            case C2S_StorageContract x: OnStorageContract(p, x); return true;
            case C2S_StorageMove x: OnStorageMove(p, x); return true;
            case C2S_StorageSort x: OnStorageSort(p, x); return true;   // #18 창고 정렬 (GameWorld.Storage.cs)
            case C2S_NpcExpand x: OnNpcExpand(p, x); return true;
            case C2S_GateTicket x: OnGateTicket(p, x); return true;   // [입장] 요천교 BP 입장 (GameWorld.GateTicket.cs)
        }
        return false;
    }
}
