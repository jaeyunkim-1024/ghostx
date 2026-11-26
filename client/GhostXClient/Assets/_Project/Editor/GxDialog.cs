using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace GhostX.EditorTools
{
    /// <summary>
    /// GhostX 메뉴의 확인 창. Claude 에디터 브리지(GhostX.Automation)가 메뉴를 돌리는 동안에는
    /// SessionState "GhostX.Automation.Silent" 가 켜져 있어 창을 띄우지 않고 '확인/진행' 쪽으로 답한다 (내용은 Console 에 남김).
    /// 사람이 메뉴를 누를 때는 예전과 똑같이 창이 뜬다.
    /// </summary>
    public static class GxDialog
    {
        public const string SilentKey = "GhostX.Automation.Silent";

        public static bool Silent => SessionState.GetBool(SilentKey, false);

        public static bool DisplayDialog(string title, string message, string ok)
        {
            if (!Silent) return EditorUtility.DisplayDialog(title, message, ok);
            Debug.Log($"[GhostX] ({title}) {message.Replace("\n", " ")} → 자동: {ok}");
            return true;
        }

        public static bool DisplayDialog(string title, string message, string ok, string cancel)
        {
            if (!Silent) return EditorUtility.DisplayDialog(title, message, ok, cancel);
            Debug.Log($"[GhostX] ({title}) {message.Replace("\n", " ")} → 자동: {ok}");
            return true;
        }

        /// <summary>
        /// 저장 안 한 씬 변경 확인. 자동일 때는 이름 있는 씬만 저장하고 진행 (이름 없는 새 씬은 저장 창이 떠서 건너뜀)
        /// </summary>
        public static bool SaveCurrentModifiedScenesIfUserWantsTo()
        {
            if (!Silent) return EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo();
            for (int i = 0; i < EditorSceneManager.sceneCount; i++)
            {
                var s = EditorSceneManager.GetSceneAt(i);
                if (!s.isDirty) continue;
                if (string.IsNullOrEmpty(s.path)) { Debug.LogWarning("[GhostX] 이름 없는 씬의 변경은 저장하지 않고 진행합니다 (자동 실행)."); continue; }
                EditorSceneManager.SaveScene(s);
                Debug.Log($"[GhostX] 자동 실행 전 씬 저장: {s.path}");
            }
            return true;
        }
    }
}
