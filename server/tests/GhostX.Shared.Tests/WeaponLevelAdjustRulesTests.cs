using GhostX.Shared.Data;
using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

/// <summary>
/// 2026-12-05 사용자 결정 — 캐릭터 레벨을 내릴 때 요괴병기 레벨도 (WeaponLevelAdjustRules, server_command CHAR_ARM_LEVEL_ADJUST · CHAR_LEVEL_ADJUST · migration 039).
/// 목표 = min(지금, max(캐릭터, 기본 레벨)), 데리고 다니는 칸이면 캐릭터 + 4 이하, 내리면 경험치 0, 스킬트리는 넘으면 초기화.
/// </summary>
public class WeaponLevelAdjustRulesTests
{
    static GameData? s_data;
    static GameData Repo()
    {
        var d = TestRepo.Root();
        Assert.True(d != null, "리포 data/ 폴더를 찾지 못함");
        return s_data ??= GameData.LoadFromDirectory(Path.Combine(d!.FullName, "data"));
    }

    [Fact]
    public void Carry_slot_weapons_are_capped_below_char_plus_5_and_raised_ones_go_to_char_level()
    {
        var d = Repo();
        Assert.True(WeaponLevelAdjustRules.IsCarrySlot(1, 0) && WeaponLevelAdjustRules.IsCarrySlot(1, 3) && WeaponLevelAdjustRules.IsCarrySlot(1, 4));
        Assert.False(WeaponLevelAdjustRules.IsCarrySlot(1, 1) || WeaponLevelAdjustRules.IsCarrySlot(3, 0) || WeaponLevelAdjustRules.IsCarrySlot(0, 0));
        // 운영 DB 12-05 백수의왕사자(Lv31): 블랙나이트 20016 기본 41 · Lv42 활성 → 35, 적룡왕 50025 기본 41 · Lv46 대기 → 35
        Assert.Equal(41, d.WeaponLevels[20016].BaseLevel);
        Assert.Equal(35, WeaponLevelAdjustRules.Target(d, 31, 20016, 42, true));
        Assert.Equal(35, WeaponLevelAdjustRules.Target(d, 31, 50025, 46, true));
        Assert.True(ArmMenuRules.CanCarry(31, 35) && !ArmMenuRules.CanCarry(31, 36));
        // 모더니아(Lv16): 풀꽃이 50006 기본 24 · Lv29 활성 → 20 (칸 제한), 매그넘 30004 기본 12 · Lv22 대기 → 16 (캐릭터 레벨)
        Assert.Equal(20, WeaponLevelAdjustRules.Target(d, 16, 50006, 29, true));
        Assert.Equal(16, WeaponLevelAdjustRules.Target(d, 16, 30004, 22, true));
        // 밤새서배포함(Lv15): 기본 레벨 그대로인 제트윙 22 · 파군성 28 도 칸에 있으면 19
        Assert.Equal(19, WeaponLevelAdjustRules.Target(d, 15, 50007, 22, true));
        Assert.Equal(19, WeaponLevelAdjustRules.Target(d, 15, 30013, 28, true));
    }

    [Fact]
    public void Storage_weapons_keep_base_level_and_lower_ones_are_untouched()
    {
        var d = Repo();
        // 창고: 경험치로 오른 몫만 캐릭터 레벨까지, 기본 레벨 아래로는 안 내림
        Assert.Equal(38, WeaponLevelAdjustRules.Target(d, 31, 50013, 0, false));    // 염마왕 기본 38 (arm_level 0)
        Assert.Equal(39, WeaponLevelAdjustRules.Target(d, 31, 30020, 39, false));   // 치우 기본 39
        Assert.Equal(30, WeaponLevelAdjustRules.Target(d, 31, 50019, 30, false));   // 펜릴 Lv30 < 캐릭터 31 → 그대로
        Assert.Equal(31, WeaponLevelAdjustRules.Target(d, 31, 50019, 40, false));   // 펜릴 기본 19 · Lv40 → 캐릭터 31
        Assert.Null(WeaponLevelAdjustRules.Make(d, 31, 50013, 0, 0, false, null));
        Assert.Null(WeaponLevelAdjustRules.Make(d, 31, 50019, 30, 2879, false, null));
        Assert.Null(WeaponLevelAdjustRules.Make(d, 15, 20001, 10, 1543, true, null)); // 무사시 Lv10 (캐릭터 15) 그대로
    }

    [Fact]
    public void Lowered_weapon_exp_is_zero_and_skills_reset_only_when_over()
    {
        var d = Repo();
        // 적룡왕 Lv46 → 35: 배운 스킬 칸 7 980000012(요구 27 · 1) + 칸 8 960019001(요구 24 · 1) = 2 ≤ 35 ÷ 4 = 8 → 그대로
        var learned = new[] { 0, 0, 0, 0, 0, 0, 980000012, 960019001 };
        var p = WeaponLevelAdjustRules.Make(d, 31, 50025, 46, 195, true, learned)!;
        Assert.Equal((46, 35, 0L, false), (p.FromLevel, p.Level, p.Exp, p.SkillsReset));
        // 같은 스킬을 Lv20 으로 내리면 980000012 요구 27 · 960019001 요구 24 > 20 → 초기화
        var q = WeaponLevelAdjustRules.Make(d, 16, 50025, 46, 195, true, learned)!;
        Assert.Equal(20, q.Level);
        Assert.True(q.SkillsReset);
        Assert.Contains("980000012", q.SkillWhy);
        Assert.Contains("960019001", q.SkillWhy);
        // Lv25 면 960019001(24) 는 되고 980000012(27) 만 넘음
        var r = WeaponLevelAdjustRules.Make(d, 21, 50025, 46, 195, true, learned)!;
        Assert.Equal(25, r.Level);
        Assert.True(r.SkillsReset);
        Assert.DoesNotContain("960019001", r.SkillWhy);
    }
}
