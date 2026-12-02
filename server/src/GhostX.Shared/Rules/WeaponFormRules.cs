using GhostX.Shared.Data;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 요괴병기 형태 전환 (GitHub #23 · 게시판 #61, 2026-12-02) — 이도 「이도류합체/해제」 210000000 → 활 형태, 대검 「건슬링거」 310000000 → 총 형태.
    /// 근거 (중국판 hmzy.exe — 한국판과 같은 엔진, 01.Rebuild/03.원작_동작_분석/02-요괴병기_동작.md 「형태 전환」):
    /// - 스킬 칸 상태 0x73ff50 (userbar 칸마다 0x73ff7b~0x7400bd): 스킬 번호 210000000 · 310000000 = 형태 전환 칸(늘 씀).
    ///   스킬 번호 ÷ 1억 이 2 · 3(이도 · 대검)이면 요괴병기 상태 [+0xfe0]: 1(보통 합체) = 번호 % 1000만 &lt; 10만(보통 스킬)만 씀,
    ///   3 · 5(이도 · 대검 형태) = 번호 % 1000만 ≥ 10만(형태 전용 스킬 x1xxxxxx)만 씀. 못 쓰는 칸 키 = s_01230 「아직은 사용할 수 없습니다.」 빨강 (0x420288).
    ///   그 밖 계열 스킬은 형태와 상관없이 씀.
    /// - 형태 전환 함수 0x433240: 이도 = 손 무기 XA_COMBINE + 캐릭터 CA_X_2_COMBINE / CA_X_2_SEPARATE, 대검 = XA_B_COMBINE · CA_X_B_COMBINE / XA_B_SEPARATE · CA_X_B_SEPARATE
    ///   (보간 0.25 · 상태 0x1d = 합체와 같은 잠금), 소리 ask_2_0_1 / ask_2_0_0 · ask_3_0_1 / ask_3_0_0 (음량 1.0).
    ///   실제 형태가 바뀌는 순간 = 동작의 sap comb / sepr 이벤트 (0x41d846 · 0x41d995) — 요괴병기 상태 3(이도) · 5(대검) / 1, 이펙트 awt (오른손) / dis_awt (양손).
    /// - 형태 중 동작 (0x4181a0 · 0x421ca5 · 0x423121): CA_STAND → CA_X_2_STAND · CA_X_B_STAND, 달리기 · 전투 대기 · 기본 공격 CA_X_ATK_n → CA_X_2_ATK_n · CA_X_B_ATK_n,
    ///   이도 점프 공격 → CA_X_2_JATK_n (0x427d48), 대검 형태 점프 공격 = 없음 (0x427d7d 바로 끝).
    /// 형태 상태는 서버가 들고(GameWorld.WeaponForm.cs) S2C_SkillCast(형태 전환 스킬 번호, TargetId = 아래 Cast*)로 알림 — 프로토콜 모양 그대로.
    /// </summary>
    public static class WeaponFormRules
    {
        public const int DualCombine = 210000000;   // 이도류합체/해제 (이도)
        public const int Gunslinger = 310000000;    // 건슬링거 (대검)

        public const int FamilyDual = 2, FamilyGreat = 3;

        /// <summary>S2C_SkillCast.TargetId — 형태 전환 스킬일 때만 쓰는 뜻 (보통 스킬은 대상 번호)</summary>
        public const long CastOn = 1, CastOff = 2, SyncOn = 3, SyncOff = 4;

        public static bool IsFormChange(int skillId) => skillId == DualCombine || skillId == Gunslinger;

        /// <summary>형태가 있는 계열 (이도 · 대검)</summary>
        public static bool HasForms(int family) => family == FamilyDual || family == FamilyGreat;

        /// <summary>원작 0x740064~0x7400bd: 스킬 번호의 계열 자리(÷1억)가 2 · 3 이면 형태 규칙을 따름</summary>
        public static bool FormBound(int skillId) => HasForms(skillId / 100000000);

        /// <summary>형태 전용 스킬 번호 (원작 번호 % 1000만 ≥ 10만 — x1xxxxxx, skills.csv form 1)</summary>
        public static bool FormOnlyId(int skillId) => skillId % 10000000 >= 100000;

        /// <summary>
        /// 지금 형태(inForm)에서 이 스킬을 키로 쓸 수 있는지. 패시브(form 8)는 못 씀, 형태 전환(form 9)은 늘 씀.
        /// 원작 칸 상태 1 = 씀 / 2 = 못 씀 (0x74007b~0x7400bd)
        /// </summary>
        public static bool CanUse(SkillDef sk, bool inForm)
        {
            if (sk == null || sk.Form == 8) return false;
            if (sk.Form == 9) return IsFormChange(sk.Id);
            if (!FormBound(sk.Id)) return sk.Form == 0;
            return inForm ? FormOnlyId(sk.Id) : !FormOnlyId(sk.Id);
        }

        /// <summary>
        /// 형태 중 기본 공격 최소 간격 (초). 대검 총 형태 CA_X_B_ATK_1 combo = 0.312 × 0.533 = 0.166초 (남녀 같음, sap) — 계열 값(대검 0.37)보다 빠름.
        /// 이도 활 형태는 가장 짧은 combo 0.334초(CA_X_2_ATK_1)가 계열 값(0.20)보다 길어 계열 값 그대로
        /// </summary>
        public const float GunBasicInterval = 0.166f;

        public static float BasicInterval(int family, bool inForm, float normal) =>
            inForm && family == FamilyGreat ? System.Math.Min(normal, GunBasicInterval) : normal;

        /// <summary>대검 총 형태에서는 점프 공격이 없음 (원작 0x427d7d)</summary>
        public static bool NoJumpAttack(int family, bool inForm) => inForm && family == FamilyGreat;
    }
}
