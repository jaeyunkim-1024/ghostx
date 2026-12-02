using System.Collections.Generic;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 미션 방 「보스 처치 알림」(S2C_DungeonClear — 원작 미션 끝 알림 0x58a(0) 자리) 대상 몬스터 (GitHub #54, 2026-12-03).
    /// 원작: 서버가 0x58a(0) 을 보내면 클라가 지금 맵 번호로 보스 처치 장면을 고름 (중국판 exe 0x594230 → 0x5735b0, tools/data/gen_quest_fx.py BOSS_CLEAR_SCENES).
    /// 리메이크 서버(GameWorld.Scene NoticeRoomBossDown)는 그 방의 boss = 1 몬스터가 다 쓰러질 때 알림 — 원작 보스 처치 장면이 있는데 boss = 1 몬스터가 없는 방은
    /// 알림이 안 가 장면이 안 나왔음. 그런 방은 **장면 배우 몹**(event_scene_actors MOBINFO 모델 = 그 방 배치 몬스터)이 다 쓰러질 때 알림.
    /// 몬스터 능력치 · boss 표시 · 클리어 판정(MissionClearRules)은 그대로 (boss = 1 로 바꾸면 보스 배율 · 다시 나옴 · 클리어 판정까지 바뀜).
    /// 전수 (보스 처치 장면 23 방 — 01.Rebuild/00.설계/미션1-20_검수.md · HANDOFF 12-03 #52~#54 절): boss = 1 이 없는 방 =
    ///   180225 고성입구 es89 (수호의 수레바퀴 180118, 다시 안 나옴) ← 이 표 ·
    ///   233325 제한시설 es111 (배우 몹 없음) · 10081915 적혼의 관문 es77 (배우 몹이 다시 나옴) = 원작 서버가 보낸 때를 몰라 미정 → GitHub #55 (추천 = 퀘스트 661 · 365 달성 때) ·
    ///   1001 es31 = 리메이크 1001 은 필드 맵(미션 방 아님).
    /// 표 검사: GhostX.Shared.Tests Issue52To54Tests (조립된 미션 방의 보스 처치 장면마다 알림 대상이 있는지) · gen_quest_fx.py (같은 계산을 생성 때 출력).
    /// </summary>
    public static class RoomBossNoticeRules
    {
        /// <summary>미션 방 번호 → boss = 1 이 아닌데 알림 대상인 몬스터 (장면 배우 몹)</summary>
        public static readonly IReadOnlyDictionary<int, int[]> SceneActorMobs = new Dictionary<int, int[]>
        {
            { 180225, new[] { 180118 } },   // es89 배우 m00118 = 수호의 수레바퀴 (spawns 18022501, 다시 안 나옴) — 퀘스트 451 「요괴들도 버프를??」
        };

        /// <summary>그 방에서 「보스 처치 알림」을 판정할 몬스터인지 — boss = 1 이거나 그 방 장면 배우 몹</summary>
        public static bool IsTarget(int mapId, int monsterId, bool boss)
        {
            if (boss) return true;
            return SceneActorMobs.TryGetValue(mapId, out var ids) && System.Array.IndexOf(ids, monsterId) >= 0;
        }
    }
}
