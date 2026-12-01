using UnityEngine;

namespace GhostX.Client
{
    /// <summary>
    /// MOVE360 — 부드러운 이동 + 게임패드 360도 (사용자 개편 2026-11-28, 원작에 없음).
    /// 문서: 01.Rebuild/03.원작_동작_분석/35-360도_이동_개편.md
    /// 원작은 방향키를 누르는 순간 몸이 그 방향으로 꺾이고(중국판 exe 0x420740) 바로 최고 속도로 달리며 떼면 바로 멈춤 →
    /// 리메이크는 몸이 회전 속도로 돌고 가속·감속이 있고, 달리기 시작·멈춤을 섞어 넘기며, 패드 왼쪽 스틱은 360도 + 기울기 속도.
    /// 아래 수치는 원작에 없는 값(자연스러운 느낌으로 정함) — **이 에셋 하나에서 조정**:
    ///   Assets/_Project/Data/Resources/GhostXSettings/Move360Settings.asset (Inspector, Play 중 고쳐도 바로 반영)
    /// 원작 규칙(카메라 · 공격 중 방향만 · 점프 공중 속도 · 합체/스킬/대화 중 잠금)은 그대로 — LocalPlayer 주석 참고.
    /// </summary>
    [CreateAssetMenu(menuName = "GhostX/360도 이동 설정", fileName = "Move360Settings")]
    public sealed class Move360Settings : ScriptableObject
    {
        [Header("내 캐릭터 — 회전")]
        [Tooltip("몸이 입력 방향으로 도는 속도 (도/초). 720 = 반 바퀴 0.25초")]
        public float TurnSpeedDeg = 1080f;   // 2026-11-29: 720 → 1080 (이동 방향이 입력을 바로 따르게 바꿔서 몸도 빨리 따라오게)
        [Tooltip("공격 중 방향키로 방향만 바꿀 때 회전 속도 (도/초) — 공격 방향이 늦지 않게 더 빠르게")]
        public float AttackTurnSpeedDeg = 1440f;

        [Header("내 캐릭터 — 가속 · 감속 (땅)")]
        [Tooltip("출발 가속 (m/s²). 25 = 최고 속도 5 m/s 까지 0.2초")]
        public float Accel = 25f;
        [Tooltip("지금 움직이는 쪽과 반대로 꺾을 때 가속 (m/s²)")]
        public float TurnAccel = 40f;
        [Tooltip("손을 뗐을 때 감속 (m/s²). 30 = 5 m/s 에서 약 0.17초 만에 멈춤")]
        public float Decel = 30f;
        [Tooltip("이 속도(m/s) 아래로 떨어지면 달리기 → 대기 동작")]
        public float StopSpeed = 0.2f;

        [Header("점프 공중 속도 (사용자 결정 J1)")]
        [Tooltip("공중 수평 속도를 땅 속도에 맞춰 키움. 끄면 원작 상수 그대로 (1단 오름 3.2 · 2단 오름 2.6 · 낙하 3.6 m/s)")]
        public bool AirMatchGround = true;
        [Tooltip("원작 공중 최고 속도(낙하 3.6)가 땅 속도의 몇 배인지 (추정 1.0). 세 값의 서로 비율(3.2 : 2.6 : 3.6)은 그대로 — " +
                 "1.0 이면 땅 5 m/s 에서 1단 오름 4.44 · 2단 오름 3.61 · 낙하 5.0. 1 보다 크게 하면 서버 이동 검증 여유를 넘을 수 있음")]
        public float AirFallToGroundRatio = 1.0f;

        [Tooltip("반대 방향으로 꺾을 때 남기는 속력 비율 (0 = 멈췄다 다시 가속, 1 = 그대로 반대로). 이동 방향은 늘 누른 방향을 바로 따름")]
        [Range(0f, 1f)] public float ReverseKeep = 0.3f;

        [Header("점프 높이 (사용자 결정 12-01: 0.90 — 원작 1.0 아님)")]
        [Tooltip("원작 exe 점프 높이(1단 꼭대기 2.30m · 2단 +2.0m = 4.30m, 탑승 합체 2.48 · +2.4 — 중국판 hmzy.exe 0x415460, 5계열 × 남녀 같은 코드)에 곱하는 배율. 1 = 원작 그대로. " +
                 "사용자 결정 12-01 = 0.90 (발 최고 3.87m): 0.77(3.31m) 은 60110 열차 지붕(칸 3.84) 에 못 올라 미션 6 진행 불가(피드백 #31). " +
                 "도달 조사 445맵 · 조사 지점 89맵에서 0.90 은 원작 1.0 과 같은 곳에 다 닿음, 0.893 아래면 60110 이 다시 막힘 — 낮추지 말 것 (33-2단_점프.md §13)")]
        [Range(0.2f, 1.5f)] public float JumpHeightScale = 0.9f;

