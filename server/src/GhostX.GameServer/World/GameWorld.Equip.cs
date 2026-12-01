using Dapper;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>플레이어의 스탯 분배 · 초기화 횟수 · 명예칭호 (DB character 열 + character_title — migration 010)</summary>
public sealed class EquipState
{
    /// <summary>분배한 힘 · 기 · 체 · 속 · 인 (시작 10)</summary>
    public short[] Stats { get; set; } = { 10, 10, 10, 10, 10 };
    /// <summary>능력치 초기화 추가 횟수 (아이템 등, stat_reset_count) · 쓴 횟수 (stat_reset_used). 받은 횟수는 레벨에서 계산 (EquipRules.ResetsGranted)</summary>
    public int ResetCount { get; set; }
    public int ResetUsed { get; set; }
    /// <summary>장착한 명예칭호 (0 = 없음)</summary>
    public int TitleId { get; set; }
    /// <summary>가진 명예칭호 (얻은 순서)</summary>
    public List<TitleInfo> Titles { get; } = new();
    /// <summary>요괴병기 도감 등록 수 (칭호 조건)</summary>
    public int DogamCount { get; set; }
    /// <summary>DB 에 넣는 중인 칭호 (같은 칭호를 두 번 주지 않게)</summary>
    public HashSet<int> Granting { get; } = new();
    /// <summary>옷 uid → 결합된 소마 (GameWorld.NpcFn.cs 의 _somas 캐시와 같은 사전 — 결합 · 분리가 바로 보임)</summary>
    public Dictionary<long, int> Somas { get; set; } = new();
    /// <summary>아이템 uid → 노란 옵션 [종류1, 값1, 종류2, 값2, 종류3, 값3] (character_item_option)</summary>
    public Dictionary<long, int[]> ItemOptions { get; set; } = new();
}

/// <summary>
/// 장비 10칸 · 세트 · 스탯 포인트 · 명예칭호 (원작). 근거 01.Rebuild/03.원작_동작_분석/28-장비_능력치_평판_도감.md
/// - 장착: 예전 C2S_Equip(종류로 칸) + C2S_EquipTo(칸 지정 — 반지 A/B) → GameWorld.Items.cs OnEquip 이 GearSlotFor 로 칸 · 착용 조건(레벨 · 성별)을 물음
/// - 능력치: StatCalc.Compute(…, EquipStatInput) — 스탯 분배 + 요괴병기 힘기체속인 + 고정 옵션 + 세트 누적 + 칭호 (계수 char_stats.csv = 원작 숫자 없음)
/// - 정보창: S2C_CharSheet (원작 창 숫자 = 서버 값 그대로, 중국판 exe 0x6ee731)
/// - 명예칭호: 목록 최대 title_max · 대기 title_standby (원작 숫자 없음), 획득 = GrantTitle (다른 작업이 부름 — 미션 퍼펙트 등),
///   스스로 주는 것 = "N레벨에 요괴병기 M개 등록"(titles.csv cond dogam — 캐릭터 레벨 ≥ N · 도감 등록 ≥ M 으로 읽음, 추정)
/// </summary>
public sealed partial class GameWorld
{
    /// <summary>원작 칭호 획득 결과 byte (중국판 exe 0x587190): 0 성공 · 0xf8 이미 있음(s_01839) · 0xfb 가득(s_01838)</summary>
    public const byte TitleGainOk = 0, TitleGainAlready = 0xf8, TitleGainFull = 0xfb;

