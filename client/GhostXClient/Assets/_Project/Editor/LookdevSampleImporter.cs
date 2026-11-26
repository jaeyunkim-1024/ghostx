using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using GhostX.Lookdev;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace GhostX.EditorTools
{
    /// <summary>
    /// GhostX/Lookdev/샘플 모델 반입·배치
    /// 1) 02.Content 의 샘플 glb 와 그 텍스처의 업스케일본을 Assets/_Project/Art/LookdevSamples 로 복사 (리포 제외 폴더)
    /// 2) glb 임포트 설정을 Legacy 애니메이션으로, 업스케일 B 는 A 의 절반 해상도로 임포트
    /// 3) 룩뎁 씬의 Slot_ 자리에 모델을 넣고 머티리얼을 GX_Toon 으로 바꿈, 자리 표시 도형은 끔
    /// 4) 텍스처 세트 전환(LookdevTextureSets)·동작 재생(LookdevAnimPlayer) 연결
    /// 다시 실행하면 같은 결과로 덮어쓴다.
    /// </summary>
    public static class LookdevSampleImporter
    {
        const string SampleRoot = LookdevSceneBuilder.Root + "/Art/LookdevSamples";
        const string ModelDir = SampleRoot + "/Models";
        const string UpADir = SampleRoot + "/Upscale/A";
        const string UpBDir = SampleRoot + "/Upscale/B";
        const string MatDir = SampleRoot + "/Materials";
        const string ModelChildName = "Model (샘플)";

        // 원본 경로는 작업 폴더(02.Content 가 있는 곳) 기준
        const string B = "02.Content/00.Blender/";
        const string Glb = B + "00.원본모델/glb/";
        const string Attach = B + "05.작업물_검토/02.무기부착_테스트/";
        const string Yk = B + "01.요괴병기/";
        const string UpscaleRoot = B + "03.업스케일";

        struct Sample
        {
            public string slot, src, dest;
            public Sample(string slot, string src, string dest) { this.slot = slot; this.src = src; this.dest = dest; }
        }

        static readonly Sample[] Samples =
        {
            new Sample("Slot_남캐_기본의상", Glb + "Character/_assembled_male.glb", "Characters/male_base.glb"),
            new Sample("Slot_여캐_기본의상", Glb + "Character/_assembled_female.glb", "Characters/female_base.glb"),
            // 무기 5계열: 남캐 기본 의상 + 무기를 뼈에 붙인 검증본 (02-무기_부착_분석)
            new Sample("Slot_무기_세검", Attach + "attach_1_segeom_xa10001.glb", "Weapons/w1_segeom_xa10001.glb"),
            new Sample("Slot_무기_이도", Attach + "attach_2_ido_xa20001_xb20001.glb", "Weapons/w2_ido_xa20001.glb"),
            new Sample("Slot_무기_대검", Attach + "attach_3_daegeom_xa30001.glb", "Weapons/w3_daegeom_xa30001.glb"),
            new Sample("Slot_무기_너클", Attach + "attach_5_knuckle_xa50001.glb", "Weapons/w5_knuckle_xa50001.glb"),
            new Sample("Slot_무기_탑승", Attach + "attach_4_mount_xa40001.glb", "Weapons/w4_mount_xa40001.glb"),
            // 요괴병기 통합세트 (본체·무기·보조를 한 파일에)
            new Sample("Slot_요괴_두억시니", Yk + "두억시니/두억시니_통합세트.glb", "Yokai/duoksini_30025.glb"),
            new Sample("Slot_요괴_요호", Yk + "요호/요호_통합세트.glb", "Yokai/yoho_20061.glb"),
            new Sample("Slot_요괴_켈베로스", Yk + "켈베로스/켈베로스_통합세트.glb", "Yokai/kelberos_20003.glb"),
            new Sample("Slot_요괴_아마테라스", Yk + "_미등재_더미/아마테라스/아마테라스_통합세트.glb", "Yokai/amaterasu_10047.glb"),
            new Sample("Slot_요괴_네온스탤리언", Yk + "_미등재_더미/네온스탤리언/네온스탤리언_통합세트.glb", "Yokai/neonstallion_43001.glb"),
            // 몬스터: master/mob.csv 에서 같은 모델을 쓰는 항목이 가장 많은 것 (맵 배치 자료가 없어 대용)
            new Sample("Slot_일반몹_1", Glb + "Mob/m00062.glb", "Mobs/m00062_bloody_tang.glb"),   // 일반 13건
            new Sample("Slot_일반몹_2", Glb + "Mob/m00016.glb", "Mobs/m00016_pei.glb"),           // 일반 9건
            new Sample("Slot_정예몹", Glb + "Mob/m00030.glb", "Mobs/m00030_myur.glb"),            // 보스 8건
            new Sample("Slot_NPC", Glb + "NPC/n00006.glb", "Npc/n00006_jewel_merchant.glb"),
        };

        [MenuItem("GhostX/Lookdev/샘플 모델 반입·배치", priority = 2)]
        public static void Run()
        {
            if (EditorApplication.isPlaying)
            {
                GhostX.EditorTools.GxDialog.DisplayDialog("GhostX 룩뎁", "플레이 모드를 끄고 다시 실행하세요.", "확인");
                return;
            }
            var work = FindWorkspaceRoot();
            if (work == null)
            {
                GhostX.EditorTools.GxDialog.DisplayDialog("GhostX 룩뎁", "02.Content 폴더를 찾지 못했습니다 (Unity 프로젝트 위쪽 폴더에서 찾음).", "확인");
                return;
            }
            if (!OpenLookdevScene()) return;

            try
            {
                // 1) 복사
                EditorUtility.DisplayProgressBar("GhostX 룩뎁", "샘플 복사 중…", 0.05f);
                var upIndex = BuildUpscaleIndex(Path.Combine(work, UpscaleRoot));
                var copiedUp = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var missingUp = new List<string>();
                var missingSrc = new List<string>();
                AssetDatabase.StartAssetEditing();
                try
                {
                    foreach (var s in Samples)
                    {
                        var src = Path.Combine(work, s.src);
                        if (!File.Exists(src)) { missingSrc.Add(s.src); continue; }
                        CopyIfChanged(src, ToFull($"{ModelDir}/{s.dest}"));
                        foreach (var img in ReadGlbImageNames(src))
                        {
                            var file = Path.GetFileName(img);
                            if (copiedUp.Contains(file)) continue;
                            if (upIndex.TryGetValue(file, out var upSrc))
                            {
                                CopyIfChanged(upSrc, ToFull($"{UpADir}/{file}"));
                                CopyIfChanged(upSrc, ToFull($"{UpBDir}/{file}"));
                                copiedUp.Add(file);
                            }
                            else missingUp.Add(file);
                        }
                    }
                }
                finally { AssetDatabase.StopAssetEditing(); }

                EditorUtility.DisplayProgressBar("GhostX 룩뎁", "임포트 중… (캐릭터 애니 343개라 몇 분 걸릴 수 있음)", 0.25f);
                AssetDatabase.Refresh();

                // 2) 임포트 설정
                EditorUtility.DisplayProgressBar("GhostX 룩뎁", "임포트 설정…", 0.6f);
                SetupTextureImporters(copiedUp);
                foreach (var s in Samples) EnsureLegacyAnimation($"{ModelDir}/{s.dest}");

                // 3) 배치
                EditorUtility.DisplayProgressBar("GhostX 룩뎁", "씬에 배치 중…", 0.85f);
                LookdevSceneBuilder.EnsureFolder(MatDir);
                var placed = Place(out var texEntries);

                var scene = SceneManager.GetActiveScene();
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
                AssetDatabase.SaveAssets();

                var msg = new StringBuilder();
                msg.AppendLine($"배치 {placed}/{Samples.Length} · 업스케일 텍스처 {copiedUp.Count}장 · 텍스처 전환 머티리얼 {texEntries}개");
                if (missingSrc.Count > 0) msg.AppendLine($"원본 없음: {string.Join(", ", missingSrc)}");
                if (missingUp.Count > 0) msg.AppendLine($"업스케일 없음(원본 유지): {string.Join(", ", missingUp.Distinct())}");
                Debug.Log("[GhostX] 샘플 반입: " + msg);
                GhostX.EditorTools.GxDialog.DisplayDialog("GhostX 룩뎁", msg + "\nPlay ▶ 후 패널 '동작' 버튼과 '품질 > 텍스처 세트' 로 확인하세요.", "확인");
            }
            finally { EditorUtility.ClearProgressBar(); }
        }

        // ------------------------------------------------------------------ 복사

        internal static string FindWorkspaceRoot()
        {
            var d = new DirectoryInfo(Application.dataPath);
            while (d != null)
            {
                if (Directory.Exists(Path.Combine(d.FullName, "02.Content"))) return d.FullName;
                d = d.Parent;
            }
            return null;
        }

        internal static string ToFull(string assetPath) =>
            Path.GetFullPath(Path.Combine(Application.dataPath, "..", assetPath));

        internal static void CopyIfChanged(string src, string dst)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(dst));
            var si = new FileInfo(src);
            var di = new FileInfo(dst);
            if (di.Exists && di.Length == si.Length && di.LastWriteTimeUtc >= si.LastWriteTimeUtc) return;
            File.Copy(src, dst, true);
        }

        /// <summary>업스케일 png 이름 → 경로. 한국판 우선, 없으면 중국판.</summary>
        internal static Dictionary<string, string> BuildUpscaleIndex(string root)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var edition in new[] { "한국판", "중국판" })
            {
                var dir = Path.Combine(root, edition);
                if (!Directory.Exists(dir)) continue;
                foreach (var f in Directory.EnumerateFiles(dir, "*.png", SearchOption.AllDirectories))
                {
                    var n = Path.GetFileName(f);
                    if (!map.ContainsKey(n)) map[n] = f;
                }
            }
            return map;
        }

        /// <summary>glb JSON 청크의 images[].name (없으면 uri).</summary>
        internal static List<string> ReadGlbImageNames(string path)
        {
            var result = new List<string>();
            using (var fs = File.OpenRead(path))
            using (var br = new BinaryReader(fs))
            {
                br.ReadBytes(12);
                int len = br.ReadInt32();
                br.ReadInt32();
                var json = Encoding.UTF8.GetString(br.ReadBytes(len));
                var m = Regex.Match(json, "\"images\"\\s*:\\s*\\[(.*?)\\]", RegexOptions.Singleline);
                if (!m.Success) return result;
                foreach (Match o in Regex.Matches(m.Groups[1].Value, "\\{[^{}]*\\}"))
                {
                    var n = Regex.Match(o.Value, "\"name\"\\s*:\\s*\"([^\"]+)\"");
                    if (!n.Success) n = Regex.Match(o.Value, "\"uri\"\\s*:\\s*\"([^\"]+)\"");
                    if (n.Success)
                    {
                        var name = n.Groups[1].Value;
                        if (!name.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) name += ".png";
                        result.Add(name);
                    }
                }
            }
            return result;
        }

        // ------------------------------------------------------------------ 임포트 설정

        static void SetupTextureImporters(IEnumerable<string> files)
        {
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (var f in files)
                {
                    int w = ReadPngWidth(ToFull($"{UpADir}/{f}"));
                    if (w <= 0) continue;
                    Configure($"{UpADir}/{f}", Mathf.Clamp(Mathf.NextPowerOfTwo(w), 32, 8192));
                    Configure($"{UpBDir}/{f}", Mathf.Clamp(Mathf.ClosestPowerOfTwo(w / 2), 32, 8192));
                }
            }
            finally { AssetDatabase.StopAssetEditing(); }
        }

        internal static void Configure(string assetPath, int maxSize)
        {
            var ti = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (ti == null) return;
            bool dirty = false;
            if (ti.maxTextureSize != maxSize) { ti.maxTextureSize = maxSize; dirty = true; }
            if (ti.textureCompression != TextureImporterCompression.CompressedHQ) { ti.textureCompression = TextureImporterCompression.CompressedHQ; dirty = true; }
            if (!ti.sRGBTexture) { ti.sRGBTexture = true; dirty = true; }
            // 품질 (Unity 쪽 개선): 밉맵 + 트라이리니어 + 이방성 8 — 멀거나 비스듬한 면이 뭉개지거나 깜빡이지 않게
            if (!ti.mipmapEnabled) { ti.mipmapEnabled = true; dirty = true; }
            if (ti.filterMode != FilterMode.Trilinear) { ti.filterMode = FilterMode.Trilinear; dirty = true; }
            if (ti.anisoLevel < 8) { ti.anisoLevel = 8; dirty = true; }
            if (dirty) ti.SaveAndReimport();
        }

        internal static int ReadPngWidth(string path)
        {
            try
            {
                using (var fs = File.OpenRead(path))
                {
                    var h = new byte[24];
                    if (fs.Read(h, 0, 24) < 24) return 0;
                    return (h[16] << 24) | (h[17] << 16) | (h[18] << 8) | h[19];
                }
            }
            catch { return 0; }
        }

        /// <summary>glTFast 임포터의 Animation Method 를 Legacy 로 (필드 이름은 버전마다 달라 이름에 "nimationMethod" 가 들어간 것을 찾음).</summary>
        internal static void EnsureLegacyAnimation(string assetPath)
        {
            var imp = AssetImporter.GetAtPath(assetPath);
            if (imp == null) return;
            var so = new SerializedObject(imp);
            var it = so.GetIterator();
            bool changed = false, found = false;
            while (it.Next(true))
            {
                if (it.propertyType != SerializedPropertyType.Enum) continue;
                if (it.name.IndexOf("nimationMethod", StringComparison.OrdinalIgnoreCase) < 0) continue;
                found = true;
                int legacy = Array.FindIndex(it.enumNames, n => n.Equals("Legacy", StringComparison.OrdinalIgnoreCase));
                if (legacy >= 0 && it.enumValueIndex != legacy) { it.enumValueIndex = legacy; changed = true; }
                break;
            }
            if (!found) Debug.LogWarning($"[GhostX] {assetPath}: 임포터에서 Animation Method 설정을 찾지 못함 (기본값 사용)");
            if (changed)
            {
                so.ApplyModifiedPropertiesWithoutUndo();
                imp.SaveAndReimport();
            }
        }

        // ------------------------------------------------------------------ 씬 배치

        static bool OpenLookdevScene()
        {
            var active = SceneManager.GetActiveScene();
            if (active.path == LookdevSceneBuilder.ScenePath) return true;
            if (!File.Exists(LookdevSceneBuilder.ScenePath))
            {
                GhostX.EditorTools.GxDialog.DisplayDialog("GhostX 룩뎁", "룩뎁 씬이 없습니다. 먼저 'GhostX/Lookdev/씬 만들기' 를 실행하세요.", "확인");
                return false;
            }
            if (!GhostX.EditorTools.GxDialog.SaveCurrentModifiedScenesIfUserWantsTo()) return false;
            EditorSceneManager.OpenScene(LookdevSceneBuilder.ScenePath, OpenSceneMode.Single);
            return true;
        }

        static GameObject FindInScene(string name)
        {
            foreach (var root in SceneManager.GetActiveScene().GetRootGameObjects())
            {
                var t = FindDeep(root.transform, name);
                if (t != null) return t.gameObject;
            }
            return null;
        }

        static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name) return t;
            for (int i = 0; i < t.childCount; i++)
            {
                var r = FindDeep(t.GetChild(i), name);
                if (r != null) return r;
            }
            return null;
        }

        static int Place(out int texEntryCount)
        {
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(LookdevSceneBuilder.ShaderPath);
            var panel = Object.FindFirstObjectByType<LookdevPanel>(FindObjectsInactive.Include);
            LookdevTextureSets sets = null;
            if (panel != null)
            {
                sets = panel.GetComponent<LookdevTextureSets>();
                if (sets == null) sets = panel.gameObject.AddComponent<LookdevTextureSets>();
                sets.entries.Clear();
            }
            var upA = LoadTextures(UpADir);
            var upB = LoadTextures(UpBDir);
            var seenMats = new HashSet<Material>();
            int placed = 0;

            string[] weaponOrder = { "Slot_무기_세검", "Slot_무기_이도", "Slot_무기_대검", "Slot_무기_너클", "Slot_무기_탑승" };
            string[] yokaiOrder = { "Slot_요괴_두억시니", "Slot_요괴_요호", "Slot_요괴_켈베로스", "Slot_요괴_아마테라스", "Slot_요괴_네온스탤리언" };

            foreach (var s in Samples)
            {
                var slot = FindInScene(s.slot);
                var path = $"{ModelDir}/{s.dest}";
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (slot == null) { Debug.LogWarning($"[GhostX] 씬에 {s.slot} 없음 (씬 만들기 다시 실행)"); continue; }
                if (prefab == null) { Debug.LogWarning($"[GhostX] 임포트 실패 또는 glTFast 미설치: {path}"); continue; }

                // 이전 배치 제거, 자리 표시 끄기
                var old = slot.transform.Find(ModelChildName);
                if (old != null) Object.DestroyImmediate(old.gameObject);
                for (int i = 0; i < slot.transform.childCount; i++) slot.transform.GetChild(i).gameObject.SetActive(false);
                var ownRenderer = slot.GetComponent<Renderer>();
                if (ownRenderer != null)
                {
                    // 무기 자리는 슬롯 자체가 자리 표시 큐브 → 렌더러·충돌체 끄고 변환 초기화, 사람 크기에 맞게 간격 넓힘
                    ownRenderer.enabled = false;
                    var col = slot.GetComponent<Collider>();
                    if (col != null) col.enabled = false;
                    slot.transform.localScale = Vector3.one;
                    slot.transform.localRotation = Quaternion.identity;
                    int wi = Array.IndexOf(weaponOrder, s.slot);
                    if (wi >= 0) slot.transform.localPosition = new Vector3(-6f + wi * 3f, 0f, 3f);
                }

                // 요괴병기 통합세트는 부품을 옆으로 늘어놓아 폭이 넓음 → 간격 5m
                int yi = Array.IndexOf(yokaiOrder, s.slot);
                if (yi >= 0) slot.transform.localPosition = new Vector3(-10f + yi * 5f, 0f, -5f);

                var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, slot.transform);
                inst.name = ModelChildName;
                inst.transform.localPosition = Vector3.zero;
                inst.transform.localRotation = Quaternion.identity;
                inst.transform.localScale = Vector3.one;
                if (inst.GetComponent<LookdevAnimPlayer>() == null) inst.AddComponent<LookdevAnimPlayer>();

                var glbKey = Path.GetFileNameWithoutExtension(s.dest);
                foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
                {
                    var src = r.sharedMaterials;
                    var dst = new Material[src.Length];
                    for (int i = 0; i < src.Length; i++)
                    {
                        dst[i] = ToToon(shader, src[i], glbKey, out var baseTex);
                        if (sets != null && dst[i] != null && baseTex != null && seenMats.Add(dst[i]))
                        {
                            var key = baseTex.name.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? baseTex.name : baseTex.name + ".png";
                            upA.TryGetValue(key, out var a);
                            upB.TryGetValue(key, out var b);
                            sets.entries.Add(new LookdevTextureSets.Entry { material = dst[i], original = baseTex, upscaleA = a, upscaleB = b });
                        }
                    }
                    r.sharedMaterials = dst;
                    if (r is SkinnedMeshRenderer smr) smr.updateWhenOffscreen = true;
                }
                placed++;
            }
            // 맵 소품(z=-10)이 요괴병기 줄(z=-5)을 가리지 않게 뒤로 6m
            var props = FindInScene("Map Props (맵 소품)");
            if (props != null) props.transform.localPosition = new Vector3(0f, 0f, -6f);

            // 고정 시점 2(요괴병기): 5종 × 5m 간격이 다 들어오게, 소품 너머로 내려다봄
            var rig = Object.FindFirstObjectByType<LookdevCameraRig>(FindObjectsInactive.Include);
            if (rig != null && rig.viewpoints != null && rig.viewpoints.Count > 1)
            {
                var v = rig.viewpoints[1];
                v.target = new Vector3(0f, 1.2f, -5f);
                v.distance = 24f;
                v.pitch = 32f;
                rig.viewpoints[1] = v;
                EditorUtility.SetDirty(rig);
            }

            if (sets != null) EditorUtility.SetDirty(sets);
            texEntryCount = sets != null ? sets.entries.Count : 0;
            return placed;
        }

        static Dictionary<string, Texture2D> LoadTextures(string dir)
        {
            var map = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
            if (!AssetDatabase.IsValidFolder(dir)) return map;
            foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { dir }))
            {
                var p = AssetDatabase.GUIDToAssetPath(guid);
                var t = AssetDatabase.LoadAssetAtPath<Texture2D>(p);
                if (t != null) map[Path.GetFileName(p)] = t;
            }
            return map;
        }

        static readonly string[] BaseTexProps = { "baseColorTexture", "_BaseMap", "_MainTex", "_BaseColorMap" };
        static readonly string[] BaseColorProps = { "baseColorFactor", "_BaseColor", "_Color" };

        /// <summary>glTFast 머티리얼 → GX_Toon 머티리얼 (glb 이름 + 원래 머티리얼 이름으로 저장, 다시 실행 시 재사용).</summary>
        internal static Material ToToon(Shader shader, Material src, string glbKey, out Texture baseTex, string matDir = null)
        {
            baseTex = null;
            if (src == null) return null;
            foreach (var p in BaseTexProps)
                if (src.HasProperty(p) && src.GetTexture(p) != null) { baseTex = src.GetTexture(p); break; }
            var color = Color.white;
            foreach (var p in BaseColorProps)
                if (src.HasProperty(p)) { color = src.GetColor(p); break; }

            var safe = Regex.Replace(src.name, @"[^\w\-]+", "_");
            var path = $"{matDir ?? MatDir}/{glbKey}__{safe}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(shader) { name = $"{glbKey}__{safe}" };
                AssetDatabase.CreateAsset(m, path);
            }
            m.shader = shader;
            m.SetTexture("_BaseMap", baseTex);
            m.SetColor("_BaseColor", color);
            m.SetFloat("_OutlineOn", 1f);

            // 알파: glTF MASK(_ALPHATEST_ON) 와 BLEND(투명 큐) 모두 GX_Toon 에선 알파 잘라내기로
            bool mask = src.IsKeywordEnabled("_ALPHATEST_ON") || src.renderQueue >= 2450;
            float cutoff = src.HasProperty("alphaCutoff") ? src.GetFloat("alphaCutoff") : 0.5f;
            m.SetFloat("_AlphaClip", mask ? 1f : 0f);
            m.SetFloat("_Cutoff", Mathf.Clamp01(cutoff));
            if (mask) m.EnableKeyword("_ALPHATEST_ON"); else m.DisableKeyword("_ALPHATEST_ON");

            // 양면
            bool doubleSided = (src.HasProperty("_CullMode") && src.GetFloat("_CullMode") == 0f)
                               || (src.HasProperty("_Cull") && src.GetFloat("_Cull") == 0f)
                               || src.doubleSidedGI;
            m.SetFloat("_Cull", doubleSided ? 0f : 2f);

            EditorUtility.SetDirty(m);
            return m;
        }
    }
}
