using Dapper;
using GhostX.GameServer.World;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;

namespace GhostX.GameServer.Tests;

/// <summary>미션 진행 (2026-11-28 MISSION, 30-미션_진행.md): 입장 · 거절 · 보스 처치 결과 · 귀환 · 기록 · 랭킹 · 파티원 부활</summary>
[Collection("game")]
public class MissionTests
{
    readonly GameServerFixture _f;
    public MissionTests(GameServerFixture f) => _f = f;

    GameWorld World => _f.Host.Services.GetRequiredService<GameWorld>();

    /// <summary>DB 에 가방 아이템 한 칸 넣고 접속 중인 플레이어 메모리에도 넣음</summary>
    async Task GiveItemAsync(long ch, int itemId, int count, short slot)
    {
        await using var c = new MySqlConnection(GameServerFixture.TestDb);
        var uid = await c.ExecuteScalarAsync<long>("INSERT INTO character_item (char_id, item_id, container, slot, count) VALUES (@ch, @itemId, 0, @slot, @count); SELECT LAST_INSERT_ID();", new { ch, itemId, slot, count });
        await World.InvokeAsync(() => { World.DebugAddBagItem(ch, uid, itemId, slot, count); return 0; });
    }

    /// <summary>완료 비트셋에 퀘스트 하나 (migration 016 형식)</summary>
    static async Task SetQuestDoneInDbAsync(long ch, int quest)
    {
        var bits = new byte[((quest - 1) >> 3) + 1];
        bits[(quest - 1) >> 3] = (byte)(1 << ((quest - 1) & 7));
        await using var c = new MySqlConnection(GameServerFixture.TestDb);
        await c.ExecuteAsync("INSERT INTO character_quest_done (char_id, bits) VALUES (@ch, @bits)", new { ch, bits });
    }

