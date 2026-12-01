using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

/// <summary>퀘스트 규칙·데이터 (01.Rebuild/03.원작_동작_분석/22-퀘스트_시스템.md)</summary>
public class QuestRulesTests
{
    static string DataDir()
    {
        var env = Environment.GetEnvironmentVariable("Data__Dir");
        if (!string.IsNullOrEmpty(env) && File.Exists(Path.Combine(env, "player.csv"))) return env;
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null)
        {
            var p = Path.Combine(d.FullName, "data");
            if (File.Exists(Path.Combine(p, "player.csv"))) return p;
            d = d.Parent;
        }
        throw new DirectoryNotFoundException("리포 data/ 폴더를 찾지 못함 (Data__Dir 환경 변수로 줄 수 있음)");
    }

    static readonly Lazy<GameData> s_data = new(() => GameData.LoadFromDirectory(DataDir()));

    sealed class Book : QuestRules.IQuestBook
    {
        public byte[] Done = Array.Empty<byte>();
        public Dictionary<int, QuestState> States = new();
        public bool IsDone(int quest) => QuestRules.IsDone(Done, quest);
        public QuestState StateOf(int quest) => States.TryGetValue(quest, out var s) ? s : QuestState.None;
        public int ActiveCount => States.Count;
        public bool HasTimed(GameData d) => States.Keys.Any(k => d.Quests.TryGetValue(k, out var q) && q.TimeLimit > 0);
    }

    /// <summary>사용자 결정(12-01, 피드백 #32): 원작은 실패 시에만 → 언제든 포기 가능 (받은 퀘스트면 상태 구분 없음)</summary>
    [Theory]
    [InlineData(QuestState.Progress, true)]
    [InlineData(QuestState.Ready, true)]
    [InlineData(QuestState.Failed, true)]
    [InlineData(QuestState.Available, false)]   // 전화 온 기록 = 아직 안 받음
    [InlineData(QuestState.None, false)]
    public void Give_up_is_allowed_in_any_accepted_state(QuestState state, bool expected)
    {
        Assert.Equal(expected, QuestRules.CanGiveUp(state));
    }

    [Fact]
    public void All_original_quests_are_converted_1st_KR_1080_and_2nd_CN()
    {
        var d = s_data.Value;
        Assert.Equal(1080, d.Quests.Values.Count(q => q.Phase == 1 && q.Origin == "KR"));
        Assert.Equal(369, d.Quests.Values.Count(q => q.Phase == 2 && q.Origin == "CN"));
        // 중국판 재할당 (같은 번호 다른 퀘스트 → 9000 + 원래 번호): 9001 = 중국판 1 "요괴병기 적응 테스트"
        Assert.Equal(("CN", 1), (d.Quests[9001].Origin, d.Quests[9001].OrigId));
        Assert.Equal(("KR", 1), (d.Quests[1].Origin, d.Quests[1].OrigId));
    }

    [Fact]
    public void Quest_800_and_801_match_original_xml()
    {
        var d = s_data.Value;
        var q = d.Quests[800];
        Assert.Equal("잊혀진 미궁", q.Title);
        Assert.Equal((10, 122, 11, 14), (q.ReqLevel, q.ActivateMap, q.AcceptNpc, q.FinishNpc));
        var o = Assert.Single(q.Objectives);
        Assert.Equal((3, 14, 0), (o.Type, o.Code, o.Count));   // NPC 대화 = 완료 NPC, count 0
        Assert.Equal("[blue]히파히파[/blue]에게서 잊혀진 미궁에 대해 알아낸다.", o.OrderText);
        Assert.Equal(4, q.Pages("quest").Count);
        Assert.Equal("characterbox.png", q.Pages("quest")[2].Pic);
        Assert.Equal("[name][subject1] 심술쟁이구나!", q.Pages("refuse")[0].Text);
        Assert.Equal("[blue]기억의 나침반[/blue]을 받았습니다.", q.Pages("finish_sys")[0].Text);

        var m = d.Quests[801];
        Assert.Equal((1001, 800, 802, true), (m.Mission, m.ReqQuest, m.LinkQuest, m.AutoNext));
        Assert.Equal(new[] { (11, 10010008, 30), (11, 10010026, 15), (11, 10010007, 15) }, m.Objectives.Select(x => (x.Type, x.Code, x.Count)).ToArray());
        var boss = d.Quests[802];
        Assert.True(boss.Repeatable && boss.FinishAuto && boss.Special);
        Assert.Equal((1, 10010060, 10040L), (boss.Objectives[0].Type, boss.Objectives[0].Code, boss.Exp));
    }

    [Fact]
    public void Monster_code_matches_remake_or_original_number_of_same_origin()
    {
        var d = s_data.Value;
        var q = d.Quests[801];
        // 리메이크 1001 미궁의 미글 = 원작 10010008 (미션 1001 × 10000 + 8)
        Assert.True(QuestRules.MonsterMatches(q, 10010008, d.Monsters[1001]));
        Assert.False(QuestRules.MonsterMatches(q, 10010008, d.Monsters[1003]));
        Assert.True(QuestRules.MonsterMatches(d.Quests[802], 10010060, d.Monsters[1004]));
        // 같은 번호라도 판이 다르면 아님
        var cn = new QuestDef { Origin = "CN" };
        Assert.False(QuestRules.MonsterMatches(cn, 10010008, d.Monsters[1001]));
    }

    [Fact]
    public void Npc_number_with_mission_prefix_matches_only_in_that_mission_map()
    {
        Assert.True(QuestRules.NpcMatches(14, 14, 120));
        Assert.False(QuestRules.NpcMatches(14, 11, 120));
        Assert.True(QuestRules.NpcMatches(10010016, 16, 10010001));    // 미션 1001 의 비샤포
        Assert.False(QuestRules.NpcMatches(10010016, 16, 120));
        Assert.False(QuestRules.NpcMatches(10010016, 16, 10020001));
    }

    [Fact]
    public void Done_bitset_uses_original_order()
    {
        var b = QuestRules.SetDone(Array.Empty<byte>(), 1);
        b = QuestRules.SetDone(b, 9);
        b = QuestRules.SetDone(b, 10248);
        Assert.Equal(0x01, b[0]);
        Assert.Equal(0x01, b[1]);
        Assert.True(QuestRules.IsDone(b, 10248));
        Assert.False(QuestRules.IsDone(b, 2));
        Assert.False(QuestRules.IsDone(b, 20000));
        Assert.Equal(1281, b.Length);
    }

    [Fact]
    public void Accept_conditions_return_original_codes()
    {
        var d = s_data.Value;
        var book = new Book();
        var q801 = d.Quests[801];
        Assert.Equal(QuestAcceptResult.Level, QuestRules.CanAccept(d, q801, 9, book));
        Assert.Equal(QuestAcceptResult.ReqQuest, QuestRules.CanAccept(d, q801, 10, book));   // 800 미완료 −9
        book.Done = QuestRules.SetDone(book.Done, 800);
        Assert.Equal(QuestAcceptResult.Ok, QuestRules.CanAccept(d, q801, 10, book));
        book.States[801] = QuestState.Progress;
        Assert.Equal(QuestAcceptResult.InProgress, QuestRules.CanAccept(d, q801, 10, book));
        book.States.Clear();
        book.Done = QuestRules.SetDone(book.Done, 801);
        Assert.Equal(QuestAcceptResult.AlreadyDone, QuestRules.CanAccept(d, q801, 10, book));
        // 반복 퀘스트(802)는 완료해도 다시
        book.Done = QuestRules.SetDone(book.Done, 802);
        Assert.Equal(QuestAcceptResult.Ok, QuestRules.CanAccept(d, d.Quests[802], 10, book));
        // 진행 중이어야 받는 퀘스트 (102 ← 101)
        var q102 = d.Quests[102];
        Assert.Equal(101, q102.ProQuest);
        // 목록 가득 −16
        var full = new Book();
        for (int i = 0; i < QuestRules.MaxActive; i++) full.States[5000 + i] = QuestState.Progress;
        Assert.Equal(QuestAcceptResult.ListFull, QuestRules.CanAccept(d, d.Quests[800], 10, full));
        // 시간 제한 1개 −11
        var timed = d.Quests.Values.Where(q => q.TimeLimit > 0 && q.ReqQuest == 0 && q.ProQuest == 0).OrderBy(q => q.Id).Take(2).ToList();
        var tb = new Book();
        tb.States[timed[0].Id] = QuestState.Progress;
        // 레벨은 두 번째 퀘스트의 받는 범위 안 (중국판 2223 은 endLevel 51 — 99 면 −15 가 먼저)
        Assert.Equal(QuestAcceptResult.TimeLimitOne, QuestRules.CanAccept(d, timed[1], timed[1].ReqLevel, tb));
    }

    [Fact]
    public void Dialog_markup_name_and_josa_follow_batchim()
    {
        Assert.Equal("[green]밤새서배포함[/green]은 심술쟁이구나!", QuestRules.Format("[name][subject1] 심술쟁이구나!", "밤새서배포함"));
        Assert.Equal("[green]루나[/green]는 왔다", QuestRules.Format("[name][subject1] 왔다", "루나"));
        Assert.Equal("[green]루나[/green]가 [green]루나[/green]를", QuestRules.Format("[name][subject2] [name][object]", "루나"));
        Assert.Equal("[green]강철[/green]이", QuestRules.Format("[name][subject2]", "강철"));
        Assert.Equal("히파히파에게서 알아낸다.", QuestRules.Plain("[blue]히파히파[/blue]에게서 알아낸다."));
    }

    [Fact]
    public void Npc_names_follow_mission_and_copy_number_rule()
    {
        var d = s_data.Value;
        Assert.Equal("루나", d.NpcName(11));
        Assert.Equal("루나", d.NpcName(11011));        // 미션 1 의 두 번째 루나 (맵 10129, npcface 1)
        Assert.Equal("비샤포", d.NpcName(10011016));   // 미궁 1001 의 두 번째 비샤포 (801 완료 NPC)
        Assert.Equal("성주 아서", d.NpcName(360046));  // 중국판 전용 (ko_final 한국어)
        Assert.Null(d.NpcName(12060001));              // 원작 표에도 없는 번호 (중국판 1652)
        // 퀘스트 800 은 원작 보상 아이템 없음 (기억의 나침반은 대사·finish_sys 글뿐 — 원작 800.xml rwd 전부 0, 도감 items 비어 있음)
        Assert.Empty(d.Quests[800].Rewards);
    }

    [Fact]
    public void Quest_reward_fixattr_comes_from_original_list_quest_item()
    {
        // 피드백 18: 한국판 list_quest_item.gml fixattr 8칸 = 등급 · 줄 수 · (종류 값) × 3 (40 문서 §7)
        var d = s_data.Value;
        var q565 = d.Quests[565].Rewards;   // 마옥 봉인구 선택 보상 3칸 — 같은 아이템, 옵션만 다름
        Assert.All(q565, r => Assert.Equal(70010039, r.ItemId));
        Assert.Equal(3, q565[0].FixGrade);
        Assert.Equal(new[] { (9, 30), (7, 540) }, q565[0].FixLines);
        Assert.Equal(new[] { (10, 30), (8, 5) }, q565[1].FixLines);
        Assert.Equal(new[] { (14, 80), (13, 37) }, q565[2].FixLines);
        Assert.Equal(new[] { (13, 50), (7, 540) }, d.Quests[615].Rewards[2].FixLines);
        // 큐브 "0 1 0 1719 …" = 종류 0(충전값 = addvalue) → 칸 옵션 아님
        var cube = d.Quests[145].Rewards[0];
        Assert.False(cube.HasFix);
        Assert.Equal(1719, cube.AddValue);
        // 고정 속성 없는 보상
        Assert.False(d.Quests[34].Rewards[0].HasFix);
    }

    [Fact]
    public void Mission_map_npcs_come_from_original_placement_with_their_own_dialogs()
    {
        var d = s_data.Value;
        // 801 수락 NPC = 미궁 1001 의 비샤포 (원작 list_mapnpclist: 맵 10010001, (0, 3600) cm, npcface 2)
        var a = d.MissionNpcs[d.Quests[801].AcceptNpc];
        Assert.Equal((10010016, "비샤포", 10010001, 0f, -36f, "n00002"), (a.Id, a.Name, a.MapId, a.X, a.Z, a.Model));
        Assert.Contains(a.Dialogs, x => x.Code == 0);   // 원작 interface/10010016.xml 인사말
        // 801·802 완료 NPC = 두 번째 비샤포 (맵 10010003)
        var f = d.AnyNpc(d.Quests[802].FinishNpc)!;
        Assert.Equal((10011016, 10010003), (f.Id, f.MapId));
        Assert.Same(d.Npcs[14], d.AnyNpc(14));   // 마을 NPC 는 npcs.csv
        Assert.All(d.MissionNpcs.Values, n => Assert.True(n.Id >= 10000 && n.MapId >= 10000));
    }

    [Fact]
    public void Title_color_follows_original_rule()
    {
        var q = new QuestDef { RecLevel = 10 };
        Assert.Equal(0xfffd8005u, QuestRules.TitleColor(q, 9));
        Assert.Equal(0xfff9c802u, QuestRules.TitleColor(q, 10));
        Assert.Equal(0xff4acb0bu, QuestRules.TitleColor(q, 11));
        q.Special = true;
        Assert.Equal(0xffbc0d0du, QuestRules.TitleColor(q, 11));
    }

    [Fact]
    public void Investigate_points_cover_110_of_112_and_two_have_no_position()
    {
        var d = s_data.Value;
        var pts = d.Quests.Values.SelectMany(q => q.TriggerPoints).ToList();
        Assert.Equal(110, pts.Count(t => t.HasPos));   // 109 원작 + 1248 「내부 정찰」 추정 지점 701 (C6 11-29, 메인 결정 — gen_quests estimated)
        Assert.Equal(new[] { 841, 1988 }, pts.Where(t => !t.HasPos).Select(t => t.Quest).OrderBy(x => x).ToArray());
        var t18 = d.Quests[18].TriggerPoints.Single(t => t.Code == 50);
        Assert.Equal((120, -6.6f, -6f, 5000), (t18.MapId, t18.X, t18.Z, t18.TimeMs));
    }
}
