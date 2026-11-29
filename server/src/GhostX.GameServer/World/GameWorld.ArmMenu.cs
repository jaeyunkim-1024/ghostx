using Dapper;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;
using MySqlConnector;

namespace GhostX.GameServer.World;

/// <summary>
/// 요괴병기 메뉴 (원작 pet_menu.xml 생성·연성·합성·관리 탭 + NPC 제노바 [요괴병기창고] + GX-Seed 도감 등록).
/// 근거·출처: 01.Rebuild/03.원작_동작_분석/18-요괴병기_메뉴.md. 규칙 = Shared/Rules/ArmMenuRules.cs
/// - 요괴병기 창고 = character_item container 3, 열린 칸 수 = character.arm_bank_slots (처음 2, 원으로 5까지). 연성·생성·합성 결과는 창고 빈 칸.
/// - 데리고 다니는 3칸 = 장비 칸 0(활성)·3·4(대기) — 기존 교체 규칙(GameWorld.Items) 그대로. 관리 창에서 창고 ↔ 대기 칸을 옮김.
/// - 메뉴 요청은 그 NPC 곁(같은 맵 · talk_range + 여유)에서, 그 NPC 에 [요괴병기](또는 [요괴병기창고]) 선택지가 지금 레벨에 보일 때만.
/// - 결과 코드 = 원작 결과 패킷 값 (ArmCode 주석). 가방·창고 변화는 DB 트랜잭션 성공 뒤에만 메모리·클라 (S2C_InventoryDelta).
/// item_log.reason 11 생성 · 12 합성 · 13 환원 · 14 시드 도감 등록 (migration 008)
/// </summary>
public sealed partial class GameWorld
{
    const int LogCreate = 11, LogCombine = 12, LogRelease = 13, LogSeed = 14;

    /// <summary>캐릭터별 창고 칸 수·도감 (메뉴를 열 때 DB 에서 다시 읽음)</summary>
    sealed class ArmInfo
    {
        public int BankSlots;
        public HashSet<int> Dogam = new();
    }

    readonly Dictionary<long, ArmInfo> _armInfo = new();

    static void ArmResult(Player p, ArmAction a, ArmCode code, long uid = 0, int weapon = 0) =>
        p.Session.Send(new S2C_ArmResult { Action = a, Code = code, ItemUid = uid, WeaponItemId = weapon });

    static string ArmCodeText(ArmCode c) => c switch
    {
        ArmCode.Ok => "성공", ArmCode.Expanded => "확장", ArmCode.NoGold => "돈 모자람", ArmCode.MaxSlots => "더 못 늘림",
        ArmCode.NotSeed => "시드 아님", ArmCode.AlreadyRegistered => "이미 등록", ArmCode.Equipped => "활성 요괴병기",
        ArmCode.BankFull => "창고 가득", ArmCode.NotInBank => "창고에 없음", ArmCode.CarryFull => "데리고 다니는 칸 가득",
        ArmCode.OnlyOne => "요괴병기 하나뿐", ArmCode.NotRegistered => "도감 미등록", ArmCode.Material => "재료 모자람",
        ArmCode.Level => "레벨", ArmCode.BagFull => "가방 칸 부족", ArmCode.BadPair => "합성 불가 조합", ArmCode.Locked => "잠긴 칸",
        ArmCode.BadName => "이름 규칙", ArmCode.Busy => "다른 가방 작업 중", ArmCode.TooFar => "NPC 에서 멂", ArmCode.DbError => "DB 오류",
        ArmCode.NotFound => "대상 없음", ArmCode.Dead => "쓰러짐", _ => "잘못된 요청",
    };

    void ArmFail(Player p, ArmAction a, ArmCode code, long uid = 0, int weapon = 0)
    {
        _log.LogInformation("요괴병기 메뉴 거절({Action} · {Why}): {Name} (캐릭터 {Char}) 대상 {Uid} {Weapon}", a, ArmCodeText(code), p.Name, p.CharId, uid, weapon);
        ArmResult(p, a, code, uid, weapon);
    }

    /// <summary>요괴병기 메뉴 NPC 곁인지 (그 NPC 에 kind 선택지가 지금 레벨에 보여야 함 — 원작 reqlv·dellv)</summary>
    bool ArmNpcOk(Player p, int npcId, string kind)
    {
        if (!_data.Npcs.TryGetValue(npcId, out var npc)) return false;
        if (!npc.Dialogs.Any(d => d.Kind == kind && d.VisibleAt(p.Level))) return false;
        return NearNpc(p, npc);
    }

