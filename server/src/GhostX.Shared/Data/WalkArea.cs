using System;
using System.Collections.Generic;

namespace GhostX.Shared.Data
{
    /// <summary>
    /// 맵 이동 판정 (L2, 설계 06 "맵 충돌: 원본 XML rangelist + keepoutlist 그대로 (안 A)").
    /// 자료 = data/maps/map_&lt;id&gt;_walk.json (형식은 data/maps/README.md). 좌표는 게임 좌표(x,z).
    /// 규칙: 걷는 곳 = 사각형(출구 포함) 하나 안 그리고 keepout 상자(x·z) 안이 아님.
    /// 내 캐릭터 이동은 높이까지 봄 (QA-T 2026-11-29, 원작 0x68adc0): 상자는 발 높이가 MinY − 0.8 ~ MaxY − 0.3 일 때만 벽 → IsWalkable(x, z, feetY).
    /// 다른 칸으로 옮겨 갈 때는 칸 높이 조건도 봄 (QA-21, 원작 사각형 찾기 0x558e60): 발 ≥ 그 칸 원작 바닥 − 0.32 → IsWalkable(x, z, feetY, fromX, fromZ) · 서버 PathWalkable.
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

            /// <summary>
            /// 원작 route flag (walk json exits[].route.flag — list_minimap_cfg). 0 = 처음엔 닫힌 문(서버가 그 캐릭터에게 열어 줌, 04-포털_맵_표지.md §7-1),
            /// 1 = 열림, −1 = route 없음. 미션 방 닫힌 문 판정(GitHub #50 · #51, Shared MissionGateRules)에 씀
            /// </summary>
            public int RouteFlag { get; set; } = -1;

            /// <summary>
            /// 원작 바닥 높이 (rangelist 다섯 번째 값 — walk json "slope", 클라 Rect2.Slope. 이름과 달리 기울기 아님, 06-카메라 §9-4).
            /// 이 칸으로 옮겨 갈 때 발 높이 조건 (QA-21, 원작 사각형 찾기 0x558e60) — 모르면 −∞ (조건 없음)
            /// </summary>
            public float Floor { get; set; } = float.NegativeInfinity;

            /// <summary>
            /// 원작에 없는 "들어온 자리 돌아가는 출구" (QA 52 사용자 개선 — Rules/QuestMapExitRules). 출구 없는 퀘스트 맵 판정(C2 갇힘 · FIN-A 퀘스트 맵)은
            /// 이 출구를 빼고 원작 출구만 봄 (QuestMapExitRules.HasOriginalExit)
            /// </summary>
            public bool ReturnExit { get; set; }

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

        /// <summary>
        /// 원작 tpglist 종류 2 사다리 판정 개체 (QA-26 2026-11-29 — walk json "ladders", 클라 MapWalkArea.Ladders). 게임 좌표 월드 상자(원작 0x5fe860 모델 정점 상자) + 회전 y &gt;&gt; 13 (0 · 2 · 6 — 원작 0x545162).
        /// 잡기 · 오르기 규칙은 Rules.LadderClimb.Test (원작 0x5450f0 · 0x415d20)
        /// </summary>
        public sealed class Ladder
        {
            public float MinX { get; set; }
            public float MaxX { get; set; }
            public float MinY { get; set; }
            public float MaxY { get; set; }
            public float MinZ { get; set; }
            public float MaxZ { get; set; }
            /// <summary>원작 회전 y ÷ 8192 (0 쪽으로 자름) — 0 = 원작 −z 쪽에서 잡음 · 2 = 원작 −x 쪽 · 6 = 원작 +x 쪽</summary>
            public int Rot { get; set; }
        }

        /// <summary>
        /// 원작 tpglist 종류 3 경사로 판정 개체 (QA-26 — walk json "slopes"). 원작 0x544e00: 상자 xz 안이면 높이 = 상자 대각선 (회전 y == 0x4000 이면 z 축, 아니면 x 축 · 회전 z 부호로 높은 쪽).
        /// 게임 좌표 상자 + 축 + 그 축 최소 · 최대 끝 높이 (export_map_walk.tpg_judge 가 원작 규칙으로 정해 둠)
        /// </summary>
        public sealed class Slope
        {
            public Box Box { get; set; } = new Box();
            public bool AxisZ { get; set; }
            public float YAtMin { get; set; }
            public float YAtMax { get; set; }

