using System.Text;
using System.Text.Json;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Xunit.Abstractions;

namespace GhostX.Shared.Tests;

/// <summary>
/// GitHub #50 · #51 (2026-12-03): 미션 방 원작 닫힌 문(route flag 0) — Shared MissionGateRules.
/// 1차 범위 모든 미션(1 ~ 29 · 1000번대 미궁 phase 1)을 이야기 순서대로 따라가며(가능한 위치 집합) 계산으로 증명:
///   #51 갇힘 0 — 어느 단계에서든 갈 수 있는 모든 방에서 그 단계에 필요한 방(받는 자리 · 목표 방 · 보고 NPC 방)에 다시 닿음 (흐름 이동 포함)
///   #50 건너뛰기 0 — 다시 안 나오는 이야기 대상(클리어 보스 포함) 방에 그 퀘스트를 받기 전에는 못 들어감
///   진행 막힘 0 — 필요한 방에 늘 닿음
/// 문 목록 · 여는 퀘스트 표는 출력(테스트 로그)으로 남김 → 04-포털_맵_표지.md §9 · HANDOFF
/// </summary>
public class Issue50And51MissionGateTests
{
    readonly ITestOutputHelper _out;
    public Issue50And51MissionGateTests(ITestOutputHelper o) => _out = o;

    static GameData? s_data;
    static GameData Load() => s_data ??= GameData.LoadFromDirectory(Path.Combine(Root(), "data"));
    static string Root() => (TestRepo.Root() ?? throw new DirectoryNotFoundException("리포 data/ 폴더를 찾지 못함")).FullName;

    // ------------------------------------------------------------------ 원작 route flag (walk json — 서버 GxData.ParseWalk 와 같은 자료)

    static Dictionary<(int Map, int Ev, int To), int>? s_flags;