    /// <summary>공통 거절: 쓰러짐 · 가방 작업 중 · NPC 곁 아님 · 메뉴 정보 없음</summary>
    bool ArmGate(Player p, ArmAction a, int npcId, out ArmInfo info, string kind = "petmenu")
    {
        info = null!;
        if (p.Dead) { ArmFail(p, a, ArmCode.Dead); return false; }
        if (p.InvBusy) { ArmFail(p, a, ArmCode.Busy); return false; }
        if (!ArmNpcOk(p, npcId, kind)) { ArmFail(p, a, ArmCode.TooFar); return false; }
        if (!_armInfo.TryGetValue(p.CharId, out info!)) { ArmFail(p, a, ArmCode.BadRequest); return false; }
        return true;
    }

    IEnumerable<InvItem> Bank(Player p) => p.Items.Values.Where(i => i.Container == ArmMenuRules.BankContainer);

    /// <summary>창고의 가장 앞 빈 칸 (열린 칸 안). 없으면 −1</summary>
    int FreeBankSlot(Player p, ArmInfo info, long ignoreUid = 0)
    {
        var used = new HashSet<int>(Bank(p).Where(i => i.Uid != ignoreUid).Select(i => (int)i.Slot));
        for (int s = 0; s < info.BankSlots; s++) if (!used.Contains(s)) return s;
        return -1;
    }

    bool IsArm(InvItem i) => _data.Items.TryGetValue(i.ItemId, out var d) && d.Type == ItemType.Weapon;

    // ------------------------------------------------------------------ 메뉴 열기

    void OnArmMenuOpen(Player p, C2S_ArmMenuOpen m)
    {
        // QA-27 J 요괴병기 도감 창(원작 pet_view.xml — 어디서나 J): NpcId 0 = 도감(등록 목록)만 읽기. NPC 곁 검사 없음, 메뉴 동작(생성 등)은 그대로 NPC 곁에서만
        if (m.NpcId == 0) { LoadArmInfo(p, info => p.Session.Send(new S2C_ArmInfo { BankSlots = info.BankSlots, Dogam = info.Dogam.OrderBy(x => x).ToList() })); return; }
        if (!ArmNpcOk(p, m.NpcId, "petmenu") && !ArmNpcOk(p, m.NpcId, "petbank")) { ArmFail(p, ArmAction.Move, ArmCode.TooFar); return; }
        LoadArmInfo(p, info => p.Session.Send(new S2C_ArmInfo { BankSlots = info.BankSlots, Dogam = info.Dogam.OrderBy(x => x).ToList() }));
    }

    /// <summary>DB 에서 창고 칸 수·도감을 다시 읽어 캐시 (로직 스레드에서 then)</summary>
    void LoadArmInfo(Player p, Action<ArmInfo> then)
    {
        var charId = p.CharId;
        RunDb(p, "요괴병기 메뉴 정보 읽기", async (c, tx) =>
        {
            var slots = await c.ExecuteScalarAsync<int>("SELECT arm_bank_slots FROM `character` WHERE char_id = @charId", new { charId }, tx);
            var dogam = (await c.QueryAsync<int>("SELECT weapon_id FROM character_arm_dogam WHERE char_id = @charId", new { charId }, tx)).ToList();
            return new ArmInfo { BankSlots = Math.Clamp(slots, 0, ArmMenuRules.BankSlotsMax), Dogam = new HashSet<int>(dogam) };
        },
        (ok, result) =>
        {
            if (!ok) { _log.LogError("요괴병기 메뉴 정보 읽기 실패 (캐릭터 {Char})", charId); ArmResult(p, ArmAction.Move, ArmCode.DbError); return; }
            var info = (ArmInfo)result!;
            _armInfo[charId] = info;
            then(info);
        });
    }

    // ------------------------------------------------------------------ 관리: 칸 옮기기

