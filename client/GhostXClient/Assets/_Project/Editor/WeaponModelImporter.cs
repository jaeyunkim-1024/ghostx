using System.Collections.Generic;
using System.IO;
using System.Linq;
using GhostX.Client.View;
using UnityEditor;
using UnityEngine;

namespace GhostX.EditorTools
{
    /// <summary>
    /// GhostX/Client/무기 모델 반입 — 게임 데이터(items.csv)의 요괴병기 전부의 본체 xp 와 손 무기 xa·xb·xc (WeaponLook) 를
    /// 에셋 매핑 표(ArmAssets, data/arm_assets.csv)가 정한 판의 원본에서 Assets/_Project/Art/Weapons/&lt;판&gt; (리포 밖, gitignore) 로 복사하고
    /// (KR = 02.Content/00.Blender/00.원본모델/glb/ARMS, CN = 02.Content/00.Blender/02.중국판원본모델/glb/ARMS)
    /// WeaponCatalog.asset (모델 이름 → 프리팹) 을 만든다. 씬 만들기 메뉴가 필드 씬에 연결한다. 없으면 손에 무기를 그리지 않는다.
    /// </summary>
    public static class WeaponModelImporter
    {
        public const string Dir = LookdevSceneBuilder.Root + "/Art/Weapons";
        public const string CatalogPath = Dir + "/WeaponCatalog.asset";
        /// <summary>카탈로그 키 "판/파일" (예: KR/xa20017) → 원본 glb (워크스페이스 기준)</summary>
        static string SourceOf(string work, string key)
        {
            var slash = key.IndexOf('/');
            var src = slash > 0 ? key.Substring(0, slash) : "";
            var file = key.Substring(slash + 1) + ".glb";
            switch (src)
            {
                case "KR": return Path.Combine(work, "02.Content/00.Blender/00.원본모델/glb/ARMS", file);
                case "CN": return Path.Combine(work, "02.Content/00.Blender/02.중국판원본모델/glb/ARMS", file);
                default:
                    Debug.LogError($"[GhostX] 무기 모델 키 '{key}' 의 판을 모름 (KR/CN 이어야 함) → data/arm_assets.csv model_src 확인");
                    return null;
            }
        }

        /// <summary>카탈로그 키 "KR/xa10001" → 판 (KR/CN)</summary>
        static string SrcOfKey(string key) { var s = key.IndexOf('/'); return s > 0 ? key.Substring(0, s) : ""; }

        [MenuItem("GhostX/Client/무기 모델 반입", priority = 3)]
        public static void Run() => Import(silent: false);

        /// <summary>카탈로그에 WeaponLook 모델(무기 xa·요괴병기 본체 xp)이 다 있는지 — 코드가 새 모델을 요구하면 false.
        /// 업스케일 짝 규칙(ModelUpscale.Version)이 바뀌어도 false → 자동 재반입</summary>
        public static bool UpToDate()
        {
            var c = Load();
            if (c == null) return false;
            if (c.UpscaleVersion != ModelUpscale.Version) return false;
            // 원작 glb 가 아예 없는 모델은 반입해도 생기지 않으니 비교에서 뺌 (매 컴파일마다 다시 반입하지 않게)
            var work = LookdevSampleImporter.FindWorkspaceRoot();
            return WeaponLook.AllModels().All(m => c.Find(m) != null
                || (work != null && (SourceOf(work, m) is var p && (p == null || !File.Exists(p)))));
        }

