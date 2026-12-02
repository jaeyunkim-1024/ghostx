using System.Text.Json;
using Dapper;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;
using MySqlConnector;

namespace GhostX.GameServer.World;

/// <summary>
/// 관리자 화면 A7 (2026-11-30 ADMIN) — server_command 추가 명령. 기존 ITEM_GRANT 와 같은 방식:
/// 접속 중이면 메모리 + 같은 트랜잭션 DB → 클라에 알림, 접속 안 했으면 DB 만 (접속 중에 관리자 서버가 DB 를 직접 쓰면 게임 서버 저장이 덮어쓰므로 게임 서버 한 곳에서만).
/// 클라 프로토콜은 바꾸지 않음 — 기존 메시지(InventoryDelta · GoldDelta · BpDelta · LevelUp · ExpGain · MailArrived · DungeonEnterResult)만 씀.
///   CHAR_EDIT    {level?, exp?, gold?, bp?, stats?[5]}  레벨 · 경험치 · 소지금(원) · BP · 다섯 스탯 직접 수정 (주어진 것만)
///   ITEM_REMOVE  {itemUid, count?}                       아이템 회수(개수) · 삭제(count 없음 = 전부). item_log reason 90 (ref = cmd_id)
///   ITEM_ENHANCE {itemUid, enhance}                      character_item.enhance 칸 수정 (0~100)
///   MAIL_SEND    {text, itemId?, count?}                 우편(쪽지)으로 보상 — 보낸 사람 "관리자", 받기는 기존 쪽지 받기 그대로 (item_log 41)
///   CHAR_MISSION {missionId, mapId?}                     접속 중 캐릭터를 미션(던전) 맵으로 — mapId 없으면 입장 맵, 있으면 그 미션 안의 그 방 (12-03). 혼자일 때만 (던전 = 파티 인스턴스라 오프라인 불가)
/// </summary>
public sealed partial class GameWorld
{
    /// <summary>item_log.reason 90 = 관리자 회수 · 삭제 (ref = server_command.cmd_id)</summary>
    const int AdminRemoveLogReason = 90;
    /// <summary>관리자 수정 상한 (원작 숫자 없음 — 리메이크 관리 화면 범위, 관리자 서버 CharacterController 와 같음)</summary>
    public const long AdminGoldMax = 9_999_999_999, AdminBpMax = 9_999_999_999;
    public const int AdminEnhanceMax = 100;
    const string AdminMailFrom = "관리자";

    static long? NumL(JsonElement p, string name) =>
        p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : null;

    static string? Str(JsonElement p, string name) =>
        p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    // ------------------------------------------------------------------ CHAR_EDIT

    sealed record EditTarget(short Level, long Exp, long Gold, long Bp, short[] Stats);

