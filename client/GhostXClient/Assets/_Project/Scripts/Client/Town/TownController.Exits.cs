using System.Collections.Generic;
using GhostX.Client.Quest;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using UnityEngine;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 맵 출구 (원작 그대로 — 영상 krgsaUzze2w 0:44 기지 E02 → 쇼핑타운, 0:57 쇼핑타운 → 보석상점).
    /// - 출구 사각형(원작 rangelist 코드) 안에 서면 캐릭터 머리 옆에 "[D] 들어간다"(2000+맵 문) / "[D] 나간다"(1000+맵 걸어 나감)
    /// - D 를 누르면 확인 창 없이 바로 그 맵으로 (서버 C2S_UseExit → S2C_EnterMap). 도착하면 노란 일시 알림 "'○○'(으)로 이동하였습니다." 만 (피드백 #45: 채팅 X, 관리자 알림 모양 2.5초. 맵 이름 상자는 이슈 #1 사용자 지정 2026-12-02 로 제거)
    /// - 시티맵 출구(4000)는 원작 지역 선택 화면 (CityMapWindow — TownController.MapUi.cs)
    /// - 갈 맵이 아직 없는 출구(창고 1008, 로비 2001, 기지 안 방들)는 안내를 띄우지 않음 (차이)
    /// 근거: 01.Rebuild/03.원작_동작_분석/04-포털_맵_표지.md
    /// </summary>
    public sealed partial class TownController
    {
        /// <summary>안내를 띄우는 거리 = 출구 사각형 안 (+0.3m 여유). 서버는 1.5m 까지 받아 줌</summary>
        const float ExitPromptSlack = 0.3f;

        int _exitCode;
        string _exitVerb;
        bool _talkPrompt;
        /// <summary>조사 지점 때문에 막은 출구 코드 (이슈 #34 — 로그 한 번만)</summary>
        int _investOverExit;

        void InitExits()
        {
            // 피드백 #27: 원작 닫힌 문(route flag 0) 표지는 진행 중 퀘스트로 열렸을 때만 (PortalMarkers — Shared RouteGateRules, 04 문서 §7)
            var session = S;
            PortalMarkers.GateOpen = (from, to) => GateOpen(session, from, to);
            // 레벨이 올라 받을 퀘스트가 생겨도 다시 (RouteGateRules ②) · 입장권 문(요천교 [입장])이 열리고 닫혀도 다시
            PortalMarkers.GateVersion = () => ((QuestLog.Of(session).Version * 256 + (session != null ? session.Level : 0)) * 31 + (session != null ? session.GateTicketsVersion : 0)) * 31 + (session != null ? session.MissionGatesVersion : 0);
            // #50 · #51: 미션 방 원작 닫힌 문 (서버 S2C_MissionGates) — 그 출구 표지 숨김
            PortalMarkers.MissionExitClosed = (map, ev) => MissionExitClosed(session, map, ev);
            // F-30 (게시판 #107 · #108, 사용자 결정 12-05): 원작 안내 화살표 줄이 없는 미션 방에서 퀘스트가 필요한 방으로 가는 열린 출구 방향
            GhostX.Client.Quest.MissionGuideArrow.FallbackTarget = me => GuideExitTarget(session, me);
            GhostX.Client.Quest.MissionGuideArrow.NearClosedExit = me => NearClosedMissionExit(session, me);
            if (Hud == null) return;
            var name = ClientData.Data.Maps.TryGetValue(_mapId, out var md) ? md.Name : null;
            if (string.IsNullOrEmpty(name)) return;
            // 이슈 #1 (사용자 결정 2026-12-02): 위 가운데 맵 이름 상자(어두운 판 + 흰 글자)는 제거 — 노란 알림만.
            //   첫 접속 · 같은 맵 재진입(부활 · 재접속)에도 노란 알림을 띄움 (맵에 들어올 때마다)
            // 피드백 #45 (사용자 지정 2026-12-01): 채팅창에 남기지 않고 관리자 알림과 같은 화면 가운데 글자로 2.5초 (TownHud.Toast)
            // 사용자 지정 2026-12-02: 맵 이름(고유명사)은 작은따옴표로 — 「'지하수로2'로 이동하였습니다.」 조사는 이름만 보고 고름(따옴표 무시)
            Hud.Toast($"'{name}'{Euro(name)} 이동하였습니다.", MapMoveToastColor, TownHud.ToastMapSeconds, TownHud.ToastMapFont);
        }

        /// <summary>맵 이동 알림 글자색 = 관리자 알림 노랑 (TownController.Admin NoticeColor)</summary>
        static Color MapMoveToastColor => NoticeColor;

        /// <summary>서버 미션 첫 클리어 S2C_SystemNotice 문장(원작 s_01601, GameWorld.Mission.cs) — 이 문장이면 채팅 대신 맵 이동 알림 자리 (TownController.cs)</summary>
        const string NewMapOpenedText = "새로운 맵이 열렸습니다.";

        /// <summary>
        /// 받침 있으면 "으로", 없거나 ㄹ 받침이면 "로".
        /// 끝이 숫자면 읽는 소리로 (피드백 #45: 지하수로2 → 「이」 → 「로」): 0 영 · 3 삼 · 6 육 = "으로", 1 일 · 7 칠 · 8 팔(ㄹ) · 2 · 4 · 5 · 9 = "로"
        /// (10 십 · 100 백 · 1000 천도 끝자리 0 → "으로"). 끝의 괄호 덧말 「(Lv32)」 은 떼고 그 앞 글자로. 그 밖 글자는 "(으)로".
        /// </summary>
        static string Euro(string s)
        {
            if (string.IsNullOrEmpty(s)) return "로";
            s = s.TrimEnd();
            if (s.EndsWith(")"))
            {
                int open = s.LastIndexOf('(');
                if (open > 0) s = s.Substring(0, open).TrimEnd();
            }
            if (s.Length == 0) return "(으)로";
            char c = s[s.Length - 1];
            if (c >= '0' && c <= '9') return "036".IndexOf(c) >= 0 ? "으로" : "로";
            if (c < 0xAC00 || c > 0xD7A3) return "(으)로";
            int jong = (c - 0xAC00) % 28;
            return jong == 0 || jong == 8 ? "로" : "으로";
        }

        /// <summary>
        /// 시티맵 출구(4000)는 맵 맨 끝 문 앞 2m 띠라 사각형 안까지 들어가기 어려움 → 서버가 받아 주는 범위(사각형 + 1.5m)와 같게 안내
        /// (2026-11-26 "던전 입장 여전히 안 됨" — 요청 로그가 한 번도 없었음: 출구 띠 안에 못 들어가 D 가 줍기로 갔던 것으로 봄)
        /// </summary>
        const float CityExitSlack = 1.5f;

        bool _cityLogged;

        void UpdateExits()
        {
            if (Hud == null) return;
            int code = 0;
            var area = MapWalkArea.Current;
            // 던전은 미션 방(미궁 방 → 다음 방)만 출구 사용 (MAPUI 2026-11-28 — 서버 GameWorld.Mission.OnMissionExit)
            if ((!InDungeon || ClientData.Data.MissionOfMap(_mapId) != null || _tut) && !S.Dead && _meView != null && area != null && area.MapId == _mapId)
            {
                var p = _meView.transform.position;
                var r = area.Shared.ExitNear(p.x, p.z, ExitPromptSlack);
                if (r == null)
                {
                    var c = area.Shared.ExitNear(p.x, p.z, CityExitSlack);
                    if (c != null && c.Code >= 4000) r = c;
                }
                if (r != null && Usable(r.Code)) code = r.Code;
                // #40 (12-05 사용자 결정, 원작에 없는 추가): 같은 맵 안 복귀 칸 — 출구가 아닐 때만 (Shared InMapHopRules, 서버 GameWorld.InMapHop)
                if (code == 0 && InMapHopRules.Near(_mapId, p.x, p.z, p.y, InMapHopRules.PromptSlack) is { } hop) code = hop.Code;
                LogCityExit(area, p, code);
            }
            // 출구가 아니고 말 걸 NPC 가 있으면 원작 안내 칸 4 「D 대화한다」 (TownController.Npc.cs, 창이 열려 있으면 숨김)
            // QA #42: NPC 대화 세션 중(퀘스트 대화 · 상점 등 이어 연 창 포함)엔 D 안내를 모두 숨기고 출구도 안 씀 → 끝나면 다음 프레임에 다시 (TownController.NpcSession.cs)
            if (NpcTalkActive) code = 0;
            // 이슈 #34 (사용자 확정 2026-12-02): 진행 중인(아직 안 끝난) 조사 지점 3m 안이면 출구보다 조사가 먼저 — 안내도 「D 조사한다」.
            //   조사 지점이 출구 안 · 옆에 있는 퀘스트(222 「출구는 어디」 110908 등)에서 D 가 출구로 가 출구 없는 방에 갇히던 것.
            //   조사 대상이 아니면(퀘스트 없음 · 이미 끝남 → _investPoint null) 지금처럼 출구. 조사 중(_investUntil)에도 출구를 막음.
            //   NPC 와 겹치면 기존 순서(대화 > 조사) 그대로 — 출구만 빠지고 D 는 대화 (원작 근거 없음, 사용자 결정 반영 · 22 문서 §조사)
            if (code != 0 && _investPoint != null)
            {
                if (_investOverExit != code) Debug.Log($"[GhostX] 출구 {code} 안이지만 진행 중 조사 지점(퀘스트 {_investPoint.Quest} 지점 {_investPoint.Code}) 범위라 D 는 조사 먼저 (이슈 #34)");
                _investOverExit = code;
                code = 0;
            }
            else _investOverExit = 0;
            // QA #43: 가방 등 일반 창이 열려 있어도 「대화한다」 · 「조사한다」 숨김 (TownController.PromptWin.cs — D 동작은 그대로)
            bool talk = code == 0 && _talkNpc != null && !NpcTalkBusy && !GeneralWindowOpen;
            bool inv = code == 0 && _talkNpc == null && !NpcTalkBusy && !GeneralWindowOpen && (QuestInvestPrompt || TutorialChoosePrompt);   // + 튜토리얼 통제구역 요괴병기 고르기 (C1, 원작 0x4857b0 칸 2 「조사한다」 — 추정)   // 조사 지점 앞 「D 조사한다」 (원작 안내 칸 2, TownController.Quest.cs)
            if (code == _exitCode && talk == _talkPrompt && inv == _invPrompt) return;
            _exitCode = code;
            _talkPrompt = talk;
            _invPrompt = inv;
            // 원작 안내 칸 (info.png): 문 = 들어간다, 걸어 나감 = 나간다, 시티맵(4000+) = 맵선택 (칸 글자 확인, 어느 출구에 어느 칸인지는 추정)
            var kind = code == 0 ? null : WalkArea.ExitKind(code);
            // C3 11-29: 미션 방의 4xxx 출구(원작 route 로 다음 방 — 미션 7 70151 4001 → 1012 거리)는 시티맵이 아니라 방 이동 → 「나간다」(추정)
            _exitVerb = kind == null ? null : InMapHopRules.IsHopCode(code) ? GhostX.Client.UI.Hud.KeyPrompt.HopVerb
                      : kind == "door" ? "들어간다" : kind == "city" && !InDungeon ? "맵선택" : "나간다";
            // QA #16: 통제구역 요괴병기 고르기 = 「데려간다」 (원작은 D 안내 없이 가까이 가면 고름 — 중국판 11901 에 0x4857b0 호출 없음 · tyro 칸 5. 리메이크 D(결정 T7)에 맞는 원작 문구가 없어 es2 「데리고 나가 주세요」에 맞춘 추정)
            Hud.SetExitPrompt(_meView != null ? _meView.transform : null, _exitVerb ?? (talk ? "대화한다" : inv ? (TutorialChoosePrompt && !QuestInvestPrompt ? GhostX.Client.UI.Hud.KeyPrompt.ChooseVerb : "조사한다") : null));
        }

        /// <summary>
        /// 갈 수 있는 출구: 시티맵(원작 지역 선택 화면) 또는 목적지가 데이터에 있는 마을 맵.
        /// 목적지 = 원작 표지 route tomap 우선, 없으면 코드 끝자리 (서버 WalkArea.Destination 과 같음 — MAPUI 2026-11-28)
        /// </summary>
        bool Usable(int code)
        {
            if (_tut) return TutorialExitUsable(code);   // 튜토리얼 출구 = 원작 스크립트 단계 (TownController.Tutorial.cs — C1)
            if (InDungeon) return MissionNextRoom(code) != 0 && !MissionExitClosed(S, _mapId, code % 1000);   // #50 · #51 닫힌 문은 안내 · D 없음 (원작 flag 0)
            if (code >= 4000) return true;
            int route = PortalMarkers.RouteTo(_mapId, code);
            int dest = route > 0 ? route : WalkArea.ExitTarget(code);
            if (!ClientData.Data.Maps.TryGetValue(dest, out var m) || m.Kind == MapKind.Dungeon) return false;   // 마을 · 필드 (C7 필드 맵)
            // 피드백 #27: 원작 닫힌 문(route flag 0)은 열린 때만 안내 · D (원작 0x6ced10 — 같은 event route 중 열린 것이 있으면 안내). 여는 조건 = Shared RouteGateRules
            // 같은 출구에 route 가 둘(121 event 1 → 119 · 1001)이면 둘 중 하나라도 열리면 안내 — 서버가 진행 중 퀘스트 목표 판으로 보냄 (GameWorld.QuestRouteDestination)
            var routes = PortalMarkers.RoutesTo(_mapId, code);
            if (routes.Count == 0) return GateOpen(S, _mapId, dest);
            foreach (var to in routes) if (GateOpen(S, _mapId, to)) return true;
            return false;
        }

        /// <summary>
        /// 원작 닫힌 문 열림 (서버 GameWorld.OnUseExit 와 같은 Shared RouteGateRules — 진행 중 퀘스트 목표 · 받을 퀘스트 · 만날 · 보고할 NPC 자리(12-01 비밀사당) ·
        /// 입장권 문은 서버가 알려 준 열린 표(SessionState.GateTickets — 요천교 [입장]))
        /// </summary>
        static bool GateOpen(GhostX.Client.Net.SessionState s, int from, int to)
        {
            var log = QuestLog.Of(s);
            return RouteGateRules.Open(ClientData.Data, from, to, QuestsIn(log, QuestState.Progress), log, s != null ? s.Level : 0, log.Offered, log.ContentPhase,
                                       readyQuests: QuestsIn(log, QuestState.Ready), tickets: s != null ? s.GateTickets : null);
        }

        /// <summary>그 상태의 퀘스트 번호들 — Progress = 진행 중(달성 전), Ready = 달성(보고 전). 서버 GameWorld.ProgressQuests · ReadyQuests 와 같음</summary>
        static IEnumerable<int> QuestsIn(QuestLog log, QuestState state)
        {
            foreach (var kv in log.Active)
                if (kv.Value.State == state) yield return kv.Key;
        }

        /// <summary>
        /// 미션 방 출구의 다음 방 (서버 GameWorld.Mission.OnMissionExit 와 같은 판정): mission_maps exits = 원작 route + 규칙 출구
        /// (본편 = 미션×10000 + 원래 맵 접두 규칙 · 미궁 = seq 다음 방 — gen_missions.py rule_exits, C2 2026-11-29). 조립 안 된 방이면 0
        /// </summary>
        int MissionNextRoom(int code)
        {
            var d = ClientData.Data;
            var m = d.MissionOfMap(_mapId);
            var here = m?.MapOf(_mapId);
            if (here == null || !here.Exits.TryGetValue(code % 1000, out var to)) return 0;
            return m.MapOf(to) != null && d.MissionMapAssembled(to) ? to : 0;   // 4자리 보스 맵 포함
        }

        /// <summary>
        /// 미션 방 출구(event)가 서버가 알려 준 닫힌 문인지 (S2C_MissionGates — GitHub #50 · #51, 판정 = 서버 Shared MissionGateRules).
        /// 그 방 닫힌 문을 아직 못 받았으면 false (서버 OnMissionExit 가 다시 판정해 거절)
        /// </summary>
        static bool MissionExitClosed(GhostX.Client.Net.SessionState s, int map, int ev)
        {
            if (s == null || s.MissionGatesMap != map || s.MissionGatesClosed.Count == 0) return false;
            var m = ClientData.Data.MissionOfMap(map);
            var here = m?.MapOf(map);
            return here != null && here.Exits.TryGetValue(ev, out var to) && s.MissionGatesClosed.Contains(to);
        }

        /// <summary>
        /// F-30 (사용자 결정 12-05 — 원작에 없는 리메이크 안내): 지금 미션 방에서 이 미션 줄기 퀘스트가 필요로 하는 방
        /// (진행 중 = 목표 방, 달성 = 보고 방 — Shared MissionFlowRules.QuestTargets)이 다른 방이면, 그 방으로 닿는 열린 출구 칸 가운데 (가장 가까운 것).
        /// 필요한 방이 지금 방이거나 없으면 null. 닫힌 문(서버 S2C_MissionGates)은 안 고름
        /// </summary>
        Vector3? GuideExitTarget(GhostX.Client.Net.SessionState s, Vector3 me)
        {
            var d = ClientData.Data;
            var area = MapWalkArea.Current;
            var m = d?.MissionOfMap(_mapId);
            var here = m?.MapOf(_mapId);
            if (here == null || area == null || s == null || here.Exits.Count == 0) return null;
            var log = QuestLog.Of(s);
            var need = new HashSet<int>();
            foreach (var kv in log.Active)
            {
                if (!d.Quests.TryGetValue(kv.Key, out var q) || q.Mission != m.Id) continue;
                var stage = kv.Value.State == QuestState.Ready ? MissionFlowStage.Achieved
                          : kv.Value.State == QuestState.Progress ? MissionFlowStage.Accepted : (MissionFlowStage?)null;
                if (stage == null) continue;
                foreach (var t in MissionFlowRules.QuestTargets(d, m, q, stage.Value))
                {
                    if (t == _mapId) return null;   // 여기서 할 일이 있음
                    need.Add(t);
                }
            }
            if (need.Count == 0) return null;
            Vector3? best = null;
            float bestD = float.MaxValue;
            foreach (var kv in here.Exits)
            {
                if (MissionExitClosed(s, _mapId, kv.Key)) continue;
                // 그 출구 너머에서 지금 방을 다시 지나지 않고 닿는 방 (되돌아가 다른 출구로 도는 길은 그 출구가 따로 맞음)
                var reach = new HashSet<int> { kv.Value };
                var st = new Stack<int>(reach);
                while (st.Count > 0)
                {
                    var room = m.MapOf(st.Pop());
                    if (room == null) continue;
                    foreach (var to in room.Exits.Values)
                        if (to != _mapId && m.MapOf(to) != null && reach.Add(to)) st.Push(to);
                }
                if (!need.Overlaps(reach)) continue;
                foreach (var r in area.Rects)
                {
                    if (r.Code == 0 || r.Code % 1000 != kv.Key) continue;
                    var c = new Vector3((r.X0 + r.X1) * 0.5f, me.y, (r.Z0 + r.Z1) * 0.5f);
                    float dd = (c - me).sqrMagnitude;
                    if (dd < bestD) { bestD = dd; best = c; }
                }
            }
            return best;
        }

        /// <summary>F-07: 내 위치에서 아직 닫힌 미션 문 출구 칸까지 (칸 밖 거리) MissionGuideArrow.ClosedExitNear 안인지</summary>
        bool NearClosedMissionExit(GhostX.Client.Net.SessionState s, Vector3 me)
        {
            var area = MapWalkArea.Current;
            var here = ClientData.Data?.MissionOfMap(_mapId)?.MapOf(_mapId);
            if (here == null || area == null) return false;
            float near2 = GhostX.Client.Quest.MissionGuideArrow.ClosedExitNear * GhostX.Client.Quest.MissionGuideArrow.ClosedExitNear;
            foreach (var kv in here.Exits)
            {
                if (!MissionExitClosed(s, _mapId, kv.Key)) continue;
                foreach (var r in area.Rects)
                {
                    if (r.Code == 0 || r.Code % 1000 != kv.Key) continue;
                    float dx = me.x < r.X0 ? r.X0 - me.x : me.x > r.X1 ? me.x - r.X1 : 0f;
                    float dz = me.z < r.Z0 ? r.Z0 - me.z : me.z > r.Z1 ? me.z - r.Z1 : 0f;
                    if (dx * dx + dz * dz < near2) return true;
                }
            }
            return false;
        }

        /// <summary>진단: 시티맵 출구에 5m 안으로 처음 다가갔을 때 한 번만 판정 결과를 남김</summary>
        void LogCityExit(MapWalkArea area, Vector3 p, int code)
        {
            if (_cityLogged) return;
            foreach (var r in area.Rects)
            {
                if (r.Code < 4000) continue;
                float dx = p.x < r.X0 ? r.X0 - p.x : p.x > r.X1 ? p.x - r.X1 : 0f;
                float dz = p.z < r.Z0 ? r.Z0 - p.z : p.z > r.Z1 ? p.z - r.Z1 : 0f;
                float d = Mathf.Sqrt(dx * dx + dz * dz);
                if (d > 5f) continue;
                _cityLogged = true;
                Debug.Log($"[GhostX] 시티맵 출구 판정: 내 위치 ({p.x:0.0}, {p.z:0.0}) · 사각형 x {r.X0:0.0}~{r.X1:0.0}, z {r.Z0:0.0}~{r.Z1:0.0} · 거리 {d:0.0}m · {(code >= 4000 ? "안 (D = 시티맵)" : "밖")}");
                return;
            }
        }

        /// <summary>D 키: 출구 안이면 이동하고 true (줍기보다 먼저)</summary>
        bool TryUseExit()
        {
            if (_exitCode == 0 && QuestTakesD()) return true;   // 퀘스트 창이 열려 있으면 먹음 · NPC 없고 조사 지점 앞이면 조사 (TownController.Quest.cs)
            if (_exitCode == 0 && TryTutorialChoose()) return true;   // 튜토리얼 통제구역: 가까운 요괴병기 고르기 (C1)
            if (_exitCode == 0 && TryTalkNpc()) return true;   // 출구 밖: 말 걸 NPC 가 있으면 대화 (원작 D = 실행)
            if (_exitCode == 0)
            {
                // 진단: 출구 밖에서 D (줍기로 감)
                var area = MapWalkArea.Current;
                if (area != null && _meView != null && !InDungeon)
                {
                    var p = _meView.transform.position;
                    var c = area.Shared.ExitNear(p.x, p.z, 1000f);
                    if (c != null) Debug.Log($"[GhostX] D: 출구 밖이라 줍기로 처리 · 가장 가까운 출구 {c.Code} (내 위치 {p.x:0.0}, {p.z:0.0})");
                }
                return false;
            }
            if (InMapHopRules.IsHopCode(_exitCode)) { UseInMapHop(_exitCode); return true; }   // #40 같은 맵 안 복귀 칸
            // 시티맵 출구 = 원작 지역 선택 화면 (05-던전_입장_흐름.md §1). 예전의 "곧바로 던전 입장" 대체 동작은 없앰 (사용자 지적 2026-11-28)
            if (_exitCode >= 4000 && !InDungeon) { OpenCityMap(); return true; }   // C3 11-29: 미션 방 4xxx 출구는 서버 OnMissionExit 로 (Usable = MissionNextRoom)
            _pump.Send(new C2S_UseExit { Code = _exitCode });
            return true;
        }

        // ------------------------------------------------------------------ 같은 맵 안 복귀 칸 (GitHub #40, 12-05 사용자 결정 — 원작에 없는 추가, Shared InMapHopRules)

        /// <summary>복귀 칸 요청 뒤 서버 자리 보정(S2C_MoveCorrect)을 도착으로 받는 시각 (Time.time) — 그 안의 보정은 도착 칸 바닥 기준 높이로 세움</summary>
        float _hopUntil;
        /// <summary>요청한 복귀 칸 (로그용)</summary>
        int _hopCode;

        /// <summary>
        /// D: 페이드아웃 → 덮였을 때 서버에 요청(C2S_UseExit 복귀 칸 코드) → 서버가 같은 방 안 도착 자리로 S2C_MoveCorrect → 0.3초 뒤 페이드인.
        /// 맵 이동이 아니라 맵 다시 불러오기 없음. 서버가 거절하면(자리 · 발 높이) 그 자리 그대로 (서버 경고 로그)
        /// </summary>
        void UseInMapHop(int code)
        {
            if (Time.time < _hopUntil) return;   // 이미 요청 중
            var hop = InMapHopRules.Of(_mapId, code);
            if (hop == null) { Debug.LogError($"[GhostX] 복귀 칸 {code}: 맵 {_mapId} 에 없음 (InMapHopRules)"); return; }
            _hopCode = code;
            _hopUntil = Time.time + 3f;
            Debug.Log($"[GhostX] 복귀 칸 {code} 요청 — {hop.Note} (원작에 없는 추가, #40)");
            GhostX.Client.UI.ScreenFade.Transition(() => _pump.Send(new C2S_UseExit { Code = code }), 0.3f);
        }

        /// <summary>
        /// S2C_MoveCorrect (TownController.cs): 복귀 칸 요청 직후면 도착 칸 바닥 기준(GroundHeight.SampleArrival — 맵 입장 도착과 같은 #28 규칙)으로 세움.
        /// 보통 보정(LocalPlayer.Correct)은 지금 발 높이에서 아래로 바닥을 찾아, 더 높은 지붕(38.31 → 44)으로 옮기면 지붕 아래에 섬
        /// </summary>
        void OnMoveCorrect(S2C_MoveCorrect c)
        {
            if (_me == null) return;
            _me.Correct(c);
            if (Time.time >= _hopUntil) return;
            var hop = InMapHopRules.Of(_mapId, _hopCode);
            if (hop == null || Mathf.Abs(c.X - hop.ToX) > 0.01f || Mathf.Abs(c.Z - hop.ToZ) > 0.01f) return;   // 복귀 칸 도착이 아닌 보통 보정
            float y = GroundHeight.SampleArrival(c.X, c.Z);
            _me.transform.position = new Vector3(c.X, y, c.Z);
            Debug.Log($"[GhostX] 복귀 칸 {_hopCode} 도착 ({c.X:0.0}, {y:0.00}, {c.Z:0.0})");
        }
    }
}