    /// <summary>접속 때 (OnJoin — 스탯 계산 전). 중복 접속으로 이어받으면 메모리 값</summary>
    void InitEquip(Player p, S2C_AuthResult auth, Player? old)
    {
        if (old != null) { p.Equip = old.Equip; p.Equip.Granting.Clear(); return; }
        var e = auth.Equip ?? new CharEquipInfo();
        var st = p.Equip;
        if (e.Stats == null || e.Stats.Length != EquipRules.StatCount)
            _log.LogError("캐릭터 {Name} 스탯 줄이 {N}칸 (5칸이어야 함) — 기본 10 으로 읽음", p.Name, e.Stats?.Length ?? 0);
        else st.Stats = (short[])e.Stats.Clone();
        st.ResetCount = e.ResetCount;
        st.ResetUsed = e.ResetUsed;
        st.DogamCount = e.DogamCount;
        st.ItemOptions = e.ItemOptions ?? new Dictionary<long, int[]>();
        // 소마: NPC 기능(K)의 캐시가 이미 있으면 그것(이 서버만 DB 를 고치므로 최신), 없으면 접속 때 읽은 것을 그 캐시로 씀 → 한 사전을 같이 봄
        if (_somas.TryGetValue(p.CharId, out var cached)) st.Somas = cached;
        else { st.Somas = e.Somas ?? new Dictionary<long, int>(); _somas[p.CharId] = st.Somas; }
        foreach (var t in e.Titles ?? new List<TitleInfo>())
        {
            if (!_data.Titles.ContainsKey(t.TitleId)) { _log.LogError("캐릭터 {Name} 가 가진 명예칭호 {Title} 가 titles.csv 에 없음 — 목록에서 뺌", p.Name, t.TitleId); continue; }
            st.Titles.Add(t);
        }
        st.TitleId = e.TitleId;
        if (st.TitleId != 0 && !st.Titles.Any(t => t.TitleId == st.TitleId && !t.Standby))
        {
            _log.LogError("캐릭터 {Name} 의 장착 명예칭호 {Title} 를 가지고 있지 않음(또는 대기열) — 장착 안 함", p.Name, st.TitleId);
            st.TitleId = 0;
        }
        int left = EquipRules.PointsLeft(CS, p.Level, st.Stats);
        if (left < 0) _log.LogError("캐릭터 {Name} Lv{Lv} 스탯 포인트가 {Left} (분배가 레벨보다 많음 — char_stats.csv points_per_level 확인)", p.Name, p.Level, left);
    }

    /// <summary>접속 뒤 (EnterMap · 패시브 정보 다음): 정보창 숫자 · 칭호 목록 · 도감 칭호 검사</summary>
    void OnEquipJoined(Player p)
    {
        SendCharSheet(p);
        SendTitleList(p);
        CheckDogamTitles(p);
    }

    /// <summary>StatCalc 추가 입력 (GameWorld.Combat.cs ApplyStats 가 부름)</summary>
    CharStatInput EquipStatInput(Player p)
    {
        var worn = p.Items.Values.Where(i => i.Container == 1 && EquipRules.IsGearSlot(i.Slot)).ToList();
        // 장착한 옷 + 그 옷에 결합된 소마 (원작 exe 0x6ee2d0 — 옷을 입고 있을 때만 소마 능력치)
        var gear = worn.Select(i => i.ItemId).Concat(worn.Where(i => p.Equip.Somas.ContainsKey(i.Uid)).Select(i => p.Equip.Somas[i.Uid])).ToList();
        var extra = new List<EquipOptValue>();
        var rowIds = new List<int>();   // 칸 줄이 있는 아이템(옷이면 박힌 소마) — 고정 옵션을 두 번 더하지 않게 (EquipRules.Sum rowItemIds, 피드백 16)
        foreach (var i in worn)
            if (p.Equip.ItemOptions.TryGetValue(i.Uid, out var o) && o.Length >= 6)
            {
                for (int k = 0; k < 3; k++) if (o[k * 2] != 0) extra.Add(new EquipOptValue(o[k * 2], o[k * 2 + 1]));
                rowIds.Add(NpcFnRules.IsCloth(i.ItemId) ? (p.Equip.Somas.TryGetValue(i.Uid, out var sm) ? sm : i.ItemId) : i.ItemId);
            }
        int[]? ws = null;
        var w = p.EquippedAt(BagPlanner.EquipWeapon);
        if (w != null && _data.WeaponLevels.TryGetValue(w.ItemId, out var wl))
        {
            int lv = WeaponExpRules.LevelOf(_data, w.ItemId, w.ArmLevel);
            ws = new int[EquipRules.StatCount];
            for (int i = 0; i < ws.Length; i++) ws[i] = Math.Max(0, WeaponExpRules.Stat(wl, i, lv));
        }
        return new CharStatInput { Stats = p.Equip.Stats, WeaponStats = ws, Bonus = EquipRules.Sum(_data, gear, p.Equip.TitleId, extra, rowIds), Def = CS };
    }

