using System.Collections.Generic;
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
    /// - 대화 카메라는 대화창 · 상점 · 요괴병기 메뉴 · NPC 기능 창이 모두 닫히면 그 순간 끝 (닫기 단추·ESC — 원작 0x711743·0x712208 → 0x43c260(1)).
    ///   창이 열린 동안은 이동 잠금(TownController.Npc InputBlocked = NpcUiOpen)이라 상자를 걸어 나가는 일은 없음.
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
            return p.x >= c.x - NpcBoxHalfX && p.x <= c.x + NpcBoxHalfX
                && p.z >= c.z + NpcBoxNear && p.z <= c.z + far
                && p.y >= c.y - NpcBoxBelow && p.y <= c.y + NpcBoxAbove;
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

        /// <summary>UpdateNpcs 끝에서 매 프레임 — 대화 카메라 끝 조건</summary>
        void UpdateNpcTalkCamera()
        {
            var cam = FollowCam != null ? FollowCam.NpcTalk : null;
            if (cam == null || !cam.Active) { _camNpc = null; return; }
            if (!NpcUiOpen) { cam.End("대화창·NPC 창이 모두 닫힘"); _camNpc = null; return; }
            if (_camNpc == null || _camNpc.View == null) { cam.End("찍던 NPC 가 사라짐"); _camNpc = null; }
        }
    }
}