    async Task WaitQuestLoadedAsync(long ch)
    {
        var end = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < end)
        {
            if ((await World.InvokeAsync(() => World.DebugQuest(ch, 1))).Loaded) return;
            await Task.Delay(30);
        }
        Assert.Fail("퀘스트 기록을 읽지 못함");
    }

    static async Task<List<object>> AttackUntilDeadAsync(TestClient c, long targetId, int maxSwings = 12)
    {
        uint seq = 100;
        var got = new List<object>();
        bool dead = false;
        for (int i = 0; i < maxSwings && !dead; i++)
        {
            await c.SendAsync(new C2S_UseSkill { Seq = seq++, SkillId = 3001, TargetId = targetId });
            var end = DateTime.UtcNow.AddMilliseconds(850);
            while (!dead)
            {
                var left = (int)(end - DateTime.UtcNow).TotalMilliseconds;
                if (left <= 0) break;
                object? m;
                try { m = await c.ReceiveAsync(left); } catch (OperationCanceledException) { break; }
                if (m == null) break;
                got.Add(m);
                if (m is S2C_EntityDie d && d.EntityId == targetId) dead = true;
            }
        }
        Assert.True(dead, "대상이 죽지 않음");
        return got;
    }

    [DbFact]
    public async Task Dungeon_boss_kill_sends_mission_result_records_ranking_and_leave_returns_to_town()
    {
        var j = await _f.JoinAsync();
        await using var c = j.Client;
        await c.SendAsync(new C2S_DungeonEnterReq { MapId = 10010004 });
        await c.ReceiveUntilAsync<S2C_DungeonEnterResult>(r => r.Code == DungeonResultCode.Ok);
        await c.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 10010004);
        var me = await c.ReceiveUntilAsync<S2C_MissionEnter>();
        Assert.Equal((1001, 10010004, true), (me.MissionId, me.MapId, me.First));
        await c.SendAsync(new C2S_MapReady { MapId = 10010004 });
        await c.SendAsync(new C2S_SetArmed { Armed = true });
        Assert.Equal(1001, await World.InvokeAsync(() => World.DebugMissionOf(j.CharId)));

        await World.InvokeAsync(() => { World.DebugClearMonsters(j.CharId); return 0; });
        var boss = await World.InvokeAsync(() => World.DebugSpawn(j.CharId, 1004, 0, 1.5f, 1));
        var got = await AttackUntilDeadAsync(c, boss);
        var res = got.OfType<S2C_MissionResult>().FirstOrDefault() ?? await c.ReceiveUntilAsync<S2C_MissionResult>();
        Assert.Equal(1001, res.MissionId);
        Assert.Equal(2, res.Kind);                 // 1001 퍼펙트 = 노데쓰만 (perfectclear "0 0 1")
        Assert.Equal(1, res.MonsterKills);         // 보스도 MONSTER KILLS 에 들어감
        Assert.Equal(1, res.BossKills);
        Assert.Equal(0, res.Deaths);
        Assert.True(res.MaxCombo >= 1);
        Assert.Equal(100, res.QuestPercent);
        Assert.True(res.Score > 0);                // 사용자 결정 M1 점수식 (P 없음 → 랭킹용 22,000 기준)
        var data = _f.Host.Services.GetRequiredService<GhostX.Shared.Data.GameData>();
        Assert.Equal(MissionRules.Exp(data, data.Missions[1001], 2), res.Exp);   // M2: 권장 레벨 필요 경험치(경험치 표) × 퍼펙트 %
        Assert.True(res.Exp > 0);
        Assert.True(res.FirstClear);

        // 클리어 뒤 나가기 → 원작 list_mission okmap = 122 루나의 방 (30 문서 §귀환). 122 는 2026-11-28 MAPUI 에서 조립됨 → 122 로
        // (조립 전에는 Error 로그 후 기본 마을 120 이었음 — 미조립 대체 경로는 MissionLeaveTarget 에 그대로 남음)
        await c.SendAsync(new C2S_DungeonLeave());
        Assert.Equal(122, (await c.ReceiveUntilAsync<S2C_EnterMap>()).MapId);

        await c.SendAsync(new C2S_MissionRecordsReq());
        var recs = await c.ReceiveUntilAsync<S2C_MissionRecords>();
        var rec = Assert.Single(recs.Records, r => r.MissionId == 1001);
        Assert.True(rec.Cleared && rec.NoDeathOk && rec.ScoreOk && rec.TimeOk);
        Assert.Equal(1, rec.ClearCount);
        Assert.True(rec.BestSeconds >= 0);

        await c.SendAsync(new C2S_MissionRankingReq { MissionId = 1001 });
        var rank = await c.ReceiveUntilAsync<S2C_MissionRanking>(r => r.MissionId == 1001);
        Assert.Contains(rank.Entries, e => e.Name == j.Name);
        Assert.True(rank.MyRank >= 1);
        Assert.Equal(rank.MyRank, rank.Entries.Single(e => e.Name == j.Name).Rank);
    }

    /// <summary>다중 보스 (C4 2026-11-29, 메인 결정 5): okquest 진행자 없으면 앞 보스(아스타로)로는 클리어 안 됨 → okquest 802 의 보스(모스키)로 클리어</summary>
    [DbFact]
    public async Task Multi_boss_mission_clears_only_on_okquest_boss()
    {
        var j = await _f.JoinAsync();
        await using var c = j.Client;
        await c.SendAsync(new C2S_DungeonEnterReq { MapId = 10010004 });
        await c.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 10010004);
        await c.SendAsync(new C2S_MapReady { MapId = 10010004 });
        await c.SendAsync(new C2S_SetArmed { Armed = true });
        await World.InvokeAsync(() => { World.DebugClearMonsters(j.CharId); return 0; });

        var astaro = await World.InvokeAsync(() => World.DebugSpawn(j.CharId, 10010065, 0, 1.5f, 1));
        var got = await AttackUntilDeadAsync(c, astaro, 20);
        Assert.DoesNotContain(got, m => m is S2C_MissionResult);
        Assert.Equal(1001, await World.InvokeAsync(() => World.DebugMissionOf(j.CharId)));   // 아직 진행 중

        var boss = await World.InvokeAsync(() => World.DebugSpawn(j.CharId, 1004, 0, 1.5f, 1));
        got = await AttackUntilDeadAsync(c, boss, 20);
        var res = got.OfType<S2C_MissionResult>().FirstOrDefault() ?? await c.ReceiveUntilAsync<S2C_MissionResult>();
        Assert.Equal(1001, res.MissionId);
        Assert.Equal(2, res.BossKills);
    }

    [DbFact]
    public async Task Mission_start_refuses_unknown_and_unassembled_missions()
    {
        var j = await _f.JoinAsync();
        await using var c = j.Client;
        await c.SendAsync(new C2S_MissionStart { MissionId = 9999 });
        await c.ReceiveUntilAsync<S2C_DungeonEnterResult>(r => r.Code == DungeonResultCode.NoMission);
        // 미션 1 (상가를 구해라): 입장 조건 없음(limit 0). 예전엔 시작 맵 10122 미조립 → 거절(NotOpen)을 봤는데,
        // C1 2026-11-29 미션 1 조립 → 원작 시작 방 10122 로 들어감 (limit 0 인 미션이 1 뿐이라 미조립 거절은 MissionEntryMap 이 0 일 때 같은 코드 경로)
        await c.SendAsync(new C2S_MissionStart { MissionId = 1 });
        var r1 = await c.ReceiveUntilAsync<S2C_DungeonEnterResult>();
        Assert.Equal(DungeonResultCode.Ok, r1.Code);
        Assert.Equal(10122, r1.MapId);
    }

    [DbFact]
    public async Task Mission_1001_needs_limit_quest_then_starts_in_original_start_room()
    {
        var no = await _f.JoinAsync();
        await using var cn = no.Client;
        await WaitQuestLoadedAsync(no.CharId);
        await cn.SendAsync(new C2S_MissionStart { MissionId = 1001 });
        await cn.ReceiveUntilAsync<S2C_DungeonEnterResult>(r => r.Code == DungeonResultCode.QuestNotDone);

        var j = await _f.JoinAsync(beforeJoin: ch => SetQuestDoneInDbAsync(ch, 800));   // 1001 limit = 800
        await using var c = j.Client;
        await WaitQuestLoadedAsync(j.CharId);
        await c.SendAsync(new C2S_MissionStart { MissionId = 1001 });
        Assert.Equal(DungeonResultCode.Ok, (await c.ReceiveUntilAsync<S2C_DungeonEnterResult>()).Code);
        // 원작 시작 맵 10010001 악마의 발톱 입구 (2026-11-28 MAPUI 에서 입구 · 미궁 방 조립 — 예전엔 보스 방부터)
        Assert.Equal(10010001, (await c.ReceiveUntilAsync<S2C_EnterMap>()).MapId);
        var me = await c.ReceiveUntilAsync<S2C_MissionEnter>();
        Assert.True(me.First);
        Assert.Equal(1001, me.MissionId);
    }

    /// <summary>
    /// 악마의 발톱 원작 흐름 전체 (MAPUI 2026-11-28, 05 문서 §2 정정 · mission_maps.csv · quests 801/802): 입구 10010001 비샤포 → 801 수락 →
    /// 문 2001 원작 route → 미궁 10010002 (원작 배치 106곳, 중국판 xml) 미글 30 · 앨리오 15 · 드라크 15 처치 → 미궁 끝 문 2001 (원작 route 없음 → seq 다음 방, 추정) →
    /// 10010003 끝 문 앞 비샤포 10011016 → 801 완료 · 802 수락 → 문 2001 원작 route → 보스 방 10010004 → 모스키 처치 → 802 자동 완료 → 미션 결과
    /// </summary>
    [DbFact]
    public async Task Mission_1001_original_flow_801_802_through_rooms_to_result()
    {
        var j = await _f.JoinAsync(beforeJoin: ch => SetQuestDoneInDbAsync(ch, 800));
        await using var c = j.Client;
        await WaitQuestLoadedAsync(j.CharId);
        await c.SendAsync(new C2S_MissionStart { MissionId = 1001 });
        var e1 = await c.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 10010001);
        Assert.Equal(await World.InvokeAsync(() => World.DebugMapSpawn(10010001)), (e1.Self.X, e1.Self.Z));   // 시작 방 = maps.csv spawn (메인 11-29 통일 규칙: 비샤포 앞)
        await c.SendAsync(new C2S_MapReady { MapId = 10010001 });

        // 801 「미궁-악마의 발톱(1/2)」 = 입구의 비샤포 10010016 (0, −36) 에게서 (req_level 10)
        await World.InvokeAsync(() => { World.DebugSetPlayer(j.CharId, level: 10); World.DebugMovePlayer(j.CharId, 0f, -34f); return 0; });
        await c.SendAsync(new C2S_QuestAccept { QuestId = 801, NpcId = 10010016 });
        Assert.Equal((sbyte)QuestAcceptResult.Ok, (await c.ReceiveUntilAsync<S2C_QuestAcceptResult>(r => r.QuestId == 801)).Result);

        async Task UseExitAsync(float x, float z, int to)
        {
            await World.InvokeAsync(() => { World.DebugMovePlayer(j.CharId, x, z); return 0; });
            await c.SendAsync(new C2S_UseExit { Code = 2001 });
            await c.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == to);
            Assert.Equal(1001, await World.InvokeAsync(() => World.DebugMissionOf(j.CharId)));   // 같은 진행
            await c.SendAsync(new C2S_MapReady { MapId = to });
        }
        await UseExitAsync(-0.2f, -42.8f, 10010002);    // 입구 문 → 미궁 (원작 route)
        var st = await World.InvokeAsync(() => World.DebugPlayer(j.CharId));
        Assert.Equal((0f, -2f), (st.X, st.Z));   // 미궁 방 입장 자리 = maps.csv spawn (원작 입장 지점 자료 없음, 추정)
        Assert.Equal(106, await World.InvokeAsync(() => World.DebugMonsterCount(j.CharId)));   // 원작 배치 106곳 전부 (파티 1명)

        // 801 목표: 미글(원작 10010008) 30 · 앨리오(10010026) 15 · 드라크(10010007) 15 — 내 옆에 HP 1 로 하나씩 불러 실제 처치
        await c.SendAsync(new C2S_SetArmed { Armed = true });
        await World.InvokeAsync(() => { World.DebugClearMonsters(j.CharId); return 0; });
        foreach (var (mob, n) in new[] { (1001, 30), (1002, 15), (1003, 15) })
            for (int i = 0; i < n; i++)
            {
                var id = await World.InvokeAsync(() => World.DebugSpawn(j.CharId, mob, 0f, -1.5f, 1));   // 방 입장 자리 기준 (내 앞)
                await AttackUntilDeadAsync(c, id);
            }
        var q801 = await World.InvokeAsync(() => World.DebugQuest(j.CharId, 801));
        Assert.Equal(new byte[] { 30, 15, 15 }, q801.Counts);

        await UseExitAsync(-20.1f, -93.25f, 10010003);   // 미궁 끝 문 (중국판 xml 원작 (16.5~23.7, 92.5~94), route 없음) → 다음 방
        // 10010003 끝 문 앞 비샤포 10011016 (−17, −89) — 801 완료 → (autoQstFlg) 802 수락
        await World.InvokeAsync(() => { World.DebugMovePlayer(j.CharId, -19f, -87f); return 0; });
        await c.SendAsync(new C2S_QuestComplete { QuestId = 801, NpcId = 10011016 });
        var done801 = await c.ReceiveUntilAsync<S2C_QuestCompleteResult>(r => r.QuestId == 801);
        Assert.Equal((0, 802), (done801.Result, done801.NextQuest));
        await c.SendAsync(new C2S_QuestAccept { QuestId = 802, NpcId = 10011016 });
        Assert.Equal((sbyte)QuestAcceptResult.Ok, (await c.ReceiveUntilAsync<S2C_QuestAcceptResult>(r => r.QuestId == 802)).Result);

        await UseExitAsync(-20.1f, -93.25f, 10010004);   // 문 → 보스 방 (원작 route)
        await World.InvokeAsync(() => { World.DebugClearMonsters(j.CharId); return 0; });
        var boss = await World.InvokeAsync(() => World.DebugSpawn(j.CharId, 1004, 0f, 1.5f, 1));   // 보스 방 입장 자리 기준
        var got = await AttackUntilDeadAsync(c, boss);
        var res = got.OfType<S2C_MissionResult>().FirstOrDefault() ?? await c.ReceiveUntilAsync<S2C_MissionResult>();
        Assert.Equal(1001, res.MissionId);
        Assert.True(res.Kind >= 1);
        Assert.Equal(100, res.QuestPercent);
        Assert.True((await World.InvokeAsync(() => World.DebugQuest(j.CharId, 802))).Done);   // 802 = 클리어 퀘스트(ok_quest) 자동 완료
    }

    /// <summary>C5 2026-11-29: 미션 21 — 558 달성(210148 보스) → 퀘스트 흐름 이동 211145 → 원작 배치표에 없던 루나 212011(추가 배치, 추정)에게 558 완료 · 559 수락</summary>
    [DbFact]
    public async Task Mission_21_quest_558_completes_at_added_luna_212011_then_559_accepts()
    {
        var j = await _f.JoinAsync(beforeJoin: async ch =>
        {
            var bits = new byte[((557 - 1) >> 3) + 1];
            foreach (var q in new[] { 547, 557 }) bits[(q - 1) >> 3] |= (byte)(1 << ((q - 1) & 7));
            await using var db = new MySqlConnection(GameServerFixture.TestDb);
            await db.ExecuteAsync("INSERT INTO character_quest_done (char_id, bits) VALUES (@ch, @bits)", new { ch, bits });
        });
        await using var c = j.Client;
        await WaitQuestLoadedAsync(j.CharId);
        await World.InvokeAsync(() => { World.DebugSetPlayer(j.CharId, level: 39); return 0; });
        await c.SendAsync(new C2S_MissionStart { MissionId = 21 });
        await c.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 210145);
        await c.SendAsync(new C2S_MapReady { MapId = 210145 });

        await World.InvokeAsync(() => { World.DebugMovePlayer(j.CharId, -78f, -43.5f); return 0; });
        await c.SendAsync(new C2S_QuestAccept { QuestId = 558, NpcId = 210011 });
        Assert.Equal((sbyte)QuestAcceptResult.Ok, (await c.ReceiveUntilAsync<S2C_QuestAcceptResult>(r => r.QuestId == 558)).Result);

        await World.InvokeAsync(() => { World.DebugMovePlayer(j.CharId, -76f, -48.5f); return 0; });
        await c.SendAsync(new C2S_UseExit { Code = 2148 });
        await c.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 210148);
        await c.SendAsync(new C2S_MapReady { MapId = 210148 });
        await c.SendAsync(new C2S_SetArmed { Armed = true });
        await World.InvokeAsync(() => { World.DebugClearMonsters(j.CharId); return 0; });
        var boss = await World.InvokeAsync(() => World.DebugSpawn(j.CharId, 210108, 0f, 1.5f, 1));
        await AttackUntilDeadAsync(c, boss);

        // 558 달성 → 완료 NPC 212011 의 방 211145 는 출구로 안 닿음 → 3초 뒤 퀘스트 흐름 이동 (C2)
        await c.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 211145, 10000);
        await c.SendAsync(new C2S_MapReady { MapId = 211145 });
        await World.InvokeAsync(() => { World.DebugMovePlayer(j.CharId, -78f, -43.5f); return 0; });
        await c.SendAsync(new C2S_QuestComplete { QuestId = 558, NpcId = 212011 });
        var done = await c.ReceiveUntilAsync<S2C_QuestCompleteResult>(r => r.QuestId == 558);
        Assert.Equal((0, 559), (done.Result, done.NextQuest));
        await c.SendAsync(new C2S_QuestAccept { QuestId = 559, NpcId = 212011 });
        Assert.Equal((sbyte)QuestAcceptResult.Ok, (await c.ReceiveUntilAsync<S2C_QuestAcceptResult>(r => r.QuestId == 559)).Result);
    }

    async Task EnterSoloAsync(TestClient c)
    {
        await c.SendAsync(new C2S_DungeonEnterReq { MapId = 10010004 });
        await c.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 10010004);
        await c.ReceiveUntilAsync<S2C_MissionEnter>();
        await c.SendAsync(new C2S_MapReady { MapId = 10010004 });
    }

    /// <summary>사용자 결정 M3: 결과 창 처치 수 = 파티 합 (막타는 각자 쳤어도 두 사람 결과가 같음)</summary>
    [DbFact]
    public async Task Party_result_counts_kills_of_whole_party()
    {
        var a = await _f.JoinAsync();
        var b = await _f.JoinAsync();
        await using var ca = a.Client; await using var cb = b.Client;
        await ca.SendAsync(new C2S_PartyInvite { TargetId = b.CharId });
        await cb.ReceiveUntilAsync<S2C_PartyInvited>();
        await cb.SendAsync(new C2S_PartyAnswer { InviterId = a.CharId, Accept = true });
        await ca.ReceiveUntilAsync<S2C_PartyState>(s => s.Members.Count == 2);
        await ca.SendAsync(new C2S_DungeonEnterReq { MapId = 10010004 });
        await ca.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 10010004);
        await cb.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 10010004);
        await ca.SendAsync(new C2S_MapReady { MapId = 10010004 });
        await cb.SendAsync(new C2S_MapReady { MapId = 10010004 });
        await ca.SendAsync(new C2S_SetArmed { Armed = true });
        await cb.SendAsync(new C2S_SetArmed { Armed = true });
        await World.InvokeAsync(() => { World.DebugClearMonsters(a.CharId); return 0; });

        var mob = await World.InvokeAsync(() => World.DebugSpawn(a.CharId, 1001, 0, 1.5f, 1));
        await AttackUntilDeadAsync(ca, mob);                       // a 막타 1
        var boss = await World.InvokeAsync(() => World.DebugSpawn(b.CharId, 1004, 0, 1.5f, 1));
        var got = await AttackUntilDeadAsync(cb, boss);            // b 막타 보스 1
        var rb = got.OfType<S2C_MissionResult>().FirstOrDefault() ?? await cb.ReceiveUntilAsync<S2C_MissionResult>();
        var ra = await ca.ReceiveUntilAsync<S2C_MissionResult>();
        Assert.Equal((2, 1), ((int)ra.MonsterKills, (int)ra.BossKills));
        Assert.Equal((2, 1), ((int)rb.MonsterKills, (int)rb.BossKills));
    }

    /// <summary>사용자 결정 M6: 파티 전원 사망 = 실패 결과 (기록은 안 바뀜)</summary>
    [DbFact]
    public async Task All_dead_sends_fail_result()
    {
        var j = await _f.JoinAsync();
        await using var c = j.Client;
        await EnterSoloAsync(c);
        await World.InvokeAsync(() => { World.DebugClearMonsters(j.CharId); World.DebugKillPlayer(j.CharId); return 0; });
        var r = await c.ReceiveUntilAsync<S2C_MissionResult>();
        Assert.Equal((1001, (byte)0, (short)1), (r.MissionId, r.Kind, r.Deaths));
        await using var db = new MySqlConnection(GameServerFixture.TestDb);
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM character_mission WHERE char_id = @c", new { c = j.CharId }));
        // 실패 뒤 후송해도 실패 결과를 두 번 보내지 않음
        await c.SendAsync(new C2S_Revive { UseItem = false });
        await c.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == GameServerFixture.TownId);
        await c.SendAsync(new C2S_Ping { ClientTime = 1 });
        await c.ReceiveUntilAsync<S2C_Pong>();
        Assert.Equal(0, await World.InvokeAsync(() => World.DebugMissionOf(j.CharId)));
    }

    /// <summary>사용자 결정 M6: 클리어 전에 나가면 포기 = 그 사람에게 실패 결과</summary>
    [DbFact]
    public async Task Leaving_before_clear_sends_fail_result()
    {
        var j = await _f.JoinAsync();
        await using var c = j.Client;
        await EnterSoloAsync(c);
        await c.SendAsync(new C2S_DungeonLeave());
        Assert.Equal((byte)0, (await c.ReceiveUntilAsync<S2C_MissionResult>()).Kind);
        await c.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == GameServerFixture.TownId);
    }

    /// <summary>
    /// 사용자 결정 M5: PERFECT CLEAR 보상 = 원작 표 아이템 실제 지급. 미션 3 「200000009 3 7 360」 = 소마의 인 Lv 9 · 등급 3 · 노란 옵션 7 +360.
    /// 가방이 가득하면 원작 문구로 보류(받을 자격 0x40 만 남음), 미션 창 기록을 읽을 때 다시 시도 · 한 번만
    /// </summary>
    [DbFact]
    public async Task Perfect_reward_item_is_given_once_with_original_options_and_waits_when_bag_full()
    {
        var j = await _f.JoinAsync();
        await using var c = j.Client;
        await using (var db0 = new MySqlConnection(GameServerFixture.TestDb))
            await db0.ExecuteAsync("INSERT INTO character_mission (char_id, mission_id, cleared, reward_got) VALUES (@c, 3, 1, 64)", new { c = j.CharId });

        // 가방 가득 (메모리만 — 계획 단계에서 막힘)
        await World.InvokeAsync(() => { for (short s = 1; s < BagPlanner.BagSlots; s++) World.DebugAddBagItem(j.CharId, 990000 + s, 70010035, s, 1); return 0; });
        await c.SendAsync(new C2S_MissionRecordsReq());
        await c.ReceiveUntilAsync<S2C_MissionRecords>();
        await c.ReceiveUntilAsync<S2C_SystemNotice>(n => n.Text == "인벤토리 공간이 부족합니다.");
        await using var db = new MySqlConnection(GameServerFixture.TestDb);
        Assert.Equal(64, await db.ExecuteScalarAsync<int>("SELECT reward_got FROM character_mission WHERE char_id = @c AND mission_id = 3", new { c = j.CharId }));

        // 가방 비우고 다시 → 지급
        await World.InvokeAsync(() => { World.DebugRemoveBagItems(j.CharId, 990001, 990000 + BagPlanner.BagSlots); return 0; });
        await c.SendAsync(new C2S_MissionRecordsReq());
        var delta = await c.ReceiveUntilAsync<S2C_InventoryDelta>(d => d.Reason == InventoryReason.Mission);
        var it = Assert.Single(delta.Changed);
        Assert.Equal((200000009, 1), (it.ItemId, it.Count));
        var opt = await db.QuerySingleAsync<(int G, int T1, int V1)>(
            "SELECT CAST(grade AS SIGNED), CAST(opt1_type AS SIGNED), CAST(opt1_value AS SIGNED) FROM character_item_option WHERE item_uid = @u", new { u = it.ItemUid });
        Assert.Equal((3, 7, 360), opt);
        Assert.Equal(65, await db.ExecuteScalarAsync<int>("SELECT reward_got FROM character_mission WHERE char_id = @c AND mission_id = 3", new { c = j.CharId }));

        // 또 열어도 다시 주지 않음
        await c.SendAsync(new C2S_MissionRecordsReq());
        var recs = await c.ReceiveUntilAsync<S2C_MissionRecords>();
        Assert.Equal(65, recs.Records.Single(r => r.MissionId == 3).RewardGot);
        await c.SendAsync(new C2S_Ping { ClientTime = 2 });
        await c.ReceiveUntilAsync<S2C_Pong>();
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM character_item WHERE char_id = @c AND item_id = 200000009", new { c = j.CharId }));
    }

    [DbFact]
    public async Task Party_revive_uses_party_item_and_raises_dead_member()
    {
        var a = await _f.JoinAsync();
        var b = await _f.JoinAsync();
        await using var ca = a.Client; await using var cb = b.Client;
        await ca.SendAsync(new C2S_PartyInvite { TargetId = b.CharId });
        await cb.ReceiveUntilAsync<S2C_PartyInvited>();
        await cb.SendAsync(new C2S_PartyAnswer { InviterId = a.CharId, Accept = true });
        await ca.ReceiveUntilAsync<S2C_PartyState>(s => s.Members.Count == 2);
        await ca.SendAsync(new C2S_DungeonEnterReq { MapId = 10010004 });
        await ca.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 10010004);
        await cb.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 10010004);
        await ca.SendAsync(new C2S_MapReady { MapId = 10010004 });
        await cb.SendAsync(new C2S_MapReady { MapId = 10010004 });
        await World.InvokeAsync(() => { World.DebugClearMonsters(a.CharId); return 0; });

        // 살아 있는 사람은 대상이 아님
        await ca.SendAsync(new C2S_PartyRevive { TargetId = b.CharId });
        await ca.ReceiveUntilAsync<S2C_PartyReviveResult>(r => r.Code == PartyReviveCode.BadTarget);

        await World.InvokeAsync(() => { World.DebugKillPlayer(b.CharId); return 0; });
        await ca.SendAsync(new C2S_PartyRevive { TargetId = b.CharId });
        await ca.ReceiveUntilAsync<S2C_PartyReviveResult>(r => r.Code == PartyReviveCode.NoItem);

        // 부활의 생령 (파티) 2개 → 하나 쓰고 b 가 그 자리에서 일어남
        await GiveItemAsync(a.CharId, GameWorld.PartyReviveItemId, 2, 5);
        await ca.SendAsync(new C2S_PartyRevive { TargetId = b.CharId });
        var inv = await ca.ReceiveUntilAsync<S2C_InventoryDelta>();   // 가방 변화 → 결과 순
        Assert.Contains(inv.Changed, i => i.ItemId == GameWorld.PartyReviveItemId && i.Count == 1);
        var ok = await ca.ReceiveUntilAsync<S2C_PartyReviveResult>();
        Assert.Equal(PartyReviveCode.Ok, ok.Code);
        var rs = await cb.ReceiveUntilAsync<S2C_Respawn>(r => r.EntityId == b.CharId);
        Assert.True(rs.Hp > 0);
        await using var db = new MySqlConnection(GameServerFixture.TestDb);
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT count FROM character_item WHERE char_id = @c AND item_id = @i", new { c = a.CharId, i = GameWorld.PartyReviveItemId }));
    }
}
