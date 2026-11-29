namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 대쉬 공격 (QA-27) — 대쉬(→→, QA-25) 중 A. 근거 01.Rebuild/03.원작_동작_분석/37-조작법_키_대조.md §6 (중국판 hmzy.exe — 한국판과 같은 엔진).
    /// - 원작 0x41eea5: 상태 0x1a(대쉬)면 공격 키만 봄 → 0x428940 이 계열(+0x1f0c)로 갈림:
    ///   세검(1) = CA_X_WINDMILL (속도 1.0 · 보간 0.12, 상태 0xe 땅 공격, 이동 속도 = 달리기 속도 +0x1f44, 이펙트 atk_1_21_sl · 소리 atk_1_8,
    ///             내 캐릭터면 공격 패킷 0xbcd 를 연타 단계 0 으로 — 연타(1~n)와 같은 패킷) ·
    ///   너클(5) = 0x432660 잡기 CA_X_SEIZE (상태 0x1b, 요괴병기 XA_SEIZE, 소리 atk_5_8, 잡기 패킷 0xbd3 단계 0) ·
    ///   이도(2) · 대검(3) = 아무것도 안 함 (A 무시). 탑승(4)은 대쉬 자체가 없음.
    /// - 잡은 뒤(0x43a0d0 ≠ 0 — 서버가 0xbd3 단계 0 에 대상 번호를 돌려줘야 잡힘, 0x440e60): A + 방향키 없음 = CA_X_SEIZE_ATK (0xbd3 단계 1),
    ///   A + 방향키 = 그 방향으로 돌아 CA_X_THROW (단계 2, 0x41f7be~0x41f88c). 잡은 동안 점프(0x41f0d5) · 대쉬(0x41ef44) 없음,
    ///   잡힌 몬스터는 매 프레임 캐릭터 자리로 붙음(0x41214b). 놓기 = 던지기 · 서버 단계 3(0x440fd6).
    /// - 시각(초) = 원작 sap 이벤트 비율 × 클립 길이 (tools/anim/sapev.py, 남 c1000N · 여 c2000N 같음).
    /// - 데미지 배율 · 잡는 거리 · 잡는 시간 · 던지기 띄우기는 원작 서버 값이라 클라에 없음 → 추정 (아래 각 줄).
    /// </summary>
    public static class DashAttackRules
    {
        /// <summary>세검 대쉬 공격 (CA_X_WINDMILL) — 리메이크 스킬 번호 (skills.csv 밖, 서버 · 클라 코드만)</summary>
        public const int Windmill = 3004;
        /// <summary>너클 대쉬 잡기 (CA_X_SEIZE)</summary>
        public const int Seize = 3005;
        /// <summary>잡은 채 A — 잡고 치기 (CA_X_SEIZE_ATK)</summary>
        public const int SeizeAtk = 3006;
        /// <summary>잡은 채 방향키 + A — 던지기 (CA_X_THROW)</summary>
        public const int Throw = 3007;

        public const int FamilySword = 1, FamilyKnuckle = 5;

        public static bool Is(int skillId) => skillId >= Windmill && skillId <= Throw;

        /// <summary>대쉬 중 A 로 나가는 동작 (계열 → 스킬 번호, 0 = 원작도 아무것도 안 함)</summary>
        public static int ForFamily(int family) => family == FamilySword ? Windmill : family == FamilyKnuckle ? Seize : 0;

        // ---- 원작 sap (초)
        /// <summary>CA_X_WINDMILL 길이 1.533 (46프레임 30fps) · atk 0.109 · 0.326 → 0.167 · 0.500</summary>
        public const float WindmillLen = 1.533f;
        public static readonly float[] WindmillHits = { 0.167f, 0.500f };
        /// <summary>CA_X_WINDMILL run 0.022 · stop 0.783 → 0.034 ~ 1.200 (이동 속도 = 달리기 — 원작 0x4289a2 +0x1f44 → 0x417d60)</summary>
        public const float WindmillRun = 0.034f, WindmillStop = 1.200f;
        /// <summary>CA_X_SEIZE 길이 1.033 · seize 0.29 → 0.300</summary>
        public const float SeizeLen = 1.033f, SeizeAt = 0.300f;
        /// <summary>CA_X_SEIZE_ATK 길이 1.167 · atk 0.457 → 0.533</summary>
        public const float SeizeAtkLen = 1.167f, SeizeAtkHit = 0.533f;
        /// <summary>CA_X_THROW 길이 1.033 · throw 0.677 → 0.700</summary>
        public const float ThrowLen = 1.033f, ThrowAt = 0.700f;

        public static float LengthOf(int skillId) =>
            skillId == Windmill ? WindmillLen : skillId == Seize ? SeizeLen : skillId == SeizeAtk ? SeizeAtkLen : skillId == Throw ? ThrowLen : 0f;

        // ---- 추정 (원작 서버 값 없음)
        /// <summary>한 타 데미지 = 기본 공격(3001) 한 타와 같은 배율 (추정 — 원작은 연타와 같은 0xbcd 패킷, 단계 0)</summary>
        public const float HitCoefMul = 1f;
        /// <summary>잡고 있는 최대 시간 (추정 — 원작은 서버가 단계 3 으로 놓음, 시간 값 없음)</summary>
        public const float HoldSeconds = 3f;
        /// <summary>잡힌 몬스터가 붙는 자리 = 캐릭터 앞 (m, 추정 — 원작 0x41214b 는 캐릭터 자리 그대로 + 손 뼈 부착)</summary>
        public const float HoldFront = 0.6f;
        /// <summary>던지기 띄우기 높이 · 시간 (추정 — skill_knock.csv 올려베기 계열과 같은 값)</summary>
        public const int ThrowKnockHeight = 1, ThrowKnockMs = 800;
    }
}
