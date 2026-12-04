using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

/// <summary>
/// #59 탑승(계열 4) 합체 중 땅 달리기 = 기본 땅 속도 × 1.6 (원작 중국판 hmzy.exe 달리기 함수 0x421c10 — 합체 갈래 0x421dad fmul [0x838a50] = 1.6).
/// 합체 안 했거나 다른 계열이면 평소 속도(StatCalc). 서버 이동 검사 · 클라 ClientData.MoveSpeed 가 같은 함수.
/// </summary>
public class Issue59MountRunTests
{
    [Fact]
    public void Armed_mount_runs_at_base_times_1_6()
    {
        Assert.Equal(1.6f, MountRules.ArmedRunMul);
        Assert.Equal(8f, MountRules.RunSpeed(6.5f, 5f, 4, armed: true), 3);   // 5 × 1.6 (계열 move_mul 1.3 은 곱하지 않음 — 원작 +0x1f44 × 1.6)
    }

    [Fact]
    public void Unarmed_or_other_family_keeps_stat_speed()
    {
        Assert.Equal(6.5f, MountRules.RunSpeed(6.5f, 5f, 4, armed: false), 3);   // 탑승 장착 · 합체 전 = 지금 값 그대로
        for (int fam = 0; fam <= 5; fam++)
        {
            if (fam == MountRules.FamilyMount) continue;
            Assert.Equal(5.25f, MountRules.RunSpeed(5.25f, 5f, fam, armed: true), 3);
        }
    }

    /// <summary>12-05 사용자 결정 「원작처럼」: 탑승 합체 중 대쉬 = 기본 땅 속도 × 2 (원작 0x421e70, 1.6 배 없음 — 예전 16 → 10 m/s)</summary>
    [Fact]
    public void Armed_mount_dash_is_base_times_2_without_1_6()
    {
        Assert.Equal(10f, MountRules.DashSpeed(6.5f, 5f, 4, armed: true), 3);
        Assert.Equal(13f, MountRules.DashSpeed(6.5f, 5f, 4, armed: false), 3);   // 합체 전 탑승 장착 = move_mul 1.3 유지(사용자 확정) × 2, 예전 그대로
        for (int fam = 0; fam <= 5; fam++)
        {
            if (fam == MountRules.FamilyMount) continue;
            Assert.Equal(10.5f, MountRules.DashSpeed(5.25f, 5f, fam, armed: true), 3);   // 다른 계열 = 평소 속도 × 2 그대로
        }
    }

    /// <summary>12-05 사용자 결정 「원작처럼」: 탑승 합체 공중 수평 속도 = 원작 고정값 1단 3.6 · 2단 3.0 · 낙하 3.6 (0x41568c · 0x4157de · 0x415906), 땅 속도와 무관</summary>
    [Fact]
    public void Armed_mount_air_speed_is_original_constant()
    {
        Assert.Equal(3.6f, MountRules.AirSpeed(8f, 0, 4, armed: true), 3);
        Assert.Equal(3.0f, MountRules.AirSpeed(6.67f, 1, 4, armed: true), 3);
        Assert.Equal(3.6f, MountRules.AirSpeed(8f, 2, 4, armed: true), 3);
        Assert.Equal(0f, MountRules.AirSpeed(0f, -1, 4, armed: true), 3);        // 땅(단계 없음) = 그대로
        Assert.Equal(6.5f, MountRules.AirSpeed(6.5f, 0, 4, armed: false), 3);    // 합체 전 = J1 값 그대로
        for (int fam = 0; fam <= 5; fam++)
        {
            if (fam == MountRules.FamilyMount) continue;
            for (int ph = 0; ph <= 2; ph++) Assert.Equal(4.44f, MountRules.AirSpeed(4.44f, ph, fam, armed: true), 3);
        }
    }
}
