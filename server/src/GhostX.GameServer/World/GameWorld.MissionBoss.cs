using GhostX.Shared.Data;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// 다중 보스 미션 클리어 판정 (C4 2026-11-29, 메인 결정 5). 근거 01.Rebuild/03.원작_동작_분석/30-미션_진행.md §1 · C4 HANDOFF 절.
///  - 원작 미션 클리어 = 클리어 퀘스트(list_mission okquest) 완료 — 진행 안에 okquest 진행자가 있으면 보스 처치로는 클리어하지 않고 그 완료를 기다림
///    (MissionWaitsOkQuest · GameWorld.Quest.cs 완료 처리, 원작 규칙).
///  - okquest 진행자가 없으면(퀘스트 없이 들어온 던전 바로가기 · 다시 돌기 — 원작엔 없는 경우, 리메이크 규칙 · 추정): okquest 처치 목표(type 1 · 11)인 보스를
///    잡을 때 클리어 (원작 okquest 의 마지막 보스 — 미션 14 = 140055 플리전드, 15 = 151056 유클라이, 1001 = 모스키 …). 미션 14 아스타로 · 하이잭 형제,
///    15 첫 유클라이 같은 앞 보스로는 클리어하지 않음.
///  - okquest 처치 목표에 보스가 없거나(미션 1 · 5 · 11 · 17 · 18 · 1003) 그 보스가 조립된 미션 맵 배치(spawns.csv)에 없으면: 조립된 미션 맵에 배치된 보스 종류를
///    이 진행에서 전부 잡았을 때 클리어 (보스 배치도 없으면 예전처럼 그 보스 처치로).
/// 미션 밖 인스턴스(그냥 던전)는 예전 그대로 보스 처치 = 클리어.
/// </summary>
public sealed partial class GameWorld
{
    /// <summary>미션 진행 Id → 이 진행에서 잡은 보스 종류 (리메이크 몬스터 id)</summary>
    readonly Dictionary<long, HashSet<int>> _missionBossKills = new();

    /// <summary>KillMonster 가 보스 처치 때 부름 (GameWorld.Combat.cs)</summary>
    void OnBossKilled(Monster m)
    {
        var room = m.Room;
        if (MissionOf(room) is not { } run) { OnDungeonCleared(room); return; }
        if (run.Over) return;
        NoticeRoomBossDown(room);   // 이 방 보스가 다 쓰러지면 방 안에 보스 처치 알림 — 중간 보스 방 장면 (GameWorld.Scene.cs, QA-40)
        if (!_missionBossKills.TryGetValue(run.Id, out var kills)) _missionBossKills[run.Id] = kills = new HashSet<int>();
        kills.Add(m.Def.Id);
        if (MissionWaitsOkQuest(room)) return;   // 클리어 퀘스트 완료가 클리어 (원작)
        if (MissionBossClears(run, m.Def, kills, out var why))
        {
            _missionBossKills.Remove(run.Id);
            OnDungeonCleared(room);
        }
        else _log.LogInformation("미션 {Mission} 보스 {Boss}({Id}) 처치 — 아직 클리어 아님: {Why}", run.Def.Id, m.Def.Name, m.Def.Id, why);
    }

    /// <summary>
    /// 퀘스트 포기 뒤 (GameWorld.Quest.cs OnQuestGiveUp). 사용자 결정(12-01, 피드백 #32): 원작은 실패 시에만 → 언제든 포기 가능 — 그래서 진행 · 달성 중인
    /// 클리어 퀘스트(okquest)도 미션 안에서 포기될 수 있음. 보스는 이미 잡았는데 그 완료를 기다리던 진행(OnBossKilled 의 MissionWaitsOkQuest)이 멈추지 않게,
    /// 남은 okquest 진행자가 없으면 이 진행에서 잡은 보스로 보스 처치 클리어를 다시 판정 (okquest 없는 진행과 같은 규칙).
    /// </summary>
    void RecheckMissionClearAfterGiveUp(Room room, int questId)
    {
        if (MissionOf(room) is not { } run || run.Over || run.Def.OkQuest != questId) return;
        if (MissionWaitsOkQuest(room)) return;   // 다른 파티원이 아직 클리어 퀘스트 진행 중 → 그 완료가 클리어
        if (!_missionBossKills.TryGetValue(run.Id, out var kills) || kills.Count == 0) return;   // 아직 보스 처치 전 → 앞으로 보스 처치로 클리어
        foreach (var id in kills)
        {
            if (!_data.Monsters.TryGetValue(id, out var boss)) { _log.LogError("미션 {Mission} 잡은 보스 {Id} 가 monsters 에 없음 — 포기 뒤 클리어 판정에서 뺌", run.Def.Id, id); continue; }
            if (!MissionBossClears(run, boss, kills, out _)) continue;
            _log.LogInformation("미션 {Mission} 클리어 퀘스트 {Quest} 포기 — 진행자가 없어 이미 잡은 보스 {Boss}({Id}) 로 클리어", run.Def.Id, questId, boss.Name, id);
            _missionBossKills.Remove(run.Id);
            OnDungeonCleared(room);
            return;
        }
        _log.LogInformation("미션 {Mission} 클리어 퀘스트 {Quest} 포기 — 진행자 없음, 남은 보스를 잡으면 클리어", run.Def.Id, questId);
    }

    /// <summary>okquest 진행자가 없을 때 이 보스 처치로 미션을 클리어할지 (요약은 위 클래스 설명)</summary>
    bool MissionBossClears(MissionRun run, MonsterDef boss, HashSet<int> kills, out string why)
    {
        why = "";
        // 조립된 미션 맵에 배치된 보스 종류
        var placed = new HashSet<int>();
        foreach (var mm in run.Def.Maps)
            if (_data.Maps.TryGetValue(mm.MapId, out var map))
                foreach (var s in map.Spawns)
                    if (_data.Monsters.TryGetValue(s.MonsterId, out var md) && md.Boss) placed.Add(md.Id);

        if (run.Def.OkQuest != 0 && _data.Quests.TryGetValue(run.Def.OkQuest, out var ok))
        {
            var targets = ok.Objectives.Where(o => o.Type == 1 || o.Type == 11).Select(o => o.Code).ToList();
            // okquest 처치 목표 중 조립된 맵에 배치된 보스
            var bossTargets = placed.Where(id => targets.Any(c => QuestRules.MonsterMatches(ok, c, _data.Monsters[id]))).ToList();
            if (bossTargets.Count > 0)
            {
                if (targets.Any(c => QuestRules.MonsterMatches(ok, c, boss))) return true;
                why = $"클리어 퀘스트 {ok.Id} 의 보스({string.Join(", ", bossTargets.Select(id => _data.Monsters[id].Name))})를 잡아야 함";
                return false;
            }
        }
        if (placed.Count == 0) return true;
        var left = placed.Where(id => !kills.Contains(id)).ToList();
        if (left.Count == 0) return true;
        why = $"남은 보스 {string.Join(", ", left.Select(id => _data.Monsters[id].Name))}";
        return false;
    }
}
