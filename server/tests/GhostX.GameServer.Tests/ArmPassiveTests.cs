using GhostX.GameServer.World;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using Microsoft.Extensions.DependencyInjection;

namespace GhostX.GameServer.Tests;

/// <summary>
/// 요괴병기 패시브 효과 (원작 틀 + data/arm_passives.csv 리메이크 수치 — 사용자 결정 2026-11-28 P1).
/// 확률은 테스트에서만 서버 GameData 의 그 줄을 100% 로 바꿔 확인하고 되돌림.
/// </summary>
[Collection("game")]
public class ArmPassiveTests
{
    readonly GameServerFixture _f;
    public ArmPassiveTests(GameServerFixture f) => _f = f;

    GameWorld World => _f.Host.Services.GetRequiredService<GameWorld>();
    GameData Data => _f.Host.Services.GetRequiredService<GameData>();

    async Task<GameServerFixture.Joined> EnterDungeonAsync()
    {
        var j = await _f.JoinAsync();
        await j.Client.SendAsync(new C2S_DungeonEnterReq { MapId = 10010004 });
        await j.Client.ReceiveUntilAsync<S2C_DungeonEnterResult>(r => r.Code == DungeonResultCode.Ok);
        await j.Client.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 10010004);
        await j.Client.SendAsync(new C2S_MapReady { MapId = 10010004 });
        await j.Client.SendAsync(new C2S_SetArmed { Armed = true });
        return j;
    }

    [DbFact]
    public async Task Whirlwind_strike_on_attack_buffs_physical_attack_for_duration()
    {
        // 선풍연격1Lv 910012001 (원작: 공격시 일정확률로 자동발동, 물리공격력 강화 · 습득 1 · 재사용 79.8초) = 듀얼세이버 20008 슬롯 6
        var def = Data.ArmPassives[910012001];
        float chance = def.Chance;
        def.Chance = 100;
        try
        {
            var j = await EnterDungeonAsync();
            await using var c = j.Client;
            await World.InvokeAsync(() => { World.DebugSetWeapon(j.CharId, 20008); World.DebugClearMonsters(j.CharId); return 0; });
            var m = await World.InvokeAsync(() => World.DebugSpawn(j.CharId, 1001, 0, 1.5f, 100000));
            Assert.Equal((0f, 0f, 0f, false), await World.InvokeAsync(() => World.DebugArmBuffs(j.CharId)));
            await c.SendAsync(new C2S_UseSkill { Seq = 1, SkillId = 3001, TargetId = m });
            await c.ReceiveUntilAsync<S2C_DamageBatch>(b => b.SourceId == j.CharId, timeoutMs: 3000);
            var buffs = await World.InvokeAsync(() => World.DebugArmBuffs(j.CharId));
            Assert.Equal(def.Value, buffs.Phys);   // 물리공격 +10% (15초)
            Assert.Equal(0f, buffs.Crit);
        }
        finally { def.Chance = chance; }
    }
}
