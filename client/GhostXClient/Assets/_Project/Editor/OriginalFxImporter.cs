using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace GhostX.EditorTools
{
    /// <summary>
    /// 원작 이펙트 스크립트·그림 반입: 02.Content/00.Blender/00.원본모델/raw/effect 의 *.pps → 그 안의 *.ppi → dress_image 그림.
    /// → Assets/_Project/Art/OriginalFx/Resources/GhostXFx/ (원작 에셋, gitignore). 파일 이름은 소문자, 스크립트는 ".pps.txt"·".ppi.txt"(TextAsset).
    /// 런타임: GhostX.Client.View.Fx.OriginalFx. 다른 이펙트(스킬 등)도 Roots 에 이름을 더하거나 Import(이름들) 로 부르면 됨.
    /// </summary>
    public static class OriginalFxImporter
    {
        /// <summary>반입할 원작 이펙트 (pps 이름). 합체·해제 (FIX-C) · 형태 전환 comb awt / sepr dis_awt (#23 — 원작 0x41d846 · 0x41d995)</summary>
        public static readonly string[] Roots = { "gx_arm", "gx_disarm", "gx_ride_arm", "gx_disarm_rider", "awt", "dis_awt" };

        const string OutAsset = "Assets/_Project/Art/OriginalFx/Resources/GhostXFx";

        /// <summary>
        /// 원작 그림을 새로 만든 그림으로 바꿔 끼운다. 원작 이름 → (새 이름, 프로젝트 안 원본 경로).
        /// 합체·해제 바닥 원판 그림(potal_001 파랑, potal_002 주황)은 용 문양 원이다.
        /// 한국판 effect.pak 에도 같은 파일이 들어 있다 (확인: 한국판·중국판 바이트 동일).
        /// 사용자가 "너무 중국풍"이라고 해서 GhostX 풍 기계식 원으로 새로 만들었다 (tools/fx/make_summon_rings.py, 2026-11-25).
        /// 스크립트(크기·시간·색 그래프·가산 혼합)는 원작 그대로 두고 그림만 바꾼다.
        /// </summary>
        static readonly Dictionary<string, (string newName, string src)> Replacements =
            new Dictionary<string, (string newName, string src)>(System.StringComparer.OrdinalIgnoreCase)
            {
                { "potal_001.png", ("gx_ring_arm.png", "Assets/_Project/Art/FxCustom/gx_ring_arm.png") },
                { "potal_002.png", ("gx_ring_disarm.png", "Assets/_Project/Art/FxCustom/gx_ring_disarm.png") },
            };

        static string RawDir()
        {
            var ws = LookdevSampleImporter.FindWorkspaceRoot();
            return ws == null ? null : Path.Combine(ws, "02.Content", "00.Blender", "00.원본모델", "raw", "effect");
        }

        [MenuItem("GhostX/Client/원작 이펙트 반입", priority = 60)]
        public static void ImportMenu() => Import(false, Roots);

        /// <summary>pps 이름들과 거기 딸린 ppi·그림을 반입. 돌려줌: 새로 복사한 파일 수</summary>
        public static int Import(bool silent, params string[] roots)
        {
            var raw = RawDir();
            if (raw == null || !Directory.Exists(raw))
            {
                if (!silent) Debug.LogWarning("[GhostX] 원작 이펙트 폴더를 못 찾음 (02.Content/00.Blender/00.원본모델/raw/effect)");
                return 0;
            }
            var outFull = LookdevSampleImporter.ToFull(OutAsset);
            Directory.CreateDirectory(outFull);
            int copied = 0;
            var missing = new List<string>();
            var missingUp = new List<string>();
            var notConverted = new SortedSet<string>();
            var notInOriginal = new SortedSet<string>();
            foreach (var root in roots)
            {
                var pps = Find(raw, root + ".pps");
                if (pps == null) { missing.Add(root + ".pps"); continue; }
                copied += Copy(pps, Path.Combine(outFull, root.ToLowerInvariant() + ".pps.txt"));
                foreach (Match m in Regex.Matches(File.ReadAllText(pps), "key_info\\s+\"([^\"]+)\""))
                {
                    var name = m.Groups[1].Value;
                    var ppi = Find(raw, name + ".ppi");
                    if (ppi == null) { missing.Add(name + ".ppi"); continue; }
                    var ppiText = File.ReadAllText(ppi);
                    copied += CopyDressMesh(raw, ppiText, outFull, notConverted, notInOriginal);   // 원작 메시 (sprite 가 아니면)
                    var img = Regex.Match(ppiText, "dress_image\\s+\"([^\"]+)\"");
                    var ppiOut = Path.Combine(outFull, name.ToLowerInvariant() + ".ppi.txt");
                    if (img.Success && Replacements.TryGetValue(img.Groups[1].Value, out var rep))
                    {
                        // 새 그림으로: 스크립트의 dress_image 이름만 바꿔 쓰고, 새 그림을 복사
                        var newText = ppiText.Replace("\"" + img.Groups[1].Value + "\"", "\"" + rep.newName + "\"");
                        if (!File.Exists(ppiOut) || File.ReadAllText(ppiOut) != newText) { File.WriteAllText(ppiOut, newText); copied++; }
                        var srcFull = LookdevSampleImporter.ToFull(rep.src);
                        if (!File.Exists(srcFull)) { missing.Add(rep.src + " (python -I tools/fx/make_summon_rings.py)"); continue; }
                        copied += Copy(srcFull, Path.Combine(outFull, rep.newName));
                        continue;
                    }
                    copied += Copy(ppi, ppiOut);
                    if (!img.Success) continue;
                    var png = Find(raw, img.Groups[1].Value);
                    if (png == null) { missing.Add(img.Groups[1].Value); continue; }
                    // 그림 = 업스케일판 (없으면 원본 + Error)
                    var up = UpscaledOf(png);
                    if (up == null) missingUp.Add(Path.GetFileName(png));
                    copied += Copy(up ?? png, Path.Combine(outFull, Path.GetFileName(png).ToLowerInvariant()));
                }
            }
            if (copied > 0) AssetDatabase.Refresh();
            if (missing.Count > 0) Debug.LogWarning("[GhostX] 원작 이펙트 파일 없음: " + string.Join(", ", missing));
            LogDressMeshMissing("공용", notConverted, notInOriginal);
            if (missingUp.Count > 0)
                Debug.LogError($"[GhostX] 원작 이펙트 그림 업스케일판 없음 {missingUp.Count}장 (원본 저해상도로 반입): {string.Join(", ", missingUp)} → python -I 02.Content/00.Blender/03.업스케일/_tool/upscale_effect.py");
            if (!silent || copied > 0) Debug.Log($"[GhostX] 원작 이펙트 반입: {string.Join(", ", roots)} · 새로 복사 {copied}개 → {OutAsset}");
            return copied;
        }

        /// <summary>
        /// ppi 의 dress 가 원작 메시면(앞 6글자가 "sprite" 가 아니면 전부 — 원작 exe 규칙, OriginalFx.IsSprite) 변환본 glb 를
        /// 02.Content/00.Blender/00.원본모델/glb/effect 에서 GhostXFx/mesh/&lt;소문자&gt;.glb 로 복사. cylinder·cylinder_3·cylinder_31 도 각각 원작 메시.
        /// 원작 smd 는 있는데 glb 가 없으면 notConverted, 원작에도 없으면 notInOriginal. 돌려줌: 새로 복사한 수
        /// </summary>
        internal static int CopyDressMesh(string raw, string ppiText, string outFull, ISet<string> notConverted, ISet<string> notInOriginal)
        {
            var d = Regex.Match(ppiText, "^dress\\s+\"([^\"]+)\"", RegexOptions.Multiline);
            if (!d.Success) return 0;
            var dress = d.Groups[1].Value;
            if (GhostX.Client.View.Fx.OriginalFx.IsSprite(dress)) return 0;
            var ws = LookdevSampleImporter.FindWorkspaceRoot();
            if (ws == null) return 0;
            var glbDir = Path.Combine(ws, "02.Content", "00.Blender", "00.원본모델", "glb", "effect");
            var src = Directory.Exists(glbDir) ? Find(glbDir, dress + ".glb") : null;
            if (src == null)
            {
                if (Find(raw, dress + ".smd") != null) notConverted.Add(dress); else notInOriginal.Add(dress);
                return 0;
            }
            var meshDir = Path.Combine(outFull, "mesh");
            Directory.CreateDirectory(meshDir);
            return Copy(src, Path.Combine(meshDir, dress.ToLowerInvariant() + ".glb"));
        }

        /// <summary>
        /// 이미 반입된 모든 ppi(GhostXFx/*.ppi.txt — 어느 반입기가 넣었든)의 원작 메시를 mesh/ 에 맞춤 (cylinder 변형 포함). 돌려줌: 새로 복사한 수
        /// </summary>
        internal static int RefreshMeshes()
        {
            var raw = RawDir();
            var outFull = LookdevSampleImporter.ToFull(OutAsset);
            if (raw == null || !Directory.Exists(outFull)) return 0;
            var notConverted = new SortedSet<string>();
            var notInOriginal = new SortedSet<string>();
            int n = 0;
            foreach (var f in Directory.GetFiles(outFull, "*.ppi.txt"))
                n += CopyDressMesh(raw, File.ReadAllText(f), outFull, notConverted, notInOriginal);
            if (n > 0) { AssetDatabase.Refresh(); Debug.Log($"[GhostX] 원작 이펙트 메시 {n}개 반입 (sprite 가 아닌 dress — cylinder 변형 포함)"); }
            LogDressMeshMissing("공용", notConverted, notInOriginal);
            return n;
        }

        /// <summary>메시 없음 로그 (이름별 한 번)</summary>
        internal static void LogDressMeshMissing(string label, ICollection<string> notConverted, ICollection<string> notInOriginal)
        {
            if (notConverted.Count > 0)
                Debug.LogError($"[GhostX] 원작 {label} 이펙트 메시 {notConverted.Count}종이 변환되지 않음 (원작 raw/effect 에 smd 있음, 00.원본모델/glb/effect 에 glb 없음): {string.Join(", ", notConverted)} → 그 입자는 임시 원통으로 잘못 보임. 블렌더 변환 필요");
            if (notInOriginal.Count > 0)
                Debug.LogWarning($"[GhostX] 원작 {label} 이펙트 메시 {notInOriginal.Count}종은 원작에도 메시 파일이 없음 (한국판 raw/effect 에 smd 없음): {string.Join(", ", notInOriginal)} → 원작 엔진처럼 그 입자는 그려지지 않을 수 있음");
        }

        /// <summary>
        /// 원작 이펙트 그림의 업스케일판 (02.Content/00.Blender/03.업스케일/한국판/effect/&lt;원래 이름&gt;.png — _tool/upscale_effect.py:
        /// Real-ESRGAN x4plus-anime, ×2, 최대 1024, 색·알파 따로). 없으면 null
        /// </summary>
        static string UpscaledOf(string rawPng)
        {
            var ws = LookdevSampleImporter.FindWorkspaceRoot();
            if (ws == null) return null;
            var dir = Path.Combine(ws, "02.Content", "00.Blender", "03.업스케일", "한국판", "effect");
            return Directory.Exists(dir) ? Find(dir, Path.GetFileName(rawPng)) : null;
        }

        /// <summary>
        /// 이미 반입된 이펙트 그림(GhostXFx/*.png) 전부를 업스케일판으로 맞춤 — 어느 반입기(합체·스킬·타격·연성·레벨업)가 넣었든.
        /// 바꿔 끼운 새 그림(Replacements)은 원작 그림이 아니라 제외. 업스케일판이 없으면 Error (원본으로 몰래 두지 않음). 돌려줌: 바꾼 수
        /// </summary>
        internal static int RefreshUpscaled()
        {
            var raw = RawDir();
            var outFull = LookdevSampleImporter.ToFull(OutAsset);
            if (raw == null || !Directory.Exists(outFull)) return 0;
            var custom = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
            foreach (var rep in Replacements.Values) custom.Add(rep.newName);
            int n = 0;
            var missing = new List<string>();
            foreach (var dst in Directory.GetFiles(outFull, "*.png"))
            {
                var file = Path.GetFileName(dst);
                if (custom.Contains(file)) continue;
                var up = UpscaledOf(file);
                if (up == null) { missing.Add(file); continue; }
                n += Copy(up, dst);
            }
            if (n > 0) AssetDatabase.Refresh();
            if (n > 0) Debug.Log($"[GhostX] 원작 이펙트 그림 {n}장을 업스케일판(×2)으로 교체");
            if (missing.Count > 0)
                Debug.LogError($"[GhostX] 원작 이펙트 그림 업스케일판 없음 {missing.Count}장 (원본 저해상도로 보임): {string.Join(", ", missing)} → python -I 02.Content/00.Blender/03.업스케일/_tool/upscale_effect.py");
            return n;
        }

        /// <summary>대소문자 무시하고 raw/effect 에서 찾기 (원작 스크립트의 이름과 실제 파일 대소문자가 다름: Eff_Light_line4_rev.png)</summary>
        static string Find(string dir, string file)
        {
            var p = Path.Combine(dir, file);
            if (File.Exists(p)) return p;
            foreach (var f in Directory.GetFiles(dir))
                if (string.Equals(Path.GetFileName(f), file, System.StringComparison.OrdinalIgnoreCase)) return f;
            return null;
        }

        static int Copy(string src, string dst)
        {
            if (File.Exists(dst) && new FileInfo(dst).Length == new FileInfo(src).Length) return 0;
            File.Copy(src, dst, true);
            return 1;
        }

        internal static bool UpToDate()
        {
            var outFull = LookdevSampleImporter.ToFull(OutAsset);
            foreach (var r in Roots)
                if (!File.Exists(Path.Combine(outFull, r + ".pps.txt"))) return false;
            // 바꿔 끼운 그림이 아직 없으면(옛 반입) 다시 반입
            foreach (var rep in Replacements.Values)
                if (!File.Exists(Path.Combine(outFull, rep.newName))) return false;
            return true;
        }
    }

    /// <summary>컴파일 뒤 합체 이펙트가 반입돼 있지 않으면 자동 반입 (사용자가 메뉴를 누르지 않아도 되게)</summary>
    [InitializeOnLoad]
    static class OriginalFxAutoSync
    {
        static OriginalFxAutoSync()
        {
            EditorApplication.delayCall += () =>
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode) return;
                if (LookdevSampleImporter.FindWorkspaceRoot() == null) return;
                if (!OriginalFxImporter.UpToDate()) OriginalFxImporter.Import(true, OriginalFxImporter.Roots);
                // 다른 반입기(스킬·타격·연성·레벨업)가 넣은 그림까지 매번 업스케일판으로 맞춤 (같은 크기면 복사 안 함 — 가벼움)
                OriginalFxImporter.RefreshUpscaled();
                OriginalFxImporter.RefreshMeshes();   // 합체 이펙트의 cylinder·cylinder_31 등 모든 반입 ppi 의 원작 메시
            };
        }
    }
}