    void OnArmMove(Player p, C2S_ArmMove m)
    {
        const ArmAction A = ArmAction.Move;
        if (!ArmGate(p, A, m.NpcId, out var info)) return;
        if (!p.Items.TryGetValue(m.ItemUid, out var item) || !IsArm(item)) { ArmFail(p, A, ArmCode.NotFound, m.ItemUid); return; }
        if (item.Container == 1 && item.Slot == BagPlanner.EquipWeapon) { ArmFail(p, A, ArmCode.Equipped, item.Uid, item.ItemId); return; }   // s_01897
        if (item.Container == 1 && !BagPlanner.IsWaitSlot(item.Slot)) { ArmFail(p, A, ArmCode.BadRequest, item.Uid); return; }

        byte toC = m.ToContainer; short toS = m.ToSlot;
        if (toC == 1)
        {
            if (toS < 0)
            {
                // 빈 데리고 다니는 칸으로 (원작 회수 — 다 차 있으면 −11 s_01922). 활성 칸이 비었으면 활성부터
                if (p.EquippedAt(BagPlanner.EquipWeapon) == null) toS = BagPlanner.EquipWeapon;
                else if (p.EquippedAt(BagPlanner.WeaponWait1) == null) toS = BagPlanner.WeaponWait1;
                else if (p.EquippedAt(BagPlanner.WeaponWait2) == null) toS = BagPlanner.WeaponWait2;
                else { ArmFail(p, A, ArmCode.CarryFull, item.Uid, item.ItemId); return; }
            }
            if (toS != BagPlanner.EquipWeapon && !BagPlanner.IsWaitSlot(toS)) { ArmFail(p, A, ArmCode.BadRequest, item.Uid); return; }
            // 활성 칸에 이미 있으면 그 칸과는 못 바꿈 (활성 요괴병기는 옮길 수 없음)
            if (toS == BagPlanner.EquipWeapon && p.EquippedAt(BagPlanner.EquipWeapon) != null) { ArmFail(p, A, ArmCode.Equipped, item.Uid, item.ItemId); return; }
        }
        else if (toC == ArmMenuRules.BankContainer)
        {
            if (toS < 0) toS = (short)FreeBankSlot(p, info);
            if (toS < 0) { ArmFail(p, A, ArmCode.BankFull, item.Uid, item.ItemId); return; }
            if (toS >= ArmMenuRules.BankSlotsMax) { ArmFail(p, A, ArmCode.BadRequest, item.Uid); return; }
            if (toS >= info.BankSlots) { ArmFail(p, A, ArmCode.Locked, item.Uid, item.ItemId); return; }   // s_01900
        }
        else { ArmFail(p, A, ArmCode.BadRequest, item.Uid); return; }

        if (item.Container == toC && item.Slot == toS) { ArmResult(p, A, ArmCode.Ok, item.Uid, item.ItemId); return; }
        var other = p.Items.Values.FirstOrDefault(i => i.Container == toC && i.Slot == toS);
        byte fromC = item.Container; short fromS = item.Slot;
        if (other != null && fromC == 0) { ArmFail(p, A, ArmCode.BadRequest, item.Uid); return; }   // 가방(예전 지급분)에서 옮길 땐 빈 칸만

        // 창고 → 데리고 다니는 칸: 요괴병기 레벨이 캐릭터보다 5 이상 높으면 못 데리고 다님 (−16 s_01898)
        if (toC == 1 && !ArmMenuRules.CanCarry(p.Level, WeaponExpRules.LevelOf(_data, item.ItemId, item.ArmLevel)))
        { ArmFail(p, A, ArmCode.Level, item.Uid, item.ItemId); return; }
        if (other != null && fromC == 1 && !ArmMenuRules.CanCarry(p.Level, WeaponExpRules.LevelOf(_data, other.ItemId, other.ArmLevel)))
        { ArmFail(p, A, ArmCode.Level, other.Uid, other.ItemId); return; }

        var charId = p.CharId; long uid = item.Uid; long otherUid = other?.Uid ?? 0;
        p.InvBusy = true;
        RunDb(p, "요괴병기 옮기기", async (c, tx) =>
        {
            // UNIQUE(char_id, container, slot) — 먼저 임시 칸(-1)으로 뺐다가 제자리로
            await c.ExecuteAsync("UPDATE character_item SET slot = -1 WHERE item_uid = @uid AND char_id = @charId", new { uid, charId }, tx);
            if (otherUid != 0)
                await c.ExecuteAsync("UPDATE character_item SET container = @fromC, slot = @fromS WHERE item_uid = @otherUid AND char_id = @charId", new { fromC, fromS, otherUid, charId }, tx);
            await c.ExecuteAsync("UPDATE character_item SET container = @toC, slot = @toS WHERE item_uid = @uid AND char_id = @charId", new { toC, toS, uid, charId }, tx);
            return null;
        },
        (ok, _) =>
        {
            p.InvBusy = false;
            if (!ok) { ArmFail(p, A, ArmCode.DbError, uid); return; }
            var delta = new S2C_InventoryDelta { Reason = InventoryReason.Equip };
            item.Container = toC; item.Slot = toS; delta.Changed.Add(item.ToInfo());
            if (other != null) { other.Container = fromC; other.Slot = fromS; delta.Changed.Add(other.ToInfo()); }
            if (fromC == 1 || toC == 1) AfterEquipmentChange(p, delta);
            else p.Session.Send(delta);
            ArmResult(p, A, ArmCode.Ok, uid, item.ItemId);
            _log.LogInformation("요괴병기 옮기기: {Name} {Weapon} 칸 {FC}:{FS} → {TC}:{TS}{Swap}", p.Name, item.ItemId, fromC, fromS, toC, toS, other != null ? $" (맞바꿈 {other.ItemId})" : "");
        });
    }

