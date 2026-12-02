using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// 이슈 #33 (사용자 확정 12-02, 게시판 #64): 미션 9 「만월」 보스 방 1005 헬기착륙장에서 펜리를 잡자마자 클리어 → 입력 잠금 → 자동 퇴장이라
/// 「난전 속의 분석」(204) 조사 지점(펜리 뒤 약 10m, D 조사 5초)을 조사할 기회가 없었음. 원작은 클리어 뒤에도 방에 남아 있었음(30-미션_진행.md §5 —
/// 자동 퇴장은 11-30 리메이크 결정).
/// 규칙: 클리어 확정(OnMissionCleared) 때 그 사람 지금 방에 그 사람의 끝나지 않은 조사 목표(type 4 · 조사 지점 맵 = 그 방 — Shared MissionClearRules.PendingInvestigation)가
/// 있으면 그 사람만 결과 창(S2C_MissionResult) · 입력 잠금(Player.MissionLeaving) · 자동 퇴장(클라 결과 흐름 · 서버 120초 보증)을 미룸. 다른 사람은 그대로.
/// 조사를 끝내면(또는 그 퀘스트를 포기 · 그 방을 떠나면) 원래 흐름 그대로: 기록 저장 → 결과 창 → 랭킹2 → 클리어 장면 → 자동 퇴장.
/// ESC 나가기는 그대로(클라는 결과를 못 받아 포기 확인을 물음 — 서버는 클리어한 진행이라 귀환 맵으로, 기록 · 결과 EXP 는 저장하고 결과 창만 안 보냄).
/// 접속 끊김도 같음(나갈 맵은 클리어 때 이미 저장). 프로토콜 변경 없음 — 결과를 보내는 때만 늦춤.
/// </summary>
public sealed partial class GameWorld
{
    sealed class MissionClearDefer
    {
        public MissionRun Run = null!;
        public S2C_MissionResult Result = null!;
        public long Exp;
        public int Quest;
    }

    /// <summary>캐릭터 → 조사 때문에 결과 · 자동 퇴장을 미룬 클리어</summary>
    readonly Dictionary<long, MissionClearDefer> _missionClearDefers = new();

    /// <summary>지금 방에 끝나지 않은 조사 목표가 있는 진행 중 퀘스트 (0 = 없음)</summary>
    int MissionClearDeferQuest(Player p) =>
        !p.Quests.Loaded ? 0 : MissionClearRules.PendingInvestigation(_data, p.Room.MapId, p.Quests.Active.Values.Select(e => (e.QuestId, e.State, e.Counts)));

    /// <summary>OnMissionCleared 가 부름: 이 사람 결과를 미룸 (잠금 · 자동 퇴장 없음)</summary>
    void MissionClearDeferStart(Player p, MissionRun run, S2C_MissionResult res, long exp, int quest)
    {
        _missionClearDefers[p.CharId] = new MissionClearDefer { Run = run, Result = res, Exp = exp, Quest = quest };
        _log.LogInformation("미션 {Mission} 진행 {Run} 클리어: {Name} 은 이 방 {Map} 에 끝나지 않은 조사 목표(퀘스트 {Quest} {Title})가 있어 조사를 끝낼 때까지 결과 · 입력 잠금 · 자동 퇴장을 미룸 (이슈 #33)",
            run.Def.Id, run.Id, p.Name, p.Room.MapId, quest, _data.Quests.TryGetValue(quest, out var q) ? q.Title : "");
    }

    /// <summary>퀘스트 진행이 바뀐 뒤(AddQuestCount · 포기) · 미션 안 방 이동 뒤 부름: 더 미룰 조사가 없으면 원래 클리어 흐름(결과 → 자동 퇴장)</summary>
    void MissionClearDeferCheck(Player p)
    {
        if (!_missionClearDefers.TryGetValue(p.CharId, out var df)) return;
        if (MissionOf(p.Room) != df.Run) return;   // 이미 진행 밖 — 나갈 때 MissionClearDeferOnLeave 가 처리
        int left = MissionClearDeferQuest(p);
        if (left != 0) { df.Quest = left; return; }
        _missionClearDefers.Remove(p.CharId);
        _log.LogInformation("미션 {Mission} 진행 {Run}: {Name} 조사 끝 (퀘스트 {Quest}) → 미루던 결과 · 자동 퇴장 진행", df.Run.Def.Id, df.Run.Id, p.Name, df.Quest);
        p.MissionLeaving = true;   // 클리어 확정 ~ 미션 밖 도착까지 잠금 (사용자 결정 2026-11-30)
        SaveMissionRecord(p, df.Result, df.Exp);
        if (df.Result.Kind == MissionRules.Perfect) GrantMissionPerfectTitle(p, df.Run.Def);
        ScheduleMissionAutoLeave(df.Run, new List<Player> { p });
    }

    /// <summary>MissionOnLeave 가 부름 (미션 밖으로 나감 · 끊김, 진행 안 방 이동은 아님): 미루던 결과가 있으면 기록 · 결과 EXP 만 저장 (결과 창은 안 보냄)</summary>
    void MissionClearDeferOnLeave(Player p, MissionRun run)
    {
        if (!_missionClearDefers.TryGetValue(p.CharId, out var df) || df.Run != run) return;
        _missionClearDefers.Remove(p.CharId);
        _log.LogInformation("미션 {Mission} 진행 {Run}: {Name} 조사(퀘스트 {Quest}) 전에 미션을 나감 · 끊김 — 클리어 기록만 저장", run.Def.Id, run.Id, p.Name, df.Quest);
        SaveMissionRecord(p, df.Result, df.Exp, sendResult: false);
        if (df.Result.Kind == MissionRules.Perfect) GrantMissionPerfectTitle(p, run.Def);
    }

    /// <summary>진행이 끝날 때(OnMissionRoomDestroyed) 남은 미룸 — 정상이면 없음. 남았으면 기록을 잃지 않게 저장하고 Error</summary>
    void MissionClearDeferDrop(MissionRun run)
    {
        foreach (var (id, df) in _missionClearDefers.Where(kv => kv.Value.Run == run).ToList())
        {
            _missionClearDefers.Remove(id);
            if (_players.TryGetValue(id, out var p))
            {
                _log.LogError("미션 {Mission} 진행 {Run} 이 끝났는데 캐릭터 {Char} 의 미룬 클리어 결과가 남음 — 기록만 저장", run.Def.Id, run.Id, id);
                SaveMissionRecord(p, df.Result, df.Exp, sendResult: false);
            }
            else _log.LogError("미션 {Mission} 진행 {Run} 이 끝났는데 접속 없는 캐릭터 {Char} 의 미룬 클리어 결과가 남음 — 기록 저장 못 함", run.Def.Id, run.Id, id);
        }
    }
}
