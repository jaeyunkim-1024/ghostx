using System.Collections.Generic;
using GhostX.Shared.Rules;
using UnityEngine;

namespace GhostX.Client.Town
{
    /// <summary>
    /// NPC 말 걸기 범위 · 대화 카메라 (01.Rebuild/03.원작_동작_분석/32-NPC_대화_카메라.md, 카메라 자체는 NpcTalkCamera).
    /// - 말 걸기 범위 = 원작 NPC 앞 상자 (중국판 exe NPC 갱신 0x538840 의 0x538a1a~0x538af0, 월드 고정):
    ///   플레이어 발이 NPC 앞(원작 −z = 게임 +z 쪽) x ±1.5 · 0.2~2.5 m(탑승형 계열 4 합체 중 3.5 m) · 높이 −1~+4 안.
    ///   상자 안이면 안내 「D 대화한다」(TownController.Exits) → D 로 대화창 + 대화 카메라 + NA_TALK 를 같은 프레임에.
    ///   **사용자 결정 2026-11-28: 원작의 자동 대화(상자에 들어서면 바로 열림)는 하지 않음 — 근처 D 안내 → D 로 대화 + 카메라.**
    /// - 겹친 상자: NPC 번호 오름차순으로 검사해 나중(큰 번호)이 말 걸 NPC (원작은 나중에 갱신된 NPC 가 이김, 차례는 추정 — 원작 NPC 표 = 번호 키 std::map 0x53a61c).
    ///   지금 배치 35명에는 겹치는 상자 없음.
    /// - 대화 카메라는 그 NPC 와의 대화 세션(TownController.NpcSession.cs — 대화창 · 퀘스트 대화 · 상점 · 요괴병기 메뉴 · NPC 기능 창 · 이어 연 공용 창)이
    ///   끝나면 끝 (닫기 단추·ESC — 원작 0x711743·0x712208 → 0x43c260(1)), 평소 카메라로 부드럽게 돌아감 (QA #42 사용자 지정).
    ///   세션 동안은 이동 잠금(TownController.Npc InputBlocked)이라 상자를 걸어 나가는 일은 없음.
    /// </summary>
    public sealed partial class TownController
    {
        NpcView _camNpc;
        readonly List<NpcView> _npcBoxOrder = new List<NpcView>();

        // 원작 상자 (원작 좌표 → 게임: x 대칭이라 그대로, 원작 z − 2.5 ~ z − 0.2 = 게임 z + 0.2 ~ z + 2.5)
        const float NpcBoxHalfX = 1.5f;        // 0x838a30
        const float NpcBoxNear = 0.2f;         // 0x83c31c
        const float NpcBoxFar = 2.5f;          // 0x83b49c
        const float NpcBoxFarMounted = 3.5f;   // 2.5 + 1 (0x538a84, 탑승형 = 계열 4 합체 중)
        const float NpcBoxBelow = 1f;          // 0x838a4c
        const float NpcBoxAbove = 4f;          // 0x838a40

        bool InNpcTalkBox(NpcView nv, Vector3 p, bool mounted)
        {
            var c = nv.View != null ? nv.View.transform.position : new Vector3(nv.Def.X, nv.Def.Y, nv.Def.Z);
            float far = mounted ? NpcBoxFarMounted : NpcBoxFar;
            // 높이: 원작 NPC y − 1 ~ + 4 (NpcBoxBelow · NpcBoxAbove). #53: NPC 원작 높이에 리메이크가 설 바닥이 없으면 아래 끝만 발밑 걷는 바닥 − 1 까지 (Shared NpcTalkRules)
            return p.x >= c.x - NpcBoxHalfX && p.x <= c.x + NpcBoxHalfX
                && p.z >= c.z + NpcBoxNear && p.z <= c.z + far
                && NpcTalkRules.InHeight(p.y, c.y, TalkFloorOf(nv, c));
        }

        /// <summary>
        /// 대화 상자 높이 기준 (#53, 12-03 — 150202 모야군 발코니 6.59). NPC 마다 처음 한 번:
        /// NPC 자리에서 NPC 높이 ± 0.3 안에 바닥 콜라이더가 있거나 원작 칸 바닥 · 숨은 바닥이 있으면 NPC 높이(원작 그대로),
        /// 없으면 NPC 발밑 걷는 바닥 (원작은 NPC 가 선 판정 개체에 올라가 말을 걸었지만 리메이크는 그 면에 콜라이더가 없고 점프 0.90 이라 못 오름 — 근거 Shared NpcTalkRules).
        /// 맵 판정이 아직 없으면 원작 높이로 보고 다음 프레임에 다시 계산
        /// </summary>
        float TalkFloorOf(NpcView nv, Vector3 c)
        {
            if (nv.TalkFloorReady) return nv.TalkFloorY;
            var area = MapWalkArea.Current;
            if (area == null || area.MapId != _mapId) return c.y;
            bool col = GroundHeight.TrySample(c.x, c.z, c.y + NpcTalkRules.StandTol, 2f * NpcTalkRules.StandTol, out _);
            float f = area.Rects.Count == 0 ? c.y : NpcTalkRules.TalkFloorY(area.Shared, c.x, c.y, c.z, col);
            nv.TalkFloorY = f;
            nv.TalkFloorReady = true;
            if (f < c.y - NpcTalkRules.StandTol)
                Debug.Log($"[GhostX] NPC {nv.Def.Id} {nv.Def.Name}: 원작 높이 {c.y:0.00}m 에 리메이크가 설 바닥이 없음 → 대화 상자 아래 끝을 발밑 바닥 {f:0.00}m − 1 까지 넓힘 (#53)");
            return f;
        }