    // ------------------------------------------------------------------ 생성

    void OnArmCreate(Player p, C2S_ArmCreate m)
    {
        const ArmAction A = ArmAction.Create;
        if (!ArmGate(p, A, m.NpcId, out var info)) return;
        if (!_data.ArmCreates.TryGetValue(m.WeaponItemId, out var def) || !_data.Items.ContainsKey(m.WeaponItemId))
        { ArmFail(p, A, ArmCode.NotFound, 0, m.WeaponItemId); return; }
        if (!info.Dogam.Contains(def.WeaponId)) { ArmFail(p, A, ArmCode.NotRegistered, 0, def.WeaponId); return; }   // −14 s_01980
        if (!ArmMenuRules.CanCreate(p.Level, def)) { ArmFail(p, A, ArmCode.Level, 0, def.WeaponId); return; }          // s_00506 / −16 s_01979
        // 재료: 가방의 같은 아이템 칸을 번호 순으로 소모 (원작은 가방 + 캐릭터 창고 개수 — 리메이크엔 캐릭터 창고가 없음)
        var uses = new List<(InvItem Item, int Take)>();
        foreach (var (mat, need) in def.Materials)
        {
            int left = need;
            foreach (var s in p.Bag.Where(i => i.ItemId == mat).OrderBy(i => i.Slot))
            {
                if (left <= 0) break;
                int take = Math.Min(left, s.Count);
                uses.Add((s, take));
                left -= take;
            }
            if (left > 0) { ArmFail(p, A, ArmCode.Material, 0, def.WeaponId); return; }   // s_00507 / −15 s_01978
        }
        int slot = FreeBankSlot(p, info);
        if (slot < 0) { ArmFail(p, A, ArmCode.BankFull, 0, def.WeaponId); return; }    // −8 s_01977

        var charId = p.CharId; int weapon = def.WeaponId; short bankSlot = (short)slot; byte bankC = ArmMenuRules.BankContainer;
        var plan = uses.Select(u => (Uid: u.Item.Uid, ItemId: u.Item.ItemId, Left: u.Item.Count - u.Take, Take: u.Take)).ToList();
        p.InvBusy = true;
        RunDb(p, "요괴병기 생성", async (c, tx) =>
        {
            foreach (var u in plan)
            {
                long iu = u.Uid; int left = u.Left;
                if (left <= 0) await c.ExecuteAsync("DELETE FROM character_item WHERE item_uid = @iu AND char_id = @charId", new { iu, charId }, tx);
                else await c.ExecuteAsync("UPDATE character_item SET count = @left WHERE item_uid = @iu AND char_id = @charId", new { left, iu, charId }, tx);
                await InsertLog(c, tx, charId, iu, u.ItemId, -u.Take, LogCreate, weapon);
            }
            var nu = await c.ExecuteScalarAsync<long>(
                "INSERT INTO character_item (char_id, item_id, container, slot, count) VALUES (@charId, @weapon, @bankC, @bankSlot, 1); SELECT LAST_INSERT_ID();",
                new { charId, weapon, bankC, bankSlot }, tx);
            await InsertLog(c, tx, charId, nu, weapon, 1, LogCreate, null);
            return nu;
        },
        (ok, result) =>
        {
            p.InvBusy = false;
            if (!ok) { ArmFail(p, A, ArmCode.DbError, 0, weapon); return; }
            var nu = (long)result!;
            var delta = new S2C_InventoryDelta { Reason = InventoryReason.Use };
            foreach (var u in plan)
            {
                if (!p.Items.TryGetValue(u.Uid, out var it)) continue;
                if (u.Left <= 0) { p.Items.Remove(u.Uid); delta.Removed.Add(u.Uid); }
                else { it.Count = u.Left; delta.Changed.Add(it.ToInfo()); }
            }
            var made = new InvItem { Uid = nu, ItemId = weapon, Container = bankC, Slot = bankSlot, Count = 1 };
            p.Items[nu] = made;
            delta.Changed.Add(made.ToInfo());
            p.Session.Send(delta);
            ArmResult(p, A, ArmCode.Ok, nu, weapon);
            _log.LogInformation("요괴병기 생성: {Name} (캐릭터 {Char}) → {Weapon} 창고 칸 {Slot}", p.Name, charId, weapon, bankSlot);
        });
    }

