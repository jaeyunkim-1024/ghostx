namespace GhostX.Client.View
{
    /// <summary>
    /// 원작 기본 공격 연타 타이밍 (sap 프레임 이벤트, 초). 근거: 01.Rebuild/03.원작_동작_분석/01-캐릭터_조작_액션.md §4-2
    /// len = 클립 길이, atk = 타격 순간, combo = 다음 타 입력을 받는 지점 (마지막 타는 없음 → 클립 끝까지 재생)
    /// 남자 세트 c1000&lt;계열&gt; 기준. 탑승(4)은 자체 연타 클립이 없음.
    /// </summary>
    public static class ComboTiming
    {
        public readonly struct Hit
        {
            /// <summary>Run·Stop = 공격 중 앞으로 내딛는 구간 (sap run/stop 이벤트, 초). 0·0 이면 내딛기 없음</summary>
            public readonly float Len, Atk, Combo, Run, Stop;
            public Hit(float len, float atk, float combo, float run = 0f, float stop = 0f) { Len = len; Atk = atk; Combo = combo; Run = run; Stop = stop; }
            public bool Last => Combo <= 0f;
            public bool HasLunge => Stop > Run;
            /// <summary>
            /// 마지막 타 뒤 다음 A(1타) · 연타를 다시 받는 시각 = 이 타의 휘두르기가 끝난 순간 (타격 atk 와 내딛기 stop 중 늦은 쪽, sap).
            /// QA #19 사용자 개선 (2026-11-29, "콤보 끝나면 바로 다음 공격"): 원작(중국판 exe 0x41f8d1)은 마지막 타 뒤 단계가 최대면 A 를 버리고
            /// 클립 끝(0x422ed0)에서야 단계 0 → 세검 1.53초 동안 못 침. 남자 · 여자 세트 같은 값: 세검 0.300 · 이도 0.434 · 대검 0.566 · 너클 0.301 · 탑승 0.267(서버 간격 0.7 이 우선)
            /// </summary>
            public float Restart => Atk > Stop ? Atk : Stop;
        }

        /// <summary>
        /// 공격 중 내딛는 속도 (m/s). 중국판 hmzy.exe sap "run" 이벤트 처리 0x42ade0 (확인): 무기 계열(+0x1f0c = 무기 ID / 10000, 0x412fb9)별
        /// 세검 3 · 이도 6 · 대검 3 · 탑승 3 · 너클 2.5 를 캐릭터 앞(0,0,−1) 방향 이동 속도로 걸고(0x417d60), "stop" 이벤트(0x42b4c0)에서 멈춤.
        /// 스킬(+0x1f20 스킬 ID)별 예외 값은 스킬 쪽에서 씀. 계열 없음 0.2
        /// </summary>
        public static float LungeSpeed(int family) =>
            family == 1 ? 3f : family == 2 ? 6f : family == 3 ? 3f : family == 4 ? 3f : family == 5 ? 2.5f : family == 6 ? 2f : 0.2f;

        // sap 이벤트 = 클립 길이에 대한 비율 → 초로 바꾼 값. 남자 c1000N, 여자 c2000N 을 각각 뽑아 따로 둠
        // ---------------- 남자 (c1000N)
        static readonly Hit[][] MaleGround =
        {
            null,
            // 1 세검 ATK_1~4 (1타는 내딛기 없음)
            new[] { new Hit(0.900f, 0.167f, 0.200f), new Hit(0.900f, 0.167f, 0.200f, 0.067f, 0.200f), new Hit(0.967f, 0.200f, 0.267f, 0.033f, 0.233f), new Hit(1.533f, 0.267f, 0f, 0.133f, 0.300f) },
            // 2 이도 ATK_1~4
            new[] { new Hit(0.867f, 0.134f, 0.200f, 0.033f, 0.100f), new Hit(0.900f, 0.133f, 0.233f, 0.033f, 0.133f), new Hit(0.867f, 0.134f, 0.200f, 0.033f, 0.166f), new Hit(1.400f, 0.434f, 0f, 0.167f, 0.300f) },
            // 3 대검 ATK_1~3
            new[] { new Hit(1.033f, 0.334f, 0.367f, 0.200f, 0.334f), new Hit(1.200f, 0.500f, 0.533f, 0.266f, 0.467f), new Hit(1.200f, 0.533f, 0f, 0.167f, 0.566f) },
            // 4 탑승: 자체 연타 없음 → 공통 c10000 CA_X_ATK_0 (추정, 내딛기 없음)
            new[] { new Hit(0.700f, 0.267f, 0f) },
            // 5 너클 ATK_1~4
            new[] { new Hit(0.933f, 0.167f, 0.233f, 0.100f, 0.200f), new Hit(0.933f, 0.133f, 0.299f, 0.066f, 0.267f), new Hit(0.933f, 0.167f, 0.299f, 0.034f, 0.233f), new Hit(1.367f, 0.200f, 0f, 0.067f, 0.301f) },
        };

        /// <summary>점프 공격 연타 CA_X_JATK_1~ (세검·너클 3타, 이도·대검 2타, 탑승 없음)</summary>
        static readonly Hit[][] MaleAir =
        {
            null,
            new[] { new Hit(0.867f, 0.134f, 0.367f), new Hit(0.700f, 0.233f, 0.267f), new Hit(0.467f, 0.234f, 0f) },
            new[] { new Hit(0.633f, 0.166f, 0.300f), new Hit(0.700f, 0.133f, 0f) },
            new[] { new Hit(1.033f, 0.267f, 0.400f), new Hit(0.900f, 0.233f, 0f) },
            new[] { new Hit(0.700f, 0.267f, 0f) },
            new[] { new Hit(0.767f, 0.133f, 0.267f), new Hit(0.767f, 0.166f, 0.200f), new Hit(0.700f, 0.233f, 0f) },
        };

        // ---------------- 여자 (c2000N). 남자와 다른 곳: 너클 ATK_1 (0.900), 너클 JATK_3 타격 0.267
        // 여자 세검 c20001 에는 CA_X_ATK_0 (0.967, 타격 0.200, combo 0.300) 이 더 있음 — 어디서 쓰는지 미확인이라 연타에 넣지 않음
        static readonly Hit[][] FemaleGround =
        {
            null,
            new[] { new Hit(0.900f, 0.167f, 0.200f), new Hit(0.900f, 0.167f, 0.200f, 0.067f, 0.200f), new Hit(0.967f, 0.200f, 0.267f, 0.033f, 0.233f), new Hit(1.533f, 0.267f, 0f, 0.133f, 0.300f) },
            new[] { new Hit(0.867f, 0.134f, 0.200f, 0.033f, 0.100f), new Hit(0.900f, 0.133f, 0.233f, 0.033f, 0.133f), new Hit(0.867f, 0.134f, 0.200f, 0.033f, 0.166f), new Hit(1.400f, 0.434f, 0f, 0.167f, 0.300f) },
            new[] { new Hit(1.033f, 0.334f, 0.367f, 0.200f, 0.334f), new Hit(1.200f, 0.500f, 0.533f, 0.266f, 0.467f), new Hit(1.200f, 0.533f, 0f, 0.167f, 0.566f) },
            // 탑승: 공통 c20000 CA_X_ATK_0 (추정)
            new[] { new Hit(0.700f, 0.267f, 0f) },
            new[] { new Hit(0.900f, 0.167f, 0.233f, 0.100f, 0.200f), new Hit(0.933f, 0.133f, 0.299f, 0.066f, 0.267f), new Hit(0.933f, 0.167f, 0.299f, 0.034f, 0.233f), new Hit(1.367f, 0.200f, 0f, 0.067f, 0.301f) },
        };

        static readonly Hit[][] FemaleAir =
        {
            null,
            new[] { new Hit(0.867f, 0.134f, 0.367f), new Hit(0.700f, 0.233f, 0.267f), new Hit(0.467f, 0.234f, 0f) },
            new[] { new Hit(0.633f, 0.166f, 0.300f), new Hit(0.700f, 0.133f, 0f) },
            new[] { new Hit(1.033f, 0.267f, 0.400f), new Hit(0.900f, 0.233f, 0f) },
            new[] { new Hit(0.700f, 0.267f, 0f) },
            new[] { new Hit(0.767f, 0.133f, 0.267f), new Hit(0.767f, 0.166f, 0.200f), new Hit(0.700f, 0.267f, 0f) },
        };

        // ---------------- 형태 전환 연타 (#23 · 게시판 #61, 2026-12-02). 원작 0x4181a0 가 형태(요괴병기 상태 0xb)면 CA_X_ATK_n → CA_X_2_ATK_n / CA_X_B_ATK_n,
        // 이도 점프 공격 → CA_X_2_JATK_n (0x427d48), 대검 총 형태는 점프 공격 없음 (0x427d7d). 값 = 남녀 glb 클립 길이 × 한국판 sap 비율 (확인)
        static readonly Hit[] MaleDualForm = { new Hit(1.033f, 0.233f, 0.334f, 0.033f, 0.133f), new Hit(1.300f, 0.500f, 0.699f, 0.333f, 0.500f), new Hit(1.367f, 0.834f, 0f, 0.067f, 0.200f) };
        static readonly Hit[] FemaleDualForm = { new Hit(1.033f, 0.233f, 0.334f, 0.033f, 0.233f), new Hit(1.300f, 0.500f, 0.699f, 0.333f, 0.500f), new Hit(1.367f, 0.700f, 0f, 0.033f, 0.200f) };
        static readonly Hit[] DualFormAir = { new Hit(0.700f, 0.267f, 0.367f), new Hit(1.033f, 0.267f, 0f) };   // 남녀 같음
        static readonly Hit[] MaleGunForm = { new Hit(0.533f, 0.067f, 0.166f), new Hit(0.567f, 0.067f, 0.200f, 0.033f, 0.200f), new Hit(0.767f, 0.300f, 0.433f, 0.033f, 0.267f), new Hit(0.567f, 0.067f, 0.200f), new Hit(1.633f, 0.467f, 0f, 0.033f, 0.433f) };
        static readonly Hit[] FemaleGunForm = { new Hit(0.533f, 0.067f, 0.166f), new Hit(0.533f, 0.067f, 0.200f, 0.033f, 0.200f), new Hit(0.767f, 0.300f, 0.433f, 0.033f, 0.267f), new Hit(0.567f, 0.033f, 0.200f), new Hit(1.633f, 0.467f, 0f, 0.033f, 0.433f) };

        static Hit[] FormOf(int family, bool air, bool female)
        {
            if (family == 2) return air ? DualFormAir : female ? FemaleDualForm : MaleDualForm;
            if (family == 3) return air ? null : female ? FemaleGunForm : MaleGunForm;
            return null;
        }

        /// <summary>형태 연타 수 (이도 땅 3 · 점프 2, 대검 총 땅 5 · 점프 0)</summary>
        public static int CountForm(int family, bool air = false, bool female = false) => FormOf(family, air, female)?.Length ?? 0;

        /// <summary>형태 연타 step 타 (1부터). 표에 없으면(대검 총 형태 점프) 보통 표</summary>
        public static Hit GetForm(int family, int step, bool air = false, bool female = false)
        {
            var t = FormOf(family, air, female);
            if (t == null) return Get(family, step, air, female);
            return t[UnityEngine.Mathf.Clamp(step, 1, t.Length) - 1];
        }

        static Hit[] Of(int family, bool air, bool female)
        {
            if (family < 1 || family >= MaleGround.Length) return null;
            var t = female ? (air ? FemaleAir : FemaleGround) : (air ? MaleAir : MaleGround);
            return t[family];
        }

        public static int Count(int family, bool air = false, bool female = false) => Of(family, air, female)?.Length ?? 1;

        /// <summary>step = 1부터</summary>
        public static Hit Get(int family, int step, bool air = false, bool female = false)
        {
            var t = Of(family, air, female);
            if (t == null) return new Hit(0.9f, 0.2f, 0f);
            return t[UnityEngine.Mathf.Clamp(step, 1, t.Length) - 1];
        }
    }
}
