using GhostX.Client.UI.Hud;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.Town
{
    /// <summary>
    /// PARTYQ (2026-11-29): 파티 찾기(원작 「파티매칭 시스템」, 36-파티_찾기.md) + 휴대폰 퀘스트 [진행창] · [다시듣기] · 상세 창 (22-퀘스트_시스템.md §13).
    /// - 퀘스트 진행창 제목 줄 [파티매칭 시스템](BTN_PARTYMATCHING) → 파티매칭 창 → [신청] → C2S_PartyMatchApply.
    ///   신청 중이면 같은 자리 [매칭신청 취소](BTN_CANCELPM) → 확인 상자 「파티매칭을 중지하시겠습니까?」(s_01514) → C2S_PartyMatchCancel,
    ///   창 위 알림 줄 SPR_MSGBACK + TXT_MSG 「미션 N 파티 매칭 신청 중」(u_00349).
    /// - 결과 문장 = 원작 메시지 상자 [확인] (원작 0x49bed0 종류 3 — 0x5bc710 결과표). 0(신청됨)은 문장 없이 알림 줄만.
    /// - 휴대폰 퀘스트 창 [진행창] = 진행창 켜고 끄기(원작 0x480d2e), [다시듣기] = 고른 퀘스트 dlgQuest 를 상세 창으로(원작 0x498840).
    /// 초기화 = TownController.Start(InitPartyQ — InitQuest 뒤), 메시지 = Handle(HandlePartyQ), 매 프레임 = Combat Update(UpdatePartyQ).
    /// </summary>
    public sealed partial class TownController
    {
        const string PmBtnOpen = "ID_PROGRESSQUEST_BTN_PARTYMATCHING", PmBtnCancel = "ID_PROGRESSQUEST_BTN_CANCELPM",
            PmMsgBack = "ID_PROGRESSQUEST_SPR_MSGBACK", PmMsg = "ID_PROGRESSQUEST_TXT_MSG";

        PartyMatchPanel _partyMatch;
        QuestDetailPanel _questDetail;
        ConfirmBox _pmBox;
        /// <summary>파티매칭 신청 중인 미션 (0 = 신청 안 함). 서버 결과로만 바뀜</summary>
        int _pmMission;

        bool PartyQUiOpen => (_partyMatch != null && _partyMatch.Visible) || (_questDetail != null && _questDetail.Visible) || (_pmBox != null && _pmBox.Visible);

        void InitPartyQ()
        {
            if (Hud == null || ClientData.Data == null) return;
            _pmBox = new ConfirmBox(Hud.UiRoot);
            _partyMatch = new PartyMatchPanel(Hud.UiRoot)
            {
                OnApply = id =>
                {
                    Debug.Log($"[GhostX] 파티매칭 신청 요청: 미션 {id}");
                    _pump.Send(new C2S_PartyMatchApply { MissionId = id });
                },
            };
            _questDetail = new QuestDetailPanel(Hud.UiRoot);
            if (_questPhone != null)
            {
                _questPhone.OnRepeat = q => { _questDetail.PlayerName = S != null ? S.Name : ""; _questDetail.Open(q); };
                _questPhone.OnStageMap = () =>
                {
                    var o = Hud.Original;
                    if (o != null) o.ToggleQuest();
                    else Debug.LogError("[GhostX] [진행창] 단추: 원작 HUD(퀘스트 진행창)가 없음");
                };
            }
            else Debug.LogError("[GhostX] 휴대폰 퀘스트 창이 없어 [진행창] · [다시듣기] 를 붙이지 못함 (InitQuest 가 먼저 돌아야 함)");

            var orig = Hud.Original;
            if (orig != null && orig.Quest.Loaded)
            {
                orig.Quest.OnClick(PmBtnOpen, () => { Audio.GxAudio.Play("ui_btn_01"); _partyMatch.Toggle(); });
                orig.Quest.OnClick(PmBtnCancel, () =>
                {
                    Audio.GxAudio.Play("ui_btn_01");
                    _pmBox.Ask(PartyMatchRules.CancelAsk, () => _pump.Send(new C2S_PartyMatchCancel()));
                });
            }
            else Debug.LogError("[GhostX] 퀘스트 진행창(progressquest.xml)이 없어 [파티매칭 시스템] 단추를 붙이지 못함");
            DrawPartyMatchState();

            if (_me != null)
            {
                var prev = _me.InputBlocked;
                _me.InputBlocked = () => (prev != null && prev()) || PartyQUiOpen;
            }
        }

        void UpdatePartyQ()
        {
            if (_partyMatch == null) return;
            if (_pmBox.Visible) return;   // 확인 상자가 ESC 를 먼저 받음
            _questDetail.Tick();
            _partyMatch.Tick();
        }

        /// <summary>진행창 단추 · 알림 줄 = 신청 상태</summary>
        void DrawPartyMatchState()
        {
            var o = Hud?.Original;
            if (o == null || !o.Quest.Loaded) return;
            bool on = _pmMission != 0;
            o.Quest.Show(PmBtnOpen, !on);
            o.Quest.Show(PmBtnCancel, on);
            o.Quest.Show(PmMsgBack, on);
            o.Quest.Show(PmMsg, on);
            o.Quest.SetText(PmMsg, on ? PartyMatchRules.Waiting(ClientData.Data, _pmMission) : "");
        }

        bool HandlePartyQ(object msg)
        {
            if (!(msg is S2C_PartyMatchResult r)) return false;
            var code = (PartyMatchCode)r.Code;
            Debug.Log($"[GhostX] 파티매칭 결과: {r.Code} ({PartyMatchRules.Text(r.Code).Replace("\n", " ")}) 미션 {r.MissionId} 대기 {r.Waiting}명");
            switch (code)
            {
                case PartyMatchCode.Ok:
                    _pmMission = r.MissionId;
                    _partyMatch?.SetVisible(false);
                    break;
                case PartyMatchCode.Canceled:
                case PartyMatchCode.Complete:
                    _pmMission = 0;
                    break;
                default:
                    if (r.Code <= -12 && r.Code >= -14) _pmMission = 0;   // 원작 −12~−14 = 글 없이 신청 해제 (0x5bcef9~0x5bcf37)
                    break;
            }
            DrawPartyMatchState();
            var text = PartyMatchRules.Text(r.Code);
            if (text.Length > 0 && !(r.Code <= -12 && r.Code >= -14))
            {
                if (_pmBox != null) _pmBox.Ask(text, null, okOnly: true);
                if (code == PartyMatchCode.Complete) Hud?.AddQuestChat(text, new Color(0.55f, 0.85f, 1f));   // 채팅창에도 남김 (리메이크)
            }
            return true;
        }
    }
}
