using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// 미션 상세창 [BOSS] (2026-12-03 사용자 요청 — 원작에 없는 리메이크 개선, 30-미션_진행.md · 23-원작_UI_창.md §4-1 기록).
/// 이미 클리어한 미션을 다시 돌기로 들어가되 시작 방 대신 보스 방부터 (C2S_MissionStart.Boss — 프로토콜 40). 판정 · 보스 방 = Shared MissionBossEntryRules.
///  - 입장 조건: [시작]과 같은 검사(콘텐츠 단계 · limit 퀘스트 · 레벨 — OnMissionStart) + 들어갈 사람 모두 클리어(다시 돌기 판정 MissionFlowRules.Cleared = 클리어 퀘스트 완료).
///  - 입장 자리: 보통 진행에서 그 방에 들어올 때 서는 문 (없으면 maps.csv 입장 위치) — MissionBossEntryRules.Arrival.
///  - 그 뒤는 다시 돌기 그대로: 보스 처치 클리어(MissionClearRules) · 보스 드랍 · 능력치 제한(#16) · 퀘스트 처치 목표 · 다시 돌기 이동/안내(#38 · #49).
///  - 결과: 점수 0 · 퍼펙트 없음(Complete), character_mission(점수 · 퍼펙트 · High Score · 랭킹 · 클리어 수)에 저장 안 함 (S2C_MissionResult.NoRecord). 결과 EXP 는 반복 클리어와 같이 0.
/// </summary>
public sealed partial class GameWorld
{
    /// <summary>서버 시작 때: 지금 콘텐츠 단계 미션 중 보스 방을 못 정하는 미션 = [BOSS] 단추 숨김 · 거절 (Error 로그 — 데이터에 보스 배치가 생기면 사라짐)</summary>
    void CheckMissionBossRooms()
    {
        var none = new List<string>();
        foreach (var m in _data.Missions.Values.Where(x => x.Phase <= Settings.ContentPhase).OrderBy(x => x.Id))
            if (MissionBossEntryRules.Find(_data, m, out var why) == null) none.Add($"{m.Id} {m.Title}({why})");
        if (none.Count > 0)
            _log.LogError("미션 상세창 [BOSS]: 보스 방을 정할 수 없는 미션 {Count}개 — 단추 숨김 · 입장 거절: {List}", none.Count, string.Join(" · ", none));
    }

    /// <summary>OnMissionStart 가 [시작]과 같은 검사를 마친 뒤 부름 (boss = true)</summary>
    void MissionBossStart(Player p, MissionDef m)
    {
        var who = p.Party?.Members.ToList() ?? new List<Player> { p };
        if (who.Any(x => !x.Quests.Loaded)) { DungeonResult(p, DungeonResultCode.QuestNotDone, "잠시 후 다시 시도해 주세요."); return; }
        var notCleared = who.FirstOrDefault(x => !MissionFlowRules.Cleared(m, x.Quests));
        if (notCleared != null)
        {
            DungeonResult(p, DungeonResultCode.QuestNotDone,
                notCleared == p ? "클리어한 미션만 보스 방으로 바로 갈 수 있습니다." : $"{notCleared.Name}님이 아직 클리어하지 않은 미션이라 보스 방으로 바로 갈 수 없습니다.");
            return;
        }
        var room = MissionBossEntryRules.Find(_data, m, out var why);
        if (room == null)
        {
            _log.LogError("미션 {Mission} {Title} [BOSS] 거절 · {Name} (캐릭터 {Char}): 보스 방을 정할 수 없음 — {Why} (클라는 단추를 숨겨야 함)", m.Id, m.Title, p.Name, p.CharId, why);
            DungeonResult(p, DungeonResultCode.NotOpen, "이 미션은 보스 방으로 바로 갈 수 없습니다.");
            return;
        }
        var (x, z, via) = MissionBossEntryRules.Arrival(_data, m, room.MapId, _walk.TryGetValue(room.MapId, out var area) ? area : null);
        _log.LogInformation("미션 {Mission} {Title} [BOSS] 요청 · {Name} (캐릭터 {Char}) → 보스 방 {Map} ({Basis}) · 입장 자리 ({X:0.##}, {Z:0.##}) {Via}",
            m.Id, m.Title, p.Name, p.CharId, room.MapId, room.Basis, x, z, via != 0 ? $"앞 방 {via} 문" : "maps.csv 입장 위치");
        OnDungeonEnter(p, room.MapId, (x, z), bossRush: true);
    }

    /// <summary>SaveMissionRecord 대신 ([BOSS] 진행 결과): DB 기록 없이 결과 창만 (EXP 0 · 첫 클리어 아님 · 퍼펙트 보상 · 칭호 없음)</summary>
    void MissionBossRushResult(Player p, S2C_MissionResult res, bool sendResult)
    {
        res.FirstClear = false;
        res.Exp = 0;
        _log.LogInformation("미션 {Mission} [BOSS] 클리어 · {Name} (캐릭터 {Char}) — 점수 · 퍼펙트 · High Score · 랭킹 · 클리어 수 기록 안 함", res.MissionId, p.Name, p.CharId);
        if (sendResult) p.Session.Send(res);
    }
}
