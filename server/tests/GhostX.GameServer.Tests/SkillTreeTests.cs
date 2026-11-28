using Dapper;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using MySqlConnector;

namespace GhostX.GameServer.Tests;

/// <summary>
/// 요괴병기 스킬 트리 (01.Rebuild/03.원작_동작_분석/21-요괴병기_스킬트리.md).
/// 시작 요괴병기 = 로렐라이 10001: 칸 1 트리 8100401 = 탄검음 110030009(기본) → 2Lv 110030109 (Lv15·1점) → 3Lv 110030209 (Lv29·2점·소드마스터 801170001)
/// 포인트 = 요괴병기 레벨 ÷ 4
/// </summary>
[Collection("game")]
public class SkillTreeTests
{
    readonly GameServerFixture _f;
    public SkillTreeTests(GameServerFixture f) => _f = f;

    static Func<long, Task> Sql(string sql) => async ch =>
    {
        await using var c = new MySqlConnection(GameServerFixture.TestDb);
        await c.ExecuteAsync(sql, new { ch });
    };

    static async Task<string?> DbSkillsAsync(long uid, string? until)
    {
        var end = DateTime.UtcNow.AddSeconds(5);
        string? v = null;
        while (DateTime.UtcNow < end)
        {
            await using var c = new MySqlConnection(GameServerFixture.TestDb);
            v = await c.QuerySingleAsync<string?>("SELECT arm_skills FROM character_item WHERE item_uid = @uid", new { uid });
            if (v == until) break;
            await Task.Delay(100);
        }
        return v;
    }

    [DbFact]
    public async Task Learn_2Lv_replaces_slot_skill_saves_and_is_used_in_combat()
    {
        var j = await _f.JoinAsync(beforeJoin: Sql("UPDATE character_item SET arm_level = 16 WHERE char_id = @ch AND container = 1 AND slot = 0"));
        await using var c = j.Client;
        var uid = j.Auth.Items.Single(i => i.Container == 1 && i.Slot == 0).ItemUid;
        Assert.Empty(j.Auth.Items.Single(i => i.ItemUid == uid).ArmSkills);   // 처음 = 전부 기본

        // 3Lv 를 바로 → −26 업그레이드 불가
        await c.SendAsync(new C2S_ArmSkillLearn { ItemUid = uid, Slot = 0, SkillId = 110030209 });
        Assert.Equal((sbyte)SkillTreeResult.CannotUpgrade, (await c.ReceiveUntilAsync<S2C_ArmSkillResult>()).Result);

        // 2Lv: Lv16 = 4점 → 1점 쓰고 3점 남음
        await c.SendAsync(new C2S_ArmSkillLearn { ItemUid = uid, Slot = 0, SkillId = 110030109 });
        var r = await c.ReceiveUntilAsync<S2C_ArmSkillResult>();
        Assert.Equal(((sbyte)SkillTreeResult.Ok, (short)3), (r.Result, r.Points));
        Assert.Equal(110030109, r.ArmSkills[0]);
        Assert.Equal("110030109 0 0 0 0 0 0 0", await DbSkillsAsync(uid, "110030109 0 0 0 0 0 0 0"));

        // 같은 것 다시 → −24
        await c.SendAsync(new C2S_ArmSkillLearn { ItemUid = uid, Slot = 0, SkillId = 110030109 });
        Assert.Equal((sbyte)SkillTreeResult.AlreadyHave, (await c.ReceiveUntilAsync<S2C_ArmSkillResult>()).Result);
        // 3Lv: Lv29 필요 → −16
        await c.SendAsync(new C2S_ArmSkillLearn { ItemUid = uid, Slot = 0, SkillId = 110030209 });
        Assert.Equal((sbyte)SkillTreeResult.LowLevel, (await c.ReceiveUntilAsync<S2C_ArmSkillResult>()).Result);

        // 전투: 칸 스킬이 2Lv 로 바뀜 → 1Lv 는 못 씀, 2Lv 는 시전됨
        await c.SendAsync(new C2S_SetArmed { Armed = true });
        await c.SendAsync(new C2S_UseSkill { Seq = 1, SkillId = 110030009 });
        Assert.Equal(SkillFailReason.NoSkill, (await c.ReceiveUntilAsync<S2C_SkillFail>(f => f.Seq == 1)).Reason);
        await c.SendAsync(new C2S_UseSkill { Seq = 2, SkillId = 110030109 });
        Assert.Equal(110030109, (await c.ReceiveUntilAsync<S2C_SkillCast>(s => s.CasterId == j.CharId)).SkillId);
    }