    // ------------------------------------------------------------------ 합성

    /// <summary>합성 재료 확인 (둘 다 창고 · 서로 다름 · 조합표). 실패면 코드</summary>
    ArmCode CheckCombine(Player p, long a, long b, out InvItem ia, out InvItem ib, out List<ArmCombineDef> results)
    {
        ia = null!; ib = null!; results = new List<ArmCombineDef>();
        if (a == b || !p.Items.TryGetValue(a, out ia!) || !p.Items.TryGetValue(b, out ib!) || !IsArm(ia) || !IsArm(ib)) return ArmCode.NotFound;
        if (ia.Container == 1 || ib.Container == 1) return ArmCode.Equipped;              // −7 s_01905 (데리고 다니는 요괴병기)
        if (ia.Container != ArmMenuRules.BankContainer || ib.Container != ArmMenuRules.BankContainer) return ArmCode.NotInBank;   // s_01510
        results = _data.CombinesOf(ia.ItemId, ib.ItemId);
        return results.Count == 0 ? ArmCode.BadPair : ArmCode.Ok;                         // s_01908
    }

    void OnArmCombinePreview(Player p, C2S_ArmCombinePreview m)
    {
        if (!ArmNpcOk(p, m.NpcId, "petmenu")) { ArmFail(p, ArmAction.Combine, ArmCode.TooFar); return; }
        var code = CheckCombine(p, m.UidA, m.UidB, out _, out _, out var results);
        p.Session.Send(new S2C_ArmCombinePreview { UidA = m.UidA, UidB = m.UidB, ResultItemId = code == ArmCode.Ok ? ArmMenuRules.PreviewCombine(results) : 0 });
    }

    void OnArmCombine(Player p, C2S_ArmCombine m)
    {
        const ArmAction A = ArmAction.Combine;
        if (!ArmGate(p, A, m.NpcId, out _)) return;
        var code = CheckCombine(p, m.UidA, m.UidB, out var ia, out var ib, out var results);
        if (code != ArmCode.Ok) { ArmFail(p, A, code, m.UidA); return; }
        int result = ArmMenuRules.PickCombine(results, p.Room.Rng);
        int resultLv = _data.WeaponLevels.TryGetValue(result, out var wl) ? wl.BaseLevel : 1;
        if (!ArmMenuRules.CanCombine(p.Level, resultLv)) { ArmFail(p, A, ArmCode.Level, m.UidA, result); return; }   // −16 s_01904

        var charId = p.CharId; long ua = ia.Uid, ub = ib.Uid; int wa = ia.ItemId, wb = ib.ItemId;
        short slot = ia.Slot; byte bankC = ArmMenuRules.BankContainer;
        p.InvBusy = true;
        RunDb(p, "요괴병기 합성", async (c, tx) =>
        {
            await c.ExecuteAsync("DELETE FROM character_item WHERE item_uid IN (@ua, @ub) AND char_id = @charId", new { ua, ub, charId }, tx);
            await InsertLog(c, tx, charId, ua, wa, -1, LogCombine, result);
            await InsertLog(c, tx, charId, ub, wb, -1, LogCombine, result);
            // 결과는 첫 재료가 있던 창고 칸 (원작 결과 칸 위치는 서버 값 — 추정)
            var nu = await c.ExecuteScalarAsync<long>(
                "INSERT INTO character_item (char_id, item_id, container, slot, count) VALUES (@charId, @result, @bankC, @slot, 1); SELECT LAST_INSERT_ID();",
                new { charId, result, bankC, slot }, tx);
            await InsertLog(c, tx, charId, nu, result, 1, LogCombine, null);
            return nu;
        },
        (ok, res) =>
        {
            p.InvBusy = false;
            if (!ok) { ArmFail(p, A, ArmCode.DbError, ua, result); return; }
            var nu = (long)res!;
            p.Items.Remove(ua); p.Items.Remove(ub);
            var made = new InvItem { Uid = nu, ItemId = result, Container = bankC, Slot = slot, Count = 1 };
            p.Items[nu] = made;
            p.Session.Send(new S2C_InventoryDelta { Reason = InventoryReason.Use, Removed = { ua, ub }, Changed = { made.ToInfo() } });
            ArmResult(p, A, ArmCode.Ok, nu, result);
            QuestOnArmCombine(p, result);   // 중국판 퀘스트 type 15 요괴병기 합성 (GameWorld.Quest.cs)
            _log.LogInformation("요괴병기 합성: {Name} {A} + {B} → {Result}", p.Name, wa, wb, result);
        });
    }

