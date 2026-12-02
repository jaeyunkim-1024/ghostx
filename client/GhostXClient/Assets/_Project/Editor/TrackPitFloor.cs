using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace GhostX.EditorTools
{
    /// <summary>
    /// 이슈 #20 ① (사용자 결정 12-02 「선로 바닥판 넣기」): 지하철 승강장 map_103.xml 을 쓰는 맵(필드 103 · 미션 50103 · 51103 · 60103 · 80103)의
    /// 선로 구덩이(두 승강장 사이 z −22.69 ~ −4.01, 맵 x 전체)에 어두운 바닥판 한 장.
    /// - 원작 map_103.xml 179개체에 구덩이 바닥 개체가 없음(변환 누락 아님 — 전수 대조) → 원작은 맵 bgcolor(#13140C)가 보였음. 그래픽 개선(원작 데이터엔 없음).
    /// - 그림 = 원작 승강장 바닥 s_ffloor_03 의 맵 재질(GX_Toon · 업스케일 텍스처) 사본을 어둡게(Darken), 윤곽선 끔. 한 번 반복 = 승강장 판 한 장 크기
    ///   (모델 큰 면 1.956 × 1.83 × 원작 크기 7 · 5 = 13.69 × 9.15m).
    /// - 높이 = 기둥 s_gidoong_02 밑면(y −1.029) 바로 위 −1.0 → 기둥이 바닥에 2.9cm 박혀 섬. 승강장 판 밑면(−0.422) · 열차 밑면(−0.632 · −0.392)과
    ///   평행 면 거리 ≥ 0.36m, 같은 높이의 수평 면 없음 → z-fighting 0 (tools/maps/zfight_lint.py 같은 판 — TRACK_FLOOR 블록과 같은 값).
    /// - 걷는 칸(rangelist z −4.5 ~ 5) 밖 · 콜라이더 없음(바닥 · 이름표 시야 모두) · 그림자 드리우기 끔 → 이동 · 판정 영향 없음.
    /// 값을 바꾸면 zfight_lint.py TRACK_FLOOR 도 같이 바꿀 것.
    /// </summary>
    public static class TrackPitFloor
    {
        /// <summary>바닥판을 까는 게임 맵 (모두 원작 map_103.xml — 미션 맵은 id % 1000 규칙)</summary>
        public static readonly HashSet<int> MapIds = new HashSet<int> { 103, 50103, 51103, 60103, 80103 };
        public const string SourceXml = "map_103.xml";
        /// <summary>그림을 빌려 오는 원작 바닥 모델</summary>
        public const string TextureModel = "s_ffloor_03";
        /// <summary>게임 좌표 범위 (x0, x1, z0, z1) · 높이 — 승강장 판 밑으로 0.3 ~ 0.5m 더 깔아 가장자리 틈이 안 보이게</summary>
        public const float X0 = -155f, X1 = 25f, Z0 = -23.2f, Z1 = -3.5f, Y = -1.0f;
        /// <summary>텍스처 한 번 반복 크기 (m) = 승강장 판 한 장</summary>
        public const float TileX = 13.69f, TileZ = 9.15f;
        /// <summary>원래 바닥 색에 곱하는 밝기 (추천 0.35 — 승강장보다 확실히 어둡고 맵 바탕 #13140C 보다는 밝아 바닥으로 읽힘)</summary>
        public const float Darken = 0.35f;
        /// <summary>개체 이름 (MapZFight 개체 번호 = 앞 숫자, 원작 개체 번호와 안 겹침)</summary>
        public const string ObjName = "9001_선로바닥";

        const string MeshDir = MapAssembler.MapRootPath + "/TrackFloor";
        const string MatPath = MapAssembler.MapRootPath + "/Materials/map_track_floor_dark.mat";

        /// <summary>이 맵이면 바닥판을 만들어 models 아래에 둠 (아니면 null). floorSample = 맵에 놓인 s_ffloor_03 개체 (재질을 빌림)</summary>
        public static GameObject Add(MapAssembler.MapXml map, Transform models, GameObject floorSample)
        {
            if (!MapIds.Contains(map.MapId)) return null;
            if (!string.Equals(map.SourceFile, SourceXml, System.StringComparison.OrdinalIgnoreCase))
            {
                Debug.LogError($"[GhostX] map_{map.MapId}: 선로 바닥판은 {SourceXml} 기준인데 읽은 xml 이 {map.SourceFile} — 바닥판을 놓지 않음 (TrackPitFloor 좌표 확인 필요)");
                return null;
            }
            var src = floorSample != null ? floorSample.GetComponentInChildren<Renderer>(true) : null;
            if (src == null || src.sharedMaterial == null)
            {
                Debug.LogError($"[GhostX] map_{map.MapId}: 선로 바닥판 그림을 빌릴 원작 바닥 {TextureModel} 개체(재질)가 맵에 없음 — 바닥판을 놓지 않음");
                return null;
            }

            var mat = AssetDatabase.LoadAssetAtPath<Material>(MatPath);
            if (mat == null)
            {
                mat = new Material(src.sharedMaterial) { name = "map_track_floor_dark" };
                AssetDatabase.CreateAsset(mat, MatPath);
            }
            else
            {
                mat.shader = src.sharedMaterial.shader;
                mat.CopyPropertiesFromMaterial(src.sharedMaterial);
            }
            if (mat.HasProperty("_BaseColor"))
            {
                var c = src.sharedMaterial.GetColor("_BaseColor");
                mat.SetColor("_BaseColor", new Color(c.r * Darken, c.g * Darken, c.b * Darken, c.a));
            }
            else Debug.LogError($"[GhostX] map_{map.MapId}: 선로 바닥판 재질({mat.shader.name})에 _BaseColor 가 없어 어둡게 못 함");
            if (mat.HasProperty("_OutlineOn")) mat.SetFloat("_OutlineOn", 0f);   // 평평한 판 — 윤곽선 셸 필요 없음
            EditorUtility.SetDirty(mat);

            var mesh = BuildMesh(map.MapId);
            if (!AssetDatabase.IsValidFolder(MeshDir)) LookdevSceneBuilder.EnsureFolder(MeshDir);
            var meshPath = $"{MeshDir}/map_{map.MapId}.asset";
            if (File.Exists(LookdevSampleImporter.ToFull(meshPath))) AssetDatabase.DeleteAsset(meshPath);
            AssetDatabase.CreateAsset(mesh, meshPath);

            var go = new GameObject(ObjName);
            go.transform.SetParent(models, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = true;
            GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccludeeStatic);
            Debug.Log($"[GhostX] map_{map.MapId}: 선로 바닥판 — x {X0}~{X1} · z {Z0}~{Z1} · y {Y} · {TextureModel} 그림 × {Darken} (콜라이더 없음, 이슈 #20)");
            return go;
        }

        static Mesh BuildMesh(int mapId)
        {
            // 위(+y)를 보는 사각형 두 삼각형 (Unity 앞면 = cross(b − a, c − a) 쪽)
            var v = new[] { new Vector3(X0, Y, Z0), new Vector3(X0, Y, Z1), new Vector3(X1, Y, Z1), new Vector3(X1, Y, Z0) };
            var uv = new Vector2[4];
            for (int i = 0; i < 4; i++) uv[i] = new Vector2(v[i].x / TileX, v[i].z / TileZ);
            var m = new Mesh { name = $"track_floor_{mapId}" };
            m.vertices = v;
            m.uv = uv;
            m.normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up };
            m.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            m.RecalculateBounds();
            m.RecalculateTangents();
            return m;
        }
    }
}
