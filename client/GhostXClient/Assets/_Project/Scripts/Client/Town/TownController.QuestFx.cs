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
                    WeaponName = S != null ? GhostX.Client.UI.Hud.ArmText.Name(S.Equipped(0)) : "",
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
            // 장면 동안 몬스터 상호작용 없음 (사용자 지정 2026-11-30) — 서버가 장면 계기 · 상한으로 판정 (GameWorld.SafeState.cs)
            QuestFxRunner.SendSafe = (on, scene, sec) =>
            {
                _pump.Send(new GhostX.Shared.Net.C2S_SafeState { Kind = GhostX.Shared.Net.SafeKind.Scene, On = on, Id = scene, Seconds = sec });
                Debug.Log(on ? $"[GhostX] 장면 보호 요청: es{scene} (남은 {sec:0.0}초) — 그동안 몬스터 상호작용 없음" : $"[GhostX] 장면 보호 끝 알림: es{scene}");
            };
            QuestFxRunner.Attach(ctx);
            var host = GetComponent<QuestFxHost>();
            if (host == null) host = gameObject.AddComponent<QuestFxHost>();
            host.Ctx = ctx;
        }

        // ------------------------------------------------------------------ 조작 못 하는 연출 동안 서버 보호 (사용자 지정 2026-11-30 — 「요괴병기 진화 장면 보다가 죽었다」)
        // 이벤트 장면 · 장면 잠금 = QuestFxRunner.SyncSafe(장면 번호), NPC 대화 = TownController.NpcSession. 여기는 그 밖의 연출 — 장면 번호 자리에 음수 종류:
        //   −1 요괴병기 진화 장면(장면 8888, EvolveScene 21초 — 서버는 진화 성공 뒤에만 인정) · −2 튜토리얼 입력 잠금(원작 줄 「4 0」 — 서버는 튜토리얼 방에서만 인정)
        public const int SafeEvolve = -1, SafeTutorial = -2;
        int _safeLock;   // 지금 서버에 알린 연출 (0 = 없음)

        void UpdateSafeLocks()
        {
            int want = _evolveScene != null ? SafeEvolve : _tutLock ? SafeTutorial : 0;
            if (want == _safeLock) return;
            if (_safeLock != 0) _pump.Send(new GhostX.Shared.Net.C2S_SafeState { Kind = GhostX.Shared.Net.SafeKind.Scene, On = false, Id = _safeLock });
            _safeLock = want;
            if (want == 0) return;
            float sec = want == SafeEvolve ? EvolveScene.SceneSeconds : GhostX.Shared.Rules.SafeStateRules.LockMinSeconds;
            _pump.Send(new GhostX.Shared.Net.C2S_SafeState { Kind = GhostX.Shared.Net.SafeKind.Scene, On = true, Id = want, Seconds = sec });
            Debug.Log($"[GhostX] 연출 보호 요청: {(want == SafeEvolve ? "요괴병기 진화 장면" : "튜토리얼 입력 잠금")} ({sec:0}초) — 그동안 몬스터 상호작용 없음");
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
