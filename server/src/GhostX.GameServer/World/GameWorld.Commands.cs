using System.Text.Json;
using System.Text.RegularExpressions;
using Dapper;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;
using MySqlConnector;

namespace GhostX.GameServer.World;

/// <summary>관리자 서버가 넣은 server_command 한 행 (설계 06 §2-2, §4-8)</summary>
public sealed record ServerCommandRow(long CmdId, string Type, long? AccountId, long? CharId, string? Payload);

/// <summary>
/// W14 server_command 처리 (설계 06 §4-8): 폴러가 5초마다 읽어 로직 큐로 → 다음 틱에 실행 → status 1/2 + result + processed_at.
/// 게임 서버는 누가 시켰는지 모르고 범용 명령만 실행한다. payload 형식은 admin-server(ServerCommands·CharacterController) 와 같음:
///   CHAR_MOVE {mapId, x?, z?} · CHAR_RENAME {name} · ITEM_GRANT {itemId, count} · ACCOUNT_KICK (account_id) · SETTINGS_RELOAD
///   TITLE_GRANT {titleId, equip?} · TITLE_REMOVE {titleId} · TITLE_EQUIP {titleId (0 = 해제)}
/// 두 번 실행 방지: 결과 기록은 `WHERE status = 0` 조건이라 이미 처리된 행이면 0행 → 트랜잭션 롤백.
/// DB 효과가 있는 명령(오프라인 이동·이름 변경·아이템 지급)은 효과와 결과 기록을 같은 트랜잭션에 넣어, 중간에 죽어도 반만 되지 않는다.
/// </summary>
public sealed partial class GameWorld
{
    static readonly Regex CharNameRx = new(@"^[가-힣A-Za-z0-9]{2,12}$", RegexOptions.Compiled);

    sealed class AlreadyProcessedException : Exception { }

