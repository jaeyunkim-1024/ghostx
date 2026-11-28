using Dapper;
using GhostX.GameServer.World;
using GhostX.Shared;
using GhostX.Shared.Net;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;

namespace GhostX.GameServer.Tests;

/// <summary>W11 저장 정책·재접속 + W14 server_command·live_override (실제 서버·소켓·MySQL)</summary>
[Collection("game")]
public class SaveAndCommandTests
{
    readonly GameServerFixture _f;
    public SaveAndCommandTests(GameServerFixture f) => _f = f;

    GameWorld World => _f.Host.Services.GetRequiredService<GameWorld>();

    static async Task<T> Db<T>(string sql, object? args = null)
    {
        await using var c = new MySqlConnection(GameServerFixture.TestDb);
        return (await c.ExecuteScalarAsync<T>(sql, args))!;
    }

    static async Task Exec(string sql, object? args = null)
    {
        await using var c = new MySqlConnection(GameServerFixture.TestDb);
        await c.ExecuteAsync(sql, args);
    }

    static async Task WaitDbAsync<T>(string sql, object args, Func<T, bool> ok, int ms = 5000)
    {
        var end = DateTime.UtcNow.AddMilliseconds(ms);
        T last = default!;
        while (DateTime.UtcNow < end)
        {
            last = await Db<T>(sql, args);
            if (ok(last)) return;
            await Task.Delay(100);
        }
        Assert.Fail($"DB 값이 시간 안에 바뀌지 않음 (마지막 값 {last}): {sql}");
    }

    async Task<(long AccountId, long CharId, TestClient Client, S2C_AuthResult Auth)> LoginAsync(long acc, long ch)
    {
        var c = await _f.ConnectAsync();
        await c.SendAsync(new C2S_Hello { ProtocolVersion = GxVersion.Protocol, DataVersion = _f.DataVersion });
        await c.ReceiveAsync<S2C_HelloAck>();
        await c.SendAsync(new C2S_Auth { Ticket = _f.Tokens.IssueTicket(acc, ch) });
        var auth = await c.ReceiveUntilAsync<S2C_AuthResult>();
        var enter = await c.ReceiveUntilAsync<S2C_EnterMap>();
        await c.SendAsync(new C2S_MapReady { MapId = enter.MapId });
        return (acc, ch, c, auth);
    }

    // ------------------------------------------------------------------ W11 저장

    [DbFact]
    public async Task Level_up_and_big_gold_save_immediately_small_gold_waits_for_period()
    {
        var j = await _f.JoinAsync();
        await using var c = j.Client;

        // 레벨업(Lv1 → 2, exp.csv 필요량) 은 즉시 — 주기(2초)보다 훨씬 빨리 DB 에
        long need1 = _f.Host.Services.GetRequiredService<GhostX.Shared.Data.GameData>().ExpToNext(1);
        await World.InvokeAsync(() => { World.DebugAddExp(j.CharId, need1 + 10); return 0; });
        await WaitDbAsync<int>("SELECT level FROM `character` WHERE char_id = @id", new { id = j.CharId }, v => v == 2, ms: 800);

        // 작은 골드(5) 는 즉시 저장 안 함 → 주기 저장으로
        await World.InvokeAsync(() => { World.DebugGiveGold(j.CharId, 5); return 0; });
        await Task.Delay(300);
        Assert.Equal(0L, await Db<long>("SELECT gold FROM `character` WHERE char_id = @id", new { id = j.CharId }));
        await WaitDbAsync<long>("SELECT gold FROM `character` WHERE char_id = @id", new { id = j.CharId }, v => v == 5, ms: 4000);

        // 큰 골드(150 ≥ 100) 는 즉시
        await World.InvokeAsync(() => { World.DebugGiveGold(j.CharId, 150); return 0; });
        await WaitDbAsync<long>("SELECT gold FROM `character` WHERE char_id = @id", new { id = j.CharId }, v => v == 155, ms: 800);
    }