    // ------------------------------------------------------------------ 스탯 계수 운영값 (사용자 결정 2026-11-28 S1)

    CharStatsDef? _charStatsEff;

    /// <summary>지금 쓰는 스탯 계수 = char_stats.csv 위에 운영값 live_override "stat.{열}" 을 덮어쓴 것 (SETTINGS_RELOAD 때 다시 만듦)</summary>
    CharStatsDef CS => _charStatsEff ??= BuildCharStats();

    CharStatsDef BuildCharStats()
    {
        var c = _data.CharStats.Clone();
        foreach (var kv in Settings.CharStat)
            if (!c.TrySet(kv.Key, kv.Value)) _log.LogError("스탯 운영값 stat.{Key} = {Value} 을 적용하지 못함 (모르는 열 또는 범위 밖) — csv 값 유지", kv.Key, kv.Value);
        return c;
    }

    int ResetsLeft(Player p) => EquipRules.ResetsLeft(CS, p.Level, p.Equip.ResetCount, p.Equip.ResetUsed);

    /// <summary>운영값을 다시 읽은 뒤 (GameWorld.Commands.cs ApplyOverrides): 계수 다시 만들고 접속 중 캐릭터 능력치 · 정보창 다시</summary>
    void OnCharStatsOverridesApplied()
    {
        _charStatsEff = BuildCharStats();
        if (Settings.CharStat.Count > 0)
            _log.LogInformation("스탯 운영값 {Count}개 적용: {Keys}", Settings.CharStat.Count, string.Join(", ", Settings.CharStat.Select(kv => $"{kv.Key}={kv.Value}")));
        foreach (var p in _players.Values)
        {
            RefreshEquipment(p);
            SendSelfStats(p);
            SendCharSheet(p);
        }
    }

    /// <summary>소마 결합 · 분리 뒤 (GameWorld.NpcFn.cs): 입고 있는 옷이면 능력치 다시</summary>
    void OnSomaChanged(Player p, long clothUid)
    {
        if (p.Items.TryGetValue(clothUid, out var it) && it.Container == 1) AfterCharStatsChange(p);
    }

    /// <summary>노란 옵션이 바뀐 아이템들 (GameWorld.NpcFn.cs 아이템 강화) → DB 에서 다시 읽어 캐시, 입고 있으면 능력치 다시</summary>
    void OnItemOptionsChanged(Player p, params long[] uids)
    {
        long charId = p.CharId;
        RunDb(p, "노란 옵션 다시 읽기", async (c, tx) =>
        {
            var r = new Dictionary<long, int[]?>();
            foreach (var uid in uids)
            {
                var o = await ReadOptions(c, tx, uid, charId);
                r[uid] = o == null ? null : new[] { o.T1, o.V1, o.T2, o.V2, o.T3, o.V3 };
            }
            return r;
        },
        (ok, result) =>
        {
            if (!ok) { _log.LogError("노란 옵션 다시 읽기 DB 실패: {Name} 아이템 {Uids}", p.Name, string.Join(",", uids)); return; }
            bool worn = false;
            foreach (var kv in (Dictionary<long, int[]?>)result!)
            {
                if (kv.Value == null) p.Equip.ItemOptions.Remove(kv.Key); else p.Equip.ItemOptions[kv.Key] = kv.Value;
                if (p.Items.TryGetValue(kv.Key, out var it) && it.Container == 1) worn = true;
            }
            if (worn) AfterCharStatsChange(p);
        });
    }

    void SendCharSheet(Player p)
    {
        var s = p.Stats;
        p.Session.Send(new S2C_CharSheet
        {
            Base = (short[])p.Equip.Stats.Clone(),
            Total = s.Stat.Select(x => (short)Math.Clamp(x, short.MinValue, short.MaxValue)).ToArray(),
            Points = Math.Max(0, EquipRules.PointsLeft(CS, p.Level, p.Equip.Stats)),
            ResetCount = ResetsLeft(p),
            StartStat = (short)CS.StartStat,
            PhysAtk = (int)MathF.Round(s.Atk), PhysDef = (int)MathF.Round(s.Def), MagAtk = (int)MathF.Round(s.MagAtk), MagDef = (int)MathF.Round(s.MagDef),
            CritPermille = (short)MathF.Round(s.CritRate * 1000f), DefRatePermille = (short)MathF.Round(s.DefRate * 1000f),
            MaxHp = p.MaxHp, MaxMp = p.MaxMp, TitleId = p.Equip.TitleId,
        });
    }

