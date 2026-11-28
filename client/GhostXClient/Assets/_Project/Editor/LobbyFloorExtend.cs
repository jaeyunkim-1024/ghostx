using System;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace GhostX.EditorTools
{
    /// <summary>
    /// 캐릭터 선택 로비(원작 map_1) 바닥 확장 (CSEL 2026-11-28, 사용자 피드백: "접속 후 카메라가 멀어질 때 바닥이 끝나 빈 곳이 보인다").
    ///
    /// 원작 근거 (07-시작화면_진입흐름.md §8):
    /// - map_1.xml 의 바닥은 p_Ghostx_05 한 장뿐 (게임 좌표 x −3.93~3.37 · z −4.95~7.29, 높이 0.007~0.009, 그림 p_ghostx_08.png 아래 절반에 빛·그림자를 그려 넣은 한 장짜리).
    ///   주변 바닥·건물 조각은 원작 맵에 없다 → 같은 원작 모델을 거울로 이어 붙임 (새 모델링 없음).
    /// - 원작은 4:3 화면이고 물러나는 중에 마을로 겹쳐 바뀌어 끝이 안 보였음. 리메이크는 넓은 화면 + 씬 전환이라 물러난 끝(카메라 z 12.2,
    ///   높이 1.25, 수평, 세로 화각 60°)에서 화면 아래 끝이 바닥 z ≈ 10.0 에 닿고, 16:9 기준 앞 가장자리(z 7.29)에서 좌우 x −5.6~4.6,
    ///   건물 앞(z 5.9~6.1)에서 x −6.8~6.0 이 보임 → 앞쪽 2.7m 와 건물 앞 양옆이 비어 보였음.
    ///
    /// 방법: p_Ghostx_05 를 앞(+z)·왼쪽(+x)·오른쪽(−x)·앞 양 모서리로 거울 사본 5장. 거울이라 맞닿는 가장자리의 그림이 그대로 이어져 이음매가 없다
    ///   (그림을 반복하면 빛 웅덩이 가운데와 어두운 가장자리가 맞붙어 줄이 생김). 카메라·동작은 그대로.
    /// z-fighting 금지: 거울면을 원본 안쪽으로 Overlap 만큼 넣어 사본이 원본 밑으로 2×Overlap 들어가게 하고(틈 없음),
    ///   높이를 원본 0 · 앞 −2mm · 옆 −4mm · 모서리 −6mm 로 모두 다르게 둠 (겹치는 곳은 늘 MapZFight.Step 이상 떨어짐).
    ///   사본은 맵 루트 Models 아래 "9NN_" 이름이라 MapZFight.Report 검사에 들어감.
    /// </summary>
    public static class LobbyFloorExtend
    {
        /// <summary>원작 로비 바닥 개체 이름 (map_1.xml 5번째 개체, MapAssembler 가 "004_p_Ghostx_05" 로 만듦)</summary>
        public const string FloorObjectSuffix = "_p_Ghostx_05";
        /// <summary>거울면을 원본 가장자리에서 안쪽으로 넣는 거리 (m) — 사본이 원본 밑으로 이것의 2배 들어감</summary>
        const float Overlap = 0.03f;
        /// <summary>사본 이름 번호 (MapZFight 개체 번호, 원작 개체 0~11 과 안 겹침)</summary>
        const int FirstIndex = 901;

        /// <summary>
        /// 씬에 놓인 로비 맵 인스턴스(Models 그룹 포함)에 바닥 거울 사본을 붙임. 놓은 장수를 돌려줌 (실패 시 0 + Error 로그).
        /// </summary>
        public static int Apply(GameObject mapGo)
        {
            if (mapGo == null) { Debug.LogError("[GhostX] 로비 바닥 확장: 로비 맵이 없어 못 함 (메뉴 GhostX/Map/로비 조립 후 씬 만들기 다시)"); return 0; }
            var models = mapGo.transform.Find("Models");
            Transform floor = null;
            if (models != null)
                foreach (Transform t in models)
                    if (t.name.EndsWith(FloorObjectSuffix, StringComparison.OrdinalIgnoreCase)) { floor = t; break; }
            if (floor == null)
            {
                Debug.LogError($"[GhostX] 로비 바닥 확장: {mapGo.name} 의 Models 아래에 원작 바닥 '*{FloorObjectSuffix}' 이 없어 못 함 — 로비 맵을 다시 조립하세요 (메뉴 GhostX/Map/로비 조립)");
                return 0;
            }
            var rends = floor.GetComponentsInChildren<Renderer>(true);
            if (rends.Length == 0) { Debug.LogError($"[GhostX] 로비 바닥 확장: {floor.name} 에 렌더러가 없어 못 함"); return 0; }

            // 원본 바닥 범위 (Models 로컬 = 맵 로컬. 맵·Models 는 회전 없음)
            var wb = rends[0].bounds;
            for (int i = 1; i < rends.Length; i++) wb.Encapsulate(rends[i].bounds);
            var lo = models.InverseTransformPoint(wb.min);
            var hi = models.InverseTransformPoint(wb.max);
            float xMin = Mathf.Min(lo.x, hi.x) + Overlap, xMax = Mathf.Max(lo.x, hi.x) - Overlap;
            float zMax = Mathf.Max(lo.z, hi.z) - Overlap;
            float step = MapZFight.Step;

            // (이름, 거울면 x, 거울면 z, 높이) — 화면 왼쪽 = 게임 +x (카메라가 −z 를 봄)
            var plan = new (string name, float? mx, float? mz, float dy)[]
            {
                ("앞", null, zMax, -1f * step),
                ("왼쪽", xMax, null, -2f * step),
                ("오른쪽", xMin, null, -2f * step),
                ("앞왼쪽", xMax, zMax, -3f * step),
                ("앞오른쪽", xMin, zMax, -3f * step),
            };

            int made = 0;
            for (int i = 0; i < plan.Length; i++)
            {
                var p = plan[i];
                var mirror = new GameObject($"{FirstIndex + i}_바닥확장_{p.name} (원작 p_Ghostx_05 거울 사본)");
                mirror.transform.SetParent(models, false);
                mirror.transform.localPosition = new Vector3(p.mx.HasValue ? 2f * p.mx.Value : 0f, p.dy, p.mz.HasValue ? 2f * p.mz.Value : 0f);
                mirror.transform.localRotation = Quaternion.identity;
                mirror.transform.localScale = new Vector3(p.mx.HasValue ? -1f : 1f, 1f, p.mz.HasValue ? -1f : 1f);
                mirror.layer = mapGo.layer;

                var copy = Object.Instantiate(floor.gameObject, mirror.transform, false);
                copy.name = floor.name + " 사본";
                copy.transform.localPosition = floor.localPosition;
                copy.transform.localRotation = floor.localRotation;
                copy.transform.localScale = floor.localScale;
                // 보이기만 함: 걷는 바닥(Ground 층 콜라이더)·그림자 드리우기는 원본만
                foreach (var c in copy.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
                foreach (var t in copy.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = mapGo.layer;
                foreach (var r in copy.GetComponentsInChildren<Renderer>(true)) { r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = true; }
                made++;
            }
            Debug.Log($"[GhostX] 로비 바닥 확장: 원작 바닥 {floor.name} (x {lo.x:0.00}~{hi.x:0.00} · z {lo.z:0.00}~{hi.z:0.00}) 거울 사본 {made}장 — 물러난 카메라 끝 화면까지 바닥을 채움");
            return made;
        }
    }
}
