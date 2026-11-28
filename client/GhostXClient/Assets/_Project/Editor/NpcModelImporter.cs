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
    /// GhostX/Client/NPC 모델 반입 — data/npcs.csv 의 model 열(n00004 등)에 맞는 **이미 변환된** 원작 NPC glb 와 업스케일 텍스처를
    /// Assets/_Project/Art/Npcs (리포 밖, gitignore) 로 복사하고, 애니메이션을 Legacy 로 맞춘 뒤 NpcCatalog.asset 을 만든다.
    /// - glb: 02.Content/00.Blender/00.원본모델/glb/NPC (model_origin KR) · 02.중국판원본모델/glb/NPC (model_origin CN) — 블렌더 갤러리 npc 항목과 같은 파일
    ///   (model_origin = gen_npcs.py 가 정함: 그 모델이 한국판 클라에 있으면 KR. 원작 NPC 49명 중 모델 자료가 없는 NPC 는 건너뜀)
    /// - 텍스처: 02.Content/00.Blender/03.업스케일/한국판|중국판/NPC/&lt;model&gt;*.png (glb 안 이미지 이름과 같음)
    /// 리메이크 NPC id → 출처(origin) → 원작 모델(npcface) 순서로 찾음 (원작 번호로 바로 찾지 않음). 근거 01.Rebuild/03.원작_동작_분석/15-NPC_제노바.md
    /// 씬 만들기 메뉴가 이 카탈로그를 필드 씬 TownController.NpcCatalog 에 연결한다.
    /// </summary>
    public static class NpcModelImporter
    {
        public const string Dir = LookdevSceneBuilder.Root + "/Art/Npcs";
        public const string CatalogPath = Dir + "/NpcCatalog.asset";
        const string KrGlb = "02.Content/00.Blender/00.원본모델/glb/NPC";
        const string CnGlb = "02.Content/00.Blender/02.중국판원본모델/glb/NPC";
        const string KrUp = "02.Content/00.Blender/03.업스케일/한국판/NPC";
        const string CnUp = "02.Content/00.Blender/03.업스케일/중국판/NPC";

        [MenuItem("GhostX/Client/NPC 모델 반입", priority = 2)]
        public static void Run() => Import(silent: false);

        public static NpcCatalog Load() => AssetDatabase.LoadAssetAtPath<NpcCatalog>(CatalogPath);

        static GameData LoadData()
        {
            var dataDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", "data"));
            return GameData.LoadFromDirectory(dataDir);
        }

        /// <summary>카탈로그에 npcs.csv 모델이 다 있는지</summary>
        public static bool UpToDate()
        {
            var cat = Load();
            if (cat == null) return false;
            try { var dd = LoadData(); return dd.Npcs.Values.Concat(dd.MissionNpcs.Values).Where(n => n.Model.Length > 0).All(n => cat.Find(n.Model)?.Prefab != null); }   // 미션 맵 NPC(mission_npcs.csv)도 (QUEST)
            catch { return true; }   // 데이터를 못 읽으면 자동 반입은 하지 않음 (메뉴로 하면 오류 창이 뜸)
        }

        public static void Import(bool silent)
        {
            if (EditorApplication.isPlaying)
            {
                if (!silent) GxDialog.DisplayDialog("GhostX 클라", "플레이 모드를 끄고 다시 실행하세요.", "확인");
                return;
            }
            var work = LookdevSampleImporter.FindWorkspaceRoot();
            if (work == null)
            {
                Debug.LogError("[GhostX] NPC 모델 반입: 02.Content 폴더를 찾지 못함");
                if (!silent) GxDialog.DisplayDialog("GhostX 클라", "02.Content 폴더를 찾지 못했습니다.", "확인");
                return;
            }
            GameData data;
            try { data = LoadData(); }
            catch (System.Exception e)
            {
                Debug.LogError($"[GhostX] NPC 모델 반입: data/*.csv 를 읽지 못함 — {e.Message}");
                if (!silent) GxDialog.DisplayDialog("GhostX 클라", $"data/*.csv 를 읽지 못했습니다:\n{e.Message}", "확인");
                return;
            }

            // 모델 → glb 를 가져올 판 = npcs.csv model_origin (gen_npcs.py: 한국판 클라에 있으면 KR). 모델 없는 NPC(원작 모델 자료 없음)는 건너뜀
            var models = new Dictionary<string, string>();
            var missing = new List<string>();
            foreach (var n in data.Npcs.Values.Concat(data.MissionNpcs.Values))   // 미션 맵 NPC(mission_npcs.csv, 같은 도감 모델 — QUEST)도
            {
                if (n.Model.Length == 0) continue;
                if (models.TryGetValue(n.Model, out var o) && o != n.ModelOrigin)
                    missing.Add($"{n.Model} (NPC 마다 model_origin 이 다름: {o} / {n.ModelOrigin} — gen_npcs.py 확인)");
                else models[n.Model] = n.ModelOrigin;
            }

            var copied = new List<string>();
            var texFiles = new Dictionary<string, List<string>>();
            try
            {
                EditorUtility.DisplayProgressBar("GhostX 클라", "NPC 모델 복사 중…", 0.2f);
                AssetDatabase.StartAssetEditing();
                try
                {
                    foreach (var kv in models)
                    {
                        var src = Path.Combine(work, kv.Value == "CN" ? CnGlb : KrGlb, kv.Key + ".glb");
                        if (!File.Exists(src)) { missing.Add($"{kv.Key} (glb 없음: {src})"); continue; }
                        LookdevSampleImporter.CopyIfChanged(src, LookdevSampleImporter.ToFull($"{Dir}/{kv.Key}.glb"));
                        copied.Add(kv.Key);
                        var upDir = Path.Combine(work, kv.Value == "CN" ? CnUp : KrUp);
                        var list = new List<string>();
                        if (Directory.Exists(upDir))
                            foreach (var f in Directory.GetFiles(upDir, kv.Key + "*.png"))
                            {
                                var name = Path.GetFileName(f).Replace(" ", "");   // 원본에 'n00029_00 .png' 같은 띄어쓰기 이름이 있음
                                var dst = $"{Dir}/Upscale/{name}";
                                LookdevSampleImporter.CopyIfChanged(f, LookdevSampleImporter.ToFull(dst));
                                list.Add(dst);
                            }
                        if (list.Count == 0) missing.Add($"{kv.Key} 업스케일 텍스처 (03.업스케일 에 없음 → 원본 저해상도)");
                        texFiles[kv.Key] = list;
                    }
                }
                finally { AssetDatabase.StopAssetEditing(); }
                AssetDatabase.Refresh();

                EditorUtility.DisplayProgressBar("GhostX 클라", "애니메이션 설정…", 0.6f);
                foreach (var m in copied) LookdevSampleImporter.EnsureLegacyAnimation($"{Dir}/{m}.glb");

                var catalog = Load();
                if (catalog == null)
                {
                    catalog = ScriptableObject.CreateInstance<NpcCatalog>();
                    AssetDatabase.CreateAsset(catalog, CatalogPath);
                }
                catalog.Entries.Clear();
                foreach (var m in copied)
                {
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{Dir}/{m}.glb");
                    if (prefab == null) { missing.Add(m + " (임포트 실패)"); continue; }
                    var e = new NpcCatalog.Entry { Model = m, Prefab = prefab };
                    foreach (var t in texFiles[m])
                    {
                        var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(t);
                        if (tex != null) e.Upscaled.Add(tex);
                    }
                    catalog.Entries.Add(e);
                }
                EditorUtility.SetDirty(catalog);
                AssetDatabase.SaveAssets();
            }
            finally { EditorUtility.ClearProgressBar(); }

            var msg = $"NPC 모델 {copied.Count}종 반입 ({string.Join(", ", copied)})";
            if (missing.Count > 0) { msg += $"\n문제: {string.Join(" · ", missing)}"; Debug.LogError("[GhostX] " + msg); }
            else Debug.Log("[GhostX] " + msg);
            if (!silent) GxDialog.DisplayDialog("GhostX 클라", msg + "\n\n이어서 'GhostX/Client/씬 만들기' 를 다시 실행하면 필드 씬에 연결됩니다.", "확인");
        }
    }

    /// <summary>컴파일 뒤 NPC 카탈로그가 npcs.csv 와 안 맞으면 자동 반입 (원작 에셋이 없는 PC 에서는 아무것도 안 함)</summary>
    [InitializeOnLoad]
    static class NpcCatalogAutoSync
    {
        static NpcCatalogAutoSync()
        {
            EditorApplication.delayCall += () =>
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode || NpcModelImporter.UpToDate()) return;
                if (LookdevSampleImporter.FindWorkspaceRoot() == null) return;
                Debug.Log("[GhostX] NPC 카탈로그에 없는 모델이 있어 자동 반입합니다");
                NpcModelImporter.Import(silent: true);
            };
        }
    }
}
