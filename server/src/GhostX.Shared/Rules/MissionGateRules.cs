using System;
using System.Collections.Generic;
using System.Linq;
using GhostX.Shared.Data;
using GhostX.Shared.Net;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 미션 방의 원작 「닫힌 문」 (GitHub #50 · #51, 2026-12-03 — 이슈 추천안 적용).
    /// 원작(확인 — 04-포털_맵_표지.md §7-1, 중국판 hmzy.exe): route flag 0 출구는 처음엔 닫혀 있고(표지 · 「D 들어간다」 안내 · 이동 패킷 모두 없음)
    ///   서버 패킷(0x585110: 도착 맵 · 상태 → 0x492030 → 0x6d1280)이 그 캐릭터에게 열어 줘야 쓸 수 있음. 미션 방도 같은 엔진 규칙
    ///   (영상 k7JwK2qLNXw 미궁 10010001 → 10010002 · 10010003 → 10010004 flag 0 문에 화살표 = 퀘스트 중이라 서버가 연 것, §7-1).
    /// 리메이크는 미션 방 출구를 늘 열어 둬서(RouteGateRules 는 마을 · 필드만)
    ///   #50 이야기 도중 보스 방에 먼저 들어가 클리어 보스 · 다시 안 나오는 이야기 대상을 미리 잡음 (클리어 건너뛰기 · 퀘스트 불가),
    ///   #51 되돌아오는 출구 없는 구역에 먼저 들어가 앞 퀘스트 방으로 못 돌아감 (미션 8 80109 → 1014 갇힘).
    /// 닫는 문 (데이터로 계산 — 미션별 하드코딩 없음, Shared 테스트 Issue50And51MissionGateTests 가 전수 검사):
    ///   미션 안 두 조립된 방 사이 출구 중 원작 route 가 flag 0 인 것(walk json exits[].route.flag — 원작 list_minimap_cfg) 가운데
    ///   (가) 돌아오는 길이 없는 문 — 도착 방에서 출구로 출발 방에 못 돌아옴(출구 없는 보스 방 포함) — #51 · #50 보스 방
    ///   (나) 돌아올 수 있어도 문 너머 구역(시작 방에서 이 문을 닫으면 못 가게 되는 방)에 다시 안 나오는(respawn 0) 이야기 대상이 있는 문 — #50 (190212 → 190236 등)
    ///   (다) route 가 없는 리메이크 규칙 출구(gen_missions.py rule_exits, C2 — 원작에 없는 길) 중 위 문들을 닫으면 막다른 곳이 되는 것만
    ///        (미션 15 150196 → 150197, 미궁 1001 10010002 → 10010003: 너머 출구가 닫는 문뿐). 나머지 규칙 출구는 그대로 열림.
    ///   이쪽을 빼고 너머가 비는 문(열 근거가 생길 수 없음)은 닫지 않음.
    /// 여는 조건 (**추정** — 원작 서버 값 없음. 마을 문 RouteGateRules ①②③ 과 같은 뜻, 04 문서 §7-2 · §7-4 · §7-6):
    ///   이 미션 줄기 퀘스트(missioncode = 미션)만 봄 — 미션퀘 · 히든은 첫 진행 순서를 앞지르지 않게 안 봄(다시 돌기는 전부 열림).
    ///   ① 진행 중 퀘스트의 아직 안 끝난 목표 한 칸(처치 · 드롭 · 맵 처치 · 조사 · NPC 대화)이 이 문을 지나지 않고는 못 하는 것 — 그 목표 방이 문 너머 구역에만 있음
    ///      (이쪽에서도 되는 목표는 문을 여는 근거가 아님 — 미션 3 샛바라무 같은 여러 방 몬스터로 일찍 들어가 갇히지 않게, #49 면제 규칙과 같은 생각)
    ///      단 다른 문 너머에서도 되는 목표는 아직 안 받은 줄기 퀘스트의 다시 안 나오는 대상이 바로 너머에 있는 문을 열지 않음(미궁 보스 갈래)
    ///   ② 지금 받을 수 있는(CanAccept · 콘텐츠 단계) 줄기 퀘스트 중 「다음 차례」(시작 퀘스트 · 끝낸 줄기 퀘스트의 다음 · 곁가지)의
    ///      받는 자리(휴대폰 = activate_map · 아직 전화 안 옴 / NPC = 수락 NPC 방)가 문 너머 구역
    ///   ③ 달성(보고 전) 줄기 퀘스트의 보고 NPC 방(휴대폰 · 자동 보고 제외)이 문 너머 구역
    ///   붙잡기: 돌아올 수 없는 문은 이쪽에서만 할 일(다음 차례 퀘스트 받기 · 이쪽 목표 · 이쪽 보고)이 남은 사람이 있으면 ①②③ 이 있어도 닫아 둠 (HoldHere)
    ///   다시 돌기: 진행 안 사람이 모두 이 미션을 클리어했으면(클리어 퀘스트 완료 기록) 전부 열림. 파티에 첫 진행인 사람이 있으면 클리어한 사람의 퀘스트(다시 받은 클리어 퀘스트 등)는 근거로 안 씀.
    ///   미션 흐름 이동(MissionFlowRules MoveTarget · ArrivalTarget · 다시 돌기 ReplayMove · [BOSS] 입장)은 문과 상관없이 그대로 옮김.
    /// 판정은 서버(GameWorld.MissionGate)만 하고 지금 방의 닫힌 문을 클라에 보냄(S2C_MissionGates — 원작 0x585110 처럼 서버가 알려 줌).
    /// 닫힌 문은 원작처럼 표지 · 안내 · 이동 없음 (클라 TownController.Exits · PortalMarkers). 근거 · 문 목록 01.Rebuild/03.원작_동작_분석/04-포털_맵_표지.md §9
    /// </summary>
    public static class MissionGateRules
    {
        /// <summary>닫는 문 종류</summary>
        public enum GateKind
        {
            /// <summary>(가) 원작 flag 0 · 돌아오는 길 없음 (출구 없는 보스 방 포함)</summary>
            NoReturn,
            /// <summary>(나) 원작 flag 0 · 돌아올 수 있지만 너머에 다시 안 나오는 이야기 대상</summary>
            OneShot,
            /// <summary>(다) 리메이크 규칙 출구가 위 문을 닫으면 돌아올 수 없는 곳으로 들어감</summary>
            RuleExit,
        }

        /// <summary>미션 방 닫힌 문 하나</summary>
        public sealed class Gate
        {
            public int MissionId, From, To;
            public GateKind Kind;
            /// <summary>문 너머 구역 중 도착 방에서 다른 닫는 문을 안 지나고 닿는 방</summary>
            public HashSet<int> Direct = new HashSet<int>();
            /// <summary>(가) 도착 방에서 출구로 출발 방에 돌아올 수 없음</summary>
            public bool NoReturn;
            /// <summary>도착 방에 출구가 하나도 없음 (보스 방 등)</summary>
            public bool Exitless;
            /// <summary>문 너머 구역 (도착 방 포함). (가) = 도착 방에서 닿는 방 − 출발 방에서 이 문 없이 닿는 방, (나) = 시작 방에서 이 문을 닫으면 못 가는 방</summary>
            public HashSet<int> Region = new HashSet<int>();
            /// <summary>출발 방에서 이 문을 지나지 않고 닿는 방 (① 「이쪽에서도 되는 목표」 판정)</summary>
            public HashSet<int> Outside = new HashSet<int>();
            /// <summary>문 너머 구역 안 다시 안 나오는 이야기 대상(줄기 퀘스트 처치 · 드롭 목표, respawn 0) 방</summary>
            public HashSet<int> OneShotRooms = new HashSet<int>();
            /// <summary>F-06: 너머가 빈 방(몬스터 배치 · 미션 NPC 없음)뿐이라 닫는 원작 flag 0 문 — 아래 정리에서 대상 없음으로 빼지 않음</summary>
            public bool EmptyBeyond;
        }

        /// <summary>판정에 넘기는 진행 안 한 사람 (서버 Player 에서 채움, 테스트는 시험 기록)</summary>
        public sealed class Member
        {
            public QuestRules.IQuestBook Book = null!;
            public int Level;
            /// <summary>전화가 이미 온 퀘스트 (② 휴대폰 받는 자리)</summary>
            public ICollection<int>? Offered;
            /// <summary>진행 중 퀘스트의 목표 칸별 수 (없으면 모든 목표를 아직 안 끝난 것으로 봄)</summary>
            public Func<int, byte[]?>? Counts;
        }

        /// <summary>
        /// 그 미션의 닫힌 문 전부. isFlag0Route(맵, event, 도착 맵) = 그 출구의 원작 route 가 그 도착 맵을 가리키고 flag 0 인지
        /// (서버 = walk json route — GxData.ParseWalk RouteFlag, 테스트 = 같은 walk json). phase = 콘텐츠 단계 (이야기 대상 퀘스트 범위)
        /// </summary>
        public static List<Gate> Compute(GameData d, MissionDef m, Func<int, int, int, int?> routeFlag, int phase)
        {
            var list = new List<Gate>();
            if (m.Maps.Count == 0) return list;
            var oneShot = OneShotRooms(d, m, phase);
            // 걸어 들어오는 뿌리 = 시작 방 + 흐름 이동으로만 가는 끊긴 구역 입구(mission_maps link 「연결 없음」 — MissionFlowRules.EntryFor)
            var roots = new List<int> { m.StartMap };
            roots.AddRange(m.Maps.Where(x => x.Link == "연결 없음").Select(x => x.MapId));
            var fromRoots = ReachAll(d, m, roots, null);
            foreach (var (from, to) in Edges(d, m))
            {
                var here = m.MapOf(from)!;
                bool flag0 = false;
                foreach (var kv in here.Exits)
                    if (kv.Value == to && routeFlag(from, kv.Key, to) == 0) { flag0 = true; break; }
                if (!flag0) continue;
                var g = new Gate { MissionId = m.Id, From = from, To = to, Kind = GateKind.NoReturn, Exitless = m.MapOf(to)!.Exits.Count == 0 };
                g.NoReturn = !Reach(d, m, to, 0, 0).Contains(from);
                if (g.NoReturn) g.Region = Beyond(d, m, from, to);
                else
                {
                    // (나) 문 너머 = 뿌리들에서 이 문을 닫으면 못 가게 되는 방 (돌아오는 문 20133 → 20132 같은 것은 구역이 비어 안 닫음)
                    g.Kind = GateKind.OneShot;
                    g.Region = new HashSet<int>(fromRoots);
                    g.Region.ExceptWith(ReachAll(d, m, roots, new HashSet<(int, int)> { (from, to) }));
                }
                g.OneShotRooms = new HashSet<int>(g.Region.Where(oneShot.Contains));
                // F-06 (게시판 #80, 12-05): 너머가 빈 방(몬스터 배치 · 미션 NPC 없음)뿐인 원작 flag 0 문도 닫음 — 미션 11 110011 → 110014 통제구역은
                //   퀘스트 228 「통제구역 입구를 열어본다」 완료 대사가 「쳇, 열리지 않잖아」(원작에서 닫힌 문). 할 것이 있는 방 쪽 문은 예전대로(넓히면 문 +38)
                bool emptyBeyond = g.Region.Count > 0 && g.Region.All(r => !d.Spawns.Any(s => s.MapId == r) && !d.MissionNpcs.Values.Any(n => n.MapId == r));
                g.EmptyBeyond = emptyBeyond && !g.NoReturn && g.OneShotRooms.Count == 0;
                if (g.NoReturn || g.OneShotRooms.Count > 0 || emptyBeyond) list.Add(g);
            }
            // (다) 리메이크 규칙 출구(원작 route 없음 — C2 rule_exits)가 위 문들을 닫으면 돌아올 수 없는 곳으로 들어가는 것 (미션 15 150196 → 150197:
            //     150197 의 출구는 flag 0 문 150197 → 150198 뿐 — 원작엔 150196 → 150197 문 자체가 없어 서버가 옮겼을 곳). 닫은 문 때문에 새로 생기는 갇힘만 — 원래부터 한쪽 길인 규칙 출구는 그대로
            bool grew = true;
            while (grew)
            {
                grew = false;
                var closed = new HashSet<(int, int)>(list.Select(x => (x.From, x.To)));
                foreach (var (from, to) in Edges(d, m))
                {
                    if (closed.Contains((from, to))) continue;
                    var here = m.MapOf(from)!;
                    if (here.Exits.Any(kv => kv.Value == to && routeFlag(from, kv.Key, to) != null)) continue;   // 원작 route 가 있는 출구(flag 1 = 원작도 열림)
                    if (!Reach(d, m, to, 0, 0).Contains(from))
                    {
                        // 원래부터 한쪽 길(구조 — 이번 범위 아님)은 그대로. 단 그 너머 길이 닫는 문으로 이어지면(미궁 1001 10010002 → 10010003: 10010003 의 출구는 flag 0 보스 방 문뿐)
                        // 문을 닫아 생기는 막다른 곳이라 같이 닫음 — 목표를 다 하고(보고 NPC 가 너머면 ③) 넘어가게
                        var after = ReachAll(d, m, new[] { to }, null);
                        if (!list.Any(x => after.Contains(x.From))) continue;
                    }
                    else if (ReachAll(d, m, new[] { to }, closed).Contains(from)) continue;   // 문을 닫아도 돌아옴
                    var g = new Gate { MissionId = m.Id, From = from, To = to, Kind = GateKind.RuleExit, NoReturn = true, Exitless = m.MapOf(to)!.Exits.Count == 0 };
                    // 너머 = 도착 방에서 닿는 방(다른 문은 열린 셈) − 닫는 문들을 닫은 채 출발 방에서 (이 출구 없이) 닿는 방
                    g.Region = ReachAll(d, m, new[] { to }, null);
                    g.Region.ExceptWith(ReachAll(d, m, new[] { from }, new HashSet<(int, int)>(closed) { (from, to) }));
                    if (g.Region.Count == 0) continue;
                    g.OneShotRooms = new HashSet<int>(g.Region.Where(oneShot.Contains));
                    list.Add(g);
                    grew = true;
                    break;
                }
            }
            // 「이쪽」 = 출발 방에서 닫는 문을 하나도 지나지 않고 닿는 방 (다른 닫는 문 너머도 이쪽이 아님 — 미궁 1003 처럼 갈래 두 문이 같은 목표를 나눠 가질 때 둘 다 닫히지 않게)
            // 「바로 너머」 = 도착 방에서 닫는 문을 안 지나고 닿는 구역 (① 다른 문 너머에서도 되는 목표가 아직 안 받은 퀘스트의 다시 안 나오는 대상 방을 바로 열지 않게)
            // 이쪽을 빼고 너머가 비는 문(너머가 전부 다른 길로 닿는 곳)은 열 근거가 생길 수 없어 영영 닫힘 — 닫지 않음(빼고 다시 계산)
            var baseRegion = list.ToDictionary(x => (x.From, x.To), x => new HashSet<int>(x.Region));
            while (true)
            {
                var skip = new HashSet<(int, int)>(list.Select(x => (x.From, x.To)));
                foreach (var g in list)
                {
                    g.Outside = ReachAll(d, m, new[] { g.From }, skip);
                    g.Region = new HashSet<int>(baseRegion[(g.From, g.To)]);
                    g.Region.ExceptWith(g.Outside);
                    g.OneShotRooms = new HashSet<int>(g.Region.Where(oneShot.Contains));
                    g.Direct = ReachAll(d, m, new[] { g.To }, skip);
                    g.Direct.IntersectWith(g.Region);
                }
                if (list.RemoveAll(x => x.Region.Count == 0 || (x.Kind == GateKind.OneShot && x.OneShotRooms.Count == 0 && !x.EmptyBeyond)) == 0) break;
            }
            return list;
        }

        /// <summary>조립된 같은 미션 방 사이 출구 (출발, 도착) — 같은 도착 방으로 가는 event 가 여럿이어도 하나</summary>
        static IEnumerable<(int From, int To)> Edges(GameData d, MissionDef m)
        {
            foreach (var here in m.Maps)
            {
                if (!d.MissionMapAssembled(here.MapId)) continue;
                foreach (int to in here.Exits.Values.Distinct().ToList())
                    if (to != here.MapId && m.MapOf(to) != null && d.MissionMapAssembled(to)) yield return (here.MapId, to);
            }
        }

        /// <summary>돌아올 수 없는 문 너머 = 도착 방에서 닿는 방 − 출발 방에서 이 문 없이 닿는 방</summary>
        static HashSet<int> Beyond(GameData d, MissionDef m, int from, int to)
        {
            var r = Reach(d, m, to, from, to);
            r.ExceptWith(Reach(d, m, from, from, to));
            return r;
        }

        /// <summary>여러 방에서 출구로 닿는 조립된 같은 미션 방. skip 의 (출발, 도착) 출구는 안 씀</summary>
        public static HashSet<int> ReachAll(GameData d, MissionDef m, IEnumerable<int> from, ICollection<(int, int)>? skip)
        {
            var seen = new HashSet<int>(from.Where(x => m.MapOf(x) != null && d.MissionMapAssembled(x)));
            var stack = new Stack<int>(seen);
            while (stack.Count > 0)
            {
                int u = stack.Pop();
                var here = m.MapOf(u);
                if (here == null) continue;
                foreach (var t in here.Exits.Values)
                {
                    if (skip != null && skip.Contains((u, t))) continue;
                    if (m.MapOf(t) != null && d.MissionMapAssembled(t) && seen.Add(t)) stack.Push(t);
                }
            }
            return seen;
        }

        /// <summary>조립된 같은 미션 방만 따라 출구로 닿는 방 (from 포함). skipFrom → skipTo 출구(같은 도착 방으로 가는 event 전부)는 안 씀</summary>
        public static HashSet<int> Reach(GameData d, MissionDef m, int from, int skipFrom, int skipTo)
        {
            var seen = new HashSet<int> { from };
            var stack = new Stack<int>();
            stack.Push(from);
            while (stack.Count > 0)
            {
                int u = stack.Pop();
                var here = m.MapOf(u);
                if (here == null) continue;
                foreach (var t in here.Exits.Values)
                {
                    if (u == skipFrom && t == skipTo) continue;
                    if (m.MapOf(t) != null && d.MissionMapAssembled(t) && seen.Add(t)) stack.Push(t);
                }
            }
            return seen;
        }

        /// <summary>이 미션 줄기 퀘스트인지 (missioncode = 미션 · 콘텐츠 단계까지)</summary>
        public static bool IsStory(MissionDef m, QuestDef q, int phase) => q.Mission == m.Id && q.Phase <= phase;

        /// <summary>
        /// 다시 안 나오는 이야기 대상이 있는 방: 줄기 퀘스트 처치 · 드롭 목표(1 · 2 · 11) 몬스터의 배치 중 다시 나오지 않는 것(spawns respawn, 빈 칸이면 monsters respawn = 0)이 있는 조립된 미션 방
        /// </summary>
        public static HashSet<int> OneShotRooms(GameData d, MissionDef m, int phase) =>
            new HashSet<int>(OneShotTargets(d, m, phase).Values.SelectMany(x => x));

        /// <summary>
        /// 줄기 퀘스트 → 다시 안 나오는 대상 방: 처치 · 드롭 목표(1 · 2 · 11) 중 이 미션 안 배치가 모두 다시 안 나오는(spawns respawn, 빈 칸이면 monsters respawn = 0) 목표의 배치 방
        /// (한 번 잡으면 그 진행에서 다시 못 하는 목표 — 받기 전에 잡으면 그 퀘스트 불가, #50)
        /// </summary>
        public static Dictionary<int, HashSet<int>> OneShotTargets(GameData d, MissionDef m, int phase)
        {
            var res = new Dictionary<int, HashSet<int>>();
            foreach (var q in d.Quests.Values)
            {
                if (!IsStory(m, q, phase)) continue;
                foreach (var o in q.Objectives)
                {
                    var rooms = OneShotRoomsOf(d, m, q, o);
                    if (rooms.Count == 0) continue;
                    if (!res.TryGetValue(q.Id, out var set)) res[q.Id] = set = new HashSet<int>();
                    set.UnionWith(rooms);
                }
            }
            return res;
        }

        /// <summary>목표 한 칸이 다시 안 나오는 대상뿐이면 그 배치 방, 아니면 빈 것</summary>
        static HashSet<int> OneShotRoomsOf(GameData d, MissionDef m, QuestDef q, QuestObjectiveDef o)
        {
            var set = new HashSet<int>();
            if (o.Type != 1 && o.Type != 2 && o.Type != 11) return set;
            foreach (var s in d.Spawns)
            {
                if (m.MapOf(s.MapId) == null || !d.MissionMapAssembled(s.MapId) || !d.Monsters.TryGetValue(s.MonsterId, out var md) || !QuestRules.MonsterMatches(q, o.Code, md)) continue;
                float re = s.Respawn ?? md.Respawn;
                // 긴 리스폰(OneShotRespawnSeconds 이상)은 출구 없는 방(먼저 잡으면 갇히는 곳)일 때만 다시 안 나오는 것으로 봄 — 넓히면 미션 28 등 문 구조가 바뀜(Gate_table 테스트)
                bool longInDeadEnd = re >= OneShotRespawnSeconds && m.MapOf(s.MapId)!.Exits.Count == 0;
                if (re > 0f && !longInDeadEnd) return new HashSet<int>();
                set.Add(s.MapId);
            }
            return set;
        }

        /// <summary>
        /// F-03 (게시판 #88 · #91, 12-05): 이 값(초) 이상 리스폰은 한 진행 안에서 다시 안 나오는 것으로 봄 — 원작 미궁 1014 · 1015 보스 배치는 respawn 10000(약 2.8시간)이라
        /// 「다시 나옴」으로 세어 1번 퀘스트(831 · 834) 중 보스 방 문이 열렸고, 먼저 잡으면 2번 퀘스트 보스가 없어 출구 없는 방에 갇혔음
        /// </summary>
        public const float OneShotRespawnSeconds = 3600f;

        /// <summary>목표 한 칸이 필요로 하는 조립된 같은 미션 방 (MissionFlowRules 와 같은 판정)</summary>
        public static List<int> ObjectiveRooms(GameData d, MissionDef m, QuestDef q, QuestObjectiveDef o)
        {
            var list = new List<int>();
            MissionFlowRules.ObjectiveRooms(d, m, q, o, list);
            return list.Where(x => x != 0 && m.MapOf(x) != null && d.MissionMapAssembled(x)).Distinct().ToList();
        }

        /// <summary>받는 자리: 휴대폰 = activate_map, NPC = 수락 NPC 방 (미션 NPC 표 우선). 모르면 0</summary>
        public static int AcceptPlace(GameData d, QuestDef q) => q.AcceptPhone ? q.ActivateMap : q.AcceptNpc > 0 ? MissionFlowRules.NpcMap(d, q.AcceptNpc) : 0;

        /// <summary>보고 NPC 방 (휴대폰 · 자동 보고 = 0)</summary>
        public static int ReportPlace(GameData d, QuestDef q) => q.FinishPhone || q.FinishAuto || q.FinishNpc <= 0 ? 0 : MissionFlowRules.NpcMap(d, q.FinishNpc);

        /// <summary>진행 안 사람이 모두 이 미션을 클리어함 (다시 돌기 → 전부 열림). 사람이 없으면 false</summary>
        public static bool AllCleared(MissionDef m, IList<Member> members) =>
            members.Count > 0 && members.All(x => MissionFlowRules.Cleared(m, x.Book));

        /// <summary>
        /// 그 문이 지금 열려 있으면 여는 근거(한글 — 서버 로그), 닫혀 있으면 null. members = 진행 안 사람 전부(퀘스트 기록을 읽은 사람)
        /// </summary>
        public static string? OpenReason(GameData d, MissionDef m, Gate g, IList<Member> members, int phase)
        {
            if (AllCleared(m, members)) return "다시 돌기 (진행 안 전원 클리어한 미션)";
            string? reason = null;
            foreach (var who in members)
            {
                if (MissionFlowRules.Cleared(m, who.Book)) continue;   // 첫 진행인 사람이 있으면 클리어한 사람 퀘스트는 근거 아님
                if (g.NoReturn && HoldHere(d, m, g, who, phase)) return null;
                reason ??= MemberReason(d, m, g, who, phase);
            }
            return reason;
        }

        /// <summary>
        /// 돌아올 수 없는 문의 붙잡기: 이 사람이 이쪽에서만 할 수 있는 일(다음 차례 줄기 퀘스트 받기 · 이쪽에서 되는 목표 · 이쪽 보고)이 남았으면 닫아 둠
        /// (미션 22 220165 → 220202: 586 을 끝내면 곁가지 전화 퀘스트 588 이 220202 에서 열리지만 다음 차례 587 은 220165 에서 받음 — 먼저 넘어가면 587 못 받음, #51)
        /// </summary>
        public static bool HoldHere(GameData d, MissionDef m, Gate g, Member who, int phase)
        {
            var story = d.Quests.Values.Where(x => IsStory(m, x, phase)).OrderBy(x => x.Id).ToList();
            foreach (var q in story)
            {
                var st = who.Book.StateOf(q.Id);
                if (st == QuestState.Progress)
                {
                    var counts = who.Counts?.Invoke(q.Id);
                    foreach (var o in q.Objectives)
                    {
                        if (counts != null && o.Slot >= 1 && o.Slot - 1 < counts.Length && counts[o.Slot - 1] >= o.Count) continue;
                        var rooms = ObjectiveRooms(d, m, q, o);
                        if (rooms.Count > 0 && rooms.Any(g.Outside.Contains) && !rooms.Any(g.Region.Contains)) return true;
                    }
                }
                else if (st == QuestState.Ready)
                {
                    int at = ReportPlace(d, q);
                    if (at != 0 && g.Outside.Contains(at)) return true;
                }
                else if (st == QuestState.None)
                {
                    int at = AcceptPlace(d, q);
                    if (at == 0 || !g.Outside.Contains(at)) continue;
                    if (q.AcceptPhone && who.Offered != null && who.Offered.Contains(q.Id)) continue;
                    if (!StrictNext(d, m, q, story, who.Book)) continue;
                    if (QuestRules.CanAccept(d, q, who.Level, who.Book) == QuestAcceptResult.Ok) return true;
                }
            }
            return false;
        }

        /// <summary>시작 퀘스트이거나 끝낸 줄기 퀘스트의 다음 퀘스트 (곁가지 제외)</summary>
        static bool StrictNext(GameData d, MissionDef m, QuestDef q, List<QuestDef> story, QuestRules.IQuestBook book)
        {
            if (q.Id == m.StartQuest) return true;
            foreach (var p in story)
                if (book.IsDone(p.Id) && MissionFlowRules.NextQuests(d, p).Any(n => n.Id == q.Id)) return true;
            return false;
        }

        /// <summary>한 사람의 여는 근거 (①②③). 없으면 null</summary>
        public static string? MemberReason(GameData d, MissionDef m, Gate g, Member who, int phase)
        {
            var story = d.Quests.Values.Where(x => IsStory(m, x, phase)).OrderBy(x => x.Id).ToList();
            Dictionary<int, HashSet<int>>? oneShot = null;
            foreach (var q in story)
            {
                var st = who.Book.StateOf(q.Id);
                if (st == QuestState.Progress)
                {
                    var counts = who.Counts?.Invoke(q.Id);
                    foreach (var o in q.Objectives)
                    {
                        if (counts != null && o.Slot >= 1 && o.Slot - 1 < counts.Length && counts[o.Slot - 1] >= o.Count) continue;   // 끝난 목표 칸
                        var rooms = ObjectiveRooms(d, m, q, o);
                        if (rooms.Count == 0 || !rooms.Any(g.Region.Contains) || rooms.Any(g.Outside.Contains)) continue;
                        // 다른 문 너머에서도 되는 목표면, 아직 안 받은 줄기 퀘스트의 다시 안 나오는 대상이 바로 너머에 있는 문은 이 목표로 열지 않음
                        // (미궁 1004 807 = 10040910 · 10040904 어느 쪽이든 되는데 10040904 에 808 보스 — 다른 갈래로). 이 목표 자신의 대상 방은 뺌(322 · 326 유클라이 둘을 하나씩)
                        if (rooms.Any(x => !g.Region.Contains(x)))
                        {
                            oneShot ??= OneShotTargets(d, m, phase);
                            var own = OneShotRoomsOf(d, m, q, o);
                            bool danger = oneShot.Any(kv => kv.Key != q.Id && who.Book.StateOf(kv.Key) == QuestState.None && !who.Book.IsDone(kv.Key)
                                                            && kv.Value.Any(x => g.Direct.Contains(x) && !own.Contains(x)));
                            if (danger) continue;
                        }
                        return $"① 퀘스트 {q.Id} {q.Title} 목표 칸 {o.Slot} 이 문 너머({string.Join(",", rooms.Where(g.Region.Contains))})에서만 됨";
                    }
                }
                else if (st == QuestState.Ready)
                {
                    int at = ReportPlace(d, q);
                    if (at != 0 && g.Region.Contains(at)) return $"③ 퀘스트 {q.Id} {q.Title} 보고 NPC 가 문 너머 {at}";
                }
                else if (st == QuestState.None)
                {
                    int at = AcceptPlace(d, q);
                    if (at == 0 || !g.Region.Contains(at)) continue;
                    if (q.AcceptPhone && who.Offered != null && who.Offered.Contains(q.Id)) continue;
                    if (!NextInLine(d, m, q, story, who.Book)) continue;
                    if (QuestRules.CanAccept(d, q, who.Level, who.Book) == QuestAcceptResult.Ok)
                        return $"② 퀘스트 {q.Id} {q.Title} 받는 자리({(q.AcceptPhone ? "전화" : "NPC")})가 문 너머 {at}";
                }
            }
            return null;
        }

        /// <summary>
        /// ② 의 「다음 차례」 줄기 퀘스트: 시작 퀘스트이거나, 끝낸 줄기 퀘스트의 다음 퀘스트(link_quest, 없으면 이것이 선행인 퀘스트 — MissionFlowRules.NextQuests).
        /// 선행 조건이 느슨한 휴대폰 퀘스트(미션 18 448 · 22 588 — 받는 조건은 미션 밖 퀘스트)가 이야기 앞 단계에서 문을 미리 열지 않게 (원작 이야기 순서)
        /// </summary>
        static bool NextInLine(GameData d, MissionDef m, QuestDef q, List<QuestDef> story, QuestRules.IQuestBook book)
        {
            if (q.Id == m.StartQuest) return true;
            foreach (var p in story)
                if (book.IsDone(p.Id) && MissionFlowRules.NextQuests(d, p).Any(n => n.Id == q.Id)) return true;
            return !story.Any(p => MissionFlowRules.NextQuests(d, p).Any(n => n.Id == q.Id));   // 어느 줄기 퀘스트의 다음도 아니면(곁가지) 받을 수 있을 때
        }
    }
}