    /// <summary>
    /// 범위 검사: 레벨 1~만렙, 경험치 0 ~ 다음 레벨 필요량−1 (만렙이면 0), 소지금 · BP 0~AdminGoldMax, 스탯 시작값 이상.
    /// 레벨을 바꿔도 남은 스탯 포인트(EquipRules.PointsLeft — 저장 안 함, 레벨로 계산)가 0 이상이어야 하고,
    /// 이미 배운 캐릭터 패시브 포인트도 그 레벨에서 받는 양을 넘으면 거절 (먼저 초기화).
    /// </summary>
    EditTarget PlanEdit(JsonElement pl, short curLevel, long curExp, long curGold, long curBp, short[] curStats, IReadOnlyDictionary<int, int> passives)
    {
        var lv = NumL(pl, "level"); var exp = NumL(pl, "exp"); var gold = NumL(pl, "gold"); var bp = NumL(pl, "bp");
        short[]? stats = null;
        if (pl.TryGetProperty("stats", out var sv) && sv.ValueKind == JsonValueKind.Array)
        {
            if (sv.GetArrayLength() != EquipRules.StatCount) throw Bad($"스탯은 {EquipRules.StatCount}개(힘 · 기 · 체 · 속 · 인)여야 합니다.");
            stats = sv.EnumerateArray().Select(e => e.TryGetInt32(out var n) ? n : -1).Select(n => n is < 0 or > short.MaxValue ? throw Bad("스탯 값이 올바르지 않습니다.") : (short)n).ToArray();
        }
        if (lv == null && exp == null && gold == null && bp == null && stats == null) throw Bad("바꿀 값이 없습니다.");

        int max = _data.Player.MaxLevel;
        if (lv is < 1 || lv > max) throw Bad($"레벨은 1~{max} 입니다.");
        short level = (short)(lv ?? curLevel);
        long need = level >= max ? 0 : _data.ExpToNext(level);
        long e = exp ?? (level == curLevel ? curExp : Math.Min(curExp, Math.Max(0, need - 1)));
        if (need <= 0 && level != curLevel && exp == null) e = 0;
        if (e < 0 || (need > 0 && e >= need) || (need <= 0 && exp != null && e != 0))
            throw Bad(need > 0 ? $"레벨 {level} 경험치는 0 ~ {need - 1:N0} 입니다." : "만렙 경험치는 0 입니다.");
        if (gold is < 0 || gold > AdminGoldMax) throw Bad($"소지금은 0 ~ {AdminGoldMax:N0}원 입니다.");
        if (bp is < 0 || bp > AdminBpMax) throw Bad($"BP 는 0 ~ {AdminBpMax:N0} 입니다.");

        var st = stats ?? curStats;
        var start = CS.StartStat;
        for (int i = 0; i < EquipRules.StatCount; i++)
            if (st[i] < start) throw Bad($"{EquipRules.StatNames[i]} 은(는) 시작값 {start} 이상입니다.");
        var left = EquipRules.PointsLeft(CS, level, st);
        if (left < 0)
            throw Bad($"스탯 포인트가 모자랍니다: 레벨 {level} 총 {EquipRules.PointsTotal(CS, level)} · 분배 {EquipRules.PointsTotal(CS, level) - left} (스탯을 낮추거나 레벨을 올리세요).");
        var pLeft = PassiveTreeRules.Remaining(_data, level, passives);
        if (pLeft < 0)
            throw Bad($"레벨 {level} 로 내리면 이미 배운 캐릭터 패시브 포인트 {PassiveTreeRules.Spent(_data, passives)} 가 받을 수 있는 양을 넘습니다 — 먼저 스킬트리 초기화.");
        return new EditTarget(level, e, gold ?? curGold, bp ?? curBp, st.ToArray());
    }

    static string EditSummary(short l0, long e0, long g0, long b0, short[] s0, EditTarget t)
    {
        var parts = new List<string>();
        if (t.Level != l0) parts.Add($"레벨 {l0}→{t.Level}");
        if (t.Exp != e0) parts.Add($"경험치 {e0:N0}→{t.Exp:N0}");
        if (t.Gold != g0) parts.Add($"소지금 {g0:N0}→{t.Gold:N0}원");
        if (t.Bp != b0) parts.Add($"BP {b0:N0}→{t.Bp:N0}");
        if (!s0.SequenceEqual(t.Stats)) parts.Add($"스탯 {string.Join("/", s0)}→{string.Join("/", t.Stats)}");
        return parts.Count == 0 ? "바뀐 값 없음" : string.Join(" · ", parts);
    }

    const string EditSql =
        "UPDATE `character` SET level = @Level, exp = @Exp, gold = @Gold, bp = @Bp, stat_str = @S0, stat_spr = @S1, stat_vit = @S2, stat_dex = @S3, stat_pat = @S4 " +
        "WHERE char_id = @cid AND deleted_at IS NULL";

    static object EditArgs(EditTarget t, long cid) => new { t.Level, t.Exp, t.Gold, t.Bp, S0 = t.Stats[0], S1 = t.Stats[1], S2 = t.Stats[2], S3 = t.Stats[3], S4 = t.Stats[4], cid };

    sealed record EditRow(short Level, long Exp, long Gold, long Bp, short S0, short S1, short S2, short S3, short S4);

