using Dapper;
using GhostX.GameServer.World;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;

namespace GhostX.GameServer.Tests;

/// <summary>
/// 퀘스트 (01.Rebuild/03.원작_동작_분석/22-퀘스트_시스템.md). 1차 실제 맵이 아직 없어서 이미 있는 맵(쇼핑타운 120 · 악마의 발톱 10010004)과
/// 원작 퀘스트 800 "잊혀진 미궁"(루나 → 히파히파) · 801 "미궁-악마의 발톱(1/2)"(미글 30 · 앨리오 15 · 드라크 15) · 802 "(2/2)"(모스키, 자동 완료 · 반복) +
/// 테스트용 정의(번호 16000~)로 확인. 히파히파 = NPC 14, 쇼핑타운(120) (−115.73, −11.24).
/// </summary>
[Collection("game")]
public class QuestTests
{
    readonly GameServerFixture _f;
    public QuestTests(GameServerFixture f) => _f = f;
    GameWorld World => _f.Host.Services.GetRequiredService<GameWorld>();

    const int Hipa = 14, Luna = 11;
    const float HipaX = -113.5f, HipaZ = -12.0f;   // 히파히파와 약 2.4 m (걷는 칸)

    static async Task<T> Db<T>(string sql, object args)
    {
        await using var c = new MySqlConnection(GameServerFixture.TestDb);
        return (await c.ExecuteScalarAsync<T>(sql, args))!;
    }

    /// <summary>저장 큐가 비동기라 값이 want 가 될 때까지 최대 3초 다시 읽음 (마지막 값을 돌려줌)</summary>
    static async Task<int> DbEventually(int want, string sql, object args)
    {
        int v = 0;
        for (int i = 0; i < 30; i++)
        {
            v = await Db<int>(sql, args);
            if (v == want) return v;
            await Task.Delay(100);
        }
        return v;
    }

    /// <summary>접속 전에 진행 기록 · 레벨 · 완료 비트를 넣음</summary>
    static Func<long, Task> Seed(int level = 10, (int Quest, int State)[]? active = null, int[]? done = null, int map = 120, float x = HipaX, float z = HipaZ, bool fillBag = false) => async ch =>
    {
        await using var c = new MySqlConnection(GameServerFixture.TestDb);
        await c.ExecuteAsync("UPDATE `character` SET level = @level, map_id = @map, pos_x = @x, pos_z = @z WHERE char_id = @ch", new { ch, level, map, x, z });
        foreach (var (q, st) in active ?? Array.Empty<(int, int)>())
            await c.ExecuteAsync("INSERT INTO character_quest (char_id, quest_id, state) VALUES (@ch, @q, @st)", new { ch, q, st });
        if (done != null)
        {
            var bits = Array.Empty<byte>();
            foreach (var q in done) bits = QuestRules.SetDone(bits, q);
            await c.ExecuteAsync("INSERT INTO character_quest_done (char_id, bits) VALUES (@ch, @bits)", new { ch, bits });
        }
        if (fillBag)
            for (short s = 1; s < BagPlanner.BagSlots; s++)
                await c.ExecuteAsync("INSERT INTO character_item (char_id, item_id, container, slot, count) VALUES (@ch, 10002, 0, @s, 1)", new { ch, s });
    };

    /// <summary>테스트용 정의 (히파히파가 주고 받는 퀘스트)</summary>
    static QuestDef TestQuest(int id, params QuestObjectiveDef[] objs)
    {
        var q = new QuestDef { Id = id, Origin = "KR", OrigId = id, Phase = 1, Title = $"시험 퀘스트 {id}", ReqLevel = 1, RecLevel = 1, ActivateMap = 120, AcceptNpc = Hipa, FinishNpc = Hipa };
        int slot = 1;
        foreach (var o in objs) { o.Slot = slot++; q.Objectives.Add(o); }
        return q;
    }

    async Task Put(QuestDef q) => await World.InvokeAsync(() => { World.DebugPutQuest(q); return 0; });

    async Task<(GameServerFixture.Joined J, S2C_QuestList List)> JoinAsync(Func<long, Task> seed)
    {
        var j = await _f.JoinAsync(posX: HipaX, posZ: HipaZ, beforeJoin: seed);
        var list = await j.Client.ReceiveUntilAsync<S2C_QuestList>();
        return (j, list);
    }

