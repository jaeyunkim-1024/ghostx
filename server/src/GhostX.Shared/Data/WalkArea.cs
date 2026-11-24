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
    }
}
