using UnityEditor;
using UnityEngine;

namespace GhostX.EditorTools
{
    /// <summary>
    /// 퀘스트 연출 시험 창 (Play 중에만 동작) — 퀘스트 서버·클라 없이 원작 연출을 눈으로 확인.
    /// 장면 번호로 틀기 · 조사 지점 ready/success · 수락/완료 장면 · 미션 입장 장면 · 안내 화살표 상태. 게임 서버에는 아무것도 안 보냄.
    /// 장면 좌표는 그 장면이 원작에서 쓰인 맵의 절대 좌표라, 다른 맵에서 틀면 배우가 엉뚱한 곳에 섬 (27 문서 §2-1).
    /// </summary>
    public sealed class QuestFxDevWindow : EditorWindow
    {
        int _scene = 11, _quest = 30, _code = -1, _mission = 1, _guideQuest, _guideState = 2;

        [MenuItem("GhostX/Dev/퀘스트 연출 시험", priority = 210)]
        static void Open() => GetWindow<QuestFxDevWindow>("퀘스트 연출 시험");

        void OnGUI()
        {
            if (!Application.isPlaying) { EditorGUILayout.HelpBox("Play 중에 필드(마을·던전)에서 쓰세요.", MessageType.Info); return; }
            EditorGUILayout.LabelField("이벤트 장면 (event_scenes.csv 번호)", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                _scene = EditorGUILayout.IntField("장면", _scene);
                if (GUILayout.Button("틀기", GUILayout.Width(80))) GhostX.Client.QuestFx.PlayScene(_scene);
            }
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("퀘스트 (trigger_cfg · 수락/완료 장면)", EditorStyles.boldLabel);
            _quest = EditorGUILayout.IntField("퀘스트", _quest);
            _code = EditorGUILayout.IntField("조사 지점 code (−1 = 첫 지점)", _code);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("수락")) GhostX.Client.QuestFx.OnAccepted(_quest);
                if (GUILayout.Button("ready")) GhostX.Client.QuestFx.OnReady(_quest);
                if (GUILayout.Button("조사 성공")) GhostX.Client.QuestFx.OnSuccess(_quest, _code);
                if (GUILayout.Button("완료")) GhostX.Client.QuestFx.OnFinished(_quest);
                if (GUILayout.Button("정리")) GhostX.Client.QuestFx.OnQuestRemoved(_quest);
            }
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("미션", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                _mission = EditorGUILayout.IntField("미션 번호", _mission);
                if (GUILayout.Button("클리어 장면", GUILayout.Width(80))) GhostX.Client.QuestFx.OnMissionCleared(_mission, 0);   // QA-FLOW: 0x49b0e0 표 = 클리어 장면
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                _guideQuest = EditorGUILayout.IntField("안내 퀘스트", _guideQuest);
                _guideState = EditorGUILayout.IntField("안내 상태", _guideState);
                if (GUILayout.Button("적용", GUILayout.Width(80))) GhostX.Client.QuestFx.SetGuide(_guideQuest, _guideState);
            }
            var g = GhostX.Client.Quest.QuestFxRunner.Guide;
            EditorGUILayout.LabelField($"지금 안내: 퀘스트 {g.quest} · 상태 {g.state} · 연출 중 {GhostX.Client.QuestFx.Busy}");
        }
    }
}
