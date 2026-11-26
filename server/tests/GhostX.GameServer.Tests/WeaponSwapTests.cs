using Dapper;
using GhostX.GameServer.World;
using GhostX.Shared.Net;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;

namespace GhostX.GameServer.Tests;

/// <summary>
/// 요괴병기 교체(Space)와 합체 (01.Rebuild/03.원작_동작_분석/11-요괴병기_교체.md §3).
/// 원작(중국판 hmzy.exe 0x431360 → 0x432460): 합체 중이면 교체 함수가 아무것도 안 함 → 서버도 거절.
/// 해제 → 교체 → 합체 하면 스킬·스킬 습득 레벨·경험치가 모두 새 활성 요괴병기를 따름.
/// 데이터: 로렐라이 10001 (시작, base_level 8) 슬롯 1 = 탄검음 110030009 (Lv5) · 모비딕 30001·타이거샤크 30002 슬롯 1 = 단마류 310030015 (Lv2, 쿨타임 6초).
/// GX_DEV_SKILL_ANY_LEVEL=1(dev-env.ps1 기본) 이면 서버가 습득 레벨을 안 보므로 두 번째 테스트의 Lv 거절 확인만 건너뜀 — 끄고 돌리면 그것까지 확인.
/// </summary>
[Collection("game")]
public class WeaponSwapTests
{
    readonly GameServerFixture _f;
    public WeaponSwapTests(GameServerFixture f) => _f = f;

    GameWorld World => _f.Host.Services.GetRequiredService<GameWorld>();

    const int Lorelai = 10001, MobyDick = 30001, TigerShark = 30002;
    const int SonicSlash = 110030009;   // 탄검음 (로렐라이)
    const int Danmaryu = 310030015;     // 단마류 (모비딕·타이거샤크 공통)
    static readonly bool DevSkillAnyLevel = Environment.GetEnvironmentVariable("GX_DEV_SKILL_ANY_LEVEL") == "1";

    static Func<long, Task> Sql(string sql) => async ch =>
    {
        await using var c = new MySqlConnection(GameServerFixture.TestDb);
        await c.ExecuteAsync(sql, new { ch });
    };

