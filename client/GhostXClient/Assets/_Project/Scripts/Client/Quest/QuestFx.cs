using UnityEngine;

namespace GhostX.Client
{
    /// <summary>
    /// 퀘스트 연출 진입점 (공통-5, 분석 문서 01.Rebuild/03.원작_동작_분석/27-이벤트장면_트리거_연출.md). 퀘스트 시스템(M1)·미션(N)이 아래 뜻대로 부른다.
    ///
    /// | 함수 | 언제 부르나 | 하는 일 (원작) |
    /// |---|---|---|
    /// | OnAccepted(q) | 퀘스트 수락 성공 직후 (S2C_QuestAcceptResult 0) | 하드코딩 수락 장면 (67→11 등, 중국판 exe 0x497226). ready 는 따로 OnReady |
    /// | OnReady(q) | type 4 조사 목표가 있는 퀘스트가 진행 중이 될 때 = 수락 직후 · 접속 직후(S2C_QuestList) 진행 중인 것마다 | trigger_cfg ready (조사 지점 표시 trigger_0/2 · 맵 개체 투명도 · 이펙트). 맵을 옮기면 그 맵의 지점에 다시 적용 |
    /// | OnSuccess(q, code) | type 4 조사 성공 순간 (S2C_QuestInvestigateResult Result 0 · Done) | trigger_cfg success (장면 또는 입력 잠금 + 카메라 · 이펙트 · 소리 · 흔들림 · 개체), 지점 표시 지움 |
    /// | OnFinished(q) | 퀘스트 완료(보상 받음) 직후 (S2C_QuestCompleteResult 0) | 하드코딩 완료 장면 (1240→141 등, 0x497907), 조사 지점 정리 |
    /// | OnQuestRemoved(q) | 포기 · 실패 정리로 목록에서 빠질 때 | 조사 지점 정리 |
    /// | OnMissionCleared(m, map) | 미션 클리어 결과 창 → 랭킹2 를 닫을 때 (원작 = 클리어 보상 상자 창을 닫을 때 0x48b570) | 미션 클리어 장면 (0x49b0e0 표, 미션 1→장면 9 등 — 예전 "입장 장면"은 잘못 읽은 것, QA #33) |
    /// | SetGuide(q, state) | 안내 상태가 바뀔 때 (22 문서 §7-6: 미션 입장 = (시작/이어할 퀘스트, 2) · 수락 = 3 · 달성 = 4 · 완료 = 5 또는 다음 퀘스트 2 · 미션 나감 = (0, 0)) | 미션 안내 화살표 guide.xml |
    ///
    /// 필드 씬이 아직 없으면 요청을 기억했다가(ready · 안내 · 장면) 씬이 생기면 적용. 실패는 한글 Error 로그 (몰래 생략 없음).
    /// 구현 = Client/Quest/QuestFxRunner · EventScenePlayer · MissionGuideArrow, 필드 씬 연결 = TownController.QuestFx.cs.
    /// </summary>
    public static class QuestFx
    {
        public static void OnAccepted(int questId) => Quest.QuestFxRunner.Accepted(questId);
        public static void OnReady(int questId) => Quest.QuestFxRunner.Ready(questId);
        /// <summary>조사 성공 — code = 조사 지점 번호 (S2C_QuestInvestigateResult.Code)</summary>
        public static void OnSuccess(int questId, int code) => Quest.QuestFxRunner.Success(questId, code);
        /// <summary>조사 성공 (지점 번호를 모를 때 — 이 맵의 그 퀘스트 첫 지점)</summary>
        public static void OnSuccess(int questId) => Quest.QuestFxRunner.Success(questId, -1);
        public static void OnFinished(int questId) => Quest.QuestFxRunner.Finished(questId);
        public static void OnQuestRemoved(int questId) => Quest.QuestFxRunner.Removed(questId);
        public static void OnMissionCleared(int missionId, int mapId) => Quest.QuestFxRunner.MissionCleared(missionId, mapId);
        public static void SetGuide(int questId, int state) => Quest.QuestFxRunner.SetGuide(questId, state);
        /// <summary>그 방 보스 처치 (S2C_DungeonClear, 미션 방) → 원작 0x5735b0 보스 처치 장면 (QA-40). 틀었으면 true</summary>
        public static bool OnBossCleared(int mapId) => Quest.QuestFxRunner.BossCleared(mapId);
        /// <summary>장면이 돌거나 기다리는 중 — 미션 결과 연출은 이게 끝난 뒤 (원작 장면 끝 → 결과 요청 0x4a8960, QA-40)</summary>
        public static bool ScenePending => Quest.QuestFxRunner.ScenePending;

        /// <summary>이벤트 장면이나 조사 성공 카메라가 도는 중 (이동 · 공격 · 단축키 입력을 막을 때 — 원작 0x4316e0(1))</summary>
        public static bool Busy => Quest.QuestFxRunner.Busy;

        /// <summary>FollowCamera 가 매 프레임 처음에 부름 — 장면·조사 성공 카메라가 돌면 카메라를 정하고 true</summary>
        public static bool DriveCamera(Transform cam) => Quest.QuestFxRunner.DriveCamera(cam);

        /// <summary>이벤트 장면 번호로 바로 틀기 (개발 창 · 시험용)</summary>
        public static void PlayScene(int sceneId) => Quest.QuestFxRunner.PlayScene(sceneId, "개발 요청");
    }
}