    void SendTitleList(Player p) =>
        p.Session.Send(new S2C_TitleList { Titles = p.Equip.Titles.Select(t => new TitleInfo { TitleId = t.TitleId, Standby = t.Standby, ExpiresAt = t.ExpiresAt }).ToList(), Current = p.Equip.TitleId });

    static void EquipResultTo(Player p, EquipOp op, EquipCode code, int arg = 0) =>
        p.Session.Send(new S2C_EquipResult { Op = (byte)op, Code = (byte)code, Arg = arg });

    bool OnEquipMessage(Player p, object msg)
    {
        switch (msg)
        {
            case C2S_EquipTo m: OnEquip(p, m.ItemUid, m.Slot); return true;
            case C2S_StatUp m: OnStatUp(p, m.Stat); return true;
            case C2S_StatReset: OnStatReset(p); return true;
            case C2S_TitleSet m: OnTitleSet(p, m.TitleId); return true;
            case C2S_TitleDelete m: OnTitleDelete(p, m.TitleId); return true;
            case C2S_TitlePromote m: OnTitlePromote(p, m.TitleId); return true;
            default: return false;
        }
    }

    /// <summary>
    /// 요괴병기가 아닌 장비의 칸 (GameWorld.Items.cs OnEquip 이 부름). 장비 10칸 아이템이 아니면 −2 (부른 쪽이 "장착할 수 없음"),
    /// 착용 조건이 안 맞으면 −1 (여기서 이미 알림)
    /// </summary>
    int GearSlotFor(Player p, ItemDef def, int want)
    {
        if (EquipRules.SlotsFor(def).Length == 0) return -2;
        var code = EquipRules.CanWear(def, p.Level, p.Gender);
        if (code == EquipCode.Ok && want != 0 && !EquipRules.CanGoTo(def, want)) code = EquipCode.BadSlot;
        if (code != EquipCode.Ok)
        {
            _log.LogInformation("장착 거절: {Name} 아이템 {Item} {ItemName} → {Why} (칸 {Want}, 아이템 레벨 {Lv} · 성별 {G})",
                p.Name, def.Id, def.Name, EquipRules.Text(code), want, def.Level, def.Gender);
            ItemResult(p, code == EquipCode.BadSlot ? ItemResultCode.BadRequest : ItemResultCode.NotEquipment, EquipRules.Text(code));
            return -1;
        }
        return EquipRules.PickSlot(def, want, s => p.EquippedAt(s) != null);
    }

    // ------------------------------------------------------------------ 스탯 포인트

    static readonly string[] StatColumns = { "stat_str", "stat_spr", "stat_vit", "stat_dex", "stat_pat" };

    void OnStatUp(Player p, byte stat)
    {
        const EquipOp Op = EquipOp.StatUp;
        if (p.Dead) { EquipResultTo(p, Op, EquipCode.Dead, stat); return; }
        if (p.InvBusy) { EquipResultTo(p, Op, EquipCode.Busy, stat); return; }
        var code = EquipRules.CheckStatUp(CS, p.Level, p.Equip.Stats, stat);
        if (code != EquipCode.Ok)
        {
            _log.LogInformation("스탯 올리기 거절: {Name} {Stat} → {Why}", p.Name, stat < 5 ? EquipRules.StatNames[stat] : $"번호 {stat}", EquipRules.Text(code));
            EquipResultTo(p, Op, code, stat);
            return;
        }
        long charId = p.CharId; short old = p.Equip.Stats[stat]; string col = StatColumns[stat];
        p.InvBusy = true;
        RunDb(p, "스탯 올리기", async (c, tx) =>
        {
            int n = await c.ExecuteAsync($"UPDATE `character` SET {col} = {col} + 1 WHERE char_id = @charId AND {col} = @old", new { charId, old }, tx);
            if (n != 1) throw new InvalidOperationException($"{col} 가 메모리 값 {old} 과 다름");
            return null;
        },
        (ok, _) =>
        {
            p.InvBusy = false;
            if (!ok) { EquipResultTo(p, Op, EquipCode.DbError, stat); return; }
            p.Equip.Stats[stat] = (short)(old + 1);
            _log.LogInformation("스탯 올림: {Name} {Stat} {Old}→{New} (남은 포인트 {Left})", p.Name, EquipRules.StatNames[stat], old, old + 1,
                EquipRules.PointsLeft(CS, p.Level, p.Equip.Stats));
            AfterCharStatsChange(p);
            EquipResultTo(p, Op, EquipCode.Ok, stat);
        });
    }

