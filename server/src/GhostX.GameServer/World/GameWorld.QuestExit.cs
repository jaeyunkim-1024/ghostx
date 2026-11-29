using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// 출구 없는 퀘스트 맵의 들어온 자리 「D 나간다」 출구 (QA 52, 2026-11-30 사용자 개선 — 원작과 다름, Shared Rules/QuestMapExitRules).
/// 1차 게임 맵 중 해당: 1008 창고(← 120 쇼핑타운 문 2001) · 1018 남겔고성3(← 231 남겔고성2). 들어가는 조건 · 달성 뒤 돌려보내기(GameWorld.QuestRoute)는 그대로,
/// 퀘스트 진행(처치 수)은 플레이어 기록이라 나갔다 들어와도 유지 · 필드 룸 몬스터는 상시 룸 그대로(새로 생기지 않음).
/// </summary>
public sealed partial class GameWorld
{
    /// <summary>생성자에서 (마을 · 필드 룸을 만든 뒤): 출구 없는 마을 · 필드 walk 에 돌아가는 출구를 붙임 — 클라 QuestReturnExit 과 같은 규칙</summary>
    void AddQuestReturnExits()
    {
        foreach (var room in _rooms.Values.Where(r => !r.IsInstance && IsSharedMap(r.Map.Kind)).OrderBy(r => r.MapId).ToList())
        {
            if (!_walk.TryGetValue(room.MapId, out var area) || QuestMapExitRules.HasOriginalExit(area)) continue;
            var back = QuestRouteReturnRoom(room.MapId);
            if (back == null) { _log.LogWarning("맵 {Map}: 출구가 없고 들어오는 원작 출구도 없어 돌아가는 출구를 못 붙임 (갇힘 방지 규칙으로 막힘)", room.MapId); continue; }
            var e = QuestMapExitRules.AddReturnExit(area, room.Map, back.MapId);
            if (e == null) { _log.LogError("맵 {Map}: 입장 위치 ({X}, {Z}) 가 걷는 칸 밖이라 돌아가는 출구를 못 붙임 — maps.csv spawn 확인", room.MapId, room.Map.SpawnX, room.Map.SpawnZ); continue; }
            _log.LogInformation("맵 {Map}: 출구 없는 퀘스트 맵 → 입장 위치에 돌아가는 출구 {Code} (→ {Back}) x {X0:F1}~{X1:F1} z {Z0:F1}~{Z1:F1} (QA 52)",
                room.MapId, e.Code, back.MapId, e.X0, e.X1, e.Z0, e.Z1);
        }
    }
}
