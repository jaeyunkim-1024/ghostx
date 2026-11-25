using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using GhostX.Client.Town;
using GhostX.Rendering;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace GhostX.EditorTools
{
    /// <summary>
    /// GhostX/Map/마을 조립 — 원작 맵 xml(raw/Map/map_&lt;id&gt;.xml)의 배치 그대로 프리팹을 만든다 (L2).
    /// - 모델 조각(.smd → glb/Map/*.glb) + 판 스프라이트(.png, 간판·창문·그림자 데칼)를 원작 위치·회전·크기로
    /// - 좌표: 원작 D3D(왼손, Y 위) → glb 변환이 Z 를 뒤집고 glTFast 가 X 를 뒤집음 = Y축 180° 회전.
    ///   그래서 위치 (−x, y, −z), 회전 오일러 (−rx, ry, −rz) [원작 각도 단위 65536 = 360°], 크기 그대로.
    /// - 텍스처는 업스케일 A(렌더 확정값)가 있으면 그것, 없으면 원본
    /// - 원작 판정(rangelist·keepoutlist)을 MapWalkArea 로 함께 넣음 (서버용은 tools/maps/export_map_walk.py → data/maps)
    /// 원작 에셋이라 결과(Art/Maps)는 리포에 넣지 않는다 (gitignore). 다시 실행하면 같은 결과로 덮어씀.
    /// </summary>
    public static class MapAssembler
    {
        /// <summary>시작 마을 = 쇼핑타운 120 (보석상점 128·의류점 129·화이트오로라 기지 121 이 모두 120 으로 이어지는 허브, 설정집 "주인공의 첫 거점")</summary>
        public const int TownMapId = 120;

        const string MapRoot = LookdevSceneBuilder.Root + "/Art/Maps";
        const string ModelDir = MapRoot + "/Models";
        const string SpriteDir = MapRoot + "/Sprites";
        const string UpDir = MapRoot + "/Upscale";
        const string MatDir = MapRoot + "/Materials";
        const string QuadPath = MapRoot + "/SpriteQuad.asset";

        const string RawMapRel = "02.Content/00.Blender/00.원본모델/raw/Map";
        const string GlbMapRel = "02.Content/00.Blender/00.원본모델/glb/Map";
        const string UpscaleRel = "02.Content/00.Blender/03.업스케일";

        /// <summary>
        /// 바닥 조각 판정: 윗면이 이 높이 이하이고 넓은 조각, 또는 이름에 floor·badak·bottom.
        /// (쇼핑타운 120 의 바닥 s_floor_02 = 윗면 y 0.00, 아래로 4.3m 두께, 면적 6,700㎡. 진열대·보석함(윗면 0.8~0.9m)은 빠져야 함)
        /// </summary>
        const float FloorMaxTop = 0.3f;
        const float FloorMinArea = 50f;
        /// <summary>같은 높이 바닥 판끼리 띄우는 간격(m). 원작 높이 차 최소 20mm 보다 충분히 작게 (7장이면 12mm)</summary>
        const float CoplanarStep = 0.002f;
        static readonly string[] FloorNames = { "floor", "badak", "bottom" };

        public static string PrefabPath(int mapId) => $"{MapRoot}/map_{mapId}.prefab";

        [MenuItem("GhostX/Map/마을 조립 (쇼핑타운 120)", priority = 1)]
        public static void AssembleTown() => Assemble(TownMapId, interactive: true);

        // ------------------------------------------------------------------ xml

        public sealed class MapObject
        {
            public int Index;
            public string Path = "";
            public Vector3 Location;
            public Vector3 RotationRaw;   // 원작 단위 (65536 = 360°)
            public Vector3 Scale;
            public Vector2 Size;          // 판 스프라이트 크기 (m)
            public float Alpha = 1f;
            public bool IsSprite => Path.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
            public string Name => System.IO.Path.GetFileNameWithoutExtension(Path.Replace('\\', '/'));
        }

        public sealed class MapXml
        {
            public int MapId;
            public List<MapObject> Objects = new List<MapObject>();
            public List<MapWalkArea.Rect2> Rects = new List<MapWalkArea.Rect2>();   // 원작 좌표
            public List<MapWalkArea.Box> Keepouts = new List<MapWalkArea.Box>();    // 원작 좌표
            public List<string> CamInfo = new List<string>();
            public int BgColorArgb;
            public HashSet<int> Film = new HashSet<int>();
        }

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static float F(string s) => float.Parse(s, NumberStyles.Float, Inv);
        static Vector3 V3(string s)
        {
            var p = s.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            return new Vector3(F(p[0]), F(p[1]), F(p[2]));
        }

        static string Section(string text, string tag)
        {
            var m = Regex.Match(text, $"<{tag}>(.*?)</{tag}>", RegexOptions.Singleline);
            return m.Success ? m.Groups[1].Value : "";
        }

        /// <summary>원작 맵 xml 읽기. 파일은 euc-kr 이지만 필요한 값은 모두 ASCII 라 ASCII 로 읽는다.</summary>
        public static MapXml Parse(int mapId, string xmlPath)
        {
            var text = Encoding.ASCII.GetString(File.ReadAllBytes(xmlPath));
            var map = new MapXml { MapId = mapId };

            var objs = Regex.Matches(Section(text, "objectlist"),
                @"<object><path>(.*?)</path><location>(.*?)</location><rotation>(.*?)</rotation><scale>(.*?)</scale><size>(.*?)</size>",
                RegexOptions.Singleline);
            for (int i = 0; i < objs.Count; i++)
            {
                var g = objs[i].Groups;
                var size = V3(g[5].Value);
                map.Objects.Add(new MapObject
                {
                    Index = i, Path = g[1].Value.Trim(), Location = V3(g[2].Value), RotationRaw = V3(g[3].Value),
                    Scale = V3(g[4].Value), Size = new Vector2(size.x, size.y),
                });
            }

            // alphalist: <info>개체번호 ARGB</info> — 상위 바이트 = 불투명도
            foreach (Match m in Regex.Matches(Section(text, "alphalist"), @"<info>\s*(\d+)\s+(-?\d+)\s*</info>"))
            {
                int idx = int.Parse(m.Groups[1].Value, Inv);
                uint argb = unchecked((uint)int.Parse(m.Groups[2].Value, Inv));
                if (idx >= 0 && idx < map.Objects.Count) map.Objects[idx].Alpha = ((argb >> 24) & 0xFF) / 255f;
            }
            foreach (Match m in Regex.Matches(Section(text, "filmlist"), @"<index>\s*(\d+)\s*</index>"))
                map.Film.Add(int.Parse(m.Groups[1].Value, Inv));

            // rangelist: <object>코드 : x0 x1 z0 z1 기울기</object>
            foreach (Match m in Regex.Matches(Section(text, "rangelist"), @"<object>\s*(-?\d+)\s*:\s*([-\d.]+)\s+([-\d.]+)\s+([-\d.]+)\s+([-\d.]+)\s+([-\d.]+)\s*</object>"))
                map.Rects.Add(new MapWalkArea.Rect2
                {
                    Code = int.Parse(m.Groups[1].Value, Inv),
                    X0 = F(m.Groups[2].Value), X1 = F(m.Groups[3].Value), Z0 = F(m.Groups[4].Value), Z1 = F(m.Groups[5].Value),
                    Slope = F(m.Groups[6].Value),
                });

            // keepoutlist: <info>x y z : x y z</info>
            foreach (Match m in Regex.Matches(Section(text, "keepoutlist"), @"<info>\s*([^:<]+):([^<]+)</info>"))
                map.Keepouts.Add(new MapWalkArea.Box { Min = V3(m.Groups[1].Value), Max = V3(m.Groups[2].Value) });

            foreach (Match m in Regex.Matches(Section(text, "caminfo"), @"<info>(.*?)</info>"))
                map.CamInfo.Add(m.Groups[1].Value.Trim());
            var bg = Regex.Match(Section(text, "bgcolor"), @"<color>\s*(-?\d+)");
            if (bg.Success) map.BgColorArgb = int.Parse(bg.Groups[1].Value, Inv);
            return map;
        }

        // ------------------------------------------------------------------ 좌표 변환 (원작 → 게임)

        public static Vector3 ToGamePos(Vector3 orig) => new Vector3(-orig.x, orig.y, -orig.z);

        public static Quaternion ToGameRot(Vector3 raw)
        {
            const float k = 360f / 65536f;
            return Quaternion.Euler(-raw.x * k, raw.y * k, -raw.z * k);
        }

        /// <summary>원작 사각형(x0..x1, z0..z1) → 게임 좌표 사각형 (부호 반대라 최소·최대가 뒤바뀜)</summary>
        public static MapWalkArea.Rect2 ToGameRect(MapWalkArea.Rect2 r) => new MapWalkArea.Rect2
        {
            X0 = -Mathf.Max(r.X0, r.X1), X1 = -Mathf.Min(r.X0, r.X1),
            Z0 = -Mathf.Max(r.Z0, r.Z1), Z1 = -Mathf.Min(r.Z0, r.Z1),
            Code = r.Code, Slope = r.Slope,
        };

        public static MapWalkArea.Box ToGameBox(MapWalkArea.Box b)
        {
            var a = ToGamePos(b.Min); var c = ToGamePos(b.Max);
            return new MapWalkArea.Box { Min = Vector3.Min(a, c), Max = Vector3.Max(a, c) };
        }

        // ------------------------------------------------------------------ 조립

        public static bool Assemble(int mapId, bool interactive)
        {
            if (EditorApplication.isPlaying)
            {
                if (interactive) EditorUtility.DisplayDialog("GhostX 맵", "플레이 모드를 끄고 다시 실행하세요.", "확인");
                return false;
            }
            var work = LookdevSampleImporter.FindWorkspaceRoot();
            if (work == null)
            {
                if (interactive) EditorUtility.DisplayDialog("GhostX 맵", "02.Content 폴더를 찾지 못했습니다.", "확인");
                return false;
            }
            var xmlPath = Path.Combine(work, RawMapRel, $"map_{mapId}.xml");
            if (!File.Exists(xmlPath))
            {
                if (interactive) EditorUtility.DisplayDialog("GhostX 맵", $"맵 xml 이 없습니다: {xmlPath}", "확인");
                return false;
            }
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(LookdevSceneBuilder.ShaderPath);
            var unlit = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null || unlit == null)
            {
                if (interactive) EditorUtility.DisplayDialog("GhostX 맵", "GX_Toon 또는 URP Unlit 셰이더를 찾지 못했습니다.", "확인");
                return false;
            }

            var map = Parse(mapId, xmlPath);
            var missing = new List<string>();
            try
            {
                EditorUtility.DisplayProgressBar("GhostX 맵", $"map_{mapId} 파일 복사…", 0.1f);
                var upIndex = LookdevSampleImporter.BuildUpscaleIndex(Path.Combine(work, UpscaleRel));
                var copiedUp = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                AssetDatabase.StartAssetEditing();
                try
                {
                    foreach (var name in map.Objects.Where(o => !o.IsSprite).Select(o => o.Name).Distinct(StringComparer.OrdinalIgnoreCase))
                    {
                        var glb = Path.Combine(work, GlbMapRel, name + ".glb");
                        if (!File.Exists(glb)) { missing.Add(name + ".glb"); continue; }
                        LookdevSampleImporter.CopyIfChanged(glb, LookdevSampleImporter.ToFull($"{ModelDir}/{name}.glb"));
                        foreach (var img in LookdevSampleImporter.ReadGlbImageNames(glb))
                            CopyUpscale(Path.GetFileName(img), upIndex, copiedUp);
                    }
                    foreach (var name in map.Objects.Where(o => o.IsSprite).Select(o => o.Name).Distinct(StringComparer.OrdinalIgnoreCase))
                    {
                        var png = Path.Combine(work, RawMapRel, name + ".png");
                        if (!File.Exists(png)) { missing.Add(name + ".png"); continue; }
                        LookdevSampleImporter.CopyIfChanged(png, LookdevSampleImporter.ToFull($"{SpriteDir}/{name}.png"));
                        CopyUpscale(name + ".png", upIndex, copiedUp);
                    }
                }
                finally { AssetDatabase.StopAssetEditing(); }

                EditorUtility.DisplayProgressBar("GhostX 맵", "임포트 중…", 0.35f);
                AssetDatabase.Refresh();
                ConfigureTextures(copiedUp);

                EditorUtility.DisplayProgressBar("GhostX 맵", "배치 중…", 0.7f);
                LookdevSceneBuilder.EnsureFolder(MatDir);
                int groundLayer = EnsureLayer(GroundHeight.LayerName);
                var quad = LoadOrCreateQuad();
                var root = Build(map, shader, unlit, quad, groundLayer, out int placed, out int skipped, out int floors);

                LookdevSceneBuilder.EnsureFolder(MapRoot);
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath(mapId));
                Object.DestroyImmediate(root);
                AssetDatabase.SaveAssets();

                var msg = $"map_{mapId}: 배치 {placed}개 (투명도 0 이라 뺀 것 {skipped}) · 바닥 콜라이더 {floors}개 · 걷는 사각형 {map.Rects.Count} · keepout {map.Keepouts.Count}"
                          + (missing.Count > 0 ? $"\n빠진 파일: {string.Join(", ", missing)}" : "")
                          + $"\n→ {PrefabPath(mapId)}";
                Debug.Log("[GhostX] 맵 조립: " + msg);
                if (interactive)
                    EditorUtility.DisplayDialog("GhostX 맵", msg + "\n\n이제 GhostX/Client/씬 만들기 를 다시 실행하면 Town 씬이 이 맵을 씁니다.", "확인");
                return true;
            }
            finally { EditorUtility.ClearProgressBar(); }
        }

        static void CopyUpscale(string file, Dictionary<string, string> upIndex, HashSet<string> copied)
        {
            if (copied.Contains(file) || !upIndex.TryGetValue(file, out var src)) return;
            LookdevSampleImporter.CopyIfChanged(src, LookdevSampleImporter.ToFull($"{UpDir}/{file}"));
            copied.Add(file);
        }

        static void ConfigureTextures(IEnumerable<string> upscaled)
        {
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (var f in upscaled)
                {
                    int w = LookdevSampleImporter.ReadPngWidth(LookdevSampleImporter.ToFull($"{UpDir}/{f}"));
                    if (w > 0) LookdevSampleImporter.Configure($"{UpDir}/{f}", Mathf.Clamp(Mathf.NextPowerOfTwo(w), 32, 8192));
                }
            }
            finally { AssetDatabase.StopAssetEditing(); }
            // 판 스프라이트는 가장자리 번짐 없게 Clamp
            foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { SpriteDir, UpDir }))
            {
                var ti = AssetImporter.GetAtPath(AssetDatabase.GUIDToAssetPath(guid)) as TextureImporter;
                if (ti == null || ti.alphaIsTransparency) continue;
                ti.alphaIsTransparency = true;
                ti.SaveAndReimport();
            }
        }

        static GameObject Build(MapXml map, Shader toon, Shader unlit, Mesh quad, int groundLayer, out int placed, out int skipped, out int floors)
        {
            placed = 0; skipped = 0; floors = 0;
            var root = new GameObject($"map_{map.MapId}");
            root.AddComponent<GXRenderTarget>().category = RenderTargetCategory.Map;
            var models = new GameObject("Models").transform; models.SetParent(root.transform, false);
            var sprites = new GameObject("Sprites").transform; sprites.SetParent(root.transform, false);

            var walk = root.AddComponent<MapWalkArea>();
            walk.MapId = map.MapId;
            walk.Rects = map.Rects.Select(ToGameRect).ToList();
            walk.Keepouts = map.Keepouts.Select(ToGameBox).ToList();
            walk.CamInfo = map.CamInfo.ToList();
            uint bg = unchecked((uint)map.BgColorArgb);
            walk.BackgroundColor = new Color(((bg >> 16) & 0xFF) / 255f, ((bg >> 8) & 0xFF) / 255f, (bg & 0xFF) / 255f, 1f);

            var upTex = LoadTextures(UpDir);
            var spriteTex = LoadTextures(SpriteDir);
            var toonCache = new Dictionary<Material, Material>();
            var coplanar = new Dictionary<int, int>();   // 바닥 높이(mm) → 지금까지 놓인 장 수

            foreach (var o in map.Objects)
            {
                if (o.Alpha <= 0.001f) { skipped++; continue; }   // 원작에서 투명도 0 = 안 보이는 개체 (출구 표시 등)
                GameObject go;
                if (o.IsSprite)
                {
                    if (!spriteTex.TryGetValue(o.Name + ".png", out var raw)) continue;
                    upTex.TryGetValue(o.Name + ".png", out var up);
                    go = new GameObject($"{o.Index:D3}_{o.Name}");
                    go.transform.SetParent(sprites, false);
                    go.AddComponent<MeshFilter>().sharedMesh = quad;
                    var mr = go.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = SpriteMaterial(unlit, o.Name, up != null ? up : raw, o.Alpha);
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    go.transform.localScale = new Vector3(Mathf.Max(o.Size.x, 0.01f), Mathf.Max(o.Size.y, 0.01f), 1f);
                }
                else
                {
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{ModelDir}/{o.Name}.glb");
                    if (prefab == null) continue;
                    go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, models);
                    go.name = $"{o.Index:D3}_{o.Name}";
                    go.transform.localScale = o.Scale;
                    foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                    {
                        var mats = r.sharedMaterials;
                        for (int i = 0; i < mats.Length; i++)
                        {
                            if (mats[i] == null) continue;
                            if (!toonCache.TryGetValue(mats[i], out var tm))
                            {
                                tm = LookdevSampleImporter.ToToon(toon, mats[i], "map_" + o.Name, out var baseTex, MatDir);
                                if (tm != null && baseTex != null)
                                {
                                    var key = baseTex.name.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? baseTex.name : baseTex.name + ".png";
                                    if (upTex.TryGetValue(key, out var a)) tm.SetTexture("_BaseMap", a);   // 렌더 확정값 = 업스케일 A
                                }
                                toonCache[mats[i]] = tm;
                            }
                            mats[i] = tm;
                        }
                        r.sharedMaterials = mats;
                    }
                }
                go.transform.localPosition = ToGamePos(o.Location);
                go.transform.localRotation = ToGameRot(o.RotationRaw);
                if (!o.IsSprite) go.transform.localScale = o.Scale;
                GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic);
                placed++;

                if (o.IsSprite)
                {
                    // 투명 판은 거리순 정렬이라 카메라가 움직이면 앞뒤가 바뀌어 깜빡임 → 원작 목록 순서로 고정
                    go.GetComponent<MeshRenderer>().sortingOrder = o.Index;
                }

                if (!o.IsSprite && IsFloor(go, o.Name))
                {
                    // 원작 바닥은 같은 높이 판을 겹쳐 깔아 둠 (map_120: y −4.300 에 7장) → 그대로 두면 z-fighting 깜빡임.
                    // 원작은 나중에 그린 판이 위 → 같은 높이끼리 목록 순서대로 2mm 씩 올림 (높이 다른 판과의 순서는 유지)
                    var yKey = Mathf.RoundToInt(go.transform.localPosition.y * 1000f);
                    coplanar.TryGetValue(yKey, out var nth);
                    coplanar[yKey] = nth + 1;
                    if (nth > 0) go.transform.localPosition += new Vector3(0f, nth * CoplanarStep, 0f);
                }

                if (!o.IsSprite && groundLayer >= 0 && IsFloor(go, o.Name))
                {
                    foreach (var mf in go.GetComponentsInChildren<MeshFilter>(true))
                    {
                        var mc = mf.gameObject.AddComponent<MeshCollider>();
                        mc.sharedMesh = mf.sharedMesh;
                        mf.gameObject.layer = groundLayer;
                    }
                    floors++;
                }
            }
            return root;
        }

        /// <summary>바닥 조각 추정 (FloorMaxTop 설명 참고)</summary>
        static bool IsFloor(GameObject go, string name)
        {
            var lower = name.ToLowerInvariant();
            if (FloorNames.Any(n => lower.Contains(n))) return true;
            var rs = go.GetComponentsInChildren<Renderer>(true);
            if (rs.Length == 0) return false;
            var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            return b.max.y <= FloorMaxTop && b.size.x * b.size.z >= FloorMinArea;
        }

        static Dictionary<string, Texture2D> LoadTextures(string dir)
        {
            var map = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
            if (!AssetDatabase.IsValidFolder(dir)) return map;
            foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { dir }))
            {
                var p = AssetDatabase.GUIDToAssetPath(guid);
                if (!p.StartsWith(dir + "/", StringComparison.Ordinal) || p.Substring(dir.Length + 1).Contains("/")) continue;   // 바로 아래 파일만
                var t = AssetDatabase.LoadAssetAtPath<Texture2D>(p);
                if (t != null) map[Path.GetFileName(p)] = t;
            }
            return map;
        }

        /// <summary>판 스프라이트용: URP Unlit 투명(알파 블렌딩)·양면. 원작 alphalist 불투명도를 색 알파로.</summary>
        static Material SpriteMaterial(Shader unlit, string name, Texture tex, float alpha)
        {
            var key = alpha >= 0.999f ? name : $"{name}_a{Mathf.RoundToInt(alpha * 100)}";
            var path = $"{MatDir}/sprite__{key}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(unlit) { name = "sprite__" + key };
                AssetDatabase.CreateAsset(m, path);
            }
            m.shader = unlit;
            m.SetTexture("_BaseMap", tex);
            m.SetColor("_BaseColor", new Color(1f, 1f, 1f, alpha));
            m.SetFloat("_Surface", 1f);   // Transparent
            m.SetFloat("_Blend", 0f);     // Alpha
            m.SetFloat("_AlphaClip", 0f);
            m.SetFloat("_Cull", 0f);      // 양면 (원작 판은 한 면이지만 좌표 변환 후 앞뒤 판정을 피함)
            m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if (m.HasProperty("_SrcBlendAlpha")) m.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
            if (m.HasProperty("_DstBlendAlpha")) m.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0f);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.DisableKeyword("_ALPHATEST_ON");
            m.SetOverrideTag("RenderType", "Transparent");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            EditorUtility.SetDirty(m);
            return m;
        }

        /// <summary>
        /// 판 스프라이트 메시: 아래-가운데가 기준점, 폭·높이 1 (개체 크기로 늘림).
        /// 원작 판의 오른쪽(+x)은 좌표 변환 후 −x 쪽이라 u 를 뒤집어 놓는다 (글자가 거울상이 되지 않게).
        /// </summary>
        static Mesh LoadOrCreateQuad()
        {
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(QuadPath);
            if (mesh != null) return mesh;
            LookdevSceneBuilder.EnsureFolder(MapRoot);
            mesh = new Mesh { name = "SpriteQuad" };
            mesh.vertices = new[] { new Vector3(0.5f, 0f, 0f), new Vector3(-0.5f, 0f, 0f), new Vector3(0.5f, 1f, 0f), new Vector3(-0.5f, 1f, 0f) };
            mesh.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f) };
            mesh.triangles = new[] { 0, 2, 1, 1, 2, 3 };
            mesh.normals = new[] { Vector3.forward, Vector3.forward, Vector3.forward, Vector3.forward };
            mesh.RecalculateBounds();
            AssetDatabase.CreateAsset(mesh, QuadPath);
            return mesh;
        }

        /// <summary>Project Settings 의 비어 있는 사용자 레이어(8~31)에 이름을 붙인다. 이미 있으면 그 번호.</summary>
        static int EnsureLayer(string name)
        {
            var existing = LayerMask.NameToLayer(name);
            if (existing >= 0) return existing;
            var tm = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset").FirstOrDefault();
            if (tm == null) return -1;
            var so = new SerializedObject(tm);
            var layers = so.FindProperty("layers");
            for (int i = 8; i < layers.arraySize; i++)
            {
                var p = layers.GetArrayElementAtIndex(i);
                if (string.IsNullOrEmpty(p.stringValue))
                {
                    p.stringValue = name;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    return i;
                }
            }
            Debug.LogWarning($"[GhostX] 빈 레이어가 없어 '{name}' 을 만들지 못함 — 바닥 높이는 0 으로 계산됨");
            return -1;
        }
    }
}