    void OnStatReset(Player p)
    {
        const EquipOp Op = EquipOp.StatReset;
        if (p.Dead) { EquipResultTo(p, Op, EquipCode.Dead); return; }
        if (p.InvBusy) { EquipResultTo(p, Op, EquipCode.Busy); return; }
        int leftNow = ResetsLeft(p);
        var code = EquipRules.CheckReset(CS, p.Equip.Stats, leftNow);
        if (code != EquipCode.Ok)
        {
            _log.LogInformation("능력치 초기화 거절: {Name} → {Why} (남은 횟수 {N})", p.Name, EquipRules.Text(code), leftNow);
            EquipResultTo(p, Op, code);
            return;
        }
        long charId = p.CharId; int start = CS.StartStat; int used = p.Equip.ResetUsed;
        p.InvBusy = true;
        RunDb(p, "능력치 초기화", async (c, tx) =>
        {
            // 쓴 횟수 +1 (받은 횟수는 레벨에서 계산 — 사용자 결정 S2). 메모리 값과 다르면 거절
            int n = await c.ExecuteAsync(
                "UPDATE `character` SET stat_str = @start, stat_spr = @start, stat_vit = @start, stat_dex = @start, stat_pat = @start, " +
                "stat_reset_used = stat_reset_used + 1 WHERE char_id = @charId AND stat_reset_used = @used", new { charId, start, used }, tx);
            if (n != 1) throw new InvalidOperationException($"stat_reset_used 가 메모리 값 {used} 과 다름");
            return null;
        },
        (ok, _) =>
        {
            p.InvBusy = false;
            if (!ok) { EquipResultTo(p, Op, EquipCode.DbError); return; }
            for (int i = 0; i < EquipRules.StatCount; i++) p.Equip.Stats[i] = (short)start;
            p.Equip.ResetUsed = used + 1;
            _log.LogInformation("능력치 초기화: {Name} (남은 횟수 {N}, 남은 포인트 {Left})", p.Name, ResetsLeft(p),
                EquipRules.PointsLeft(CS, p.Level, p.Equip.Stats));
            AfterCharStatsChange(p);
            EquipResultTo(p, Op, EquipCode.Ok);
        });
    }

    /// <summary>스탯 · 칭호가 바뀐 뒤: 스탯 다시 → HP · GP 위 · 정보창</summary>
    /// <summary>의상 겉모습 (2026-11-30): 입은 의상이 바뀌었으면 같은 방 모두(나 포함)에게 S2C_EntityCostume</summary>
    void BroadcastCostumeIfChanged(Player p)
    {
        var costumes = p.CostumeIds();
        var key = string.Join(",", costumes);
        if (key == p.ShownCostumes) return;
        p.ShownCostumes = key;
        p.Room?.Broadcast(new S2C_EntityCostume { EntityId = p.CharId, Costumes = costumes });
    }

    void AfterCharStatsChange(Player p)
    {
        // 머리 위 이름표 칭호 (피드백 5 후속 2026-11-30): 장착 칭호가 바뀌었으면 같은 방 모두(나 포함)에게
        if (p.Equip.TitleId != p.ShownTitleId)
        {
            p.ShownTitleId = p.Equip.TitleId;
            p.Room?.Broadcast(new S2C_EntityTitle { EntityId = p.CharId, TitleId = p.Equip.TitleId });
        }
        BroadcastCostumeIfChanged(p);
        RefreshEquipment(p);
        SendSelfStats(p);
        SendCharSheet(p);
        SaveCharacter(p);   // 최대 HP 가 바뀌면 HP 도 같이 (스탯 · 칭호 열은 이미 저장됨)
    }

