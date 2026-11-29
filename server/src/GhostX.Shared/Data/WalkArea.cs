using System;
using System.Collections.Generic;

namespace GhostX.Shared.Data
{
    /// <summary>
    /// 맵 이동 판정 (L2, 설계 06 "맵 충돌: 원본 XML rangelist + keepoutlist 그대로 (안 A)").
    /// 자료 = data/maps/map_&lt;id&gt;_walk.json (형식은 data/maps/README.md). 좌표는 게임 좌표(x,z).
    /// 규칙: 걷는 곳 = 사각형(출구 포함) 하나 안 그리고 keepout 상자(x·z) 안이 아님.
    /// 내 캐릭터 이동은 높이까지 봄 (QA-T 2026-11-29, 원작 0x68adc0): 상자는 발 높이가 MinY − 0.8 ~ MaxY − 0.3 일 때만 벽 → IsWalkable(x, z, feetY).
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
            /// <summary>원작 keepout 상자 높이 (walk json min[1] · max[1]). 모르면 무한 (= 높이와 상관없이 늘 벽)</summary>
            public float MinY { get; set; } = float.NegativeInfinity;
            public float MaxY { get; set; } = float.PositiveInfinity;

            public bool Contains(float x, float z) => x >= MinX && x <= MaxX && z >= MinZ && z <= MaxZ;

