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
            // #50 · #51 미션 방 원작 닫힌 문 (서버 S2C_MissionGates) — event 순서 비트
            var d = ClientData.Data;
            var here = d?.MissionOfMap(mapId)?.MapOf(mapId);
            if (here != null && MissionExitClosed != null)
                foreach (var ev in new SortedSet<int>(here.Exits.Keys))
                {
                    if (MissionExitClosed(mapId, ev)) mask |= 1 << (bit & 31);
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
        /// <summary>
        /// 미션 방 출구(맵, event)가 원작 닫힌 문(route flag 0)이고 아직 안 열렸는지 — TownController.InitExits 가 서버 S2C_MissionGates 로 넣음 (GitHub #50 · #51).
        /// 닫힌 문은 원작처럼 표지(화살표 · 이름) 없음 (04 문서 §7-1 · §9)
        /// </summary>
        public static System.Func<int, int, bool> MissionExitClosed;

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
                if (MissionExitClosed != null && MissionExitClosed(r.Map, r.Event)) { closed++; seen.Add(r.Event); continue; }   // #50 · #51 미션 방 닫힌 문 (규칙 출구 표지로도 안 띄움)
                seen.Add(r.Event);
                var pos = r.Pos;
                // 이슈 #24 (12-02): 표지 자리가 그 출구 사각형에서 멀면(한국판 cfg 자리 ↔ 조립에 쓴 중국판 맵 판 — 미궁 10010003 · 10020003 · 10070913/4 · 10080916/7,
                // 25~130m 떨어져 문 앞에 표지가 없었음) 그 출구 사각형 가운데에 띄움. 원작 cfg 와 맵 판이 같은 맵(마을 · 필드 등)은 그대로
                if (ExitCenterIfFar(area, r.Event, pos, out var fixedPos))
                {
                    Debug.Log($"[GhostX] 맵 {area.MapId} 출구 {r.Event} 「{r.Name}」 표지: route 자리 ({pos.x:0.#}, {pos.z:0.#}) 가 출구 사각형에서 {FarLimit}m 넘게 떨어짐 (원작 cfg 판 ↔ 맵 판 차이) → 출구 가운데 ({fixedPos.x:0.#}, {fixedPos.z:0.#})");
                    pos = fixedPos;
                }
                // #28 (12-02): route y = 원작 높이(그 칸 바닥 + 1.2 — 149 → 148 = 44 + 1.2 = 45.2) → 칸 바닥이 0 보다 높으면 바닥 기준 높이로 바꿈 (0 이하 칸은 예전 그대로)
                float routeFloor = area.ArrivalFloor(pos.x, pos.z);
                if (routeFloor > 0f) pos.y -= routeFloor;
                var arrow = AddMarker(area, $"Portal {r.Event} → {r.ToMap} {r.Name}", pos, r.Name);
                _markers.Add(arrow.parent);
                _arrows.Add(arrow);
            }
            // 이슈 #24 (12-02): 미션 방(본편 · 미궁)의 route 없는 출구 — mission_maps exits 의 규칙 출구(gen_missions.py rule_exits, C2)로 다음 방에 갈 수 있는데
            // 원작 cfg route 가 없어 화살표 · 이름이 없었음(예 악마의 발톱1 10010002 끝 문 → 악마의 발톱2 비샤포). 일반 맵 출구와 같은 화살표 + 이름을 출구 사각형 가운데에.
            // 이름 = 도착 방 maps.csv 이름 (원작 route 이름이 없어 고른 값 — 추정). 쓸 수 있는 출구(TownController.MissionNextRoom 과 같은 판정 — 조립된 방)만
            int ruleMarks = AddMissionExitMarkers(area, seen, ref closed);
            if (_markers.Count > 0 || closed > 0) Debug.Log($"[GhostX] 맵 {area.MapId} 출구 표지 {_markers.Count}개 (list_minimap_cfg route{(ruleMarks > 0 ? $" + 미션 방 route 없는 출구 {ruleMarks}" : "")}){(closed > 0 ? $" · 닫힌 문 {closed}개 표지 숨김 (원작 flag 0 · 미션 방 닫힌 문, 열 퀘스트 진행 중 아님)" : "")}");
        }

        /// <summary>route 자리가 출구 사각형에서 이보다 멀면 사각형 가운데로 (마을 · 필드 route 는 모두 사각형 안 · 경계 근처 — 12-02 전수)</summary>
        const float FarLimit = 3f;
        /// <summary>route 없는 출구 표지 높이 = 원작 route y (모든 route 가 1.2)</summary>
        const float RouteMarkY = 1.2f;

        /// <summary>그 event 의 출구 사각형이 있고 route 자리가 가장 가까운 사각형에서 FarLimit 넘게 떨어져 있으면 그 사각형 가운데(높이는 route y 그대로)</summary>
        static bool ExitCenterIfFar(MapWalkArea area, int ev, Vector3 routePos, out Vector3 center)
        {
            center = routePos;
            float best = float.MaxValue;
            foreach (var rc in area.Rects)
            {
                if (rc.Code == 0 || rc.Code % 1000 != ev) continue;
                float dx = Mathf.Max(rc.X0 - routePos.x, 0f, routePos.x - rc.X1);
                float dz = Mathf.Max(rc.Z0 - routePos.z, 0f, routePos.z - rc.Z1);
                float d = Mathf.Sqrt(dx * dx + dz * dz);
                if (d < best) { best = d; center = new Vector3((rc.X0 + rc.X1) * 0.5f, routePos.y, (rc.Z0 + rc.Z1) * 0.5f); }
            }
            return best != float.MaxValue && best > FarLimit;
        }

        /// <summary>미션 방의 route 없는 출구 표지 (위 이슈 #24 주석). seen = 이미 route 표지를 단 event. 단 개수를 돌려줌</summary>
        int AddMissionExitMarkers(MapWalkArea area, HashSet<int> seen, ref int closed)
        {
            var d = ClientData.Data;
            var m = d?.MissionOfMap(area.MapId);
            var here = m?.MapOf(area.MapId);
            if (here == null) return 0;
            int n = 0;
            foreach (var rc in area.Rects)
            {
                if (rc.Code == 0) continue;
                int ev = rc.Code % 1000;
                if (seen.Contains(ev) || !here.Exits.TryGetValue(ev, out var to) || m.MapOf(to) == null || !d.MissionMapAssembled(to)) continue;
                seen.Add(ev);
                if (MissionExitClosed != null && MissionExitClosed(area.MapId, ev)) { closed++; continue; }   // #50 · #51 닫힌 문 (리메이크 규칙 출구 (다) 포함)
                string name = d.Maps.TryGetValue(to, out var md) ? md.Name : "";
                if (name.Length == 0) Debug.LogError($"[GhostX] 맵 {area.MapId} 출구 {rc.Code} → {to}: 도착 방 이름이 maps.csv 에 없음 → 화살표만");
                var arrow = AddMarker(area, $"Portal {ev} → {to} {name} (route 없음 · 미션 규칙 출구)", new Vector3((rc.X0 + rc.X1) * 0.5f, RouteMarkY, (rc.Z0 + rc.Z1) * 0.5f), name);
                _markers.Add(arrow.parent);
                _arrows.Add(arrow);
                n++;
            }
            return n;
        }

        /// <summary>표지 하나 (화살표 + 이름). pos.y = 바닥 기준 높이. 돌려주는 것 = 화살표 (부모 = 표지 뿌리)</summary>
        static Transform AddMarker(MapWalkArea area, string label, Vector3 pos, string name)
        {
            {
                var root = new GameObject(label).transform;
                root.SetParent(area.transform, true);
                // route y(1.2) 는 월드 높이가 아니라 바닥 기준 높이 — 쇼핑타운 바닥은 y −4.3 이라 그대로 쓰면 5.5m 위 화면 밖에 뜸
                root.position = new Vector3(pos.x, GroundHeight.SampleArrival(pos.x, pos.z) + pos.y, pos.z);   // #28: 칸 바닥 기준 바닥 (빌딩 지붕 출구)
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
                if (!string.IsNullOrEmpty(name))
                    WorldText.Create(root, new Vector3(0f, NameHeight, 0f), name, NameColor, NameWorldHeight, bold: true, NameOutline);
                return arrow.transform;
            }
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
