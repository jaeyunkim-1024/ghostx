using Dapper;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using MySqlConnector;

namespace GhostX.GameServer.Tests;

/// <summary>
/// 캐릭터 패시브 트리 (01.Rebuild/03.원작_동작_분석/29-캐릭터_패시브_트리.md).
/// 저장 = character_skill 에 지금 레벨의 원작 효과 번호 한 줄. 포인트 = 캐릭터 레벨 ÷ 2 (추정)
/// </summary>
[Collection("game")]
public class PassiveTreeTests
{
    readonly GameServerFixture _f;
    public PassiveTreeTests(GameServerFixture f) => _f = f;

    static Func<long, Task> Sql(string sql) => async ch =>
    {
        await using var c = new MySqlConnection(GameServerFixture.TestDb);
        await c.ExecuteAsync(sql, new { ch });
    };

    /// <summary>DB 의 패시브 줄 (효과 번호 800000000~) — 기대값이 될 때까지 최대 5초</summary>
    static async Task<string> DbPassivesAsync(long ch, string until)
    {
        var end = DateTime.UtcNow.AddSeconds(5);
        string v = "";
        while (DateTime.UtcNow < end)
        {
            await using var c = new MySqlConnection(GameServerFixture.TestDb);
            var rows = await c.QueryAsync<(int Skill, int Level)>("SELECT skill_id, level FROM character_skill WHERE char_id = @ch AND skill_id >= 800000000 ORDER BY skill_id", new { ch });
            v = string.Join(" ", rows.Select(r => $"{r.Skill}:{r.Level}"));
            if (v == until) break;
            await Task.Delay(100);
        }
        return v;
    }

    [DbFact]
    public async Task Learn_saves_current_level_id_and_rejects_with_original_codes()
    {
        var j = await _f.JoinAsync(beforeJoin: Sql("UPDATE `character` SET level = 12 WHERE char_id = @ch"));
        await using var c = j.Client;
        var load = await c.ReceiveUntilAsync<S2C_PassiveInfo>();
        Assert.Equal(((byte)PassiveInfoReason.Load, (short)6, (short)0, 0), (load.Reason, load.Remaining, load.Used, load.MapIds.Length));

        // 근육단련 Lv1 → Lv2 : DB 는 지금 레벨 번호 한 줄
        await c.SendAsync(new C2S_PassiveLearn { MapId = 800020001 });
        var i1 = await c.ReceiveUntilAsync<S2C_PassiveInfo>(x => x.Reason == (byte)PassiveInfoReason.Learn);
        Assert.Equal(((short)5, (short)1), (i1.Remaining, i1.Used));
        Assert.Equal(new[] { 800020001 }, i1.MapIds);
        await c.SendAsync(new C2S_PassiveLearn { MapId = 800020002 });
        var i2 = await c.ReceiveUntilAsync<S2C_PassiveInfo>(x => x.Reason == (byte)PassiveInfoReason.Learn);
        Assert.Equal(((short)4, (short)2), (i2.Remaining, i2.Used));
        Assert.Equal(new[] { 800020002 }, i2.MapIds);
        Assert.Equal("800020002:2", await DbPassivesAsync(j.CharId, "800020002:2"));

        // −2 이미 · 다음 레벨 아님 · −6 세검 수련 (쓴 포인트 2 < 5) · −4 소드마스터 (Lv40)
        await c.SendAsync(new C2S_PassiveLearn { MapId = 800020002 });
        Assert.Equal((sbyte)PassiveResult.AlreadyHave, (await c.ReceiveUntilAsync<S2C_PassiveResult>()).Result);
        await c.SendAsync(new C2S_PassiveLearn { MapId = 800020004 });
        Assert.Equal((sbyte)PassiveResult.BadSkill, (await c.ReceiveUntilAsync<S2C_PassiveResult>()).Result);
        await c.SendAsync(new C2S_PassiveLearn { MapId = 801030001 });
        Assert.Equal((sbyte)PassiveResult.NeedUsedPoints, (await c.ReceiveUntilAsync<S2C_PassiveResult>()).Result);
        await c.SendAsync(new C2S_PassiveLearn { MapId = 801170001 });
        Assert.Equal((sbyte)PassiveResult.LowLevel, (await c.ReceiveUntilAsync<S2C_PassiveResult>()).Result);
    }

    [DbFact]
    public async Task Saved_passives_load_and_only_one_ultimate()
    {
        // Lv60 = 30 포인트, 차크라 5 · 근육 5 · 세검 수련 5 · 이도 수련 5 · 소드마스터 1 = 21 → 남은 9
        var j = await _f.JoinAsync(beforeJoin: Sql("UPDATE `character` SET level = 60 WHERE char_id = @ch; " +
            "INSERT INTO character_skill (char_id, skill_id, level) VALUES (@ch, 800010005, 5), (@ch, 800020005, 5), (@ch, 801030005, 5), (@ch, 802030005, 5), (@ch, 801170001, 1)"));
        await using var c = j.Client;
        var load = await c.ReceiveUntilAsync<S2C_PassiveInfo>();
        Assert.Equal(((short)9, (short)21), (load.Remaining, load.Used));
        Assert.Equal(new[] { 800010005, 800020005, 801030005, 801170001, 802030005 }, load.MapIds);
        // −7 궁극 스킬은 하나만 (무한이도류) · −1 MAX
        await c.SendAsync(new C2S_PassiveLearn { MapId = 802170001 });
        Assert.Equal((sbyte)PassiveResult.OneUltimate, (await c.ReceiveUntilAsync<S2C_PassiveResult>()).Result);
        await c.SendAsync(new C2S_PassiveLearn { MapId = 800020005 });
        Assert.Equal((sbyte)PassiveResult.MaxLevel, (await c.ReceiveUntilAsync<S2C_PassiveResult>()).Result);
        // 2차(중국판 추가) 세검계 무장은 아직 안 엶
        await c.SendAsync(new C2S_PassiveLearn { MapId = 801031001 });
        Assert.Equal((sbyte)PassiveResult.NotOpen, (await c.ReceiveUntilAsync<S2C_PassiveResult>()).Result);
    }