            /// <summary>
            /// 발 높이 feetY 에서 이 상자가 벽인지 — 원작 중국판 hmzy.exe keepout 밀어내기 0x68adc0 (QA-T 2026-11-29 확인):
            /// 상자 xz 안이고 MinY − 0.8 ≤ 발 ≤ MaxY − 0.3 일 때만 밀어냄. 그보다 위 = 상자 위(턱 · 위층 · 단에 올라섬), 아래 0.8m 넘게 = 상자 밑.
            /// </summary>
            public bool BlocksAt(float feetY) => feetY >= MinY - KeepoutBelow && feetY <= MaxY - KeepoutTopMargin;
        }

        /// <summary>원작 0x68adc0: 발이 상자 바닥보다 이만큼 아래까지 벽 (fsub [0x838a5c] = 0.8)</summary>
        public const float KeepoutBelow = 0.8f;
        /// <summary>원작 0x68adc0: 발이 상자 윗면 − 이 값보다 높으면 벽이 아님 = 올라섬 (fsub [0x838a24] = 0.3)</summary>
        public const float KeepoutTopMargin = 0.3f;

        public int MapId { get; }
        public List<Rect> Rects { get; }
        /// <summary>평면 판정용 상자 (C4 export: 겹친 사각형 바닥의 몸 높이와 겹치는 것만, 사각형 안쪽으로 자름)</summary>
        public List<Box> Keepouts { get; }
        /// <summary>
        /// 원작 keepout 상자 그대로 (자르지 않음 — walk json "keepouts3d", 클라 MapWalkArea.Keepouts3D). 높이 판정은 이것으로 (원작 0x68adc0 은 상자 전체를 봄).
        /// 비어 있으면(예전 json · 조립) 잘린 상자로 대신 — 잘린 상자는 원작 상자의 부분이라 더 너그러움 (위층 사각형 밑을 못 막음)
        /// </summary>
        public List<Box> Keepouts3D { get; } = new List<Box>();

        List<Box> Boxes3D => Keepouts3D.Count > 0 ? Keepouts3D : Keepouts;

        public WalkArea(int mapId, List<Rect> rects, List<Box> keepouts)
        {
            MapId = mapId;
            Rects = rects;
            Keepouts = keepouts;
        }

        /// <summary>평면 판정 (높이 모름): 사각형 안 && keepout 상자(x·z) 밖. 배치 · 드롭 · 몬스터처럼 바닥에 선 것</summary>
        public bool IsWalkable(float x, float z)
        {
            foreach (var k in Keepouts) if (k.Contains(x, z)) return false;
            foreach (var r in Rects) if (r.Contains(x, z)) return true;
            return false;
        }

        /// <summary>
        /// 높이 판정 (원작 keepout = 3D 상자, 0x68adc0): 사각형 안 && 발 높이 feetY 에서 벽인 상자(Box.BlocksAt) 밖.
        /// 내 캐릭터 이동 — 클라 MapWalkArea(발 = 바닥 + 점프 높이)와 서버 이동 검증(C2S_Move.Y)이 같은 이 함수를 씀.
        /// 턱 상자는 땅에선 벽, 점프로 발이 윗면 − 0.3 을 넘으면 들어가 위에 올라섬 · 위층 상자는 사다리로 올라간 뒤 위를 걸음
        /// </summary>
        public bool IsWalkable(float x, float z, float feetY)
        {
            foreach (var k in Boxes3D) if (k.Contains(x, z) && k.BlocksAt(feetY)) return false;
            foreach (var r in Rects) if (r.Contains(x, z)) return true;
            return false;
        }

        /// <summary>
        /// keepout 상자 윗면 바닥 (발 높이 feetY 기준): 상자 xz 안이고 발 ≥ 윗면 − 0.3 (= 그 상자가 벽이 아닌 위쪽)인 상자 중 가장 높은 윗면, 없으면 −∞.
        /// 원작은 같은 상자를 tpglist 종류 1(4 → 1) 판정 상자로도 두어 윗면 ± 0.3 에 서게 함 (0x5570a6 · 0x544f40 — 맵 11 턱 130 · 위층 건물 13, 맵 12 시작 단).
        /// 리메이크 바닥 콜라이더가 그 윗면에 없을 때(12 시작 단 1.7) 클라가 이 높이에 세움
        /// </summary>
        public float KeepoutFloor(float x, float z, float feetY)
        {
            float best = float.NegativeInfinity;
            foreach (var k in Boxes3D)
                if (k.Contains(x, z) && feetY >= k.MaxY - KeepoutTopMargin && k.MaxY > best) best = k.MaxY;
            return best;
        }

        /// <summary>
        /// 입장 · 도착 자리에서 설 높이: 바닥 groundY 에서 벽인 상자 안이면 그 상자 윗면 (원작 시작 자리가 상자 위 — 12 시작 단 1.7 · 14 → 11 위층 7.65), 아니면 groundY
        /// </summary>
        public float StandHeight(float x, float z, float groundY)
        {
            float y = groundY;
            for (int guard = 0; guard < 4; guard++)
            {
                float top = float.NegativeInfinity;
                foreach (var k in Boxes3D) if (k.Contains(x, z) && k.BlocksAt(y) && k.MaxY > top) top = k.MaxY;
                if (float.IsNegativeInfinity(top) || top <= y) break;
                y = top;
            }
            return y;
        }

        /// <summary>
        /// 발 높이 feetY 에서 벽인 상자 안에 있으면 옆면 밖으로 (원작 0x68adc0 — x·z 중 가까운 면으로 옮김).
        /// 리메이크: 가까운 면부터 보고 옮긴 자리가 걸을 수 있는 곳(IsWalkable(x, z, feetY))인 면으로. 옮겼으면 true
        /// </summary>
        public bool PushOut(ref float x, ref float z, float feetY)
        {
            bool moved = false;
            foreach (var k in Boxes3D)
            {
                if (!k.Contains(x, z) || !k.BlocksAt(feetY)) continue;
                const float e = 0.01f;   // 면에 딱 붙으면 다음 판정에 또 걸리지 않게 1cm 밖
                var cand = new[]
                {
                    (d: x - k.MinX, x: k.MinX - e, z: z), (d: k.MaxX - x, x: k.MaxX + e, z: z),
                    (d: z - k.MinZ, x: x, z: k.MinZ - e), (d: k.MaxZ - z, x: x, z: k.MaxZ + e),
                };
                Array.Sort(cand, (a, b) => a.d.CompareTo(b.d));
                foreach (var c in cand)
                {
                    if (!IsWalkable(c.x, c.z, feetY)) continue;
                    x = c.x; z = c.z; moved = true;
                    break;
                }
            }
            return moved;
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
