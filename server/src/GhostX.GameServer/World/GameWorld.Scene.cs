using Dapper;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// QA-40 (2026-11-30): 이벤트 장면 본 기록 · 미션 방 보스 처치 알림. 근거 01.Rebuild/00.설계/QA_3-1/이벤트장면_원작대조.md §6
///  - 원작은 서버가 장면 번호를 보내 틀던 장면이 86개 있음(중국판 exe 0x591dd5). 원작 서버 규칙이 없어 리메이크는 장면마다 무대 방에 처음 들어갈 때 틀고
///    (클라 data/quest_fx_scenes.csv when enter) 캐릭터마다 한 번 → 본 장면을 character_scene(마이그레이션 027)에 남기고 접속 때 S2C_SceneSeenList.
///  - 원작 보스 처치 장면(0x5735b0)은 미션 끝 알림 0x58a(0) 때 지금 방 번호로 고름. 리메이크 서버는 미션이 클리어될 때만 S2C_DungeonClear 를 보내서
///    중간 보스 방(예 290230 · 290247)과 클리어 퀘스트를 기다리는 미션의 보스 방에서는 장면이 안 나왔음 → 미션 방 보스가 다 쓰러지면 그 방에 한 번 알림.
/// </summary>
public sealed partial class GameWorld
{
    /// <summary>캐릭터 → 본 장면 (재접속 · 중복 접속 이어받기에도 그대로)</summary>
    readonly Dictionary<long, HashSet<int>> _seenScenes = new();
    /// <summary>보스 처치 알림을 이미 보낸 미션 방 (인스턴스 Id)</summary>
    readonly HashSet<long> _roomBossNoticed = new();

    void SceneOnJoin(Player p)
    {
        if (_seenScenes.TryGetValue(p.CharId, out var have)) { SendSeenScenes(p, have); return; }
        var charId = p.CharId;
        RunDb(p, "본 장면 읽기", async (c, tx) =>
            (object?)(await c.QueryAsync<int>("SELECT scene_id FROM character_scene WHERE char_id = @charId", new { charId }, tx)).ToList(),
        (ok, res) =>
        {
            if (!_players.TryGetValue(charId, out var cur) || cur != p) return;
            if (!ok) { _log.LogError("본 장면 기록 읽기 실패: {Name} (캐릭터 {Char}) — 한 번만 트는 장면이 다시 나올 수 있음", p.Name, charId); return; }
            var set = new HashSet<int>((List<int>)res!);
            _seenScenes[charId] = set;
            SendSeenScenes(p, set);
        });
    }

    static void SendSeenScenes(Player p, HashSet<int> set) =>
        p.Session.Send(new S2C_SceneSeenList { Scenes = set.OrderBy(x => x).ToList() });

    void OnSceneSeen(Player p, C2S_SceneSeen m)
    {
        if (m.SceneId <= 0 || m.SceneId > 100000) { _log.LogWarning("본 장면 알림 거절: 장면 번호 {Scene} 범위 밖 ({Name})", m.SceneId, p.Name); return; }
        if (!_seenScenes.TryGetValue(p.CharId, out var set)) _seenScenes[p.CharId] = set = new HashSet<int>();
        if (!set.Add(m.SceneId)) return;
        var charId = p.CharId; int scene = m.SceneId;
        RunDb(p, "본 장면 저장", async (c, tx) =>
        {
            await c.ExecuteAsync("INSERT IGNORE INTO character_scene (char_id, scene_id) VALUES (@charId, @scene)", new { charId, scene }, tx);
            return null;
        },
        (ok, _) => { if (!ok) _log.LogError("본 장면 저장 실패: 캐릭터 {Char} 장면 {Scene} — 다음 접속 때 다시 나올 수 있음", charId, scene); });
    }

    /// <summary>
    /// OnBossKilled(미션 방) · 장면 배우 몹 처치(OnSceneActorKilled)가 부름: 이 방 알림 대상(boss = 1 · Shared RoomBossNoticeRules 장면 배우 몹)이 모두 쓰러졌으면
    /// 방 안 모두에게 S2C_DungeonClear 한 번 (원작 0x58a(0) 자리 — 클라가 보스 처치 장면을 고름, 이미 클리어한 미션이면 클라가 생략 — TownController.Mission)
    /// </summary>
    void NoticeRoomBossDown(Room room)
    {
        if (!room.IsInstance || room.Cleared || _roomBossNoticed.Contains(room.InstanceId)) return;
        if (room.Monsters.Any(x => RoomBossNoticeRules.IsTarget(room.MapId, x.Def.Id, x.Def.Boss) && x.AiPhase != Monster.Phase.Dead)) return;
        _roomBossNoticed.Add(room.InstanceId);
        SceneGrantRoom(room, "방 보스 처치");   // 보스 처치 장면 보호 (GameWorld.SafeState.cs)
        room.Broadcast(new S2C_DungeonClear
        {
            MapId = room.MapId, InstanceId = room.InstanceId,
            ElapsedSeconds = (int)(DateTime.UtcNow - room.CreatedAt).TotalSeconds,
        });
    }

    /// <summary>
    /// KillMonster 가 boss = 1 아닌 몬스터 처치 때 부름 (#54, 12-03): 원작 보스 처치 장면이 있는데 boss = 1 몬스터가 없는 미션 방의 장면 배우 몹
    /// (180225 수호의 수레바퀴 → es89) 이면 방 보스 처치 알림. 미션 진행 · 클리어 판정은 건드리지 않음 (미션 18 = 클리어 퀘스트 완료로 클리어)
    /// </summary>
    void OnSceneActorKilled(Monster m)
    {
        var room = m.Room;
        if (!RoomBossNoticeRules.IsTarget(room.MapId, m.Def.Id, false)) return;
        if (MissionOf(room) is not { } run || run.Over) return;
        _log.LogInformation("미션 {Mission} 방 {Map}: 장면 배우 몹 {Name}({Id}) 처치 — 원작 보스 처치 장면 방이라 방 보스 처치 알림 판정 (#54)", run.Def.Id, room.MapId, m.Def.Name, m.Def.Id);
        NoticeRoomBossDown(room);
    }

    /// <summary>
    /// QuestOnKill 이 그 방 처치 목표(type 6)를 채워 퀘스트가 달성됐을 때 부름 (GitHub #55, 12-05 추천안): 원작 보스 처치 장면이 있는데 boss = 1 · 장면 배우 몹이 없는 방
    /// (233325 제한시설 es111 ← 퀘스트 661)이면 방 보스 처치 알림. 진행 · 클리어 판정은 건드리지 않음. 이미 클리어한 미션이면 클라가 장면 생략 (3dbdc37)
    /// </summary>
    void OnSceneQuestAchieved(Room room, GhostX.Shared.Data.QuestDef q)
    {
        if (!RoomBossNoticeRules.IsQuestNotice(room.MapId, q.Id)) return;
        if (MissionOf(room) is not { } run || run.Over) return;
        _log.LogInformation("미션 {Mission} 방 {Map}: 퀘스트 {Quest} {Title} 달성 — 원작 보스 처치 장면 방이라 방 보스 처치 알림 판정 (#55)", run.Def.Id, room.MapId, q.Id, q.Title);
        NoticeRoomBossDown(room);
    }

    /// <summary>OnDungeonCleared 가 부름: 이 방에 보스 처치 알림을 이미 보냈으면 true (기록은 지움 — 인스턴스가 끝나면 다시 안 씀)</summary>
    bool RoomBossNoticed(Room room) => _roomBossNoticed.Remove(room.InstanceId);
}