    // ------------------------------------------------------------------ 명예칭호

    int TitleListCount(Player p) => p.Equip.Titles.Count(t => !t.Standby);

    /// <summary>새 칭호를 넣을 자리 (GrantTitle · 관리자 TITLE_GRANT 공용): 목록이 차면 대기열, 대기열도 차면 가장 먼저 들어온 대기 칭호를 지움. titles = 받은 순서</summary>
    readonly record struct TitleGrantPlan(bool Standby, int Dropped, bool Full);
    TitleGrantPlan PlanTitleGrant(IReadOnlyList<TitleInfo> titles)
    {
        var cs = CS;
        bool standby = titles.Count(t => !t.Standby) >= cs.TitleMax;
        if (standby && cs.TitleStandby <= 0) return new TitleGrantPlan(true, 0, true);
        var standbys = titles.Where(t => t.Standby).ToList();
        int dropped = standby && standbys.Count >= cs.TitleStandby ? standbys[0].TitleId : 0;
        return new TitleGrantPlan(standby, dropped, false);
    }

    /// <summary>
    /// 명예칭호 주기 (다른 작업이 부름 — 미션 퍼펙트 = titles.csv cond mission · ref 미션 번호 등).
    /// 목록이 차 있으면 대기 명예칭호로, 대기도 차 있으면 가장 먼저 들어온 대기 칭호를 지움 (원작 s_01926 — 추정)
    /// </summary>
    public void GrantTitle(Player p, int titleId)
    {
        if (!_data.Titles.TryGetValue(titleId, out var def)) { _log.LogError("명예칭호 지급 실패: {Name} 칭호 {Title} 가 titles.csv 에 없음", p.Name, titleId); return; }
        if (p.Equip.Titles.Any(t => t.TitleId == titleId))
        {
            p.Session.Send(new S2C_TitleGained { Result = TitleGainAlready, TitleId = titleId });
            return;
        }
        if (!p.Equip.Granting.Add(titleId)) return;
        var plan = PlanTitleGrant(p.Equip.Titles);
        bool standby = plan.Standby;
        if (plan.Full)
        {
            p.Equip.Granting.Remove(titleId);
            _log.LogInformation("명예칭호 지급 못 함: {Name} {Title} {TitleName} → 목록 가득 (대기열 없음)", p.Name, titleId, def.Name);
            p.Session.Send(new S2C_TitleGained { Result = TitleGainFull, TitleId = titleId });
            return;
        }
        int dropped = plan.Dropped;
        if (def.Unique) _log.LogWarning("UNIQUE 명예칭호 {Title} {TitleName} 지급 (서버 전체 한 명 규칙은 결정 필요 — 지금은 검사 안 함): {Name}", titleId, def.Name, p.Name);
        long charId = p.CharId;
        RunDb(p, "명예칭호 지급", async (c, tx) =>
        {
            if (dropped != 0) await c.ExecuteAsync("DELETE FROM character_title WHERE char_id = @charId AND title_id = @dropped", new { charId, dropped }, tx);
            int n = await c.ExecuteAsync("INSERT IGNORE INTO character_title (char_id, title_id, standby) VALUES (@charId, @titleId, @sb)", new { charId, titleId, sb = standby ? 1 : 0 }, tx);
            return n;
        },
        (ok, result) =>
        {
            p.Equip.Granting.Remove(titleId);
            if (!ok) { _log.LogError("명예칭호 지급 DB 실패: {Name} 칭호 {Title}", p.Name, titleId); return; }
            if (dropped != 0) p.Equip.Titles.RemoveAll(t => t.TitleId == dropped);
            if ((int)result! == 0)
            {
                _log.LogError("명예칭호 지급: {Name} 칭호 {Title} 가 DB 에는 이미 있음 (메모리와 다름) — 다시 접속하면 맞춰짐", p.Name, titleId);
                return;
            }
            p.Equip.Titles.Add(new TitleInfo { TitleId = titleId, Standby = standby });
            _log.LogInformation("명예칭호 획득: {Name} {Title} {TitleName}{Standby}{Dropped}", p.Name, titleId, def.Name, standby ? " (대기열)" : "",
                dropped != 0 ? $" — 대기열 칭호 {dropped} 지움" : "");
            p.Session.Send(new S2C_TitleGained { Result = TitleGainOk, TitleId = titleId, Standby = standby, Dropped = dropped });
            SendTitleList(p);
        });
    }