    /// <summary>폴러가 부름 → 로직 스레드에서 실행, 결과 기록까지 끝나면 완료 (true = status 1)</summary>
    public Task<bool> ExecuteCommandAsync(ServerCommandRow cmd)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _inputs.Writer.TryWrite(new InvokeInput(() => RunCommand(cmd, tcs)));
        return tcs.Task;
    }

    void RunCommand(ServerCommandRow cmd, TaskCompletionSource<bool> done)
    {
        try
        {
            switch (cmd.Type)
            {
                case "CHAR_MOVE": CmdMove(cmd, done); break;
                case "CHAR_RENAME": CmdRename(cmd, done); break;
                case "ITEM_GRANT": CmdItemGrant(cmd, done); break;
                case "ACCOUNT_KICK": CmdKick(cmd, done); break;
                case "SETTINGS_RELOAD": CmdReload(cmd, done); break;
                // 관리자 화면 A7 (2026-11-30 — GameWorld.AdminCommands.cs)
                case "CHAR_EDIT": CmdCharEdit(cmd, done); break;
                case "ITEM_REMOVE": CmdItemRemove(cmd, done); break;
                case "ITEM_ENHANCE": CmdItemEnhance(cmd, done); break;
                case "MAIL_SEND": CmdMailSend(cmd, done); break;
                case "CHAR_MISSION": CmdMission(cmd, done); break;
                // 명예칭호 지급 · 회수 · 장착 (2026-11-30 — GameWorld.AdminTitles.cs)
                case "TITLE_GRANT": CmdTitleGrant(cmd, done); break;
                case "TITLE_REMOVE": CmdTitleRemove(cmd, done); break;
                case "TITLE_EQUIP": CmdTitleEquip(cmd, done); break;
                // 배포 안내 알림 · 10초 종료 (2026-12-03 — GameWorld.Resume.cs, 배포 스크립트 tools/dist/release.ps1)
                case "NOTICE_ALL": CmdNoticeAll(cmd, done); break;
                case "SHUTDOWN_NOTICE": CmdShutdownNotice(cmd, done); break;
                // 레벨 내리기 (2026-12-04 B안 경험치 곡선 — migration 036 이 넣음, GameWorld.LevelAdjust.cs)
                case "CHAR_LEVEL_ADJUST": CmdLevelAdjust(cmd, done); break;
                // 레벨 넘는 퀘스트 되돌리기 + 보상 아이템 회수 (2026-12-04 — migration 038 이 넣음, GameWorld.QuestLevelFix.cs)
                case "CHAR_QUEST_LEVEL_FIX": CmdQuestLevelFix(cmd, done); break;
                // 요괴병기 레벨을 캐릭터 레벨에 맞게 내리기 (2026-12-05 — migration 039 이 넣음, GameWorld.ArmLevelAdjust.cs)
                case "CHAR_ARM_LEVEL_ADJUST": CmdArmLevelAdjust(cmd, done); break;
                default: Finish(cmd, done, false, $"알 수 없는 명령 '{cmd.Type}'"); break;
            }
        }
        catch (CommandInputException ex) { Finish(cmd, done, false, ex.Message); }
        catch (Exception ex)
        {
            _log.LogError(ex, "명령 {Id} {Type} 처리 오류", cmd.CmdId, cmd.Type);
            Finish(cmd, done, false, "처리 오류: " + ex.Message);
        }
    }

    sealed class CommandInputException : Exception { public CommandInputException(string m) : base(m) { } }
    static CommandInputException Bad(string m) => new(m);

    /// <summary>DB 효과 결과</summary>
    sealed record WorkResult(bool Ok, string Result, object? Data = null);

    /// <summary>
    /// 결과 기록 (+ 같은 트랜잭션의 DB 효과). 커밋 뒤 로직 스레드에서 after(ok, data) 를 부르고 done 완료.
    /// 효과에서 DB 예외가 나면 롤백 후 실패(status 2)만 따로 기록 — 대기(0)로 남아 계속 다시 시도되지 않게.
    /// </summary>
    void Finish(ServerCommandRow cmd, TaskCompletionSource<bool> done, bool ok, string result,
                Func<MySqlConnection, MySqlTransaction, Task<WorkResult>>? work = null, Action<bool, object?>? after = null)
    {
        var dogam = NewArmDogamTx();   // 관리자 지급으로 얻은 요괴병기도 도감 자동 등록 (GameWorld.ArmDogam.cs, 이슈 #9)
        _save.Enqueue(new SaveWorker.DbJob(cmd.CharId ?? 0, "cmd " + cmd.Type, WithArmDogam<object?>(async (c, tx) =>
        {
            var r = work != null ? await work(c, tx) : new WorkResult(ok, result);
            var n = await c.ExecuteAsync(
                "UPDATE server_command SET status = @s, result = @r, processed_at = NOW() WHERE cmd_id = @id AND status = 0",
                new { s = r.Ok ? 1 : 2, r = Trunc(r.Result), id = cmd.CmdId }, tx);
            if (n == 0) throw new AlreadyProcessedException();
            return r;
        }, dogam),
        (committed, data) => _inputs.Writer.TryWrite(new InvokeInput(() =>
        {
            if (committed)
            {
                var r = (WorkResult)data!;
                _log.LogInformation("명령 {Id} {Type} → {Status}: {Result}", cmd.CmdId, cmd.Type, r.Ok ? "완료" : "실패", r.Result);
                try { after?.Invoke(r.Ok, r.Data); } catch (Exception ex) { _log.LogError(ex, "명령 {Id} 후처리 오류", cmd.CmdId); }
                try { AfterArmDogamRegistered(dogam); } catch (Exception ex) { _log.LogError(ex, "명령 {Id} 요괴병기 도감 자동 등록 후처리 오류", cmd.CmdId); }
                done.TrySetResult(r.Ok);
                return;
            }
            try { after?.Invoke(false, null); } catch (Exception ex) { _log.LogError(ex, "명령 {Id} 후처리 오류", cmd.CmdId); }
            // 롤백됨: 이미 처리된 행이었거나 DB 오류 — 아직 대기 상태면 실패로만 기록 (이미 처리된 행이면 0행이라 아무 일 없음)
            _save.Enqueue(new SaveWorker.DbJob(cmd.CharId ?? 0, "cmd fail " + cmd.Type, async (c, tx) =>
            {
                await c.ExecuteAsync(
                    "UPDATE server_command SET status = 2, result = @r, processed_at = NOW() WHERE cmd_id = @id AND status = 0",
                    new { r = "처리 실패 (DB 오류 또는 이미 처리됨)", id = cmd.CmdId }, tx);
                return null;
            }, (_, _) => done.TrySetResult(false)));
        }))));
    }

    static string Trunc(string s) => s.Length <= 250 ? s : s.Substring(0, 250);

    static JsonElement Payload(ServerCommandRow cmd)
    {
        if (string.IsNullOrWhiteSpace(cmd.Payload)) throw Bad("payload 가 없습니다.");
        try { return JsonDocument.Parse(cmd.Payload).RootElement.Clone(); }
        catch (JsonException) { throw Bad("payload JSON 형식이 잘못됐습니다."); }
    }

    static double? Num(JsonElement p, string name) =>
        p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    static long CharIdOf(ServerCommandRow cmd) => cmd.CharId ?? throw Bad("char_id 가 없습니다.");

    // ------------------------------------------------------------------ CHAR_MOVE

    /// <summary>
    /// 마을 · 필드로 (상시 룸 _rooms — 필드 C7 포함. 던전은 파티 인스턴스라 여기선 불가 → CHAR_MISSION). x·z 가 없으면 그 맵 입장 위치.
    /// 접속 중: ServerNotice 카운트다운(설계 예시 "10초 후 이동합니다") 뒤 순간이동, 쓰러져 있으면 HP 50% 로 일으켜 세움(임시).
    /// 오프라인: DB 의 맵·위치만 바꿈.
    /// </summary>
    void CmdMove(ServerCommandRow cmd, TaskCompletionSource<bool> done)
    {
        var cid = CharIdOf(cmd);
        var pl = Payload(cmd);
        var mapId = (int?)Num(pl, "mapId") ?? throw Bad("payload 에 mapId 가 없습니다.");
        if (!_rooms.TryGetValue(mapId, out var room)) throw Bad($"맵 {mapId} 는 마을 · 필드가 아닙니다 (마을 · 필드로만 이동 가능).");
        var x = Num(pl, "x"); var z = Num(pl, "z");
        float tx = room.Map.SpawnX, tz = room.Map.SpawnZ;
        if (x.HasValue && z.HasValue)
        {
            if (!Walkable(mapId, (float)x.Value, (float)z.Value)) throw Bad($"({x:F1}, {z:F1}) 은 걸을 수 없는 위치입니다.");
            tx = (float)x.Value; tz = (float)z.Value;
        }

        void Offline() => Finish(cmd, done, true, "", async (c, t) =>
        {
            var n = await c.ExecuteAsync(
                "UPDATE `character` SET map_id = @mapId, pos_x = @tx, pos_z = @tz, dir = 0 WHERE char_id = @cid AND deleted_at IS NULL",
                new { mapId, tx, tz, cid }, t);
            return n == 0 ? new WorkResult(false, "캐릭터를 찾을 수 없습니다.") : new WorkResult(true, $"오프라인 — {room.Map.Name} ({tx:F1}, {tz:F1}) 로 옮김");
        });

        if (!_players.TryGetValue(cid, out var p)) { Offline(); return; }

        var delay = Math.Max(0, _opt.AdminMoveCountdownSeconds);
        if (delay > 0)
            p.Session.Send(new S2C_ServerNotice { Text = $"{delay}초 후 '{room.Map.Name}'(으)로 이동합니다.", CountdownSeconds = delay });
        Schedule(TimeSpan.FromSeconds(delay), () =>
        {
            if (!_players.TryGetValue(cid, out var q) || q != p) { Offline(); return; }   // 그 사이 나갔으면 DB 만
            if (q.Dead)
            {
                q.Dead = false;
                q.Hp = Math.Max(1, (int)Math.Round(q.MaxHp * ReviveHpRatio));
            }
            MovePlayerTo(q, room, tx, tz, 0);   // 안에서 저장
            q.Party?.Send(q.Party.ToState());
            SendSelfStats(q);
            Finish(cmd, done, true, $"접속 중 — {room.Map.Name} ({tx:F1}, {tz:F1}) 로 이동");
        });
    }

    // ------------------------------------------------------------------ CHAR_RENAME

    /// <summary>이름 규칙은 API 와 같음(한글·영문·숫자 2~12자). 중복은 DB UNIQUE 로 최종 판정. 접속 중이면 룸·파티에 갱신</summary>
    void CmdRename(ServerCommandRow cmd, TaskCompletionSource<bool> done)
    {
        var cid = CharIdOf(cmd);
        var pl = Payload(cmd);
        var name = (pl.TryGetProperty("name", out var nv) && nv.ValueKind == JsonValueKind.String ? nv.GetString() : null)?.Trim()
                   ?? throw Bad("payload 에 name 이 없습니다.");
        if (!CharNameRx.IsMatch(name)) throw Bad("캐릭터 이름은 한글·영문·숫자 2~12자입니다.");

        Finish(cmd, done, true, "", async (c, t) =>
        {
            try
            {
                var n = await c.ExecuteAsync("UPDATE `character` SET name = @name WHERE char_id = @cid AND deleted_at IS NULL", new { name, cid }, t);
                return n == 0 ? new WorkResult(false, "캐릭터를 찾을 수 없습니다.") : new WorkResult(true, $"이름 변경 → {name}");
            }
            catch (MySqlException ex) when (ex.ErrorCode == MySqlErrorCode.DuplicateKeyEntry)
            {
                return new WorkResult(false, $"이미 쓰이는 이름입니다: {name}");
            }
        },
        (ok, _) =>
        {
            if (!ok || !_players.TryGetValue(cid, out var p)) return;
            p.Name = name;
            p.Session.CharName = name;
            p.Room.Broadcast(new S2C_EntityRenamed { EntityId = p.CharId, Name = name });
            p.Party?.Send(p.Party.ToState());
        });
    }

    // ------------------------------------------------------------------ ITEM_GRANT

    /// <summary>
    /// 가방 빈 칸(겹침 먼저)에 넣고 item_log reason 4 (관리자 지급, ref = cmd_id). 다 못 넣으면 실패(일부만 넣지 않음).
    /// 접속 중: 메모리 가방으로 계획 → 같은 트랜잭션 → InventoryDelta. 오프라인: DB 가방을 잠그고 계획.
    /// </summary>
    void CmdItemGrant(ServerCommandRow cmd, TaskCompletionSource<bool> done)
    {
        var cid = CharIdOf(cmd);
        var pl = Payload(cmd);
        var itemId = (int?)Num(pl, "itemId") ?? throw Bad("payload 에 itemId 가 없습니다.");
        var count = (int?)Num(pl, "count") ?? 1;
        if (!_data.Items.TryGetValue(itemId, out var def)) throw Bad($"아이템 {itemId} 이 items.csv 에 없습니다.");
        if (count < 1 || count > Math.Max(1, def.Stack) * BagPlanner.BagSlots) throw Bad($"개수가 올바르지 않습니다 ({count}).");
        var cmdId = cmd.CmdId;

        if (_players.TryGetValue(cid, out var p))
        {
            if (p.InvBusy) { Schedule(TimeSpan.FromMilliseconds(200), () => RunCommand(cmd, done)); return; }   // 진행 중인 인벤 작업 뒤에
            var plan = BagPlanner.PlanAdd(BagSlots(p), def, count);
            if (plan == null) { Finish(cmd, done, false, "가방에 넣을 공간이 없습니다 (접속 중)."); return; }
            p.InvBusy = true;
            Finish(cmd, done, true, "", async (c, t) =>
            {
                var changed = await ApplyBagOps(c, t, cid, plan, 4, cmdId);
                return new WorkResult(true, $"접속 중 — {def.Name} ×{count} 지급", changed);
            },
            (ok, data) =>
            {
                p.InvBusy = false;
                if (!ok || data is not List<ItemSlotInfo> changed || !_players.TryGetValue(cid, out var q) || q != p) return;
                foreach (var it in changed) p.Items[it.ItemUid] = InvItem.From(it);
                p.Session.Send(new S2C_InventoryDelta { Reason = InventoryReason.Admin, Changed = changed });
                p.Session.Send(new S2C_ServerNotice { Text = $"관리자가 {def.Name} {count}개를 지급했습니다." });
            });
            return;
        }

        Finish(cmd, done, true, "", async (c, t) =>
        {
            var alive = await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM `character` WHERE char_id = @cid AND deleted_at IS NULL FOR UPDATE", new { cid }, t);
            if (alive == 0) return new WorkResult(false, "캐릭터를 찾을 수 없습니다.");
            var bag = (await c.QueryAsync<BagPlanner.Slot>(
                "SELECT item_uid AS ItemUid, item_id AS ItemId, slot AS SlotIndex, count AS Count FROM character_item WHERE char_id = @cid AND container = 0 FOR UPDATE",
                new { cid }, t)).ToList();
            var plan = BagPlanner.PlanAdd(bag, def, count);
            if (plan == null) return new WorkResult(false, "가방에 넣을 공간이 없습니다 (오프라인).");
            await ApplyBagOps(c, t, cid, plan, 4, cmdId);
            return new WorkResult(true, $"오프라인 — {def.Name} ×{count} 지급");
        });
    }

    /// <summary>가방 계획 반영 + item_log (줍기·관리자 지급 공용)</summary>
    static async Task<List<ItemSlotInfo>> ApplyBagOps(MySqlConnection c, MySqlTransaction tx, long charId, List<BagPlanner.Op> plan, int reason, long? reference)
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
            await InsertLog(c, tx, charId, uid, op.ItemId, op.Added, reason, reference);
            changed.Add(new ItemSlotInfo { ItemUid = uid, ItemId = op.ItemId, Container = 0, Slot = (short)op.SlotIndex, Count = op.NewCount });
        }
        return changed;
    }

    // ------------------------------------------------------------------ ACCOUNT_KICK

    /// <summary>그 계정으로 접속 중인 세션을 Kick(Admin). 접속 중이 아니어도 성공 (비활성화는 관리자 서버가 status 로 처리)</summary>
    void CmdKick(ServerCommandRow cmd, TaskCompletionSource<bool> done)
    {
        var acc = cmd.AccountId ?? throw Bad("account_id 가 없습니다.");
        var targets = _players.Values.Where(p => p.Session.AccountId == acc).ToList();
        foreach (var p in targets) p.Session.Kick(KickReason.Admin, "관리자에 의해 연결이 종료됐습니다.");
        Finish(cmd, done, true, targets.Count > 0 ? $"접속 중인 세션 {targets.Count}개 종료" : "접속 중이 아님");
    }

    // ------------------------------------------------------------------ SETTINGS_RELOAD / live_override

    sealed record OverrideRow(string SettingKey, double Value);

    /// <summary>live_override 전부 다시 읽어 운영값에 (CSV 기본값 → 몬스터별 → 전체 배율 순서는 계산하는 쪽이 지킴)</summary>
    void CmdReload(ServerCommandRow cmd, TaskCompletionSource<bool> done)
    {
        Finish(cmd, done, true, "", async (c, t) =>
        {
            var rows = (await c.QueryAsync<OverrideRow>("SELECT setting_key AS SettingKey, value AS Value FROM live_override", transaction: t)).ToList();
            var probe = new RuntimeSettings();
            var unknown = rows.Where(r => !probe.Apply(r.SettingKey, r.Value)).Select(r => r.SettingKey).ToList();
            var msg = $"운영값 {rows.Count - unknown.Count}개 적용" + (unknown.Count > 0 ? $" (모르는 키 무시: {string.Join(", ", unknown)})" : "");
            return new WorkResult(true, msg, rows);
        },
        (ok, data) =>
        {
            if (!ok || data is not List<OverrideRow> rows) return;
            ApplyOverrides(rows);
        });
    }

    void ApplyOverrides(IEnumerable<OverrideRow> rows)
    {
        Settings.Reset();
        int n = 0;
        foreach (var r in rows)
        {
            if (Settings.Apply(r.SettingKey, r.Value)) n++;
            else _log.LogWarning("모르는 운영값 키 무시: {Key}", r.SettingKey);
        }
        n -= CheckDropItemWeights();   // #29 drops.csv 에 없는 몬스터 · 그룹 · 아이템 weight 는 Error 로그 후 뺌
        _log.LogInformation("운영값 적용 {Count}개 · 드롭×{Drop} 퀘스트 드롭×{QuestDrop} 경험치×{Exp} 돈(원)×{Gold} 리스폰×{Respawn} BP×{Bp} (몬스터별 BP {BpN}개 · 드롭 그룹 확률 {GroupN}개 · 드롭 아이템 weight {WeightN}개 중 드롭 안 함 {OffN}개)",
            n, Settings.DropMult, Settings.QuestDropMult, Settings.ExpMult, Settings.GoldMult, Settings.RespawnMult, Settings.BpMult, Settings.BpMin.Count + Settings.BpMax.Count,
            Settings.DropGroupChance.Count, Settings.DropItemWeight.Count, Settings.DropItemWeight.Values.Count(w => w == 0));
        OnDamageTuningOverridesApplied();   // #12 · #14 데미지 배율 basic.dmg_pct · skill.dmg_pct · skill.falloff_min_pct (GameWorld.DamageBalance.cs)
        OnCharStatsOverridesApplied();   // 캐릭터 스탯 계수 stat.* → 접속 중 캐릭터 능력치 다시 (GameWorld.Equip.cs)
    }

    /// <summary>
    /// #29 운영값 drop.{몬스터}.g{그룹}.w{아이템} 이 drops.csv 의 실제 줄을 가리키는지 검사 — 아니면 Error 로그 + 뺌 (굴림에 아무 영향 없는 키라 몰래 무시하지 않고 알림).
    /// 뺀 개수를 돌려줌
    /// </summary>
    int CheckDropItemWeights()
    {
        var bad = new List<(int Monster, int Group, int Item)>();
        foreach (var k in Settings.DropItemWeight.Keys)
        {
            var ok = _data.Monsters.TryGetValue(k.Monster, out var def)
                && def.Drops.Any(g => g.Group == k.Group && g.Entries.Any(e => e.ItemId == k.Item));
            if (!ok) bad.Add(k);
        }
        foreach (var k in bad)
        {
            Settings.DropItemWeight.Remove(k);
            _log.LogError("드롭 아이템 weight 운영값 drop.{Monster}.g{Group}.w{Item} — drops.csv 에 그 몬스터 · 그룹 · 아이템 줄이 없어 무시함 (관리자 화면에서 지울 것)", k.Monster, k.Group, k.Item);
        }
        return bad.Count;
    }

    /// <summary>서버 시작 시 live_override 읽기 (로직 스레드 시작 전이라 바로 적용)</summary>
    async Task LoadOverridesAtStartAsync()
    {
        try
        {
            await using var c = await _db.OpenAsync();
            var rows = (await c.QueryAsync<OverrideRow>("SELECT setting_key AS SettingKey, value AS Value FROM live_override")).ToList();
            ApplyOverrides(rows);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "시작 시 운영값을 읽지 못함 — CSV 기본값으로 진행");
        }
    }
}
