namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 탑승(계열 4) 합체 중 이동 속도 (#59, 원작 중국판 hmzy.exe — 같은 엔진). 서버 이동 검사 · 내 캐릭터 · 남의 달리기 재생 배율이 같은 값을 쓴다.
    /// 리메이크의 +0x1f44 = player.csv move_speed (계열 move_mul 을 곱하기 전 기본 땅 속도).
    /// - 땅 달리기: 달리기 함수 0x421c10 은 먼저 이동 속도(+0x4d8) = 땅 속도 스탯(+0x1f44) 으로 두고(0x421c62 · 다른 계열 · 맨몸 모두),
    ///   합체 검사 0x421c7c(0x432460) 를 지난 합체 갈래(CA_X_RUN)에서 계열 4 면 0x421dad~0x421dcc: fld [+0x1f44] · fmul [0x838a50] = <b>1.6</b> → 땅 속도 × 1.6.
    ///   합체 안 한(요괴병기가 옆에 떠 있는) 상태는 ×1.6 이 없다 — 리메이크는 families.csv move_mul 1.30 유지(사용자 확정 12-05, 원작 ×1.0 과 다름).
    /// - 대쉬: 0x421e70 = +0x1f44 × 2 (0x421f0a fld · fadd) — 합체 1.6 배는 안 붙음 (12-05 사용자 결정 「원작처럼」). 원작은 탑승 계열 대쉬 자체가 없음(0x41ef1e 조건 ≠ 4,
    ///   탑승 세트엔 CA_X_DASH 클립도 없음) → 클라는 대쉬를 시작하지 않고, 서버 검사 상한만 기본 × 2.
    /// - 공중 수평 속도: 오름 0x415460 이 합체 + 계열 4 면 상수 1단 <b>3.6</b>(0x41568c) · 2단 <b>3.0</b>(0x4157de), 낙하 0x415880 은 탑승 분기 없이 <b>3.6</b>(0x415906)
    ///   — 땅 속도(+0x1f44)를 읽지 않는 고정값. 탑승 합체 중엔 J1(땅 속도 비율) 을 쓰지 않고 이 값 그대로 (12-05 사용자 결정 「원작처럼」, 33 문서 §11 J1 예외).
    /// </summary>
    public static class MountRules
    {
        public const int FamilyMount = 4;

        /// <summary>원작 상수 [0x838a50] = 1.6 (탑승 합체 달리기 = 땅 속도 × 1.6)</summary>
        public const float ArmedRunMul = 1.6f;

        /// <summary>원작 대쉬 0x421e70 = 땅 속도 +0x1f44 × 2</summary>
        public const float DashMul = 2f;

        /// <summary>원작 탑승 합체 공중 수평 속도 (m/s, 땅 속도와 무관한 상수): 1단 오름 0x41568c · 2단 오름 0x4157de · 낙하 0x415906</summary>
        public const float ArmedAirRise1 = 3.6f, ArmedAirRise2 = 3.0f, ArmedAirFall = 3.6f;

        /// <summary>탑승 계열 + 합체 중</summary>
        public static bool ArmedMount(int familyId, bool armed) => armed && familyId == FamilyMount;

        /// <summary>
        /// 실제 땅 이동 속도. statSpeed = 계열 배율을 곱한 평소 속도(StatCalc), baseSpeed = 기본 땅 속도(player.csv move_speed).
        /// 탑승 계열 + 합체 중이면 baseSpeed × 1.6, 아니면 statSpeed 그대로
        /// </summary>
        public static float RunSpeed(float statSpeed, float baseSpeed, int familyId, bool armed) =>
            ArmedMount(familyId, armed) ? baseSpeed * ArmedRunMul : statSpeed;

        /// <summary>
        /// 대쉬 이동 속도. 탑승 합체 중 = baseSpeed × 2 (1.6 배 없음 — 원작 0x421e70), 그 밖 = statSpeed × 2 (예전 그대로).
        /// 서버 이동 검사 상한(GameWorld.OnMove) · 클라 내딛기(CharacterView.StartDash)가 같은 함수
        /// </summary>
        public static float DashSpeed(float statSpeed, float baseSpeed, int familyId, bool armed) =>
            (ArmedMount(familyId, armed) ? baseSpeed : statSpeed) * DashMul;

        /// <summary>
        /// 공중 수평 속도. scaled = J1 규칙(땅 속도 비율)으로 키운 값, phase 0 = 1단 오름 · 1 = 2단 오름 · 2 = 낙하 (그 밖 = scaled 그대로).
        /// 탑승 합체 중이면 원작 고정값(3.6 · 3.0 · 3.6), 아니면 scaled 그대로
        /// </summary>
        public static float AirSpeed(float scaled, int phase, int familyId, bool armed)
        {
            if (!ArmedMount(familyId, armed) || phase < 0 || phase > 2) return scaled;
            return phase == 0 ? ArmedAirRise1 : phase == 1 ? ArmedAirRise2 : ArmedAirFall;
        }
    }
}