    [DbFact]
    public async Task Info_window_reset_uses_count_and_returns_points()
    {
        // 정보 창 [스킬트리초기화] (사용자 요청 2026-11-29): Lv12 = 받은 1 + ⌊12 ÷ 10⌋ = 2회, 근육단련 Lv2 (2포인트) → 초기화 → 포인트 6 · 횟수 1
        var j = await _f.JoinAsync(beforeJoin: Sql("UPDATE `character` SET level = 12 WHERE char_id = @ch; INSERT INTO character_skill (char_id, skill_id, level) VALUES (@ch, 800020002, 2)"));
        await using var c = j.Client;
        var load = await c.ReceiveUntilAsync<S2C_PassiveInfo>();
        Assert.Equal(((short)4, (short)2, (short)2), (load.Remaining, load.Used, load.ResetsLeft));
        await c.SendAsync(new C2S_PassiveReset { ByCount = true });
        var r = await c.ReceiveUntilAsync<S2C_PassiveInfo>(x => x.Reason == (byte)PassiveInfoReason.Reset);
        Assert.Equal(((short)6, (short)0, (short)1, 0), (r.Remaining, r.Used, r.ResetsLeft, r.MapIds.Length));
        Assert.Equal("", await DbPassivesAsync(j.CharId, ""));
        await using var db = new MySqlConnection(GameServerFixture.TestDb);
        Assert.Equal(1, await db.QuerySingleAsync<int>("SELECT passive_reset_used FROM `character` WHERE char_id = @ch", new { ch = j.CharId }));
    }

    [DbFact]
    public async Task Reset_item_clears_passives_and_steps_back_mastery_weapon_skills()
    {
        // 「스킬의 재계약」 240000002 × 1 (가방 칸 1), 로렐라이 칸 1 = 탄검음 3Lv (소드마스터 필요)
        var j = await _f.JoinAsync(beforeJoin: Sql("UPDATE `character` SET level = 40 WHERE char_id = @ch; " +
            "UPDATE character_item SET arm_level = 29, arm_skills = '110030209 0 0 0 0 0 0 0' WHERE char_id = @ch AND container = 1 AND slot = 0; " +
            "INSERT INTO character_item (char_id, item_id, container, slot, count) VALUES (@ch, 240000002, 0, 1, 1); " +
            "INSERT INTO character_skill (char_id, skill_id, level) VALUES (@ch, 800010005, 5), (@ch, 800020005, 5), (@ch, 801030005, 5), (@ch, 800070003, 3), (@ch, 801170001, 1)"));
        await using var c = j.Client;
        var load = await c.ReceiveUntilAsync<S2C_PassiveInfo>();
        Assert.Equal(((short)1, (short)19), (load.Remaining, load.Used));
        var weapon = j.Auth.Items.Single(i => i.Container == 1 && i.Slot == 0).ItemUid;
        var ticket = j.Auth.Items.Single(i => i.ItemId == PassiveTreeRules.ResetItemId).ItemUid;

        // 아이템이 아닌 것으로 → 거절
        await c.SendAsync(new C2S_PassiveReset { ItemUid = weapon });
        Assert.Equal((sbyte)PassiveResult.NoResetItem, (await c.ReceiveUntilAsync<S2C_PassiveResult>()).Result);

        await c.SendAsync(new C2S_PassiveReset { ItemUid = ticket });
        var delta = await c.ReceiveUntilAsync<S2C_InventoryDelta>();
        Assert.Contains(ticket, delta.Removed);
        Assert.Equal(110030109, delta.Changed.Single(x => x.ItemUid == weapon).ArmSkills[0]);
        var reset = await c.ReceiveUntilAsync<S2C_PassiveInfo>(x => x.Reason == (byte)PassiveInfoReason.Reset);
        Assert.Equal(((short)20, (short)0, 0), (reset.Remaining, reset.Used, reset.MapIds.Length));
        Assert.Equal("", await DbPassivesAsync(j.CharId, ""));
        await using (var db = new MySqlConnection(GameServerFixture.TestDb))
        {
            Assert.Equal("110030109 0 0 0 0 0 0 0", await db.QuerySingleAsync<string?>("SELECT arm_skills FROM character_item WHERE item_uid = @weapon", new { weapon }));
            Assert.Equal(0, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM character_item WHERE item_uid = @ticket", new { ticket }));
            Assert.Equal(1, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM item_log WHERE item_uid = @ticket AND reason = 16", new { ticket }));
        }
        // 다시 찍을 수 있음 (근육단련 Lv1)
        await c.SendAsync(new C2S_PassiveLearn { MapId = 800020001 });
        Assert.Equal(new[] { 800020001 }, (await c.ReceiveUntilAsync<S2C_PassiveInfo>(x => x.Reason == (byte)PassiveInfoReason.Learn)).MapIds);
    }
}
