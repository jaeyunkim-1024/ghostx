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
}
