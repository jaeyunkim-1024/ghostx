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
    /// 씬 만들기 메뉴가 이 카탈로그를 필드 씬에 연결한다. 없으면 몬스터는 캡슐로 나온다(Error 로그).
    /// QA 18 (2026-11-29): 메뉴를 잊어도 캡슐이 안 나오게 — 컴파일 뒤 자동 반입(MobCatalogAutoSync) + 맵 일괄 조립 · 씬 만들기 · Windows 배포 빌드 전
    /// ModelImportGate 가 같은 Import 를 부름 (배포 빌드는 빠진 모델이 있으면 멈춤).
    /// </summary>
    public static class MobModelImporter
    {
        public const string Dir = LookdevSceneBuilder.Root + "/Art/Mobs";
        public const string CatalogPath = Dir + "/MobCatalog.asset";
        const string MobSrc = "02.Content/00.Blender/00.원본모델/glb/Mob";
        const string MobSrcCn = "02.Content/00.Blender/02.중국판원본모델/glb/Mob";

        /// <summary>원작 몬스터 glb (한국판 glb/Mob — 반입은 이 경로만)</summary>
        public static string SourceOf(string work, string model) => Path.Combine(work, MobSrc, model + ".glb");

        /// <summary>중국판 glb/Mob 에만 있는지 (반입 경로가 아니라서 빠진 이유 안내용)</summary>
        public static bool OnlyInCn(string work, string model) =>
            !File.Exists(SourceOf(work, model)) && File.Exists(Path.Combine(work, MobSrcCn, model + ".glb"));

        public static GameData LoadData()
        {
            var dataDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", "data"));
            return GameData.LoadFromDirectory(dataDir);
        }

        /// <summary>
        /// 반입할 모델 = 배치된 몬스터(spawns.csv)의 모델만 — monsters.csv 는 2026-11-28 부터 원작 몬스터 전부(약 950종, tools/data/gen_monsters.py)라
        /// 전부 반입하면 아직 안 쓰는 모델 수백 개를 복사함. 지역 작업으로 spawns.csv 에 배치가 늘면 그 모델이 따라 들어옴
        /// </summary>
        public static List<string> RequiredModels(GameData data)
        {
            var placed = new HashSet<int>(data.Spawns.Select(s => s.MonsterId));
            return data.Monsters.Values.Where(m => placed.Contains(m.Id)).Select(m => m.Model).Where(m => !string.IsNullOrWhiteSpace(m)).Distinct().OrderBy(m => m).ToList();
        }

        /// <summary>카탈로그에 그 모델 프리팹이 있는지 (ModelCatalog.Find 는 처음 부른 뒤 사전을 캐시하므로 반입 직후 검사는 Entries 를 직접 봄)</summary>
        public static bool HasModel(ModelCatalog c, string model) =>
            c != null && c.Entries.Any(e => e != null && e.Prefab != null && string.Equals(e.Model, model, System.StringComparison.OrdinalIgnoreCase));

        /// <summary>카탈로그가 배치 몬스터 모델을 다 가졌고 업스케일 규칙도 최신인지. 원작 glb 가 아예 없는 모델은 반입해도 안 생기니 비교에서 뺌(매 컴파일 재반입 방지)</summary>
        public static bool UpToDate()
        {
            var c = Load();
            if (c == null || c.UpscaleVersion != ModelUpscale.Version) return false;
            var work = LookdevSampleImporter.FindWorkspaceRoot();
            try { return RequiredModels(LoadData()).All(m => HasModel(c, m) || (work != null && !File.Exists(SourceOf(work, m)))); }
            catch { return true; }   // 데이터를 못 읽으면 자동 반입은 하지 않음 (메뉴로 하면 오류 창이 뜸)
        }

        [MenuItem("GhostX/Client/몹 모델 반입", priority = 2)]
        public static void Run() => Import(silent: false);

        /// <summary>반입. silent = 창 없이 Console 만 (자동 반입 · ModelImportGate). 빠진 모델은 Error 로그</summary>
        public static void Import(bool silent)
        {
            if (EditorApplication.isPlaying)
            {
                if (!silent) GhostX.EditorTools.GxDialog.DisplayDialog("GhostX 클라", "플레이 모드를 끄고 다시 실행하세요.", "확인");
                else Debug.LogError("[GhostX] 몹 모델 반입: 플레이 모드 중이라 못 함");
                return;
            }
            var work = LookdevSampleImporter.FindWorkspaceRoot();
            if (work == null)
            {
                Debug.LogError("[GhostX] 몹 모델 반입: 02.Content 폴더를 찾지 못함");
                if (!silent) GhostX.EditorTools.GxDialog.DisplayDialog("GhostX 클라", "02.Content 폴더를 찾지 못했습니다.", "확인");
                return;
            }
            GameData data;
            try { data = LoadData(); }
            catch (System.Exception e)
            {
                Debug.LogError($"[GhostX] 몹 모델 반입: data/*.csv 를 읽지 못함 — {e.Message}");
                if (!silent) GhostX.EditorTools.GxDialog.DisplayDialog("GhostX 클라", $"data/*.csv 를 읽지 못했습니다:\n{e.Message}", "확인");
                return;
            }

            var models = RequiredModels(data);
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
                        var src = SourceOf(work, m);
                        if (!File.Exists(src)) { missing.Add(OnlyInCn(work, m) ? $"{m} (한국판 glb/Mob 에 없고 중국판에만 있음)" : m); continue; }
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
            if (missing.Count > 0) msg += $"\n원작 모델 파일 없음/임포트 실패: {string.Join(", ", missing)} → 그 몬스터는 캡슐로 표시";
            if (missing.Count > 0) Debug.LogError("[GhostX] " + msg); else Debug.Log("[GhostX] " + msg);
            if (!silent)
                GhostX.EditorTools.GxDialog.DisplayDialog("GhostX 클라", msg + "\n\n씬은 같은 카탈로그 에셋을 가리키므로, 카탈로그를 처음 만든 경우에만 'GhostX/Client/씬 만들기' 를 다시 실행하세요.", "확인");
        }

        public static ModelCatalog Load() => AssetDatabase.LoadAssetAtPath<ModelCatalog>(CatalogPath);
    }

    /// <summary>
    /// 컴파일 뒤: 몹 카탈로그에 배치 몬스터(spawns.csv) 모델이 빠졌거나 업스케일 짝 없는 옛것이면 자동 반입 (QA 18 — 예전엔 알림만 했음).
    /// 원작 에셋이 없는 PC 에서는 아무것도 안 함. 씬은 같은 카탈로그 에셋을 가리키므로 씬을 다시 만들 필요 없음.
    /// </summary>
    [InitializeOnLoad]
    static class MobCatalogAutoSync
    {
        static MobCatalogAutoSync()
        {
            EditorApplication.delayCall += () =>
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode || MobModelImporter.UpToDate()) return;
                if (LookdevSampleImporter.FindWorkspaceRoot() == null) return;
                Debug.Log("[GhostX] 몹 카탈로그에 없는 배치 몬스터 모델(또는 옛 업스케일 규칙)이 있어 자동 반입합니다");
                MobModelImporter.Import(silent: true);
            };
        }
    }
}
