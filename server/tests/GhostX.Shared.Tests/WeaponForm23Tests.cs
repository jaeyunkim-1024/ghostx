using GhostX.Shared.Data;
using GhostX.Shared.Rules;
using Xunit;

namespace GhostX.Shared.Tests;

/// <summary>GitHub #23 · 게시판 #61: 요괴병기 형태 전환(이도 활 · 대검 총) — 원작 칸 상태 규칙 0x73ff50 (Shared WeaponFormRules)</summary>
public class WeaponForm23Tests
{
    static GameData Data() => GameData.LoadFromDirectory(Path.Combine(TestRepo.Root()!.FullName, "data"));

    [Fact]
    public void Redwing_and_magnum_skills_follow_form()
    {
        var d = Data();
        // 레드윙 20002: 질풍십자섬(보통) · 섬전궁(형태 전용) · 이도류합체/해제
        Assert.True(WeaponFormRules.CanUse(d.Skills[210030004], inForm: false));
        Assert.False(WeaponFormRules.CanUse(d.Skills[210030004], inForm: true));
        Assert.False(WeaponFormRules.CanUse(d.Skills[210130014], inForm: false));
        Assert.True(WeaponFormRules.CanUse(d.Skills[210130014], inForm: true));
        Assert.True(WeaponFormRules.CanUse(d.Skills[WeaponFormRules.DualCombine], inForm: false));
        Assert.True(WeaponFormRules.CanUse(d.Skills[WeaponFormRules.DualCombine], inForm: true));
        // 매그넘 30004: 파랑도(보통) · 머신건(형태 전용) · 건슬링거
        Assert.True(WeaponFormRules.CanUse(d.Skills[310050002], inForm: false));
        Assert.False(WeaponFormRules.CanUse(d.Skills[310150012], inForm: false));
        Assert.True(WeaponFormRules.CanUse(d.Skills[310150012], inForm: true));
        Assert.True(WeaponFormRules.CanUse(d.Skills[WeaponFormRules.Gunslinger], inForm: false));
        // 세검 스킬은 형태와 상관없음
        Assert.True(WeaponFormRules.CanUse(d.Skills[110030004], inForm: true));
        Assert.Equal(0.166f, WeaponFormRules.BasicInterval(3, true, 0.37f));
        Assert.Equal(0.20f, WeaponFormRules.BasicInterval(2, true, 0.20f));
    }

    /// <summary>형태 전용 스킬을 가진 요괴병기는 모두 같은 계열 형태 전환 스킬이 있어야 함 (없으면 영영 못 씀 — 원작 한국판 자료는 13종 모두 있음)</summary>
    [Fact]
    public void Every_form_only_skill_weapon_has_its_form_change()
    {
        var d = Data();
        int n = 0;
        foreach (var kv in d.WeaponSkills)
        {
            var ids = kv.Value.Where(id => id != 0).ToList();
            bool formOnly = ids.Any(id => d.Skills.TryGetValue(id, out var s) && s.Form == 1);
            bool change = ids.Any(WeaponFormRules.IsFormChange);
            if (!formOnly && !change) continue;
            int family = d.Items[kv.Key].Family;
            Assert.True(WeaponFormRules.HasForms(family), $"요괴병기 {kv.Key} 계열 {family} 에 형태 스킬");
            Assert.True(change, $"요괴병기 {kv.Key} 형태 전용 스킬은 있는데 형태 전환이 없음");
            Assert.Contains(family == 3 ? WeaponFormRules.Gunslinger : WeaponFormRules.DualCombine, ids);
            n++;
        }
        Assert.Equal(13, n);   // 이도 7 (20002 · 20003 · 20005 · 20009 · 20010 · 20012 · 20014) · 대검 6 (30004 · 30005 · 30010 · 30016 · 30023 · 30026)
    }
}
