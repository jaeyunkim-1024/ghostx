using System.Collections.Generic;
using System.Text;
using GhostX.Client.UI.Hud;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using QuestLog = GhostX.Client.Quest.QuestLog;
using QuestNames = GhostX.Client.Quest.QuestNames;
using StoryQuestLabel = GhostX.Client.Quest.StoryQuestLabel;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 퀘스트 클라 (원작 흐름 — 01.Rebuild/03.원작_동작_분석/22-퀘스트_시스템.md). 서버 = GameWorld.Quest.cs, 메시지 0x0900~0x090A.
    /// - 기록: S2C_QuestList(접속 때 한 번) → QuestLog (씬이 바뀌어도 유지). 진행·수락·완료·포기 결과로 고침.
    /// - NPC 대화창 선택지 `[퀘스트] 제목`(s_00173) · `[퀘스트완료] 제목`(s_00172) → 퀘스트 대화(QuestDialogPanel, dlg.xml). 받을 수 있는/보고할 퀘스트는 공용 규칙으로 계산.
    /// - 진행창(progressquest.xml, OriginalHud.Quest): §7-1 규칙 — 제목 "(달성/보이는 수)", 제목 색 4종, 목표 줄 dlgOrder + (현재/목표) · (완료) · "임무완료! ○○에게 보고한다/연락한다" · 시간 초과, 미션 필터, 받을 수 있는 퀘스트 안내.
    /// - 알림(§7-7): 수락 s_01609 + dlgAcceptSys · 달성 s_01554(하늘색, ui_eft_05) + finish/MSG 말풍선 · 완료 s_01610 + dlgFinishSys + 보상 s_01951~01954 · 포기 s_01611(빨강) · 시간 초과 s_01555.
    ///   처치·수집마다의 "(현재/목표)" 채팅·머리 위 알림은 띄우지 않음 (사용자 규칙 — 진행창 숫자만).
    /// - 휴대폰: 전화(S2C_QuestPhoneCall) → 수락 대화(NPC 0), 휴대폰 퀘스트 창(L) — 목표 · 보상 · 남은 시간 · 포기(사용자 결정 12-01 피드백 #32: 원작 실패만 → 언제든) · 연락(휴대폰 보고).
    /// - 시간 제한 시계 quest_time.xml (395,126 · 20pt 굵게 HH:MM:SS) · NPC 머리 위 퀘스트 표시 = 원작 입체 글자 "!"·"?"(NpcQuestMark, 중국판 exe 0x5379f0 · 0x537dc0 — QA-41) · 조사 「D 조사한다」.
    /// - 연출은 QuestFx (M2): OnAccepted · OnReady(조사 목표 퀘스트가 진행 중이 될 때) · OnSuccess(조사 성공, 지점 code) · OnFinished · OnQuestRemoved · SetGuide(미션 메인 안내 상태).
    /// </summary>
    public sealed partial class TownController
    {
        const string QuestSkyBlue = "#00FFFF";   // 원작 시스템 문장 하늘색 0xff00ffff
        static readonly Color QuestSky = new Color(0f, 1f, 1f);
        static readonly Color QuestRed = new Color(1f, 0.35f, 0.35f);

        QuestDialogPanel _questDlg;
        QuestPhonePanel _questPhone;
        OriginalPanel _questTime;
        int _questDrawn = -1, _questDrawnLevel = -1;
        int _recogDrawn = -1, _recogLevel = -1;
        readonly Dictionary<int, NpcQuestMark> _recog = new Dictionary<int, NpcQuestMark>();
        readonly Queue<int> _phoneCalls = new Queue<int>();
        /// <summary>수락 요청을 보내고 답을 기다리는 퀘스트 (요청 없이 온 수락 결과 −16 = 휴대폰 전화 목록 가득 — 이슈 #21)</summary>
        readonly HashSet<int> _acceptAsked = new HashSet<int>();
        /// <summary>미션 메인 퀘스트 완료 뒤 자동으로 열 다음 퀘스트 (원작 autoQstFlg, 0x4977aa · 0x4860a4)</summary>
        int _autoNextQuest;
        /// <summary>가까운 조사 지점 (없으면 null) · 조사 중이면 끝나는 시각</summary>
        QuestTriggerPointDef _investPoint;
        float _investUntil;
        bool _invPrompt;

        QuestLog QLog => QuestLog.Of(S);
        bool QuestUiOpen => (_questDlg != null && _questDlg.Visible) || (_questPhone != null && _questPhone.Visible);

        void InitQuest()
        {
            if (Hud == null || ClientData.Data == null) return;
            _questDlg = new QuestDialogPanel(Hud.UiRoot)
            {
                Viewer = () => S,   // 보상 칸 설명창 (피드백 18)
                OnAccept = (q, npc) =>
                {
                    Debug.Log($"[GhostX] 퀘스트 수락 요청: {q.Id} {QuestRules.Plain(q.Title)} (NPC {npc})");
                    _acceptAsked.Add(q.Id);   // 이 결과는 내 수락 요청의 답 (요청 없이 온 −16 = 휴대폰 전화 목록 가득, 이슈 #21)
                    _pump.Send(new C2S_QuestAccept { QuestId = q.Id, NpcId = npc });
                },
                OnOfferDeclined = PhoneOfferDeclined,   // 전화 거절 → 10분 뒤 다시 전화 (12-03)
                OnComplete = (q, npc, picks) =>
                {
                    Debug.Log($"[GhostX] 퀘스트 완료 요청: {q.Id} {QuestRules.Plain(q.Title)} (NPC {npc}) 선택 보상 [{string.Join(",", picks)}]");
                    _pump.Send(new C2S_QuestComplete { QuestId = q.Id, NpcId = npc, Picks = picks });
                },
            };
            _questPhone = new QuestPhonePanel(Hud.UiRoot, () => QLog, () => S != null ? S.Level : 1)
            {
                Viewer = () => S,   // 보상 칸 설명창 (피드백 18)
                OnGiveUp = id => _pump.Send(new C2S_QuestGiveUp { QuestId = id }),
                OnCall = q => { _questPhone.SetVisible(false); OpenQuestFinish(q, 0); },
                OnReaccept = q => { _questPhone.SetVisible(false); OpenQuestOffer(q, 0); },   // 전화 온 퀘스트 다시 받기 (휴대폰, NPC 0)
                OnNotice = t => CubeSystemMessage(t, Color.white),
            };
            // 시간 제한 시계 (원작 quest_time.xml — 화면 기준점 0, 395,126)
            _questTime = new OriginalPanel(Hud.UiRoot, "quest_time.xml");
            if (_questTime.Loaded) _questTime.Root.style.display = DisplayStyle.None;
            Hud.UiRoot.RegisterCallback<GeometryChangedEvent>(_ => QuestTimeLayout());
            QuestTimeLayout();
            if (_dlg != null) _dlg.ExtraRows = QuestRows;   // NPC 대화창 선택지 (TownController.Npc.cs 의 _dlg)
            else Debug.LogError("[GhostX] NPC 대화창이 없어 퀘스트 선택지를 붙이지 못함 (InitNpcs 가 먼저 돌아야 함)");
            if (_me != null)
            {
                var prev = _me.InputBlocked;
                _me.InputBlocked = () => (prev != null && prev()) || QuestUiOpen || Time.time < _investUntil;
            }
            // 미션 맵 NPC (원작 list_mapnpclist 의 미션 줄 → mission_npcs.csv): 그 미션 맵(던전 인스턴스)에 서고 대화 · 퀘스트 줄이 됨. 모델 = 마을 NPC 와 같은 도감 모델(NpcCatalog)
            foreach (var n in ClientData.Data.MissionNpcs.Values)
                if (n.MapId == _mapId) SpawnNpc(n);
            foreach (var nv in _npcs) AddRecog(nv);
            _questDrawn = -1; _recogDrawn = -1;
        }

        void QuestTimeLayout()
        {
            if (_questTime == null || !_questTime.Loaded) return;
            float w = Hud.UiRoot.layout.width, h = Hud.UiRoot.layout.height;
            if (float.IsNaN(w) || w <= 0 || h <= 0) return;
            _questTime.Layout(w, h, Mathf.Clamp(h / 1080f, 0.6f, 2f));
        }

        // ------------------------------------------------------------------ 매 프레임

        void UpdateQuest()
        {
            if (_questDlg == null || S == null) return;
            _questDlg.Tick();
            _questPhone.Tick();
            var log = QLog;
            var kb = Keyboard.current;
            bool typing = Hud != null && Hud.IsTyping;
            // QA-25 「퀘스트 진행 창 : Ctrl + L」 = 진행창 켜고 끄기 (원작 중국판 exe 0x474a5e~0x474a9c: Ctrl 이 눌린 채 L → +0x84 진행창(progressQuest.xml) 보임 반대로)
            bool ctrlL = kb != null && !typing && kb.lKey.wasPressedThisFrame && (kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed);
            if (ctrlL) Hud?.Original?.ToggleQuest();
            else if (kb != null && !typing && (kb.lKey.wasPressedThisFrame || kb.endKey.wasPressedThisFrame) && !_questDlg.Visible) _questPhone.Toggle();   // 원작 도움말 "퀘스트 창 : L / End" (추정: 휴대폰 퀘스트 창)

            // 진행창 · NPC 표시는 기록·레벨이 바뀔 때만 다시
            if (log.Version != _questDrawn || S.Level != _questDrawnLevel) DrawQuestProgress(log);
            if (log.Version != _recogDrawn || S.Level != _recogLevel) RefreshRecog(log);
            TickRecog();

            // 시간 제한 시계
            if (_questTime != null && _questTime.Loaded)
            {
                int tq = log.TimedQuest();
                int remain = tq != 0 ? log.Remain(tq) : -1;
                _questTime.Root.style.display = remain >= 0 ? DisplayStyle.Flex : DisplayStyle.None;
                if (remain >= 0) _questTime.SetText("ID_QUESTTIME_TXT_TIMEBIG", QuestPhonePanel.Hms(remain));
            }

            // 휴대폰 전화: 다른 대화가 없을 때 수락 대화
            if (_phoneCalls.Count > 0 && !QuestUiOpen && !NpcUiOpen && !NpcTalkActive)   // NPC 대화 세션 중이면 끝난 뒤로 (QA #42)
            {
                int id = _phoneCalls.Dequeue();
                if (ClientData.Data.Quests.TryGetValue(id, out var q) && log.State(id) == QuestState.None) OpenQuestOffer(q, 0);   // PlayerName 도 채움 ([name] — 빈 이름이면 ", 나 루나야" 처럼 보였음)
            }
            // QA-48 휴대폰 보고 전화: 달성 1초 뒤, 다른 대화 · 장면이 없을 때 보고 대화(NPC 0). 닫아도 휴대폰 퀘스트 창(L) [전화보고] 로 다시
            if (_phoneReports.Count > 0 && Time.time >= _phoneReports.Peek().at && !QuestUiOpen && !NpcUiOpen && !NpcTalkActive && !QuestFx.ScenePending)
            {
                int id = _phoneReports.Dequeue().quest;
                if (ClientData.Data.Quests.TryGetValue(id, out var q) && log.State(id) == QuestState.Ready)
                {
                    Debug.Log($"[GhostX] 휴대폰 보고 전화: {id} {QuestRules.Plain(q.Title)} (원작 달성 → 휴대폰 울림 0x48754e)");
                    OpenQuestFinish(q, 0);
                }
            }
            // 자동 다음 퀘스트: 그 NPC 대화창이 열리면 바로 수락 대화로 (원작 0x4860a4)
            if (_autoNextQuest != 0 && _dlg != null && _dlg.Visible && _dlg.Npc != null &&
                ClientData.Data.Quests.TryGetValue(_autoNextQuest, out var nq) && QuestRules.NpcMatches(nq.AcceptNpc, _dlg.Npc.Id, _mapId))
            {
                _autoNextQuest = 0;
                if (QuestLog.Listed(QuestRules.CanAccept(ClientData.Data, nq, S.Level, log))) { _dlg.Close(); _questDlg.OpenOffer(nq, _dlg.Npc.Id); }   // 목록 꽉 참도 열고 수락 때 서버 −16 (이슈 #21)
            }

            _investPoint = FindInvestPoint(log);
            SyncPhoneSafe();
        }

        /// <summary>
        /// 전화 퀘스트 거절 (사용자 개선 2026-12-03): 전화로 온(Offered) 퀘스트 수락 대화(NPC 0)를 [거절] · 닫기 → 서버에 알림(서버가 10분 뒤 같은 조건이면 다시 전화)
        /// + 거절 순간 맵 이동 알림 자리(TownHud.Toast, 채팅 X)에 「10분 뒤 다시 전화가 걸려옵니다.」. NPC 앞 수락 대화 거절은 전화가 아니라 해당 없음
        /// </summary>
        void PhoneOfferDeclined(QuestDef q, int npc)
        {
            if (npc != 0 || q == null || !q.AcceptPhone || S == null) return;
            var log = QLog;
            if (log.State(q.Id) != QuestState.None || !log.Offered.Contains(q.Id))
            {
                Debug.LogWarning($"[GhostX] 전화 거절 알림 안 보냄: 퀘스트 {q.Id} (상태 {log.State(q.Id)} · 전화 온 기록 {log.Offered.Contains(q.Id)})");
                return;
            }
            _pump.Send(new C2S_QuestPhoneDecline { QuestId = q.Id });
            Debug.Log($"[GhostX] 전화 거절: {q.Id} {QuestRules.Plain(q.Title)} — 서버가 {QuestRules.PhoneRecallSeconds}초 뒤 전화 오는 방(맵 {q.ActivateMap})에서 다시 전화");
            if (Hud != null) Hud.Toast(QuestRules.PhoneRecallNotice, MapMoveToastColor, TownHud.ToastMapSeconds, TownHud.ToastMapFont);   // 맵 이동 알림과 같은 자리 · 모양
            else Debug.LogError($"[GhostX] HUD 가 없어 전화 거절 안내를 못 띄움: {QuestRules.PhoneRecallNotice}");
        }

        // ------------------------------------------------------------------ 전화 대화창 보호 (피드백 #39 2026-12-01 — 전화 받고 대화창이 켜진 동안 몬스터 상호작용 없음)
        /// <summary>서버에 알린 전화 대화 퀘스트 (0 = 없음)</summary>
        int _phoneSafeQuest;

        /// <summary>
        /// 휴대폰 대화(NPC 0 — 수락 제안 · 수락 뒤 대사 · 거절 대사 · 보고 대화)가 열려 있는 동안 C2S_SafeState(Phone). 창이 닫히면 바로 끝 알림.
        /// 서버는 자기가 건 전화(수락 제안 · 보고 전화)만 한 번 인정 — 휴대폰 퀘스트 창(L)에서 직접 다시 연 대화는 서버가 Warning 로그 남기고 보호 안 함
        /// </summary>
        void SyncPhoneSafe()
        {
            int want = _questDlg != null && _questDlg.Visible && _questDlg.Quest != null && _questDlg.NpcId == 0 ? _questDlg.Quest.Id : 0;
            if (want == _phoneSafeQuest) return;
            if (_phoneSafeQuest != 0)
            {
                _pump.Send(new C2S_SafeState { Kind = SafeKind.Phone, On = false, Id = _phoneSafeQuest });
                Debug.Log($"[GhostX] 전화 대화 보호 끝 알림: 퀘스트 {_phoneSafeQuest}");
            }
            _phoneSafeQuest = want;
            if (want == 0) return;
            _pump.Send(new C2S_SafeState { Kind = SafeKind.Phone, On = true, Id = want });
            Debug.Log($"[GhostX] 전화 대화 보호 요청: 퀘스트 {want} — 창이 닫힐 때까지 몬스터 상호작용 없음 (서버가 건 전화만 인정)");
        }

        // ------------------------------------------------------------------ NPC 대화창 선택지

        List<KeyValuePair<string, System.Action>> QuestRows(NpcDef npc)
        {
            var rows = new List<KeyValuePair<string, System.Action>>();
            if (S == null) return rows;
            var log = QLog;
            if (!log.Loaded) { Debug.LogWarning("[GhostX] 퀘스트 기록을 아직 못 받아 NPC 퀘스트 선택지를 뺌"); return rows; }
            foreach (var q in log.Reports(ClientData.Data, npc, _mapId))
            {
                var qq = q;
                rows.Add(new KeyValuePair<string, System.Action>($"[퀘스트완료] {StoryQuestLabel.PlainPrefix(q)}{QuestRules.Plain(q.Title)}", () => { _dlg.Close(); OpenQuestFinish(qq, npc.Id); }));   // s_00172
            }
            foreach (var q in log.Offers(ClientData.Data, npc, _mapId, S.Level))
            {
                var qq = q;
                rows.Add(new KeyValuePair<string, System.Action>($"[퀘스트] {StoryQuestLabel.PlainPrefix(q)}{QuestRules.Plain(q.Title)}", () => { _dlg.Close(); OpenQuestOffer(qq, npc.Id); }));   // s_00173
            }
            return rows;
        }

        void OpenQuestOffer(QuestDef q, int npcId)
        {
            Debug.Log($"[GhostX] 퀘스트 대화: {q.Id} {QuestRules.Plain(q.Title)} (NPC {npcId})");
            _questDlg.PlayerName = S.Name;
            _questDlg.OpenOffer(q, npcId);
        }

        void OpenQuestFinish(QuestDef q, int npcId)
        {
            Debug.Log($"[GhostX] 퀘스트 보고 대화: {q.Id} {QuestRules.Plain(q.Title)} (NPC {npcId})");
            _questDlg.PlayerName = S.Name;
            _questDlg.OpenFinish(q, npcId);
        }

        // ------------------------------------------------------------------ D 키 (TownController.Exits.TryUseExit 가 먼저 부름)

        /// <summary>퀘스트 창이 열려 있으면 D 를 먹고, 말 걸 NPC 가 없고 조사 지점 앞이면 조사 요청 (원작 안내 칸 2 「D 조사한다」)</summary>
        bool QuestTakesD()
        {
            if (QuestUiOpen) return true;
            if (_talkNpc != null || _investPoint == null || Time.time < _investUntil) return false;
            var t = _investPoint;
            Debug.Log($"[GhostX] 조사 요청: 퀘스트 {t.Quest} 지점 {t.Code}");
            _pump.Send(new C2S_QuestInvestigate { QuestId = t.Quest, Code = t.Code });
            return true;
        }

        /// <summary>조사 안내를 띄울지 (UpdateExits 가 대화 안내 다음 순위로 씀)</summary>
        bool QuestInvestPrompt => _investPoint != null && Time.time >= _investUntil && !QuestUiOpen;

        QuestTriggerPointDef FindInvestPoint(QuestLog log)
        {
            if (_meView == null || S.Dead || !log.Loaded) return null;
            var p = _meView.transform.position;
            QuestTriggerPointDef best = null;
            float bestD = QuestRules.InvestigateRange * QuestRules.InvestigateRange;
            foreach (var kv in log.Active)
            {
                if (kv.Value.State != QuestState.Progress || !ClientData.Data.Quests.TryGetValue(kv.Key, out var q)) continue;
                foreach (var t in q.TriggerPoints)
                {
                    if (!t.HasPos || t.MapId != _mapId) continue;
                    var o = q.Objectives.Find(x => x.Type == 4 && x.Code == t.Code);
                    if (o == null || log.Count(q.Id, o.Slot) >= o.Count) continue;
                    float dx = p.x - t.X, dz = p.z - t.Z, d = dx * dx + dz * dz;
                    if (d <= bestD) { bestD = d; best = t; }
                }
            }
            return best;
        }

        // ------------------------------------------------------------------ 서버 메시지

        bool HandleQuest(object msg)
        {
            var log = QLog;
            var d = ClientData.Data;
            switch (msg)
            {
                case S2C_QuestList l:
                    log.Apply(l);
                    Debug.Log($"[GhostX] 퀘스트 기록: 진행 중 {l.Active.Count} · 완료 비트 {l.DoneBits.Length}바이트");
                    foreach (var e in l.Active) QuestReadyFx(e);
                    return true;

                case S2C_QuestAcceptResult a:
                {
                    d.Quests.TryGetValue(a.QuestId, out var q);
                    bool asked = _acceptAsked.Remove(a.QuestId);
                    if (!asked && a.Result == (sbyte)QuestAcceptResult.ListFull)
                    {
                        // 이슈 #21: 휴대폰 퀘스트 전화가 올 때인데 목록이 꽉 참 — 원작 "전화 옴(퀘스트, 결과)" 결과 −16 → s_01961 (22 §4-3).
                        // 서버가 퀘스트마다 접속 중 한 번, 같은 때 여러 개면 하나만 보냄 (GameWorld.Quest.cs CheckPhoneQuests)
                        Debug.Log($"[GhostX] 휴대폰 퀘스트 {a.QuestId} 전화 못 받음 — 퀘스트 목록 가득");
                        CubeSystemMessage("퀘스트 목록이 가득찼습니다.", Color.white);   // s_01961
                        return true;
                    }
                    if (a.Result != 0)
                    {
                        Debug.LogWarning($"[GhostX] 퀘스트 수락 거절 ({a.Result}): {a.QuestId}");
                        CubeSystemMessage(AcceptText(a.Result), Color.white);
                        if (_questDlg.Visible && _questDlg.Quest != null && _questDlg.Quest.Id == a.QuestId) _questDlg.Close();
                        return true;
                    }
                    if (q == null) { Debug.LogError($"[GhostX] 수락한 퀘스트 {a.QuestId} 의 정의가 quests.csv 에 없음"); return true; }
                    log.Set(a.Progress);
                    Debug.Log($"[GhostX] 퀘스트 수락: {q.Id} {QuestRules.Plain(q.Title)}");
                    QuestTitleChat(q, " 퀘스트를 수락하였습니다.", Color.white);   // s_01609 (+ 메인스토리 태그) — 흰 줄이라 채팅 유지 (사용자 정정 12-02)
                    foreach (var pg in q.Pages("accept_sys")) QuestNotice(QuestRules.Plain(QuestRules.Format(pg.Text, S.Name)), QuestSky);
                    _questDlg.PlayerName = S.Name;
                    _questDlg.ShowAccepted(q);
                    QuestFx.OnAccepted(q.Id);
                    if (q.MissionMain) QuestFx.SetGuide(q.Id, 3);
                    if (a.Progress != null)
                    {
                        QuestReadyFx(a.Progress);
                        if (a.Progress.State == QuestState.Ready) QuestAchieved(q);   // type 3: 수락 즉시 달성 (원작 0x497453)
                    }
                    return true;
                }

                case S2C_QuestProgress pr:
                {
                    var e = pr.Progress;
                    var before = log.State(e.QuestId);
                    log.Set(e);
                    if (!d.Quests.TryGetValue(e.QuestId, out var q)) { Debug.LogError($"[GhostX] 진행 퀘스트 {e.QuestId} 의 정의가 quests.csv 에 없음"); return true; }
                    if (e.State == QuestState.Ready && before != QuestState.Ready)
                    {
                        // 조사 목표로 달성했으면 그 성공 연출 (조사 결과 Done 에서 이미 부름 — 여기선 달성 알림만)
                        QuestAchieved(q);
                    }
                    else if (e.State == QuestState.Failed && before != QuestState.Failed)
                    {
                        Debug.Log($"[GhostX] 시간 제한 퀘스트 실패: {q.Id} {QuestRules.Plain(q.Title)}");
                        // s_01555 원작 문장 그대로, 자리 = 화면 가운데 위 알림(채팅 X). 바로 뒤 서버가 자동 포기 → 「'제목' 퀘스트를 포기하였습니다.」(s_01611 빨강) 이어서 뜸 (GitHub #69, 12-05)
                        QuestNotice("시간 제한 퀘스트를 실패하였습니다.", Color.white);
                    }
                    // 처치·수집 1회마다는 알림 없음 (진행창 숫자만 — 사용자 규칙)
                    return true;
                }

                case S2C_QuestCompleteResult c:
                {
                    d.Quests.TryGetValue(c.QuestId, out var q);
                    if (c.Result != 0)
                    {
                        Debug.LogWarning($"[GhostX] 퀘스트 완료 거절 ({c.Result}): {c.QuestId}");
                        CubeSystemMessage(CompleteText(c.Result), Color.white);
                        return true;
                    }
                    log.MarkDone(c.QuestId);
                    if (q == null) { Debug.LogError($"[GhostX] 완료한 퀘스트 {c.QuestId} 의 정의가 quests.csv 에 없음"); return true; }
                    Debug.Log($"[GhostX] 퀘스트 완료: {q.Id} {QuestRules.Plain(q.Title)} · 경험치 {c.Exp} · {c.Money}원 · 아이템 {c.Items.Count}");
                    GhostX.Client.Audio.GxAudio.Play("ui_eft_19");   // 원작 완료 소리 (22 §4-6)
                    QuestTitleChat(q, " 퀘스트를 완료하였습니다.", Color.white);   // s_01610 (+ 메인스토리 태그) — 흰 줄이라 채팅 유지 (사용자 정정 12-02)
                    foreach (var pg in q.Pages("finish_sys")) QuestNotice(QuestRules.Plain(QuestRules.Format(pg.Text, S.Name)), QuestSky);
                    // 보상 3종(s_01951~01954)은 흰 줄 → 채팅 유지 (사용자 정정 12-02: 색 있는 안내만 화면 위로)
                    if (c.Exp > 0) QuestChat($"{c.Exp} 의 경험치를 받았습니다.", Color.white);   // s_01951
                    if (c.Money > 0) QuestChat($"{c.Money} 원을 받았습니다.", Color.white);       // s_01952
                    foreach (var it in c.Items)
                    {
                        var name = d.Items.TryGetValue(it.ItemId, out var idef) ? idef.Name : $"아이템 {it.ItemId}";
                        QuestChat($"{name}{Josa(name)} {it.Count}개 받았습니다.", Color.white);   // s_01953 을 / s_01954 를
                    }
                    QuestFx.OnFinished(q.Id);
                    // 미션 메인: 다음 메인 퀘스트(reqQuest = 이것)가 있으면 안내 상태 2 + autoQstFlg 면 자동 대화 (원작 0x497721~0x4977b3), 아니면 5
                    if (q.MissionMain)
                    {
                        if (c.NextQuest != 0 && d.Quests.TryGetValue(c.NextQuest, out var next) && next.ReqQuest == q.Id && next.MissionMain)
                        {
                            QuestFx.SetGuide(next.Id, 2);
                            if (c.AutoNext) _autoNextQuest = next.Id;
                        }
                        else QuestFx.SetGuide(q.Id, 5);
                    }
                    return true;
                }

                case S2C_QuestGiveUpResult g:
                {
                    if (g.Result != 0) { CubeSystemMessage("퀘스트 포기가 불가능합니다.", Color.white); return true; }   // s_01959
                    log.Remove(g.QuestId);
                    var title = d.Quests.TryGetValue(g.QuestId, out var q) ? QuestRules.Plain(q.Title) : g.QuestId.ToString();
                    if (q != null && q.AcceptPhone) log.AddOffered(g.QuestId);   // 서버도 상태 2 로 남김 — 다시 받기는 휴대폰 퀘스트 창
                    QuestNotice($"{QuestName(title)} 퀘스트를 포기하였습니다.", QuestRed);   // s_01611 (빨강)
                    QuestFx.OnQuestRemoved(g.QuestId);
                    return true;
                }

                case S2C_QuestInvestigateResult ir:
                {
                    if (ir.Result != 0)
                    {
                        Debug.LogWarning($"[GhostX] 조사 거절 ({(QuestInvestigateResult)ir.Result}): 퀘스트 {ir.QuestId} 지점 {ir.Code}");
                        _investUntil = 0f;
                        CubeSystemMessage("조사할 수 없는 물체입니다.", Color.white);   // s_01958
                        return true;
                    }
                    if (!ir.Done)
                    {
                        // 조사 시작: 그 자리에서 Ms 동안 (서버가 위치를 확인). 그동안 이동 잠금 (원작 진행 게이지는 27 문서 — 그림 미반입)
                        _investUntil = Time.time + ir.Ms / 1000f + 0.5f;
                        Debug.Log($"[GhostX] 조사 시작: 퀘스트 {ir.QuestId} 지점 {ir.Code} · {ir.Ms}ms");
                        return true;
                    }
                    _investUntil = 0f;
                    if (d.Quests.TryGetValue(ir.QuestId, out var q))
                    {
                        var o = q.Objectives.Find(x => x.Type == 4 && x.Code == ir.Code);
                        // 원작 조사 성공 채팅 "제목 : 목표이름" (§7-7) — 흰 줄이라 채팅 유지.
                        // 이슈 #34: 목표 이름이 빈 원작 자료(248 지점 33)는 「제목 : 」 대신 이름 칸을 빼고 제목만
                        var oname = o != null ? o.Name : null;
                        if (o == null) Debug.LogError($"[GhostX] 조사 성공 퀘스트 {q.Id} 지점 {ir.Code} 의 조사 목표가 quest_objectives.csv 에 없음");
                        QuestChat(string.IsNullOrWhiteSpace(oname) ? QuestName(QuestRules.Plain(q.Title)) : $"{QuestName(QuestRules.Plain(q.Title))} : {oname}", Color.white);
                    }
                    QuestFx.OnSuccess(ir.QuestId, ir.Code);   // 성공한 조사 지점 (조사 지점이 여럿인 퀘스트)
                    return true;
                }

                case S2C_QuestPhoneCall pc:
                    // 서버는 퀘스트마다 한 번 전화 (기록 = 상태 2). 거절 · 닫기(PhoneOfferDeclined)하면 10분 뒤 그 방에서 다시 전화(12-03), 그동안 휴대폰 퀘스트 창(L) · 전화 건 NPC 대화에서도 받음
                    Debug.Log($"[GhostX] 휴대폰 퀘스트 전화: {pc.QuestId}");
                    log.AddOffered(pc.QuestId);
                    if (!_phoneCalls.Contains(pc.QuestId) && !(_questDlg.Visible && _questDlg.Quest != null && _questDlg.Quest.Id == pc.QuestId))
                        _phoneCalls.Enqueue(pc.QuestId);
                    return true;
            }
            return false;
        }

        /// <summary>조사(type 4) 목표가 있는 퀘스트가 진행 중이면 trigger_cfg ready (QuestFx — 맵이 바뀌면 QuestFx 가 다시 적용)</summary>
        static void QuestReadyFx(QuestProgressInfo e)
        {
            if (e == null || e.State != QuestState.Progress || !ClientData.Data.Quests.TryGetValue(e.QuestId, out var q)) return;
            if (q.Objectives.Exists(o => o.Type == 4)) QuestFx.OnReady(q.Id);
        }

        /// <summary>달성 (원작 0x487390~): ui_eft_05 → "%s 퀘스트 조건이 충족되었습니다."(하늘색) → finish/MSG 말풍선 → 미션 메인 안내 4</summary>
        void QuestAchieved(QuestDef q)
        {
            Debug.Log($"[GhostX] 퀘스트 달성: {q.Id} {QuestRules.Plain(q.Title)}");
            GhostX.Client.Audio.GxAudio.Play("ui_eft_05");
            QuestNotice($"{QuestName(QuestRules.Plain(q.Title))} 퀘스트 조건이 충족되었습니다.", QuestSky);   // s_01554
            if (!string.IsNullOrEmpty(q.FinishMsg)) _loot?.ArmSay(QuestRules.Plain(QuestRules.Format(q.FinishMsg, S.Name)));   // 내 이름표 옆 말풍선 (LootFx 공용 칸)
            if (q.MissionMain) QuestFx.SetGuide(q.Id, 4);
            // QA-48: finish/phone=1 → 달성 순간 휴대폰이 울림 (원작 0x48754e: +0x5c4 = 1 → 휴대폰 개체 0x4b0ea0(퀘스트) · 0x4b0340(1.0초, 4)) — 수락 전화와 같은 개체 · 1초 뒤 보고 대화(NPC 0 = 휴대폰)
            if (q.FinishPhone && !q.FinishAuto) _phoneReports.Enqueue((q.Id, Time.time + PhoneReportDelay));
        }

        /// <summary>QA-48: 휴대폰 보고 전화 (퀘스트, 울릴 시각) — 원작 0x4b0340 의 1.0초</summary>
        readonly Queue<(int quest, float at)> _phoneReports = new Queue<(int, float)>();
        const float PhoneReportDelay = 1f;

        void QuestChat(string text, Color color)
        {
            if (Hud != null) Hud.AddQuestChat(text, color);
            else Debug.LogError($"[GhostX] HUD 가 없어 퀘스트 알림을 못 띄움: {text}");
        }

        /// <summary>
        /// 색 있는 퀘스트 안내 (하늘색 달성 s_01554 · accept_sys/finish_sys, 빨강 포기 s_01611) — 사용자 지정 2026-12-02(정정: 색 있는 안내만, 흰 줄은 채팅):
        /// 채팅창 대신 맵 이동 알림과 같은 화면 가운데 위 일시 알림(TownHud.Toast, 쌓임 · 흐려짐 그대로). 문구 · 색은 원작(22 §7-7) 그대로, 위치만 다름
        /// </summary>
        void QuestNotice(string text, Color color)
        {
            if (Hud != null) Hud.Toast(text, color, TownHud.ToastQuestSeconds, TownHud.ToastQuestFont);
            else Debug.LogError($"[GhostX] HUD 가 없어 퀘스트 알림을 못 띄움: {text}");
        }

        /// <summary>퀘스트 이름 = 고유명사 → 작은따옴표 (사용자 지정 2026-12-02, 맵 이름과 같은 규칙)</summary>
        static string QuestName(string plainTitle) => $"'{plainTitle}'";

        /// <summary>퀘스트 제목이 든 채팅 (흰 줄) — 메인스토리면 제목 앞 [메인스토리] 색 태그 (STORY). rest = 제목 뒤 원작 문장(서식 없는 글)</summary>
        void QuestTitleChat(QuestDef q, string rest, Color color)
        {
            string plain = QuestName(QuestRules.Plain(q.Title));
            if (!q.Story) { QuestChat(plain + rest, color); return; }
            if (Hud != null) Hud.AddQuestChatRich(StoryQuestLabel.Rich(q, plain) + StoryQuestLabel.Esc(rest), color);
            else Debug.LogError($"[GhostX] HUD 가 없어 퀘스트 알림을 못 띄움: {plain}{rest}");
        }

        /// <summary>을/를 (원작 s_01953 / s_01954 — 이름 마지막 글자 받침)</summary>
        static string Josa(string s)
        {
            if (string.IsNullOrEmpty(s)) return "를";
            char c = s[s.Length - 1];
            return c >= 0xAC00 && c <= 0xD7A3 && (c - 0xAC00) % 28 != 0 ? "을" : "를";
        }

        static string AcceptText(sbyte r) => (QuestAcceptResult)r switch
        {
            QuestAcceptResult.AlreadyDone => "이미 완료된 퀘스트 입니다.",                 // s_01941
            QuestAcceptResult.InProgress => "지금 진행중인 퀘스트 입니다.",               // s_01942
            QuestAcceptResult.ReqQuest => "선행 퀘스트가 수행이 되지 않았습니다.",         // s_01943
            QuestAcceptResult.TimeLimitOne => "시간 제한 퀘스트는 1개만 수행할 수 있습니다.", // s_01937
            QuestAcceptResult.Condition => "퀘스트를 받는 조건이 맞지 않습니다.",          // s_01939
            QuestAcceptResult.Level => "퀘스트를 수행하는데 적합한 레벨이 아닙니다.",      // s_01940
            QuestAcceptResult.ListFull => "퀘스트 목록이 꽉 찼습니다.",                   // s_01938
            _ => $"#0x00000015 Error 코드 {r}",                                          // s_01944
        };

        static string CompleteText(sbyte r) => (QuestCompleteResult)r switch
        {
            QuestCompleteResult.NotDone => "퀘스트가 완료되지 않았습니다.",               // s_01946
            QuestCompleteResult.NoSpace => "보상을 받기위한 공간이 부족 합니다.",          // s_01947
            QuestCompleteResult.TimeOver => "시간내로 퀘스트를 완료하지 못했습니다.",       // s_01949
            QuestCompleteResult.Trading => "거래중 일때는 퀘스트 완료를 할 수 없습니다.",   // s_01948
            _ => $"#0x00000017 Error 코드 {r}",                                          // s_01950
        };

        // ------------------------------------------------------------------ 진행창 (progressquest.xml, 22 §7-1)

        void DrawQuestProgress(QuestLog log)
        {
            _questDrawn = log.Version;
            _questDrawnLevel = S.Level;
            var panel = Hud != null ? Hud.Original?.Quest : null;
            if (panel == null) return;
            var his = panel.Get<ScrollView>("ID_PROGRESSQUEST_HIS_QUEST");
            if (his == null) { Debug.LogError("[GhostX] 진행창 ID_PROGRESSQUEST_HIS_QUEST 가 없음"); return; }
            var d = ClientData.Data;
            int mission = MissionIdOfMap(_mapId);   // 원작 규칙: 미션 맵 = 미션×10000 + 맵, 4자리 보스 맵(1007 등)은 미션 맵 표 (C2 2026-11-29)
            Hud.Original.BeginQuestRefill();   // #44 다시 채우는 동안 스크롤 값 저장 안 함 (맵 이동 · 같은 맵 갱신 모두)
            his.Clear();
            int shown = 0, ready = 0;
            foreach (var id in ProgressOrder(log, mission))
            {
                if (!d.Quests.TryGetValue(id, out var q)) continue;
                shown++;
                var e = log.Active[id];
                if (e.State == QuestState.Ready) ready++;
                AddProgressTitle(his, StoryQuestLabel.Rich(q, QuestRules.Plain(q.Title)), ColorOf(QuestRules.TitleColor(q, S.Level)), QuestPlaceText(log, q, e.State));   // 메인스토리 태그 (STORY) · 미션·맵 표기 (12-03)
                var first = q.Objective(1);
                if (e.State == QuestState.Ready && (first == null || first.Type != 3))
                {
                    var npc = QuestNames.Npc(q.FinishNpc);
                    if (q.FinishNpc == 0 || string.IsNullOrEmpty(npc)) AddProgressLine(his, "- 완료NPC 미설정 운영자에게 문의!!", Color.white);   // s_00568
                    else AddProgressLine(his, q.FinishPhone ? $"- 임무완료! {npc}에게 연락한다." : $"- 임무완료! {npc}에게 보고한다.", Color.white);   // s_00566 · s_00567
                }
                else if (e.State == QuestState.Failed)
                    AddProgressLine(his, "- <color=#FF6A6A>퀘스트의 제한 시간을 초과하였습니다.</color>", Color.white, rich: true);   // s_00569
                else
                {
                    foreach (var o in q.Objectives)
                    {
                        if (string.IsNullOrEmpty(o.OrderText)) continue;
                        int cur = log.Count(q.Id, o.Slot);
                        var sb = new StringBuilder(NpcDialogPanel.ToRich(QuestRules.Format(o.OrderText, S.Name)).Replace("\n", " "));
                        if (o.Type != 4 && o.Count > 0) sb.Append($" ({cur}/{o.Count})");
                        bool done = o.Type != 3 && cur >= o.Count;
                        AddProgressLine(his, done ? $"- {sb} (완료)" : $"- {sb}", Color.white, rich: true);   // s_00570
                    }
                }
                AddProgressLine(his, " ", Color.white);
            }
            if (mission == 0) AddGuideLines(his, log);
            else AddMissionPhoneLines(his, log, mission);
            panel.SetText("ID_PROGRESSQUEST_TXT_TITLE", $"퀘스트 진행창 ({ready}/{shown})");   // s_00571
            Hud.Original.EndQuestRefill();     // #44 기억한 스크롤 위치로 (배치 끝난 뒤 GeometryChangedEvent 에서 다시, 내용이 짧으면 끝으로 클램프)
        }

        static int MissionIdOfMap(int mapId) => ClientData.Data.MissionOfMap(mapId)?.Id ?? (mapId >= 10000 ? mapId / 10000 : 0);

        /// <summary>
        /// 진행창에 보일 퀘스트 순서. 원작(22 §7-1, 0x70c491~): 미션 밖 = missioncode 0 인 것만 / 미션 안 = missioncode ≠ 0 · fieldmission = 지금 미션 · 9999 만 (일반 퀘스트 숨김).
        /// 사용자 개선(12-03 「미션에 들어가면 미션퀘만 보이고 일반퀘가 안 보이더라. 이거 고쳐.」): 미션 안에서도 일반 퀘스트를 보임 — 원작이 보이던 미션퀘 먼저(번호 순),
        /// 그 아래 나머지 일반 퀘스트(번호 순, 추천으로 정한 순서). 미션 밖은 원작 그대로. 제목 숫자 (달성/보이는 수)는 보이는 것 전부로 셈
        /// </summary>
        static List<int> ProgressOrder(QuestLog log, int mission)
        {
            var d = ClientData.Data;
            var ids = new List<int>(log.Active.Keys);
            ids.Sort();
            var first = new List<int>();
            var rest = new List<int>();
            foreach (var id in ids)
            {
                if (!d.Quests.TryGetValue(id, out var q)) continue;
                bool original = mission == 0 ? q.Mission == 0 : (q.Mission != 0 || q.FieldMission == mission || q.FieldMission == 9999);
                if (original) first.Add(id);
                else if (mission != 0) rest.Add(id);   // 미션 안 일반 퀘스트 (사용자 개선 12-03)
            }
            first.AddRange(rest);
            return first;
        }

        /// <summary>
        /// 이슈 #48 (2026-12-03, 리메이크 개선): 미션 안 진행창에도 전화 대기 안내. 원작은 받을 수 있는 퀘스트 안내(0x70bad0)를 미션 밖에서만 보여 줘서
        /// 미션 안 전화 퀘스트(예 95 「솔직하게 말하면 용서해준다『5/8』」 = '지하철 객실1' 에 3초)를 놓치면 알 길이 없었음 → 원작 문장 s_00562 그대로,
        /// 맵 이름 '작은따옴표'. 일반 규칙: 전화 오는 방(activate_map)이 지금 미션 안 + 아직 전화 안 옴(Offered 아님) + 지금 받을 수 있음(서버 CheckPhoneQuests 와 같은 CanAccept).
        /// 같은 방은 한 줄. 전화 규칙 · 데이터는 원작 그대로 (22 §7-1 · 30 미션 진행).
        /// </summary>
        void AddMissionPhoneLines(ScrollView his, QuestLog log, int mission)
        {
            var d = ClientData.Data;
            var seen = new HashSet<int>();
            var lines = new List<string>();
            var list = new List<QuestDef>(d.Quests.Values);
            list.Sort((a, b) => a.Id.CompareTo(b.Id));
            foreach (var q in list)
            {
                if (!q.AcceptPhone || log.Offered.Contains(q.Id) || !log.InPhase(q)) continue;
                if (MissionIdOfMap(q.ActivateMap) != mission) continue;
                if (!QuestLog.Listed(QuestRules.CanAccept(d, q, S.Level, log))) continue;
                if (!seen.Add(q.ActivateMap)) continue;
                lines.Add($"- '<color=#6FC8FF>{QuestNames.Map(q.ActivateMap)}</color>'에서 <color=#6FC8FF>전화</color>를 기다린다.");   // s_00562
            }
            if (lines.Count == 0) return;
            AddProgressLine(his, "퀘스트는 나의 힘", new Color(0.29f, 0.8f, 0.04f));   // s_00560 (초록 머리말 — 원작 안내 묶음 머리말 그대로)
            foreach (var l in lines) AddProgressLine(his, l, Color.white, rich: true);
        }

        /// <summary>
        /// 받을 수 있는 것 안내 (원작 0x70bad0, 미션 밖에서만). "퀘스트는 나의 힘"(s_00560) + fieldquest 퀘스트마다 맵의 NPC 에게 간다(s_00563) / 맵에서 전화를 기다린다(s_00562), 같은 (맵, NPC) 는 한 줄.
        /// 그 앞에 미션 안내("미션! 강행돌파!" s_00559 + s_00557/00558) — 들어갈 수 있고 클리어 퀘스트(ok_quest)를 아직 안 끝낸 미션 (Shared MissionRules.GuideListed, 2026-11-30).
        /// </summary>
        void AddGuideLines(ScrollView his, QuestLog log)
        {
            var d = ClientData.Data;
            // 미션 안내 (원작 0x70bad0 첫 묶음, 22 §7-1): 들어갈 수 있고 아직 안 깬 미션 → 시티맵에서 다시 들어가는 길
            // (2026-11-30 「첫 퀘스트에서 죽으니까 메인퀘가 날라갔다」 — 미션 퀘스트는 남아 있지만 미션 밖 진행창은 원작대로 숨김, 이 안내가 없었음)
            var missionLines = new List<string>();
            var missions = new List<MissionDef>(d.Missions.Values);
            missions.Sort((a, b) => a.Id.CompareTo(b.Id));
            foreach (var m in missions)
            {
                if (m.Phase > log.ContentPhase || !MissionEnterable(d, m) || !MissionRules.GuideListed(m, S.Level, q => log.IsDone(q))) continue;
                var raw = m.Id < 1000 ? $"- [blue]시티맵[/blue]에 입장하여 [blue]미션{m.Id}[/blue][object] 클리어한다."   // s_00557
                                      : $"- [blue]시티맵[/blue]에 입장하여 [blue]{m.Title}[/blue][object] 클리어한다.";   // s_00558
                missionLines.Add(NpcDialogPanel.ToRich(QuestRules.Format(raw, S.Name)));
            }
            if (missionLines.Count > 0)
            {
                AddProgressLine(his, "미션! 강행돌파!", new Color(0.29f, 0.8f, 0.04f));   // s_00559 (초록 머리말)
                foreach (var l in missionLines) AddProgressLine(his, l, Color.white, rich: true);
            }
            var seen = new HashSet<long>();
            var lines = new List<string>();
            var list = new List<QuestDef>(d.Quests.Values);
            list.Sort((a, b) => a.Id.CompareTo(b.Id));
            foreach (var q in list)
            {
                if (!q.GuideListed || q.Daily || !log.InPhase(q)) continue;
                if (!QuestLog.Listed(QuestRules.CanAccept(d, q, S.Level, log))) continue;   // 목록 꽉 참도 안내 (이슈 #21 — 숨기면 「더 이상 받을 수 있는 퀘스트가 없습니다」로 잘못 보임)
                // 이슈 #3 (2026-12-02): 이미 전화가 온(서버 상태 2 — 퀘스트마다 한 번, 22 §12) 휴대폰 퀘스트는 다시 전화가 안 오고 전화 건 NPC 대화 ·
                // 휴대폰 퀘스트 창에서 받음(QuestLog.Offers) → 「전화를 기다린다」 대신 원작 NPC 문장(s_00563)으로, 맵 = 그 NPC 가 선 맵 (예 54 → 화이트오로라 기지의 트위너)
                bool phone = q.AcceptPhone && !log.Offered.Contains(q.Id);
                int mapId = q.ActivateMap;
                if (q.AcceptPhone && !phone)
                {
                    if (d.Npcs.TryGetValue(q.AcceptNpc, out var caller)) mapId = caller.MapId;
                    else Debug.LogError($"[GhostX] 전화 온 퀘스트 {q.Id} 의 수락 NPC {q.AcceptNpc} 가 npcs.csv 에 없음 → 안내 맵을 받는 맵 {q.ActivateMap} 으로 표시");
                }
                long key = (long)mapId * 100000000L + (phone ? 0 : q.AcceptNpc);
                if (!seen.Add(key)) continue;
                var map = QuestNames.Map(mapId);
                lines.Add(phone ? $"- <color=#6FC8FF>{map}</color>에서 <color=#6FC8FF>전화</color>를 기다린다."
                                : $"- <color=#6FC8FF>{map}</color>의 <color=#6FC8FF>{QuestNames.Npc(q.AcceptNpc)}</color>에게 간다.");
            }
            if (lines.Count == 0)
            {
                if (missionLines.Count > 0) return;   // 미션 안내가 있으면 "더 이상 없음" 문구는 안 띄움 (원작: 둘 다 없을 때만 — 22 §7-1)
                AddProgressLine(his, "더 이상 받을 수 있는 퀘스트가 없습니다.", Color.white);   // s_00564
                AddProgressLine(his, "몬스터 사냥을 통해 레벨을 올리세요.", Color.white);        // s_00565
                return;
            }
            AddProgressLine(his, "퀘스트는 나의 힘", new Color(0.29f, 0.8f, 0.04f));   // s_00560 (초록 머리말)
            foreach (var l in lines) AddProgressLine(his, l, Color.white, rich: true);
        }

        /// <summary>
        /// 진행창 제목 뒤 미션·맵 표기 (사용자 요청 2026-12-03, 리메이크 개선 — 원작 진행창엔 없음): 「 - 미션 N - '맵'」, 미션 밖이면 「 - '맵'」.
        /// 12-04 사용자 「{미션} - {맵} - {몬스터}」: 뒤에 대상(처치 · 수집 몬스터 / NPC) 「 - 이름」 (Shared QuestPlaceRules.TargetName).
        /// 맵 = 지금 단계 목표를 해야 하는 맵 (Shared QuestPlaceRules — 남은 첫 목표의 몬스터 스폰 맵 · 지정 맵 · NPC 맵 · 조사 지점 맵, 달성 = 완료 NPC 맵),
        /// 여럿이면 지금 맵 → 퀘스트 미션 안 → 필드 순 첫째. 미션 표기 1~999 = 「미션 N」, 1000 이상(미궁·보스 던전) = 이름 (원작 mission.xml 표기).
        /// 덧붙인 부분만 노랑 #EBC738 (HUD 몬스터 이름 · 데미지 숫자 노랑 — TownHud.MonsterNameColor), 제목 색 · [메인스토리] 태그는 그대로. 같은 글꼴 · 크기(같은 Label).
        /// 휴대폰 보고 · 자동 완료 · 시간 초과 · 콤보/합성 목표 = 장소 없음 → 표기 없음. 데이터로 못 정하면 Error 로그(퀘스트마다 한 번) + 표기 없음
        /// </summary>
        string QuestPlaceText(QuestLog log, QuestDef q, QuestState state)
        {
            var d = ClientData.Data;
            int map = QuestPlaceRules.TargetMap(d, q, state, slot => log.Count(q.Id, slot), _mapId, out var why);
            if (map == QuestPlaceRules.Unknown)
            {
                if (s_placeErr.Add(q.Id)) Debug.LogError($"[GhostX] 진행창 퀘스트 {q.Id} '{QuestRules.Plain(q.Title)}': 목표 맵을 데이터로 정하지 못해 미션·맵 표기를 붙이지 않음 — {why}");
                return "";
            }
            if (map == QuestPlaceRules.None) return "";
            // 12-04 사용자 「퀘스트 제목 옆에 {미션} - {맵} - {몬스터}」: 처치 · 수집 = 그 맵에 배치된 목표 몬스터(번호 기준 — 같은 이름 필드판/미션판 안 섞음),
            // 지정 맵 처치 = 그 맵 몬스터, NPC 대화 · 달성 = NPC 이름, 조사 = 대상 없음(맵까지만). 못 정하면 Error 로그 + 맵까지만
            var target = QuestPlaceRules.TargetName(d, q, state, slot => log.Count(q.Id, slot), map, out var whyName);
            if (target == null)
            {
                if (s_targetErr.Add(q.Id)) Debug.LogError($"[GhostX] 진행창 퀘스트 {q.Id} '{QuestRules.Plain(q.Title)}': 대상(몬스터 · NPC) 이름을 데이터로 정하지 못해 미션·맵까지만 표기 — {whyName}");
                target = "";
            }
            var text = QuestPlaceRules.Suffix(QuestPlaceRules.MissionLabel(d, map), PlaceMapName(q, state, log, map), target);
            return $"<color={QuestPlaceHex}>{text.Replace("<", "&lt;")}</color>";
        }

        /// <summary>
        /// F-09 (게시판 #103, 12-05): 진행창 장소 맵 이름 — 원작 반쪽 맵(154 한 맵을 15층 · 43층 관제실 두 판으로 씀)에서 남은 조사 목표 지점이 있으면
        /// 그 지점 반쪽의 원작 미니맵 이름(퀘스트 182 「43층 관제실 서버」 → '43층 관제실'). 그 밖은 maps.csv 이름
        /// </summary>
        static string PlaceMapName(QuestDef q, QuestState state, QuestLog log, int map)
        {
            if (state == QuestState.Progress)
                foreach (var o in q.Objectives)
                {
                    if (o.Type != 4 || log.Count(q.Id, o.Slot) >= o.Count) continue;
                    foreach (var t in q.TriggerPoints)
                        if (t.Code == o.Code && t.MapId == map && t.HasPos)
                        {
                            var sec = GhostX.Client.UI.Hud.MapUiMinimap.SectionName(map, new Vector3(t.X, t.Y, t.Z));
                            if (!string.IsNullOrEmpty(sec)) return sec;
                        }
                    break;   // 남은 첫 목표만 (QuestPlaceRules 와 같은 순서)
                }
            return QuestNames.Map(map);
        }

        const string QuestPlaceHex = "#EBC738";
        static readonly HashSet<int> s_placeErr = new HashSet<int>();
        static readonly HashSet<int> s_targetErr = new HashSet<int>();

        /// <summary>
        /// 제목 줄 = 제목 + 미션·맵 표기를 같은 줄에 (12-03 사용자 「같은 선상」): 줄바꿈 없이 한 줄. 진행창 본문 폭(원작 history 250px)을 넘으면 제목 쪽 끝을 「…」 로 줄이고
        /// 미션·맵 표기는 다 보이게 둠 (1차 맵 표기 단계 2138 중 약 절반이 폭을 넘음 — 표기를 줄이면 요청한 맵 이름이 가려짐). 원작 진행창의 긴 줄 처리는 미확인
        /// </summary>
        static void AddProgressTitle(ScrollView his, string titleRich, Color color, string placeRich)
        {
            var row = new VisualElement { pickingMode = PickingMode.Ignore };
            row.style.flexDirection = FlexDirection.Row;
            row.style.overflow = Overflow.Hidden;
            row.style.minHeight = 14;
            row.style.marginTop = 0; row.style.marginBottom = 0; row.style.paddingTop = 0; row.style.paddingBottom = 0;
            Label Part(string t)
            {
                var l = new Label(t) { pickingMode = PickingMode.Ignore, enableRichText = true };
                l.style.fontSize = 12;   // 원작 HIS_QUEST 12pt · 줄 간격 14 (제목 · 표기 같은 글꼴 · 크기)
                l.style.whiteSpace = WhiteSpace.NoWrap;
                l.style.marginLeft = 0; l.style.marginRight = 0; l.style.marginTop = 0; l.style.marginBottom = 0;
                l.style.paddingLeft = 0; l.style.paddingRight = 0; l.style.paddingTop = 0; l.style.paddingBottom = 0;
                return l;
            }
            var title = Part(titleRich);
            title.style.color = color;
            title.style.flexShrink = 1; title.style.minWidth = 0;
            title.style.overflow = Overflow.Hidden; title.style.textOverflow = TextOverflow.Ellipsis;
            row.Add(title);
            if (!string.IsNullOrEmpty(placeRich))
            {
                var place = Part(placeRich);
                place.style.flexShrink = 0;
                // 12-04 대상(몬스터) 이름까지 붙으며 표기만으로 폭을 넘는 단계가 생김(1차 2337 중 어림 182) → 표기는 줄의 70% 까지, 넘으면 그 칸 안에서 다음 줄로
                // (잘리지 않고 다 보임, 제목은 남은 30% 에서 「…」). 짧은 표기는 지금처럼 한 줄 그대로
                place.style.maxWidth = Length.Percent(70);
                place.style.whiteSpace = WhiteSpace.Normal;
                row.Add(place);
            }
            his.Add(row);
        }

        static void AddProgressLine(ScrollView his, string text, Color color, bool rich = false)
        {
            var l = new Label(rich ? text : text.Replace("<", "&lt;")) { pickingMode = PickingMode.Ignore, enableRichText = true };
            l.style.fontSize = 12;   // 원작 HIS_QUEST 12pt · 줄 간격 14
            l.style.color = color;
            l.style.whiteSpace = WhiteSpace.Normal;
            l.style.marginTop = 0; l.style.marginBottom = 0; l.style.paddingTop = 0; l.style.paddingBottom = 0;
            l.style.minHeight = 14;
            // 12-04 v1.0.15 에 넣었던 검은 외곽선 1px 은 12px 글자를 뭉개 「글씨 안 보임」 → 사용자 지시로 원래대로 제거 (다시 넣지 말 것)
            his.Add(l);
        }

        static Color ColorOf(uint c) => new Color(((c >> 16) & 0xff) / 255f, ((c >> 8) & 0xff) / 255f, (c & 0xff) / 255f, 1f);

        // ------------------------------------------------------------------ NPC 머리 위 퀘스트 표시 (QA-41)
        // 원작(중국판 exe 0x5379f0 · 0x537dc0) = 입체 글자 "!"·"?" (초록 · 진행 중 회색) + 5초 주기 커졌다 작아짐/통통 튐 — NpcQuestMark.
        // interface/NPCRecog.png(노란 요괴병기 그림)는 원작이 불러만 놓고 그리지 않는 그림이라 쓰지 않음.

        void AddRecog(NpcView nv)
        {
            if (nv?.View == null || _recog.ContainsKey(nv.Def.Id)) return;
            var view = nv.View;
            _recog[nv.Def.Id] = NpcQuestMark.Create(view.transform, () => view != null ? view.BodyTop : 1.7f, ToonShader);
        }

        void RefreshRecog(QuestLog log)
        {
            _recogDrawn = log.Version;
            _recogLevel = S.Level;
            foreach (var nv in _npcs)
            {
                if (!_recog.TryGetValue(nv.Def.Id, out var mark) || mark == null) continue;
                // 0 받을 수 있음 "!" · 1 진행 중 퀘스트의 완료 NPC 회색 "?" · 2 보고 가능 "?" · −1 없음 (원작 상태 2 · 3 · 4 · 0)
                mark.Show(log.RecogCell(ClientData.Data, nv.Def, _mapId, S.Level));
            }
        }

        void TickRecog()
        {
            var cam = Hud != null ? Hud.Cam : null;
            float dt = Time.deltaTime;
            foreach (var mark in _recog.Values)
                if (mark != null) mark.Tick(cam, dt);
        }
    }
}
