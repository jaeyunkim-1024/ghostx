using Dapper;
using GhostX.GameServer.World;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;

namespace GhostX.GameServer.Tests;

/// <summary>
/// 요계섬 퀘스트 줄기 1247 → 1248 → 1249 (C6 2026-11-29, 메인 결정). 비샤포 16 = 700 요계섬입구(한국판 fieldquest.xml, 좌표 추정 — gen_npcs ESTIMATED_PLACE),
/// 1248 「내부 정찰」 조사 지점 = 701 요천교 입구(추정 — gen_quests estimated). 보상 170022059 · 170023053 = arm_items.csv.
/// </summary>
[Collection("game")]
public class YogyeIslandQuestTests
{
    readonly GameServerFixture _f;
    public YogyeIslandQuestTests(GameServerFixture f) => _f = f;
    GameWorld World => _f.Host.Services.GetRequiredService<GameWorld>();

    const int Bishapo = 16;

    [DbFact]
    public async Task Bishapo_at_700_and_inner_scout_point_in_701_let_1247_to_1249_finish()
    {
        var j = await _f.JoinAsync(posX: -8f, posZ: -1.5f, beforeJoin: async ch =>
        {
            await using var c = new MySqlConnection(GameServerFixture.TestDb);
            await c.ExecuteAsync("UPDATE `character` SET level = 50, map_id = 700, pos_x = -8, pos_z = -1.5 WHERE char_id = @ch", new { ch });
            await c.ExecuteAsync("INSERT INTO character_quest (char_id, quest_id, state) VALUES (@ch, 1247, 4)", new { ch });
            await c.ExecuteAsync("INSERT INTO character_quest_done (char_id, bits) VALUES (@ch, @bits)", new { ch, bits = QuestRules.SetDone(Array.Empty<byte>(), 1246) });
        });
        await using var c = j.Client;
        Assert.Equal(700, j.Enter.MapId);
        await c.ReceiveUntilAsync<S2C_QuestList>();   // 진행 기록 읽기 끝 (그 전엔 Busy)

        // 1247 완료 (비샤포, 보상 2칸 모두)
        await c.SendAsync(new C2S_QuestComplete { QuestId = 1247, NpcId = Bishapo, Picks = new byte[] { 1, 2 } });
        Assert.Equal(QuestCompleteResult.Ok, (QuestCompleteResult)(await c.ReceiveUntilAsync<S2C_QuestCompleteResult>(r => r.QuestId == 1247)).Result);

        // 1248 수락 → 700 서쪽 출구(2001) → 701 → 입구 조사 지점에서 「내부 정찰」
        await c.SendAsync(new C2S_QuestAccept { QuestId = 1248, NpcId = Bishapo });
        Assert.Equal((sbyte)0, (await c.ReceiveUntilAsync<S2C_QuestAcceptResult>()).Result);
        await World.InvokeAsync(() => { World.DebugMovePlayer(j.CharId, -66f, -1.5f); return 0; });
        await c.SendAsync(new C2S_UseExit { Code = 2001 });
        await c.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 701);
        await c.SendAsync(new C2S_MapReady { MapId = 701 });
        await World.InvokeAsync(() => { World.DebugMovePlayer(j.CharId, 0f, -5f); World.DebugSetPlayer(j.CharId, hp: 1000000); return 0; });
        await c.SendAsync(new C2S_QuestInvestigate { QuestId = 1248, Code = 0 });
        Assert.Equal((sbyte)0, (await c.ReceiveUntilAsync<S2C_QuestInvestigateResult>()).Result);
        for (int i = 0; i < 6; i++) { await Task.Delay(1000); await c.SendAsync(new C2S_Ping()); }   // 조사 5초 (원작 표 최빈값 500 × 10ms) — 시험 서버 유휴 3초 끊김 방지
        Assert.True((await c.ReceiveUntilAsync<S2C_QuestInvestigateResult>(x => x.Done, 3000)).Result == 0);

        // 700 으로 돌아가 비샤포에게 완료 (보상 3칸 — arm_items 재료 포함) → 1249 수락 · 완료
        await World.InvokeAsync(() => { World.DebugMovePlayer(j.CharId, 0f, 1f); return 0; });
        await c.SendAsync(new C2S_UseExit { Code = 1001 });
        await c.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 700);
        await c.SendAsync(new C2S_MapReady { MapId = 700 });
        await World.InvokeAsync(() => { World.DebugMovePlayer(j.CharId, -8f, -1.5f); return 0; });
        await c.SendAsync(new C2S_QuestComplete { QuestId = 1248, NpcId = Bishapo, Picks = new byte[] { 1, 2, 3 } });
        Assert.Equal((sbyte)QuestCompleteResult.Ok, (await c.ReceiveUntilAsync<S2C_QuestCompleteResult>(r => r.QuestId == 1248)).Result);
        await c.SendAsync(new C2S_QuestAccept { QuestId = 1249, NpcId = Bishapo });
        Assert.Equal((sbyte)0, (await c.ReceiveUntilAsync<S2C_QuestAcceptResult>()).Result);
        await c.SendAsync(new C2S_QuestComplete { QuestId = 1249, NpcId = Bishapo, Picks = new byte[] { 1, 2 } });
        Assert.Equal((sbyte)QuestCompleteResult.Ok, (await c.ReceiveUntilAsync<S2C_QuestCompleteResult>(r => r.QuestId == 1249)).Result);
    }
}
