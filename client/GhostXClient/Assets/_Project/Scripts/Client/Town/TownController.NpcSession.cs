using System.Collections.Generic;
using UnityEngine;

namespace GhostX.Client.Town
{
    /// <summary>
    /// NPC 대화 세션 (QA #42, 2026-11-30 사용자) — D 로 NPC 에게 말을 건 순간부터 **그 NPC 에서 이어 연 창이 모두 닫힐 때까지**를 한 덩어리로 관리.
    /// 창마다 따로 처리하지 않고 이 세션 하나가 정함:
    /// - 얼굴 확대 카메라(NpcTalkCamera) 유지 → 다 닫히면 원래 카메라로 부드럽게 (NpcTalkCamera.ReturnTime — 원작은 즉시, 사용자 지정)
    /// - 「D 대화한다」 · 「D 조사한다」 · 출구 안내 숨김 (TownController.Exits) · NPC 머리 위 퀘스트 표시(NPCRecog) 숨김 → 끝나면 다시
    /// - 이동 잠금 · D 는 창이 먹음 · 휴대폰 전화로 오는 수락 대화는 세션 뒤로 미룸
    /// 이어지는 창(NpcSessionWindowOpen) = NPC 대화창 · 퀘스트 대화창(다음 · 수락 · 완료 · 거절 쪽) · 상점 · 요괴병기 메뉴(창고 늘리기 물음 포함) ·
    ///   NPC 기능 창(창고 · 소마 · 강화 · 증폭옥 · 메시지 상자) + 그 NPC 선택지로 연 공용 창(마켓 · 크루 · 명예칭호 — NpcSessionKindOpen).
    ///   **새 NPC 기능 창은 여기 한 곳에만 넣으면 됨.**
    /// - 선택지가 서버 요청만 보내고 창은 답장에서 여는 경우(창고 · 치유 · 크루 정보): 답장이 오거나 창이 뜰 때까지 세션 유지
    ///   (최대 NpcSessionReplyWait 초 — 넘으면 Warning 남기고 끝).
    /// 미션 방 NPC(mission_npcs.csv, QA 33)도 같은 _npcs · OpenNpcTalk 를 타므로 같은 규칙.
    /// 원작 근거: 대화창에서 기능 창으로 넘어가는 닫기 길(0x7113a8 · 0x711841)은 경로 카메라를 빼지 않음(32 문서 §3-2) — 퀘스트 대화도 같은 dlg.xml 창이라
    /// 카메라가 이어지는 쪽이 원작과 맞음. 안내 · 머리 표시 숨김은 사용자 지정(원작 HUD 는 그대로 — 32 문서 §0).
    /// </summary>
    public sealed partial class TownController
    {
        /// <summary>서버 답장에서 창을 여는 선택지의 답장 기다림 상한 (원작 숫자 없음 — 답장은 보통 0.1초 안, 끊김 대비)</summary>
        const float NpcSessionReplyWait = 3f;

        bool _sessActive;
        NpcView _sessNpc;
        float _sessReplyUntil = -1f;
        readonly HashSet<string> _sessKinds = new HashSet<string>();

        /// <summary>NPC 대화 세션 중 (이동 잠금 · D 먹음 · 전화 대화 미룸)</summary>
        bool NpcTalkActive => _sessActive;

        /// <summary>D 안내(대화한다 · 조사한다)를 숨길 때 = 세션 중이거나 대화 · 퀘스트 창이 열려 있음</summary>
        bool NpcTalkBusy => _sessActive || NpcUiOpen || QuestUiOpen;

        /// <summary>그 NPC 에서 이어 연 창이 하나라도 열려 있음</summary>
        bool NpcSessionWindowOpen
        {
            get
            {
                if (NpcUiOpen) return true;                               // 대화창 · 상점 · 요괴병기 메뉴 · NPC 기능 창 (TownController.Npc.cs)
                if (_questDlg != null && _questDlg.Visible) return true;  // 퀘스트 대화 (수락 · 완료 — 예전엔 여기서 카메라가 풀렸음, QA #42)
                foreach (var k in _sessKinds)
                    if (NpcSessionKindOpen(k)) return true;
                return false;
            }
        }

        /// <summary>선택지 종류별로 그 NPC 에서 연 공용 창 (평소엔 다른 길로도 여는 창이라 그 선택지를 고른 세션에서만 셈)</summary>
        bool NpcSessionKindOpen(string kind)
        {
            switch (kind)
            {
                case "market":
                case "marketreg": return (_market != null && _market.Visible) || (_sBox != null && _sBox.Visible);   // 마켓 · 계약 물음 (TownController.Social.cs)
                case "crewnew": return (_crewName != null && _crewName.Visible) || (_sBox != null && _sBox.Visible);   // 크루 창설 물음 → 이름 창
                case "crewinfo": return _phone != null && _phone.Visible;                                             // 크루 정보 = 휴대폰 크루 목록 (답장에서 엶)
                case "title": return _reputation != null && _reputation.Visible;                                      // 명예칭호 (TownController.Equip.cs)
                default: return false;
            }
        }