    // ------------------------------------------------------------------ 환원

    void OnArmRelease(Player p, C2S_ArmRelease m)
    {
        const ArmAction A = ArmAction.Release;
        if (!ArmGate(p, A, m.NpcId, out _)) return;
        if (!p.Items.TryGetValue(m.ItemUid, out var item) || !IsArm(item)) { ArmFail(p, A, ArmCode.NotFound, m.ItemUid); return; }
        if (item.Container != ArmMenuRules.BankContainer) { ArmFail(p, A, ArmCode.NotInBank, item.Uid, item.ItemId); return; }   // s_00478
        if (p.Items.Values.Count(IsArm) < 2) { ArmFail(p, A, ArmCode.OnlyOne, item.Uid, item.ItemId); return; }                 // s_00479

        var (p100, p10, p1) = ArmMenuRules.SplitSouls(ArmMenuRules.ReleaseSoulUnits(_data, item.ItemId));
        // 요혼 보상을 가방에 넣는 계획 (100% · 10% · 1% 순서로, 앞 계획을 반영하며)
        var bag = BagSlots(p);
        var ops = new List<BagPlanner.Op>();
        foreach (var (soulId, cnt) in new[] { (130010000, p100), (130000100, p10), (130000001, p1) })
        {
            if (cnt <= 0) continue;
            if (!_data.Items.TryGetValue(soulId, out var sd)) { _log.LogError("환원: 요혼 {Soul} 이 items.csv 에 없음", soulId); ArmFail(p, A, ArmCode.NotFound, item.Uid); return; }
            var plan = BagPlanner.PlanAdd(bag, sd, cnt);
            if (plan == null) { ArmFail(p, A, ArmCode.BagFull, item.Uid, item.ItemId); return; }   // −17 s_01896
            foreach (var op in plan)
            {
                var ex = bag.FirstOrDefault(s => s.ItemUid != 0 && s.ItemUid == op.ItemUid);
                if (ex != null) ex.Count = op.NewCount;
                else bag.Add(new BagPlanner.Slot { ItemUid = 0, ItemId = op.ItemId, SlotIndex = op.SlotIndex, Count = op.NewCount });
            }
            ops.AddRange(plan);
        }

        var charId = p.CharId; long uid = item.Uid; int weapon = item.ItemId;
        p.InvBusy = true;
        RunDb(p, "요괴병기 환원", async (c, tx) =>
        {
            await c.ExecuteAsync("DELETE FROM character_item WHERE item_uid = @uid AND char_id = @charId", new { uid, charId }, tx);
            await InsertLog(c, tx, charId, uid, weapon, -1, LogRelease, null);
            var changed = new List<ItemSlotInfo>();
            var newUids = new Dictionary<int, long>();   // 같은 계획 안에서 새로 만든 칸 (슬롯 → uid)
            foreach (var op in ops)
            {
                long u = op.ItemUid;
                if (u == 0 && newUids.TryGetValue(op.SlotIndex, out var made)) u = made;
                if (u == 0)
                {
                    u = await c.ExecuteScalarAsync<long>(
                        "INSERT INTO character_item (char_id, item_id, container, slot, count) VALUES (@charId, @itemId, 0, @slot, @count); SELECT LAST_INSERT_ID();",
                        new { charId, itemId = op.ItemId, slot = op.SlotIndex, count = op.NewCount }, tx);
                    newUids[op.SlotIndex] = u;
                }
                else
                    await c.ExecuteAsync("UPDATE character_item SET count = @count WHERE item_uid = @u AND char_id = @charId", new { count = op.NewCount, u, charId }, tx);
                await InsertLog(c, tx, charId, u, op.ItemId, op.Added, LogRelease, weapon);
                changed.RemoveAll(x => x.ItemUid == u);
                changed.Add(new ItemSlotInfo { ItemUid = u, ItemId = op.ItemId, Container = 0, Slot = (short)op.SlotIndex, Count = op.NewCount });
            }
            return changed;
        },
        (ok, result) =>
        {
            p.InvBusy = false;
            if (!ok) { ArmFail(p, A, ArmCode.DbError, uid, weapon); return; }
            p.Items.Remove(uid);
            var delta = new S2C_InventoryDelta { Reason = InventoryReason.Use, Removed = { uid } };
            foreach (var it in (List<ItemSlotInfo>)result!) { p.Items[it.ItemUid] = InvItem.From(it); delta.Changed.Add(it); }
            p.Session.Send(delta);
            p.Session.Send(new S2C_ArmResult { Action = A, Code = ArmCode.Ok, ItemUid = uid, WeaponItemId = weapon, Soul100 = p100, Soul10 = p10, Soul1 = p1 });
            _log.LogInformation("요괴병기 환원: {Name} {Weapon} → 요혼 100% ×{A} · 10% ×{B} · 1% ×{C}", p.Name, weapon, p100, p10, p1);
        });
    }

