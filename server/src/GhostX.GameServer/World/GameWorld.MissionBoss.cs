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
///  - 이슈 #32 (사용자 확정 12-02, 원작에 가깝게): okquest 처치 목표에 보스가 없는 미션(1 · 5 · 11 · 17 · 18 · 1003)은 보스 처치로 클리어하지 않음 —
///    미션 11 첫 진행에서 224 · 226 으로 망령 뮈르를 잡을 때마다 가짜 클리어가 나던 것. 클리어 = okquest 완료, 진행 안 전원이 이미 클리어한 다시 돌기면
///    okquest 목표(미션 11 = 230 옥상 망령 12 + 12)를 진행 안 처치 합으로 다 잡았을 때 (MissionReplayClearCheck).
///  - okquest 보스 목표가 아직 조립 안 된 맵에만 있거나 okquest 가 없으면(2차 미조립 미션): 조립된 미션 맵에 배치된 보스 종류를
///    이 진행에서 전부 잡았을 때 클리어 (보스 배치도 없으면 예전처럼 그 보스 처치로).
/// 판정 규칙 = Shared MissionClearRules (테스트 Issue32MissionClearTests).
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
        if (MissionFirstRunner(run) is { } first)
        {
            _log.LogInformation("미션 {Mission} 보스 {Boss}({Id}) 처치 — {Name} 이(가) 아직 이 미션을 클리어하지 않아(첫 진행) 보스 처치로는 클리어하지 않음, 클리어 퀘스트 {Quest} 완료가 클리어 (#50)",
                run.Def.Id, m.Def.Name, m.Def.Id, first, run.Def.OkQuest);
            return;
        }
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
        if (MissionFirstRunner(run) is { } first)
        {
            _log.LogInformation("미션 {Mission} 클리어 퀘스트 {Quest} 포기 — {Name} 이(가) 첫 진행이라 보스 처치로는 클리어하지 않음 (다시 받아 완료하면 클리어, #50)", run.Def.Id, questId, first);
            return;
        }
        if (MissionClearRules.ModeOf(_data, run.Def) == MissionBossClearMode.OkQuestOnly)   // 이슈 #32: 보스 처치는 클리어가 아님 → 다시 돌기 목표만 다시 판정
        {
            _log.LogInformation("미션 {Mission} 클리어 퀘스트 {Quest} 포기 — 진행자 없음, 보스 처치로는 클리어하지 않음 (다시 받아 완료하거나, 전원 클리어한 다시 돌기면 그 목표 처치)", run.Def.Id, questId);
            MissionReplayClearCheck(run, room);
            return;
        }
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

    /// <summary>
    /// GitHub #50 (2026-12-03, 원작 클리어 = 클리어 퀘스트 완료 — 30-미션_진행.md §1): 클리어 퀘스트가 있는 미션에서 진행 안(퀘스트 기록 읽은 사람)에
    /// 이 미션을 아직 클리어하지 않은 사람이 있으면 그 이름 — 보스 처치로 클리어하지 않음(이야기 도중 보스를 먼저 잡아 남은 이야기를 건너뛰던 것).
    /// 전원 클리어한 다시 돌기 · 클리어 퀘스트 없는 미션은 null (예전 보스 처치 규칙 그대로)
    /// </summary>
    string? MissionFirstRunner(MissionRun run)
    {
        if (run.Def.OkQuest == 0 || !_data.Quests.ContainsKey(run.Def.OkQuest)) return null;
        var first = run.Rooms.Values.SelectMany(r => r.Players).FirstOrDefault(x => x.Quests.Loaded && !MissionFlowRules.Cleared(run.Def, x.Quests));
        return first?.Name;
    }

    /// <summary>okquest 진행자가 없을 때 이 보스 처치로 미션을 클리어할지 (Shared MissionClearRules.BossKillClears — 요약은 위 클래스 설명)</summary>
    bool MissionBossClears(MissionRun run, MonsterDef boss, HashSet<int> kills, out string why) =>
        MissionClearRules.BossKillClears(_data, run.Def, boss, kills, out why);

    // ------------------------------------------------------------------ 이슈 #32: 클리어 퀘스트 목표에 보스가 없는 미션의 다시 돌기 클리어

    /// <summary>미션 → 다시 돌기 클리어 목표 (데이터에서 한 번 만듦)</summary>
    readonly Dictionary<int, List<MissionClearRules.ClearTarget>> _replayClearTargets = new();
    /// <summary>다시 돌기 클리어 목표를 채울 수 없다고 이미 Error 로그를 남긴 미션 (같은 줄 반복 금지)</summary>
    readonly HashSet<int> _replayClearBroken = new();

    /// <summary>
    /// MissionOnKill 이 부름 (처치마다, 보스 판정보다 먼저). 보스 처치가 클리어가 아닌 미션(OkQuestOnly — 미션 1 · 5 · 11 · 17 · 18 · 1003)을
    /// 진행 안 전원이 이미 클리어한 채(다시 돌기) 돌고, 클리어 퀘스트 진행자가 없으면: 클리어 퀘스트 목표(미션 11 = 230 검은 망령 12 · 잿빛 망령 12)를
    /// 진행 안 처치 합으로 다 채웠을 때 클리어 (클리어 퀘스트 완료와 같은 흐름 = OnMissionCleared). 아직 안 깬 사람이 있으면 그 사람의 클리어 퀘스트 완료가 클리어
    /// </summary>
    void MissionReplayClearCheck(MissionRun run, Room room)
    {
        if (run.Over || MissionClearRules.ModeOf(_data, run.Def) != MissionBossClearMode.OkQuestOnly) return;
        var all = run.Rooms.Values.SelectMany(r => r.Players).ToList();
        if (all.Count == 0 || !all.All(x => x.Quests.Loaded && MissionFlowRules.Cleared(run.Def, x.Quests))) return;
        if (MissionWaitsOkQuest(room)) return;   // 다시 받은 클리어 퀘스트를 진행 중이면 그 완료가 클리어
        if (!_replayClearTargets.TryGetValue(run.Def.Id, out var targets))
            _replayClearTargets[run.Def.Id] = targets = MissionClearRules.ReplayClearTargets(_data, run.Def);
        if (targets.Count == 0 || targets.Any(t => t.Map == 0 && t.Monsters is { Count: 0 }))
        {
            if (_replayClearBroken.Add(run.Def.Id))
                _log.LogError("미션 {Mission} 다시 돌기 클리어 목표를 채울 수 없음: 클리어 퀘스트 {Quest} 처치 목표가 없거나 대상 몬스터가 몬스터 표에 없음 — 다시 돌기는 클리어 퀘스트를 다시 받아 완료해야 클리어",
                    run.Def.Id, run.Def.OkQuest);
            return;
        }
        var kills = ReplayStateOf(run).Kills;
        if (!MissionClearRules.ReplayClearDone(targets, kills)) return;
        _log.LogInformation("미션 {Mission} 진행 {Run} 다시 돌기(전원 클리어한 미션): 클리어 퀘스트 {Quest} 목표({Goal}) 처치 완료 → 클리어 (이슈 #32)",
            run.Def.Id, run.Id, run.Def.OkQuest, string.Join(", ", targets.Select(t => $"{MissionClearRules.TargetCount(t, kills)}/{t.Count}")));
        OnMissionCleared(room);
    }
}
