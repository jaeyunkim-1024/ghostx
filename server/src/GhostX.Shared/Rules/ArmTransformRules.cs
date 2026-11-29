using System;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 요괴병기 합체 · 해제 동작 시간과 그동안 피해 없음 (QA-49, 2026-11-30 — 근거 01.Rebuild/03.원작_동작_분석/02-요괴병기_동작.md "합체 · 해제 중 피해 (QA-49)").
    /// 원작(중국판 hmzy.exe): 합체 0x4328a0 · 해제 0x432b40 둘 다 CA_X_ARMS · CA_X_PET 를 상태 0x1d 로 걸고 동작 끝까지 유지.
    /// 동작 길이 = 원작 sap(한국판 Animation/c1000N · c2000N, 30fps, (프레임 − 1)/30 — 클라 CharacterView 잠금 길이와 같음).
    /// 원작 클라 피격 처리 0x429600 은 상태 0x1d 를 스킬 · 땅 공격과 같은 묶음(0x429928~0x42997a)으로 봐 피격 동작만 생략(숫자 · HP 는 반영)하고,
    /// 원작 서버 판정은 유실 → <b>사용자 지정(QA 49): 합체 · 해제 동작 동안 몬스터 공격 피해 · 피격 반응 없음</b>(원작 클라 증거와 다름 — 문서에 기록).
    /// </summary>
    public static class ArmTransformRules
    {
        // 계열 1 세검 · 2 이도 · 3 대검 · 4 탑승 · 5 너클 — [계열 − 1]. 남녀 프레임 (sapev, 30fps)
        static readonly int[] ArmsFramesM = { 81, 86, 96, 67, 96 };
        static readonly int[] ArmsFramesF = { 81, 86, 96, 67, 97 };
        static readonly int[] PetFramesM = { 61, 61, 46, 55, 51 };
        static readonly int[] PetFramesF = { 61, 61, 46, 55, 51 };
        /// <summary>맨손 공통 세트 c10000 · c20000 CA_X_ARMS (계열 0 — 요괴병기 없음이면 합체 자체가 안 됨, 표 끝 값)</summary>
        const int ArmsFramesBare = 41;
        const float Fps = 30f;

        /// <summary>합체(arming = true) · 해제 동작 길이 초. female = Gender 1</summary>
        public static float Seconds(int family, bool female, bool arming)
        {
            if (family < 1 || family > 5) return arming ? (ArmsFramesBare - 1) / Fps : 0f;
            var t = arming ? (female ? ArmsFramesF : ArmsFramesM) : (female ? PetFramesF : PetFramesM);
            return (t[family - 1] - 1) / Fps;
        }

        /// <summary>지금 합체 · 해제 동작 중(피해 없음)인가</summary>
        public static bool Invulnerable(DateTime now, DateTime until) => now < until;
    }
}
