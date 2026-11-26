using UnityEngine;

namespace GhostX.Client.View
{
    /// <summary>
    /// 월드 반투명 물체의 그리기 순서 (Renderer.sortingOrder) — 한 곳에서 정함.
    ///
    /// 왜: Unity 는 반투명 물체를 정렬할 때 sorting layer·order 를 **렌더 큐보다 먼저** 본다. 맵 판 스프라이트(png 바닥·배경·간판 판,
    /// Editor/MapAssembler)는 판끼리 깜빡이지 않게 sortingOrder = 원작 개체 번호(0~약 250)라, 정렬 0 인 다른 반투명 물체(이펙트·경험치 구슬·
    /// 출구 화살표·월드 글자)보다 나중에 그려져 그 위를 덮었다 (2026-11-27 "스킬 이펙트 하나도 안 나옴" — 던전 보스 방 바닥 판 yo_ground_01).
    ///
    /// 규칙 = 원작 그리기 순서 **맵 → 캐릭터 → 이펙트**. 캐릭터·몬스터·바닥 원판(GroundMarker)·드롭 상자는 불투명(GX_Toon, 깊이 씀)이라 정렬과 무관.
    ///   맵 판 스프라이트            0 ~ MapMax      (MapAssembler — 개체 번호. 이 범위를 넘으면 안 됨)
    ///   월드 표지 (출구 화살표·글자)  Marker        (맵 위, 이펙트 아래)
    ///   이펙트 (원작 pps·경험치 구슬)  Effect
    /// 같은 순서 값끼리는 렌더 큐(예: WorldText 외곽선 2999 → 본문 3000, 히트 이펙트 3020)와 거리로 정렬됨.
    /// **새로 만드는 반투명 월드 물체는 반드시 Apply 로 둘 중 하나를 넣을 것** (안 넣으면 정렬 0 = 맵 판에 덮임).
    /// </summary>
    public static class WorldDrawOrder
    {
        /// <summary>맵 판 스프라이트가 쓸 수 있는 최대 순서 (원작 맵 개체 수 최대 약 250 — raw/Map 전체 확인 2026-11-27)</summary>
        public const int MapMax = 9999;
        /// <summary>출구 화살표·포털 이름 같은 월드 표지</summary>
        public const int Marker = 20000;
        /// <summary>원작 이펙트(OriginalFx — 스킬·휘두름·히트·합체·레벨업·사망·몬스터 공격)·경험치 구슬</summary>
        public const int Effect = 30000;

        /// <summary>렌더러 하나에 순서 지정</summary>
        public static void Apply(Renderer r, int order)
        {
            if (r != null) r.sortingOrder = order;
        }

        /// <summary>자식까지 모든 렌더러에 순서 지정 (나중에 붙인 자식이 있으면 다시 부를 것)</summary>
        public static void Apply(GameObject go, int order)
        {
            if (go == null) return;
            foreach (var r in go.GetComponentsInChildren<Renderer>(true)) r.sortingOrder = order;
        }
    }
}
