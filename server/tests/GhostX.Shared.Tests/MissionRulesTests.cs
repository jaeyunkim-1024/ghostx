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
        Assert.False(d.MissionMapAssembled(10020001));  // 다른 미궁(홍염)은 아직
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
        // 본편 미션 1: 22000점 · 900초 · 노데쓰 — 점수 공식이 원작에 없어 지금 0 → 점수 줄은 못 채움 (결정 필요)
        var m1 = d.Missions[1];
        Assert.Equal(0, MissionRules.Score(61, 1, 22, 148, 0));
        Assert.Equal((false, true, true), MissionRules.PerfectChecks(m1, MissionRules.Score(61, 1, 22, 148, 0), 148, 0));
        Assert.Equal((true, false, false), MissionRules.PerfectChecks(m1, 22000, 901, 1));
        Assert.Equal(3.0, MissionRules.ComboResetSeconds);   // exe 0x72b8aa
    }
}
