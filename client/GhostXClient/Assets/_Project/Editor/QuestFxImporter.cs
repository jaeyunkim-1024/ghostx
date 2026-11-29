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
    /// 퀘스트 연출 반입 (27-이벤트장면_트리거_연출.md) — 원작 에셋이라 리포 밖(gitignore) 폴더로.
    /// ① 원작 이펙트: 조사 지점 trigger_0·1·2 + data/quest_fx_triggers.csv 의 eff + data/event_scene_actions.csv 의 EFT
    ///    → OriginalFxImporter (한국판 raw/effect pps·ppi·업스케일 그림·메시). 컴파일 뒤 자동 (있는 파일은 건너뜀).
    /// ② 이벤트 장면 몹·NPC 모델: data/event_scene_actors.csv 의 model · model_src (장면이 나온 판 먼저 — ID 충돌 규칙)
    ///    → Art/EventScene/&lt;판&gt;/&lt;모델&gt;.glb + 업스케일 텍스처 짝 → Resources/GhostXEventScene/SceneModelCatalog.asset (키 "KR/m00062").
    ///    필드 몹 카탈로그(배치된 몹만)와 따로 — 장면에만 나오는 몹·NPC 가 많음. 런타임 = EventScenePlayer (Resources.Load, 씬 연결 필요 없음).
    /// </summary>
    public static class QuestFxImporter
    {
        const string Dir = LookdevSceneBuilder.Root + "/Art/EventScene";
        const string CatalogDir = Dir + "/Resources/GhostXEventScene";
        public const string CatalogPath = CatalogDir + "/SceneModelCatalog.asset";

        static string DataDir() => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", "data"));

        static CsvTable Csv(string name)
        {
            var p = Path.Combine(DataDir(), name);
            if (!File.Exists(p)) { Debug.LogError($"[GhostX] 퀘스트 연출 반입: data/{name} 없음 → python -I tools/data/gen_quest_fx.py"); return null; }
            return CsvTable.Parse(name, File.ReadAllText(p));
        }

        [MenuItem("GhostX/Client/퀘스트 연출 반입 (이펙트·장면 모델)", priority = 64)]
        public static void ImportMenu()
        {
            int fx = ImportFx(false);
            var msg = ImportModels(false);
            GxDialog.DisplayDialog("GhostX 클라", $"퀘스트 연출 이펙트 새 파일 {fx}개\n{msg}", "확인");
        }

        // ------------------------------------------------------------------ 이펙트

        public static List<string> FxNames()
        {
            var names = new SortedSet<string> { "trigger_0", "trigger_1", "trigger_2" };   // 조사 지점 표시·성공 (0x53cfee · 0x53f517)
            var t = Csv("quest_fx_triggers.csv");
            if (t != null)
                foreach (var r in t.Rows)
                    if (r.Str("kind") == "eff" && r.Str("name").Length > 0 && !r.Str("name").StartsWith("playtrans")) names.Add(r.Str("name").ToLowerInvariant());
            var a = Csv("event_scene_actions.csv");
            if (a != null)
                foreach (var r in a.Rows)
                    if (r.Str("kind") == "EFT" && r.Str("text").Length > 0 && r.Str("text") != "playtrans") names.Add(r.Str("text").ToLowerInvariant());
            return names.ToList();
        }

        public static int ImportFx(bool silent)
        {
            var ws = LookdevSampleImporter.FindWorkspaceRoot();
            if (ws == null) { if (!silent) Debug.LogError("[GhostX] 퀘스트 연출 이펙트 반입: 워크스페이스를 못 찾음"); return 0; }
            return SkillFxImporter.ImportWithMeshes(silent, ws, FxNames(), "퀘스트 연출");
        }

        // ------------------------------------------------------------------ 장면 모델

        static List<(string key, string src, string model)> SceneModels()
        {
            var list = new List<(string, string, string)>();
            var t = Csv("event_scene_actors.csv");
            if (t == null) return list;
            var seen = new HashSet<string>();
            foreach (var r in t.Rows)
            {
                var m = r.Str("model"); var src = r.Str("model_src");
                if (m.Length == 0 || src.Length == 0) continue;   // 원작 변환 모델 없음 (생성기 참고 목록 — 런타임 Error + 캡슐)
                var key = $"{src}/{m}";
                if (seen.Add(key)) list.Add((key, src, m));
            }
            return list;
        }

        /// <summary>변환 모델 폴더: n%05d · nx%05d(CHAINFO NPC 모습) = NPC, i%d(CHAINFO 옷 한 벌) = Character, 그 밖 = Mob</summary>
        static string FolderOf(string model) => model.StartsWith("n") ? "NPC" : model.StartsWith("i") ? "Character" : "Mob";

        /// <summary>반입 검사(ModelImportGate)용: 장면 배우 모델 키 목록 ("KR/m00062" …)과 원작 glb 경로</summary>
        public static List<(string key, string glb)> RequiredSceneModels()
        {
            var work = LookdevSampleImporter.FindWorkspaceRoot();
            return SceneModels().Select(m => (m.key, work == null ? "" :
                Path.Combine(work, "02.Content", "00.Blender", m.src == "CN" ? "02.중국판원본모델" : "00.원본모델", "glb", FolderOf(m.model), m.model + ".glb"))).ToList();
        }

        public static ModelCatalog LoadCatalog() => AssetDatabase.LoadAssetAtPath<ModelCatalog>(CatalogPath);

        public static bool ModelsUpToDate()
        {
            var cat = AssetDatabase.LoadAssetAtPath<ModelCatalog>(CatalogPath);
            if (cat == null) return false;
            try { return cat.UpscaleVersion == ModelUpscale.Version && SceneModels().All(m => cat.Find(m.key) != null); }
            catch { return true; }
        }

        public static string ImportModels(bool silent)
        {
            if (EditorApplication.isPlaying) return "플레이 모드에서는 반입하지 않음";
            var work = LookdevSampleImporter.FindWorkspaceRoot();
            if (work == null) return "02.Content 폴더를 못 찾음";
            var models = SceneModels();
            var copied = new List<(string key, string src, string model)>();
            var missing = new List<string>();
            string upMob = "", upNpc = "";
            try
            {
                EditorUtility.DisplayProgressBar("GhostX 클라", "이벤트 장면 모델 복사 중…", 0.2f);
                AssetDatabase.StartAssetEditing();
                try
                {
                    foreach (var m in models)
                    {
                        var folder = FolderOf(m.model);
                        var src = Path.Combine(work, "02.Content", "00.Blender", m.src == "CN" ? "02.중국판원본모델" : "00.원본모델", "glb", folder, m.model + ".glb");
                        if (!File.Exists(src)) { missing.Add($"{m.key} (glb 없음)"); continue; }
                        LookdevSampleImporter.CopyIfChanged(src, LookdevSampleImporter.ToFull($"{Dir}/{m.key}.glb"));
                        copied.Add(m);
                    }
                }
                finally { AssetDatabase.StopAssetEditing(); }
                AssetDatabase.Refresh();
                EditorUtility.DisplayProgressBar("GhostX 클라", "애니메이션 설정…", 0.5f);
                foreach (var m in copied) LookdevSampleImporter.EnsureLegacyAnimation($"{Dir}/{m.key}.glb");

                Directory.CreateDirectory(LookdevSampleImporter.ToFull(CatalogDir));
                AssetDatabase.Refresh();
                var catalog = AssetDatabase.LoadAssetAtPath<ModelCatalog>(CatalogPath);
                if (catalog == null)
                {
                    catalog = ScriptableObject.CreateInstance<ModelCatalog>();
                    AssetDatabase.CreateAsset(catalog, CatalogPath);
                }
                // 업스케일 짝은 몹(03.업스케일/…/Mob) · NPC(…/NPC) · 옷(…/Character — CHAINFO i%d, QA-SCENE) 폴더가 달라 따로 채운 뒤 합침
                var mobs = ScriptableObject.CreateInstance<ModelCatalog>();
                var npcs = ScriptableObject.CreateInstance<ModelCatalog>();
                var chars = ScriptableObject.CreateInstance<ModelCatalog>();
                foreach (var m in copied)
                {
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{Dir}/{m.key}.glb");
                    if (prefab == null) { missing.Add(m.key + " (임포트 실패)"); continue; }
                    var f = FolderOf(m.model);
                    (f == "NPC" ? npcs : f == "Character" ? chars : mobs).Entries.Add(new ModelCatalog.Entry { Model = m.key, Prefab = prefab });
                }
                EditorUtility.DisplayProgressBar("GhostX 클라", "업스케일 텍스처 연결…", 0.8f);
                upMob = ModelUpscale.Fill(work, mobs, Dir, k => $"{Dir}/{k}.glb", "Mob", k => k.Split('/')[0]);
                upNpc = ModelUpscale.Fill(work, npcs, Dir, k => $"{Dir}/{k}.glb", "NPC", k => k.Split('/')[0]);
                var upChar = ModelUpscale.Fill(work, chars, Dir, k => $"{Dir}/{k}.glb", "Character", k => k.Split('/')[0]);
                upNpc += $" · 옷 {upChar}";
                catalog.Entries.Clear();
                catalog.Entries.AddRange(mobs.Entries);
                catalog.Entries.AddRange(npcs.Entries);
                catalog.Entries.AddRange(chars.Entries);
                catalog.UpscaleVersion = ModelUpscale.Version;
                EditorUtility.SetDirty(catalog);
                AssetDatabase.SaveAssets();
                Object.DestroyImmediate(mobs); Object.DestroyImmediate(npcs); Object.DestroyImmediate(chars);
            }
            finally { EditorUtility.ClearProgressBar(); }
            var msg = $"이벤트 장면 모델 {copied.Count}/{models.Count}종 반입 (몹 {upMob} · NPC {upNpc})";
            if (missing.Count > 0) { msg += $"\n문제: {string.Join(" · ", missing)}"; Debug.LogError("[GhostX] " + msg); }
            else Debug.Log("[GhostX] " + msg);
            return msg;
        }

        [InitializeOnLoad]
        static class Auto
        {
            static Auto()
            {
                EditorApplication.delayCall += () =>
                {
                    if (EditorApplication.isPlayingOrWillChangePlaymode || LookdevSampleImporter.FindWorkspaceRoot() == null) return;
                    int n = ImportFx(true);
                    if (n > 0) Debug.Log($"[GhostX] 퀘스트 연출 이펙트 자동 반입: 파일 {n}개");
                    if (!ModelsUpToDate())
                    {
                        Debug.Log("[GhostX] 이벤트 장면 모델 카탈로그가 data 와 안 맞아 자동 반입합니다");
                        ImportModels(true);
                    }
                };
            }
        }
    }
}
