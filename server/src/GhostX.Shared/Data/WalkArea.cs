using System.Collections.Generic;

namespace GhostX.Shared.Data
{
    /// <summary>
    /// 맵 이동 판정 (L2, 설계 06 "맵 충돌: 원본 XML rangelist + keepoutlist 그대로 (안 A)").
    /// 자료 = data/maps/map_&lt;id&gt;_walk.json (형식은 data/maps/README.md). 좌표는 게임 좌표(x,z).
    /// 규칙: 걷는 곳 = 사각형(출구 포함) 하나 안 그리고 keepout 상자(x·z) 안이 아님.
    /// 서버·클라 공용 — JSON 읽기는 각자(서버 System.Text.Json, 클라 Newtonsoft) 하고 이 클래스에 넣는다.
    /// </summary>
    public sealed class WalkArea
    {
        public sealed class Rect
        {
            public float X0 { get; set; }
            public float X1 { get; set; }
            public float Z0 { get; set; }
            public float Z1 { get; set; }
            /// <summary>0 = 걷는 곳, 그 외 = 출구 (4000+맵 시티맵 · 2000+맵 문 · 1000+맵 걸어 나감)</summary>
            public int Code { get; set; }
            /// <summary>
            /// 원작 출구 표지 route 의 목적지 (list_minimap_cfg.xml tomap → walk json exits[].route.toMap). −1 = route 없음.
            /// 원작은 코드 끝자리가 아니라 route tomap 으로 감 (04-포털_맵_표지.md: 코드와 다른 출구 59건, 예 103 의 1102 → 101)
            /// </summary>
            public int RouteToMap { get; set; } = -1;

            /// <summary>
            /// 같은 출구(맵 · event)에 원작 route 가 목적지를 하나 더 가리킬 때 그 목적지들 (walk json exits[].route.alt — FIN-A 2026-11-29).
            /// 1차 마을 · 필드에선 한국판 121 event 1 → 119 · 1001(코어칩 저장고 두 판) 하나. 서버가 진행 중 퀘스트 목표가 있는 판으로 보냄 (GameWorld.QuestRoute)
            /// </summary>
            public List<int> RouteAlt { get; } = new List<int>();

            public bool Contains(float x, float z) => x >= X0 && x <= X1 && z >= Z0 && z <= Z1;
        }

        public sealed class Box
        {
            public float MinX { get; set; }
            public float MaxX { get; set; }
            public float MinZ { get; set; }
            public float MaxZ { get; set; }

            public bool Contains(float x, float z) => x >= MinX && x <= MaxX && z >= MinZ && z <= MaxZ;
        }

        public int MapId { get; }
        public List<Rect> Rects { get; }
        public List<Box> Keepouts { get; }

        public WalkArea(int mapId, List<Rect> rects, List<Box> keepouts)
        {
            MapId = mapId;
            Rects = rects;
            Keepouts = keepouts;
        }

        public bool IsWalkable(float x, float z)
        {
            foreach (var k in Keepouts) if (k.Contains(x, z)) return false;
            foreach (var r in Rects) if (r.Contains(x, z)) return true;
            return false;
        }

        /// <summary>(x,z) 를 덮는 출구 사각형 (없으면 null)</summary>
        public Rect? ExitAt(float x, float z)
        {
            foreach (var r in Rects) if (r.Code != 0 && r.Contains(x, z)) return r;
            return null;
        }

        /// <summary>(x,z) 가 출구 사각형에서 slack(m) 안이면 그 출구 (가장 가까운 것). 원작 D 키 입장 판정용</summary>
        public Rect? ExitNear(float x, float z, float slack)
        {
            Rect? best = null;
            float bestD = float.MaxValue;
            foreach (var r in Rects)
            {
                if (r.Code == 0) continue;
                float dx = x < r.X0 ? r.X0 - x : x > r.X1 ? x - r.X1 : 0f;
                float dz = z < r.Z0 ? r.Z0 - z : z > r.Z1 ? z - r.Z1 : 0f;
                float d = dx * dx + dz * dz;
                if (d <= slack * slack && d < bestD) { bestD = d; best = r; }
            }
            return best;
        }

        /// <summary>출구 코드 → 가는 맵 (원작: 4000+맵 시티맵 · 2000+맵 문 · 1000+맵 걸어 나감, 그 밖은 맵 번호 그대로). 시티맵(4000)은 0</summary>
        public static int ExitTarget(int code) =>
            code >= 4000 ? code - 4000 : code >= 2000 ? code - 2000 : code >= 1000 ? code - 1000 : code;

        /// <summary>출구가 실제로 가는 맵: 원작 route tomap 이 있으면 그것(원작 우선), 없으면 코드로 미룬 값 (route 없는 출구 = 원작 자료에 표지가 없음). 시티맵 출구는 0</summary>
        public static int Destination(Rect r) => r.RouteToMap >= 0 ? r.RouteToMap : ExitTarget(r.Code);

        /// <summary>이 맵에서 그 출구 코드의 목적지 (코드가 이 맵에 없으면 코드로 미룬 값)</summary>
        public int DestinationOf(int code)
        {
            foreach (var r in Rects) if (r.Code == code) return Destination(r);
            return ExitTarget(code);
        }

        /// <summary>출구 종류: 'city' 시티맵 · 'door' 문으로 들어감 · 'walk' 걸어 나감</summary>
        public static string ExitKind(int code) => code >= 4000 ? "city" : code >= 2000 ? "door" : "walk";
    }
}