        /// <summary>UpdateNpcs 가 매 프레임 — 말 걸 NPC(_talkNpc) = 원작 NPC 앞 상자 안 NPC (안내 「D 대화한다」 + D 가능 범위)</summary>
        void UpdateNpcTalkBoxes()
        {
            if (_npcBoxOrder.Count != _npcs.Count)
            {
                _npcBoxOrder.Clear();
                _npcBoxOrder.AddRange(_npcs);
                _npcBoxOrder.Sort((a, b) => a.Def.Id.CompareTo(b.Def.Id));
            }
            NpcView near = null;
            // 던전(미션 방)도 검사 — 미션 맵 NPC(mission_npcs.csv, 루나 10011 등)는 던전 인스턴스에만 서고 퀘스트를 줌.
            // 예전 `!InDungeon` 조건 때문에 미션 1 시작 방 10122 의 루나에게 D 가 안 먹어 퀘스트 1 을 못 받았음 (QA-FLOW #33, 2026-11-29).
            // 던전에서 _npcs 는 미션 NPC 뿐 (마을 NPC 는 InitNpcs 가 던전이면 안 세움)
            if (S != null && !S.Dead && _meView != null)
            {
                var p = _meView.transform.position;
                bool mounted = _meView.Armed && _meView.WeaponFamily == 4;
                foreach (var nv in _npcBoxOrder)
                    if (InNpcTalkBox(nv, p, mounted)) near = nv;
            }
            _talkNpc = near;
        }

        /// <summary>D 로 대화 시작 (TryTalkNpc): 대화창 · 대화 카메라 · NA_TALK 를 같은 프레임에 (원작 0x539be3~0x539c16 순서)</summary>
        void OpenNpcTalk(NpcView n)
        {
            Debug.Log($"[GhostX] NPC 대화: {n.Def.Name} (번호 {n.Def.Id}) · 내 레벨 {S.Level}");
            _dlg.PlayerName = S.Name;
            _dlg.Open(n.Def, S.Level);
            BeginNpcTalkSession(n);   // 대화 세션: 이어 연 창이 모두 닫힐 때까지 카메라 · 안내 · 머리 표시 (TownController.NpcSession.cs, QA #42)
            BeginNpcTalkCamera(n);
            if (n.Anim != null && n.Anim["NA_TALK"] != null)
            {
                n.Anim.CrossFade("NA_TALK", 0.2f);
                n.TalkUntil = Time.time + n.Anim["NA_TALK"].length;
            }
            else if (n.Anim != null) Debug.LogError($"[GhostX] NPC {n.Def.Name} 모델에 대화 동작 NA_TALK 이 없음");
        }

        /// <summary>대화 카메라 켜기 (OpenNpcTalk)</summary>
        void BeginNpcTalkCamera(NpcView nv)
        {
            if (nv == null) return;
            if (FollowCam == null)
            {
                Debug.LogError($"[GhostX] NPC 대화 카메라: 씬에 FollowCamera 가 없어 시작하지 못함 (NPC {nv.Def.Id} {nv.Def.Name})");
                return;
            }
            // 원작 키 자리 = NPC 발(0x40aa50) + 표 오프셋. 리메이크 NPC 발 = 바닥 높이에 맞춘 모델 루트 (SpawnNpc)
            var feet = nv.View != null ? nv.View.transform.position : new Vector3(nv.Def.X, nv.Def.Y, nv.Def.Z);
            if (FollowCam.NpcTalk.Begin(FollowCam.transform, nv.Def.Id, nv.Def.Name, nv.Def.Model, feet)) _camNpc = nv;
            else _camNpc = null;
        }

        // 대화 카메라 끝 조건은 NPC 대화 세션(TownController.NpcSession.cs UpdateNpcTalkSession)이 정함 — 예전 NpcUiOpen 기준은
        // 퀘스트 대화창(QuestDialogPanel)을 몰라 [퀘스트] 를 고르면 카메라가 풀렸음 (QA #42)
    }
}