    // ------------------------------------------------------------------ 이름 변경

    void OnArmRename(Player p, C2S_ArmRename m)
    {
        const ArmAction A = ArmAction.Rename;
        if (!ArmGate(p, A, m.NpcId, out _)) return;
        if (!p.Items.TryGetValue(m.ItemUid, out var item) || !IsArm(item)) { ArmFail(p, A, ArmCode.NotFound, m.ItemUid); return; }
        var name = (m.Name ?? "").Trim();
        if (ArmMenuRules.CheckName(name) != ArmMenuRules.NameCheck.Ok) { ArmFail(p, A, ArmCode.BadName, item.Uid, item.ItemId); return; }
        var charId = p.CharId; long uid = item.Uid;
        p.InvBusy = true;
        RunDb(p, "요괴병기 이름 변경", async (c, tx) =>
        {
            await c.ExecuteAsync("UPDATE character_item SET arm_name = @name WHERE item_uid = @uid AND char_id = @charId", new { name, uid, charId }, tx);
            return null;
        },
        (ok, _) =>
        {
            p.InvBusy = false;
            if (!ok) { ArmFail(p, A, ArmCode.DbError, uid); return; }
            item.ArmName = name;
            p.Session.Send(new S2C_InventoryDelta { Reason = InventoryReason.Equip, Changed = { item.ToInfo() } });
            ArmResult(p, A, ArmCode.Ok, uid, item.ItemId);
        });
    }

    // ------------------------------------------------------------------ 창고 확장 (NPC [요괴병기창고])

    void OnArmBankExpand(Player p, C2S_ArmBankExpand m)
    {
        const ArmAction A = ArmAction.Expand;
        if (p.Dead) { ArmFail(p, A, ArmCode.Dead); return; }
        if (p.InvBusy) { ArmFail(p, A, ArmCode.Busy); return; }
        if (!ArmNpcOk(p, m.NpcId, "petbank")) { ArmFail(p, A, ArmCode.TooFar); return; }
        // 대화에서 바로 오므로 메뉴 정보가 없을 수 있음 → 읽고 나서
        LoadArmInfo(p, info =>
        {
            if (p.InvBusy) { ArmFail(p, A, ArmCode.Busy); return; }
            long cost = info.BankSlots < ArmMenuRules.BankSlotsByGold ? ArmMenuRules.ExpandCost(info.BankSlots) : -1;
            if (cost < 0) { ArmFail(p, A, ArmCode.MaxSlots); return; }                       // −2 s_01557
            if (p.Gold < cost) { ArmFail(p, A, ArmCode.NoGold); return; }                    // −1 s_02081
            p.Gold -= cost;
            int slots = info.BankSlots + 1; long gold = p.Gold; var charId = p.CharId;
            p.InvBusy = true;
            RunDb(p, "요괴병기 창고 확장", async (c, tx) =>
            {
                await c.ExecuteAsync("UPDATE `character` SET gold = @gold, arm_bank_slots = @slots WHERE char_id = @charId", new { gold, slots, charId }, tx);
                return null;
            },
            (ok, _) =>
            {
                p.InvBusy = false;
                if (!ok) { p.Gold += cost; ArmFail(p, A, ArmCode.DbError); return; }
                info.BankSlots = slots;
                p.Session.Send(new S2C_GoldDelta { Delta = -cost, Gold = p.Gold });
                p.Session.Send(new S2C_ArmResult { Action = A, Code = ArmCode.Expanded, BankSlots = slots });
                _log.LogInformation("요괴병기 창고 확장: {Name} {From} → {To} 칸 ({Cost}원)", p.Name, slots - 1, slots, cost);
            });
        });
    }