            /// <summary>상자 xz 안 점의 경사로 높이 (원작 0x544efc~0x544f28: 기울기 × 축 값 + 절편)</summary>
            public float HeightAt(float x, float z)
            {
                float c = AxisZ ? z : x, c0 = AxisZ ? Box.MinZ : Box.MinX, c1 = AxisZ ? Box.MaxZ : Box.MaxX;
                float t = c1 - c0 > 1e-6f ? (c - c0) / (c1 - c0) : 0f;
                return YAtMin + (YAtMax - YAtMin) * t;
            }
        }

        /// <summary>원작 0x544f40 · 0x547030: 판정 상자 윗면에서 발이 ± 이 값 안이면 윗면에 섬 ([0x83ea58] = −0.3 · [0x838a24] = 0.3)</summary>
        public const float TpgSnap = 0.3f;
        /// <summary>
        /// 땅이 발보다 이만큼 넘게 갑자기 낮아지면 칸 바닥 받침을 봄 (SupportFloor) — 클라 LocalPlayer.DropFallMin(낙하 시작) 과 같은 0.6 (MapAssembler.WalkStepMax).
        /// 이어진 지형(눈 지형 233 · 245 · 246 — 메시가 원작 바닥보다 0.3~0.8m 낮은 곳)은 한 프레임에 이만큼 안 떨어져 메시를 그대로 따라감
        /// </summary>
        public const float SupportDrop = 0.6f;

        /// <summary>원작 0x68adc0: 발이 상자 바닥보다 이만큼 아래까지 벽 (fsub [0x838a5c] = 0.8)</summary>
        public const float KeepoutBelow = 0.8f;
        /// <summary>원작 0x68adc0: 발이 상자 윗면 − 이 값보다 높으면 벽이 아님 = 올라섬 (fsub [0x838a24] = 0.3)</summary>
        public const float KeepoutTopMargin = 0.3f;

        /// <summary>
        /// 다른 칸으로 옮겨 갈 때 발 높이 한도 (QA-21) — 원작 중국판 hmzy.exe 사각형 찾기 0x558e60 의 높이 조건:
        /// 칸(rangelist 순서) 중 x·z 안이고 <c>정수(발 × 100) ≥ 정수(바닥 × 100) − 32</c> 인 칸만 들어감 (0x559239~0x55925f, [0x83a154] = 100, sub 0x20).
        /// 같은 함수의 본인 캐릭터 갈래(0x5591ae~0x5591df)는 반올림(발 × 100) ≥ 반올림(바닥 × 100)(한도 0) 이지만, 원작 발 높이는 칸 바닥 · 판정 개체에서 오고
        /// 리메이크 발 높이는 메시 바닥 콜라이더라 원작 바닥 값과 몇 cm ~ 0.31m 다름(216 경사로 끝 9.07 ↔ 9.38 · 121 경사로 0.74 ↔ 0.85 · 120 바닥 −0.02 ↔ 0)
        /// → 같은 함수의 서버에서 온 캐릭터 갈래 한도 0.32 를 씀 (게임 맵 446 조사: 한도 0 이면 이어진 바닥 601걸음이 막힘 — 0.32 면 8, 110 다리 홈).
        /// 그보다 높은 칸은 걸어서 못 들어가고 점프로 발이 바닥 − 0.32 를 넘을 때 들어감 · 낮은 칸(뛰어내리기 QA 17)은 늘 들어감
        /// </summary>
        public const float RectFloorSlack = 0.32f;
        /// <summary>탑승 합체(계열 4 · 합체 중, 원작 0x432460 · 0x446fe0 == 4) 한도: <c>정수(발 × 100 + 50) ≥ 정수(바닥 × 100) − 32</c> = 0.82 (0x559204~0x559230, [0x83c318] = 50)</summary>
        public const float RectFloorSlackRide = 0.82f;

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