    void CmdCharEdit(ServerCommandRow cmd, TaskCompletionSource<bool> done)
    {
        var cid = CharIdOf(cmd);
        var pl = Payload(cmd);

        if (_players.TryGetValue(cid, out var p))
        {
            if (p.InvBusy) { Schedule(TimeSpan.FromMilliseconds(200), () => RunCommand(cmd, done)); return; }   // 진행 중인 인벤 · 스탯 작업 뒤에
            short l0 = p.Level; long e0 = p.Exp, g0 = p.Gold, b0 = p.Bp; var s0 = p.Equip.Stats.ToArray();
            var t = PlanEdit(pl, l0, e0, g0, b0, s0, p.Passives);
            var summary = EditSummary(l0, e0, g0, b0, s0, t);
            p.InvBusy = true;
            Finish(cmd, done, true, "", async (c, tx) =>
            {
                var n = await c.ExecuteAsync(EditSql, EditArgs(t, cid), tx);
                return n == 0 ? new WorkResult(false, "캐릭터를 찾을 수 없습니다.") : new WorkResult(true, "접속 중 — " + summary);
            },
            (ok, _) =>
            {
                p.InvBusy = false;
                if (!ok || !_players.TryGetValue(cid, out var q) || q != p) return;
                bool levelChanged = p.Level != t.Level;
                long dGold = t.Gold - p.Gold, dBp = t.Bp - p.Bp;
                p.Level = t.Level; p.Exp = t.Exp; p.Gold = t.Gold; p.Bp = t.Bp;
                for (int i = 0; i < EquipRules.StatCount; i++) p.Equip.Stats[i] = t.Stats[i];
                RefreshEquipment(p);   // 레벨 · 스탯 → 최대 HP · GP · 공격력
                if (levelChanged)
                {
                    p.Room.Broadcast(new S2C_LevelUp { EntityId = p.CharId, Level = p.Level, Hp = p.Hp, MaxHp = p.MaxHp, Mp = p.Mp, MaxMp = p.MaxMp });
                    SendPassiveInfo(p, PassiveInfoReason.LevelUp);
                    OnEquipLevelUp(p);
                }
                var need = p.Level >= _data.Player.MaxLevel ? 0 : _data.ExpToNext(p.Level);
                p.Session.Send(new S2C_ExpGain { Gained = 0, Exp = p.Exp, Level = p.Level, Need = Math.Max(0, need) });
                if (dGold != 0) p.Session.Send(new S2C_GoldDelta { Delta = dGold, Gold = p.Gold });
                if (dBp != 0) p.Session.Send(new S2C_BpDelta { Delta = dBp, Bp = p.Bp });
                AfterCharStatsChange(p);   // HP · GP 위 · 정보창 + 저장(레벨 · 경험치 · 원 · BP — 그 사이 주기 저장이 옛 값을 썼어도 다시 씀)
                p.Session.Send(new S2C_ServerNotice { Text = "관리자가 캐릭터 정보를 바꿨습니다." });
            });
            return;
        }

        Finish(cmd, done, true, "", async (c, tx) =>
        {
            var r = await c.QuerySingleOrDefaultAsync<EditRow>(
                "SELECT level AS Level, exp AS Exp, gold AS Gold, bp AS Bp, stat_str AS S0, stat_spr AS S1, stat_vit AS S2, stat_dex AS S3, stat_pat AS S4 " +
                "FROM `character` WHERE char_id = @cid AND deleted_at IS NULL FOR UPDATE", new { cid }, tx);
            if (r == null) return new WorkResult(false, "캐릭터를 찾을 수 없습니다.");
            var skills = (await c.QueryAsync<int>("SELECT skill_id FROM character_skill WHERE char_id = @cid", new { cid }, tx)).ToList();
            var passives = PassiveTreeRules.LevelsFromSkills(_data, skills);
            var s0 = new[] { r.S0, r.S1, r.S2, r.S3, r.S4 };
            EditTarget t;
            try { t = PlanEdit(pl, r.Level, r.Exp, r.Gold, r.Bp, s0, passives); }
            catch (CommandInputException ex) { return new WorkResult(false, ex.Message); }
            await c.ExecuteAsync(EditSql, EditArgs(t, cid), tx);
            return new WorkResult(true, "오프라인 — " + EditSummary(r.Level, r.Exp, r.Gold, r.Bp, s0, t));
        });
    }

    // ------------------------------------------------------------------ ITEM_REMOVE

