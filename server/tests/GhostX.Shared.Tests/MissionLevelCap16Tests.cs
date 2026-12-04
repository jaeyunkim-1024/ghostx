using GhostX.Shared.Data;
using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

/// <summary>
/// GitHub #16 미션 안에서만 권장 레벨 초과 시 능력치 제한 (사용자 결정 2026-12-02, 원작에 없음).
/// cap_level = 미션별_적정_레벨.md §1 적정 최소 (없으면 진입 + 2) · ① 레벨 차 보정 레벨 = min(레벨, cap) · ② 피해 × (1 − 3% × 초과), 바닥 70%.
/// </summary>
public class MissionLevelCap16Tests
{
    static readonly GameData D = GameData.LoadFromDirectory(Path.Combine(TestRepo.Root()!.FullName, "data"));

    [Fact]
    public void Cap_level_comes_from_table_minimum_or_entry_plus_two()
    {
        Assert.Equal(8, D.Missions[3].CapLevel);     // 표 「8~10」
        Assert.Equal(19, D.Missions[8].CapLevel);    // 표 「19~20」 (진입 18)
        Assert.Equal(18, D.Missions[7].CapLevel);    // 표 「18~20」 (진입 17)
        Assert.Equal(40, D.Missions[22].CapLevel);   // 표 「40 이상」
        Assert.Equal(42, D.Missions[23].CapLevel);   // 표 「42~43」 (12-04 사용자 정리 23~37)
        Assert.Equal(51, D.Missions[31].CapLevel);   // 표 「51~52」 (진입 50, 2차)
        Assert.Equal(60, D.Missions[37].CapLevel);   // 표 「60」 (진입 58, 2차)
        foreach (var m in D.Missions.Values.Where(x => !x.IsDungeon && x.Id >= 38))   // 표에 없는 본편 = 진입 + 2
            Assert.Equal(m.Level + 2, m.CapLevel);
        foreach (var m in D.Missions.Values.Where(x => x.IsDungeon))   // 미궁 = 진입 + 2
            Assert.Equal(m.Level + 2, m.CapLevel);
        var t = D.Tuning.Mission;
        Assert.Equal((3, 70), (t.OverLevelPct, t.OverLevelMinPct));
    }

    /// <summary>#22 시티맵 열린 미션 권장 레벨 = 표 적정 범위, 없으면 진입 ~ 진입 + 2</summary>
    [Fact]
    public void Recommended_range_comes_from_table_or_entry_plus_two()
    {
        Assert.Equal((8, 10, "Lv. 8~10"), (D.Missions[3].RecMin, D.Missions[3].RecMax, D.Missions[3].RecLevelText));
        Assert.Equal((19, 20, "Lv. 19~20"), (D.Missions[8].RecMin, D.Missions[8].RecMax, D.Missions[8].RecLevelText));
        Assert.Equal((40, 0, "Lv. 40 이상"), (D.Missions[22].RecMin, D.Missions[22].RecMax, D.Missions[22].RecLevelText));
        Assert.Equal((42, 43, "Lv. 42~43"), (D.Missions[23].RecMin, D.Missions[23].RecMax, D.Missions[23].RecLevelText));
        Assert.Equal((44, 44, "Lv. 44"), (D.Missions[24].RecMin, D.Missions[24].RecMax, D.Missions[24].RecLevelText));
        Assert.Equal((51, 52, "Lv. 51~52"), (D.Missions[31].RecMin, D.Missions[31].RecMax, D.Missions[31].RecLevelText));
        foreach (var m in D.Missions.Values.Where(x => x.IsDungeon))
            Assert.Equal((m.Level, m.Level + 2), (m.RecMin, m.RecMax));
    }

    [Fact]
    public void At_or_below_cap_and_outside_mission_has_no_effect()
    {
        var t = D.Tuning.Mission;
        foreach (var lv in new[] { 1, 10, 18, 19 })
        {
            Assert.Equal(1.0, MissionLevelCapRules.DamageMul(lv, 19, t), 6);
            Assert.Equal(lv, MissionLevelCapRules.AttackLevel(lv, 19));
            Assert.False(MissionLevelCapRules.Over(lv, 19));
        }
        // cap 0 = 미션 방 아님 (일반 맵 · 던전) → 레벨이 얼마든 그대로
        Assert.Equal(1.0, MissionLevelCapRules.DamageMul(60, 0, t), 6);
        Assert.Equal(60, MissionLevelCapRules.AttackLevel(60, 0));
    }

    [Fact]
    public void Level_diff_uses_capped_level()
    {
        // 미션 8 (cap 19) 에서 Lv25 가 Lv18 몬스터를 때림: 보정 전 1 + 0.05 × 7 = 1.3(상한) → cap 19 로 1 + 0.05 × 1 = 1.05
        Assert.Equal(1.3, CombatFormula.LevelFactor(25, 18), 6);
        Assert.Equal(1.05, CombatFormula.LevelFactor(MissionLevelCapRules.AttackLevel(25, 19), 18), 6);
    }

    [Fact]
    public void Damage_drops_three_percent_per_level_with_seventy_floor()
    {
        var t = D.Tuning.Mission;
        Assert.Equal(0.97, MissionLevelCapRules.DamageMul(20, 19, t), 6);
        Assert.Equal(0.82, MissionLevelCapRules.DamageMul(25, 19, t), 6);   // Lv25 미션 8: 6 넘음 → 82%
        Assert.Equal(0.70, MissionLevelCapRules.DamageMul(29, 19, t), 6);   // 10 넘음 → 70% 바로 바닥
        Assert.Equal(0.70, MissionLevelCapRules.DamageMul(60, 19, t), 6);   // 바닥 아래로 안 내려감
        // 운영값: 0% = 감소 끔 · 바닥 100 = 감소 끔
        Assert.Equal(1.0, MissionLevelCapRules.DamageMul(25, 19, 0, 70), 6);
        Assert.Equal(1.0, MissionLevelCapRules.DamageMul(25, 19, 3, 100), 6);
        Assert.Equal(0.88, MissionLevelCapRules.DamageMul(25, 19, 2, 70), 6);
    }
}