    [DbFact]
    public async Task Play_time_is_not_double_counted_by_periodic_saves()
    {
        var started = DateTime.UtcNow;
        var j = await _f.JoinAsync();
        // 주기 저장(2초)이 여러 번 일어나게 값을 계속 바꿈
        for (int i = 0; i < 5; i++)
        {
            await World.InvokeAsync(() => { World.DebugGiveGold(j.CharId, 1); return 0; });
            await Task.Delay(1000);
        }
        await j.Client.DisposeAsync();
        var elapsed = (DateTime.UtcNow - started).TotalSeconds;
        await WaitDbAsync<long?>("SELECT online_char_id FROM account a JOIN `character` c ON c.account_id = a.account_id WHERE c.char_id = @id",
            new { id = j.CharId }, v => v == null);
        await Task.Delay(300);
        var played = await Db<int>("SELECT play_seconds FROM `character` WHERE char_id = @id", new { id = j.CharId });
        Assert.InRange(played, (int)elapsed - 2, (int)Math.Ceiling(elapsed) + 1);   // 예전 방식이면 접속 시간 × 저장 횟수
    }

    [DbFact]
    public async Task Reconnect_keeps_level_exp_gold_position_and_items()
    {
        var (acc, ch) = await _f.SeedAsync();
        var s1 = await LoginAsync(acc, ch);
        await World.InvokeAsync(() => { World.DebugAddExp(ch, 30); World.DebugGiveGold(ch, 7); return 0; });   // 둘 다 즉시 저장 대상 아님
        await Task.Delay(600);   // 이동 검증 경과 시간 확보
        await s1.Client.SendAsync(new C2S_Move { Seq = 1, X = GameServerFixture.PortalX + 1.5f, Z = GameServerFixture.PortalZ, State = MoveState.Idle });
        await Task.Delay(300);
        await s1.Client.DisposeAsync();
        await WaitDbAsync<long?>("SELECT online_char_id FROM account WHERE account_id = @acc", new { acc }, v => v == null);

        var s2 = await LoginAsync(acc, ch);
        await using var _ = s2.Client;
        Assert.Equal(30, s2.Auth.Character.Exp);
        Assert.Equal(7, s2.Auth.Character.Gold);
        Assert.Equal(GameServerFixture.PortalX + 1.5f, s2.Auth.Character.PosX, 2);
        Assert.Contains(s2.Auth.Items, i => i.ItemId == 2001 && i.Count == 10);
    }

    [DbFact]
    public async Task Duplicate_login_carries_memory_state_and_old_session_does_not_overwrite()
    {
        var (acc, ch) = await _f.SeedAsync();
        var a = await LoginAsync(acc, ch);
        await World.InvokeAsync(() => { World.DebugAddExp(ch, 30); World.DebugGiveGold(ch, 7); return 0; });

        var b = await LoginAsync(acc, ch);   // DB 에는 아직 exp 0·gold 0 (주기 저장 전일 수 있음)
        await using var _ = b.Client;
        Assert.Equal(KickReason.DuplicateLogin, (await a.Client.ExpectKickAsync()).Reason);

        var st = await World.InvokeAsync(() => World.DebugState(ch));
        Assert.Equal(30, st.Exp);
        Assert.Equal(7, st.Gold);

        await World.InvokeAsync(() => { World.DebugGiveGold(ch, 3); return 0; });
        await b.Client.DisposeAsync();
        await WaitDbAsync<long>("SELECT gold FROM `character` WHERE char_id = @ch", new { ch }, v => v == 10);
        Assert.Equal(30, await Db<long>("SELECT exp FROM `character` WHERE char_id = @ch", new { ch }));
    }

    // ------------------------------------------------------------------ W14 명령

