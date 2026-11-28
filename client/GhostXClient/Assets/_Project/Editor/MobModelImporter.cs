using System.Collections.Generic;
using System.IO;
using System.Linq;
using GhostX.Client.View;
using GhostX.Shared.Data;
using UnityEditor;
using UnityEngine;

namespace GhostX.EditorTools
{
    /// <summary>
    /// GhostX/Client/몹 모델 반입 — data/monsters.csv 의 model 열(m00062 등)에 해당하는 원작 몬스터 glb 를
    /// 02.Content/00.Blender/00.원본모델/glb/Mob 에서 Assets/_Project/Art/Mobs (리포 밖, gitignore) 로 복사하고,
    /// 애니메이션을 Legacy 로 맞춘 뒤 MobCatalog.asset (모델 이름 → 프리팹) 을 만든다.
    /// 씬 만들기 메뉴가 이 카탈로그를 필드 씬에 연결한다. 없으면 몬스터는 캡슐로 나온다.
    /// </summary>
    public static class MobModelImporter
    {
        public const string Dir = LookdevSceneBuilder.Root + "/Art/Mobs";
        public const string CatalogPath = Dir + "/MobCatalog.asset";
        const string MobSrc = "02.Content/00.Blender/00.원본모델/glb/Mob";

        [MenuItem("GhostX/Client/몹 모델 반입", priority = 2)]
        public static void Run()
        {
            if (EditorApplication.isPlaying)
            {
                GhostX.EditorTools.GxDialog.DisplayDialog("GhostX 클라", "플레이 모드를 끄고 다시 실행하세요.", "확인");
                return;
            }
            var work = LookdevSampleImporter.FindWorkspaceRoot();
            if (work == null)
            {
                GhostX.EditorTools.GxDialog.DisplayDialog("GhostX 클라", "02.Content 폴더를 찾지 못했습니다.", "확인");
                return;
            }
            var dataDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", "data"));
            GameData data;
            try { data = GameData.LoadFromDirectory(dataDir); }
            catch (System.Exception e)
            {
                GhostX.EditorTools.GxDialog.DisplayDialog("GhostX 클라", $"data/*.csv 를 읽지 못했습니다:\n{dataDir}\n{e.Message}", "확인");
                return;
            }

            // 배치된 몬스터(spawns.csv)의 모델만 — monsters.csv 는 2026-11-28 부터 원작 몬스터 전부(약 950종, tools/data/gen_monsters.py)라
            // 전부 반입하면 아직 안 쓰는 모델 수백 개를 복사함. 지역 작업으로 spawns.csv 에 배치가 늘면 그 모델이 따라 들어옴
            var placed = new HashSet<int>(data.Spawns.Select(s => s.MonsterId));
            var models = data.Monsters.Values.Where(m => placed.Contains(m.Id)).Select(m => m.Model).Where(m => !string.IsNullOrWhiteSpace(m)).Distinct().OrderBy(m => m).ToList();
            var missing = new List<string>();
            var copied = new List<string>();
            string upReport = "";
            try
            {
                EditorUtility.DisplayProgressBar("GhostX 클라", "몹 모델 복사 중…", 0.2f);
                AssetDatabase.StartAssetEditing();
                try
                {
                    foreach (var m in models)
                    {
                        var src = Path.Combine(work, MobSrc, m + ".glb");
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
                // 업스케일 텍스처 짝 (한국판 03.업스케일/한국판/Mob — 무기와 같은 규칙, 런타임 ToToon 이 끼움)
                EditorUtility.DisplayProgressBar("GhostX 클라", "업스케일 텍스처 연결…", 0.8f);
                upReport = ModelUpscale.Fill(work, catalog, Dir, mm => $"{Dir}/{mm}.glb", "Mob", _ => "KR");
                catalog.UpscaleVersion = ModelUpscale.Version;
                EditorUtility.SetDirty(catalog);
                AssetDatabase.SaveAssets();
            }
            finally { EditorUtility.ClearProgressBar(); }

            var msg = $"몹 모델 {copied.Count}종 반입 ({string.Join(", ", copied)}) · {upReport}";
            if (missing.Count > 0) msg += $"\n없음: {string.Join(", ", missing)} → 캡슐로 표시";
            Debug.Log("[GhostX] " + msg);
            GhostX.EditorTools.GxDialog.DisplayDialog("GhostX 클라", msg + "\n\n이어서 'GhostX/Client/씬 만들기' 를 다시 실행하면 필드 씬에 연결됩니다.", "확인");
        }

        public static ModelCatalog Load() => AssetDatabase.LoadAssetAtPath<ModelCatalog>(CatalogPath);
    }

    /// <summary>컴파일 뒤: 몹 카탈로그가 업스케일 짝 없이 만든 옛것이면 알림 (몹 반입은 창이 뜨는 메뉴라 자동 실행하지 않음)</summary>
    [InitializeOnLoad]
    static class MobCatalogUpscaleCheck
    {
        static MobCatalogUpscaleCheck()
        {
            EditorApplication.delayCall += () =>
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode) return;
                var c = MobModelImporter.Load();
                if (c != null && c.UpscaleVersion != ModelUpscale.Version)
                    Debug.LogError("[GhostX] 몹 카탈로그에 업스케일 텍스처 짝이 없음 → 몬스터가 원본 저해상도로 보임. 메뉴 GhostX/Client/몹 모델 반입 을 한 번 실행하세요");
            };
        }
    }
}