    /// <summary>
    /// 오프라인 회수용 아이템 줄. 위치 생성자 record 면 Dapper 가 DB 형(container TINYINT = sbyte)과 정확히 같은 생성자를 찾다가 실패해
    /// 오프라인 ITEM_REMOVE 가 늘 「처리 실패」였음(2026-11-30 운영 cmd 88) → 속성 클래스(숫자 형 변환은 Dapper 가 함)
    /// </summary>
    sealed class ItemRowDb
    {
        public int ItemId { get; set; }
        public byte Container { get; set; }
        public short Slot { get; set; }
        public int Count { get; set; }
    }

    static string ItemWhere(byte container) => container switch { 0 => "가방", 1 => "장비", 2 => "창고", 3 => "요괴병기 창고", _ => $"칸 {container}" };

    void CmdItemRemove(ServerCommandRow cmd, TaskCompletionSource<bool> done)
    {
        var cid = CharIdOf(cmd);
        var pl = Payload(cmd);
        var uid = NumL(pl, "itemUid") ?? throw Bad("payload 에 itemUid 가 없습니다.");
        var want = NumL(pl, "count");
        if (want is < 1) throw Bad("회수 개수는 1 이상입니다.");
        var cmdId = cmd.CmdId;
        string Name(int itemId) => _data.Items.TryGetValue(itemId, out var d) ? d.Name : $"아이템 {itemId}";

        if (_players.TryGetValue(cid, out var p))
        {
            if (p.InvBusy) { Schedule(TimeSpan.FromMilliseconds(200), () => RunCommand(cmd, done)); return; }
            if (!p.Items.TryGetValue(uid, out var it)) throw Bad($"아이템 칸 {uid} 이 이 캐릭터에 없습니다.");
            if (it.Container == 1) throw Bad("접속 중에는 장착한 아이템을 회수할 수 없습니다 — 접속을 끊은 뒤 다시 하세요.");
            int have = it.Count, count = (int)Math.Min(want ?? have, have), itemId = it.ItemId;
            byte container = it.Container;
            p.InvBusy = true;
            Finish(cmd, done, true, "", async (c, tx) =>
            {
                int left = await TakeAny(c, tx, cid, uid, itemId, container, have, count, cmdId);
                return new WorkResult(true, $"접속 중 — {ItemWhere(container)} {Name(itemId)} ×{count} 회수 (남음 {left})", left);
            },
            (ok, data) =>
            {
                p.InvBusy = false;
                if (!ok || data is not int left || !_players.TryGetValue(cid, out var q) || q != p) return;
                var delta = new S2C_InventoryDelta { Reason = InventoryReason.Admin };
                if (p.Items.TryGetValue(uid, out var cur))
                {
                    if (left <= 0) { p.Items.Remove(uid); delta.Removed.Add(uid); }
                    else { cur.Count = left; delta.Changed.Add(cur.ToInfo()); }
                }
                p.Session.Send(delta);
                p.Session.Send(new S2C_ServerNotice { Text = $"관리자가 {Name(itemId)} {count}개를 회수했습니다." });
            });
            return;
        }

        Finish(cmd, done, true, "", async (c, tx) =>
        {
            var alive = await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM `character` WHERE char_id = @cid AND deleted_at IS NULL FOR UPDATE", new { cid }, tx);
            if (alive == 0) return new WorkResult(false, "캐릭터를 찾을 수 없습니다.");
            var r = await c.QuerySingleOrDefaultAsync<ItemRowDb>(
                "SELECT item_id AS ItemId, container AS Container, slot AS Slot, count AS Count FROM character_item WHERE item_uid = @uid AND char_id = @cid FOR UPDATE",
                new { uid, cid }, tx);
            if (r == null) return new WorkResult(false, $"아이템 칸 {uid} 이 이 캐릭터에 없습니다.");
            if (r.Container == 1 && r.Slot == BagPlanner.EquipWeapon) return new WorkResult(false, "장착 중인 활성 요괴병기는 회수할 수 없습니다 (캐릭터에 무기가 없어짐).");
            int count = (int)Math.Min(want ?? r.Count, r.Count);
            int left = await TakeAny(c, tx, cid, uid, r.ItemId, r.Container, r.Count, count, cmdId);
            return new WorkResult(true, $"오프라인 — {ItemWhere(r.Container)} {Name(r.ItemId)} ×{count} 회수 (남음 {left})");
        });
    }