    [DbFact]
    public async Task Third_level_needs_character_mastery_and_points()
    {
        // Lv29 = 7점, 2Lv 이미 배움 (1점) → 남은 6점. 소드마스터(801170001) 없음 → −27
        var j = await _f.JoinAsync(beforeJoin: Sql("UPDATE character_item SET arm_level = 29, arm_skills = '110030109 0 0 0 0 0 0 0' WHERE char_id = @ch AND container = 1 AND slot = 0"));
        await using (var c = j.Client)
        {
            var uid = j.Auth.Items.Single(i => i.Container == 1 && i.Slot == 0).ItemUid;
            Assert.Equal(110030109, j.Auth.Items.Single(i => i.ItemUid == uid).ArmSkills[0]);   // 다시 접속해도 배운 스킬 그대로
            await c.SendAsync(new C2S_ArmSkillLearn { ItemUid = uid, Slot = 0, SkillId = 110030209 });
            Assert.Equal((sbyte)SkillTreeResult.NoMastery, (await c.ReceiveUntilAsync<S2C_ArmSkillResult>()).Result);
        }

        // 캐릭터 스킬에 소드마스터가 있으면 3Lv (2점) → 남은 4점
        var k = await _f.JoinAsync(beforeJoin: async ch =>
        {
            await Sql("UPDATE character_item SET arm_level = 29, arm_skills = '110030109 0 0 0 0 0 0 0' WHERE char_id = @ch AND container = 1 AND slot = 0")(ch);
            await Sql("INSERT INTO character_skill (char_id, skill_id) VALUES (@ch, 801170001)")(ch);
        });
        await using (var c = k.Client)
        {
            var uid = k.Auth.Items.Single(i => i.Container == 1 && i.Slot == 0).ItemUid;
            await c.SendAsync(new C2S_ArmSkillLearn { ItemUid = uid, Slot = 0, SkillId = 110030209 });
            var r = await c.ReceiveUntilAsync<S2C_ArmSkillResult>();
            Assert.Equal(((sbyte)SkillTreeResult.Ok, (short)4), (r.Result, r.Points));
        }
    }

