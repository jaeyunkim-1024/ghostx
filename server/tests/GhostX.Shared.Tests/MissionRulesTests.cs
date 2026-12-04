using GhostX.Shared.Data;
using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

/// <summary>미션 표 · 규칙 (2026-11-28 MISSION, 01.Rebuild/03.원작_동작_분석/30-미션_진행.md)</summary>
public class MissionRulesTests
{
    static GameData Repo()
    {
        var d = TestRepo.Root();
        Assert.True(d != null, "리포 data/ 폴더를 찾지 못함");
        return GameData.LoadAndValidate(n => { var p = Path.Combine(d!.FullName, "data", n); return File.Exists(p) ? File.ReadAllText(p) : null; });
    }

    [Fact]
    public void Mission_table_has_original_counts_and_values()
    {
        var d = Repo();
        Assert.Equal(45, d.Missions.Values.Count(m => m.Phase == 1));   // 한국판 list_mission 45
        Assert.Equal(69, d.Missions.Count);                             // + 중국판 전용 24 (2차)
        var m1 = d.Missions[1];
        Assert.Equal((10122, 0, 1, 10, 120), (m1.StartMap, m1.LimitQuest, m1.StartQuest, m1.OkQuest, m1.OkMap));
        Assert.Equal((22000, 900, true), (m1.PerfectScore, m1.PerfectTime, m1.PerfectNoDeath));
        Assert.Equal("미션 1.  상가를 구해라", m1.DisplayTitle);   // s_00421 (점 뒤 공백 둘)
        var dev = d.Missions[1001];
        Assert.Equal((800, 802, 122), (dev.LimitQuest, dev.OkQuest, dev.OkMap));
        Assert.Equal((0, 0, true), (dev.PerfectScore, dev.PerfectTime, dev.PerfectNoDeath));   // 미궁 perfectclear "0 0 1"
        Assert.Equal("악마의 발톱", dev.DisplayTitle);              // 추가 던전은 제목만
        Assert.Equal(new[] { 10010001, 10010002, 10010003, 10010004 }, dev.Maps.Select(x => x.MapId).ToArray());
        Assert.Same(dev, d.MissionOfMap(10010004));                 // 맵 // 10000 = 미션
        Assert.Null(d.MissionOfMap(120));
        Assert.True(d.MissionMapAssembled(10010004));
        Assert.True(d.MissionMapAssembled(10010001));   // 입구 · 미궁 방 10010001~3 조립 (2026-11-28 MAPUI)
        Assert.True(d.MissionMapAssembled(10020001));   // 홍염 1002 (C2 2026-11-29)
        Assert.False(d.MissionMapAssembled(10300432));  // 2차(중국판 전용) 미궁은 조립 안 함
    }

    /// <summary>미션 출구 규칙 · 막다른 방 이어 가기 (C2 2026-11-29, 01.Rebuild/03.원작_동작_분석/C2-미션_출구_방이어가기.md)</summary>
    [Fact]
    public void Mission_exit_rule_and_quest_flow_move()
    {
        var d = Repo();
        // route 없는 출구 1220 = 미션 24 × 10000 + 220 (접두 규칙) · 미궁 route 없는 문 = seq 다음 방
        Assert.Equal(240220, d.Missions[24].MapOf(240223)!.Exits[220]);
        Assert.Equal(10010003, d.Missions[1001].MapOf(10010002)!.Exits[1]);
        // 보스 방 1011(출구 없음)에서 퀘스트 120 달성 → 완료 NPC 61011 이 있는 끊긴 방 60110 으로
        Assert.Equal(60110, MissionFlowRules.MoveTarget(d, d.Missions[6], 1011, d.Quests[120], MissionFlowStage.Achieved));
        // 미궁 방 10140925 에서 831 달성 → 입구 10140918 (완료 NPC) · 출구로 닿는 방이면 안 옮김
        Assert.Equal(10140918, MissionFlowRules.MoveTarget(d, d.Missions[1014], 10140925, d.Quests[831], MissionFlowStage.Achieved));
        Assert.Equal(0, MissionFlowRules.MoveTarget(d, d.Missions[6], 60103, d.Quests[117], MissionFlowStage.Achieved));
    }

    /// <summary>피드백 19 (사용자 결정 2026-11-30): 결과 EXP 는 캐릭터마다 그 미션 첫 클리어만 (권장 레벨 필요 × 클리어 30% / 퍼펙트 30% — 12-04 사용자 결정 60 → 30), 반복 클리어 0</summary>
    [Fact]
    public void Mission_result_exp_only_on_first_clear()
    {
        var d = Repo();
        var m3 = d.Missions[3];   // 도심 속의 실종사건 Lv8
        long perfect = MissionRules.Exp(d, m3, MissionRules.Perfect);
        Assert.Equal(30, d.Tuning.Mission.ExpPerfectPct);
        Assert.Equal(d.ExpToNext(8) * 30 / 100, perfect);
        Assert.Equal(d.ExpToNext(8) * 30 / 100, MissionRules.Exp(d, m3, MissionRules.Complete));
        Assert.Equal(perfect, MissionRules.ExpFor(perfect, firstClear: true));
        Assert.Equal(0, MissionRules.ExpFor(perfect, firstClear: false));
        Assert.Equal(0, MissionRules.ExpFor(MissionRules.Exp(d, m3, MissionRules.Fail), firstClear: true));
    }

    [Fact]
    public void Perfect_checks_follow_original_condition_lines()
    {
        var d = Repo();
        var dev = d.Missions[1001];
        // 미궁: 노데쓰만 → 점수 0 이어도 퍼펙트
        var c = MissionRules.PerfectChecks(dev, 0, 9999, 0);
        Assert.Equal((true, true, true), c);
        Assert.Equal(MissionRules.Perfect, MissionRules.Kind(true, c));
        Assert.Equal(MissionRules.Complete, MissionRules.Kind(true, MissionRules.PerfectChecks(dev, 0, 10, 1)));
        Assert.Equal(MissionRules.Fail, MissionRules.Kind(false, c));
        // 본편 미션 1 (원작 22000점 · 900초 · 노데쓰, 배치표 103마리 · 보스 0) — 사용자 결정 M1 점수식, 09 문서 예시 "잘한 판":
        // 처치 93/103 · 기준 시간 80%(720초) · 콤보 45 · 노데쓰 → 22000 × (45×0.903 + 15 + 25×0.933 + 20×0.9 + 20) ÷ 100 = 25,732 → 10점 내림 25,730 → 퍼펙트
        // (data/tuning.csv mission.* 기본값 기준 — 값을 바꾸면 이 예시도 바뀜)
        var m1 = d.Missions[1];
        Assert.Equal((103, 0), (m1.MobCount, m1.BossCount));
        int score = MissionRules.Score(m1, d.Tuning.Mission, 93, 0, 45, 720, 0);
        Assert.Equal(25730, score);
        Assert.Equal((true, true, true), MissionRules.PerfectChecks(m1, score, 720, 0));
        Assert.Equal((true, false, false), MissionRules.PerfectChecks(m1, 22000, 901, 1));
        Assert.Equal(3.0, MissionRules.ComboResetSeconds);   // exe 0x72b8aa
    }
}
