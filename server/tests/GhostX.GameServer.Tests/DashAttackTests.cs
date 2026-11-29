using GhostX.GameServer.World;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.DependencyInjection;

namespace GhostX.GameServer.Tests;

/// <summary>
/// QA-27 대쉬 공격 (01.Rebuild/03.원작_동작_분석/37-조작법_키_대조.md §6): 대쉬 상태에서 세검 A = CA_X_WINDMILL → 서버 예약 타격. 기본 동작만
/// </summary>
[Collection("game")]
public class DashAttackTests
{
    readonly GameServerFixture _f;
    public DashAttackTests(GameServerFixture f) => _f = f;

    GameWorld World => _f.Host.Services.GetRequiredService<GameWorld>();

    [DbFact]
    public async Task Sword_dash_attack_hits_near_monster()
    {
        var j = await _f.JoinAsync();
        await using var c = j.Client;
        await c.SendAsync(new C2S_DungeonEnterReq { MapId = 10010004 });
        await c.ReceiveUntilAsync<S2C_DungeonEnterResult>(r => r.Code == DungeonResultCode.Ok);
        var enter = await c.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 10010004);
        await c.SendAsync(new C2S_MapReady { MapId = 10010004 });
        await c.SendAsync(new C2S_SetArmed { Armed = true });
        await World.InvokeAsync(() => { World.DebugSetWeapon(j.CharId, 10002); World.DebugClearMonsters(j.CharId); return 0; });   // 비류 = 세검(1)
        var m = await World.InvokeAsync(() => World.DebugSpawn(j.CharId, 1001, 0, 1.0f, 100000));
        await c.SendAsync(new C2S_Move { Seq = 1, X = enter.Self.X, Z = enter.Self.Z, Dir = 0, State = MoveState.Dash });
        await c.SendAsync(new C2S_UseSkill { Seq = 1, SkillId = DashAttackRules.Windmill, Dir = 0 });
        var cast = await c.ReceiveUntilAsync<S2C_SkillCast>(s => s.CasterId == j.CharId && s.SkillId == DashAttackRules.Windmill, timeoutMs: 3000);
        Assert.Equal(0, cast.TargetId);
        var hit = await c.ReceiveUntilAsync<S2C_DamageBatch>(b => b.SourceId == j.CharId && b.SkillId == DashAttackRules.Windmill, timeoutMs: 3000);
        Assert.Contains(hit.Hits, h => h.TargetId == m && h.Damage > 0);
    }
}
