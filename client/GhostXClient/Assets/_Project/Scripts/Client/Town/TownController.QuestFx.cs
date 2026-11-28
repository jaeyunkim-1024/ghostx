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
                },
            };
            if (_me != null)
            {
                var prev = _me.InputBlocked;   // 장면 · 조사 성공 카메라 동안 이동·점프 막기
                _me.InputBlocked = () => QuestFx.Busy || (prev != null && prev());
            }
            QuestFxRunner.Attach(ctx);
            var host = GetComponent<QuestFxHost>();
            if (host == null) host = gameObject.AddComponent<QuestFxHost>();
            host.Ctx = ctx;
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
