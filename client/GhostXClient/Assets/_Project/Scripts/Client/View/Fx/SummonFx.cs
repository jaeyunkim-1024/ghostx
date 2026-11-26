using UnityEngine;

namespace GhostX.Client.View.Fx
{
    /// <summary>
    /// 요괴병기 합체·해제 연출 값. 근거: 01.Rebuild/03.원작_동작_분석/02-요괴병기_동작.md §합체 연출
    /// - 이펙트 (확인: 중국판 hmzy.exe 합체 함수 0x4328a0): 합체 = "gx_arm" (탑승 계열 = "gx_ride_arm", 탑승만 0x432972 에서 0.5 를 넘김 → 높이 +0.5 로 봄, 추정),
    ///   해제 = "gx_disarm" (탑승 "gx_disarm_rider", 0x432cb6). 캐릭터 발 위치에 붙임 (0x40aa50 위치 → 0x41e7d0 이펙트).
    ///   같은 함수가 CA_X_ARMS 를 속도 1.0·보간 0.25초로 재생, 효과음 c_combine_&lt;계열&gt; 볼륨 0.9.
    /// - 무기가 손에 생기는 순간 = 캐릭터 클립의 tran_arm 이벤트 (확인: exe 0x41d3c8 → "Bip01 R Hand" 에 무기 붙임),
    ///   사라지는 순간 = tran_pet. sap 이벤트(비율) × 클립 길이 (남녀 c1000N·c2000N 전부 뽑음, tools/anim/sapev.py).
    /// - 무기 자라나기 (추정: 영상 mc2Vm1sDzLQ 3.6~4.8초, 20fps): 원작 무기 클립 XA_ARMS 에는 크기 키가 없음(5계열 glb 확인).
    ///   영상에서 tran_arm 뒤 약 0.8초에 손에 작게 보이기 시작해 약 1.2초에 원래 크기 → 0 에서 1 로 1.2초, 처음 느리고 끝이 빠른 곡선(세제곱).
    /// </summary>
    public static class SummonFx
    {
        /// <summary>CA_X_ARMS 의 tran_arm 시각(초) [계열 1~5]. 남녀 같음 (너클 여자 0.666 = 남자와 같은 값으로 반올림)</summary>
        static readonly float[] TranArmSec = { 0f, 0.699f, 0.668f, 0.666f, 0.366f, 0.666f };
        /// <summary>CA_X_PET 의 tran_pet 시각(초) [계열 1~5]. 남녀 같음</summary>
        static readonly float[] TranPetSec = { 0f, 0.834f, 0.834f, 0.733f, 1.166f, 0.333f };

        public const float GrowTime = 1.2f;

        public static float TranArm(int family) => family >= 1 && family < TranArmSec.Length ? TranArmSec[family] : 0.7f;
        public static float TranPet(int family) => family >= 1 && family < TranPetSec.Length ? TranPetSec[family] : 0.8f;

        /// <summary>자라나는 정도 (0 → 1), 처음 느리고 끝에 빨리</summary>
        public static float Grow(float t01) { t01 = Mathf.Clamp01(t01); return t01 * t01 * t01; }

        public static void PlayArm(Transform at, int family) =>
            OriginalFx.Play(family == 4 ? "gx_ride_arm" : "gx_arm", at, family == 4 ? new Vector3(0f, 0.5f, 0f) : Vector3.zero);

        public static void PlayDisarm(Transform at, int family) =>
            OriginalFx.Play(family == 4 ? "gx_disarm_rider" : "gx_disarm", at);
    }
}