        /// <summary>원작 tpglist 종류 2 사다리 (QA-26 — walk json "ladders"). 원작 0x558ab0 처럼 이 순서로 보고 처음 잡힌 사다리</summary>
        public List<Ladder> Ladders { get; } = new List<Ladder>();
        /// <summary>
        /// 원작 tpglist 종류 1 · 4 판정 상자 중 **원작 투명도 0 (안 보이는 판정 개체)** (QA-26 — walk json "stands"): 윗면 ± 0.3 에 섬 (원작 0x544f40).
        /// 보이는 개체는 맵 조립 바닥 콜라이더(보이는 면)가 받침 — 숨은 판정 상자만 리메이크에 면이 없어 이 자료로 (184 수련의 방 6 · 12 · 18m 단 · 147 위층 11.4 · 148 지붕 · 156 헬기착륙장)
        /// </summary>
        public List<Box> Stands { get; } = new List<Box>();
        /// <summary>원작 tpglist 종류 3 경사로 (QA-26 — walk json "slopes", 숨은 것 포함 — 147 위층 숨은 경사로)</summary>
        public List<Slope> Slopes { get; } = new List<Slope>();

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
        /// 턱 상자는 땅에선 벽, 점프로 발이 윗면 − 0.3 을 넘으면 들어가 위에 올라섬 · 위층 상자는 사다리로 올라간 뒤 위를 걸음.
        /// 제자리 판정(from = 그 자리)이라 칸 높이 조건은 늘 통과 — 이동은 from 이 있는 아래 함수로 (QA-21)
        /// </summary>
        public bool IsWalkable(float x, float z, float feetY) => IsWalkable(x, z, feetY, x, z);

        /// <summary>
        /// 내 캐릭터 이동 판정 (fromX, fromZ → x, z): 위 높이 판정 + 칸 높이 조건 (QA-21, 원작 사각형 찾기 0x558e60 — RectAllows).
        /// 클라 MapWalkArea.Slide(from = 지난 프레임 자리) · 서버 이동 검증(PathWalkable) 이 같은 이 함수를 씀. ride = 탑승 합체 중(계열 4)
        /// </summary>
        public bool IsWalkable(float x, float z, float feetY, float fromX, float fromZ, bool ride = false)
        {
            foreach (var k in Boxes3D) if (k.Contains(x, z) && k.BlocksAt(feetY)) return false;
            return RectAllows(x, z, feetY, fromX, fromZ, ride);
        }

        /// <summary>
        /// 칸 높이 조건 (QA-21): (x, z) 를 덮는 칸 중 바닥 ≤ 한계(RectEnterLimit) 인 칸이 있으면 들어감 — 칸 밖이면 false.
        /// 원작 0x558e60: 지금 칸 안이면 그대로(0x558fcf~0x55902f), 다른 칸은 발 ≥ 바닥 − 0.32 일 때만 그 칸으로(0x559239) — 아니면 지금 칸 경계에 막힘(자리 설정 0x68b140 이 지금 칸 상자 안으로 자름)
        /// </summary>
        public bool RectAllows(float x, float z, float feetY, float fromX, float fromZ, bool ride = false)
        {
            float limit = RectEnterLimit(fromX, fromZ, feetY, ride);
            foreach (var r in Rects) if (r.Contains(x, z) && r.Floor <= limit) return true;
            return false;
        }

        /// <summary>
        /// 들어갈 수 있는 칸 바닥의 한계 = max(발, from 을 덮는 칸 최저 바닥 − 한도) + 한도.
        /// 발이 지금 서 있는 칸 바닥보다 한도 넘게 낮을 때(리메이크 메시 바닥이 원작 바닥보다 낮은 곳 — 눈 지형 233 −0.79 · 104 다리 끝 · 다리 홈 110)는
        /// 원작처럼 "지금 칸" 바닥에 선 것으로 봄 → 그 칸 · 같은 높이 칸 안에서는 움직임(원작 지금 칸 유지 0x558fcf). 겹친 두 층(낮은 칸 ∩ 높은 칸)에서는 낮은 칸 기준 — 높은 칸 밑으로 걸어 들어가지 않음
        /// </summary>
        public float RectEnterLimit(float fromX, float fromZ, float feetY, bool ride = false)
        {
            float slack = ride ? RectFloorSlackRide : RectFloorSlack;
            float minFrom = float.PositiveInfinity;
            foreach (var r in Rects) if (r.Contains(fromX, fromZ) && r.Floor < minFrom) minFrom = r.Floor;
            float h = float.IsPositiveInfinity(minFrom) ? feetY : Math.Max(feetY, minFrom - slack);
            return h + slack;
        }

