using GhostX.Shared.Data;
using GhostX.Shared.Rules;
using UnityEngine;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 출구 없는 퀘스트 맵의 들어온 자리 「D 나간다」 출구 — 클라 쪽 (QA 52, 2026-11-30 사용자 개선, 서버 GameWorld.QuestExit 과 같은 Shared QuestMapExitRules).
    /// 돌아갈 맵 = 이 맵으로 오는 원작 route(map_routes.csv)가 있는 마을 · 필드 중 번호 작은 것 (서버 QuestRouteReturnRoom 과 같은 고르기).
    /// MapWalkArea.Shared 가 공용 판정 객체를 만들 때 한 번 부름 → 출구 안내(TownController.Exits) · D 출구 요청이 원작 출구와 같은 길을 탐.
    /// </summary>
    public static class QuestReturnExit
    {
        public static void Apply(WalkArea a)
        {
            var d = ClientData.Data;
            if (a == null || d == null || !d.Maps.TryGetValue(a.MapId, out var map) || (map.Kind != MapKind.Town && map.Kind != MapKind.Field)) return;
            if (QuestMapExitRules.HasOriginalExit(a)) return;
            int back = PortalMarkers.RouteFrom(a.MapId);
            if (back <= 0) { Debug.LogWarning($"[GhostX] 맵 {a.MapId}: 출구가 없고 들어오는 원작 출구도 없어 돌아가는 출구를 못 붙임"); return; }
            var e = QuestMapExitRules.AddReturnExit(a, map, back);
            if (e == null) { Debug.LogError($"[GhostX] 맵 {a.MapId}: 입장 위치 ({map.SpawnX:0.0}, {map.SpawnZ:0.0}) 가 걷는 칸 밖이라 돌아가는 출구를 못 붙임 — maps.csv spawn 확인"); return; }
            Debug.Log($"[GhostX] 맵 {a.MapId}: 출구 없는 퀘스트 맵 → 들어온 자리에 「D 나간다」 출구 {e.Code} (→ 맵 {back}) — 원작에 없는 사용자 개선 (QA 52)");
        }
    }
}
