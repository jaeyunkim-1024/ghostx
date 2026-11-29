using GhostX.Shared.Data;
using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

/// <summary>
/// QA-45 · 46 · 49 · 54 (2026-11-30): 드롭 즉시 줍기 · 기본 공격 범위 · 합체 무적 구간 · 스킬 뒤 잠금 값. 기능당 기본 동작만 (세부는 사용자 플레이 확인)
/// </summary>
public class CombatQa4546Tests
{
    static TuningDef Tuning() => GameData.LoadFromDirectory(Path.Combine(TestRepo.Root()!.FullName, "data")).Tuning;

    /// <summary>QA-46: 앞 부채꼴 안은 여러 마리 전부(가까운 순), 뒤 · 사거리 밖은 안 맞음, 최대 수가 있으면 그만큼</summary>
    [Fact]
    public void Basic_attack_hits_all_in_front_fan_only()
    {
        // 캐릭터 (0,0) 이 +Z(0°) 를 봄, 사거리 2, 전체 180°
        var mobs = new List<(float X, float Z)> { (0f, 1.5f), (0.8f, 0.8f), (0f, -1f), (0f, 3f), (-1.9f, 0.1f), (0f, 0.005f) };
        var hit = BasicAttackRules.Pick(mobs, 0, 0, 0, 2f, 180f, 0);
        Assert.Equal(new[] { 5, 1, 0, 4 }, hit);   // 몸 겹침 · 앞 대각 · 앞 · 옆 끝 / 뒤(2) · 사거리 밖(3) 제외
        Assert.Equal(new[] { 5, 1 }, BasicAttackRules.Pick(mobs, 0, 0, 0, 2f, 180f, 2));
        Assert.True(BasicAttackRules.InFan(0, 0, 90, 1.5f, 0, 2f, 90f));    // +X 를 보면 +X 쪽
        Assert.False(BasicAttackRules.InFan(0, 0, 90, 0, 1.5f, 2f, 90f));   // ±45° 밖
        var t = Tuning();
        Assert.InRange(BasicAttackRules.ArcDeg(t), 1, 360);
        Assert.True(BasicAttackRules.MaxTargets(t) >= 0);
        // 세검 대쉬 연타 WINDMILL = 둘레 360° → 등 뒤(2)도 맞음
        Assert.Equal(new[] { 5, 2, 1, 0, 4 }, BasicAttackRules.Pick(mobs, 0, 0, 0, 2f, BasicAttackRules.ArcDeg(t, DashAttackRules.Windmill), 0));
    }

    /// <summary>QA-55: basic.hit_at_pct 0(기본) = 원작 sap 타격 시각, 0 보다 크면 동작 길이 × % (예: 40 이면 5초 동작 → 2초). 직선 판정은 서버 · 클라 공용</summary>
    [Fact]
    public void Basic_hit_time_original_unless_pct_set()
    {
        var t = Tuning();
        Assert.Equal(0, t.BasicHitAtPct);
        Assert.Equal(167, BasicAttackRules.HitDelayMs(t, 0.900f, 0.167f));   // 세검 1타 = 원작 atk 0.167
        var pct = new TuningDef { BasicHitAtPct = 40 };
        Assert.Equal(2.0, BasicAttackRules.HitAtSeconds(pct, 5f, 0.1f), 3);
        Assert.True(BasicAttackRules.InLine(0, 0, 0, 0.3f, 4f, 4f, 1f));     // 앞 직선 안
        Assert.False(BasicAttackRules.InLine(0, 0, 0, 2f, 2f, 4f, 1f));      // 옆으로 벗어남
    }

    /// <summary>QA-54: 시전 skill.after_ms 전엔 끊기 아님(남은 타격 유지), 뒤에 온 행동은 끊기(남은 타격 취소)</summary>
    [Fact]
    public void Skill_cancel_only_after_unlock()
    {
        var t = Tuning();
        var cast = DateTime.UtcNow;
        Assert.False(SkillAfterRules.CanCancel(t, cast, cast.AddMilliseconds(200)));
        Assert.True(SkillAfterRules.CanCancel(t, cast, cast.AddMilliseconds(t.SkillAfterMs)));
    }

    /// <summary>QA-49: 합체 · 해제 동작 길이 = 원작 sap (계열 5종 × 남녀) — 그동안만 피해 없음</summary>
    [Fact]
    public void Arm_transform_window_matches_original_clips()
    {
        Assert.Equal(80 / 30f, ArmTransformRules.Seconds(1, false, true), 3);   // 세검 CA_X_ARMS 81프레임
        Assert.Equal(96 / 30f, ArmTransformRules.Seconds(5, true, true), 3);    // 너클 여 97프레임
        Assert.Equal(95 / 30f, ArmTransformRules.Seconds(5, false, true), 3);   // 너클 남 96프레임
        Assert.Equal(45 / 30f, ArmTransformRules.Seconds(3, true, false), 3);   // 대검 CA_X_PET 46프레임
        var now = DateTime.UtcNow;
        Assert.True(ArmTransformRules.Invulnerable(now, now.AddSeconds(0.1)));
        Assert.False(ArmTransformRules.Invulnerable(now, now));
    }

    /// <summary>QA-45 · 54: 사용자 지정 값이 tuning.csv 한 곳에 있음 (즉시 줍기 · 빨려 오기 0.5초 · 스킬 뒤 0.5초)</summary>
    [Fact]
    public void Instant_pick_and_skill_after_tuning()
    {
        var t = Tuning();
        Assert.True(DropPickupRules.InstantPick(t));
        Assert.Equal(500, t.DropSuckMs);
        Assert.Equal(500, t.SkillAfterMs);
    }
}