    /// <summary>어느 칸이든 빼기 (개수가 메모리 · 읽은 값과 다르면 중단 — 복제 방지) + item_log 90</summary>
    static async Task<int> TakeAny(MySqlConnection c, MySqlTransaction tx, long charId, long uid, int itemId, byte container, int have, int count, long cmdId)
    {
        int left = have - count;
        int n = left <= 0
            ? await c.ExecuteAsync("DELETE FROM character_item WHERE item_uid = @uid AND char_id = @charId AND container = @container AND count = @have", new { uid, charId, container, have }, tx)
            : await c.ExecuteAsync("UPDATE character_item SET count = @left WHERE item_uid = @uid AND char_id = @charId AND container = @container AND count = @have", new { left, uid, charId, container, have }, tx);
        if (n != 1) throw new InvalidOperationException($"아이템 칸 {uid} 이 없거나 개수가 다름 (회수 중단)");
        await InsertLog(c, tx, charId, uid, itemId, -count, AdminRemoveLogReason, cmdId);
        return Math.Max(0, left);
    }

    // ------------------------------------------------------------------ ITEM_ENHANCE

    void CmdItemEnhance(ServerCommandRow cmd, TaskCompletionSource<bool> done)
    {
        var cid = CharIdOf(cmd);
        var pl = Payload(cmd);
        var uid = NumL(pl, "itemUid") ?? throw Bad("payload 에 itemUid 가 없습니다.");
        var enh = NumL(pl, "enhance") ?? throw Bad("payload 에 enhance 가 없습니다.");
        if (enh is < 0 or > AdminEnhanceMax) throw Bad($"강화 값은 0~{AdminEnhanceMax} 입니다.");
        byte value = (byte)enh;
        string Name(int itemId) => _data.Items.TryGetValue(itemId, out var d) ? d.Name : $"아이템 {itemId}";

        if (_players.TryGetValue(cid, out var p))
        {
            if (p.InvBusy) { Schedule(TimeSpan.FromMilliseconds(200), () => RunCommand(cmd, done)); return; }
            if (!p.Items.TryGetValue(uid, out var it)) throw Bad($"아이템 칸 {uid} 이 이 캐릭터에 없습니다.");
            byte old = it.Enhance; int itemId = it.ItemId;
            p.InvBusy = true;
            Finish(cmd, done, true, "", async (c, tx) =>
            {
                var n = await c.ExecuteAsync("UPDATE character_item SET enhance = @value WHERE item_uid = @uid AND char_id = @cid", new { value, uid, cid }, tx);
                return n == 0 ? new WorkResult(false, $"아이템 칸 {uid} 이 DB 에 없습니다.") : new WorkResult(true, $"접속 중 — {Name(itemId)} 강화 {old}→{value}");
            },
            (ok, _) =>
            {
                p.InvBusy = false;
                if (!ok || !_players.TryGetValue(cid, out var q) || q != p || !p.Items.TryGetValue(uid, out var cur)) return;
                cur.Enhance = value;
                p.Session.Send(new S2C_InventoryDelta { Reason = InventoryReason.Admin, Changed = new List<ItemSlotInfo> { cur.ToInfo() } });
            });
            return;
        }

        Finish(cmd, done, true, "", async (c, tx) =>
        {
            var r = await c.QuerySingleOrDefaultAsync<(int ItemId, sbyte Enhance)?>(
                "SELECT i.item_id, i.enhance FROM character_item i JOIN `character` c ON c.char_id = i.char_id AND c.deleted_at IS NULL " +
                "WHERE i.item_uid = @uid AND i.char_id = @cid FOR UPDATE", new { uid, cid }, tx);
            if (r == null) return new WorkResult(false, $"아이템 칸 {uid} 이 이 캐릭터에 없습니다.");
            await c.ExecuteAsync("UPDATE character_item SET enhance = @value WHERE item_uid = @uid AND char_id = @cid", new { value, uid, cid }, tx);
            return new WorkResult(true, $"오프라인 — {Name(r.Value.ItemId)} 강화 {r.Value.Enhance}→{value}");
        });
    }

    // ------------------------------------------------------------------ MAIL_SEND

