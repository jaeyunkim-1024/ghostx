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
    /// GhostX/Client/의상 모델 반입 (2026-11-30 사용자 요청 — 의상을 입으면 겉모습이 바뀌게). 근거 01.Rebuild/03.원작_동작_분석/38-의상_외형.md
    /// 원작(중국판 hmzy.exe 0x412800 · 0x412930): 의상 부위 모델 = "\Character\" + "i%d.smd" (번호 = 아이템 번호 % 100000 — 10012004 → i12004).
    /// 반입 = items.csv 1차 의상(costume) 전부의 모델 glb 를 02.Content/00.Blender/00.원본모델/glb/Character (없으면 중국판 glb/Character) 에서
    /// Assets/_Project/Art/Costumes (리포 밖, gitignore) 로 복사 → CostumeCatalog.asset (모델 이름 → 프리팹) + 03.업스케일/Character 짝.
    /// 런타임 CharacterView.SetCostume 이 이 프리팹의 메시를 캐릭터 뼈대에 다시 붙임. 몹 반입기(MobModelImporter)와 같은 구조.
    /// </summary>
    public static class CostumeModelImporter
    {
        public const string Dir = LookdevSceneBuilder.Root + "/Art/Costumes";
        public const string CatalogPath = Dir + "/CostumeCatalog.asset";
        const string SrcKr = "02.Content/00.Blender/00.원본모델/glb/Character";
        const string SrcCn = "02.Content/00.Blender/02.중국판원본모델/glb/Character";

        /// <summary>의상 아이템 → 원작 부위 모델 이름 (원작 0x412800: id % 100000, "i%d")</summary>
        public static string ModelOf(int itemId) => "i" + (itemId % 100000);

        public static List<string> RequiredModels(GameData data) =>
            data.Items.Values.Where(i => i.Type == ItemType.Costume && i.Phase == 1).Select(i => ModelOf(i.Id)).Distinct().OrderBy(m => m).ToList();

        static string Src(string work, string model, out string ed)
        {
            var kr = Path.Combine(work, SrcKr, model + ".glb");
            if (File.Exists(kr)) { ed = "KR"; return kr; }
            var cn = Path.Combine(work, SrcCn, model + ".glb");
            ed = "CN";
            return File.Exists(cn) ? cn : null;
        }

        public static bool HasModel(ModelCatalog c, string model) =>
            c != null && c.Entries.Any(e => e != null && e.Prefab != null && string.Equals(e.Model, model, System.StringComparison.OrdinalIgnoreCase));

        public static ModelCatalog Load() => AssetDatabase.LoadAssetAtPath<ModelCatalog>(CatalogPath);

        public static bool UpToDate()
        {
            var c = Load();
            if (c == null || c.UpscaleVersion != ModelUpscale.Version) return false;
            var work = LookdevSampleImporter.FindWorkspaceRoot();
            try { return RequiredModels(MobModelImporter.LoadData()).All(m => HasModel(c, m) || (work != null && Src(work, m, out _) == null)); }
            catch { return true; }
        }

        [MenuItem("GhostX/Client/의상 모델 반입", priority = 3)]
        public static void Run() => Import(silent: false);

        public static void Import(bool silent)
        {
            if (EditorApplication.isPlaying) { Debug.LogError("[GhostX] 의상 모델 반입: 플레이 모드 중이라 못 함"); return; }
            var work = LookdevSampleImporter.FindWorkspaceRoot();
            if (work == null) { Debug.LogError("[GhostX] 의상 모델 반입: 02.Content 폴더를 찾지 못함"); return; }
            GameData data;
            try { data = MobModelImporter.LoadData(); }
            catch (System.Exception e) { Debug.LogError($"[GhostX] 의상 모델 반입: data/*.csv 를 읽지 못함 — {e.Message}"); return; }

            var models = RequiredModels(data);
            var missing = new List<string>();
            var copied = new List<string>();
            var edOf = new Dictionary<string, string>();
            string upReport = "";
            try
            {
                EditorUtility.DisplayProgressBar("GhostX 클라", "의상 모델 복사 중…", 0.2f);
                AssetDatabase.StartAssetEditing();
                try
                {
                    foreach (var m in models)
                    {
                        var src = Src(work, m, out var ed);
                        if (src == null) { missing.Add(m); continue; }
                        LookdevSampleImporter.CopyIfChanged(src, LookdevSampleImporter.ToFull($"{Dir}/{m}.glb"));
                        copied.Add(m); edOf[m] = ed;
                    }
                }
                finally { AssetDatabase.StopAssetEditing(); }
                AssetDatabase.Refresh();

                var catalog = Load();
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
                EditorUtility.DisplayProgressBar("GhostX 클라", "업스케일 텍스처 연결…", 0.8f);
                upReport = ModelUpscale.Fill(work, catalog, Dir, mm => $"{Dir}/{mm}.glb", "Character", mm => edOf.TryGetValue(mm, out var e) ? e : "KR");
                catalog.UpscaleVersion = ModelUpscale.Version;
                EditorUtility.SetDirty(catalog);
                AssetDatabase.SaveAssets();
            }
            finally { EditorUtility.ClearProgressBar(); }

            var msg = $"의상 모델 {copied.Count}종 반입 · {upReport}";
            if (missing.Count > 0) msg += $"\n원작 모델 파일 없음/임포트 실패 {missing.Count}: {string.Join(", ", missing)} → 그 의상은 입어도 기본 부위로 보임";
            if (missing.Count > 0) Debug.LogError("[GhostX] " + msg); else Debug.Log("[GhostX] " + msg);
            if (!silent) GxDialog.DisplayDialog("GhostX 클라", msg + "\n\n카탈로그를 처음 만든 경우 'GhostX/Client/씬 만들기' 를 다시 실행하세요.", "확인");
        }
    }

    /// <summary>컴파일 뒤: 의상 카탈로그에 1차 의상 모델이 빠졌으면 자동 반입 (몹 카탈로그와 같은 방식)</summary>
    [InitializeOnLoad]
    static class CostumeCatalogAutoSync
    {
        static CostumeCatalogAutoSync()
        {
            EditorApplication.delayCall += () =>
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode || CostumeModelImporter.UpToDate()) return;
                if (LookdevSampleImporter.FindWorkspaceRoot() == null) return;
                Debug.Log("[GhostX] 의상 카탈로그에 없는 1차 의상 모델이 있어 자동 반입합니다");
                CostumeModelImporter.Import(silent: true);
            };
        }
    }
}
