using System.Collections.Generic;
using System.Globalization;
using System.IO;
using GhostX.Client.View;
using UnityEngine;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 맵 출구 표지 (원작): 출구마다 초록 아래 화살표 + 목적지 이름 (노란 글자).
    /// 근거·추정은 01.Rebuild/03.원작_동작_분석/04-포털_맵_표지.md.
    /// - 위치·이름 = 원작 interface/list_minimap_cfg.xml route (→ data/map_routes.csv, 게임 좌표). route event = 출구 코드 % 1000
    /// - 화살표 = 원작 이펙트 map_mark (map_mark_2.ppi): 메시 mark2 (화살표, 크기 배율 2·1·2), 가산 혼합,
    ///   route 위치 +2.0m 에서 2 m/s 로 0.7초 떨어지는 것을 0.7초마다 반복, 알파 204/255.
    ///   원작 텍스처 hit_exp01.png (초록 반짝이 4×4 애니) 는 아직 안 씀 — 단색 초록 (차이)
    /// - 원작 맵(MapWalkArea 에 원작 rangelist 가 있는 맵)에만 띄움. 장면이 바뀌어도 살아 있는 전역 개체가 MapWalkArea.Current 를 지켜봄
    /// </summary>
    public sealed class PortalMarkers : MonoBehaviour
    {
        /// <summary>원작 map_mark_2.ppi: position y 2.0, velocity_dir y −2.0, particle_lifetime 0.7, emit_interval 0.7</summary>
        const float DropStart = 2.0f, DropSpeed = 2.0f, DropLife = 0.7f;
        /// <summary>원작 alpha_graph 204 (0~255)</summary>
        const float Alpha = 204f / 255f;
        /// <summary>이름 글자: 노란 글자 (영상 krgsaUzze2w 0:30, 0:56). 문 앞 3D 글자라 가까이 가면 커지고 멀면 작아짐 (확인: 영상)</summary>
        static readonly Color NameColor = new Color(1f, 0.92f, 0.2f);
        /// <summary>글자 높이(m) — 영상 0:56 보석상점 문(약 2.4m) 대비 글자 높이 비율로 잰 값 (추정)</summary>
        const float NameWorldHeight = 0.6f;
        /// <summary>이름은 화살표 아래 (영상). route y 기준 높이 — 추정</summary>
        const float NameHeight = -0.1f;
        /// <summary>이름 외곽선 (영상: 노란 글자에 어두운 테두리)</summary>
        static readonly Color NameOutline = new Color(0f, 0f, 0f, 0.85f);

        struct Route { public int Map, Event, ToMap, Flag; public string Name; public Vector3 Pos; }

        static List<Route> s_routes;
        static Mesh s_mesh;
        static Material s_mat;

        readonly List<Transform> _markers = new List<Transform>();
        readonly List<Transform> _arrows = new List<Transform>();
        MapWalkArea _shownFor;
        int _shownMapId = -1;
        int _shownGateVersion = -1;
        int _shownGateMask;

        /// <summary>이 맵 route 중 닫힌 문(RouteGateRules 표)의 열림 비트 (route 순서) — 바뀌면 표지 다시</summary>
        static int GateMask(int mapId)
        {
            int mask = 0, bit = 0;
            foreach (var r in Routes())
            {
                if (r.Map != mapId || !GhostX.Shared.Rules.RouteGateRules.IsClosedGate(r.Map, r.ToMap)) continue;   // 퀘스트 문 · 입장권 문(요천교)
                if (GateOpen != null && GateOpen(r.Map, r.ToMap)) mask |= 1 << (bit & 31);
                bit++;
            }
            return mask;
        }

        /// <summary>
        /// 원작 닫힌 문(route flag 0) 열림 판정 (출발 맵, 도착 맵) — TownController.InitExits 가 내 퀘스트 기록으로 넣음 (Shared RouteGateRules, 피드백 #27).
        /// 원작 중국판 hmzy.exe: flag 0 route 는 표지(map_mark · 이름)를 만들지 않고, 서버 패킷 0x585110 이 열면(상태 1) 0x6d1280 이 표지를 켬 → 04 문서 §7
        /// </summary>
        public static System.Func<int, int, bool> GateOpen;
        /// <summary>퀘스트 기록 판 번호 (바뀌면 표지 다시 — 퀘스트 수락 · 달성으로 문이 열리고 닫힘)</summary>
        public static System.Func<int> GateVersion;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var go = new GameObject("[GhostX] PortalMarkers");
            DontDestroyOnLoad(go);
            go.AddComponent<PortalMarkers>();
        }

        void Update()
        {
            var area = MapWalkArea.Current;
            if (area != _shownFor || (area != null && area.MapId != _shownMapId)) Rebuild(area);
            else if (area != null && GateVersion != null && GateVersion() != _shownGateVersion)
            {
                // 퀘스트 기록이 바뀜 → 이 맵 닫힌 문의 열림이 바뀐 때만 다시 (처치 수 갱신마다 표지를 새로 만들지 않게)
                int mask = GateMask(area.MapId);
                _shownGateVersion = GateVersion();
                if (mask != _shownGateMask) Rebuild(area);
            }

            // 화살표 떨어지기 (원작 파티클 하나가 0.7초 살고 0.7초마다 새로 나옴 → 같은 동작 반복)
            float t = Time.time % DropLife;
            float y = DropStart - DropSpeed * t;
            foreach (var a in _arrows) if (a != null) a.localPosition = new Vector3(0f, y, 0f);
        }

        void Clear()
        {
            for (int i = 0; i < _markers.Count; i++)
            {
                var m = _markers[i];
                if (m == null) continue;
                Destroy(m.gameObject);   // 이름 글자(WorldText)도 자식이라 같이 사라짐
            }
            _markers.Clear();
            _arrows.Clear();
        }

        void Rebuild(MapWalkArea area)
        {
            Clear();
            _shownFor = area;
            _shownMapId = area != null ? area.MapId : -1;
            _shownGateVersion = GateVersion != null ? GateVersion() : 0;
            _shownGateMask = area != null ? GateMask(area.MapId) : 0;
            if (area == null || area.Rects == null || area.Rects.Count == 0) return;   // 원작 판정 자료가 없는 맵(임시 던전 등)은 표지 없음

            var seen = new HashSet<int>();
            int closed = 0;
            foreach (var r in Routes())
            {
                if (r.Map != area.MapId || seen.Contains(r.Event)) continue;   // 같은 출구에 route 가 둘 (121 코어칩저장고) → 열린 것 하나만
                // 피드백 #27: 원작 닫힌 문(133 → 157 등 RouteGateRules 표)은 열렸을 때만 표지. 판정 함수가 아직 없으면(마을 화면 전) 닫힌 것으로.
                // 원작 0x6d1280 도 route 마다 켬/끔 → 같은 event 의 닫힌 route 는 건너뛰고 다음 route(121 → 119 닫힘 · 1001 열림)를 봄
                if (GhostX.Shared.Rules.RouteGateRules.IsClosedGate(r.Map, r.ToMap) && (GateOpen == null || !GateOpen(r.Map, r.ToMap))) { closed++; continue; }
                seen.Add(r.Event);
                var root = new GameObject($"Portal {r.Event} → {r.ToMap} {r.Name}").transform;
                root.SetParent(area.transform, true);
                // route y(1.2) 는 월드 높이가 아니라 바닥 기준 높이 — 쇼핑타운 바닥은 y −4.3 이라 그대로 쓰면 5.5m 위 화면 밖에 뜸
                root.position = new Vector3(r.Pos.x, GroundHeight.Sample(r.Pos.x, r.Pos.z, 0f) + r.Pos.y, r.Pos.z);
                root.rotation = Quaternion.identity;

                var arrow = new GameObject("map_mark (mark2)");
                arrow.transform.SetParent(root, false);
                // mark2 는 xz 평면에 누운 화살표 (끝 −z). x 축 −90° 로 세우면 끝이 아래(−y). 크기 배율 원작 scale_graph (2, 1, 2)
                arrow.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
                arrow.transform.localScale = new Vector3(2f, 1f, 2f);
                arrow.AddComponent<MeshFilter>().sharedMesh = ArrowMesh();
                var mr = arrow.AddComponent<MeshRenderer>();
                mr.sharedMaterial = ArrowMaterial();
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                GhostX.Client.View.WorldDrawOrder.Apply(mr, GhostX.Client.View.WorldDrawOrder.Marker);   // 맵 판 위 (원작 순서 맵 → 표지)

                // 이름: 월드 공간 3D 글자 — 깊이 판정으로 앞 캐릭터·물체에 가려짐 (원작 영상 krgsaUzze2w 0:31 확인).
                // 예전 화면 UI 층 글자는 캐릭터 앞을 뚫고 보였음 (사용자 지적 2026-11-26)
                if (!string.IsNullOrEmpty(r.Name))
                    WorldText.Create(root, new Vector3(0f, NameHeight, 0f), r.Name, NameColor, NameWorldHeight, bold: true, NameOutline);

                _markers.Add(root);
                _arrows.Add(arrow.transform);
            }
            if (_markers.Count > 0 || closed > 0) Debug.Log($"[GhostX] 맵 {area.MapId} 출구 표지 {_markers.Count}개 (list_minimap_cfg route){(closed > 0 ? $" · 닫힌 문 {closed}개 표지 숨김 (원작 flag 0, 열 퀘스트 진행 중 아님)" : "")}");
        }

        /// <summary>
        /// 출구 목적지 = 원작 표지 route tomap (event = 코드 % 1000, 서버 GxData.ParseWalk 와 같은 규칙 — MAPUI 2026-11-28).
        /// route 가 없으면 −1. tomap 0 = 시티맵
        /// </summary>
        public static int RouteTo(int mapId, int code)
        {
            foreach (var r in Routes()) if (r.Map == mapId && r.Event == code % 1000) return r.ToMap;
            return -1;
        }

        /// <summary>그 출구(event = 코드 % 1000)의 원작 route 목적지 전부 (121 event 1 → 1001 · 119). 없으면 빈 목록</summary>
        public static List<int> RoutesTo(int mapId, int code)
        {
            var list = new List<int>();
            foreach (var r in Routes()) if (r.Map == mapId && r.Event == code % 1000 && !list.Contains(r.ToMap)) list.Add(r.ToMap);
            return list;
        }

        /// <summary>
        /// 이 맵으로 오는 원작 route 가 있는 마을 · 필드 중 번호 작은 것 (없으면 −1) — 출구 없는 퀘스트 맵 돌아가는 출구 (QuestReturnExit, QA 52).
        /// 서버 GameWorld.QuestRouteReturnRoom 과 같은 고르기
        /// </summary>
        public static int RouteFrom(int toMap)
        {
            int best = -1;
            var d = ClientData.Data;
            foreach (var r in Routes())
            {
                if (r.ToMap != toMap || r.Map == toMap || (best > 0 && r.Map >= best)) continue;
                if (d == null || !d.Maps.TryGetValue(r.Map, out var m) || (m.Kind != GhostX.Shared.Data.MapKind.Town && m.Kind != GhostX.Shared.Data.MapKind.Field)) continue;
                best = r.Map;
            }
            return best;
        }

        /// <summary>그 맵의 원작 출구 표지 (이름 · 게임 좌표) — 미니맵 출구 칸 SPR_RANGE (MAPUI 2026-11-28, 23 문서 §3-1)</summary>
        public static List<(string Name, Vector3 Pos)> RoutesOf(int mapId)
        {
            var list = new List<(string, Vector3)>();
            var seen = new HashSet<int>();
            foreach (var r in Routes()) if (r.Map == mapId && seen.Add(r.Event)) list.Add((r.Name, r.Pos));
            return list;
        }

        static List<Route> Routes()
        {
            if (s_routes != null) return s_routes;
            s_routes = new List<Route>();
            var path = Path.Combine(Application.streamingAssetsPath, "data", "map_routes.csv");
            if (!File.Exists(path))
            {
                Debug.LogWarning($"[GhostX] {path} 없음 → 출구 표지 없음 (dotnet build server/src/GhostX.Shared 로 data/*.csv 복사)");
                return s_routes;
            }
            var inv = CultureInfo.InvariantCulture;
            bool header = true;
            foreach (var raw in File.ReadAllLines(path))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                if (header) { header = false; continue; }
                var c = line.Split(',');
                if (c.Length < 8) continue;
                if (!int.TryParse(c[0], out var map) || !int.TryParse(c[1], out var ev)) continue;
                int.TryParse(c[2], out var to);
                int.TryParse(c[3], out var flag);
                float.TryParse(c[5], NumberStyles.Float, inv, out var x);
                float.TryParse(c[6], NumberStyles.Float, inv, out var y);
                float.TryParse(c[7], NumberStyles.Float, inv, out var z);
                s_routes.Add(new Route { Map = map, Event = ev, ToMap = to, Flag = flag, Name = c[4].Trim(), Pos = new Vector3(x, y, z) });
            }
            return s_routes;
        }

        /// <summary>원작 effect/mark2.smd 메시 그대로 (obj 변환본 정점 14 · 삼각형 24)</summary>
        static Mesh ArrowMesh()
        {
            if (s_mesh != null) return s_mesh;
            var v = new[]
            {
                new Vector3(-0.3f, 0.2f, 0.1f), new Vector3(0f, 0f, -0.3f), new Vector3(0.3f, 0.2f, 0.1f), new Vector3(0f, 0.2f, -0.3f),
                new Vector3(0.3f, 0f, 0.1f), new Vector3(-0.3f, 0f, 0.1f), new Vector3(-0.085048f, 0.2f, 0.1f), new Vector3(0.085048f, 0f, 0.1f),
                new Vector3(0.160384f, 0f, 0.6f), new Vector3(0.085048f, 0.2f, 0.1f), new Vector3(-0.160384f, 0f, 0.6f), new Vector3(-0.085048f, 0f, 0.1f),
                new Vector3(-0.160384f, 0.2f, 0.6f), new Vector3(0.160384f, 0.2f, 0.6f),
            };
            // obj 면 (1부터) → 0부터. 양면으로 그리므로 감는 방향은 그대로 둠
            var f = new[]
            {
                2,5,8, 12,2,8, 12,8,9, 12,9,11, 12,6,2, 13,14,10, 7,13,10, 10,3,4, 7,10,4, 7,4,1,
                11,9,14, 14,13,11, 8,10,14, 14,9,8, 7,12,11, 11,13,7, 10,8,5, 5,3,10, 6,1,4, 4,2,6,
                3,5,2, 2,4,3, 12,7,1, 1,6,12,
            };
            var tris = new int[f.Length];
            for (int i = 0; i < f.Length; i++) tris[i] = f[i] - 1;
            s_mesh = new Mesh { name = "mark2" };
            s_mesh.vertices = v;
            s_mesh.triangles = tris;
            s_mesh.RecalculateNormals();
            s_mesh.RecalculateBounds();
            return s_mesh;
        }

        /// <summary>가산 혼합 초록 (원작 blending_add, color_graph 128 255 255 × 초록 텍스처 hit_exp01)</summary>
        static Material ArrowMaterial()
        {
            if (s_mat != null) return s_mat;
            var sh = Shader.Find("Universal Render Pipeline/Unlit");
            if (sh == null) sh = Shader.Find("Sprites/Default");
            var m = new Material(sh) { name = "map_mark (가산)" };
            var col = new Color(0.35f * Alpha, 1f * Alpha, 0.35f * Alpha, Alpha);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", col);
            if (m.HasProperty("_Color")) m.SetColor("_Color", col);
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);   // Transparent
            if (m.HasProperty("_Blend")) m.SetFloat("_Blend", 2f);       // Additive
            if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
            if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
            if (m.HasProperty("_SrcBlendAlpha")) m.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
            if (m.HasProperty("_DstBlendAlpha")) m.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);         // 양면
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.SetOverrideTag("RenderType", "Transparent");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            s_mat = m;
            return s_mat;
        }
    }
}