    async Task<GameServerFixture.Joined> EnterDungeonAsync(GameServerFixture.Joined j)
    {
        await World.InvokeAsync(() => { World.DebugMovePlayer(j.CharId, GameServerFixture.PortalX, GameServerFixture.PortalZ); return 0; });
        await j.Client.SendAsync(new C2S_DungeonEnterReq { MapId = 10010004 });
        await j.Client.ReceiveUntilAsync<S2C_DungeonEnterResult>(r => r.Code == DungeonResultCode.Ok);
        await j.Client.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 10010004);
        await j.Client.SendAsync(new C2S_MapReady { MapId = 10010004 });
        await j.Client.SendAsync(new C2S_SetArmed { Armed = true });
        await World.InvokeAsync(() => { World.DebugClearMonsters(j.CharId); World.DebugSetPlayer(j.CharId, hp: 100000); return 0; });
        return j;
    }

    /// <summary>몬스터 하나를 HP 1 로 세우고 기본 공격으로 잡음 (실제 처치 경로)</summary>
    async Task KillAsync(GameServerFixture.Joined j, int monsterId)
    {
        var id = await World.InvokeAsync(() => World.DebugSpawn(j.CharId, monsterId, 0.8f, 0, hp: 1));
        uint seq = 1;
        for (int i = 0; i < 12; i++)
        {
            await j.Client.SendAsync(new C2S_UseSkill { Seq = seq++, SkillId = 3001, TargetId = id });
            try { await j.Client.ReceiveUntilAsync<S2C_EntityDie>(d => d.EntityId == id, 900); return; }
            catch (Xunit.Sdk.XunitException) { }
        }
        throw new Xunit.Sdk.XunitException($"몬스터 {monsterId} 가 죽지 않음");
    }

    [DbFact]
    public async Task Quest_800_reported_to_Hipa_sets_done_bit_and_removes_row()
    {
        // 800 은 루나(맵 122, 아직 없는 맵)에게서 받음 → 수락 상태(목표 type 3 = 수락 즉시 달성 4)로 시작
        var (j, list) = await JoinAsync(Seed(active: new[] { (800, 4) }));
        await using var c = j.Client;
        var a = Assert.Single(list.Active);
        Assert.Equal((800, QuestState.Ready), (a.QuestId, a.State));

        // 진행 중에 다시 수락 → 원작 −4 (자리 검사보다 먼저)
        await c.SendAsync(new C2S_QuestAccept { QuestId = 800, NpcId = Hipa });
        Assert.Equal((sbyte)QuestAcceptResult.InProgress, (await c.ReceiveUntilAsync<S2C_QuestAcceptResult>()).Result);

        // 루나는 이 맵에 없음 → 완료 거절
        await c.SendAsync(new C2S_QuestComplete { QuestId = 800, NpcId = Luna });
        Assert.Equal((sbyte)QuestCompleteResult.TooFar, (await c.ReceiveUntilAsync<S2C_QuestCompleteResult>()).Result);

        await c.SendAsync(new C2S_QuestComplete { QuestId = 800, NpcId = Hipa });
        var r = await c.ReceiveUntilAsync<S2C_QuestCompleteResult>();
        Assert.Equal((sbyte)QuestCompleteResult.Ok, r.Result);
        Assert.Equal((0L, 0L, 0), (r.Exp, r.Money, r.Items.Count));   // 원작 800 보상 없음 (기억의 나침반은 대사만)
        Assert.Equal(0, await Db<int>("SELECT COUNT(*) FROM character_quest WHERE char_id = @ch AND quest_id = 800", new { ch = j.CharId }));
        var bits = await Db<byte[]>("SELECT bits FROM character_quest_done WHERE char_id = @ch", new { ch = j.CharId });
        Assert.True(QuestRules.IsDone(bits, 800));

        // 다시 완료 → 진행 중 아님, 다시 수락 → −3 이미 완료
        await c.SendAsync(new C2S_QuestComplete { QuestId = 800, NpcId = Hipa });
        Assert.Equal((sbyte)QuestCompleteResult.NoQuest, (await c.ReceiveUntilAsync<S2C_QuestCompleteResult>()).Result);
        await c.SendAsync(new C2S_QuestAccept { QuestId = 800, NpcId = Luna });
        Assert.Equal((sbyte)QuestAcceptResult.AlreadyDone, (await c.ReceiveUntilAsync<S2C_QuestAcceptResult>()).Result);
    }

    [DbFact]
    public async Task Quest_801_counts_kills_of_remake_monsters_by_original_number_and_802_boss_auto_completes()
    {
        var (j, _) = await JoinAsync(Seed(level: 12, active: new[] { (801, 3), (802, 3) }, done: new[] { 800 }));
        await using var c = j.Client;
        await EnterDungeonAsync(j);

        // 801 목표 1 = 원작 10010008 미궁의 미글 = 리메이크 1001 → 1/30 (진행창 숫자만, 채팅 알림 없음)
        await KillAsync(j, 1001);
        var pr = await c.ReceiveUntilAsync<S2C_QuestProgress>(x => x.Progress.QuestId == 801);
        Assert.Equal((1, (byte)1, QuestState.Progress), ((int)pr.Slot, pr.Progress.Counts[0], pr.Progress.State));
        await KillAsync(j, 1003);   // 드라크 = 목표 3
        pr = await c.ReceiveUntilAsync<S2C_QuestProgress>(x => x.Progress.QuestId == 801);
        Assert.Equal((3, (byte)1), ((int)pr.Slot, pr.Progress.Counts[2]));
        // 처치 수 저장은 저장 큐(비동기) → 잠깐 기다리며 확인
        Assert.Equal(1, await DbEventually(1, "SELECT count1 FROM character_quest WHERE char_id = @ch AND quest_id = 801", new { ch = j.CharId }));

        // 802 = 모스키(원작 10010060 = 리메이크 1004) 1마리 → 달성 → finish_auto 즉시 완료 · 경험치 10040 · 반복 퀘스트
        await KillAsync(j, 1004);
        var done = await c.ReceiveUntilAsync<S2C_QuestProgress>(x => x.Progress.QuestId == 802);
        Assert.Equal(QuestState.Ready, done.Progress.State);
        var r = await c.ReceiveUntilAsync<S2C_QuestCompleteResult>(x => x.QuestId == 802);
        Assert.Equal(((sbyte)0, 10040L), (r.Result, r.Exp));
        var st = await World.InvokeAsync(() => World.DebugQuest(j.CharId, 802));
        Assert.Equal((QuestState.None, true), (st.State, st.Done));
        Assert.Equal(0, await Db<int>("SELECT COUNT(*) FROM character_quest WHERE char_id = @ch AND quest_id = 802", new { ch = j.CharId }));
        // 원작 미션 클리어 = 클리어 퀘스트(미궁 1001 okquest 802) 완료 → 미션 결과 (보스 처치 때가 아니라 802 완료 뒤)
        var res = await c.ReceiveUntilAsync<S2C_MissionResult>(x => x.MissionId == 1001);
        Assert.Equal(1001, res.MissionId);
    }

    [DbFact]
    public async Task Content_phase_1_does_not_give_2nd_phase_quests()
    {
        // 운영값 content.phase (기본 1 = 1차 공통 + 한국판) → 2차(중국판 전용) 퀘스트는 새로 안 줌 (원작 −13)
        var s = new RuntimeSettings();
        Assert.Equal(1, s.ContentPhase);
        Assert.True(s.Apply("content.phase", 2));
        Assert.False(s.Apply("content.phase", 3));
        var q = TestQuest(16060, new QuestObjectiveDef { Type = 3, Code = Hipa });
        q.Phase = 2; q.Origin = "CN";
        await Put(q);
        var (j, _) = await JoinAsync(Seed());
        await using var c = j.Client;
        await c.SendAsync(new C2S_QuestAccept { QuestId = 16060, NpcId = Hipa });
        Assert.Equal((sbyte)QuestAcceptResult.Condition, (await c.ReceiveUntilAsync<S2C_QuestAcceptResult>()).Result);
    }

    [DbFact]
    public async Task Mission_map_npc_in_instance_room_gives_and_takes_quest()
    {
        // 조립된 미션 맵 10010004 엔 원작 미션 NPC 배치가 없음 → 시험용 미션 NPC 10011099 (미궁 1001 의 두 번째 기본 99) 를 입장 위치 옆에
        var map = await World.InvokeAsync(() => World.DebugMapSpawn(10010004));
        await World.InvokeAsync(() =>
        {
            World.DebugPutMissionNpc(new NpcDef { Id = 10011099, Name = "시험 미션 NPC", MapId = 10010004, X = map.X + 1f, Z = map.Z, TalkRange = 3, Origin = "KR", OrigId = 10011099 });
            return 0;
        });
        var q = TestQuest(16050, new QuestObjectiveDef { Type = 3, Code = 10011099 });
        q.ActivateMap = 10010004; q.AcceptNpc = 10011099; q.FinishNpc = 10011099; q.Mission = 1001;
        await Put(q);

        var (j, _) = await JoinAsync(Seed());
        await using var c = j.Client;
        // 마을에선 그 미션 NPC 가 안 섬 → 맞는 NPC 번호지만 말 걸 수 없는 자리 (리메이크 −31)
        await c.SendAsync(new C2S_QuestAccept { QuestId = 16050, NpcId = 10011099 });
        Assert.Equal((sbyte)QuestAcceptResult.TooFar, (await c.ReceiveUntilAsync<S2C_QuestAcceptResult>()).Result);

        await EnterDungeonAsync(j);   // 인스턴스 룸 (미션 1001 진행)
        await c.SendAsync(new C2S_QuestAccept { QuestId = 16050, NpcId = 10011099 });
        var acc = await c.ReceiveUntilAsync<S2C_QuestAcceptResult>();
        Assert.Equal(((sbyte)0, QuestState.Ready), (acc.Result, acc.Progress!.State));   // type 3 = 수락 즉시 달성
        await c.SendAsync(new C2S_QuestComplete { QuestId = 16050, NpcId = 10011099 });
        Assert.Equal((sbyte)0, (await c.ReceiveUntilAsync<S2C_QuestCompleteResult>()).Result);
    }

    [DbFact]
    public async Task Accept_at_npc_checks_original_codes_then_drop_collect_and_map_kill_then_report()
    {
        // 16001: 선행 16000 · Lv 5 · 목표 = 미글 드롭 수집(확률 100%) 1 + 악마의 발톱 맵 아무 몬스터 2 · 보상 경험치 30 · 50원
        var pre = TestQuest(16000, new QuestObjectiveDef { Type = 3, Code = Hipa });
        var q = TestQuest(16001, new QuestObjectiveDef { Type = 2, Code = 1001, Prob = 10000, Count = 1, Name = "미글 털" },
                                 new QuestObjectiveDef { Type = 6, Code = 10010004, Count = 2 });
        q.ReqQuest = 16000; q.ReqLevel = 5; q.Exp = 30; q.Money = 50;
        await Put(pre); await Put(q);

        var (j, _) = await JoinAsync(Seed(level: 4));
        await using var c = j.Client;
        await c.SendAsync(new C2S_QuestAccept { QuestId = 16001, NpcId = Hipa });
        Assert.Equal((sbyte)QuestAcceptResult.Level, (await c.ReceiveUntilAsync<S2C_QuestAcceptResult>()).Result);   // −15
        await World.InvokeAsync(() => { World.DebugSetPlayer(j.CharId, level: 5); return 0; });
        await c.SendAsync(new C2S_QuestAccept { QuestId = 16001, NpcId = Hipa });
        Assert.Equal((sbyte)QuestAcceptResult.ReqQuest, (await c.ReceiveUntilAsync<S2C_QuestAcceptResult>()).Result);   // −9

        // 16000 (type 3) 수락 → 즉시 달성 → 보고
        await c.SendAsync(new C2S_QuestAccept { QuestId = 16000, NpcId = Hipa });
        var acc = await c.ReceiveUntilAsync<S2C_QuestAcceptResult>();
        Assert.Equal(((sbyte)0, QuestState.Ready), (acc.Result, acc.Progress!.State));
        await c.SendAsync(new C2S_QuestComplete { QuestId = 16000, NpcId = Hipa });
        Assert.Equal((sbyte)0, (await c.ReceiveUntilAsync<S2C_QuestCompleteResult>()).Result);

        await c.SendAsync(new C2S_QuestAccept { QuestId = 16001, NpcId = Luna });
        Assert.Equal((sbyte)QuestAcceptResult.Condition, (await c.ReceiveUntilAsync<S2C_QuestAcceptResult>()).Result);   // 수락 NPC 아님
        await c.SendAsync(new C2S_QuestAccept { QuestId = 16001, NpcId = Hipa });
        acc = await c.ReceiveUntilAsync<S2C_QuestAcceptResult>();
        Assert.Equal(((sbyte)0, QuestState.Progress), (acc.Result, acc.Progress!.State));
        Assert.Equal(3, await Db<int>("SELECT state FROM character_quest WHERE char_id = @ch AND quest_id = 16001", new { ch = j.CharId }));
        // 아직 못 끝냄 → −4
        await c.SendAsync(new C2S_QuestComplete { QuestId = 16001, NpcId = Hipa });
        Assert.Equal((sbyte)QuestCompleteResult.NotDone, (await c.ReceiveUntilAsync<S2C_QuestCompleteResult>()).Result);

        await EnterDungeonAsync(j);
        await KillAsync(j, 1001);   // 드롭 1/1 + 맵 1/2
        await KillAsync(j, 1003);   // 맵 2/2 → 달성
        var ready = await c.ReceiveUntilAsync<S2C_QuestProgress>(x => x.Progress.QuestId == 16001 && x.Progress.State == QuestState.Ready);
        Assert.Equal(new byte[] { 1, 2, 0 }, ready.Progress.Counts);

        // 마을로 돌아와 히파히파에게 보고 → 경험치 30 · 50원
        await c.SendAsync(new C2S_DungeonLeave());
        await c.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == 120);
        await c.SendAsync(new C2S_MapReady { MapId = 120 });
        await World.InvokeAsync(() => { World.DebugMovePlayer(j.CharId, HipaX, HipaZ); return 0; });
        long goldBefore = (await World.InvokeAsync(() => World.DebugState(j.CharId))).Gold;
        await c.SendAsync(new C2S_QuestComplete { QuestId = 16001, NpcId = Hipa });
        var r = await c.ReceiveUntilAsync<S2C_QuestCompleteResult>();
        Assert.Equal(((sbyte)0, 30L, 50L), (r.Result, r.Exp, r.Money));
        Assert.Equal(goldBefore + 50, await Db<long>("SELECT gold FROM `character` WHERE char_id = @ch", new { ch = j.CharId }));
    }

    [DbFact]
    public async Task Reward_items_with_selection_and_bag_full_and_missing_item_follow_rules()
    {
        // 16010: 보상 3칸 중 1개 선택 (sel_count 1) — 물약 2001 ×3 · 10002 ×1 · 10003 ×1
        var q = TestQuest(16010, new QuestObjectiveDef { Type = 3, Code = Hipa });
        q.SelCount = 1;
        q.Rewards.Add(new QuestRewardDef { Slot = 1, ItemId = 2001, Count = 3 });
        q.Rewards.Add(new QuestRewardDef { Slot = 2, ItemId = 10002, Count = 1 });
        q.Rewards.Add(new QuestRewardDef { Slot = 3, ItemId = 10003, Count = 1 });
        // 16011: items.csv 에 없는 보상 → 완료 거절 (몰래 빼지 않음)
        var miss = TestQuest(16011, new QuestObjectiveDef { Type = 3, Code = Hipa });
        miss.Rewards.Add(new QuestRewardDef { Slot = 1, ItemId = 999999999, Count = 1 });
        await Put(q); await Put(miss);

        var (j, _) = await JoinAsync(Seed(active: new[] { (16010, 4), (16011, 4) }));
        await using var c = j.Client;
        await c.SendAsync(new C2S_QuestComplete { QuestId = 16010, NpcId = Hipa, Picks = new byte[] { 1, 2 } });
        Assert.Equal((sbyte)QuestCompleteResult.BadPick, (await c.ReceiveUntilAsync<S2C_QuestCompleteResult>()).Result);
        await c.SendAsync(new C2S_QuestComplete { QuestId = 16010, NpcId = Hipa, Picks = new byte[] { 1 } });
        var inv = await c.ReceiveUntilAsync<S2C_InventoryDelta>(x => x.Reason == InventoryReason.Quest);
        Assert.Contains(inv.Changed, x => x.ItemId == 2001 && x.Count == 13);   // 시작 물약 10 + 3 (같은 칸에 겹침)
        var r = await c.ReceiveUntilAsync<S2C_QuestCompleteResult>();
        Assert.Equal((sbyte)0, r.Result);
        Assert.Equal(2001, Assert.Single(r.Items).ItemId);
        Assert.Equal(1, await Db<int>("SELECT COUNT(*) FROM item_log WHERE char_id = @ch AND reason = 70 AND ref = 16010", new { ch = j.CharId }));

        await c.SendAsync(new C2S_QuestComplete { QuestId = 16011, NpcId = Hipa });
        Assert.Equal((sbyte)QuestCompleteResult.RewardMissing, (await c.ReceiveUntilAsync<S2C_QuestCompleteResult>()).Result);
        Assert.Equal(QuestState.Ready, (await World.InvokeAsync(() => World.DebugQuest(j.CharId, 16011))).State);

        // 가방 가득 → −12
        var bagQ = TestQuest(16012, new QuestObjectiveDef { Type = 3, Code = Hipa });
        bagQ.Rewards.Add(new QuestRewardDef { Slot = 1, ItemId = 10003, Count = 1 });
        await Put(bagQ);
        var (j2, _) = await JoinAsync(Seed(active: new[] { (16012, 4) }, fillBag: true));
        await using var c2 = j2.Client;
        await c2.SendAsync(new C2S_QuestComplete { QuestId = 16012, NpcId = Hipa });
        Assert.Equal((sbyte)QuestCompleteResult.NoSpace, (await c2.ReceiveUntilAsync<S2C_QuestCompleteResult>()).Result);
    }

    [DbFact]
    public async Task Time_limit_fails_quest_then_only_failed_quest_can_be_given_up()
    {
        var q = TestQuest(16020, new QuestObjectiveDef { Type = 6, Code = 10010004, Count = 5 });
        q.TimeLimit = 600;
        var q2 = TestQuest(16021, new QuestObjectiveDef { Type = 6, Code = 10010004, Count = 5 });
        q2.TimeLimit = 300;
        await Put(q); await Put(q2);

        var (j, _) = await JoinAsync(Seed());
        await using var c = j.Client;
        await c.SendAsync(new C2S_QuestAccept { QuestId = 16020, NpcId = Hipa });
        var acc = await c.ReceiveUntilAsync<S2C_QuestAcceptResult>();
        Assert.Equal((sbyte)0, acc.Result);
        Assert.InRange(acc.Progress!.RemainSeconds, 598, 600);
        Assert.NotNull(await Db<DateTime?>("SELECT deadline_at FROM character_quest WHERE char_id = @ch AND quest_id = 16020", new { ch = j.CharId }));
        // 시간 제한 퀘스트는 1개만 −11
        await c.SendAsync(new C2S_QuestAccept { QuestId = 16021, NpcId = Hipa });
        Assert.Equal((sbyte)QuestAcceptResult.TimeLimitOne, (await c.ReceiveUntilAsync<S2C_QuestAcceptResult>()).Result);
        // 진행 중엔 포기 불가 −8 (원작: 실패한 퀘스트만)
        await c.SendAsync(new C2S_QuestGiveUp { QuestId = 16020 });
        Assert.Equal((sbyte)QuestGiveUpResult.NotAllowed, (await c.ReceiveUntilAsync<S2C_QuestGiveUpResult>()).Result);

        await World.InvokeAsync(() => { World.DebugQuestDeadline(j.CharId, 16020, DateTime.UtcNow.AddSeconds(-1)); return 0; });
        var fail = await c.ReceiveUntilAsync<S2C_QuestProgress>(x => x.Progress.QuestId == 16020, 3000);
        Assert.Equal(QuestState.Failed, fail.Progress.State);
        await c.SendAsync(new C2S_QuestComplete { QuestId = 16020, NpcId = Hipa });
        Assert.Equal((sbyte)QuestCompleteResult.TimeOver, (await c.ReceiveUntilAsync<S2C_QuestCompleteResult>()).Result);   // −14
        await c.SendAsync(new C2S_QuestGiveUp { QuestId = 16020 });
        Assert.Equal((sbyte)QuestGiveUpResult.Ok, (await c.ReceiveUntilAsync<S2C_QuestGiveUpResult>()).Result);
        // (실제 휴대폰 퀘스트 전화 기록 = 상태 2 줄이 같은 캐릭터에 생길 수 있어 그 퀘스트만 봄)
        Assert.Equal(0, await Db<int>("SELECT COUNT(*) FROM character_quest WHERE char_id = @ch AND quest_id = 16020", new { ch = j.CharId }));
    }

    [DbFact]
    public async Task Investigate_point_needs_presence_for_trigger_time_and_missing_position_is_refused()
    {
        var q = TestQuest(16030, new QuestObjectiveDef { Type = 4, Code = 7, Count = 1, Name = "수상한 상자" });
        q.TriggerPoints.Add(new QuestTriggerPointDef { Quest = 16030, Code = 7, MapId = 120, HasPos = true, X = HipaX, Z = HipaZ, TriggerTime = 30 });   // 300 ms
        var none = TestQuest(16031, new QuestObjectiveDef { Type = 4, Code = 0, Count = 1 });
        none.TriggerPoints.Add(new QuestTriggerPointDef { Quest = 16031, Code = 0, HasPos = false });
        await Put(q); await Put(none);

        var (j, _) = await JoinAsync(Seed(active: new[] { (16030, 3), (16031, 3) }));
        await using var c = j.Client;
        await c.SendAsync(new C2S_QuestInvestigate { QuestId = 16031, Code = 0 });
        Assert.Equal((sbyte)QuestInvestigateResult.NoPoint, (await c.ReceiveUntilAsync<S2C_QuestInvestigateResult>()).Result);

        await c.SendAsync(new C2S_QuestInvestigate { QuestId = 16030, Code = 7 });
        var start = await c.ReceiveUntilAsync<S2C_QuestInvestigateResult>();
        Assert.Equal(((sbyte)0, false, 300), (start.Result, start.Done, start.Ms));
        var ok = await c.ReceiveUntilAsync<S2C_QuestInvestigateResult>(x => x.Done, 3000);
        Assert.Equal((sbyte)0, ok.Result);
        var pr = await c.ReceiveUntilAsync<S2C_QuestProgress>(x => x.Progress.QuestId == 16030);
        Assert.Equal(QuestState.Ready, pr.Progress.State);
    }

    [DbFact]
    public async Task Phone_quest_calls_in_activate_map_after_delay_and_is_accepted_without_npc()
    {
        var q = TestQuest(16040, new QuestObjectiveDef { Type = 6, Code = 10010004, Count = 1 });
        q.AcceptPhone = true; q.Delay = 1; q.ReqLevel = 50; q.Title = "시험 휴대폰 퀘스트";   // Lv50 = 다른 테스트 캐릭터에겐 안 옴
        await Put(q);

        var (j, _) = await JoinAsync(Seed(level: 50));
        await using var c = j.Client;
        var call = await c.ReceiveUntilAsync<S2C_QuestPhoneCall>(x => x.QuestId == 16040, 4000);
        Assert.Equal(16040, call.QuestId);
        // 한 번 건 전화는 다시 안 옴 (기록 = 상태 2 줄 — 다시 접속해도 유지)
        await c.SendAsync(new C2S_Ping { ClientTime = 1 });   // 테스트 서버 무응답 끊김(3초) 피하기
        await c.ExpectNoneAsync<S2C_QuestPhoneCall>(x => x.QuestId == 16040, 2000);
        Assert.Equal(2, await DbEventually(2, "SELECT state FROM character_quest WHERE char_id = @ch AND quest_id = 16040", new { ch = j.CharId }));
        await c.SendAsync(new C2S_QuestAccept { QuestId = 16040, NpcId = 0 });
        Assert.Equal((sbyte)0, (await c.ReceiveUntilAsync<S2C_QuestAcceptResult>(x => x.QuestId == 16040)).Result);
        // 휴대폰 보고는 finish_phone 일 때만
        await c.SendAsync(new C2S_QuestComplete { QuestId = 16040, NpcId = 0 });
        Assert.Equal((sbyte)QuestCompleteResult.TooFar, (await c.ReceiveUntilAsync<S2C_QuestCompleteResult>(x => x.QuestId == 16040)).Result);
    }
}