        /// <summary>
        /// from → (x, z) 가 발 높이 덕에 들어간 칸 경계인지 (발이 아무리 낮아도 들어가는 칸이 없음 = 점프 · 계단으로 높은 칸에 올라섬).
        /// 클라가 이 순간 자리 · 발 높이를 바로 서버에 보냄 (서버는 10Hz 묶음의 마지막 발 높이만 봄 — 착지 뒤 발이 낮아져도 경계를 넘은 순간 값으로 검사)
        /// </summary>
        public bool ClimbsInto(float fromX, float fromZ, float x, float z, bool ride = false) =>
            !RectAllows(x, z, float.NegativeInfinity, fromX, fromZ, ride) && RectAllows(x, z, float.PositiveInfinity, fromX, fromZ, ride);

        /// <summary>
        /// 서버 이동 검증 (C2S_Move — 지난 자리 from → 새 자리, 발 높이 feetY): 새 자리 = IsWalkable 높이 판정(keepout 3D) + 칸 안,
        /// 그리고 그 사이 0.25m 간격 점마다 칸 높이 조건(RectAllows, from = 바로 앞 점). 클라는 프레임마다 지난 프레임 자리로 같은 조건을 봄 —
        /// 10Hz 사이에 여러 칸을 지나도 경계마다 같은 조건 (중간 점의 keepout · 칸 밖은 보지 않음: 클라가 벽을 따라 미끄러진 길은 직선이 아님)
        /// </summary>
        public bool PathWalkable(float fromX, float fromZ, float x, float z, float feetY, bool ride = false)
        {
            foreach (var k in Boxes3D) if (k.Contains(x, z) && k.BlocksAt(feetY)) return false;
            float dx = x - fromX, dz = z - fromZ;
            float len = (float)Math.Sqrt(dx * dx + dz * dz);
            int n = Math.Max(1, (int)Math.Ceiling(len / PathStep));
            float ax = fromX, az = fromZ;
            for (int i = 1; i <= n; i++)
            {
                float t = (float)i / n, bx = fromX + dx * t, bz = fromZ + dz * t;
                if (i < n && !InAnyRect(bx, bz)) continue;   // 칸 밖 중간 점(모서리를 돈 길) — 다음 칸 안 점을 같은 from 으로 봄
                if (!RectAllows(bx, bz, feetY, ax, az, ride)) return false;
                ax = bx; az = bz;
            }
            return true;
        }

        /// <summary>서버 이동 검증 경로 점 간격 (m)</summary>
        public const float PathStep = 0.25f;

        bool InAnyRect(float x, float z)
        {
            foreach (var r in Rects) if (r.Contains(x, z)) return true;
            return false;
        }

