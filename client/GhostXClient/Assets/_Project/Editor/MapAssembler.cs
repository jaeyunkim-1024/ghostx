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
        public const string MapRootPath = MapRoot;
        const string ModelDir = MapRoot + "/Models";
        const string SpriteDir = MapRoot + "/Sprites";
        const string UpDir = MapRoot + "/Upscale";
        const string MatDir = MapRoot + "/Materials";
        const string QuadPath = MapRoot + "/SpriteQuad.asset";

        const string RawMapRel = "02.Content/00.Blender/00.원본모델/raw/Map";
        const string GlbMapRel = "02.Content/00.Blender/00.원본모델/glb/Map";
        const string UpscaleRel = "02.Content/00.Blender/03.업스케일";
        /// <summary>중국판(2차) 맵 원작 자료. 한국판에 없는 파일만 여기서 찾는다 (KR 우선 규칙 — FindSource). 2026-11-28 맵 일괄 조립</summary>
        const string CnRawMapRel = "02.Content/00.Blender/02.중국판원본모델/raw/Map";
        const string CnGlbMapRel = "02.Content/00.Blender/02.중국판원본모델/glb/Map";

        /// <summary>원작 파일 찾기: 한국판 먼저, 없으면 중국판 (tools/maps/zfight_lint.asset_path 와 같은 순서). 둘 다 없으면 null</summary>
        public static string FindSource(string work, string file, bool model, out bool fromCn)
        {
            fromCn = false;
            var kr = Path.Combine(work, model ? GlbMapRel : RawMapRel, file);
            var cn = Path.Combine(work, model ? CnGlbMapRel : CnRawMapRel, file);
            var m = System.Text.RegularExpressions.Regex.Match(file, @"^map_(\d+)\.xml$");
            if (!model && m.Success)
            {
                // 맵 xml: 판 예외(data/maps/xml_source.csv 의 CN 맵은 중국판 먼저 — 원작 배치표와 맞는 판, MAPUI 2026-11-28) →
                // 각 판 폴더에서 자기 xml → 없으면 map_<id % 1000>.xml (원작 exe 0x553290 — 미션 맵 대부분은 원래 맵 xml 을 같이 씀, C5 2026-11-29).
                // tools/maps/map_source.find_map_xml 과 같은 규칙. 프리팹 이름은 게임 맵 id 그대로 (PrefabPath(mapId))
                int id = int.Parse(m.Groups[1].Value);
                var ids = id >= 1000 && id % 1000 != 0 ? new[] { id, id % 1000 } : new[] { id };
                var dirs = CnXmlMaps().Contains(id) ? new[] { (CnRawMapRel, true), (RawMapRel, false) } : new[] { (RawMapRel, false), (CnRawMapRel, true) };
                foreach (var (rel, isCn) in dirs)
                    foreach (var x in ids)
                    {
                        var p = Path.Combine(work, rel, $"map_{x}.xml");
                        if (File.Exists(p)) { fromCn = isCn; return p; }
                    }
                return null;
            }
            if (File.Exists(kr)) return kr;
            if (!File.Exists(cn)) return null;
            fromCn = true;
            return cn;
        }

        static HashSet<int> s_cnXml;

        /// <summary>data/maps/xml_source.csv 의 source=CN 맵 번호</summary>
        public static HashSet<int> CnXmlMaps()
        {
            if (s_cnXml != null) return s_cnXml;
            s_cnXml = new HashSet<int>();
            var path = Path.GetFullPath(Path.Combine(Application.dataPath, "../../../data/maps/xml_source.csv"));
            if (!File.Exists(path)) { Debug.LogError($"[GhostX] 맵 xml 판 예외 표 없음: {path} → 미궁 방 등이 한국판 xml 로 조립됨 (원작 배치와 어긋남)"); return s_cnXml; }
            foreach (var line in File.ReadAllLines(path, System.Text.Encoding.UTF8))
            {
                if (line.StartsWith("#")) continue;
                var c = line.Split(',');
                if (c.Length >= 2 && int.TryParse(c[0], out var id) && c[1].Trim().ToUpperInvariant() == "CN") s_cnXml.Add(id);
            }
            return s_cnXml;
        }

        /// <summary>마지막 Assemble 결과 (맵 일괄 조립 MapBatchAssembler 가 읽음)</summary>
        public sealed class AssembleReport
        {
            public int MapId;
            public string Error;                                   // 조립 못 함 사유 (null = 조립함)
            public bool XmlFromCn;
            public int Placed, Skipped, Floors, Rects, Keepouts;
            public List<string> Missing = new List<string>();      // 한국판·중국판 어디에도 없는 파일
            public List<string> CnFilled = new List<string>();     // 한국판에 없어 중국판에서 가져온 파일
            public int ZBefore, ZAfter, ZLeftGroups;               // z-fighting 분리 전 쌍 · 분리 후 쌍 · 다시 검사한 남은 개체쌍
        }

        public static AssembleReport LastReport { get; private set; }

        /// <summary>
        /// 바닥 조각 판정: 윗면이 이 높이 이하이고 넓은 조각, 또는 이름에 floor·badak·bottom.
        /// (쇼핑타운 120 의 바닥 s_floor_02 = 윗면 y 0.00, 아래로 4.3m 두께, 면적 6,700㎡. 진열대·보석함(윗면 0.8~0.9m)은 빠져야 함)
        /// </summary>
        const float FloorMaxTop = 0.3f;
        const float FloorMinArea = 50f;
        static readonly string[] FloorNames = { "floor", "badak", "bottom" };

        public static string PrefabPath(int mapId) => $"{MapRoot}/map_{mapId}.prefab";

        [MenuItem("GhostX/Map/마을 조립 (쇼핑타운 120)", priority = 1)]
        public static void AssembleTown() => Assemble(TownMapId, interactive: true);

        /// <summary>쇼핑타운 문으로 들어가는 실내 마을 맵 (원작 출구 2121·2128·2129). 서버 data/maps.csv 의 town 행과 같은 목록</summary>
        /// 124 루나 연구소 = 기지(121) 출구 2124 로 들어감 (2026-11-26, NPC 제노바 — 15-NPC_제노바.md)
        /// 122 루나의 방 = 기지(121) 출구 2122 로 들어감 (2026-11-28 MAPUI — 퀘스트 800 수락 NPC 루나, 미션 1001 입장 조건)
        /// 2026-11-29 C3: 하드코딩 { 121, 122, 124, 128, 129 } 대신 data/maps.csv 의 town 행 중 120 밖 전부 (MapSceneList)
        public static int[] IndoorTownMapIds => System.Array.FindAll(MapSceneList.Ids("town"), id => id != TownMapId);

        [MenuItem("GhostX/Map/실내 마을 조립 (data/maps.csv town 행 — 120 밖 전부)", priority = 2)]
        public static void AssembleIndoorTowns()
        {
            int ok = 0;
            var ids = IndoorTownMapIds;
            foreach (var id in ids) if (Assemble(id, interactive: false)) ok++;
            GhostX.EditorTools.GxDialog.DisplayDialog("GhostX 맵", $"실내 마을 {ok}/{ids.Length}개 조립. 다음: GhostX/Client/씬 만들기", "확인");
        }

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

            // alphalist: <info>개체키 ARGB</info> — 상위 바이트 = 불투명도.
            // 개체키 = objectlist 순서 + 1 (1부터). 확인: 중국판 hmzy.exe 맵 읽기 0x553a0d 키 = 1 에서 시작 → 0x556de0 개체 등록 →
            // alphalist 0x557190·filmlist 0x556fd0 이 그 키로 개체를 찾음. 2026-11-27 전에는 0부터로 읽어 알파·film 이 한 칸 뒤 개체에 붙었음
            // (예: 10010004 보스 방 바닥 위 반투명 층 yo_ground_01(0.2m)이 불투명으로, 복도 조각 ij_leftup_01 이 투명 0 으로 빠짐)
            foreach (Match m in Regex.Matches(Section(text, "alphalist"), @"<info>\s*(\d+)\s+(-?\d+)\s*</info>"))
            {
                int idx = int.Parse(m.Groups[1].Value, Inv) - 1;
                uint argb = unchecked((uint)int.Parse(m.Groups[2].Value, Inv));
                if (idx >= 0 && idx < map.Objects.Count) map.Objects[idx].Alpha = ((argb >> 24) & 0xFF) / 255f;
                else Debug.LogError($"[GhostX] map_{mapId} alphalist 개체키 {idx + 1} 이 개체 목록(1~{map.Objects.Count}) 밖");
            }
            foreach (Match m in Regex.Matches(Section(text, "filmlist"), @"<index>\s*(\d+)\s*</index>"))
                map.Film.Add(int.Parse(m.Groups[1].Value, Inv) - 1);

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
            var rep = LastReport = new AssembleReport { MapId = mapId };
            if (EditorApplication.isPlaying)
            {
                rep.Error = "플레이 모드 중";
                if (interactive) GhostX.EditorTools.GxDialog.DisplayDialog("GhostX 맵", "플레이 모드를 끄고 다시 실행하세요.", "확인");
                return false;
            }
            var work = LookdevSampleImporter.FindWorkspaceRoot();
            if (work == null)
            {
                rep.Error = "02.Content 폴더 없음";
                if (interactive) GhostX.EditorTools.GxDialog.DisplayDialog("GhostX 맵", "02.Content 폴더를 찾지 못했습니다.", "확인");
                return false;
            }
            // 한국판 raw/Map 먼저, 없으면 중국판 (2차 맵). 한국판 맵(1차·지금 게임 맵)은 예전과 같은 파일
            var xmlPath = FindSource(work, $"map_{mapId}.xml", false, out rep.XmlFromCn);
            if (xmlPath == null)
            {
                rep.Error = "xml 없음";
                if (interactive) GhostX.EditorTools.GxDialog.DisplayDialog("GhostX 맵", $"맵 xml 이 없습니다: {Path.Combine(work, RawMapRel, $"map_{mapId}.xml")} (중국판에도 없음)", "확인");
                return false;
            }
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(LookdevSceneBuilder.ShaderPath);
            var unlit = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null || unlit == null)
            {
                rep.Error = "GX_Toon 또는 URP Unlit 셰이더 없음";
                if (interactive) GhostX.EditorTools.GxDialog.DisplayDialog("GhostX 맵", "GX_Toon 또는 URP Unlit 셰이더를 찾지 못했습니다.", "확인");
                return false;
            }

            var map = Parse(mapId, xmlPath);
            var missing = rep.Missing;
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
                        var glb = FindSource(work, name + ".glb", true, out bool glbCn);
                        if (glb == null) { missing.Add(name + ".glb"); continue; }
                        if (glbCn) rep.CnFilled.Add(name + ".glb");
                        LookdevSampleImporter.CopyIfChanged(glb, LookdevSampleImporter.ToFull($"{ModelDir}/{name}.glb"));
                        foreach (var img in LookdevSampleImporter.ReadGlbImageNames(glb))
                            CopyUpscale(Path.GetFileName(img), upIndex, copiedUp);
                    }
                    foreach (var name in map.Objects.Where(o => o.IsSprite).Select(o => o.Name).Distinct(StringComparer.OrdinalIgnoreCase))
                    {
                        var png = FindSource(work, name + ".png", false, out bool pngCn);
                        if (png == null) { missing.Add(name + ".png"); continue; }
                        if (pngCn) rep.CnFilled.Add(name + ".png");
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

                rep.Placed = placed; rep.Skipped = skipped; rep.Floors = floors; rep.Rects = map.Rects.Count; rep.Keepouts = map.Keepouts.Count;
                rep.ZBefore = s_lastZ.Before; rep.ZAfter = s_lastZ.After; rep.ZLeftGroups = s_lastZLeft;
                var msg = $"map_{mapId}: 배치 {placed}개 (투명도 0 이라 뺀 것 {skipped}) · 바닥 콜라이더 {floors}개 · 걷는 사각형 {map.Rects.Count} · keepout {map.Keepouts.Count}"
                          + (missing.Count > 0 ? $"\n빠진 파일: {string.Join(", ", missing)}" : "")
                          + (rep.CnFilled.Count > 0 ? $"\n한국판에 없어 중국판에서 가져온 파일 {rep.CnFilled.Count}개{(rep.XmlFromCn ? " (중국판 맵)" : "")}" : "")
                          + $"\n→ {PrefabPath(mapId)}";
                Debug.Log("[GhostX] 맵 조립: " + msg);
                // 빠진 원작 파일은 몰래 넘어가지 않음 — 그 개체는 맵에 없다
                if (missing.Count > 0)
                    Debug.LogError($"[GhostX] 맵 조립 map_{mapId}: 원작 파일 {missing.Count}개가 한국판·중국판 어디에도 없어 그 개체를 놓지 못함 — {string.Join(", ", missing)}");
                if (interactive)
                    GhostX.EditorTools.GxDialog.DisplayDialog("GhostX 맵", msg + "\n\n이제 GhostX/Client/씬 만들기 를 다시 실행하면 Town 씬이 이 맵을 씁니다.", "확인");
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

        // 마지막 Build 의 z-fighting 결과 (AssembleReport 로 옮김)
        static MapZFight.FixStats s_lastZ;
        static int s_lastZLeft;

        static GameObject Build(MapXml map, Shader toon, Shader unlit, Mesh quad, int groundLayer, out int placed, out int skipped, out int floors)
        {
            s_lastZ = default; s_lastZLeft = 0;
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
            var placedList = new List<(MapObject o, GameObject go, bool floor)>();
            var hiddenObjs = new List<MapObject>();

            foreach (var o in map.Objects)
            {
                // 원작 투명도 0 = 안 보이는 개체 (출구 표시 등). 퀘스트 연출(trigger_cfg ready · 장면 MMOT)이 켜는 개체가 있어
                // 아래에서 "Hidden" 에 따로 조립 → z-fighting 분리·검사에는 넣고(맨 뒤 순서) 끝에 끔. 바닥 판정·개수 집계 밖 (27-이벤트장면_트리거_연출.md §4)
                if (o.Alpha <= 0.001f) { skipped++; hiddenObjs.Add(o); continue; }
                var go = MakeObject(o, sprites, models, unlit, quad, toon, toonCache, upTex, spriteTex, o.Alpha);
                if (go == null) continue;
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

                bool isFloor = !o.IsSprite && groundLayer >= 0 && IsFloor(go, o.Name);
                if (isFloor)
                {
                    foreach (var mf in go.GetComponentsInChildren<MeshFilter>(true))
                    {
                        var mc = mf.gameObject.AddComponent<MeshCollider>();
                        mc.sharedMesh = mf.sharedMesh;
                        mf.gameObject.layer = groundLayer;
                    }
                    floors++;
                }
                placedList.Add((o, go, isFloor));
            }
            // 바닥 판 스프라이트·film 층 (2026-11-27 던전 발 잠김) — z-fighting 분리 전에 자리·재질을 정함
            var groundSprites = PrepareGroundSprites(map, walk, placedList, unlit);
            // 원작 투명도 0 개체 = 꺼진 채로 (원작엔 개체가 있고 숨김 — 퀘스트 연출 QuestFx 가 켬, 27-이벤트장면_트리거_연출.md §4).
            // 켜졌을 때도 깜빡이면 안 되므로 z-fighting 분리·검사에 넣음 (분리 동안은 켜 두고 끝에 끔). 분리 순서는 맨 뒤(late) →
            // 보이는 개체 결과는 예전과 똑같고 꺼진 개체만 옮김 (대부분 보이는 개체의 같은 모델·같은 자리 사본 → 대각선 3~5mm). 바닥 판정·개수 집계 밖
            var hiddenList = new List<GameObject>();
            Transform hidden = null;
            if (hiddenObjs.Count > 0)
            {
                hidden = new GameObject("Hidden").transform; hidden.SetParent(root.transform, false);
                foreach (var o in hiddenObjs)
                {
                    var go = MakeObject(o, hidden, hidden, unlit, quad, toon, toonCache, upTex, spriteTex, 1f);   // 켜질 때는 불투명으로 보임
                    if (go == null) continue;
                    go.transform.localPosition = ToGamePos(o.Location);
                    go.transform.localRotation = ToGameRot(o.RotationRaw);
                    if (!o.IsSprite) go.transform.localScale = o.Scale;
                    else go.GetComponent<MeshRenderer>().sortingOrder = o.Index;
                    hiddenList.Add(go);
                }
            }
            // z-fighting 금지 (사용자 원칙, data/maps/README.md): 같은 평면에 겹친 면을 삼각형 단위로 찾아 분리하고, 남으면 Error 로 알림.
            // 이전 SeparateCoplanar(회전 없는 개체끼리·상자 범위만)는 등 맞댄 천장(map_120 s_chunjang_02/03)·회전 개체·같은 개체 안 겹침을 못 봤음
            var zdir = $"{MapRoot}/ZFix/map_{map.MapId}";
            if (AssetDatabase.IsValidFolder(zdir)) AssetDatabase.DeleteAsset(zdir);
            var z = MapZFight.Fix(root, zdir, go => hidden != null && go.transform.parent == hidden);
            Debug.Log($"[GhostX] map_{map.MapId}: z-fighting 겹친 삼각형쌍 {z.Before} → 개체 {z.ObjMoved}개 이동 · 삼각형 {z.TriMoved}개 이동 ({MapZFight.Step * 1000f:0}mm) → 남은 쌍 {z.After} (꺼진 개체 {hiddenList.Count}개 포함)");
            s_lastZ = z;
            s_lastZLeft = MapZFight.Report(root, $"map_{map.MapId} (조립 직후, 꺼진 개체 포함)");
            // 바닥 판정은 z-fighting 분리가 끝난 최종 자리·메시로 (옮긴 만큼 서는 높이도 같이)
            if (groundLayer >= 0) floors += AddWalkGroundColliders(map, walk, placedList, groundSprites, groundLayer);
            // 이름표 시야 판정 (NPLATE, 03-몬스터_전투_UI.md §5-1): 불투명 메시마다 판정 전용 콜라이더 자식(층 2 Ignore Raycast — 바닥·이동 판정과 분리).
            // z-fighting 분리 · 바닥 판정이 끝난 최종 메시로. 프리팹에 넣어 두어야 플레이어 빌드에서도 콜라이더가 미리 구워짐(실행 중 붙이기는 읽기 가능 메시만)
            var sdir = $"{MapRoot}/Sight/map_{map.MapId}";
            if (AssetDatabase.IsValidFolder(sdir)) AssetDatabase.DeleteAsset(sdir);
            int sightNo = 0;
            var sight = GhostX.Client.Town.NplateSight.AddColliders(root, m =>
            {
                LookdevSceneBuilder.EnsureFolder(sdir);
                AssetDatabase.CreateAsset(m, $"{sdir}/{sightNo++:D3}.asset");
            });
            Debug.Log($"[GhostX] map_{map.MapId}: 이름표 시야 판정 — 메시 {sight.Made}개 · 양면 재질 뒷면 콜라이더 {sight.TwoSided}개 · 바닥 콜라이더 같이 씀 {sight.Reused}개");
            foreach (var go in hiddenList) go.SetActive(false);
            if (hiddenObjs.Count > 0)
                Debug.Log($"[GhostX] map_{map.MapId}: 원작 투명도 0 개체 {hiddenList.Count}/{hiddenObjs.Count}개를 꺼진 채로 조립 (Hidden — 퀘스트 연출이 켬, z-fighting 검사 포함)");
            return root;
        }

        /// <summary>원작 개체 하나 만들기 (판 스프라이트 = 사각 판 + 원작/업스케일 그림, 모델 = glb + 툰 + 업스케일). 파일이 없으면 null</summary>
        static GameObject MakeObject(MapObject o, Transform sprites, Transform models, Shader unlit, Mesh quad, Shader toon,
                                     Dictionary<Material, Material> toonCache, Dictionary<string, Texture2D> upTex,
                                     Dictionary<string, Texture2D> spriteTex, float spriteAlpha)
        {
            GameObject go;
            if (o.IsSprite)
            {
                if (!spriteTex.TryGetValue(o.Name + ".png", out var raw)) return null;
                upTex.TryGetValue(o.Name + ".png", out var up);
                go = new GameObject($"{o.Index:D3}_{o.Name}");
                go.transform.SetParent(sprites, false);
                go.AddComponent<MeshFilter>().sharedMesh = quad;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = SpriteMaterial(unlit, o.Name, up != null ? up : raw, spriteAlpha);
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                go.transform.localScale = new Vector3(Mathf.Max(o.Size.x, 0.01f), Mathf.Max(o.Size.y, 0.01f), 1f);
            }
            else
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{ModelDir}/{o.Name}.glb");
                if (prefab == null) return null;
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
            return go;
        }

        // ------------------------------------------------------------------ 바닥 판정 (2026-11-27 던전 발 잠김)
        // 측정 (tools/maps/floor_check.py, 걷는 사각형 0.5m 간격): 10010004 는 바닥 콜라이더가 하나도 없어(12,280점 전부) 높이 0 으로 섰음.
        //  - 보스 방 바닥은 판 스프라이트 yo_ground_01(y 0) 이라 콜라이더 대상이 아니었고, 그 위 0.2m 의 film 층(원작 알파 0.5)이 개체키 0부터 읽기 버그로
        //    불투명이 되어 발목까지(200mm) 덮었음. 그 아래 y −0.77 의 배경판 yo_back_02 는 ZWrite 없는 판끼리 목록 순서로 그려져 바닥 위에 덮였음.
        //  - 복도 바닥 ij_* 조각은 벽·천장까지 한 메시라(윗면 5.47m) IsFloor(윗면 ≤ 0.3m) 에서 빠짐 → 턱(+4cm·+10cm)에서 발이 묻힘.
        /// <summary>걷는 사각형의 원작 바닥 높이(rangelist 마지막 값)와 이만큼 안에 있는 윗면을 바닥으로 봄 (판별)</summary>
        const float WalkFloorBand = 0.15f;
        /// <summary>바닥으로 뽑힌 개체의 콜라이더에 넣는 윗면: 원작 바닥 높이 + 이 높이까지 (턱·계단). 진열대 윗면(0.8m~)은 빠짐</summary>
        const float WalkStepMax = 0.6f;
        /// <summary>윗면 판정 (법선 y)</summary>
        const float UpNormalY = 0.7f;
        /// <summary>삼각형-사각형 겹침 여유 (m): 121 경사로 sch_slope_01 위 끝이 0.85m 단 사각형 경계에서 6mm 모자람</summary>
        const float WalkRectMargin = 0.1f;
        /// <summary>
        /// film 층(원작 filmlist — 캐릭터를 그린 뒤 따로 그리는 판, exe 0x552740(1))이 바닥 판 바로 위(이 높이 이하)에 떠 있으면
        /// 바닥 + Step 으로 내림. 원작 위치 그대로면 Unity 에선 캐릭터 발(바닥 ~ 층 높이)을 덮어 발이 묻혀 보임 (사용자: 발이 바닥에 잠김) — 그래픽 개선
        /// </summary>
        const float FilmLiftMax = 0.5f;

        /// <summary>
        /// 걷는 곳 윗면 삼각형 판정 → keep(판정 메시에 넣음), touches(원작 바닥 높이에 닿음 = 이 개체가 바닥).
        /// 겹침은 삼각형 xz 범위로 봄 — 가운데 점만 보면 벽 밑 턱처럼 사각형 경계에 걸친 긴 삼각형이 빠짐 (10010004 ij_upleft_01 턱 +3.95cm).
        /// 여러 사각형(바닥 0·0.85 등)에 걸친 큰 삼각형·경사로(121 sch_slope_01: 아래 끝 0, 위 끝 0.85)도 있으므로
        /// keep = 가장 낮은 꼭짓점 ≥ 겹친 사각형 최저 바닥 − 띠 그리고 가장 높은 꼭짓점 ≤ 최고 바닥 + WalkStepMax,
        /// touches = 가장 낮거나 높은 꼭짓점이 어느 사각형 바닥 ± WalkFloorBand. keepout 상자 안에 다 드는 삼각형은 제외
        /// </summary>
        static void WalkTri(MapWalkArea walk, Vector3 a, Vector3 b, Vector3 c, out bool keep, out bool touches)
        {
            keep = touches = false;
            float x0 = Mathf.Min(a.x, Mathf.Min(b.x, c.x)) - WalkRectMargin, x1 = Mathf.Max(a.x, Mathf.Max(b.x, c.x)) + WalkRectMargin;
            float z0 = Mathf.Min(a.z, Mathf.Min(b.z, c.z)) - WalkRectMargin, z1 = Mathf.Max(a.z, Mathf.Max(b.z, c.z)) + WalkRectMargin;
            float lo = Mathf.Min(a.y, Mathf.Min(b.y, c.y)), hi = Mathf.Max(a.y, Mathf.Max(b.y, c.y));
            float flMin = float.MaxValue, flMax = float.MinValue;
            bool near = false;
            foreach (var r in walk.Rects)
            {
                if (r.X1 < x0 || r.X0 > x1 || r.Z1 < z0 || r.Z0 > z1) continue;
                flMin = Mathf.Min(flMin, r.Slope); flMax = Mathf.Max(flMax, r.Slope);
                if (Mathf.Abs(lo - r.Slope) <= WalkFloorBand || Mathf.Abs(hi - r.Slope) <= WalkFloorBand) near = true;
            }
            if (flMin == float.MaxValue) return;
            foreach (var k in walk.Keepouts)
                if (k.Min.x <= x0 && x1 <= k.Max.x && k.Min.z <= z0 && z1 <= k.Max.z) return;
            if (lo < flMin - WalkFloorBand || hi > flMax + WalkStepMax) return;
            keep = true;
            touches = near;
        }

        static bool RectsOverlapXZ(MapWalkArea walk, Bounds b, out float floorY)
        {
            floorY = 0f;
            bool hit = false;
            foreach (var r in walk.Rects)
            {
                if (r.X1 < b.min.x || r.X0 > b.max.x || r.Z1 < b.min.z || r.Z0 > b.max.z) continue;
                if (!hit || r.Slope > floorY) floorY = r.Slope;
                hit = true;
            }
            return hit;
        }

        static readonly Dictionary<string, bool> s_opaquePng = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        /// <summary>원작 판 그림이 완전히 불투명한지 (알파 최소 ≥ 250). 반투명 가장자리가 있는 그림(그림자·간판)은 깊이를 쓰면 테두리가 깨짐</summary>
        static bool IsOpaquePng(string name)
        {
            if (s_opaquePng.TryGetValue(name, out var v)) return v;
            var full = LookdevSampleImporter.ToFull($"{SpriteDir}/{name}.png");
            v = false;
            if (File.Exists(full))
            {
                var t = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (t.LoadImage(File.ReadAllBytes(full)))
                {
                    v = true;
                    foreach (var p in t.GetPixels32()) if (p.a < 250) { v = false; break; }
                }
                else Debug.LogError($"[GhostX] 판 그림을 읽지 못함: {full}");
                Object.DestroyImmediate(t);
            }
            else Debug.LogError($"[GhostX] 판 그림 파일 없음: {full}");
            s_opaquePng[name] = v;
            return v;
        }

        /// <summary>
        /// 바닥 판 스프라이트 = 수평 · 원작 알파 1 · film 아님 · 그림 완전 불투명 · 걷는 사각형 위 (원작 바닥 높이 ± WalkStepMax).
        /// → 불투명 재질(깊이 씀, 원작 z-buffer 처럼 아래 판을 가림) + 나중에 바닥 콜라이더.
        /// film 층이 바닥 판(또는 바닥 메시) 바로 위에 떠 있으면 바닥 + Step 으로 내림 (FilmLiftMax 설명).
        /// </summary>
        static List<GameObject> PrepareGroundSprites(MapXml map, MapWalkArea walk, List<(MapObject o, GameObject go, bool floor)> placed, Shader unlit)
        {
            var ground = new List<GameObject>();
            var names = new List<string>();
            foreach (var (o, go, _) in placed)
            {
                if (!o.IsSprite || o.Alpha < 0.999f || map.Film.Contains(o.Index)) continue;
                if (Mathf.Abs((go.transform.rotation * Vector3.forward).y) < 0.999f) continue;
                var mr = go.GetComponent<MeshRenderer>();
                if (mr == null || !RectsOverlapXZ(walk, mr.bounds, out var fl)) continue;
                float y = go.transform.position.y;
                if (y < fl - WalkStepMax || y > fl + WalkStepMax) continue;
                if (!IsOpaquePng(o.Name)) continue;
                mr.sharedMaterial = OpaqueSpriteMaterial(unlit, o.Name, mr.sharedMaterial.GetTexture("_BaseMap"));
                ground.Add(go);
                names.Add($"{go.name}(y {y:0.000})");
            }
            var lowered = new List<string>();
            foreach (var (o, go, _) in placed)
            {
                if (!o.IsSprite || !map.Film.Contains(o.Index)) continue;
                if (Mathf.Abs((go.transform.rotation * Vector3.forward).y) < 0.999f) continue;
                var b = go.GetComponent<MeshRenderer>().bounds;
                float y = go.transform.position.y, best = float.NegativeInfinity;
                foreach (var (_, g2, floor2) in placed)
                {
                    if (g2 == go || !(ground.Contains(g2) || floor2)) continue;
                    var rs2 = g2.GetComponentsInChildren<Renderer>(true);
                    if (rs2.Length == 0) continue;
                    var b2 = rs2.Select(r => r.bounds).Aggregate((p, q) => { p.Encapsulate(q); return p; });
                    if (b2.max.x < b.min.x || b2.min.x > b.max.x || b2.max.z < b.min.z || b2.min.z > b.max.z) continue;
                    float top = b2.max.y;
                    if (top < y && y - top <= FilmLiftMax && top > best) best = top;
                }
                if (float.IsNegativeInfinity(best)) continue;
                var p0 = go.transform.localPosition;
                go.transform.localPosition = new Vector3(p0.x, p0.y - (y - best) + MapZFight.Step, p0.z);
                lowered.Add($"{go.name} y {y:0.000}→{best + MapZFight.Step:0.000}");
            }
            if (names.Count > 0 || lowered.Count > 0)
                Debug.Log($"[GhostX] map_{map.MapId}: 바닥 판 스프라이트 {names.Count}개 (불투명·깊이 씀·바닥 판정) {string.Join(", ", names)}"
                          + (lowered.Count > 0 ? $" · 발을 덮던 film 층을 바닥 바로 위로 {string.Join(", ", lowered)}" : ""));
            return ground;
        }

        /// <summary>
        /// 걷는 곳의 바닥 콜라이더를 더함 (기존 IsFloor 개체는 그대로):
        ///  - 바닥 판 스프라이트 → 판 평면이 윗면인 얇은 상자 (판 메시는 한 면이라 레이가 뒷면을 못 맞힘)
        ///  - IsFloor 에서 빠졌지만 걷는 사각형 안에 원작 바닥 높이(± WalkFloorBand)의 윗면이 있는 메시(던전 ij_* 처럼 벽·천장까지 한 조각)
        ///    → 그 메시의 윗면 중 걷는 사각형 안·바닥 높이 + WalkStepMax 이하만 모은 판정 메시 (벽 윗면·천장 위는 넣지 않음)
        /// </summary>
        static int AddWalkGroundColliders(MapXml map, MapWalkArea walk, List<(MapObject o, GameObject go, bool floor)> placed, List<GameObject> groundSprites, int groundLayer)
        {
            int added = 0;
            foreach (var go in groundSprites)
            {
                var bc = go.AddComponent<BoxCollider>();
                // 판 로컬: x −0.5~0.5, y 0~1, z 0 (앞 = 로컬 +z). 위쪽이 로컬 +z 인지 −z 인지에 따라 상자를 아래로
                float up = Mathf.Sign((go.transform.rotation * Vector3.forward).y);
                const float thick = 0.05f;
                bc.center = new Vector3(0f, 0.5f, -up * thick * 0.5f / Mathf.Max(go.transform.lossyScale.z, 1e-4f));
                bc.size = new Vector3(1f, 1f, thick / Mathf.Max(go.transform.lossyScale.z, 1e-4f));
                go.layer = groundLayer;
                added++;
            }

            var gdir = $"{MapRoot}/Ground/map_{map.MapId}";
            if (AssetDatabase.IsValidFolder(gdir)) AssetDatabase.DeleteAsset(gdir);
            var made = new List<string>();
            int meshNo = 0;
            foreach (var (o, go, floor) in placed)
            {
                if (o.IsSprite || floor) continue;
                bool any = false;
                foreach (var mf in go.GetComponentsInChildren<MeshFilter>(true))
                {
                    var mesh = mf.sharedMesh;
                    if (mesh == null) continue;
                    var m = mf.transform.localToWorldMatrix;
                    var verts = mesh.vertices;
                    var tris = mesh.triangles;
                    var keep = new List<int>();
                    bool qualifies = false;
                    for (int k = 0; k + 2 < tris.Length; k += 3)
                    {
                        Vector3 a = m.MultiplyPoint3x4(verts[tris[k]]), b = m.MultiplyPoint3x4(verts[tris[k + 1]]), c = m.MultiplyPoint3x4(verts[tris[k + 2]]);
                        var n = Vector3.Cross(b - a, c - a);
                        if (n.sqrMagnitude < 1e-12f || n.normalized.y < UpNormalY) continue;
                        WalkTri(walk, a, b, c, out var kept, out var touches);
                        if (!kept) continue;
                        if (touches) qualifies = true;
                        keep.Add(tris[k]); keep.Add(tris[k + 1]); keep.Add(tris[k + 2]);
                    }
                    if (!qualifies) continue;
                    LookdevSceneBuilder.EnsureFolder(gdir);
                    var gm = new Mesh { name = $"{go.name}_{mf.name}_바닥판정" };
                    gm.indexFormat = verts.Length > 65535 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
                    gm.vertices = verts;
                    gm.triangles = keep.ToArray();
                    gm.RecalculateBounds();
                    AssetDatabase.CreateAsset(gm, $"{gdir}/{go.name}_{meshNo++:D2}.asset");
                    var child = new GameObject("바닥 판정 (걷는 곳 윗면)");
                    child.transform.SetParent(mf.transform, false);
                    child.layer = groundLayer;
                    child.AddComponent<MeshCollider>().sharedMesh = gm;
                    GameObjectUtility.SetStaticEditorFlags(child, StaticEditorFlags.BatchingStatic);
                    any = true;
                }
                if (any) { added++; made.Add(go.name); }
            }
            if (made.Count > 0)
                Debug.Log($"[GhostX] map_{map.MapId}: 걷는 곳 윗면 바닥 판정 {made.Count}개 추가 (벽·천장까지 한 메시인 조각) — {string.Join(", ", made)}");
            return added;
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
        /// 바닥 판 스프라이트용: URP Unlit 불투명(깊이 씀)·양면. 원작 z-buffer 처럼 그 아래 판(예: 10010004 보스 방 바닥 밑 배경판 y −0.77)을 가림.
        /// 그림이 완전히 불투명하고 원작 알파 1 일 때만 (PrepareGroundSprites)
        /// </summary>
        static Material OpaqueSpriteMaterial(Shader unlit, string name, Texture tex)
        {
            var path = $"{MatDir}/sprite__{name}_ground.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(unlit) { name = "sprite__" + name + "_ground" };
                AssetDatabase.CreateAsset(m, path);
            }
            m.shader = unlit;
            m.SetTexture("_BaseMap", tex);
            m.SetColor("_BaseColor", Color.white);
            m.SetFloat("_Surface", 0f);   // Opaque
            m.SetFloat("_AlphaClip", 0f);
            m.SetFloat("_Cull", 0f);
            m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
            m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.Zero);
            if (m.HasProperty("_SrcBlendAlpha")) m.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
            if (m.HasProperty("_DstBlendAlpha")) m.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.Zero);
            m.SetFloat("_ZWrite", 1f);
            m.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.DisableKeyword("_ALPHATEST_ON");
            m.SetOverrideTag("RenderType", "Opaque");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Geometry;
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