    /// <summary>"N레벨에 요괴병기 M개 등록" 칭호 (titles.csv cond dogam — 1차만). 접속 · 레벨업 · 시드 도감 등록 때</summary>
    void CheckDogamTitles(Player p)
    {
        foreach (var t in _data.Titles.Values)
        {
            if (t.Cond != "dogam" || t.Phase > Settings.ContentPhase) continue;   // 운영값 content.phase (기본 1 = 1차만, QUEST 2026-11-29)
            if (p.Level < t.CondLevel || p.Equip.DogamCount < t.CondCount) continue;
            if (p.Equip.Titles.Any(x => x.TitleId == t.Id) || p.Equip.Granting.Contains(t.Id)) continue;
            GrantTitle(p, t.Id);
        }
    }

    /// <summary>
    /// 미션 PERFECT CLEAR 보상 칭호 (GameWorld.Mission.cs 가 결과 종류 Perfect 일 때 부름).
    /// 근거: 원작 list_mission.xml rewardTitle(보상칭호 — rewardItem 과 같은 PERFECT CLEAR 보상, missions.csv reward_title) ·
    /// list_reputation EXPLAIN "미션 N 퍼펙트 클리어" · 미궁 "… 정복". 칭호는 이름으로 찾음 (titles.csv — 1·2차 38개 모두 한 개씩 맞음)
    /// </summary>
    void GrantMissionPerfectTitle(Player p, MissionDef m)
    {
        var name = (m.RewardTitle ?? "").Trim();
        if (name.Length == 0) return;
        // 사용자 결정 2026-11-28 (S4): 중국판 전용 칭호 제거 → 중국판(2차) 미션 퍼펙트는 칭호 없이 (검증기 ValidateEquip 같은 규칙)
        if (GameData.MissionTitleExcluded(m)) { _log.LogInformation("미션 {Mission} 퍼펙트: 보상 칭호 '{Title}' 는 중국판 칭호라 지급 안 함 (사용자 결정)", m.Id, name); return; }
        var t = _data.Titles.Values.FirstOrDefault(x => x.Name == name);
        if (t == null) { _log.LogError("미션 {Mission} 퍼펙트 보상 칭호 '{Title}' 가 titles.csv 에 없음 — 지급 못 함", m.Id, name); return; }
        GrantTitle(p, t.Id);
    }

    /// <summary>도감 등록이 새로 됐을 때 — 시드 (GameWorld.ArmMenu.cs OnSeedRegister) · 얻은 요괴병기 자동 등록 1종마다 (GameWorld.ArmDogam.cs, 이슈 #9)</summary>
    void OnDogamRegistered(Player p)
    {
        p.Equip.DogamCount++;
        CheckDogamTitles(p);
    }

    /// <summary>레벨업 뒤 (GameWorld.Combat.cs AddExp): 스탯 포인트가 늘어남 → 정보창, 도감 칭호 레벨 조건</summary>
    void OnEquipLevelUp(Player p)
    {
        SendCharSheet(p);
        CheckDogamTitles(p);
    }

    void OnTitleSet(Player p, int titleId)
    {
        const EquipOp Op = EquipOp.TitleSet;
        if (p.InvBusy) { EquipResultTo(p, Op, EquipCode.Busy, titleId); return; }
        if (titleId != 0)
        {
            var have = p.Equip.Titles.FirstOrDefault(t => t.TitleId == titleId);
            if (have == null) { EquipResultTo(p, Op, EquipCode.NoTitle, titleId); return; }
            if (have.Standby) { EquipResultTo(p, Op, EquipCode.TitleStandby, titleId); return; }
        }
        if (p.Equip.TitleId == titleId) { EquipResultTo(p, Op, EquipCode.Ok, titleId); return; }
        long charId = p.CharId;
        p.InvBusy = true;
        RunDb(p, "명예칭호 변경", async (c, tx) =>
        {
            await c.ExecuteAsync("UPDATE `character` SET title_id = @titleId WHERE char_id = @charId", new { charId, titleId }, tx);
            return null;
        },
        (ok, _) =>
        {
            p.InvBusy = false;
            if (!ok) { EquipResultTo(p, Op, EquipCode.DbError, titleId); return; }
            p.Equip.TitleId = titleId;
            _log.LogInformation("명예칭호 {What}: {Name} {Title}", titleId == 0 ? "해제" : "변경", p.Name, titleId);
            AfterCharStatsChange(p);
            SendTitleList(p);
            EquipResultTo(p, Op, EquipCode.Ok, titleId);   // 클라: 원작 s_01930 변경 · s_01931 해제
        });
    }

