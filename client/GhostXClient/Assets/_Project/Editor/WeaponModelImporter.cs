using System.Collections.Generic;
using System.IO;
using System.Linq;
using GhostX.Client.View;
using UnityEditor;
using UnityEngine;

namespace GhostX.EditorTools
{
    /// <summary>
    /// GhostX/Client/무기 모델 반입 — 요괴병기 계열별 대표 원작 무기(WeaponLook: xa10001·xa20001·xb20001·xa30001·xa40001·xa50001)와 본체(펫) xp?0001 을
    /// 02.Content/00.Blender/00.원본모델/glb/ARMS 에서 Assets/_Project/Art/Weapons (리포 밖, gitignore) 로 복사하고
    /// WeaponCatalog.asset (모델 이름 → 프리팹) 을 만든다. 씬 만들기 메뉴가 필드 씬에 연결한다. 없으면 손에 무기를 그리지 않는다.
    /// </summary>
    public static class WeaponModelImporter
    {
        public const string Dir = LookdevSceneBuilder.Root + "/Art/Weapons";
        public const string CatalogPath = Dir + "/WeaponCatalog.asset";
        const string ArmsSrc = "02.Content/00.Blender/00.원본모델/glb/ARMS";

        [MenuItem("GhostX/Client/무기 모델 반입", priority = 3)]
        public static void Run()
        {
            if (EditorApplication.isPlaying)
            {
                EditorUtility.DisplayDialog("GhostX 클라", "플레이 모드를 끄고 다시 실행하세요.", "확인");
                return;
            }
            var work = LookdevSampleImporter.FindWorkspaceRoot();
            if (work == null)
            {
                EditorUtility.DisplayDialog("GhostX 클라", "02.Content 폴더를 찾지 못했습니다.", "확인");
                return;
            }

            var models = WeaponLook.AllModels().Distinct().OrderBy(m => m).ToList();
            var missing = new List<string>();
            var copied = new List<string>();
            try
            {
                EditorUtility.DisplayProgressBar("GhostX 클라", "무기 모델 복사 중…", 0.2f);
                AssetDatabase.StartAssetEditing();
                try
                {
                    foreach (var m in models)
                    {
                        var src = Path.Combine(work, ArmsSrc, m + ".glb");
                        if (!File.Exists(src)) { missing.Add(m); continue; }
                        LookdevSampleImporter.CopyIfChanged(src, LookdevSampleImporter.ToFull($"{Dir}/{m}.glb"));
                        copied.Add(m);
                    }
                }
                finally { AssetDatabase.StopAssetEditing(); }
                AssetDatabase.Refresh();

                EditorUtility.DisplayProgressBar("GhostX 클라", "애니메이션 설정…", 0.6f);
                foreach (var m in copied) LookdevSampleImporter.EnsureLegacyAnimation($"{Dir}/{m}.glb");

                var catalog = AssetDatabase.LoadAssetAtPath<ModelCatalog>(CatalogPath);
                if (catalog == null)
                {
                    catalog = ScriptableObject.CreateInstance<ModelCatalog>();
                    AssetDatabase.CreateAsset(catalog, CatalogPath);
                }
                catalog.Entries.Clear();
                foreach (var m in copied)
                {
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{Dir}/{m}.glb");
                    if (prefab == null) { missing.Add(m + " (임포트 실패)"); continue; }
                    catalog.Entries.Add(new ModelCatalog.Entry { Model = m, Prefab = prefab });
                }
                EditorUtility.SetDirty(catalog);
                AssetDatabase.SaveAssets();
            }
            finally { EditorUtility.ClearProgressBar(); }

            var msg = $"무기 모델 {copied.Count}종 반입 ({string.Join(", ", copied)})";
            if (missing.Count > 0) msg += $"\n없음: {string.Join(", ", missing)} → 그 계열은 무기 없이 표시";
            Debug.Log("[GhostX] " + msg);
            EditorUtility.DisplayDialog("GhostX 클라", msg + "\n\n이어서 'GhostX/Client/씬 만들기' 를 다시 실행하면 필드 씬에 연결됩니다.", "확인");
        }

        public static ModelCatalog Load() => AssetDatabase.LoadAssetAtPath<ModelCatalog>(CatalogPath);
    }
}