        /// <summary>D 로 대화 시작 (OpenNpcTalk)</summary>
        void BeginNpcTalkSession(NpcView n)
        {
            if (_sessActive && _sessNpc != n) Debug.LogWarning($"[GhostX] NPC 대화 세션: {(_sessNpc != null ? _sessNpc.Def.Name : "?")} 와의 세션이 안 끝났는데 {n.Def.Name} 와 새로 시작");
            _sessActive = true;
            _sessNpc = n;
            _sessReplyUntil = -1f;
            _sessKinds.Clear();
            NpcSessionHideMarks(true);
            // 대화 동안 몬스터 상호작용 없음 (사용자 지정 2026-11-30) — 서버가 NPC 거리 · 상한 180초로 판정 (GameWorld.SafeState.cs)
            _pump.Send(new GhostX.Shared.Net.C2S_SafeState { Kind = GhostX.Shared.Net.SafeKind.Talk, On = true, Id = n.Def.Id });
            Debug.Log($"[GhostX] NPC 대화 세션 시작: {n.Def.Name} (번호 {n.Def.Id}) — 이 NPC 에서 연 창이 모두 닫힐 때까지 얼굴 카메라 유지 · D 안내 · 머리 위 퀘스트 표시 숨김");
        }

        /// <summary>대화창 선택지로 기능 창을 연 뒤 (ChooseNpc). sentRequest = 그 선택지가 서버 요청을 보냄 (창은 답장에서 열릴 수 있음)</summary>
        void NpcSessionChose(string kind, bool sentRequest)
        {
            if (!_sessActive) return;
            _sessKinds.Add(kind);
            if (sentRequest && !NpcSessionWindowOpen)
            {
                _sessReplyUntil = Time.time + NpcSessionReplyWait;
                Debug.Log($"[GhostX] NPC 대화 세션: 선택지 [{kind}] 서버 답장을 기다리는 동안 얼굴 카메라 유지");
            }
        }

        /// <summary>NPC 기능 답장을 받음 (HandleNpc) — 답장이 창을 열었으면 그 창으로 이어지고, 아니면 다음 프레임에 끝</summary>
        void NpcSessionReplied() => _sessReplyUntil = -1f;

        /// <summary>UpdateNpcs 끝에서 매 프레임 — 세션 끝 조건</summary>
        void UpdateNpcTalkSession()
        {
            if (!_sessActive) return;
            if (NpcSessionWindowOpen) _sessReplyUntil = -1f;
            else if (_sessReplyUntil > 0f && Time.time < _sessReplyUntil) { /* 답장 기다림 */ }
            else
            {
                if (_sessReplyUntil > 0f)
                    Debug.LogWarning($"[GhostX] NPC 대화 세션: 서버 답장이 {NpcSessionReplyWait:0}초 안에 오지 않아 끝냄 (선택지 [{string.Join(",", _sessKinds)}])");
                EndNpcTalkSession("대화창 · 퀘스트 대화 · NPC 창이 모두 닫힘");
                return;
            }
            if (_sessNpc == null || _sessNpc.View == null) { EndNpcTalkSession("대화하던 NPC 가 사라짐"); return; }
            // 카메라를 찍던 NPC 가 사라졌으면 카메라만 (창은 그대로)
            var cam = FollowCam != null ? FollowCam.NpcTalk : null;
            if (cam != null && cam.Active && (_camNpc == null || _camNpc.View == null)) { cam.End("찍던 NPC 가 사라짐"); _camNpc = null; }
        }

        void EndNpcTalkSession(string reason)
        {
            if (!_sessActive) return;
            _sessActive = false;
            _sessReplyUntil = -1f;
            _sessKinds.Clear();
            Debug.Log($"[GhostX] NPC 대화 세션 끝: {(_sessNpc != null && _sessNpc.Def != null ? _sessNpc.Def.Name : "?")} — {reason}");
            _pump.Send(new GhostX.Shared.Net.C2S_SafeState { Kind = GhostX.Shared.Net.SafeKind.Talk, On = false, Id = _sessNpc != null && _sessNpc.Def != null ? _sessNpc.Def.Id : 0 });   // 대화 보호 끝
            _sessNpc = null;
            var cam = FollowCam != null ? FollowCam.NpcTalk : null;
            if (cam != null) cam.End(reason);   // 평소 카메라로 부드럽게 (NpcTalkCamera.ReturnTime)
            _camNpc = null;
            NpcSessionHideMarks(false);
        }

        /// <summary>
        /// NPC 머리 위 퀘스트 표시(NPCRecog, TownController.Quest.cs) 를 대화 세션 동안 숨김 — 표시 오브젝트를 끄고 켜기만 함
        /// (그림 · 어느 칸을 보일지는 Quest 쪽이 정하고 그대로 둠. 얼굴 카메라에서 대화창과 겹치므로 모든 NPC 표시를 숨김)
        /// </summary>
        void NpcSessionHideMarks(bool hide)
        {
            foreach (var kv in _recog)
                if (kv.Value != null && kv.Value.gameObject.activeSelf == hide) kv.Value.gameObject.SetActive(!hide);
        }
    }
}
