namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 탑승(계열 4) 합체 중 땅 달리기 속도 (#59, 원작 중국판 hmzy.exe — 같은 엔진).
    /// 달리기 함수 0x421c10 은 먼저 이동 속도(+0x4d8) = 땅 속도 스탯(+0x1f44) 으로 두고(0x421c62 · 다른 계열 · 맨몸 모두),
    /// 합체 검사 0x421c7c(0x432460) 를 지난 합체 갈래(CA_X_RUN)에서 계열 4 면 0x421dad~0x421dcc: fld [+0x1f44] · fmul [0x838a50] = <b>1.6</b> → 이동 속도 = 땅 속도 × 1.6, 이어서 탈것에 XA_RUN(0x421de7).
    /// 합체 안 한(요괴병기가 옆에 떠 있는) 상태는 ×1.6 이 없다. 서버 이동 검사 · 내 캐릭터 · 남의 달리기 재생 배율이 같은 값을 쓴다.
    /// 리메이크의 +0x1f44 = player.csv move_speed (계열 move_mul 을 곱하기 전 기본 땅 속도).
    /// </summary>
    public static class MountRules
    {
        public const int FamilyMount = 4;

        /// <summary>원작 상수 [0x838a50] = 1.6 (탑승 합체 달리기 = 땅 속도 × 1.6)</summary>
        public const float ArmedRunMul = 1.6f;

        /// <summary>
        /// 실제 땅 이동 속도. statSpeed = 계열 배율을 곱한 평소 속도(StatCalc), baseSpeed = 기본 땅 속도(player.csv move_speed).
        /// 탑승 계열 + 합체 중이면 baseSpeed × 1.6, 아니면 statSpeed 그대로
        /// </summary>
        public static float RunSpeed(float statSpeed, float baseSpeed, int familyId, bool armed) =>
            armed && familyId == FamilyMount ? baseSpeed * ArmedRunMul : statSpeed;
    }
}
