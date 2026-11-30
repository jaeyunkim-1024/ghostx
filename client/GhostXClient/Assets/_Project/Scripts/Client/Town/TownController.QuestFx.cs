using GhostX.Client.Quest;
using UnityEngine;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 필드 씬 ↔ 퀘스트 연출 (QuestFx — 트리거 연출 · 이벤트 장면 · 미션 안내 화살표). 근거 27-이벤트장면_트리거_연출.md
    /// - Start 에서 InitQuestFx: 문맥(맵 · 카메라 · 내 캐릭터 · HUD · 모델)을 QuestFxRunner 에 붙이고, 매 프레임 Tick 은 QuestFxHost 가.
    /// - 장면·조사 성공 카메라 동안 이동·점프 잠금 (원작 0x4316e0(1)). 공격·스킬은 TownController.Combat.cs CombatInput 이 QuestFx.Busy 를 봄,
    ///   카메라는 FollowCamera 가 QuestFx.DriveCamera 를 먼저 부름.
    /// 퀘스트 메시지(S2C_Quest*)를 받아 QuestFx.OnAccepted/OnReady/OnSuccess/OnFinished 를 부르는 곳은 퀘스트 클라(M1, TownController.Quest.cs).
    /// </summary>
    public sealed partial class TownController
    {
        void InitQuestFx()
        {
            var ctx = new QuestFxContext
            {
                MapId = _mapId,
                Cam = FollowCam != null ? FollowCam.Cam : Camera.main,
                MeView = _meView,
                UiRoot = Hud != null ? Hud.UiRoot : null,
                Male = MalePrefab, Female = FemalePrefab, Toon = ToonShader, Weapons = WeaponCatalog,
                Self = () => new QuestFxContext.SelfInfo
                {
                    Name = S != null ? S.Name : "",
                    Gender = _selfGender,
                    Family = S != null ? S.FamilyId : 0,
                    Weapon = S != null ? S.WeaponItemId : 0,
                    Armed = _meView != null && _meView.Armed,
                    Costumes = SelfCostumes(),
                },
                Costumes = CostumeCatalog,
                Disarm = SceneDisarm,
                QuestStage = QuestFxQuestStage,   // QA-40 맵 입장 · 보스 처치 장면 조건
            };
            if (_me != null)
            {
                var prev = _me.InputBlocked;   // 장면 · 조사 성공 카메라 동안 이동·점프 막기
                _me.InputBlocked = () => QuestFx.Busy || (prev != null && prev());
            }
            QuestFxRunner.SendSeen = id => _pump.Send(new GhostX.Shared.Net.C2S_SceneSeen { SceneId = id });   // 한 번만 트는 장면 본 기록 (QA-40)
            QuestFxRunner.Attach(ctx);
            var host = GetComponent<QuestFxHost>();
            if (host == null) host = gameObject.AddComponent<QuestFxHost>();
            host.Ctx = ctx;
        }

        /// <summary>QA-40: 퀘스트 상태 0 = 안 받음 · 1 = 진행 중(진행 · 달성) · 2 = 완료. 기록을 아직 못 받았으면 -1</summary>
        /// <summary>QA-40: 접속 때 서버가 준 본 이벤트 장면 목록 (character_scene) → 무대 방 첫 입장 장면을 캐릭터마다 한 번</summary>
        bool HandleSceneSeen(object msg)
        {
            if (msg is not GhostX.Shared.Net.S2C_SceneSeenList l) return false;
            QuestFxRunner.SetSeenScenes(l.Scenes);
            return true;
        }

        int QuestFxQuestStage(int q)
        {
            if (S == null) return -1;
            var log = QLog;
            if (!log.Loaded) return -1;
            if (log.IsDone(q)) return 2;
            var st = log.State(q);
            return st == GhostX.Shared.Net.QuestState.Progress || st == GhostX.Shared.Net.QuestState.Ready ? 1 : 0;
        }

        /// <summary>
        /// 이벤트 장면 시작 때 합체 해제 (QA 39, 사용자 결정 2026-11-29): 합체 중이면 Tab 해제와 같은 길(SetArmed(false) + C2S_SetArmed(false) — 서버 상태도 해제)로 풀고,
        /// 장면이 끝나도 그대로 둠. 장면 동안 내 캐릭터는 숨겨져 있어 해제 동작은 안 틀고 바로 맨손으로(animate false). 해제했으면 true
        /// </summary>
        bool SceneDisarm()
        {
            if (_meView == null || !_meView.Armed) return false;
            _meView.SetArmed(false, animate: false);
            _pump.Send(new GhostX.Shared.Net.C2S_SetArmed { Armed = false });
            Debug.Log("[GhostX] 이벤트 장면 시작: 합체 중이라 합체 해제 (서버에도 해제 요청 — QA 39)");
            return true;
        }
    }

    /// <summary>퀘스트 연출 매 프레임 · 씬이 없어질 때 떼기 (다음 씬이 먼저 붙였으면 그대로 둠)</summary>
    public sealed class QuestFxHost : MonoBehaviour
    {
        public QuestFxContext Ctx;
        void Update() => QuestFxRunner.Tick(Time.deltaTime);
        void OnDestroy() => QuestFxRunner.Detach(Ctx);
    }
}