        /// <summary>
        /// 발 높이 feetY 로 (x, z) 에 설 때 원작 칸 바닥 = 들어갈 수 있는 칸(RectEnterLimit, from = 그 자리) 중 가장 높은 바닥 (칸 밖이면 −∞).
        /// 클라 내 캐릭터가 발밑 바닥 콜라이더를 못 찾았을 때 위로 튀는 바닥(30m 위에서 다시 쏜 레이)의 상한 · 대신 설 높이 (QA-21)
        /// </summary>
        public float StandFloor(float x, float z, float feetY, bool ride = false)
        {
            float limit = RectEnterLimit(x, z, feetY, ride);
            float best = float.NegativeInfinity;
            foreach (var r in Rects) if (r.Contains(x, z) && r.Floor <= limit && r.Floor > best) best = r.Floor;
            return best;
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
        /// 원작 tpglist 판정 개체 바닥 (QA-26, 발 높이 feetY 기준, 없으면 −∞):
        /// 숨은 판정 상자(Stands) 윗면 — 상자 xz 안 && 윗면 ≤ 발 + 0.3 (원작 0x544f40: 발이 윗면 ± 0.3 이면 윗면에 섬 · 낙하 중 그 띠를 지나면 착지) ·
        /// 경사로(Slopes) — 상자 xz 안 && 그 자리 경사로 높이 ≤ 발 + 0.3 (원작 0x544e00 은 상자 높이 안이면 옆에서 들어와도 경사로 높이로 올림 —
        /// 리메이크는 경사로 높이가 발보다 0.3 넘게 높은 옆면에선 안 올림: 보이는 경사로 옆을 지나다 튀어 오르지 않게, 아래 끝 · 같은 높이에서 이어 오르는 길은 원작과 같음)
        /// </summary>
        public float TpgFloor(float x, float z, float feetY)
        {
            float best = float.NegativeInfinity;
            foreach (var b in Stands)
                if (b.Contains(x, z) && b.MaxY <= feetY + TpgSnap && b.MaxY > best) best = b.MaxY;
            foreach (var s in Slopes)
            {
                if (!s.Box.Contains(x, z)) continue;
                float h = s.HeightAt(x, z);
                if (h <= feetY + TpgSnap && h > best) best = h;
            }
            return best;
        }

        /// <summary>숨은 바닥 = max(keepout 상자 윗면 KeepoutFloor, 원작 판정 개체 TpgFloor) — 클라가 보이는 바닥 콜라이더보다 0.3m 넘게 높을 때만 이 높이에 섬 (LocalPlayer.GroundFor)</summary>
        public float HiddenFloor(float x, float z, float feetY) => Math.Max(KeepoutFloor(x, z, feetY), TpgFloor(x, z, feetY));

        /// <summary>
        /// 칸 바닥 받침 (QA-26 — 원작 낙하 0x415880 끝 0x415b38~0x415bbc: 발 &lt; 지금 사각형 바닥이면 발 = 바닥 → 원작 캐릭터는 지금 칸 바닥 밑으로 안 떨어짐).
        /// 땅 groundY(보이는 바닥 콜라이더)가 발보다 0.6m 넘게 낮고(SupportDrop — 홈 · 구멍 · 칸 끝 너머 허공) 그 높이가 (x, z) 를 덮는 어느 칸 바닥과도 0.32m 넘게 다르면
        /// (= 떨어질 아래 칸이 없음, QA 17 "아래가 걷는 칸 밖이면 막힘" 과 같은 뜻) 지금 칸 바닥(StandFloor)에 섬. 아래에 걷는 칸이 있으면(건물 가장자리 → 거리) 그대로 떨어짐 (QA 17).
        /// 110 · 60110 다리 홈(메시 2.9 ↔ 칸 4.0) · 149 지붕 끝 출구 칸(37.38) · 칸 끝이 메시보다 조금 긴 다리 끝 — 원작처럼 칸 높이로 받침
        /// </summary>
        public float SupportFloor(float x, float z, float feetY, float groundY, bool ride = false)
        {
            if (feetY - groundY <= SupportDrop) return groundY;
            bool any = false;
            foreach (var r in Rects)
            {
                if (!r.Contains(x, z)) continue;
                any = true;
                if (Math.Abs(groundY - r.Floor) <= RectFloorSlack) return groundY;
            }
            if (!any) return groundY;
            float sf = StandFloor(x, z, feetY, ride);
            return sf > groundY ? sf : groundY;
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
        /// 리메이크: 가까운 면부터 보고 옮긴 자리가 걸을 수 있는 곳(IsWalkable(x, z, feetY, 지금 자리) — 칸 높이 조건 포함, QA-21)인 면으로. 옮겼으면 true
        /// </summary>
        public bool PushOut(ref float x, ref float z, float feetY, bool ride = false)
        {
            bool moved = false;
            float ox = x, oz = z;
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
                    if (!IsWalkable(c.x, c.z, feetY, ox, oz, ride)) continue;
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

        /// <summary>원작 칸 사이 z 틈 여유 (m) — 사각형 찾기 0x558e60 의 「x 안 · z ±1.2」 갈래 (0x5593a3~0x559587, 06-카메라.md §9-4 · §9-6)</summary>
        public const float GapZ = 1.2f;

        /// <summary>
        /// 원작 칸 사이 틈 넘기 (피드백 22 2026-11-30, 원작 0x558e60 → 0x446a90 · 자리 자르기 0x68b140 — 06-카메라.md §9-4 · §9-6 확인):
        /// 새 자리가 어느 칸에도 없으면 원작은 「x 가 칸 안이고 z 가 칸에서 ±1.2m 안이며 높이 조건을 만족하는 마지막 칸」(지금 칸과 다를 때)을 지금 칸으로 바꾸고
        /// 자리를 그 칸 안으로 자른다 → 원작 rangelist 의 z 틈(예 210 사원 앞 z 20.5 ~ 21.0)을 걸어서 넘음. 리메이크는 칸 밖 점을 막아 틈 너머가 갇힌 구역이 됐음.
        /// 넘어가면 true + 그 칸 안으로 자른 자리. 칸 안 점이거나 넘어갈 칸이 없으면 false (예전처럼 막힘). x 쪽 틈은 원작도 여유 없음
        /// </summary>
        public bool GapStep(float fromX, float fromZ, float x, float z, float feetY, bool ride, out float nx, out float nz)
        {
            nx = x; nz = z;
            if (InAnyRect(x, z)) return false;
            float limit = RectEnterLimit(fromX, fromZ, feetY, ride);
            Rect? hit = null;
            foreach (var r in Rects)
                if (x >= r.X0 && x <= r.X1 && z >= r.Z0 - GapZ && z <= r.Z1 + GapZ && r.Floor <= limit && !r.Contains(fromX, fromZ)) hit = r;   // 원작 = 마지막 칸
            if (hit == null) return false;
            nz = z < hit.Z0 ? hit.Z0 : z > hit.Z1 ? hit.Z1 : z;
            foreach (var k in Boxes3D) if (k.Contains(nx, nz) && k.BlocksAt(feetY)) return false;
            return true;
        }

        /// <summary>from → (x, z) 직선이 칸 밖 점(틈)을 지나는지 — 서버 이동 속도 검사가 틈 넘기(GapStep) 만큼 여유를 줄 때 (PathStep 간격)</summary>
        public bool CrossesGap(float fromX, float fromZ, float x, float z)
        {
            float dx = x - fromX, dz = z - fromZ;
            float len = (float)Math.Sqrt(dx * dx + dz * dz);
            int n = Math.Max(1, (int)Math.Ceiling(len / PathStep));
            for (int i = 1; i < n; i++)
            {
                float t = (float)i / n;
                if (!InAnyRect(fromX + dx * t, fromZ + dz * t)) return true;
            }
            return false;
        }

        /// <summary>
        /// 걷는 칸 묶음 (피드백 22): 걸어서 서로 오갈 수 있는 칸끼리 같은 번호. 이어짐 = x 가 겹치거나 맞닿고 z 가 겹치거나 틈 ≤ GapZ(원작 틈 넘기 GapStep).
        /// 높이(사다리 · 경사로)는 보지 않음 — 평면 근사. 결과[i] = Rects[i] 의 묶음 번호
        /// </summary>
        public int[] Groups()
        {
            const float eps = 0.05f;
            var par = new int[Rects.Count];
            for (int i = 0; i < par.Length; i++) par[i] = i;
            int Find(int i) { while (par[i] != i) { par[i] = par[par[i]]; i = par[i]; } return i; }
            for (int i = 0; i < Rects.Count; i++)
                for (int j = i + 1; j < Rects.Count; j++)
                {
                    var a = Rects[i]; var b = Rects[j];
                    bool xOver = a.X0 <= b.X1 + eps && b.X0 <= a.X1 + eps;   // x 는 맞닿음까지만 (원작 x 여유 없음)
                    bool zNear = a.Z0 <= b.Z1 + GapZ && b.Z0 <= a.Z1 + GapZ;  // z 는 겹침 · 맞닿음 · 1.2m 틈
                    if (xOver && zNear) par[Find(i)] = Find(j);
                }
            var g = new int[Rects.Count];
            for (int i = 0; i < g.Length; i++) g[i] = Find(i);
            return g;
        }

        /// <summary>(x,z) 가 속한 칸 묶음 (Groups 결과 기준) — 칸 밖이면 가장 가까운 칸의 묶음, 칸이 없으면 −1</summary>
        public int GroupAt(int[] groups, float x, float z)
        {
            int best = -1;
            float bestD = float.MaxValue;
            for (int i = 0; i < Rects.Count; i++)
            {
                var r = Rects[i];
                float dx = x < r.X0 ? r.X0 - x : x > r.X1 ? x - r.X1 : 0f;
                float dz = z < r.Z0 ? r.Z0 - z : z > r.Z1 ? z - r.Z1 : 0f;
                float d = dx * dx + dz * dz;
                if (d < bestD) { bestD = d; best = groups[i]; }
            }
            return best;
        }
    }
}
