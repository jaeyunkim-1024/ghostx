using System;
using GhostX.Client.Town;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace GhostX.Client.Quest
{
    /// <summary>
    /// 장면 전용 무대 맵 (QA-40 2026-11-30, 메인 결정). 원작은 클리어 장면 전에 0x553290(맵 번호) 로 무대 맵을 불러와 그 위에서 틂(미션 1 · 10 · 28 · 29, 27 문서 §2-3).
    /// 리메이크는 맵마다 Unity 씬이라, 장면 동안만 무대 맵 프리팹 씬 "Stage_&lt;맵&gt;"(씬 만들기가 data/scene_stage_maps.csv 맵마다 프리팹만 넣어 만듦 — 걷기 · 몬스터 · 출구 없음)을
    /// 덧붙여(Additive) 불러오고 지금 맵(MapWalkArea 가 붙은 맵 루트)을 끈다 → 장면 배우 · 카메라는 원작 절대 좌표 그대로 그 무대 위.
    /// 장면이 끝나면(Finish) 무대 씬을 내리고 지금 맵을 다시 켬. 화면은 QA 37 장면 페이드가 덮고 있는 동안 바꿈.
    /// 무대 씬이 빌드에 없으면(맵 일괄 조립 stage · 씬 만들기 전) Error 로그 + 지금 맵에서 틂(기존 동작) — 몰래 빈 배경으로 대체하지 않음.
    /// </summary>
    public static class QuestFxStage
    {
        /// <summary>무대 씬 불러오는 동안 화면을 덮어 두는 최대 초 (다 불러오면 바로 걷힘)</summary>
        const float LoadHoldMax = 10f;

        static string s_scene;          // 불러온 무대 씬 이름 (null = 없음)
        static GameObject s_hiddenMap;  // 끈 지금 맵 루트

        public static string SceneName(int stageMap) => $"Stage_{stageMap}";

        static int MapBase(int id) => id >= 10000 && id < 1000000 ? id % 10000 : id;

        /// <summary>
        /// 장면 시작 (화면이 덮인 뒤 QuestFxRunner 가 부름). 무대 맵이 필요하면 불러온 뒤 start, 아니면 바로 start.
        /// 반환 = start 를 나중에(불러온 뒤) 부르면 true
        /// </summary>
        public static bool Begin(int sceneId, int mapId, Action start)
        {
            int stage = QuestFxData.StageMapOf(sceneId);
            if (stage == 0 || stage == mapId || MapBase(stage) == MapBase(mapId)) return false;
            var name = SceneName(stage);
            if (!Application.CanStreamedLevelBeLoaded(name))
            {
                Debug.LogError($"[GhostX] 이벤트 장면 es{sceneId}: 무대 맵 {stage} 씬 {name} 이 빌드에 없음 → 지금 맵 {mapId} 에서 틂 (배경이 비어 보일 수 있음). " +
                               "Unity 메뉴 GhostX/Map/맵 일괄 조립 에서 stage(또는 game) 조립 → GhostX/Client/씬 만들기");
                return false;
            }
            End();   // 남은 것 정리
            var area = MapWalkArea.Current;
            if (area != null) { s_hiddenMap = area.transform.root.gameObject; s_hiddenMap.SetActive(false); }
            else Debug.LogError($"[GhostX] 이벤트 장면 es{sceneId}: 지금 맵 루트(MapWalkArea)를 못 찾음 → 지금 맵을 끄지 못하고 무대 맵 {stage} 을 겹쳐 불러옴");
            GhostX.Client.UI.ScreenFade.HoldCovered(LoadHoldMax);
            var op = SceneManager.LoadSceneAsync(name, LoadSceneMode.Additive);
            if (op == null)
            {
                Debug.LogError($"[GhostX] 이벤트 장면 es{sceneId}: 무대 맵 씬 {name} 을 불러올 수 없음 → 지금 맵에서 틂");
                Restore();
                return false;
            }
            s_scene = name;
            Debug.Log($"[GhostX] 이벤트 장면 es{sceneId}: 장면 전용 무대 맵 {stage} 불러옴 (지금 맵 {mapId} 숨김 — 원작 0x553290 과 같은 뜻)");
            op.completed += _ =>
            {
                try { start?.Invoke(); }
                catch (Exception e) { Debug.LogException(e); }
                GhostX.Client.UI.ScreenFade.RevealSoon(0.05f);
            };
            return true;
        }

        /// <summary>장면 끝 · 맵 떠남: 무대 씬 내리고 지금 맵 다시 켬 (여러 번 불러도 됨)</summary>
        public static void End()
        {
            if (s_scene != null)
            {
                var sc = SceneManager.GetSceneByName(s_scene);
                if (sc.IsValid() && sc.isLoaded) SceneManager.UnloadSceneAsync(sc);
                Debug.Log($"[GhostX] 장면 전용 무대 맵 씬 {s_scene} 내림");
                s_scene = null;
            }
            Restore();
        }

        static void Restore()
        {
            if (s_hiddenMap != null) s_hiddenMap.SetActive(true);
            s_hiddenMap = null;
        }
    }
}