        public static void Import(bool silent)
        {
            if (EditorApplication.isPlaying)
            {
                if (!silent) GhostX.EditorTools.GxDialog.DisplayDialog("GhostX 클라", "플레이 모드를 끄고 다시 실행하세요.", "확인");
                return;
            }
            var work = LookdevSampleImporter.FindWorkspaceRoot();
            if (work == null)
            {
                if (!silent) GhostX.EditorTools.GxDialog.DisplayDialog("GhostX 클라", "02.Content 폴더를 찾지 못했습니다.", "확인");
                return;
            }

            var models = WeaponLook.AllModels().Distinct().OrderBy(m => m).ToList();
            var missing = new List<string>();
            var copied = new List<string>();
            string upReport = "";
            try
            {
                EditorUtility.DisplayProgressBar("GhostX 클라", "무기 모델 복사 중…", 0.2f);
                AssetDatabase.StartAssetEditing();
                try
                {
                    foreach (var m in models)
                    {
                        var src = SourceOf(work, m);
                        if (src == null || !File.Exists(src)) { missing.Add(m); continue; }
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
                EditorUtility.DisplayProgressBar("GhostX 클라", "업스케일 텍스처 연결…", 0.8f);
                upReport = ModelUpscale.Fill(work, catalog, Dir, m => $"{Dir}/{m}.glb", "ARMS", SrcOfKey);
                catalog.UpscaleVersion = ModelUpscale.Version;
                EditorUtility.SetDirty(catalog);
                AssetDatabase.SaveAssets();
            }
            finally { EditorUtility.ClearProgressBar(); }

            var msg = $"무기 모델 {copied.Count}종 반입 ({string.Join(", ", copied)}) · {upReport}";
            if (missing.Count > 0) msg += $"\n원작 모델 파일 없음: {string.Join(", ", missing)} → 그 요괴병기는 해당 부품 없이 표시";
            if (missing.Count > 0) Debug.LogError("[GhostX] " + msg); else Debug.Log("[GhostX] " + msg);
            if (silent) return;
            GhostX.EditorTools.GxDialog.DisplayDialog("GhostX 클라", msg + "\n\n이어서 'GhostX/Client/씬 만들기' 를 다시 실행하면 필드 씬에 연결됩니다.", "확인");
        }

        public static ModelCatalog Load() => AssetDatabase.LoadAssetAtPath<ModelCatalog>(CatalogPath);
    }

    /// <summary>
    /// 카탈로그 모델(glb)의 원본 텍스처마다 03.업스케일 결과를 찾아 &lt;Dir&gt;/Upscale/&lt;판&gt;/ 로 복사하고 ModelCatalog.Entry 에 짝(Originals ↔ Upscaled)으로 넣는다.
    /// 런타임은 CharacterView.ToToon → ModelCatalog.HiRes 가 짝으로 바꿔 끼움 (필드 손 무기·옆 요괴병기 본체·UI 3D 무대·진화 장면·몬스터 공통).
    /// 찾는 곳: 02.Content/00.Blender/03.업스케일/&lt;한국판|중국판&gt;/&lt;분류&gt;/&lt;glb 안 이미지 이름&gt;.png (Real-ESRGAN x4plus-anime ×4·최대 1024, _tool/upscale_all.py).
    /// 이름은 glb 안 텍스처 이름 그대로 (모델 이름과 다를 수 있음: xp10011 → xp10011_00, xp20001 → xp20001_0000 — 2026-11-26 이 차이 때문에
    /// UiStageImporter 가 "업스케일 없음"을 잘못 냈음). 중국판 그림이 한국판과 바이트가 같으면 upscale_all.py 가 한국판 결과만 만들므로
    /// (중복 제거 규칙) 원본 두 파일이 같을 때만 한국판 결과를 씀. 그 밖에 없으면 Error (원본으로 몰래 대체 금지).
    /// </summary>
    public static class ModelUpscale
    {
        /// <summary>규칙이 바뀌면 올림 → 카탈로그 자동 재반입</summary>
        public const int Version = 1;

        static string Ed(string src) => src == "CN" ? "중국판" : "한국판";
        static string RawRoot(string work, string src) =>
            Path.Combine(work, "02.Content", "00.Blender", src == "CN" ? "02.중국판원본모델" : "00.원본모델", "raw");

        static string Norm(string texName)
        {
            var n = texName.Replace(" ", "");
            var ext = Path.GetExtension(n).ToLowerInvariant();
            if (ext == ".png" || ext == ".bmp" || ext == ".tga" || ext == ".dds" || ext == ".jpg") n = n.Substring(0, n.Length - ext.Length);
            return n;
        }

        /// <summary>업스케일 결과 경로 (없으면 null, reason 에 이유). 중국판은 원본이 한국판과 같을 때만 한국판 결과</summary>
        public static string Find(string work, string src, string cat, string name, out string reason)
        {
            reason = null;
            var up = Path.Combine(work, "02.Content", "00.Blender", "03.업스케일", Ed(src), cat, name + ".png");
            if (File.Exists(up)) return up;
            if (src == "CN")
            {
                var cnRaw = Path.Combine(RawRoot(work, "CN"), cat, name + ".png");
                var krRaw = Path.Combine(RawRoot(work, "KR"), cat, name + ".png");
                var krUp = Path.Combine(work, "02.Content", "00.Blender", "03.업스케일", "한국판", cat, name + ".png");
                if (File.Exists(cnRaw) && File.Exists(krRaw) && File.Exists(krUp) && SameBytes(cnRaw, krRaw)) return krUp;
                reason = File.Exists(cnRaw) ? "중국판 결과 없음(한국판과 원본이 다름)" : "중국판 원본 png 없음";
                return null;
            }
            reason = "한국판 결과 없음";
            return null;
        }

        static bool SameBytes(string a, string b)
        {
            var fa = new FileInfo(a); var fb = new FileInfo(b);
            if (fa.Length != fb.Length) return false;
            return File.ReadAllBytes(a).SequenceEqual(File.ReadAllBytes(b));
        }

        /// <summary>카탈로그 전부 채움. 돌려줌: 요약 문장 (없는 것은 Error 로그)</summary>
        public static string Fill(string work, ModelCatalog catalog, string dir, System.Func<string, string> glbAssetOf, string cat, System.Func<string, string> srcOf)
        {
            var jobs = new List<(ModelCatalog.Entry e, Texture2D orig, string dst)>();
            var missing = new List<string>();
            int viaKr = 0;
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (var e in catalog.Entries)
                {
                    e.Originals = new List<Texture2D>();
                    e.Upscaled = new List<Texture2D>();
                    var src = srcOf(e.Model);
                    var texs = AssetDatabase.LoadAllAssetsAtPath(glbAssetOf(e.Model)).OfType<Texture2D>().Distinct().ToList();
                    foreach (var t in texs)
                    {
                        var name = Norm(t.name);
                        var up = Find(work, src, cat, name, out var why);
                        if (up == null) { missing.Add($"{e.Model}:{name} ({why})"); e.Originals.Add(t); e.Upscaled.Add(null); continue; }
                        if (src == "CN" && up.Replace('\\', '/').Contains("/한국판/")) viaKr++;
                        var dst = $"{dir}/Upscale/{src}/{name}.png";
                        LookdevSampleImporter.CopyIfChanged(up, LookdevSampleImporter.ToFull(dst));
                        jobs.Add((e, t, dst));
                    }
                }
            }
            finally { AssetDatabase.StopAssetEditing(); }
            AssetDatabase.Refresh();
            foreach (var dst in jobs.Select(j => j.dst).Distinct())
            {
                var imp = AssetImporter.GetAtPath(dst) as TextureImporter;
                if (imp != null && (!imp.mipmapEnabled || imp.anisoLevel < 8 || imp.textureCompression != TextureImporterCompression.CompressedHQ))
                {
                    imp.mipmapEnabled = true; imp.anisoLevel = 8; imp.filterMode = FilterMode.Trilinear;
                    imp.textureCompression = TextureImporterCompression.CompressedHQ;
                    imp.SaveAndReimport();
                }
            }
            int linked = 0;
            foreach (var (e, orig, dst) in jobs)
            {
                var hd = AssetDatabase.LoadAssetAtPath<Texture2D>(dst);
                if (hd == null) missing.Add($"{e.Model}:{orig.name} (반입본 임포트 실패 {dst})");
                else linked++;
                e.Originals.Add(orig); e.Upscaled.Add(hd);
            }
            if (missing.Count > 0)
                Debug.LogError($"[GhostX] {cat} 모델 업스케일 텍스처 없음 {missing.Count}장 (원본 저해상도로 보임): {string.Join(", ", missing.Distinct())} → 02.Content/00.Blender/03.업스케일/_tool 로 만든 뒤 반입 다시");
            return $"업스케일 텍스처 {linked}장 연결" + (viaKr > 0 ? $"(중국판 중 한국판과 같은 원본 {viaKr}장은 한국판 결과)" : "") + (missing.Count > 0 ? $" · 없음 {missing.Count}장" : "");
        }
    }

    /// <summary>
    /// 스크립트가 다시 컴파일되면 무기 카탈로그가 코드(WeaponLook)와 맞는지 보고, 모자라면 알아서 반입한다
    /// (예: 요괴병기 본체 모델 xp 가 새로 필요해졌는데 반입 메뉴를 다시 안 누른 경우). 원작 에셋이 없는 PC 에서는 아무것도 안 함.
    /// 씬은 같은 카탈로그 에셋을 가리키므로 씬을 다시 만들 필요 없음.
    /// </summary>
    [InitializeOnLoad]
    static class WeaponCatalogAutoSync
    {
        static WeaponCatalogAutoSync()
        {
            EditorApplication.delayCall += () =>
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode || WeaponModelImporter.UpToDate()) return;
                if (WeaponModelImporter.Load() == null && LookdevSampleImporter.FindWorkspaceRoot() == null) return;
                Debug.Log("[GhostX] 무기 카탈로그에 없는 요괴병기 모델(무기 xa·본체 xp)이 있어 자동 반입합니다");
                WeaponModelImporter.Import(silent: true);
            };
        }
    }
}