    void OnTitleDelete(Player p, int titleId)
    {
        const EquipOp Op = EquipOp.TitleDelete;
        if (p.InvBusy) { EquipResultTo(p, Op, EquipCode.Busy, titleId); return; }
        if (!p.Equip.Titles.Any(t => t.TitleId == titleId)) { EquipResultTo(p, Op, EquipCode.NoTitle, titleId); return; }
        bool wasCurrent = p.Equip.TitleId == titleId;
        long charId = p.CharId;
        p.InvBusy = true;
        RunDb(p, "명예칭호 삭제", async (c, tx) =>
        {
            await c.ExecuteAsync("DELETE FROM character_title WHERE char_id = @charId AND title_id = @titleId", new { charId, titleId }, tx);
            if (wasCurrent) await c.ExecuteAsync("UPDATE `character` SET title_id = 0 WHERE char_id = @charId", new { charId }, tx);
            return null;
        },
        (ok, _) =>
        {
            p.InvBusy = false;
            if (!ok) { EquipResultTo(p, Op, EquipCode.DbError, titleId); return; }
            p.Equip.Titles.RemoveAll(t => t.TitleId == titleId);
            _log.LogInformation("명예칭호 삭제: {Name} {Title}{Cur}", p.Name, titleId, wasCurrent ? " (장착 중이던 것 — 해제)" : "");
            if (wasCurrent) { p.Equip.TitleId = 0; AfterCharStatsChange(p); }
            SendTitleList(p);
            EquipResultTo(p, Op, EquipCode.Ok, titleId);
        });
    }

    void OnTitlePromote(Player p, int titleId)
    {
        const EquipOp Op = EquipOp.TitlePromote;
        if (p.InvBusy) { EquipResultTo(p, Op, EquipCode.Busy, titleId); return; }
        var have = p.Equip.Titles.FirstOrDefault(t => t.TitleId == titleId);
        if (have == null || !have.Standby) { EquipResultTo(p, Op, EquipCode.NoTitle, titleId); return; }
        if (TitleListCount(p) >= CS.TitleMax) { EquipResultTo(p, Op, EquipCode.TitleFull, titleId); return; }   // 원작 s_01838
        long charId = p.CharId;
        p.InvBusy = true;
        RunDb(p, "명예칭호 정식", async (c, tx) =>
        {
            await c.ExecuteAsync("UPDATE character_title SET standby = 0 WHERE char_id = @charId AND title_id = @titleId", new { charId, titleId }, tx);
            return null;
        },
        (ok, _) =>
        {
            p.InvBusy = false;
            if (!ok) { EquipResultTo(p, Op, EquipCode.DbError, titleId); return; }
            have.Standby = false;
            _log.LogInformation("명예칭호 정식: {Name} {Title} (대기열 → 목록)", p.Name, titleId);
            SendTitleList(p);
            EquipResultTo(p, Op, EquipCode.Ok, titleId);
        });
    }

    // ---- 테스트용
    internal (short[] Stats, int Reset, int Title, int Titles, float DefRate) DebugEquip(long charId)
    {
        var p = _players[charId];
        return ((short[])p.Equip.Stats.Clone(), ResetsLeft(p), p.Equip.TitleId, p.Equip.Titles.Count, p.Stats.DefRate);
    }

    internal void DebugGrantTitle(long charId, int titleId) => GrantTitle(_players[charId], titleId);
    internal void DebugMissionPerfectTitle(long charId, int missionId) => GrantMissionPerfectTitle(_players[charId], _data.Missions[missionId]);
}
