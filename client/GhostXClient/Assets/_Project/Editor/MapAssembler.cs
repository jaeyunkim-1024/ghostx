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
            /// <summary>실제로 읽은 원작 xml 파일 이름 (미션 맵은 map_&lt;id % 1000&gt;.xml — FindSource)</summary>
            public string SourceFile;
            public List<MapObject> Objects = new List<MapObject>();
            public List<MapWalkArea.Rect2> Rects = new List<MapWalkArea.Rect2>();   // 원작 좌표
            public List<MapWalkArea.Box> Keepouts = new List<MapWalkArea.Box>();    // 원작 좌표
            public List<string> CamInfo = new List<string>();
            public int BgColorArgb;
            public HashSet<int> Film = new HashSet<int>();
            /// <summary>원작 tpglist (개체 번호 0부터, 종류) — QA-26 판정 개체</summary>
            public List<(int Index, int Kind)> Tpg = new List<(int Index, int Kind)>();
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
            var map = new MapXml { MapId = mapId, SourceFile = Path.GetFileName(xmlPath) };

            var objs = Regex.Matches(Section(text, "objectlist"),
                @"<object><path>(.*?)</path><location>(.*?)</location><rotation>(.*?)</rotation><scale>(.*?)</scale><size>(.*?)</size>",
                RegexOptions.Singleline);
            for (int i = 0; i < objs.Count; i++)
            {
                var g = objs[i].Groups;
                var size = V3(g[5].Value);
                // 원작 크기 0 축(map_132 w_wall_05 · w_wall_09 scale z 0) → MapZFight.ZeroScale (zfight_lint.parse_map 과 같음, ZFIX 2026-11-29):
                // 0 이면 z-fighting 분리가 옮긴 삼각형을 개체 로컬로 못 바꿔(역행렬 없음) 앞뒷면이 그대로 겹침
                var sc = V3(g[4].Value);
                for (int c = 0; c < 3; c++) if (Mathf.Abs(sc[c]) < MapZFight.ZeroScale) sc[c] = MapZFight.ZeroScale;
                map.Objects.Add(new MapObject
                {
                    Index = i, Path = g[1].Value.Trim(), Location = V3(g[2].Value), RotationRaw = V3(g[3].Value),
                    Scale = sc, Size = new Vector2(size.x, size.y),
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
            // tpglist: <info>개체키 종류</info> (개체키 1부터 — 중국판 hmzy.exe 0x557040, QA-26)
            foreach (Match m in Regex.Matches(Section(text, "tpglist"), @"<info>\s*(\d+)\s+(\d+)\s*</info>"))
                map.Tpg.Add((int.Parse(m.Groups[1].Value, Inv) - 1, int.Parse(m.Groups[2].Value, Inv)));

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
            // 원작 keepout = 3D 상자: 겹친 걷는 사각형 바닥에 선 몸 높이(+0.1 ~ +1.6m, 추정)와 안 겹치는 상자(천장 판 · 문 위 · 바닥 밑 판)는 뺌
            // (tools/maps/export_map_walk.py 와 같은 규칙 — 190 극장복도 천장 판이 맵 전체를 덮음, C4 2026-11-29)
            walk.Keepouts = map.Keepouts.Select(ToGameBox).SelectMany(k => KeepoutClip(walk.Rects, k)).Distinct().ToList();
            // 원작 상자 그대로 (자르지 않음) — 내 캐릭터 높이 판정(원작 0x68adc0, export_map_walk "keepouts3d" 와 같음 — QA-T 2026-11-29)
            walk.Keepouts3D = map.Keepouts.Select(ToGameBox).ToList();
            walk.CamInfo = map.CamInfo.ToList();
            uint bg = unchecked((uint)map.BgColorArgb);
            walk.BackgroundColor = new Color(((bg >> 16) & 0xFF) / 255f, ((bg >> 8) & 0xFF) / 255f, (bg & 0xFF) / 255f, 1f);

            var upTex = LoadTextures(UpDir);
            var spriteTex = LoadTextures(SpriteDir);
            var toonCache = new Dictionary<Material, Material>();
            var placedList = new List<(MapObject o, GameObject go, bool floor)>();
            var hiddenObjs = new List<MapObject>();
            var objGo = new Dictionary<int, GameObject>();   // 개체 번호 → 만든 개체 (숨은 개체 포함, QA-26 TpgJudge)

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
                objGo[o.Index] = go;   // QA-26 판정 개체 상자 (TpgJudge)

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
                    objGo[o.Index] = go;
                }
            }
            // 이슈 #20 ①: map_103 계열 지하철 승강장 선로 구덩이 어두운 바닥판 (원작에 없는 그래픽 개선 — 콜라이더 없음, z-fighting 분리 · 검사 포함)
            var trackFloor = TrackPitFloor.Add(map, models, placedList.Where(p => p.o.Name.Equals(TrackPitFloor.TextureModel, StringComparison.OrdinalIgnoreCase) && p.o.Alpha >= 0.999f)
                                                                     .Select(p => p.go).FirstOrDefault());
            // QA-26: 원작 tpglist 판정 개체 → 이동 판정 자료 (z-fighting 분리 전 원작 자리 — export_map_walk.tpg_judge 와 같은 값)
            TpgJudge(map, walk, objGo);
            HideBlankSlopeJudges(map, objGo);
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
            var trackFloorMr = trackFloor != null ? trackFloor.GetComponent<MeshRenderer>() : null;
            if (trackFloorMr != null) trackFloorMr.enabled = false;   // 선로 바닥판은 콜라이더 없음 (이름표 시야 판정도 안 붙임 — 맵 바닥 y 0 아래라 가릴 것도 없음)
            var sight = GhostX.Client.Town.NplateSight.AddColliders(root, m =>
            {
                LookdevSceneBuilder.EnsureFolder(sdir);
                AssetDatabase.CreateAsset(m, $"{sdir}/{sightNo++:D3}.asset");
            });
            if (trackFloorMr != null) trackFloorMr.enabled = true;
            Debug.Log($"[GhostX] map_{map.MapId}: 이름표 시야 판정 — 메시 {sight.Made}개 · 양면 재질 뒷면 콜라이더 {sight.TwoSided}개 · 바닥 콜라이더 같이 씀 {sight.Reused}개");
            foreach (var go in hiddenList) go.SetActive(false);
            if (hiddenObjs.Count > 0)
                Debug.Log($"[GhostX] map_{map.MapId}: 원작 투명도 0 개체 {hiddenList.Count}/{hiddenObjs.Count}개를 꺼진 채로 조립 (Hidden — 퀘스트 연출이 켬, z-fighting 검사 포함)");
            return root;
        }

        /// <summary>
        /// 원작 tpglist 판정 개체 → MapWalkArea.Ladders · Stands · Slopes (QA-26 2026-11-29, tools/maps/export_map_walk.tpg_judge 와 같은 규칙 · 같은 값 — 서버 walk json 과 같음).
        /// 근거 중국판 hmzy.exe: tpglist 0x557040(종류 4 → 1) · 개체 월드 상자 0x5fe860(모델 정점 × 변환 최소 · 최대, 최소 y 는 cm 아래로 자름 0x5feb0a) ·
        /// 종류 1 = 윗면 ± 0.3 에 섬(0x544f40 — 숨은(투명도 0) 개체만: 보이는 개체는 위 바닥 콜라이더가 받침) · 종류 2 = 사다리(0x5450f0, 회전 y ÷ 8192) ·
        /// 종류 3 = 경사로(0x544e00 — 회전 y == 0x4000 이면 z 축 아니면 x 축, 회전 z 부호로 높은 쪽)
        /// </summary>
        static void TpgJudge(MapXml map, MapWalkArea walk, Dictionary<int, GameObject> objGo)
        {
            walk.Ladders = new List<MapWalkArea.LadderBox>();
            walk.Stands = new List<MapWalkArea.Box>();
            walk.Slopes = new List<MapWalkArea.SlopeBox>();
            foreach (var (index, kind0) in map.Tpg)
            {
                int kind = kind0 == 4 ? 1 : kind0;   // 0x5570a6
                if ((kind != 1 && kind != 2 && kind != 3) || index < 0 || index >= map.Objects.Count) continue;
                var o = map.Objects[index];
                if (kind == 1 && o.Alpha > 0.001f) continue;
                if (!objGo.TryGetValue(index, out var go) || go == null)
                {
                    Debug.LogError($"[GhostX] map_{map.MapId}: tpglist 판정 개체 {index + 1} {o.Name} 를 만들지 못해(원작 파일 없음) 판정 개체가 빠짐");
                    continue;
                }
                bool any = false;
                Vector3 mn = Vector3.positiveInfinity, mx = Vector3.negativeInfinity;
                foreach (var mf in go.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (mf.sharedMesh == null) continue;
                    var m = mf.transform.localToWorldMatrix;
                    foreach (var v in mf.sharedMesh.vertices)
                    {
                        var w = m.MultiplyPoint3x4(v);
                        mn = Vector3.Min(mn, w); mx = Vector3.Max(mx, w);
                        any = true;
                    }
                }
                if (!any) { Debug.LogError($"[GhostX] map_{map.MapId}: tpglist 판정 개체 {index + 1} {o.Name} 메시 없음 — 판정 개체가 빠짐"); continue; }
                mn.y = (float)System.Math.Truncate(mn.y * 100.0) / 100f;   // 0x5feb0a
                int ry = Mathf.RoundToInt(o.RotationRaw.y), rz = Mathf.RoundToInt(o.RotationRaw.z);
                if (kind == 2) walk.Ladders.Add(new MapWalkArea.LadderBox { Min = mn, Max = mx, Rot = ry / 8192 });   // C# 나눗셈 = 0 쪽 (0x545162~0x54516e)
                else if (kind == 1) walk.Stands.Add(new MapWalkArea.Box { Min = mn, Max = mx });
                else
                {
                    bool axisZ = ry == 0x4000;
                    float lo = mn.y, hi = mx.y;
                    // 원작 좌표 최소 끝 / 최대 끝 높이 (x 축: 회전 z < 0 이면 반대 · z 축: 회전 z > 0 이면 반대) → 게임 좌표는 부호 반대라 게임 최소 끝 = 원작 최대 끝
                    bool swap = axisZ ? rz > 0 : rz < 0;
                    float yOrigMin = swap ? hi : lo, yOrigMax = swap ? lo : hi;
                    walk.Slopes.Add(new MapWalkArea.SlopeBox { Min = mn, Max = mx, AxisZ = axisZ, YAtMin = yOrigMax, YAtMax = yOrigMin });
                }
            }
            walk.TpgJudged = true;
            if (walk.Ladders.Count + walk.Stands.Count + walk.Slopes.Count > 0)
                Debug.Log($"[GhostX] map_{map.MapId}: 원작 판정 개체 — 사다리 {walk.Ladders.Count} · 숨은 판정 상자 {walk.Stands.Count} · 경사로 {walk.Slopes.Count} (tpglist, QA-26)");
        }

        /// <summary>
        /// 피드백 6 (2026-11-30 지하수로2 「흰색으로 렌더링되는 맵 오브젝트」): 원작 tpglist 종류 3 경사로 판정 개체 중 그림이 순백 자리표시
        /// (sch_slope_01 — 원작 png 16×32 전부 255)인 것은 그리지 않음. 원작은 이 판을 보이는 계단 · 벽 모델(132 w_wall_17 · 175 y_shipdari_01)에
        /// 겹쳐 두고 판정에만 씀 — 같은 모델을 다른 맵(1002 · 107 등)에선 투명도 0 으로 숨김. Unity 툰 셰이더에선 새하얗게 튀어나와 보여서 렌더러만 끔
        /// (그래픽 개선 — 원작 exe 0x552740 모델 그리기는 종류 3 을 따로 거르지 않음). 판정(TpgJudge 경사로) · 바닥 콜라이더 · z-fighting 검사는 그대로.
        /// </summary>
        static void HideBlankSlopeJudges(MapXml map, Dictionary<int, GameObject> objGo)
        {
            int hidden = 0, kept = 0;
            foreach (var (index, kind) in map.Tpg)
            {
                if (kind != 3 || !objGo.TryGetValue(index, out var go) || go == null || !go.activeSelf) continue;
                foreach (var mr in go.GetComponentsInChildren<MeshRenderer>(true))
                {
                    bool blank = mr.sharedMaterials.Length > 0;
                    foreach (var m in mr.sharedMaterials)
                        if (m == null || !IsBlankWhite(m.HasProperty("_BaseMap") ? m.GetTexture("_BaseMap") : null)) { blank = false; break; }
                    if (!blank) continue;
                    // 보이는 계단 · 벽 면이 경사로 윗면을 조금이라도 덮으면 끔 (경사로 윗면 5×5 점 중 하나라도 다른 보이는 개체 면과 25cm 안 — 132 계단 하나는 20% 라 40% 기준이면 흰 판이 남았음).
                    // 덮는 면이 없으면(216 석굴 통로 · 160216 · 170216 — 그 판이 유일한 경사면) 원작처럼 그대로 그림
                    float cover = SlopeCover(mr, go, objGo);
                    if (cover <= 0f)
                    {
                        kept++;
                        Debug.LogWarning($"[GhostX] map_{map.MapId}: 순백 경사로 판정 개체 {index + 1} {go.name} 를 덮는 보이는 면 {cover:P0} — 유일한 경사면이라 원작처럼 그림 (흰 판이 보임, 피드백 6)");
                        continue;
                    }
                    mr.enabled = false;
                    hidden++;
                }
            }
            if (hidden + kept > 0) Debug.Log($"[GhostX] map_{map.MapId}: 순백 자리표시 경사로 판정 개체 {hidden}개 안 그림 · {kept}개 그대로 (판정은 그대로 — 피드백 6)");
        }

        /// <summary>경사로 윗면 5×5 점 중 다른 보이는(켜진 · 불투명 모델) 개체 면이 윗면 높이 ± 0.25m 에 있는 비율</summary>
        static float SlopeCover(MeshRenderer slope, GameObject slopeGo, Dictionary<int, GameObject> objGo)
        {
            var mf = slope.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) return 0f;
            var own = WorldTris(mf);
            var b = slope.bounds;
            var others = new List<(Bounds b, Vector3[] t)>();
            foreach (var kv in objGo)
            {
                var go = kv.Value;
                if (go == null || go == slopeGo || !go.activeSelf) continue;
                foreach (var f in go.GetComponentsInChildren<MeshFilter>(true))
                {
                    var r = f.GetComponent<MeshRenderer>();
                    if (r == null || !r.enabled || f.sharedMesh == null) continue;
                    if (r.bounds.max.x < b.min.x || r.bounds.min.x > b.max.x || r.bounds.max.z < b.min.z || r.bounds.min.z > b.max.z) continue;
                    if (go.transform.parent != null && (go.transform.parent.name == "Sprites" || go.transform.parent.name == "Hidden")) continue;   // 판 그림 · 꺼질 개체(투명도 0)는 덮는 면으로 안 침
                    others.Add((r.bounds, WorldTris(f)));
                }
            }
            int tot = 0, cov = 0;
            for (int i = 1; i <= 5; i++)
                for (int j = 1; j <= 5; j++)
                {
                    float x = Mathf.Lerp(b.min.x, b.max.x, i / 6f), z = Mathf.Lerp(b.min.z, b.max.z, j / 6f);
                    if (!TopAt(own, x, z, out float top)) continue;
                    tot++;
                    foreach (var (ob, t) in others)
                    {
                        if (x < ob.min.x || x > ob.max.x || z < ob.min.z || z > ob.max.z) continue;
                        if (AnyHeightNear(t, x, z, top, 0.25f)) { cov++; break; }
                    }
                }
            return tot == 0 ? 0f : cov / (float)tot;
        }

        static Vector3[] WorldTris(MeshFilter f)
        {
            var m = f.sharedMesh; var v = m.vertices; var idx = m.triangles; var w = f.transform.localToWorldMatrix;
            var o = new Vector3[idx.Length];
            for (int i = 0; i < idx.Length; i++) o[i] = w.MultiplyPoint3x4(v[idx[i]]);
            return o;
        }

        /// <summary>수직선 (x, z) 이 지나는 삼각형 높이 — 가장 높은 것</summary>
        static bool TopAt(Vector3[] t, float x, float z, out float top)
        {
            top = float.NegativeInfinity;
            for (int i = 0; i + 2 < t.Length; i += 3)
                if (HeightOnTri(t[i], t[i + 1], t[i + 2], x, z, out float y) && y > top) top = y;
            return !float.IsNegativeInfinity(top);
        }

        static bool AnyHeightNear(Vector3[] t, float x, float z, float y0, float tol)
        {
            for (int i = 0; i + 2 < t.Length; i += 3)
                if (HeightOnTri(t[i], t[i + 1], t[i + 2], x, z, out float y) && Mathf.Abs(y - y0) < tol) return true;
            return false;
        }

        static bool HeightOnTri(Vector3 a, Vector3 b, Vector3 c, float x, float z, out float y)
        {
            y = 0f;
            float d = (b.z - c.z) * (a.x - c.x) + (c.x - b.x) * (a.z - c.z);
            if (Mathf.Abs(d) < 1e-9f) return false;
            float u = ((b.z - c.z) * (x - c.x) + (c.x - b.x) * (z - c.z)) / d;
            float v = ((c.z - a.z) * (x - c.x) + (a.x - c.x) * (z - c.z)) / d;
            float w = 1f - u - v;
            if (u < -1e-5f || v < -1e-5f || w < -1e-5f) return false;
            y = u * a.y + v * b.y + w * c.y;
            return true;
        }

        static readonly Dictionary<string, bool> s_blankWhite = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        /// <summary>그림 파일이 전부 흰색(RGB ≥ 250)인지 — 원작 자리표시 그림 (읽지 못하면 Error 후 false = 그대로 그림)</summary>
        static bool IsBlankWhite(Texture tex)
        {
            if (tex == null) return false;
            var path = AssetDatabase.GetAssetPath(tex);
            if (string.IsNullOrEmpty(path)) return false;
            if (s_blankWhite.TryGetValue(path, out var v)) return v;
            v = false;
            var full = LookdevSampleImporter.ToFull(path);
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (File.Exists(full) && t.LoadImage(File.ReadAllBytes(full)))
            {
                v = true;
                foreach (var p in t.GetPixels32()) if (p.r < 250 || p.g < 250 || p.b < 250) { v = false; break; }
            }
            else Debug.LogError($"[GhostX] 경사로 판정 개체 그림을 읽지 못함: {full}");
            Object.DestroyImmediate(t);
            s_blankWhite[path] = v;
            return v;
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

            // ① 11-28 규칙: IsFloor 에서 빠진 메시의 걷는 곳 윗면 (원작 바닥 높이에 닿는 면이 있는 메시만)
            var meshes = new List<WalkMesh>();
            var seeds = new List<WBox>();
            var colTris = new List<WTri>();   // 반투명 바닥 판 판정용: 이미 바닥 콜라이더인 윗면 (법선 y > 0.5)
            foreach (var (o, go, floor) in placed)
            {
                if (o.IsSprite) continue;
                foreach (var mf in go.GetComponentsInChildren<MeshFilter>(true))
                {
                    var mesh = mf.sharedMesh;
                    if (mesh == null) continue;
                    var m = mf.transform.localToWorldMatrix;
                    var verts = mesh.vertices;
                    var wm = new WalkMesh { Mf = mf, GoName = go.name, Verts = verts, Tris = mesh.triangles,
                                            Opaque = o.Alpha >= 0.999f && !map.Film.Contains(o.Index) };
                    wm.W = new Vector3[verts.Length];
                    for (int i = 0; i < verts.Length; i++) wm.W[i] = m.MultiplyPoint3x4(verts[i]);
                    int nt = wm.Tris.Length / 3;
                    wm.Acc = new bool[nt];
                    wm.Ny = new float[nt];
                    bool qualifies = false;
                    for (int t = 0; t < nt; t++)
                    {
                        Vector3 a = wm.W[wm.Tris[t * 3]], b = wm.W[wm.Tris[t * 3 + 1]], c = wm.W[wm.Tris[t * 3 + 2]];
                        var n = Vector3.Cross(b - a, c - a);
                        wm.Ny[t] = n.sqrMagnitude < 1e-12f ? -1f : n.normalized.y;
                        if (floor)
                        {
                            if (wm.Ny[t] > 0.5f) colTris.Add(new WTri(a, b, c));
                            if (wm.Ny[t] >= UpNormalY && TriRectFloors(walk, WBox.Of(a, b, c), out _)) seeds.Add(WBox.Of(a, b, c));
                            continue;
                        }
                        if (wm.Ny[t] < UpNormalY || !wm.Opaque) continue;   // 반투명 · film 메시는 밟는 면 아님 (13 f_chulmang, C4 11-29)
                        WalkTri(walk, a, b, c, out var kept, out var touches);
                        if (!kept) continue;
                        if (touches) qualifies = true;
                        wm.Acc[t] = true;
                    }
                    if (floor) continue;
                    if (!qualifies) Array.Clear(wm.Acc, 0, nt);
                    wm.Old = qualifies;
                    meshes.Add(wm);
                    for (int t = 0; t < nt; t++)
                        if (wm.Acc[t]) seeds.Add(wm.Box(t));
                }
            }
            foreach (var go in groundSprites)
            {
                var (a, b, c, d) = SpriteQuad(go);
                colTris.Add(new WTri(a, b, c)); colTris.Add(new WTri(a, c, d));
                seeds.Add(WBox.Of(a, b, c, d));
            }
            // ② 이어 받기 (2026-11-29 C4): 계단 · 경사로 · 바닥 위 판재
            int linked = LinkWalkTris(walk, meshes, seeds);
            // ②-2 지형 출발점 (눈 지형 245 · 233 — 원작 바닥보다 0.3~0.6m 위에만 면이 있음): floor_check.extend_walk ①-2 와 같은 규칙
            var accBefore = new List<WTri>(colTris);
            foreach (var wm in meshes)
                for (int t = 0; t < wm.Acc.Length; t++)
                    if (wm.Acc[t] && wm.Ny[t] > 0.5f) accBefore.Add(wm.Tri(t));
            var terrSeeds = TerrainSeeds(walk, meshes, accBefore);
            if (terrSeeds.Count > 0) linked += terrSeeds.Count + LinkWalkTris(walk, meshes, terrSeeds);
            foreach (var wm in meshes)
                for (int t = 0; t < wm.Acc.Length; t++)
                    if (wm.Acc[t] && wm.Ny[t] > 0.5f) colTris.Add(wm.Tri(t));
            // ③ 반투명 바닥 판 → 판정면(겹친 반투명 바닥 판 중 가장 낮은 판 높이)에 얇은 상자 → ④ 그 판에서 다시 이어 받기
            var sheets = AddSheetColliders(map, walk, placed, groundSprites, colTris, groundLayer, out var sheetSeeds);
            added += sheets.Count;
            if (sheetSeeds.Count > 0) linked += LinkWalkTris(walk, meshes, sheetSeeds);

            var gdir = $"{MapRoot}/Ground/map_{map.MapId}";
            if (AssetDatabase.IsValidFolder(gdir)) AssetDatabase.DeleteAsset(gdir);
            var made = new HashSet<string>();
            int meshNo = 0;
            foreach (var wm in meshes)
            {
                var keep = new List<int>();
                for (int t = 0; t < wm.Acc.Length; t++)
                    if (wm.Acc[t]) { keep.Add(wm.Tris[t * 3]); keep.Add(wm.Tris[t * 3 + 1]); keep.Add(wm.Tris[t * 3 + 2]); }
                if (keep.Count == 0) continue;
                LookdevSceneBuilder.EnsureFolder(gdir);
                var gm = new Mesh { name = $"{wm.GoName}_{wm.Mf.name}_바닥판정" };
                gm.indexFormat = wm.Verts.Length > 65535 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
                gm.vertices = wm.Verts;
                gm.triangles = keep.ToArray();
                gm.RecalculateBounds();
                AssetDatabase.CreateAsset(gm, $"{gdir}/{wm.GoName}_{meshNo++:D2}.asset");
                var child = new GameObject(wm.Old ? "바닥 판정 (걷는 곳 윗면)" : "바닥 판정 (이어 받기 — 계단 · 경사로 · 판재)");
                child.transform.SetParent(wm.Mf.transform, false);
                child.layer = groundLayer;
                child.AddComponent<MeshCollider>().sharedMesh = gm;
                GameObjectUtility.SetStaticEditorFlags(child, StaticEditorFlags.BatchingStatic);
                if (made.Add(wm.GoName)) added++;
            }
            if (made.Count > 0)
                Debug.Log($"[GhostX] map_{map.MapId}: 걷는 곳 윗면 바닥 판정 {made.Count}개 (벽·천장까지 한 메시인 조각 · 이어 받은 삼각형 {linked}개 — 계단 · 경사로 · 판재) — {string.Join(", ", made)}");
            if (sheets.Count > 0)
                Debug.Log($"[GhostX] map_{map.MapId}: 반투명 바닥 판 바닥 판정 {sheets.Count}개 (아래에 바닥이 없는 수평 판 — 그림자·무늬 제외) — {string.Join(", ", sheets)}");
            return added;
        }

        // ------------------------------------------------------------------ 2026-11-29 C4 바닥 판정 개선 (tools/maps/floor_check.py extend_walk 와 같은 규칙 · 같은 값)
        // 측정(map_batch --all-kr --steps floor, 1차 244맵): 콜라이더 없는 점 191,565 → 10,794 · 2mm 넘는 점 54,065 → 5,159, 게임 맵 12개 결과 그대로.
        //  (a) 반투명 바닥 판: 원작 알파 < 1(212 z_wall_03 0.698) 이거나 그림 가장자리가 투명해 '바닥 판'에서 빠진 수평 판(202 · 203 e_floor) — 아래에 이미 바닥이 없을 때만
        //  (b) 계단 · 경사로: 175 sch_slope_01(−0.258 ~ 1.891) · y_shipdari 단(0.265 간격) · 197 m_stairs · 216 경사로 0 → 9.38 — 11-28 의 위/아래 한도 밖
        //  (c) 바닥 위 판재(0.19m): 바닥에 닿는 면이 없어 빠짐 → (b) 이어 받기로
        /// <summary>이어 받기: 받아들인 바닥 삼각형과 xz 상자 간격이 이 안이면 이웃</summary>
        const float WalkLinkGap = 0.15f;
        /// <summary>이어 받기 한 번에 오르내리는 높이 (계단 단 0.265 · 판재 0.19 는 오르고, 진열대 0.8 · 벤치 0.45 는 못 오름)</summary>
        const float WalkLinkRise = 0.35f;
        /// <summary>이어 받기 아래 한도 = 겹친 최저 바닥 − 이것 (경사로 아래 끝이 바닥 밑으로 묻힘)</summary>
        const float WalkLinkDown = 0.6f;
        /// <summary>이어 받기 위 한도 = 이 거리 안 걷는 사각형 최고 바닥 + WalkStepMax (긴 계단 · 경사로의 위 단 사각형)</summary>
        const float WalkLinkNear = 30f;
        /// <summary>이어 받기 윗면 법선 y. 0.5 ~ UpNormalY(가파른 면)는 높이 폭 ≤ WalkLinkRise 인 턱만 (216 경사로 끝 18cm 턱)</summary>
        const float WalkLinkNormalY = 0.7f;   // = UpNormalY (C4 11-29 정정: 가파른 면은 보이는 바닥으로도 안 셈 — 216 경사로 끝 턱 · 181 ix_side)
        /// <summary>반투명 바닥 판 위 격자 점 한 변 최대 개수 (간격 ≥ 0.5m, 걷는 사각형 안 점만 — 큰 판 끝의 좁은 걷는 띠도 잡힘)</summary>
        const int SheetGrid = 64;
        /// <summary>그 점 중 이 비율 이상 아래(± WalkFloorBand)에 이미 바닥이 있으면 그림자·무늬 (콜라이더 안 넣음)</summary>
        const float SheetSupportMin = 0.5f;

        struct WBox
        {
            public float X0, X1, Z0, Z1, Lo, Hi;
            public static WBox Of(params Vector3[] p)
            {
                var b = new WBox { X0 = float.MaxValue, X1 = float.MinValue, Z0 = float.MaxValue, Z1 = float.MinValue, Lo = float.MaxValue, Hi = float.MinValue };
                foreach (var v in p)
                {
                    b.X0 = Mathf.Min(b.X0, v.x); b.X1 = Mathf.Max(b.X1, v.x);
                    b.Z0 = Mathf.Min(b.Z0, v.z); b.Z1 = Mathf.Max(b.Z1, v.z);
                    b.Lo = Mathf.Min(b.Lo, v.y); b.Hi = Mathf.Max(b.Hi, v.y);
                }
                return b;
            }
        }

        struct WTri
        {
            public Vector3 A, B, C;
            public WTri(Vector3 a, Vector3 b, Vector3 c) { A = a; B = b; C = c; }
            /// <summary>점 (x,z) 를 지나면 그 높이</summary>
            public bool HeightAt(float x, float z, out float y)
            {
                y = 0f;
                float d = (B.z - C.z) * (A.x - C.x) + (C.x - B.x) * (A.z - C.z);
                if (Mathf.Abs(d) < 1e-12f) return false;
                float l1 = ((B.z - C.z) * (x - C.x) + (C.x - B.x) * (z - C.z)) / d;
                float l2 = ((C.z - A.z) * (x - C.x) + (A.x - C.x) * (z - C.z)) / d;
                float l3 = 1f - l1 - l2;
                const float e = -1e-6f;
                if (l1 < e || l2 < e || l3 < e) return false;
                y = l1 * A.y + l2 * B.y + l3 * C.y;
                return true;
            }
        }

        sealed class WalkMesh
        {
            public MeshFilter Mf;
            public string GoName;
            public Vector3[] Verts, W;
            public int[] Tris;
            public bool[] Acc;
            public float[] Ny;
            public bool Opaque, Old;
            public WTri Tri(int t) => new WTri(W[Tris[t * 3]], W[Tris[t * 3 + 1]], W[Tris[t * 3 + 2]]);
            public WBox Box(int t) => WBox.Of(W[Tris[t * 3]], W[Tris[t * 3 + 1]], W[Tris[t * 3 + 2]]);
        }

        /// <summary>floor_check.tri_rect_floors: 삼각형 xz 범위(+ WalkRectMargin)와 겹치는 걷는 사각형 최저 바닥 (keepout 상자 안에 다 들거나 겹침 없으면 false)</summary>
        static bool TriRectFloors(MapWalkArea walk, WBox t, out float flMin)
        {
            flMin = float.MaxValue;
            float x0 = t.X0 - WalkRectMargin, x1 = t.X1 + WalkRectMargin, z0 = t.Z0 - WalkRectMargin, z1 = t.Z1 + WalkRectMargin;
            foreach (var r in walk.Rects)
                if (!(r.X1 < x0 || r.X0 > x1 || r.Z1 < z0 || r.Z0 > z1)) flMin = Mathf.Min(flMin, r.Slope);
            if (flMin == float.MaxValue) return false;
            foreach (var k in walk.Keepouts)
                if (k.Min.x <= x0 && x1 <= k.Max.x && k.Min.z <= z0 && z1 <= k.Max.z) return false;
            return true;
        }

        /// <summary>이어 받기 · 지형 출발점 위 한도의 최소 = 겹친 사각형 바닥 + 이것 (927 통로 안 계단 혹 0 → 2.5m)</summary>
        const float WalkLinkHump = 3f;

        /// <summary>삼각형 xz(+ WalkRectMargin)와 겹친 걷는 사각형 최고 바닥</summary>
        static float RectMaxFloor(MapWalkArea walk, WBox b)
        {
            float flMax = float.MinValue;
            foreach (var r in walk.Rects)
                if (!(r.X1 < b.X0 - WalkRectMargin || r.X0 > b.X1 + WalkRectMargin || r.Z1 < b.Z0 - WalkRectMargin || r.Z0 > b.Z1 + WalkRectMargin)) flMax = Mathf.Max(flMax, r.Slope);
            return flMax;
        }

        static float NearMaxFloor(MapWalkArea walk, WBox t)
        {
            float best = float.MinValue;
            foreach (var r in walk.Rects)
                if (!(r.X1 < t.X0 - WalkLinkNear || r.X0 > t.X1 + WalkLinkNear || r.Z1 < t.Z0 - WalkLinkNear || r.Z0 > t.Z1 + WalkLinkNear))
                    best = Mathf.Max(best, r.Slope);
            return best;
        }

        static bool InWalk(MapWalkArea walk, float x, float z)
        {
            bool inRect = false;
            foreach (var r in walk.Rects) if (r.Contains(x, z)) { inRect = true; break; }
            if (!inRect) return false;
            foreach (var k in walk.Keepouts) if (k.ContainsXZ(x, z)) return false;
            return true;
        }

        const float KeepoutBodyLo = 0.1f, KeepoutBodyHi = 1.6f;

        /// <summary>
        /// export_map_walk.py 와 같은 판정: 사각형과 (0.1m 넘게) 안 겹치면 그대로 둠, 겹치면 사각형 바닥의 몸 높이 구간과 높이가 겹치는 사각형마다
        /// 그 사각형 안쪽으로 자른 상자만 남김 (2D 판정 — 상자 통째면 높은 단 밑 덩어리가 그 단 위까지 막음, 198)
        /// </summary>
        static IEnumerable<MapWalkArea.Box> KeepoutClip(List<MapWalkArea.Rect2> rects, MapWalkArea.Box k)
        {
            bool over = false;
            foreach (var r in rects)
            {
                const float e = 0.1f;   // 사각형 끝에 몇 cm 걸친 상자는 겹침으로 안 셈 (export_map_walk KEEPOUT_OVERLAP)
                if (r.X1 < k.Min.x + e || r.X0 > k.Max.x - e || r.Z1 < k.Min.z + e || r.Z0 > k.Max.z - e) continue;
                over = true;
                if (k.Max.y > r.Slope + KeepoutBodyLo && k.Min.y < r.Slope + KeepoutBodyHi)
                    yield return new MapWalkArea.Box
                    {
                        Min = new Vector3(Mathf.Max(k.Min.x, r.X0), k.Min.y, Mathf.Max(k.Min.z, r.Z0)),
                        Max = new Vector3(Mathf.Min(k.Max.x, r.X1), k.Max.y, Mathf.Min(k.Max.z, r.Z1)),
                    };
            }
            if (!over) yield return k;
        }

        static long Cell(int gx, int gz) => ((long)gx << 32) ^ (uint)gz;

        /// <summary>
        /// 이어 받기 (floor_check._link): 불투명 메시(IsFloor 아님)의 아직 안 받은 윗면 삼각형 중, 받아들인 바닥(seeds)과 xz 상자 간격 ≤ WalkLinkGap 이고
        /// 오르내림 ≤ WalkLinkRise 인 것을 차례로 받아들임 (너비 우선). 아래 한도 = 겹친 최저 바닥 − WalkLinkDown, 위 한도 = WalkLinkNear 안 최고 바닥 + WalkStepMax.
        /// 반투명 · film 메시(빛줄기 147 m_gsli)는 밟는 면이 아니라 뺌
        /// </summary>
        static int LinkWalkTris(MapWalkArea walk, List<WalkMesh> meshes, List<WBox> seeds)
        {
            var cand = new List<(WalkMesh m, int t, WBox b)>();
            foreach (var wm in meshes)
            {
                if (!wm.Opaque) continue;
                for (int t = 0; t < wm.Acc.Length; t++)
                {
                    if (wm.Acc[t] || wm.Ny[t] < WalkLinkNormalY) continue;
                    var b = wm.Box(t);
                    if (!TriRectFloors(walk, b, out var flMin)) continue;
                    if (wm.Ny[t] < UpNormalY && b.Hi - b.Lo > WalkLinkRise) continue;
                    if (b.Lo < flMin - WalkLinkDown || b.Hi > Mathf.Max(NearMaxFloor(walk, b) + WalkStepMax, RectMaxFloor(walk, b) + WalkLinkHump)) continue;
                    cand.Add((wm, t, b));
                }
            }
            if (cand.Count == 0 || seeds.Count == 0) return 0;
            const float cell = 2f;
            var grid = new Dictionary<long, List<int>>();
            for (int k = 0; k < cand.Count; k++)
            {
                var b = cand[k].b;
                for (int gx = Mathf.FloorToInt((b.X0 - WalkLinkGap) / cell); gx <= Mathf.FloorToInt((b.X1 + WalkLinkGap) / cell); gx++)
                    for (int gz = Mathf.FloorToInt((b.Z0 - WalkLinkGap) / cell); gz <= Mathf.FloorToInt((b.Z1 + WalkLinkGap) / cell); gz++)
                    {
                        if (!grid.TryGetValue(Cell(gx, gz), out var l)) grid[Cell(gx, gz)] = l = new List<int>();
                        l.Add(k);
                    }
            }
            var done = new bool[cand.Count];
            var queue = new Stack<WBox>(seeds);
            var seen = new HashSet<int>();
            int added = 0;
            while (queue.Count > 0)
            {
                var a = queue.Pop();
                seen.Clear();
                for (int gx = Mathf.FloorToInt((a.X0 - WalkLinkGap) / cell); gx <= Mathf.FloorToInt((a.X1 + WalkLinkGap) / cell); gx++)
                    for (int gz = Mathf.FloorToInt((a.Z0 - WalkLinkGap) / cell); gz <= Mathf.FloorToInt((a.Z1 + WalkLinkGap) / cell); gz++)
                    {
                        if (!grid.TryGetValue(Cell(gx, gz), out var l)) continue;
                        foreach (var k in l)
                        {
                            if (done[k] || !seen.Add(k)) continue;
                            var b = cand[k].b;
                            if (b.X0 > a.X1 + WalkLinkGap || b.X1 < a.X0 - WalkLinkGap || b.Z0 > a.Z1 + WalkLinkGap || b.Z1 < a.Z0 - WalkLinkGap) continue;
                            if (b.Lo > a.Hi + WalkLinkRise || b.Hi < a.Lo - WalkLinkRise) continue;
                            done[k] = true;
                            cand[k].m.Acc[cand[k].t] = true;
                            added++;
                            queue.Push(b);
                        }
                    }
            }
            return added;
        }

        /// <summary>지형 출발점: 밑에 바닥이 있어도 받는 넓은 윗면 삼각형 (㎡) — 벤치 · 상자 윗면보다 큼</summary>
        const float TerrainArea = 4f;
        /// <summary>GroundHeight.StepUp — 지형 출발점의 위 · 아래 한도 (바닥 ± 이것)</summary>
        const float TerrainBand = 1.2f;

        /// <summary>
        /// 지형 출발점 (floor_check.extend_walk ①-2): 불투명 메시의 아직 안 받은 윗면 중 겹친 걷는 사각형 바닥 ± TerrainBand 안이고,
        /// 삼각형 가운데 아래(최저 바닥 − TerrainBand ~ 아래 끝 − 5cm)에 받아들인 바닥이 없거나 넓은 면(TerrainArea 이상)인 것 → 받아들이고 출발점으로
        /// </summary>
        static List<WBox> TerrainSeeds(MapWalkArea walk, List<WalkMesh> meshes, List<WTri> colTris)
        {
            const float cell = 2f;
            var grid = new Dictionary<long, List<int>>();
            for (int k = 0; k < colTris.Count; k++)
            {
                var b = WBox.Of(colTris[k].A, colTris[k].B, colTris[k].C);
                for (int gx = Mathf.FloorToInt(b.X0 / cell); gx <= Mathf.FloorToInt(b.X1 / cell); gx++)
                    for (int gz = Mathf.FloorToInt(b.Z0 / cell); gz <= Mathf.FloorToInt(b.Z1 / cell); gz++)
                    {
                        if (!grid.TryGetValue(Cell(gx, gz), out var l)) grid[Cell(gx, gz)] = l = new List<int>();
                        l.Add(k);
                    }
            }
            var seeds = new List<WBox>();
            var pick = new List<(WalkMesh m, int t, WBox b)>();
            foreach (var wm in meshes)
            {
                if (!wm.Opaque) continue;
                for (int t = 0; t < wm.Acc.Length; t++)
                {
                    if (wm.Acc[t] || wm.Ny[t] < UpNormalY) continue;
                    var b = wm.Box(t);
                    if (!TriRectFloors(walk, b, out var flMin)) continue;
                    float flMax = RectMaxFloor(walk, b);
                    if (b.Lo < flMin - TerrainBand || b.Lo > flMax + TerrainBand || b.Hi > Mathf.Max(flMax + WalkLinkHump, NearMaxFloor(walk, b) + WalkStepMax)) continue;
                    var tri = wm.Tri(t);
                    float area = 0.5f * Vector3.Cross(tri.B - tri.A, tri.C - tri.A).magnitude;
                    if (area < TerrainArea)
                    {
                        var c = (tri.A + tri.B + tri.C) / 3f;
                        bool below = false;
                        if (grid.TryGetValue(Cell(Mathf.FloorToInt(c.x / cell), Mathf.FloorToInt(c.z / cell)), out var l))
                            foreach (var k in l)
                                if (colTris[k].HeightAt(c.x, c.z, out var hy) && hy >= flMin - TerrainBand && hy <= b.Lo - 0.05f) { below = true; break; }
                        if (below) continue;
                    }
                    pick.Add((wm, t, b));
                }
            }
            foreach (var (m, t, b) in pick) { m.Acc[t] = true; seeds.Add(b); }
            return seeds;
        }

        /// <summary>판 스프라이트 네 귀퉁이 (월드) — 판 로컬 x −0.5~0.5, y 0~1, z 0</summary>
        static (Vector3, Vector3, Vector3, Vector3) SpriteQuad(GameObject go)
        {
            var t = go.transform;
            return (t.TransformPoint(new Vector3(0.5f, 0f, 0f)), t.TransformPoint(new Vector3(0.5f, 1f, 0f)),
                    t.TransformPoint(new Vector3(-0.5f, 1f, 0f)), t.TransformPoint(new Vector3(-0.5f, 0f, 0f)));
        }

        /// <summary>
        /// 반투명 바닥 판 (floor_check.extend_walk ②): 수평 · film 아님 · 바닥 판(groundSprites) 아님 · 원작 바닥 높이 ± WalkFloorBand 인 판 중
        /// 걷는 곳 점의 SheetSupportMin 이상 아래(± 띠)에 이미 바닥 콜라이더가 있으면 그림자·무늬로 보고 뺌. 남은 판은 겹친 반투명 바닥 판 중
        /// 가장 낮은 판 높이를 윗면으로 하는 얇은 상자(자식, MapGround) — 반투명 바닥 위 그림자 판(+3~13mm)에서도 발이 뜨지 않음. 재질은 그대로(원작 반투명)
        /// </summary>
        static List<string> AddSheetColliders(MapXml map, MapWalkArea walk, List<(MapObject o, GameObject go, bool floor)> placed,
                                              List<GameObject> groundSprites, List<WTri> colTris, int groundLayer, out List<WBox> sheetSeeds)
        {
            sheetSeeds = new List<WBox>();
            var names = new List<string>();
            var cands = new List<(float y, int idx, GameObject go, WBox box)>();
            var flat = new HashSet<GameObject>();
            foreach (var (o, go, _) in placed)
            {
                if (!o.IsSprite || groundSprites.Contains(go) || map.Film.Contains(o.Index)) continue;
                // 수평 판 + 기울어진 판(경사로 판 — 법선 y ≥ UpNormalY, 원작 바닥 높이에 걸침: 216 z_floor_06)
                float ny = Mathf.Abs((go.transform.rotation * Vector3.forward).normalized.y);
                bool isFlat = ny >= 0.999f;
                if (!isFlat && ny < UpNormalY) continue;
                var (a, b, c, d) = SpriteQuad(go);
                var box = WBox.Of(a, b, c, d);
                float lo = isFlat ? go.transform.position.y : box.Lo, hi = isFlat ? go.transform.position.y : box.Hi;
                bool near = false;
                foreach (var r in walk.Rects)
                    if (!(r.X1 < box.X0 || r.X0 > box.X1 || r.Z1 < box.Z0 || r.Z0 > box.Z1) && r.Slope >= lo - WalkFloorBand && r.Slope <= hi + WalkFloorBand) { near = true; break; }
                if (!near) continue;
                cands.Add((lo, o.Index, go, box));
                if (isFlat) flat.Add(go);
            }
            if (cands.Count == 0) return names;
            // 바닥 콜라이더 윗면 격자 (점 조회)
            const float cell = 2f;
            var grid = new Dictionary<long, List<int>>();
            for (int k = 0; k < colTris.Count; k++)
            {
                var b = WBox.Of(colTris[k].A, colTris[k].B, colTris[k].C);
                for (int gx = Mathf.FloorToInt(b.X0 / cell); gx <= Mathf.FloorToInt(b.X1 / cell); gx++)
                    for (int gz = Mathf.FloorToInt(b.Z0 / cell); gz <= Mathf.FloorToInt(b.Z1 / cell); gz++)
                    {
                        if (!grid.TryGetValue(Cell(gx, gz), out var l)) grid[Cell(gx, gz)] = l = new List<int>();
                        l.Add(k);
                    }
            }
            var made = new List<(float y, GameObject go, WBox box)>();
            foreach (var s in cands.OrderBy(c => c.y).ThenBy(c => c.idx))
            {
                var bx = s.box;
                var (qa, qb, qc, qd) = SpriteQuad(s.go);
                var own1 = new WTri(qa, qb, qc); var own2 = new WTri(qa, qc, qd);
                int nx = Mathf.Clamp(Mathf.CeilToInt((bx.X1 - bx.X0) / 0.5f), 1, SheetGrid);
                int nz = Mathf.Clamp(Mathf.CeilToInt((bx.Z1 - bx.Z0) / 0.5f), 1, SheetGrid);
                int pts = 0, sup = 0;
                for (int i = 0; i < nx; i++)
                    for (int j = 0; j < nz; j++)
                    {
                        float x = bx.X0 + (bx.X1 - bx.X0) * (i + 0.5f) / nx, z = bx.Z0 + (bx.Z1 - bx.Z0) * (j + 0.5f) / nz;
                        if (!InWalk(walk, x, z)) continue;
                        pts++;
                        if (!grid.TryGetValue(Cell(Mathf.FloorToInt(x / cell), Mathf.FloorToInt(z / cell)), out var l)) continue;
                        // 그 점의 판 높이 (기울어진 판은 점마다 다름)
                        float sy = own1.HeightAt(x, z, out var oy) || own2.HeightAt(x, z, out oy) ? oy : s.go.transform.position.y;
                        foreach (var k in l)
                            if (colTris[k].HeightAt(x, z, out var hy) && Mathf.Abs(hy - sy) <= WalkFloorBand) { sup++; break; }
                    }
                if (pts == 0 || sup >= SheetSupportMin * pts) continue;
                made.Add((s.go.transform.position.y, s.go, s.box));
            }
            foreach (var (y, go, b) in made)
            {
                float yc = y;   // 기울어진 판은 판 자신 (판정면 맞추기는 수평 판끼리만)
                if (flat.Contains(go))
                    foreach (var (y2, g2, b2) in made)
                        if (flat.Contains(g2) && Mathf.Abs(y2 - y) <= WalkFloorBand && !(b2.X1 < b.X0 || b2.X0 > b.X1 || b2.Z1 < b.Z0 || b2.Z0 > b.Z1)) yc = Mathf.Min(yc, y2);
                var child = new GameObject("바닥 판정 (반투명 바닥 판)");
                child.transform.SetParent(go.transform, false);
                child.layer = groundLayer;
                var bc = child.AddComponent<BoxCollider>();
                // 판 로컬: x −0.5~0.5, y 0~1, z 0 (앞 = 로컬 +z). 상자 윗면 = 월드 yc, 두께 thick (AddWalkGroundColliders 바닥 판 상자와 같은 식)
                float up = Mathf.Sign((go.transform.rotation * Vector3.forward).y);
                float sz = Mathf.Max(go.transform.lossyScale.z, 1e-4f);
                const float thick = 0.05f;
                bc.center = new Vector3(0f, 0.5f, up * (yc - thick * 0.5f - y) / sz);
                bc.size = new Vector3(1f, 1f, thick / sz);
                GameObjectUtility.SetStaticEditorFlags(child, StaticEditorFlags.BatchingStatic);
                sheetSeeds.Add(flat.Contains(go) ? new WBox { X0 = b.X0, X1 = b.X1, Z0 = b.Z0, Z1 = b.Z1, Lo = yc, Hi = yc } : b);
                names.Add($"{go.name}(y {y:0.000}{(yc < y - 1e-4f ? $" → 판정 {yc:0.000}" : "")})");
            }
            return names;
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