    [DbFact]
    public async Task Points_short_and_bad_requests_use_original_codes()
    {
        // Lv25 = 6점: 칸 1 3Lv(1+2) + 칸 2·3·4 2Lv(1점씩) = 6점 → 남은 0점. 소드마스터 있음
        var j = await _f.JoinAsync(beforeJoin: async ch =>
        {
            await Sql("UPDATE character_item SET arm_level = 25, arm_skills = '110030209 110030102 110030111 110030110 0 0 0 0' WHERE char_id = @ch AND container = 1 AND slot = 0")(ch);
            await Sql("INSERT INTO character_skill (char_id, skill_id) VALUES (@ch, 801170001)")(ch);
        });
        await using var c = j.Client;
        var uid = j.Auth.Items.Single(i => i.Container == 1 && i.Slot == 0).ItemUid;
        Assert.Equal(0, SkillTreeRules.Remaining(Data(), 10001, 25, j.Auth.Items.Single(i => i.ItemUid == uid).ArmSkills));
        // 칠연섬3Lv (Lv24 · 2점) → −25 포인트 부족
        await c.SendAsync(new C2S_ArmSkillLearn { ItemUid = uid, Slot = 1, SkillId = 110030202 });
        Assert.Equal((sbyte)SkillTreeResult.NoPoints, (await c.ReceiveUntilAsync<S2C_ArmSkillResult>()).Result);
        // 다른 요괴병기 칸이 아님(가방의 물약) → −2
        var potion = j.Auth.Items.First(i => i.Container == 0).ItemUid;
        await c.SendAsync(new C2S_ArmSkillLearn { ItemUid = potion, Slot = 0, SkillId = 110030109 });
        Assert.Equal((sbyte)SkillTreeResult.BadWeaponSlot, (await c.ReceiveUntilAsync<S2C_ArmSkillResult>()).Result);
        // 트리 없는 칸 → −22, 그 칸 트리에 없는 스킬 → −21
        await c.SendAsync(new C2S_ArmSkillLearn { ItemUid = uid, Slot = 5, SkillId = 110030109 });
        Assert.Equal((sbyte)SkillTreeResult.NoTree, (await c.ReceiveUntilAsync<S2C_ArmSkillResult>()).Result);
        await c.SendAsync(new C2S_ArmSkillLearn { ItemUid = uid, Slot = 0, SkillId = 110030104 });
        Assert.Equal((sbyte)SkillTreeResult.BadSkill, (await c.ReceiveUntilAsync<S2C_ArmSkillResult>()).Result);
        // 초기화 아이템 없이 초기화 → 거부 (원작 아이템 240000003)
        await c.SendAsync(new C2S_ArmSkillReset { ItemUid = potion });
        Assert.Equal((sbyte)SkillTreeResult.NoResetItem, (await c.ReceiveUntilAsync<S2C_ArmSkillResult>()).Result);
    }

    [DbFact]
    public async Task Reset_item_clears_active_weapon_tree_and_is_consumed()
    {
        // 원작 「요괴병기 스킬의 재계약」 240000003 × 2 (가방 칸 1)
        var j = await _f.JoinAsync(beforeJoin: Sql("UPDATE character_item SET arm_level = 16, arm_skills = '110030109 0 0 0 0 0 0 0' WHERE char_id = @ch AND container = 1 AND slot = 0; " +
                                                   "INSERT INTO character_item (char_id, item_id, container, slot, count) VALUES (@ch, 240000003, 0, 1, 2)"));
        await using var c = j.Client;
        var uid = j.Auth.Items.Single(i => i.Container == 1 && i.Slot == 0).ItemUid;
        var ticket = j.Auth.Items.Single(i => i.ItemId == SkillTreeRules.ResetItemId).ItemUid;
        await c.SendAsync(new C2S_ArmSkillReset { ItemUid = ticket });
        var delta = await c.ReceiveUntilAsync<S2C_InventoryDelta>();
        Assert.Equal(1, delta.Changed.Single(x => x.ItemUid == ticket).Count);
        var r = await c.ReceiveUntilAsync<S2C_ArmSkillResult>();
        Assert.Equal(((sbyte)SkillTreeResult.Ok, true, uid, (short)4), (r.Result, r.Reset, r.ItemUid, r.Points));
        Assert.Null(await DbSkillsAsync(uid, null));
        // 다시 기본 1Lv 를 씀
        await c.SendAsync(new C2S_SetArmed { Armed = true });
        await c.SendAsync(new C2S_UseSkill { Seq = 3, SkillId = 110030009 });
        Assert.Equal(110030009, (await c.ReceiveUntilAsync<S2C_SkillCast>(s => s.CasterId == j.CharId)).SkillId);
    }

    static GhostX.Shared.Data.GameData Data()
    {
        // --artifacts-path 빌드면 bin 이 리포 밖 → 서버와 같은 Data__Dir 를 먼저 봄
        var env = Environment.GetEnvironmentVariable("Data__Dir");
        if (!string.IsNullOrEmpty(env) && File.Exists(Path.Combine(env, "player.csv")))
            return GhostX.Shared.Data.GameData.LoadFromDirectory(env);
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "data", "player.csv"))) d = d.Parent;
        if (d == null) throw new DirectoryNotFoundException("리포 data/ 폴더를 찾지 못함 (Data__Dir 설정 필요)");
        return GhostX.Shared.Data.GameData.LoadFromDirectory(Path.Combine(d.FullName, "data"));
    }
}
