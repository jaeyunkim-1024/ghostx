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
    ///   233325 제한시설 es111 (배우 몹 없음) ← QuestRooms (GitHub #55 추천안, 12-05 — 퀘스트 661 처치 목표를 그 방에서 채운 때) ·
    ///   10081915 적혼의 관문 es77 (배우 몹이 다시 나옴) ← QuestRooms 퀘스트 365 (12-05 사용자 결정) — 365 는 클리어 퀘스트 364 완료 뒤에만 받아져 늘 「이미 클리어한 미션」
    ///     진행이라 12-03 규칙(클리어한 미션은 보스 처치 장면 생략)의 예외로 둠 = AlwaysPlayRooms (원작처럼 틂) ·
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

        /// <summary>
        /// 미션 방 번호 → 그 방 처치 목표(type 6 = 그 맵 몬스터 처치)를 그 방에서 채우면 방 보스 처치 알림을 보낼 퀘스트 (GitHub #55, 12-05 추천안).
        /// 원작 서버가 0x58a(0) 을 보낸 때는 클라 자료에 없음(추정) — 장면 대사 · 퀘스트 흐름으로 가장 가까운 때. 같은 방 미션퀘 710 (캐체트 20) 로는 안 틂 (이야기 순서)
        /// </summary>
        public static readonly IReadOnlyDictionary<int, int> QuestRooms = new Dictionary<int, int>
        {
            [233325] = 661,   // es111 제니아 「나 안 꺼내줄거야?」 — 퀘스트 661 「여자 목소리?」 제한 시설 요괴 30 정리 (클리어 퀘스트 667 보다 앞)
            [10081915] = 365, // es77 — 퀘스트 365 「적혼의 관문」 (선행 364 · 적혼의 관문 요괴 50 처리 · finish_auto · 반복 불가). 12-05 사용자 결정 (#55)
        };

        /// <summary>
        /// 12-03 「클리어한 미션 재진입 시 보스 처치 장면 생략」(클라 TownController.Mission OnMissionBossCleared)의 예외 방 — 이미 클리어한 미션이어도 원작처럼 보스 처치 장면을 틂
        /// (GitHub #55, 12-05 사용자 결정). 10081915 es77: 중국판 hmzy.exe 0x57374f~0x573861 은 조건 없이 es77 을 틀고, 알림 계기인 퀘스트 365 는 미션 1008 클리어 퀘스트 364 뒤에만 받아져
        /// 생략 규칙대로면 절대 안 나옴. 365 는 반복 불가라 장면은 캐릭터당 한 번
        /// </summary>
        public static readonly HashSet<int> AlwaysPlayRooms = new HashSet<int> { 10081915 };

        /// <summary>이 방의 보스 처치 장면은 이미 클리어한 미션이어도 틂 (AlwaysPlayRooms)</summary>
        public static bool AlwaysPlaysScene(int mapId) => AlwaysPlayRooms.Contains(mapId);

        /// <summary>이 방에서 이 퀘스트가 달성되면 방 보스 처치 알림인지 (QuestRooms)</summary>
        public static bool IsQuestNotice(int mapId, int questId) => QuestRooms.TryGetValue(mapId, out var q) && q == questId;

        /// <summary>그 방에서 「보스 처치 알림」을 판정할 몬스터인지 — boss = 1 이거나 그 방 장면 배우 몹</summary>
        public static bool IsTarget(int mapId, int monsterId, bool boss)
        {
            if (boss) return true;
            return SceneActorMobs.TryGetValue(mapId, out var ids) && System.Array.IndexOf(ids, monsterId) >= 0;
        }
    }
}