    // ------------------------------------------------------------------ GX-Seed 도감 등록 (가방 오른쪽 클릭)

    void OnSeedRegister(Player p, C2S_SeedRegister m)
    {
        const ArmAction A = ArmAction.Seed;
        if (p.Dead) { ArmFail(p, A, ArmCode.Dead); return; }
        if (p.InvBusy) { ArmFail(p, A, ArmCode.Busy); return; }
        if (!p.Items.TryGetValue(m.ItemUid, out var seed) || seed.Container != 0) { ArmFail(p, A, ArmCode.NotFound, m.ItemUid); return; }
        if (!_data.SeedWeapons.TryGetValue(seed.ItemId, out var weapon)) { ArmFail(p, A, ArmCode.NotSeed, seed.Uid); return; }   // s_01560
        var charId = p.CharId; long uid = seed.Uid; int seedId = seed.ItemId; int left = seed.Count - 1;
        p.InvBusy = true;
        RunDb(p, "시드 도감 등록", async (c, tx) =>
        {
            int n = await c.ExecuteAsync("INSERT IGNORE INTO character_arm_dogam (char_id, weapon_id) VALUES (@charId, @weapon)", new { charId, weapon }, tx);
            if (n == 0) return false;   // 이미 등록 — 시드는 그대로 (s_02047)
            if (left <= 0) await c.ExecuteAsync("DELETE FROM character_item WHERE item_uid = @uid AND char_id = @charId", new { uid, charId }, tx);
            else await c.ExecuteAsync("UPDATE character_item SET count = @left WHERE item_uid = @uid AND char_id = @charId", new { left, uid, charId }, tx);
            await InsertLog(c, tx, charId, uid, seedId, -1, LogSeed, weapon);
            return true;
        },
        (ok, result) =>
        {
            p.InvBusy = false;
            if (!ok) { ArmFail(p, A, ArmCode.DbError, uid, weapon); return; }
            if (!(bool)result!) { ArmFail(p, A, ArmCode.AlreadyRegistered, uid, weapon); return; }
            var delta = new S2C_InventoryDelta { Reason = InventoryReason.Use };
            if (left <= 0) { p.Items.Remove(uid); delta.Removed.Add(uid); }
            else { seed.Count = left; delta.Changed.Add(seed.ToInfo()); }
            p.Session.Send(delta);
            if (_armInfo.TryGetValue(charId, out var info)) info.Dogam.Add(weapon);
            OnDogamRegistered(p);   // 도감 등록 수 칭호 "N레벨에 요괴병기 M개 등록" (GameWorld.Equip.cs)
            p.Session.Send(new S2C_ArmResult { Action = A, Code = ArmCode.Ok, ItemUid = uid, WeaponItemId = weapon, Registered = weapon });
            _log.LogInformation("시드 도감 등록: {Name} 시드 {Seed} → 요괴병기 {Weapon}", p.Name, seedId, weapon);
        });
    }

    // ------------------------------------------------------------------ 연성 결과 칸 (GameWorld.Cube 가 부름)

    /// <summary>연성 결과가 들어갈 창고 칸 (원작: 연성 결과 −8 = 창고 가득 s_01604, 성공 "관리창에서 확인해주십시오"). 메뉴 정보가 없으면 −2</summary>
    int CubeBankSlot(Player p) => _armInfo.TryGetValue(p.CharId, out var info) ? FreeBankSlot(p, info) : -2;

    // ------------------------------------------------------------------ 테스트용

    internal int DebugArmBankSlots(long charId) => _armInfo.TryGetValue(charId, out var i) ? i.BankSlots : -1;
}
