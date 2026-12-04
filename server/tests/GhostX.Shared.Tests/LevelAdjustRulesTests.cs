using GhostX.Shared.Data;
using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

/// <summary>
/// 2026-12-04 사용자 결정 — B안 경험치 곡선과 함께 앞선 캐릭터 레벨 내리기 (LevelAdjustRules, server_command CHAR_LEVEL_ADJUST · migration 036).
/// 스탯 · 스킬트리가 새 레벨을 넘으면 초기화, 초기화 남은 횟수 유지, 레벨 안 경험치 자르기.
/// </summary>
public class LevelAdjustRulesTests
{
    static GameData? s_data;
    static GameData Repo()
    {
        var d = TestRepo.Root();
        Assert.True(d != null, "리포 data/ 폴더를 찾지 못함");
        return s_data ??= GameData.LoadFromDirectory(Path.Combine(d!.FullName, "data"));
    }

    static Dictionary<int, int> P(params (int Id, int Lv)[] x) => x.ToDictionary(t => t.Id, t => t.Lv);

    [Fact]
    public void Over_allocated_stats_and_passives_are_reset_and_reset_counts_kept()
    {
        var d = Repo(); var c = d.CharStats;
        Assert.Equal((10, 5, 2, 1, 10), (c.StartStat, c.StartPoints, c.PointsPerLevel, c.ResetFirst, c.ResetEveryLevels));
        // 운영 DB 12-04 백수의왕사자 모양: Lv47 기 93 (분배 83 > Lv31 총 65) · 패시브 차크라 활성화 5 · 격산타우 2 · 정밀타격 3 · 이도 수련 5 · 장착 수련 5 (쓴 20 > 15)
        var ps = P((1000001, 5), (1000009, 2), (1000010, 3), (1000006, 5), (1000005, 5));
        var plan = LevelAdjustRules.Make(d, c, 47, new short[] { 10, 93, 10, 10, 10 }, 4, ps, 1, 31, 0)!;
        Assert.Equal(31, plan.Level);
        Assert.Equal(0, plan.Exp);
        Assert.True(plan.StatsReset);
        Assert.Equal(new short[] { 10, 10, 10, 10, 10 }, plan.Stats);
        Assert.Equal(65, EquipRules.PointsLeft(c, 31, plan.Stats));
        // 능력치 초기화 받은 횟수 Lv47 5 → Lv31 4: 쓴 4 → 3 (남은 1 그대로)
        Assert.Equal(3, plan.StatResetUsed);
        Assert.Equal(EquipRules.ResetsLeft(c, 47, 0, 4), EquipRules.ResetsLeft(c, 31, 0, plan.StatResetUsed));
        Assert.True(plan.PassivesReset);
        Assert.Contains("쓴 포인트 20", plan.PassiveWhy);
        Assert.Equal(PassiveTreeRules.ResetsLeft(c, 47, 1), PassiveTreeRules.ResetsLeft(c, 31, plan.PassiveResetUsed));
    }

    [Fact]
    public void Fitting_allocation_and_passives_are_kept()
    {
        var d = Repo(); var c = d.CharStats;
        // 모더니아 모양: Lv22 → 13, 패시브 차크라 활성화 5 (쓴 5 ≤ 6, 요구 레벨 5) 는 그대로 · 기 49 (분배 39 > 29) 는 초기화
        var plan = LevelAdjustRules.Make(d, c, 22, new short[] { 10, 49, 10, 10, 10 }, 0, P((1000001, 5)), 0, 13, 31520)!;
        Assert.True(plan.StatsReset);
        Assert.False(plan.PassivesReset);
        Assert.Equal(31520, plan.Exp);
        Assert.Equal(0, plan.StatResetUsed);   // 0 아래로는 안 감
        // 분배가 새 레벨 포인트 안이면 그대로
        var keep = LevelAdjustRules.Make(d, c, 20, new short[] { 15, 15, 10, 10, 10 }, 0, P(), 0, 15, 0)!;
        Assert.False(keep.StatsReset);
        Assert.Equal(new short[] { 15, 15, 10, 10, 10 }, keep.Stats);
    }

    [Fact]
    public void Passive_above_new_level_resets_tree_and_exp_is_clamped()
    {
        var d = Repo(); var c = d.CharStats;
        // 오토가드(요구 Lv15) 1 — 포인트(1 ≤ 7)는 맞아도 Lv14 로 내리면 요구 레벨이 높아 초기화
        var plan = LevelAdjustRules.Make(d, c, 16, new short[] { 10, 10, 10, 10, 10 }, 0, P((1000007, 1)), 0, 14, long.MaxValue)!;
        Assert.True(plan.PassivesReset);
        Assert.Contains("오토가드", plan.PassiveWhy);
        Assert.Equal(d.ExpToNext(14) - 1, plan.Exp);
        // 올리기 · 같은 레벨은 이 규칙이 안 함
        Assert.Null(LevelAdjustRules.Make(d, c, 13, new short[] { 10, 10, 10, 10, 10 }, 0, P(), 0, 13, 0));
        Assert.Null(LevelAdjustRules.Make(d, c, 13, new short[] { 10, 10, 10, 10, 10 }, 0, P(), 0, 20, 0));
    }
}