    /// <summary>
    /// 우편(쪽지) 보상: character_mail 에 보낸 사람 "관리자"(from_char_id 0)로 넣음 — 받는 사람이 접속 중이든 아니든 같음(쪽지는 DB 에만 있음).
    /// 받은 함이 가득(원작 50)이면 실패. 아이템은 받는 사람이 쪽지 창 [받기] 로 가방에 (기존 OnMailTake · item_log 41). 보관 기간 = 원작 글 3일 · 아이템 31일.
    /// </summary>
    void CmdMailSend(ServerCommandRow cmd, TaskCompletionSource<bool> done)
    {
        var cid = CharIdOf(cmd);
        var pl = Payload(cmd);
        var text = SocialRules.CleanText(Str(pl, "text"));
        if (text.Length == 0) throw Bad("우편 내용이 없습니다.");
        if (text.Length > SocialRules.MailTextMax) throw Bad($"우편 내용은 {SocialRules.MailTextMax}자까지입니다.");
        int? itemId = (int?)NumL(pl, "itemId");
        int count = (int)(NumL(pl, "count") ?? (itemId == null ? 0 : 1));
        ItemDef? def = null;
        if (itemId != null)
        {
            if (!_data.Items.TryGetValue(itemId.Value, out def)) throw Bad($"아이템 {itemId} 이 아이템 표에 없습니다.");
            if (count < 1 || count > Math.Max(1, def.Stack)) throw Bad($"{def.Name} 은(는) 우편 한 통에 1~{Math.Max(1, def.Stack)}개입니다.");
        }
        var now = DateTime.UtcNow;
        var expires = SocialRules.MailExpire(now, itemId != null);

        Finish(cmd, done, true, "", async (c, tx) =>
        {
            var alive = await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM `character` WHERE char_id = @cid AND deleted_at IS NULL", new { cid }, tx);
            if (alive == 0) return new WorkResult(false, "캐릭터를 찾을 수 없습니다.");
            await c.ExecuteAsync("DELETE FROM character_mail WHERE to_char_id = @cid AND expires_at < UTC_TIMESTAMP()", new { cid }, tx);
            var box = await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM character_mail WHERE to_char_id = @cid", new { cid }, tx);
            if (box >= SocialRules.MailBoxMax) return new WorkResult(false, $"받은 우편함이 가득 찼습니다 ({box}/{SocialRules.MailBoxMax}).");
            var mailId = await c.ExecuteScalarAsync<long>(
                "INSERT INTO character_mail (to_char_id, from_char_id, from_name, text, item_id, count, enhance, soul, created_at, expires_at) " +
                "VALUES (@cid, 0, @from, @text, @itemId, @count, 0, 0, @now, @expires); SELECT LAST_INSERT_ID();",
                new { cid, from = AdminMailFrom, text, itemId, count, now, expires }, tx);
            var unread = await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM character_mail WHERE to_char_id = @cid AND is_read = 0", new { cid }, tx);
            var what = def != null ? $"{def.Name} ×{count}" : "글만";
            return new WorkResult(true, $"우편 #{mailId} 보냄 ({what})", unread);
        },
        (ok, data) =>
        {
            if (ok && data is int unread && Online(cid) is { } target) target.Session.Send(new S2C_MailArrived { Unread = unread });   // s_00393 새 메시지 %d 개
        });
    }

    // ------------------------------------------------------------------ CHAR_MISSION