    static async Task<long> InsertCommand(string type, long? acc, long? ch, string? payload)
    {
        await using var c = new MySqlConnection(GameServerFixture.TestDb);
        return await c.ExecuteScalarAsync<long>(
            "INSERT INTO server_command (type, account_id, char_id, payload) VALUES (@type, @acc, @ch, @payload); SELECT LAST_INSERT_ID();",
            new { type, acc, ch, payload });
    }

    static async Task<(int Status, string Result)> WaitCommand(long id, int ms = 8000)
    {
        var end = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < end)
        {
            await using var c = new MySqlConnection(GameServerFixture.TestDb);
            var r = await c.QuerySingleAsync<(int Status, string? Result, DateTime? ProcessedAt)>(
                "SELECT status, result, processed_at FROM server_command WHERE cmd_id = @id", new { id });
            if (r.Status != 0)
            {
                Assert.NotNull(r.ProcessedAt);
                return (r.Status, r.Result ?? "");
            }
            await Task.Delay(100);
        }
        Assert.Fail($"명령 {id} 이 처리되지 않음");
        return default;
    }

    [DbFact]
    public async Task Item_grant_online_and_offline_with_admin_log()
    {
        // 접속 중: 마력 물약 5 → InventoryDelta(Admin) + item_log reason 4 (ref = cmd_id)
        var j = await _f.JoinAsync();
        await using var c = j.Client;
        var id = await InsertCommand("ITEM_GRANT", null, j.CharId, """{"itemId":2002,"count":5}""");
        var delta = await c.ReceiveUntilAsync<S2C_InventoryDelta>(d => d.Reason == InventoryReason.Admin, timeoutMs: 6000);
        Assert.Contains(delta.Changed, i => i.ItemId == 2002 && i.Count == 5);
        await c.ReceiveUntilAsync<S2C_ServerNotice>(n => n.Text.Contains("지급"));
        var (st, res) = await WaitCommand(id);
        Assert.Equal(1, st);
        Assert.Contains("접속 중", res);
        Assert.Equal(1, await Db<int>("SELECT COUNT(*) FROM item_log WHERE char_id = @ch AND reason = 4 AND ref = @id AND item_id = 2002 AND delta = 5", new { ch = j.CharId, id }));

        // 오프라인: 체력 물약 5 → 기존 칸(10)에 겹쳐 15
        var (_, off) = await _f.SeedAsync();
        var id2 = await InsertCommand("ITEM_GRANT", null, off, """{"itemId":2001,"count":5}""");
        Assert.Equal(1, (await WaitCommand(id2)).Status);
        Assert.Equal(15, await Db<int>("SELECT count FROM character_item WHERE char_id = @off AND item_id = 2001", new { off }));

        // 없는 아이템·모양이 틀린 payload·payload 없음·알 수 없는 명령 → 실패 기록
        // (깨진 JSON 은 MySQL JSON 열이 INSERT 때 거부하므로 서버까지 오지 않음)
        Assert.Equal(2, (await WaitCommand(await InsertCommand("ITEM_GRANT", null, off, """{"itemId":999999,"count":1}"""))).Status);
        Assert.Equal(2, (await WaitCommand(await InsertCommand("ITEM_GRANT", null, off, """{"itemId":"abc"}"""))).Status);
        Assert.Equal(2, (await WaitCommand(await InsertCommand("ITEM_GRANT", null, off, null))).Status);
        var (us, ur) = await WaitCommand(await InsertCommand("MAKE_COFFEE", null, null, null));
        Assert.Equal(2, us);
        Assert.Contains("알 수 없는 명령", ur);
    }

    [DbFact]
    public async Task Same_command_never_applies_twice()
    {
        var (_, off) = await _f.SeedAsync();
        // 폴러가 집기 전에 직접 두 번 동시에 실행 (+ 폴러도 집을 수 있음) → 지급은 한 번만
        var id = await InsertCommand("ITEM_GRANT", null, off, """{"itemId":2001,"count":3}""");
        var row = new ServerCommandRow(id, "ITEM_GRANT", null, off, """{"itemId":2001,"count":3}""");
        var r = await Task.WhenAll(World.ExecuteCommandAsync(row), World.ExecuteCommandAsync(row));
        await WaitCommand(id);
        await Task.Delay(500);
        Assert.True(r.Count(x => x) <= 1);
        Assert.Equal(13, await Db<int>("SELECT count FROM character_item WHERE char_id = @off AND item_id = 2001", new { off }));
        Assert.Equal(1, await Db<int>("SELECT COUNT(*) FROM item_log WHERE ref = @id AND reason = 4", new { id }));
        Assert.Equal(1, await Db<int>("SELECT status FROM server_command WHERE cmd_id = @id", new { id }));
    }

    [DbFact]
    public async Task Rename_online_broadcasts_and_offline_updates_db_and_duplicates_fail()
    {
        var watcher = await _f.JoinAsync();
        await using var w = watcher.Client;
        var target = await _f.JoinAsync();
        await using var t = target.Client;
        await w.ReceiveUntilAsync<S2C_EntitySpawn>(s => s.Entity.EntityId == target.CharId);

        var newName = "새이름" + (target.CharId % 100000);
        var id = await InsertCommand("CHAR_RENAME", null, target.CharId, $$"""{"name":"{{newName}}"}""");
        var ren = await w.ReceiveUntilAsync<S2C_EntityRenamed>(e => e.EntityId == target.CharId, timeoutMs: 6000);
        Assert.Equal(newName, ren.Name);
        Assert.Equal(1, (await WaitCommand(id)).Status);
        Assert.Equal(newName, await Db<string>("SELECT name FROM `character` WHERE char_id = @ch", new { ch = target.CharId }));
        Assert.Equal(newName, (await World.InvokeAsync(() => World.DebugState(target.CharId))).Name);

        // 이미 쓰이는 이름 → 실패, 규칙 위반 → 실패
        var (dupStatus, dupResult) = await WaitCommand(await InsertCommand("CHAR_RENAME", null, watcher.CharId, $$"""{"name":"{{newName}}"}"""));
        Assert.Equal(2, dupStatus);
        Assert.Contains("이미", dupResult);
        Assert.Equal(2, (await WaitCommand(await InsertCommand("CHAR_RENAME", null, watcher.CharId, """{"name":"띄어 쓰기"}"""))).Status);

        // 오프라인
        var (_, off) = await _f.SeedAsync();
        var offName = "오프" + (off % 100000);
        Assert.Equal(1, (await WaitCommand(await InsertCommand("CHAR_RENAME", null, off, $$"""{"name":"{{offName}}"}"""))).Status);
        Assert.Equal(offName, await Db<string>("SELECT name FROM `character` WHERE char_id = @off", new { off }));
    }

    [DbFact]
    public async Task Move_online_with_countdown_and_offline_and_rejects_bad_targets()
    {
        var j = await _f.JoinAsync();   // 포털 위치에서 시작
        await using var c = j.Client;
        var id = await InsertCommand("CHAR_MOVE", null, j.CharId, $$"""{"mapId":120,"x":{{GameServerFixture.SpawnX}},"z":{{GameServerFixture.SpawnZ}}}""");
        var notice = await c.ReceiveUntilAsync<S2C_ServerNotice>(n => n.CountdownSeconds > 0, timeoutMs: 6000);
        Assert.Equal(1, notice.CountdownSeconds);
        var enter = await c.ReceiveUntilAsync<S2C_EnterMap>(timeoutMs: 4000);
        Assert.Equal(GameServerFixture.SpawnX, enter.Self.X, 2);
        Assert.Equal(1, (await WaitCommand(id)).Status);
        await WaitDbAsync<float>("SELECT pos_z FROM `character` WHERE char_id = @ch", new { ch = j.CharId }, v => Math.Abs(v - GameServerFixture.SpawnZ) < 0.01f);

        // 오프라인 (좌표 없으면 입장 위치)
        var (_, off) = await _f.SeedAsync();
        Assert.Equal(1, (await WaitCommand(await InsertCommand("CHAR_MOVE", null, off, """{"mapId":120}"""))).Status);
        Assert.Equal(GameServerFixture.SpawnX, await Db<float>("SELECT pos_x FROM `character` WHERE char_id = @off", new { off }), 2);

        // 던전 맵·걸을 수 없는 곳 → 실패
        Assert.Equal(2, (await WaitCommand(await InsertCommand("CHAR_MOVE", null, off, """{"mapId":10010004}"""))).Status);
        Assert.Equal(2, (await WaitCommand(await InsertCommand("CHAR_MOVE", null, off, """{"mapId":120,"x":0,"z":0}"""))).Status);
    }

    [DbFact]
    public async Task Account_kick_online_and_offline()
    {
        var (acc, ch) = await _f.SeedAsync();
        var s = await LoginAsync(acc, ch);
        var id = await InsertCommand("ACCOUNT_KICK", acc, ch, null);
        Assert.Equal(KickReason.Admin, (await s.Client.ExpectKickAsync(6000)).Reason);
        Assert.Contains("1개", (await WaitCommand(id)).Result);

        var (acc2, _) = await _f.SeedAsync();
        var (st, res) = await WaitCommand(await InsertCommand("ACCOUNT_KICK", acc2, null, null));
        Assert.Equal(1, st);
        Assert.Contains("접속 중이 아님", res);
    }

    [DbFact]
    public async Task Settings_reload_applies_live_override_in_design_order()
    {
        try
        {
            await Exec("DELETE FROM live_override");
            await Exec("INSERT INTO live_override (setting_key, value) VALUES ('drop.mult', 0), ('respawn.mult', 0.5), ('respawn.1003', 10), ('gold.mult', 2), ('nope.key', 1)");
            var (st, res) = await WaitCommand(await InsertCommand("SETTINGS_RELOAD", null, null, null));
            Assert.Equal(1, st);
            Assert.Contains("4개", res);
            Assert.Contains("nope.key", res);
            var s = await World.InvokeAsync(() => (World.Settings.DropMult, World.Settings.GoldMult, World.Settings.RespawnFor(1003, 60), World.Settings.RespawnFor(1001, 20)));
            Assert.Equal(0f, s.DropMult);
            Assert.Equal(2f, s.GoldMult);
            Assert.Equal(5f, s.Item3);    // 몬스터별 10초 → 전체 배율 0.5
            Assert.Equal(10f, s.Item4);   // CSV 20초 → 0.5

            // drop.mult 0 → 보스를 잡아도 아이템 0 (골드는 따로)
            var j = await _f.JoinAsync();
            await using var c = j.Client;
            await c.SendAsync(new C2S_DungeonEnterReq { MapId = 10010004 });
            await c.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 10010004);
            await c.SendAsync(new C2S_MapReady { MapId = 10010004 });
            var target = await World.InvokeAsync(() => { World.DebugClearMonsters(j.CharId); return World.DebugSpawn(j.CharId, 1004, 0, 1.0f, 1); });
            await c.SendAsync(new C2S_SetArmed { Armed = true });
            await c.SendAsync(new C2S_UseSkill { Seq = 1, SkillId = 3001, TargetId = target });
            await c.ReceiveUntilAsync<S2C_EntityDie>(d => d.EntityId == target);
            await c.ExpectNoneAsync<S2C_DropSpawn>(_ => true, 600);   // drop.mult 0 → 바닥 상자 없음
        }
        finally
        {
            await Exec("DELETE FROM live_override");
            await WaitCommand(await InsertCommand("SETTINGS_RELOAD", null, null, null));
        }
        Assert.Equal(1f, await World.InvokeAsync(() => World.Settings.DropMult));
    }
}