    /// <summary>data/maps/map_*_walk.json exits[].route (toMap · alt · flag) → (맵, event = 코드 % 1000, 도착) → flag</summary>
    static Dictionary<(int, int, int), int> Flags()
    {
        if (s_flags != null) return s_flags;
        var f = new Dictionary<(int, int, int), int>();
        foreach (var path in Directory.EnumerateFiles(Path.Combine(Root(), "data", "maps"), "map_*_walk.json"))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var root = doc.RootElement;
            int map = root.GetProperty("mapId").GetInt32();
            if (!root.TryGetProperty("exits", out var exits) || exits.ValueKind != JsonValueKind.Array) continue;
            foreach (var x in exits.EnumerateArray())
            {
                if (!x.TryGetProperty("route", out var r) || r.ValueKind != JsonValueKind.Object || !r.TryGetProperty("toMap", out var to)) continue;
                int ev = x.GetProperty("code").GetInt32() % 1000;
                int flag = r.TryGetProperty("flag", out var fl) ? fl.GetInt32() : 1;
                f[(map, ev, to.GetInt32())] = flag;
                if (r.TryGetProperty("alt", out var alt) && alt.ValueKind == JsonValueKind.Array)
                    foreach (var a in alt.EnumerateArray()) f[(map, ev, a.GetInt32())] = flag;
            }
        }
        return s_flags = f;
    }

    static int? RouteFlag(int map, int ev, int to) => Flags().TryGetValue((map, ev, to), out var fl) ? fl : (int?)null;

    static IEnumerable<MissionDef> Phase1(GameData d) => d.Missions.Values.Where(m => m.Phase == 1).OrderBy(m => m.Id);

    // ------------------------------------------------------------------ 시험 퀘스트 기록

    sealed class SimBook : QuestRules.IQuestBook
    {
        public HashSet<int> Done = new(), Progress = new(), Ready = new();
        public bool IsDone(int quest) => Done.Contains(quest);
        public QuestState StateOf(int quest) => Progress.Contains(quest) ? QuestState.Progress : Ready.Contains(quest) ? QuestState.Ready : QuestState.None;
        public int ActiveCount => Progress.Count + Ready.Count;
        public bool HasTimed(GameData d) => false;
    }

    /// <summary>위치 집합에서 출구로 갈 수 있는 방 (닫힌 문은 지금 기록으로 판정)</summary>
    static HashSet<int> Closure(GameData d, MissionDef m, IEnumerable<int> from, List<MissionGateRules.Gate> gates, MissionGateRules.Member who)
    {
        var open = new Dictionary<(int, int), bool>();
        bool Allowed(int u, int t)
        {
            var g = gates.FirstOrDefault(x => x.From == u && x.To == t);
            if (g == null) return true;
            if (!open.TryGetValue((u, t), out var o)) open[(u, t)] = o = MissionGateRules.OpenReason(d, m, g, new[] { who }, 1) != null;
            return o;
        }
        var seen = new HashSet<int>(from);
        var st = new Stack<int>(seen);
        while (st.Count > 0)
        {
            int u = st.Pop();
            var here = m.MapOf(u);
            if (here == null) continue;
            foreach (var t in here.Exits.Values)
                if (m.MapOf(t) != null && d.MissionMapAssembled(t) && !seen.Contains(t) && Allowed(u, t)) { seen.Add(t); st.Push(t); }
        }
        return seen;
    }

    sealed class SimResult
    {
        /// <summary>(분류 문 · 구조 · 막힘 · 시험, 종류 #50 · #51 · 막힘 · 시험, 글)</summary>
        public readonly List<(string Cat, string Kind, string Text)> Items = new();
        public void Add(string cat, string kind, string text) { if (!Items.Contains((cat, kind, text))) Items.Add((cat, kind, text)); }
        public IEnumerable<string> Of(string cat, string? kind = null) => Items.Where(x => x.Cat == cat && (kind == null || x.Kind == kind)).Select(x => $"{x.Kind} {x.Text}");
        /// <summary>문 → 그 문이 열린 단계의 퀘스트</summary>
        public readonly Dictionary<(int, int), SortedSet<int>> OpenedBy = new();
    }

    /// <summary>원작 flag 0 이면서 닫는 문으로 고른 (출발, 도착) — 시뮬레이션 분류용 (고치기 전 시뮬레이션에서도 같은 문 집합으로 분류)</summary>
    static IEnumerable<(int, int)> GateKeys(GameData d, MissionDef m) => Gates(d, m).Select(g => (g.From, g.To));

    /// <summary>이 미션 줄기 퀘스트 중 다시 안 나오는 대상만으로 된 처치 · 드롭 목표 → 대상 방</summary>
    static Dictionary<int, HashSet<int>> OneShotTargets(GameData d, MissionDef m, List<QuestDef> story)
    {
        var res = new Dictionary<int, HashSet<int>>();
        foreach (var q in story)
            foreach (var o in q.Objectives)
            {
                if (o.Type != 1 && o.Type != 2 && o.Type != 11) continue;
                var sp = d.Spawns.Where(s => m.MapOf(s.MapId) != null && d.MissionMapAssembled(s.MapId) && d.Monsters.TryGetValue(s.MonsterId, out var md) && QuestRules.MonsterMatches(q, o.Code, md)).ToList();
                if (sp.Count == 0 || sp.Any(s => (s.Respawn ?? d.Monsters[s.MonsterId].Respawn) > 0f)) continue;
                if (!res.TryGetValue(q.Id, out var set)) res[q.Id] = set = new HashSet<int>();
                set.UnionWith(sp.Select(s => s.MapId));
            }
        return res;
    }

    static int EntryMap(GameData d, MissionDef m) =>
        d.MissionMapAssembled(m.StartMap) ? m.StartMap : m.IsDungeon ? m.Maps.Select(x => x.MapId).FirstOrDefault(d.MissionMapAssembled) : 0;

    /// <summary>첫 진행을 이야기 순서로 따라감. gates = null 이면 예전(문 없음 — 고치기 전) 그대로</summary>
    static SimResult Simulate(GameData d, MissionDef m, List<MissionGateRules.Gate>? gates)
    {
        var res = new SimResult();
        var gl = gates ?? new List<MissionGateRules.Gate>();
        var real = Gates(d, m);   // 분류 기준 (고치기 전 시뮬레이션도 같은 문으로 분류)
        int entry = EntryMap(d, m);
        if (entry == 0) return res;
        var story = MissionFlowRules.StoryOrder(d, m, 1);
        var oneShot = OneShotTargets(d, m, story);
        var book = new SimBook();
        foreach (var q in d.Quests.Values) if (!MissionGateRules.IsStory(m, q, 1)) book.Done.Add(q.Id);   // 미션 밖 선행은 끝냈다고 봄
        var who = new MissionGateRules.Member { Book = book, Level = m.Level };
        var pos = new HashSet<int> { entry };
        var accepted = new HashSet<int>();
        string W(int r) => $"{r}";

        // 닫는 문을 하나도 안 지나고 닿는 방 (원작 flag 1 출구 · 리메이크 규칙 출구만)
        var gateSet = new HashSet<(int, int)>(real.Select(g => (g.From, g.To)));
        HashSet<int> NoGate(IEnumerable<int> from) => MissionGateRules.ReachAll(d, m, from, gateSet);

        HashSet<int> Expand(string stage, QuestDef q)
        {
            var p = Closure(d, m, pos, gl, who);
            foreach (var g in gl)
                if (p.Contains(g.From) && MissionGateRules.OpenReason(d, m, g, new[] { who }, 1) != null)
                {
                    if (!res.OpenedBy.TryGetValue((g.From, g.To), out var s)) res.OpenedBy[(g.From, g.To)] = s = new SortedSet<int>();
                    s.Add(q.Id);
                }
            // #50: 다시 안 나오는 이야기 대상 방에 그 퀘스트를 받기 전에 들어갈 수 있으면.
            // 이미 받은 줄기 퀘스트도 같은 대상 방을 쓰면(322 · 326 유클라이 2 마리를 하나씩) 그 방은 지금 퀘스트 몫이라 뺌
            var used = new HashSet<int>(oneShot.Where(kv => accepted.Contains(kv.Key)).SelectMany(kv => kv.Value));
            var noGate = NoGate(pos);
            foreach (var (qid, rooms) in oneShot)
            {
                if (accepted.Contains(qid)) continue;
                foreach (var r in rooms.Where(x => p.Contains(x) && !used.Contains(x)))
                    res.Add(noGate.Contains(r) ? "구조" : "문", "#50", $"미션 {m.Id} {stage} 퀘스트 {q.Id}: 퀘스트 {qid} {d.Quests[qid].Title} 를 받기 전에 다시 안 나오는 대상 방 {r} 에 들어갈 수 있음{(noGate.Contains(r) ? " (닫는 문 없이 닿음 — 원작 flag 1 · 규칙 출구 길)" : "")}");
            }
            return p;
        }

        // need = 필요한 방 묶음들(각 묶음 중 하나에 닿으면 됨). 모든 위치에서 모든 묶음에 닿아야 함 (#51 갇힘 · 막힘).
        // 갇히는 방이 「이번 단계에 필요 없는 닫는 문」을 지나야만 가는 곳이면 문 탓(#51 시나리오), 필요한 문 · 닫지 않는 출구만으로 가는 곳이면 구조(규칙 출구 · 원작 flag 1 한쪽 길)
        void Check(string stage, QuestDef q, HashSet<int> p, List<List<int>> need)
        {
            foreach (var n in need)
            {
                if (n.Count == 0) continue;
                if (!n.Any(p.Contains)) { res.Add("막힘", "막힘", $"미션 {m.Id} {stage} 퀘스트 {q.Id} {q.Title}: 필요한 방 {string.Join(",", n)} 에 못 감"); continue; }
                var legitSkip = new HashSet<(int, int)>(real.Where(g => !g.Region.Overlaps(n)).Select(g => (g.From, g.To)));
                var legit = MissionGateRules.ReachAll(d, m, pos, legitSkip);
                foreach (var r in p)
                {
                    if (n.Contains(r)) continue;
                    var from = Closure(d, m, new[] { r }, gl, who);
                    if (!n.Any(from.Contains))
                        res.Add(legit.Contains(r) ? "구조" : "문", "#51", $"미션 {m.Id} {stage} 퀘스트 {q.Id} {q.Title}: 방 {W(r)} 에 들어가면 필요한 방 {string.Join(",", n)} 으로 못 돌아감");
                }
            }
        }

        HashSet<int> Flow(IEnumerable<int> at, QuestDef q, MissionFlowStage s)
        {
            var next = new HashSet<int>();
            foreach (var r in at)
            {
                int to = MissionFlowRules.MoveTarget(d, m, r, q, s);
                next.Add(to != 0 && d.MissionMapAssembled(to) ? to : r);
            }
            return next;
        }

        var remaining = new List<QuestDef>(story);
        while (remaining.Count > 0)
        {
            // 이야기 순서 중 지금 받을 수 있는 첫 퀘스트 (선행 · 갈래를 따라감)
            var q = remaining.FirstOrDefault(x => QuestRules.CanAccept(d, x, Math.Max(m.Level, x.ReqLevel), book) == QuestAcceptResult.Ok);
            if (q == null)
            {
                foreach (var x in remaining) res.Add("시험", "시험", $"미션 {m.Id}: 퀘스트 {x.Id} {x.Title} 는 이야기 순서로 받을 수 없음 ({QuestRules.CanAccept(d, x, Math.Max(m.Level, x.ReqLevel), book)})");
                break;
            }
            remaining.Remove(q);
            who.Level = Math.Max(m.Level, q.ReqLevel);
            if (q.EndLevel > 0 && who.Level > q.EndLevel) who.Level = q.EndLevel;
            // 받기 전
            var p = Expand("받기 전", q);
            int ap = MissionGateRules.AcceptPlace(d, q);
            bool apIn = ap != 0 && m.MapOf(ap) != null && d.MissionMapAssembled(ap);
            if (apIn) Check("받기 전", q, p, new List<List<int>> { new() { ap } });
            if (QuestRules.CanAccept(d, q, who.Level, book) != QuestAcceptResult.Ok)
            {
                res.Add("시험", "시험", $"미션 {m.Id}: 퀘스트 {q.Id} 받을 수 없음 ({QuestRules.CanAccept(d, q, who.Level, book)})");
                continue;
            }
            accepted.Add(q.Id);
            book.Progress.Add(q.Id);
            pos = Flow(apIn ? new[] { ap } : p, q, MissionFlowStage.Accepted);
            // 진행 중
            p = Expand("진행", q);
            var objRooms = q.Objectives.Select(o => MissionGateRules.ObjectiveRooms(d, m, q, o)).Where(x => x.Count > 0).ToList();
            Check("진행", q, p, objRooms);
            var done = new HashSet<int>(objRooms.SelectMany(x => x).Where(p.Contains));
            book.Progress.Remove(q.Id);
            bool phoneOrAuto = q.FinishPhone || q.FinishAuto;
            book.Ready.Add(q.Id);
            pos = Flow(done.Count > 0 ? done : p, q, MissionFlowStage.Achieved);
            if (!phoneOrAuto)
            {
                p = Expand("보고 전", q);
                int rp = MissionGateRules.ReportPlace(d, q);
                bool rpIn = rp != 0 && m.MapOf(rp) != null && d.MissionMapAssembled(rp);
                if (rpIn) Check("보고 전", q, p, new List<List<int>> { new() { rp } });
                pos = rpIn ? new HashSet<int> { rp } : p;
            }
            book.Ready.Remove(q.Id);
            book.Done.Add(q.Id);
            if (q.Id == m.OkQuest) break;   // 클리어
            pos = Flow(pos, q, MissionFlowStage.Completed);
        }
        return res;
    }

    static List<MissionGateRules.Gate> Gates(GameData d, MissionDef m) => MissionGateRules.Compute(d, m, RouteFlag, 1);

    static string KindText(MissionGateRules.Gate g) => g.Kind switch
    {
        MissionGateRules.GateKind.NoReturn => g.Exitless ? "가 · 출구 없는 방" : "가 · 돌아올 수 없음",
        MissionGateRules.GateKind.OneShot => "나 · 다시 안 나오는 대상",
        _ => "다 · 규칙 출구",
    };

    [Fact]
    public void Gate_table_and_first_run_has_no_trap_no_skip_no_block()
    {
        var d = Load();
        var errors = new List<string>();
        var residual = new List<string>();
        var sb = new StringBuilder();
        sb.AppendLine("| 미션 | 문 | 종류 | 문 너머 구역 | 다시 안 나오는 대상 방 | 여는 줄기 퀘스트 (첫 진행 단계) |");
        sb.AppendLine("|---|---|---|---|---|---|");
        int gateCount = 0, missions = 0, b50 = 0, b51 = 0, a50 = 0, a51 = 0, newBlock = 0, resBefore = 0;
        foreach (var m in Phase1(d))
        {
            missions++;
            var gates = Gates(d, m);
            gateCount += gates.Count;
            var before = Simulate(d, m, null);
            var after = Simulate(d, m, gates);
            b50 += before.Of("문", "#50").Count(); b51 += before.Of("문", "#51").Count();
            a50 += after.Of("문", "#50").Count(); a51 += after.Of("문", "#51").Count();
            errors.AddRange(after.Of("문"));
            // 막힘: 문 때문에 새로 생긴 것만 (고치기 전에도 있던 막힘 = 시뮬레이션이 못 따라가는 흐름 · 기존 구조 → 잔여로 보고)
            var oldBlock = new HashSet<string>(before.Of("막힘"));
            foreach (var bl in after.Of("막힘")) { if (oldBlock.Contains(bl)) residual.Add("(고치기 전에도) " + bl); else { errors.Add(bl); newBlock++; } }
            errors.AddRange(after.Of("시험").Where(x => !before.Of("시험").Contains(x)));
            residual.AddRange(after.Of("시험").Where(x => before.Of("시험").Contains(x)).Select(x => "(고치기 전에도) " + x));
            // 구조 잔여(닫지 않는 출구 — 원작 flag 1 · 리메이크 규칙 출구 — 로 생기는 한쪽 길): 문 때문에 늘면 안 됨
            var oldStruct = new HashSet<string>(before.Of("구조"));
            resBefore += oldStruct.Count;
            foreach (var s in after.Of("구조")) { if (oldStruct.Contains(s)) residual.Add(s); else errors.Add("문 때문에 새로 생긴 구조 문제: " + s); }
            foreach (var g in gates)
            {
                after.OpenedBy.TryGetValue((g.From, g.To), out var by);
                sb.AppendLine($"| {m.Id} | {g.From} → {g.To} | {KindText(g)} | {string.Join(" · ", g.Region.OrderBy(x => x))} | {(g.OneShotRooms.Count > 0 ? string.Join(" · ", g.OneShotRooms.OrderBy(x => x)) : "—")} | {(by is { Count: > 0 } ? string.Join(" · ", by) : "없음 (다시 돌기만)")} |");
            }
        }
        _out.WriteLine(sb.ToString());
        _out.WriteLine($"1차 미션 {missions}개 · 닫힌 문 {gateCount}개");
        _out.WriteLine($"문 시나리오 고치기 전: #50 {b50}건 · #51 {b51}건 → 고친 뒤: #50 {a50}건 · #51 {a51}건 · 문 때문에 새로 생긴 막힘 {newBlock}건");
        _out.WriteLine($"잔여(닫지 않는 출구 구조 · 고치기 전에도 있던 것) {residual.Count}건 (고치기 전 구조 {resBefore}건)");
        foreach (var r in residual) _out.WriteLine("잔여 " + r);
        foreach (var e in errors.Distinct()) _out.WriteLine("문제 " + e);
        Assert.True(errors.Count == 0, string.Join("\n", errors.Distinct().Take(80)));
    }

    /// <summary>고치기 전(문 없음)에는 이슈의 실제 사례가 시나리오로 잡혀야 함 — 검사기가 제대로 보는지</summary>
    [Fact]
    public void Simulator_catches_reported_cases_without_gates()
    {
        var d = Load();
        var m2 = Simulate(d, d.Missions[2], null).Of("문").ToList();
        Assert.Contains(m2, e => e.StartsWith("#50") && e.Contains("퀘스트 32 "));   // 모스키 (보스) 먼저 처치 → 클리어 건너뛰기 (DB 캐릭터 9)
        Assert.Contains(m2, e => e.StartsWith("#51"));                              // 20135 쪽에 먼저 가면 못 돌아옴
        var m8 = Simulate(d, d.Missions[8], null).Of("문").ToList();
        Assert.Contains(m8, e => e.StartsWith("#51") && e.Contains("방 1014 "));     // 1014 갇힘
    }

    /// <summary>F-30 (게시판 #107 · #108): 미궁 홍염 804 달성 → 보고 비샤포 10021016 은 10020003 (보스 방 문 2001 칸 안)</summary>
    [Fact]
    public void Labyrinth1002_report_804_reachable_and_boss_door_closed()
    {
        var d = Load();
        var m = d.Missions[1002];
        var gates = Gates(d, m);
        foreach (var g in gates) _out.WriteLine($"문 {g.From} → {g.To} {KindText(g)} 너머 {string.Join(",", g.Region)}");
        var book = new SimBook();
        foreach (var q in d.Quests.Values) if (!MissionGateRules.IsStory(m, q, 1)) book.Done.Add(q.Id);
        book.Done.Add(803);
        book.Ready.Add(804);   // 804 달성 · 보고 대기
        var who = new MissionGateRules.Member { Book = book, Level = 17 };
        foreach (var g in gates) _out.WriteLine($"  804 달성: {g.From} → {g.To} = {MissionGateRules.OpenReason(d, m, g, new[] { who }, 1) ?? "닫힘"}");
        var reach = Closure(d, m, new[] { m.StartMap }, gates, who);
        _out.WriteLine("804 달성 때 닿는 방: " + string.Join(",", reach.OrderBy(x => x)));
        Assert.Contains(10020003, reach);   // 보고 비샤포 방에 갈 수 있어야
        var boss = gates.SingleOrDefault(x => x.From == 10020003 && x.To == 10020004);
        Assert.NotNull(boss);               // 비샤포가 보스 방 문 칸 안 → 보고 전엔 닫혀 있어야 D 가 대화로
        Assert.Null(MissionGateRules.OpenReason(d, m, boss!, new[] { who }, 1));
    }

    /// <summary>F-03 (게시판 #88 · #91): 미궁 1014 · 1015 — 1번 퀘스트(831 · 834) 중엔 보스 방(915, 출구 없음 · 2번 퀘스트 보스) 문이 닫혀 있어야</summary>
    [Theory]
    [InlineData(1014, 830, 831, 832, 10140918, 10140915)]
    [InlineData(1015, 833, 834, 835, 10150918, 10150915)]
    public void Labyrinth_boss_room_closed_during_first_quest(int mission, int start, int q1, int q2, int entry, int bossRoom)
    {
        var d = Load();
        var m = d.Missions[mission];
        var gates = Gates(d, m);
        foreach (var g in gates) _out.WriteLine($"문 {g.From} → {g.To} {KindText(g)} 너머 {string.Join(",", g.Region)} 대상방 {string.Join(",", g.OneShotRooms)}");
        var gate = gates.SingleOrDefault(x => x.From == entry && x.To == bossRoom);
        Assert.NotNull(gate);
        var book = new SimBook();
        foreach (var q in d.Quests.Values) if (!MissionGateRules.IsStory(m, q, 1)) book.Done.Add(q.Id);
        book.Done.Add(start);
        book.Progress.Add(q1);
        var who = new MissionGateRules.Member { Book = book, Level = 45 };
        var r1 = MissionGateRules.OpenReason(d, m, gate!, new[] { who }, 1);
        _out.WriteLine($"{q1} 진행 중: {r1 ?? "닫힘"}");
        Assert.Null(r1);
        book.Progress.Remove(q1); book.Done.Add(q1); book.Progress.Add(q2);
        var r2 = MissionGateRules.OpenReason(d, m, gate!, new[] { who }, 1);
        _out.WriteLine($"{q2} 진행 중: {r2 ?? "닫힘"}");
        Assert.NotNull(r2);
    }

    /// <summary>F-07 (게시판 #86): 미션 6 승강장 → 지옥객실(1011) 문 — 118 · 119 중엔 닫힘(목표가 승강장), 120(하이잭 삼형제 = 1011) 받으면 열림</summary>
    [Fact]
    public void Mission6_subway_car_door_opens_for_120()
    {
        var d = Load();
        var m = d.Missions[6];
        var gates = Gates(d, m);
        foreach (var x in gates) _out.WriteLine($"문 {x.From} → {x.To} {KindText(x)}");
        var g = gates.SingleOrDefault(x => x.From == 60103 && x.To == 1011);
        Assert.NotNull(g);
        var book = new SimBook();
        foreach (var q in d.Quests.Values) if (!MissionGateRules.IsStory(m, q, 1)) book.Done.Add(q.Id);
        foreach (var q in new[] { 112, 113, 114, 115, 116, 117 }) book.Done.Add(q);
        var who = new MissionGateRules.Member { Book = book, Level = 15 };
        foreach (var (q, st) in new[] { (118, "P"), (118, "R"), (119, "P"), (119, "R"), (120, "P") })
        {
            book.Progress.Clear(); book.Ready.Clear();
            if (q > 118) book.Done.Add(118);
            if (q > 119) book.Done.Add(119);
            (st == "P" ? book.Progress : book.Ready).Add(q);
            _out.WriteLine($"{q} {(st == "P" ? "진행" : "달성")}: {MissionGateRules.OpenReason(d, m, g!, new[] { who }, 1) ?? "닫힘"}");
        }
        book.Progress.Clear(); book.Progress.Add(120);
        Assert.NotNull(MissionGateRules.OpenReason(d, m, g!, new[] { who }, 1));
    }

    /// <summary>F-06 (게시판 #80): 미션 11 통제구역 문(110011 → 110014, 원작 flag 0 · 너머 빈 방)은 첫 진행에서 닫힘 — 퀘스트 228 「쳇, 열리지 않잖아」</summary>
    [Fact]
    public void Mission11_control_zone_door_closed_on_first_run()
    {
        var d = Load();
        var m = d.Missions[11];
        var g = Gates(d, m).SingleOrDefault(x => x.From == 110011 && x.To == 110014);
        Assert.NotNull(g);
        var book = new SimBook();
        foreach (var q in d.Quests.Values) if (!MissionGateRules.IsStory(m, q, 1)) book.Done.Add(q.Id);
        book.Progress.Add(228);
        Assert.Null(MissionGateRules.OpenReason(d, m, g!, new[] { new MissionGateRules.Member { Book = book, Level = 25 } }, 1));
    }

    [Fact]
    public void Mission8_gate_to_1014_closed_until_quest_and_open_on_replay()
    {
        var d = Load();
        var m = d.Missions[8];
        var gates = Gates(d, m);
        var g = gates.Single(x => x.From == 80103 && x.To == 80109);
        Assert.True(g.NoReturn);
        var book = new SimBook();
        foreach (var q in d.Quests.Values) if (!MissionGateRules.IsStory(m, q, 1)) book.Done.Add(q.Id);
        var who = new MissionGateRules.Member { Book = book, Level = 30 };
        Assert.Null(MissionGateRules.OpenReason(d, m, g, new[] { who }, 1));   // 처음 = 닫힘
        // 다시 돌기 = 전원 클리어 → 열림
        var cleared = new SimBook();
        foreach (var q in d.Quests.Values) cleared.Done.Add(q.Id);
        Assert.NotNull(MissionGateRules.OpenReason(d, m, g, new[] { new MissionGateRules.Member { Book = cleared, Level = 30 } }, 1));
        // 파티에 첫 진행인 사람이 있으면 클리어한 사람만으로는 안 열림
        Assert.Null(MissionGateRules.OpenReason(d, m, g, new[] { new MissionGateRules.Member { Book = cleared, Level = 30 }, who }, 1));
    }
}
