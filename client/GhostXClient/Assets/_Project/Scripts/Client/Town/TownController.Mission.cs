using System.Collections.Generic;
using GhostX.Client.Mission;
using GhostX.Client.UI.Hud;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GhostX.Client.Town
{
    /// <summary>
    /// MISSION (2026-11-28, 하위 작업자 N): 미션 진행 화면 — 근거 01.Rebuild/03.원작_동작_분석/30-미션_진행.md
    /// - S2C_MissionEnter(First) → 미션 제목 mission_title (2.2초). (예전 "미션 입장 장면"은 원작 0x49b0e0 표를 잘못 읽은 것 — 그 표는 클리어 장면, QA-FLOW #33)
    /// - S2C_MissionResult → 결과 연출 missionscene(실패 · 클리어 · 퍼펙트) → 결과 창 mission_result → [확인] → 랭킹2 → 닫으면 기록 다시 요청
    ///   + 클리어였으면 미션 클리어 장면 QuestFx.OnMissionCleared (원작 = 클리어 보상 상자 창을 닫을 때 0x48b570 → 0x49b0e0)
    /// - 미션 정보 창(MAPUI 의 MapUiMissionInfo — 시티맵 흐름) [랭킹보기] → 랭킹 창 mission_ranking (그 사이 미션 정보 창은 숨김, 닫으면 다시)
    /// - 가방의 「부활의 생령 (파티)」 150000002 사용 → 파티원 부활 창 party_rebirth → C2S_PartyRevive (원작 0xc89)
    /// - 클리어 전 '던전 나가기' → 원작 s_00420 「진행 중인 미션을 포기하시겠습니까?」 (묻는 위치는 원작에서 못 찾음 — 추정)
    /// 초기화는 TownController.Start(InitMission), 메시지는 Handle(HandleMission), 매 프레임은 TownController.Combat Update(UpdateMission).
    /// </summary>
    public sealed partial class TownController
    {
        /// <summary>원작 「부활의 생령 (파티)」 (서버 GameWorld.PartyReviveItemId 와 같은 번호)</summary>
        const int PartyReviveItem = 150000002;

        // 씬(맵)이 바뀌어도 이어지는 미션 진행 상태 — 방을 옮기면 필드 씬을 새로 만들기 때문
        static int s_missionId;
        static bool s_missionCleared;
        /// <summary>클리어 결과를 받고 아직 못 튼 미션 클리어 장면의 미션 번호 (랭킹2 를 닫을 때, 그 전에 방이 바뀌어 창이 사라졌으면 새 방에서 틈 — QA-FLOW)</summary>
        static int s_clearScenePending;
        /// <summary>
        /// 클리어 결과를 받은 뒤 미션 밖 맵에 들어갈 때까지 = 자동 나가기 중 (사용자 결정 2026-11-30): 이동 · 점프 · 공격 · 스킬 입력 잠금.
        /// 서버도 같은 동안 이동 · 스킬 무시 · 몬스터 피해 0 (GameWorld Player.MissionLeaving)
        /// </summary>
        static bool s_missionLeaving;
        bool MissionLeaving => s_missionLeaving;
        /// <summary>결과 창 · 랭킹2 자동 닫기 타이머 (창이 열린 뒤 흐른 초)</summary>
        float _resultOpenFor, _ranking2OpenFor;
        /// <summary>결과 창 자동 [확인] · 랭킹2 자동 닫기 초 — 서버 보증 시간과 같은 표 (Shared MissionRules, **추정**: 원작은 누를 때까지)</summary>
        const float ResultAutoOkSeconds = GhostX.Shared.Rules.MissionRules.ResultAutoOkSeconds;
        const float Ranking2AutoCloseSeconds = GhostX.Shared.Rules.MissionRules.Ranking2AutoCloseSeconds;

        MissionTitleFx _missionTitle;
        MissionSceneFx _missionScene;
        MissionResultPanel _missionResult;
        MissionRankingPanel _missionRanking, _missionRanking2;
        PartyRevivePanel _partyRevive;
        ConfirmBox _missionConfirm;

        /// <summary>미션 정보 창(MAPUI)에서 연 랭킹 창 — 그동안 MAPUI 의 ESC 처리는 쉼 (TownController.MapUi.UpdateMapUi)</summary>
        bool MissionRankingOpen => _missionRanking != null && _missionRanking.Visible;
        int _rankingReturnTo;

        bool MissionUiOpen => (_missionScene != null && _missionScene.Playing) || (_missionResult != null && _missionResult.Visible)
                              || (_missionRanking != null && _missionRanking.Visible) || (_missionRanking2 != null && _missionRanking2.Visible)
                              || (_partyRevive != null && _partyRevive.Visible) || (_missionConfirm != null && _missionConfirm.Visible);

        void InitMission()
        {
            // 미션 맵이 아니면 진행 상태를 비움 (미션에서 나와 마을에 옴)
            if (ClientData.Data.MissionOfMap(_mapId) == null)
            {
                if (s_missionLeaving) Debug.Log($"[GhostX] 미션 자동 나가기 끝: 맵 {_mapId} 도착 — 입력 잠금 풂");
                s_missionId = 0; s_missionCleared = false; s_missionLeaving = false;
                s_beforeMission = 0; s_beforeState = -1; s_beforeAsked = false;   // 다음 진행은 입장 때 다시 물음
            }
            if (Hud == null) return;
            var root = Hud.UiRoot;
            _missionTitle = new MissionTitleFx(root);
            _missionScene = new MissionSceneFx(root);
            _missionResult = new MissionResultPanel(root) { OnOk = OpenRanking2, Viewer = () => S };   // Viewer = 보상 칸 설명창 (피드백 18 후속)
            _missionRanking = new MissionRankingPanel(root, second: false) { OnClose = ReturnToMissionInfo };
            _missionRanking2 = new MissionRankingPanel(root, second: true)
            {
                // 원작: 랭킹2 를 닫으면 0x597 다시 요청 (미션 창 갱신, exe 0x7a36f9)
                OnClose = () => { _pump.Send(new C2S_MissionRecordsReq()); PlayPendingClearScene(); },
            };
            // 결과 창 · 랭킹2 가 열린 채 방이 바뀌어(퀘스트 흐름 이동 등) 창이 사라졌으면 새 방에서 클리어 장면
            if (s_clearScenePending != 0) PlayPendingClearScene();
            _partyRevive = new PartyRevivePanel(root)
            {
                OnRevive = id => { Debug.Log($"[GhostX] 파티원 부활 요청 → 캐릭터 {id}"); _pump.Send(new C2S_PartyRevive { TargetId = id }); },
            };
            _missionConfirm = new ConfirmBox(root);

            // 미션 정보 창(MAPUI) [랭킹보기] → 랭킹 창
            if (_missionInfo != null) _missionInfo.OnRanking = OpenRanking;

            // 가방 [사용]: 부활의 생령 (파티)만 창을 거침 (원작 0x6c38ce 개수 검사 뒤 창, 서버는 C2S_PartyRevive 로 판정)
            if (_inv != null)
            {
                var use = _inv.OnUse;
                _inv.OnUse = uid =>
                {
                    if (S.Items.TryGetValue(uid, out var it) && it.ItemId == PartyReviveItem) OpenPartyRevive();
                    else use?.Invoke(uid);
                };
            }

            // 파티 창: 쓰러진 파티원 칸 누름 = 창 없이 바로 부활 요청 (원작 exe 0x6c38ce 칸 표시 · 0x6c30a4~0x6c31b4 누름 → 0x6bdfd0 = 0xc89)
            Hud.PartyRevivable = PartyMemberRevivable;
            Hud.OnPartyRevive = id =>
            {
                if (!PartyMemberRevivable(id)) { Hud?.AddNotice("부활시킬 파티원이 없습니다."); return; }   // 그사이 일어났거나 아이템을 다 씀
                Debug.Log($"[GhostX] 파티 창에서 파티원 부활 요청 → 캐릭터 {id}");
                _pump.Send(new C2S_PartyRevive { TargetId = id });
            };
            Hud.SetParty(S, PartyHp);

            // 클리어 전 나가기 = 미션 포기 확인 (원작 s_00420)
            var leave = Hud.OnDungeonLeave;
            Hud.OnDungeonLeave = () =>
            {
                if (s_missionId == 0 || s_missionCleared) { leave?.Invoke(); return; }
                _missionConfirm.Ask("진행 중인 미션을 포기하시겠습니까?", () => leave?.Invoke());
            };

            if (_me != null)
            {
                var prev = _me.InputBlocked;   // 결과 연출 · 결과 창 · 랭킹 · 부활 창이 열려 있는 동안 이동 막기
                _me.InputBlocked = () => MissionUiOpen || s_missionLeaving || (prev != null && prev());
            }
        }

        bool HandleMission(object msg)
        {
            switch (msg)
            {
                case S2C_MissionEnter me:
                    Debug.Log($"[GhostX] 미션 {me.MissionId} 방 {me.MapId} 입장{(me.First ? " (시작)" : "")}");
                    AskClearedBefore(me.MissionId, me.First);   // 이미 클리어한 미션이면 보스 처치 뒤 장면 생략 (12-03 사용자)
                    if (me.First)
                    {
                        s_missionId = me.MissionId;
                        s_missionCleared = false;
                        _missionTitle?.Play(me.MissionId);
                        s_clearScenePending = 0;
                        // 입장 장면 없음: 원작 0x49b0e0 표(미션 1 → es9 상인들 감사 인사)는 클리어 장면 → OnMissionResult · PlayPendingClearScene (QA-FLOW #33)
                        // #16 권장 레벨 초과 안내는 서버가 판단해 바로 뒤에 S2C_SystemNotice 로 보냄 (MissionOverLevelNotice)
                    }
                    else s_missionId = me.MissionId;
                    return true;

                case S2C_MissionGates mg:
                    // #50 · #51 원작 닫힌 문 (route flag 0 — 서버가 퀘스트 진행으로 엶, 04 문서 §7-1 · §9). 닫힌 문은 표지 · 「D」 안내 · 이동 없음 (TownController.Exits · PortalMarkers)
                    {
                        bool changed = S.MissionGatesMap != mg.MapId || S.MissionGatesClosed.Count != mg.ClosedTo.Count || !S.MissionGatesClosed.SetEquals(mg.ClosedTo);
                        S.MissionGatesMap = mg.MapId;
                        S.MissionGatesClosed.Clear();
                        foreach (var to in mg.ClosedTo) S.MissionGatesClosed.Add(to);
                        S.MissionGatesVersion++;
                        if (changed) Debug.Log($"[GhostX] 미션 방 {mg.MapId} 닫힌 문: {(mg.ClosedTo.Count == 0 ? "없음 (모두 열림)" : string.Join(", ", mg.ClosedTo) + " 로 가는 출구")}");
                    }
                    return true;

                case S2C_MissionResult r:
                    OnMissionResult(r);
                    return true;

                case S2C_MissionRecords recs:   // 시티맵 도장은 HandleMapUi 가 먼저 봄 (소비 안 함)
                    OnClearedBeforeRecords(recs);
                    return true;

                case S2C_MissionRanking rk:
                    if (_missionRanking2 != null && _missionRanking2.Visible && _missionRanking2.MissionId == rk.MissionId) _missionRanking2.Fill(rk, S.Name);
                    else if (_missionRanking != null && _missionRanking.Visible && _missionRanking.MissionId == rk.MissionId) _missionRanking.Fill(rk, S.Name);
                    else Debug.LogWarning($"[GhostX] 미션 {rk.MissionId} 랭킹을 받았지만 열린 랭킹 창이 없음");
                    return true;

                case S2C_PartyReviveResult pr:
                    if (pr.Code != PartyReviveCode.Ok) Debug.LogWarning($"[GhostX] 파티원 부활 거절 ({PartyReviveText(pr.Code)}): {pr.Message}");
                    else Debug.Log($"[GhostX] 파티원 부활 성공 → 캐릭터 {pr.TargetId}");
                    if (!string.IsNullOrEmpty(pr.Message)) Hud?.AddNotice(pr.Message);
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 이슈 #16 (사용자 결정 2026-12-02, 원작에 없음): 서버가 미션 시작(S2C_MissionEnter First 직후 — 진입마다 1회, 방 이동 · 끊김 복귀는 안 보냄) 때
        /// 제한 대상(cap_level 초과 · 관리자 「보정 있음」 미션)에게만 S2C_SystemNotice(노랑, 문장 = Shared MissionLevelCapRules.NoticeText)를 보냄.
        /// 그 문장이면 sysmsg 칸 대신 맵 이동 알림(이슈 #1 · 피드백 #45)과 같은 TownHud.Toast · 관리자 알림 노랑으로 — 그 아래에 쌓임. 프로토콜 변경 없음.
        /// 처리했으면 true (TownController.cs S2C_SystemNotice)
        /// </summary>
        bool MissionOverLevelNotice(S2C_SystemNotice n)
        {
            if (n.Text != GhostX.Shared.Rules.MissionLevelCapRules.NoticeText) return false;
            Debug.Log($"[GhostX] 미션 {s_missionId} 권장 레벨 초과 안내 (서버 판단) — 능력치 제한");
            Hud?.Toast(n.Text, MapMoveToastColor, TownHud.ToastMapSeconds, TownHud.ToastMapFont);
            return true;
        }

        /// <summary>
        /// 이슈 #38 (사용자 확정 12-02): 서버가 클리어한 미션 다시 돌기에서 다음 방 조건(처치 수 · 안 들른 방 · 곧 이동)을
        /// S2C_SystemNotice(머리 「[다시 돌기] 」, 문장 = Shared MissionReplayNotice)로 보냄 → sysmsg 칸 대신 맵 이동 알림과 같은 TownHud.Toast (화면 가운데 위, 채팅 X).
        /// 처리했으면 true (TownController.cs S2C_SystemNotice). 프로토콜 변경 없음
        /// </summary>
        bool MissionReplayNoticeToast(S2C_SystemNotice n)
        {
            if (!GhostX.Shared.Rules.MissionReplayNotice.Is(n.Text)) return false;
            Debug.Log($"[GhostX] 미션 {s_missionId} 다시 돌기 안내 (서버): {n.Text}");
            Hud?.Toast(n.Text, MapMoveToastColor, TownHud.ToastMapSeconds, TownHud.ToastMapFont);
            return true;
        }

        static string PartyReviveText(PartyReviveCode c) => c switch
        {
            PartyReviveCode.Ok => "성공",
            PartyReviveCode.BadTarget => "대상이 같은 맵의 쓰러진 파티원이 아님",
            PartyReviveCode.NoItem => "부활의 생령 (파티) 없음",
            PartyReviveCode.Dead => "내가 쓰러져 있음",
            PartyReviveCode.Busy => "가방 처리 중",
            PartyReviveCode.DbError => "DB 오류",
            _ => "알 수 없는 사유",
        };

        /// <summary>보스 처치 장면이 끝나길 기다리는 결과 (QA-40 — 원작 0x5735b0 장면 끝 → 0x4a8960 결과 요청 → 0x58a(1) 결과 연출)</summary>
        S2C_MissionResult _resultAfterScene;

        void OnMissionResult(S2C_MissionResult r)
        {
            if (r.Kind != 0 && !s_missionLeaving) { s_missionLeaving = true; Debug.Log($"[GhostX] 미션 {r.MissionId} 클리어 → 자동 나가기 시작 (이동 · 공격 · 스킬 잠금)"); }
            if (GhostX.Client.QuestFx.ScenePending)
            {
                _resultAfterScene = r;
                s_missionCleared = true;
                Debug.Log($"[GhostX] 미션 {r.MissionId} 결과: 이벤트 장면이 끝난 뒤 띄움 (원작 보스 처치 장면 → 결과 요청 순서)");
                return;
            }
            ShowMissionResult(r);
        }

        void ShowMissionResult(S2C_MissionResult r)
        {
            ClientData.Data.Missions.TryGetValue(r.MissionId, out var m);
            s_missionCleared = true;   // 결과가 오면(클리어 · 실패 모두) 진행 끝 — 나가기에 포기 확인을 더 묻지 않음 (실패 = 전원 사망 · 포기, M6)
            Debug.Log($"[GhostX] 미션 {r.MissionId} 결과: 종류 {r.Kind} · {r.Seconds}초 · 처치 {r.MonsterKills}(보스 {r.BossKills}) · 사망 {r.Deaths} · 최대 콤보 {r.MaxCombo} · 점수 {r.Score} · 최초 {r.FirstClear}");
            if (r.Kind != 0) { s_clearScenePending = r.MissionId; s_clearSceneFirst = r.FirstClear; }   // 클리어 · 퍼펙트 → 결과 창 · 랭킹2 를 닫으면 클리어 장면 (원작 보상 상자 창 닫힘 자리)
            s_beforeAsked = false;   // 진행 끝 — 뒤에 오는 기록(랭킹2 닫힘 요청 등)은 이번 클리어가 들어간 값이라 '진행 전' 판정에 안 씀
            if (_missionScene == null || _missionResult == null) { Debug.LogError("[GhostX] 미션 결과 화면이 없음 (InitMission 안 됨) → 결과를 못 띄움"); return; }
            _missionScene.Play(r.Kind, () => _missionResult.Open(r, m));
        }

        /// <summary>미션 클리어 장면 (원작 0x48b570 → 0x49b0e0: 클리어 보상 상자 창을 닫으면 미션 번호 표의 장면) — 리메이크는 랭킹2 를 닫을 때</summary>
        void PlayPendingClearScene()
        {
            int m = s_clearScenePending;
            if (m == 0) return;
            s_clearScenePending = 0;
            if (ClearedBefore(m, s_clearSceneFirst))
            {
                int s = GhostX.Client.Quest.QuestFxData.SceneFor("mission", m);
                if (s != 0)
                {
                    var follow = GhostX.Client.Quest.QuestFxData.MissionFollowScenes(m);
                    Debug.Log($"[GhostX] 미션 {m} 클리어 장면 es{s}{(follow.Count > 0 ? " · 다음 장면 es" + string.Join(" · es", follow) : "")} 생략 — 이미 클리어한 미션 (12-03 사용자 요청, 원작은 매번 틂) → 바로 자동 나가기");
                }
            }
            else GhostX.Client.QuestFx.OnMissionCleared(m, _mapId);
            ReturnToStageMap(m);   // 자동 나가기는 장면을 건너뛰어도 그대로 (장면이 없으면 UpdateMission 이 바로 보냄)
        }

        // ------------------------------------------------------------------ 클리어한 미션 보스 처치 뒤 장면 생략 (12-03 사용자 요청 — 원작에 없음, 30 문서 · 27 문서)
        // 판정 = 서버 DB character_mission.cleared (S2C_MissionRecords): 미션 방에 들어올 때(시작 · 끊김 복귀) 기록을 받아 '이번 진행 전에 이미 깼나'를 정해 둠 → 보스 처치 장면(bossclear) ·
        // 미션 클리어 장면(+ 뒤따르는 장면 · 무대 맵 장면)을 안 틂. 장면에 묶인 진행(결과 창 · 자동 나가기 · 퀘스트)은 장면과 따로라 그대로 (장면 끝에 걸린 로직 없음 — EventScenePlayer.Finish 는 화면 정리만).
        // 기록을 끝내 못 받으면(DB 오류 등) Error 로그 + 원작대로 장면을 틂 (몰래 생략하지 않음). 첫 클리어는 그대로 나옴. [BOSS] 단추 진행은 클리어한 미션만 들어오므로 늘 생략

        /// <summary>판정 대상 미션 (0 = 없음)</summary>
        static int s_beforeMission;
        /// <summary>그 미션을 이번 진행 전에 이미 클리어했나: -1 모름(기록 아직 못 받음) · 0 처음 · 1 이미 클리어</summary>
        static int s_beforeState = -1;
        /// <summary>입장 때 보낸 기록 요청의 답을 기다리는 중</summary>
        static bool s_beforeAsked;
        /// <summary>클리어 결과의 첫 클리어 표시 (S2C_MissionResult.FirstClear) — 입장 때 기록을 못 받았을 때만 판정에 씀</summary>
        static bool s_clearSceneFirst;

        void AskClearedBefore(int missionId, bool first)
        {
            if (!first && missionId == s_beforeMission && (s_beforeState >= 0 || s_beforeAsked)) return;   // 같은 진행의 방 이동
            s_beforeMission = missionId; s_beforeState = -1; s_beforeAsked = true;
            _pump.Send(new C2S_MissionRecordsReq());
        }

        void OnClearedBeforeRecords(S2C_MissionRecords recs)
        {
            if (!s_beforeAsked || s_beforeMission == 0) return;
            s_beforeAsked = false;
            bool cleared = false;
            foreach (var rec in recs.Records) if (rec.MissionId == s_beforeMission && rec.Cleared) { cleared = true; break; }
            s_beforeState = cleared ? 1 : 0;
            Debug.Log(cleared
                ? $"[GhostX] 미션 {s_beforeMission}: 이미 클리어한 미션 (서버 기록) → 보스 처치 뒤 장면 생략"
                : $"[GhostX] 미션 {s_beforeMission}: 아직 클리어 기록 없음 (서버 기록) → 보스 처치 뒤 장면 그대로");
        }

        /// <summary>그 미션을 이번 진행 전에 이미 클리어했으면 true (보스 처치 뒤 장면 생략). firstClear = 결과의 첫 클리어 표시(결과를 받은 뒤에만), 없으면 null</summary>
        static bool ClearedBefore(int missionId, bool? firstClear)
        {
            if (missionId == 0) return false;
            if (missionId == s_beforeMission && s_beforeState >= 0) return s_beforeState == 1;
            if (firstClear.HasValue)
            {
                Debug.LogError($"[GhostX] 미션 {missionId}: 입장 때 클리어 기록을 못 받음 → 결과의 첫 클리어 표시({(firstClear.Value ? "첫 클리어" : "다시 클리어")})로 장면 생략 여부를 정함");
                return !firstClear.Value;
            }
            Debug.LogError($"[GhostX] 미션 {missionId}: 입장 때 클리어 기록을 못 받음 → 이미 클리어했는지 몰라 원작대로 보스 처치 장면을 틂");
            return false;
        }

        /// <summary>S2C_DungeonClear (미션 방 보스 처치) → 원작 0x5735b0 보스 처치 장면. 이미 클리어한 미션이면 장면 없이 바로 결과 (TownController.cs)</summary>
        void OnMissionBossCleared(int mapId)
        {
            int s = GhostX.Client.Quest.QuestFxData.SceneFor("bossclear", mapId);
            if (s == 0) return;
            int m = ClientData.Data.MissionOfMap(mapId)?.Id ?? 0;
            if (GhostX.Shared.Rules.RoomBossNoticeRules.AlwaysPlaysScene(mapId))
                Debug.Log($"[GhostX] 방 {mapId} 보스 처치 장면 es{s}: 클리어한 미션이어도 원작처럼 틂 (생략 규칙 예외 — #55 12-05 사용자 결정)");
            else if (ClearedBefore(m, null))
            {
                Debug.Log($"[GhostX] 방 {mapId} 보스 처치 장면 es{s} 생략 — 미션 {m} 은 이미 클리어한 미션 (12-03 사용자 요청, 원작은 매번 틂) → 바로 결과");
                return;
            }
            GhostX.Client.QuestFx.OnBossCleared(mapId);
        }

        /// <summary>
        /// 미션 클리어 장면 전에 원작이 무대 맵을 불러옴(0x49b153 등의 0x553290(120 …) — 27 문서 §2-3) = 캐릭터가 그 맵으로 옮겨짐.
        /// 그 맵이 리메이크 게임 맵이면(미션 1 → 120 쇼핑타운 · 28 → 235 히말라야) 서버가 그 맵으로, 아니면(10 → 906 · 29 → 26 · 그 밖 전부) 원작 ok_map 으로 옮김 (GameWorld.Mission.MissionLeaveTarget · 페이드).
        /// 사용자 결정 2026-11-30: 클리어한 미션은 전부 이 흐름(결과 창 → 랭킹2 닫힘, 자동으로도 닫힘)에서 자동으로 나감 — 출구 없는 막다른 방(미션 1 창고 1006 등)에 갇히지 않게. 서버도 60초 보증
        /// </summary>
        void ReturnToStageMap(int m)
        {
            if (!s_missionLeaving || !InDungeon) return;
            _leaveAfterScene = m;   // 지금 방에서 트는 클리어 장면(무대가 지금 방 · 장면 전용 무대 씬)이 있으면 그게 끝난 뒤 보냄 (UpdateMission)
        }

        /// <summary>장면이 끝나길 기다리는 자동 나가기의 미션 번호 (0 = 없음)</summary>
        int _leaveAfterScene;

        void SendAutoLeave(int m)
        {
            int stage = GhostX.Shared.Rules.MissionRules.ClearStageMap(m);
            Debug.Log(stage != 0
                ? $"[GhostX] 미션 {m} 클리어 → 자동 나가기 요청 (원작 0x553290 맵 {stage} — 게임 맵이 아니면 서버가 귀환 맵으로)"
                : $"[GhostX] 미션 {m} 클리어 → 자동 나가기 요청 (귀환 맵)");
            _pump.Send(new C2S_DungeonLeave());
        }

        void OpenRanking2(S2C_MissionResult r)
        {
            ClientData.Data.Missions.TryGetValue(r.MissionId, out var m);
            _missionRanking2.Open(m);
            _pump.Send(new C2S_MissionRankingReq { MissionId = r.MissionId });
        }

        void OpenRanking(int missionId)
        {
            if (_missionRanking == null) return;
            ClientData.Data.Missions.TryGetValue(missionId, out var m);
            // 원작: 미션 창 숨기고 랭킹 창 — 닫으면 그 미션 창을 다시 엶 (다시 여는 동작은 추정)
            _rankingReturnTo = _missionInfo != null && _missionInfo.Visible ? missionId : 0;
            _missionInfo?.Close();
            _missionRanking.Open(m);
            _pump.Send(new C2S_MissionRankingReq { MissionId = missionId });
        }

        void ReturnToMissionInfo()
        {
            int id = _rankingReturnTo;
            _rankingReturnTo = 0;
            if (id == 0 || _missionInfo == null || !ClientData.Data.Missions.TryGetValue(id, out var m)) return;
            _missionInfo.Open(m, _missionRecords.TryGetValue(id, out var rec) ? rec : null);
        }

        /// <summary>
        /// 원작 파티 창 갱신 0x6c38a1~0x6c38e3: 파티원 HP 0 이면 「부활의 생령 (파티)」 150000002 개수(0x715de0) &gt; 0 일 때 그 칸을 '부활 가능'으로 표시.
        /// 같은 맵 조건은 파티원 부활 창 목록(0x6c1c20)과 같게 봄(추정 — 칸 누름 쪽은 같은 맵 검사를 못 봄, 서버가 다시 판정).
        /// 원작 누름 쪽의 전역 [0x88f380]+0x1e54 ≠ 0 조건은 뜻을 못 읽어 넣지 않음
        /// </summary>
        bool PartyMemberRevivable(long id) =>
            S != null && !S.Dead && id != S.CharId && IsPartyMember(id) && S.CountInBag(PartyReviveItem) > 0
            && _others.TryGetValue(id, out var r) && r.Dead;

        void OpenPartyRevive()
        {
            if (_partyRevive == null) return;
            // 원작 0x6c1c20: 같은 맵의 쓰러진(HP 0) 파티원
            var dead = new List<(long, string)>();
            if (S.InParty)
                foreach (var pm in S.Party.Members)
                    if (pm.CharId != S.CharId && _others.TryGetValue(pm.CharId, out var r) && r.Dead) dead.Add((pm.CharId, pm.Name));
            if (dead.Count == 0) { Hud?.AddNotice("부활시킬 파티원이 없습니다."); return; }   // 서버 BadTarget 과 같은 문구
            _inv?.SetVisible(false);
            _partyRevive.Open(dead);
        }

        /// <summary>매 프레임: 연출 · 결과 창 시간, ESC = 위 창부터 닫기 (결과 연출은 건너뛰기)</summary>
        void UpdateMission()
        {
            float dt = Time.unscaledDeltaTime;
            if (_resultAfterScene != null && !GhostX.Client.QuestFx.ScenePending) { var wr = _resultAfterScene; _resultAfterScene = null; ShowMissionResult(wr); }   // QA-40
            _missionTitle?.Tick(dt);
            _missionScene?.Tick(dt);
            _missionResult?.Tick(dt);
            _missionRanking2?.Tick(dt);
            // 자동 나가기 중 결과 창 · 랭킹2 는 사용자가 안 닫아도 닫힘 (사용자 결정 2026-11-30 — 창을 띄운 채 버티지 못하게)
            if (_leaveAfterScene != 0 && !GhostX.Client.QuestFx.ScenePending && !GhostX.Client.QuestFx.Busy)
            {
                int lm = _leaveAfterScene; _leaveAfterScene = 0;
                if (s_missionLeaving && InDungeon) SendAutoLeave(lm);
            }
            if (s_missionLeaving)
            {
                _resultOpenFor = _missionResult != null && _missionResult.Visible ? _resultOpenFor + dt : 0f;
                _ranking2OpenFor = _missionRanking2 != null && _missionRanking2.Visible ? _ranking2OpenFor + dt : 0f;
                if (_resultOpenFor >= ResultAutoOkSeconds) { _resultOpenFor = 0f; Debug.Log("[GhostX] 미션 결과 창 자동 [확인] (자동 나가기)"); _missionResult.Close(); }
                else if (_ranking2OpenFor >= Ranking2AutoCloseSeconds) { _ranking2OpenFor = 0f; Debug.Log("[GhostX] 미션 랭킹 창 자동 닫기 (자동 나가기)"); _missionRanking2.Close(); }
            }
            var kb = Keyboard.current;
            if (kb == null || !kb.escapeKey.wasPressedThisFrame || (Hud != null && Hud.IsTyping)) return;
            if (_missionConfirm != null && _missionConfirm.Visible) _missionConfirm.Close(false);
            else if (_partyRevive != null && _partyRevive.Visible) _partyRevive.Close();
            else if (_missionScene != null && _missionScene.Playing) _missionScene.Skip();
            else if (_missionResult != null && _missionResult.Visible) _missionResult.Close();
            else if (_missionRanking2 != null && _missionRanking2.Visible) _missionRanking2.Close();
            else if (_missionRanking != null && _missionRanking.Visible) _missionRanking.Close();
        }
    }
}