        [Header("동작 섞기 (원작 클립 · Animation.CrossFade)")]
        [Tooltip("대기 → 달리기 섞는 시간 (초). 원작은 0")]
        public float RunStartBlend = 0.15f;
        [Tooltip("달리기 → 대기 섞는 시간 (초). 원작은 0.08 (맨손) · 0.12 (무장) — 둘 중 큰 값")]
        public float RunStopBlend = 0.2f;
        [Tooltip("느리게 움직일 때 달리기 클립 최저 재생 배율 (원작에 걷기 클립이 없어 달리기를 느리게 틂)")]
        public float RunAnimMinPlayback = 0.55f;
        [Tooltip("돌면서 달릴 때 몸을 안쪽으로 기울이는 최대 각 (도). 0 = 끔")]
        public float LeanMaxDeg = 5f;
        [Tooltip("회전 속도(도/초) 1 당 기울기 (도). 0.01 × 500 도/초 = 5도")]
        public float LeanPerTurnRate = 0.01f;
        [Tooltip("기울기가 따라가는 빠르기 (1/초)")]
        public float LeanSmooth = 8f;

        [Header("게임패드")]
        [Tooltip("왼쪽 스틱 데드존 (0~1, 원형). 이 안은 입력 없음")]
        public float StickDeadzone = 0.2f;
        [Tooltip("이만큼 기울이면 최고 속도 (0~1)")]
        public float StickFullAt = 0.9f;
        [Tooltip("데드존을 막 넘었을 때 속도 비율 (걷기 느낌)")]
        public float StickMinSpeedRatio = 0.35f;
        [Tooltip("D패드를 방향키처럼 (8방향 · 최고 속도)")]
        public bool DpadAsArrows = true;

        [Header("다른 캐릭터 · 몬스터 · 요괴병기")]
        [Tooltip("남의 캐릭터 · 몬스터가 받은 방향으로 도는 속도 (도/초)")]
        public float RemoteTurnSpeedDeg = 540f;
        [Tooltip("공격 예비 동작 · 스킬 시전에서 대상을 볼 때 회전 속도 (도/초)")]
        public float RemoteFaceTurnSpeedDeg = 1080f;
        [Tooltip("대상 보기를 유지하는 시간 (초)")]
        public float RemoteFaceHold = 0.35f;
        [Tooltip("남의 캐릭터 보간 지연 (초). 플레이어는 10Hz 로 보내서 0.1 이면 끊길 때가 있음")]
        public float RemotePlayerInterpDelay = 0.15f;
        [Tooltip("몬스터 보간 지연 (초). 서버 20Hz — 예전 값 0.1 그대로")]
        public float MonsterInterpDelay = 0.1f;
        [Tooltip("남의 캐릭터 속도 추정을 고르게 (1/초) — 달리기 재생 배율 · 기울기용")]
        public float RemoteSpeedSmooth = 10f;
        [Tooltip("요괴병기 본체 대기 ↔ 달리기 섞는 시간 (초)")]
        public float PetAnimBlend = 0.2f;

        /// <summary>스틱 기울기(0~1+) → 속도 비율 0(입력 없음) 또는 StickMinSpeedRatio~1</summary>
        public float StickAmount(float tilt)
        {
            if (tilt <= StickDeadzone) return 0f;
            float m = Mathf.InverseLerp(StickDeadzone, Mathf.Max(StickDeadzone + 0.01f, StickFullAt), tilt);
            return Mathf.Lerp(StickMinSpeedRatio, 1f, m);
        }

        /// <summary>
        /// J1: 원작 공중 상수(original, CharacterView.AirMoveSpeed) → 땅 속도(ground)에 맞춘 공중 속도.
        /// 원작 낙하 3.6(CharacterView.AirFallSpeed, 원작 공중 최고)을 기준으로 비율을 지킴: original / 3.6 × ground × AirFallToGroundRatio
        /// </summary>
        public float AirSpeed(float original, float fallOriginal, float ground)
        {
            if (!AirMatchGround || fallOriginal <= 0f || ground <= 0f) return original;
            return original / fallOriginal * ground * AirFallToGroundRatio;
        }

        public const string ResourcePath = "GhostXSettings/Move360Settings";
        static Move360Settings s_inst;

        /// <summary>설정 에셋 (Resources). 없으면 코드 기본값으로 만들고 Warning 한 번 — 이동은 그대로 됨</summary>
        public static Move360Settings S
        {
            get
            {
                if (s_inst != null) return s_inst;
                s_inst = Resources.Load<Move360Settings>(ResourcePath);
                if (s_inst == null)
                {
                    Debug.LogWarning($"[GhostX] 360도 이동 설정 에셋이 없음 (Resources/{ResourcePath}) → 코드 기본값으로 움직임. " +
                                     "Project 창 Assets/_Project/Data/Resources/GhostXSettings 에서 우클릭 Create/GhostX/360도 이동 설정 으로 만들면 조정 가능");
                    s_inst = CreateInstance<Move360Settings>();
                }
                return s_inst;
            }
        }
    }
}