    /// <summary>던전 입장 → 몬스터 전부 치움 → 합체</summary>
    async Task<GameServerFixture.Joined> EnterArmedAsync(Func<long, Task> beforeJoin)
    {
        var j = await _f.JoinAsync(beforeJoin: beforeJoin);
        var c = j.Client;
        await c.SendAsync(new C2S_DungeonEnterReq { MapId = 10010004 });
        await c.ReceiveUntilAsync<S2C_DungeonEnterResult>(r => r.Code == DungeonResultCode.Ok);
        await c.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 10010004);
        await c.SendAsync(new C2S_MapReady { MapId = 10010004 });
        await World.InvokeAsync(() => { World.DebugClearMonsters(j.CharId); return 0; });
        await SetArmedAsync(j, true);
        return j;
    }

    static async Task SetArmedAsync(GameServerFixture.Joined j, bool armed)
    {
        await j.Client.SendAsync(new C2S_SetArmed { Armed = armed });
        await j.Client.ReceiveUntilAsync<S2C_ArmedChanged>(a => a.EntityId == j.CharId && a.Armed == armed);
    }

    static async Task SwapAsync(GameServerFixture.Joined j, int expectWeapon)
    {
        await j.Client.SendAsync(new C2S_SwapWeapon { WaitSlot = 0 });
        await j.Client.ReceiveUntilAsync<S2C_EquipChanged>(e => e.EntityId == j.CharId && e.WeaponItemId == expectWeapon);
    }

    static async Task<int> SlotOfAsync(long uid)
    {
        await using var c = new MySqlConnection(GameServerFixture.TestDb);
        return await c.ExecuteScalarAsync<int>("SELECT slot FROM character_item WHERE item_uid = @uid", new { uid });
    }

    [DbFact]
    public async Task Swap_while_armed_is_rejected_and_armed_weapon_keeps_its_skills()
    {
        var j = await EnterArmedAsync(Sql($"INSERT INTO character_item (char_id, item_id, container, slot, count, arm_level) VALUES (@ch, {MobyDick}, 1, 3, 1, 5)"));
        await using var c = j.Client;
        var wait = j.Auth.Items.Single(i => i.Container == 1 && i.Slot == 3);

        await c.SendAsync(new C2S_SwapWeapon { WaitSlot = 0 });
        var r = await c.ReceiveUntilAsync<S2C_ItemResult>();
        Assert.Equal((ItemResultCode.BadRequest, GameWorld.SwapArmedText), (r.Code, r.Message));
        await c.SendAsync(new C2S_SwapWeapon { WaitSlot = 1 });   // 대기 초상 클릭 경로도 같은 규칙
        Assert.Equal(ItemResultCode.BadRequest, (await c.ReceiveUntilAsync<S2C_ItemResult>()).Code);
        await c.ExpectNoneAsync<S2C_EquipChanged>(e => e.EntityId == j.CharId);

        Assert.Equal(3, await SlotOfAsync(wait.ItemUid));   // 대기 칸 그대로
        Assert.Equal(1, (await World.InvokeAsync(() => World.DebugPlayer(j.CharId))).FamilyId);   // 세검 그대로

        // 합체한 로렐라이 스킬은 되고, 대기 칸 모비딕 스킬은 안 됨
        await c.SendAsync(new C2S_UseSkill { Seq = 1, SkillId = SonicSlash, Dir = 0 });
        Assert.Equal(SonicSlash, (await c.ReceiveUntilAsync<S2C_SkillCast>(x => x.CasterId == j.CharId)).SkillId);
        await c.SendAsync(new C2S_UseSkill { Seq = 2, SkillId = Danmaryu, Dir = 0 });
        Assert.Equal(SkillFailReason.NoSkill, (await c.ReceiveUntilAsync<S2C_SkillFail>(f => f.Seq == 2)).Reason);
    }

    [DbFact]
    public async Task Disarm_swap_arm_moves_skills_level_check_and_exp_to_new_weapon()
    {
        // 모비딕 arm_level 1 → 단마류(Lv2) 는 레벨 부족. 레벨 검사도 새 활성 요괴병기 기준이어야 함 (예전 활성 로렐라이 Lv8 이 아니라)
        var j = await EnterArmedAsync(Sql($"INSERT INTO character_item (char_id, item_id, container, slot, count, arm_level) VALUES (@ch, {MobyDick}, 1, 3, 1, 1)"));
        await using var c = j.Client;
        var lore = j.Auth.Items.Single(i => i.Container == 1 && i.Slot == 0);
        var moby = j.Auth.Items.Single(i => i.Container == 1 && i.Slot == 3);

        await SetArmedAsync(j, false);
        await SwapAsync(j, MobyDick);
        Assert.Equal((0, 4), (await SlotOfAsync(moby.ItemUid), await SlotOfAsync(lore.ItemUid)));   // 돌려 바꾸기: 대기1 → 활성, 활성 → 대기2
        Assert.Equal(3, (await World.InvokeAsync(() => World.DebugPlayer(j.CharId))).FamilyId);   // 대검
        await SetArmedAsync(j, true);

        await c.SendAsync(new C2S_UseSkill { Seq = 1, SkillId = SonicSlash, Dir = 0 });   // 예전 무기 스킬
        Assert.Equal(SkillFailReason.NoSkill, (await c.ReceiveUntilAsync<S2C_SkillFail>(f => f.Seq == 1)).Reason);
        if (!DevSkillAnyLevel)
        {
            await c.SendAsync(new C2S_UseSkill { Seq = 2, SkillId = Danmaryu, Dir = 0 });     // 새 무기 스킬, 모비딕 Lv1 < 2
            Assert.Equal(SkillFailReason.NoSkill, (await c.ReceiveUntilAsync<S2C_SkillFail>(f => f.Seq == 2)).Reason);
        }
        await World.InvokeAsync(() => { World.DebugSetWeaponLevel(j.CharId, 2, 0); return 0; });
        await c.SendAsync(new C2S_UseSkill { Seq = 3, SkillId = Danmaryu, Dir = 0 });
        Assert.Equal(Danmaryu, (await c.ReceiveUntilAsync<S2C_SkillCast>(x => x.CasterId == j.CharId && x.SkillId == Danmaryu)).SkillId);
        await Task.Delay(800);   // 단마류 타격(0.53초)이 지나간 뒤 몬스터를 세움

        // 처치 경험치는 새 활성 요괴병기(모비딕)로, 대기로 간 로렐라이는 그대로
        var m = await World.InvokeAsync(() => World.DebugSpawn(j.CharId, 1001, 0, 1.5f, 1));
        S2C_WeaponExp? got = null;
        for (uint s = 10; s < 22 && got == null; s++)
        {
            await c.SendAsync(new C2S_UseSkill { Seq = s, SkillId = 3001, TargetId = m });
            try { got = await c.ReceiveUntilAsync<S2C_WeaponExp>(timeoutMs: 900); } catch (Xunit.Sdk.XunitException) { /* 아직 안 죽음 → 한 번 더 */ }
        }
        Assert.NotNull(got);
        Assert.Equal((moby.ItemUid, MobyDick), (got!.ItemUid, got.WeaponItemId));
        await using var conn = new MySqlConnection(GameServerFixture.TestDb);
        Assert.Equal(0L, await conn.ExecuteScalarAsync<long>("SELECT arm_exp FROM character_item WHERE item_uid = @u", new { u = lore.ItemUid }));
    }

    [DbFact]
    public async Task Skill_cooldown_is_per_skill_and_survives_swap()
    {
        // 모비딕·타이거샤크 둘 다 슬롯 1 = 단마류(쿨타임 6초). 쓰고 해제 → 교체 → 합체해도 같은 스킬은 쿨타임 그대로 (교체로 쿨타임을 지울 수 없음)
        var j = await EnterArmedAsync(Sql(
            $"INSERT INTO character_item (char_id, item_id, container, slot, count, arm_level) VALUES (@ch, {MobyDick}, 1, 3, 1, 5), (@ch, {TigerShark}, 1, 4, 1, 5)"));
        await using var c = j.Client;

        await SetArmedAsync(j, false);
        await SwapAsync(j, MobyDick);   // 활성 모비딕 · 대기1 타이거샤크 · 대기2 로렐라이
        await SetArmedAsync(j, true);
        await c.SendAsync(new C2S_UseSkill { Seq = 1, SkillId = Danmaryu, Dir = 0 });
        await c.ReceiveUntilAsync<S2C_SkillCast>(x => x.CasterId == j.CharId && x.SkillId == Danmaryu);

        await SetArmedAsync(j, false);
        await SwapAsync(j, TigerShark);
        await SetArmedAsync(j, true);
        await c.SendAsync(new C2S_UseSkill { Seq = 2, SkillId = Danmaryu, Dir = 0 });
        Assert.Equal(SkillFailReason.Cooldown, (await c.ReceiveUntilAsync<S2C_SkillFail>(f => f.Seq == 2)).Reason);
        // 타이거샤크에만 있는 스킬(슬롯 2 = 310050002 는 모비딕에도 있음 → 슬롯 3 310050005)은 바로 됨
        await World.InvokeAsync(() => { World.DebugSetWeaponLevel(j.CharId, 60, 0); return 0; });
        await c.SendAsync(new C2S_UseSkill { Seq = 3, SkillId = 310050005, Dir = 0 });
        await c.ReceiveUntilAsync<S2C_SkillCast>(x => x.CasterId == j.CharId && x.SkillId == 310050005);
    }
}