    /// <summary>
    /// 던전(미션) 으로 이동: mapId 가 없으면 미션 입장 맵(MissionEntryMap), 있으면 그 미션 안의 그 방(mission_maps.csv · 조립된 maps.csv 던전 맵 — 12-03 관리자 2단 선택).
    /// 밖에서 → 그 방에 혼자 들어가는 새 인스턴스 (시티맵 [시작] 과 같은 진행: 미션 결과 · 귀환 ok_map). 입장 조건(limit 퀘스트) · 던전 입구 거리는 보지 않음(관리자).
    /// 이미 같은 미션 진행 안이면 → 같은 진행의 그 방으로 (출구 이동과 같은 MoveInMission — 처치 기록 · 파티 유지). 다른 미션 안 · 끝난 진행 · 파티 중(밖에서) · 쓰러짐 · 오프라인이면 실패.
    /// </summary>
    void CmdMission(ServerCommandRow cmd, TaskCompletionSource<bool> done)
    {
        var cid = CharIdOf(cmd);
        var pl = Payload(cmd);
        var missionId = (int?)NumL(pl, "missionId") ?? throw Bad("payload 에 missionId 가 없습니다.");
        if (!_data.Missions.TryGetValue(missionId, out var m)) throw Bad($"미션 {missionId} 이 미션 표에 없습니다.");
        var askedMap = (int?)NumL(pl, "mapId");
        int target;
        if (askedMap is { } am)
        {
            if (m.MapOf(am) == null) throw Bad($"맵 {am} 은 미션 {m.Title} 의 맵이 아닙니다 (mission_maps.csv).");
            if (!_data.MissionMapAssembled(am)) throw Bad($"미션 {m.Title} 의 맵 {am} 은 아직 조립되지 않았습니다 (maps.csv 던전 맵 아님).");
            target = am;
        }
        else
        {
            target = MissionEntryMap(m);
            if (target == 0) throw Bad($"미션 {m.Title} 의 시작 맵이 아직 조립되지 않았습니다.");
        }
        if (!_data.Maps.TryGetValue(target, out var map)) throw Bad($"맵 {target} 이 맵 표에 없습니다.");

        string? Why(Player x)
        {
            if (x.Dead) return "쓰러져 있습니다.";
            if (x.Room.IsInstance)
            {
                var run = MissionOf(x.Room);
                if (run == null || run.Def.Id != m.Id) return "다른 던전(미션) 안에 있습니다 — 나간 뒤 다시 하세요.";
                if (run.Over) return "이미 끝난(클리어 · 실패) 미션 진행 안입니다 — 나간 뒤 다시 하세요.";
                if (x.Room.MapId == map.Id) return $"이미 그 방({map.Name})에 있습니다.";
                return null;   // 같은 미션 진행 안 = 그 방으로 (파티여도 같은 진행이라 괜찮음)
            }
            return x.Party != null && x.Party.Members.Count > 1 ? "파티 중입니다 — 파티를 나간 뒤 다시 하세요." : null;
        }

        if (!_players.TryGetValue(cid, out var p)) throw Bad("접속 중인 캐릭터만 던전으로 옮길 수 있습니다 (던전은 파티 인스턴스라 오프라인 위치로 저장 안 됨).");
        if (Why(p) is { } why0) throw Bad(why0);

        var delay = Math.Max(0, _opt.AdminMoveCountdownSeconds);
        if (delay > 0) p.Session.Send(new S2C_ServerNotice { Text = $"{delay}초 후 '{m.Title}'(으)로 이동합니다.", CountdownSeconds = delay });
        Schedule(TimeSpan.FromSeconds(delay), () =>
        {
            if (!_players.TryGetValue(cid, out var q) || q != p) { Finish(cmd, done, false, "그 사이 접속을 끊었습니다."); return; }
            if (Why(q) is { } why) { Finish(cmd, done, false, why); return; }
            if (MissionOf(q.Room) is { } same)
            {
                _log.LogInformation("관리자 미션 안 이동: {Name} → 미션 {Mission} {Title} 진행 {Run} 방 {Map}", q.Name, m.Id, m.Title, same.Id, map.Id);
                MoveInMission(q, same, map.Id);
                Finish(cmd, done, true, $"접속 중 — 미션 {m.Title} 진행 안에서 {map.Name} 으로 이동");
                return;
            }
            var room = new Room(map, ++_nextInstanceId);
            _instances[room.InstanceId] = room;
            SpawnMonsters(room, 1);
            _log.LogInformation("관리자 던전 이동: {Name} → 미션 {Mission} {Title} 맵 {Map} (인스턴스 {Id})", q.Name, m.Id, m.Title, map.Id, room.InstanceId);
            DungeonResult(q, DungeonResultCode.Ok, "던전에 입장합니다.", map.Id, room.InstanceId);
            MovePlayerTo(q, room, map.SpawnX, map.SpawnZ, (short)map.Dir);
            OnMissionInstanceCreated(room, new List<Player> { q });
            q.Party?.Send(q.Party.ToState());
            Finish(cmd, done, true, $"접속 중 — 미션 {m.Title} ({map.Name}) 입장");
        });
    }
}
