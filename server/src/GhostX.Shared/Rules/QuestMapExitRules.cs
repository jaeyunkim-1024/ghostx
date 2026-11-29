using System;
using System.Linq;
using GhostX.Shared.Data;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 출구 없는 퀘스트 맵의 "들어온 자리 돌아가는 출구" (QA 52, 2026-11-30 — **원작과 다른 사용자 개선**, 코디네이터 결정 (가)).
    /// 원작: map_1008.xml(창고) · map_1018.xml(남겔고성3) 은 rangelist 출구 사각형 0, list_minimap_cfg route 도 들어가는 쪽(120 → 1008 · 231 → 1018) 뿐 →
    /// 나오는 규칙은 원작 서버 몫이라 자료 없음. 리메이크는 FIN-A(GameWorld.QuestRoute)가 그 맵 목표 퀘스트 중에만 들여보내고 달성 뒤에야 내보내
    /// 중간에 나갈 길이 없었음("창고 한번 들어가니까 나올 수도 없음").
    /// 규칙: 출구가 하나도 없는 마을 · 필드에, 그 맵으로 들어오는 원작 route 가 있는 마을 · 필드(번호 작은 것)가 있으면
    /// 그 맵 입장 위치(maps.csv spawn — 들어오면 서는 자리)에 「D 나간다」 출구(걸어 나감 종류 1000 + 돌아갈 맵 % 1000, 목적지 = 돌아갈 맵)를 붙임.
    /// 도착은 돌아갈 맵에서 이 맵으로 오는 출구 가운데(서버 ArrivalBackTo — 120 문 2001 앞). 서버(GameWorld.QuestExit) · 클라(QuestReturnExit) 가 같은 규칙.
    /// </summary>
    public static class QuestMapExitRules
    {
        /// <summary>붙이는 출구 반 크기 (m) — 원작 문 출구 깊이 2m 에 맞춤(120 문 2001 = 7.6 × 2). 원작 숫자 없음, 입장 위치가 든 칸 안으로 자름</summary>
        public const float HalfSize = 1f;

        /// <summary>원작 출구가 있는지 (붙인 돌아가는 출구 제외)</summary>
        public static bool HasOriginalExit(WalkArea a) => a != null && a.Rects.Any(r => r.Code != 0 && !r.ReturnExit);

        /// <summary>돌아가는 출구 코드 = 걸어 나감(1000) + 돌아갈 맵 끝 세 자리 → 안내 「나간다」 · ExitTarget 도 그 맵 (목적지는 RouteToMap 으로 정확히)</summary>
        public static int ReturnCode(int returnMap) => 1000 + returnMap % 1000;

        /// <summary>
        /// 출구 없는 맵이면 입장 위치에 돌아가는 출구를 붙이고 그 사각형을 돌려줌 (이미 붙었거나 원작 출구가 있거나 입장 위치가 걷는 칸 밖이면 null)
        /// </summary>
        public static WalkArea.Rect AddReturnExit(WalkArea a, MapDef map, int returnMap)
        {
            if (a == null || map == null || returnMap <= 0 || a.Rects.Count == 0) return null;
            if (HasOriginalExit(a) || a.Rects.Any(r => r.ReturnExit)) return null;
            float x = map.SpawnX, z = map.SpawnZ;
            var home = a.Rects.FirstOrDefault(r => r.Code == 0 && r.Contains(x, z));
            if (home == null) return null;
            var e = new WalkArea.Rect
            {
                X0 = Math.Max(home.X0, x - HalfSize), X1 = Math.Min(home.X1, x + HalfSize),
                Z0 = Math.Max(home.Z0, z - HalfSize), Z1 = Math.Min(home.Z1, z + HalfSize),
                Code = ReturnCode(returnMap), RouteToMap = returnMap, Floor = home.Floor, ReturnExit = true,
            };
            a.Rects.Add(e);
            return e;
        }
    }
}
