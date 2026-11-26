using System.Collections.Generic;
using UnityEngine;

namespace GhostX.Client.View
{
    /// <summary>
    /// 스킬 동작 중 앞으로 나아가기 (원작). 근거: 01.Rebuild/03.원작_동작_분석/08-스킬.md "스킬 중 이동"
    /// - 구간: 스킬 클립(CA_X_&lt;anim&gt;) 의 sap run→stop 이벤트 (초). 기본 공격 내딛기(ComboTiming)와 같은 이벤트·같은 처리 (확인: tools/anim/sapev.py).
    ///   남녀 세트(c1000N·c2000N) 를 모두 뽑았고 다른 4개(W_CHERRY·2_SEPARATE·2_MOONDANCE·N_DGWIND)만 여자 값을 따로 둠.
    ///   스킬 클립에는 dash 이벤트가 없음 (확인). 클립 골반(Bip01) 수평 이동은 시작 자리로 돌아오는 제자리 흔들림이라 이중 이동 없음 (glb 확인).
    /// - 속도: 중국판 hmzy.exe sap "run" 처리 0x42ade0 (같은 엔진, 확인) — 먼저 무기 계열 속도(ComboTiming.LungeSpeed), 그다음 지금 쓰는 스킬 ID(+0x1f20)
    ///   스위치(0x42ae74~)가 스킬별 속도로 덮어씀. 스위치를 스킬 ID 마다 그대로 따라가 뽑은 값 (1~4Lv 같은 값 — 해석 확인).
    /// - 캔슬 시점: 마지막 combo 이벤트, 없으면 마지막 atk, 그것도 없으면 send + 0.3 (기본 공격 캔슬 규칙과 같게 — 추정, 원작은 스킬 클립 끝까지 잠김)
    /// </summary>
    public static class SkillMotion
    {
        public readonly struct Clip
        {
            public readonly float Len, Cancel;
            /// <summary>run, stop 쌍 (초). 비어 있으면 이동 없음</summary>
            public readonly float[] Segs;
            public Clip(float len, float cancel, params float[] segs) { Len = len; Cancel = cancel; Segs = segs; }
        }

        /// <summary>키 = CA_X_ 뒤 이름 (skills.csv anim). (남자, 여자 — null 이면 남자와 같음)</summary>
        static readonly Dictionary<string, (Clip male, Clip? female)> Clips = new Dictionary<string, (Clip, Clip?)>
        {
            { "2_ARROW_1", (new Clip(1.167f, 0.634f), (Clip?)null) },
            { "2_ARROW_2", (new Clip(2.033f, 1.167f), (Clip?)null) },
            { "2_ARROW_3", (new Clip(1.367f, 0.834f), (Clip?)null) },
            { "2_ARROW_5", (new Clip(1.567f, 1.034f), (Clip?)null) },
            { "2_ARROW_7", (new Clip(1.767f, 1.233f), (Clip?)null) },
            { "2_BMERANG", (new Clip(2.267f, 1.734f), (Clip?)null) },
            { "2_COMBINE", (new Clip(1.367f, 1.367f), (Clip?)null) },
            { "2_CROSS", (new Clip(1.700f, 1.066f), (Clip?)null) },
            { "2_DEFENSE", (new Clip(0.767f, 0.767f), (Clip?)null) },
            { "2_DMOON", (new Clip(2.367f, 0.901f), (Clip?)null) },
            { "2_DYCHAM", (new Clip(1.233f, 0.700f), (Clip?)null) },
            { "2_FFRYU", (new Clip(1.233f, 1.100f, 0.033f, 0.967f), (Clip?)null) },
            { "2_MOONDANCE", (new Clip(0.767f, 0.567f, 0.200f, 0.667f), new Clip(0.767f, 0.567f, 0.233f, 0.667f)) },
            { "2_READY", (new Clip(1.867f, 1.867f), (Clip?)null) },
            { "2_RUN", (new Clip(0.533f, 0.533f), (Clip?)null) },
            { "2_SEPARATE", (new Clip(2.033f, 2.033f), new Clip(2.067f, 2.067f)) },
            { "2_SSANGTO", (new Clip(1.267f, 1.067f), (Clip?)null) },
            { "2_SSAULT", (new Clip(1.867f, 1.001f), (Clip?)null) },
            { "2_STAND", (new Clip(1.867f, 1.867f), (Clip?)null) },
            { "2_STORM", (new Clip(1.533f, 1.233f, 0.400f, 0.599f, 1.000f, 1.200f), (Clip?)null) },
            { "2_TORADO", (new Clip(1.367f, 0.401f), (Clip?)null) },
            { "2_WDIVE", (new Clip(1.533f, 0.533f), (Clip?)null) },
            { "2_WWIND", (new Clip(1.700f, 1.133f), (Clip?)null) },
            { "2_YSBEE", (new Clip(1.100f, 0.400f), (Clip?)null) },
            { "B_2COMB", (new Clip(2.200f, 1.767f, 1.500f, 1.701f), (Clip?)null) },
            { "B_COMBINE", (new Clip(1.533f, 1.533f), (Clip?)null) },
            { "B_COUNTER", (new Clip(1.367f, 0.301f, 0.100f, 0.366f), (Clip?)null) },
            { "B_CUTEVIL", (new Clip(2.200f, 1.399f), (Clip?)null) },
            { "B_DIABLO", (new Clip(2.900f, 1.099f), (Clip?)null) },
            { "B_FLAME", (new Clip(2.167f, 1.233f), (Clip?)null) },
            { "B_FLYTIGER", (new Clip(2.533f, 1.001f), (Clip?)null) },
            { "B_GAIL", (new Clip(3.033f, 1.435f, 0.667f, 1.765f), (Clip?)null) },
            { "B_GUILO", (new Clip(2.100f, 0.932f), (Clip?)null) },
            { "B_LIFT", (new Clip(1.167f, 0.600f), (Clip?)null) },
            { "B_LIFTEVIL", (new Clip(1.867f, 1.066f, 0.267f, 0.967f), (Clip?)null) },
            { "B_MGUN", (new Clip(0.700f, 0.334f), (Clip?)null) },
            { "B_MINE", (new Clip(1.033f, 0.334f), (Clip?)null) },
            { "B_READY", (new Clip(1.533f, 1.533f), (Clip?)null) },
            { "B_RUN", (new Clip(0.600f, 0.600f), (Clip?)null) },
            { "B_SEPARATE", (new Clip(0.700f, 0.700f), (Clip?)null) },
            { "B_SGUN", (new Clip(1.533f, 0.133f), (Clip?)null) },
            { "B_STAND", (new Clip(1.533f, 1.533f), (Clip?)null) },
            { "B_WAVE", (new Clip(1.533f, 0.667f), (Clip?)null) },
            { "B_YAMA", (new Clip(2.033f, 1.100f, 1.000f, 1.132f), (Clip?)null) },
            { "B_YUTAN", (new Clip(1.033f, 0.666f), (Clip?)null) },
            { "N_8GYHS", (new Clip(1.133f, 0.934f, 0.033f, 0.400f, 0.666f, 0.733f), (Clip?)null) },
            { "N_BSGAG", (new Clip(1.367f, 0.800f), (Clip?)null) },
            { "N_CANNON", (new Clip(1.633f, 0.867f), (Clip?)null) },
            { "N_CB3YG", (new Clip(1.700f, 1.266f, 0.399f, 0.468f, 0.767f, 0.833f, 1.200f, 1.266f), (Clip?)null) },
            { "N_CHUNG", (new Clip(1.167f, 0.634f, 0.567f, 0.634f), (Clip?)null) },
            { "N_CLOUD", (new Clip(1.300f, 0.933f, 0.134f, 0.667f), (Clip?)null) },
            { "N_DANCE", (new Clip(2.533f, 0.900f), (Clip?)null) },
            { "N_DGWIND", (new Clip(2.200f, 1.167f), new Clip(2.200f, 1.767f)) },
            { "N_DOLGAE", (new Clip(1.233f, 0.667f, 0.033f, 0.599f), (Clip?)null) },
            { "N_DRAGON", (new Clip(1.500f, 1.367f, 0.666f, 0.966f), (Clip?)null) },
            { "N_MULNIR", (new Clip(1.900f, 0.834f), new Clip(2.200f, 0.834f)) },
            { "N_STRAIGHT", (new Clip(1.100f, 0.466f, 0.433f, 0.667f), (Clip?)null) },
            { "N_TEARSP", (new Clip(1.700f, 1.499f, 1.333f, 1.567f), new Clip(1.733f, 1.499f, 1.333f, 1.567f)) },
            { "N_THUNDER", (new Clip(1.833f, 0.900f), (Clip?)null) },
            { "N_UPPER", (new Clip(1.200f, 0.833f, 0.500f, 0.667f), (Clip?)null) },
            { "N_YHGAG", (new Clip(1.233f, 0.834f, 0.133f, 0.634f), (Clip?)null) },
            { "N_YONG", (new Clip(0.800f, 0.600f), (Clip?)null) },
            { "SEIZE", (new Clip(1.033f, 1.033f), (Clip?)null) },
            { "SEIZE_ATK", (new Clip(1.167f, 0.533f), (Clip?)null) },
            { "THROW", (new Clip(1.033f, 1.033f), (Clip?)null) },
            { "WINDMILL", (new Clip(1.533f, 0.500f, 0.034f, 1.200f), (Clip?)null) },
            { "W_3LINK", (new Clip(1.200f, 0.833f), (Clip?)null) },
            { "W_7PIERCE", (new Clip(2.367f, 1.666f, 0.634f, 1.666f), (Clip?)null) },
            { "W_CHERRY", (new Clip(2.533f, 1.500f), new Clip(2.700f, 1.501f)) },
            { "W_CUTMOON", (new Clip(3.367f, 2.232f), (Clip?)null) },
            { "W_CUTSKY", (new Clip(2.367f, 0.767f), (Clip?)null) },
            { "W_CUTSOUL", (new Clip(1.700f, 0.933f, 0.566f, 0.867f), (Clip?)null) },
            { "W_CUTSUN", (new Clip(1.067f, 0.367f), (Clip?)null) },
            { "W_FLASH", (new Clip(1.033f, 0.666f, 0.133f, 0.566f), (Clip?)null) },
            { "W_FLYSKY", (new Clip(1.133f, 0.900f), (Clip?)null) },
            { "W_HALFMOON", (new Clip(1.367f, 1.001f, 0.734f, 0.901f), (Clip?)null) },
            { "W_SCALE", (new Clip(1.700f, 1.401f), (Clip?)null) },
            { "W_SCALE2", (new Clip(1.967f, 1.733f, 1.300f, 1.401f), (Clip?)null) },
            { "W_SONIC", (new Clip(1.533f, 0.832f), (Clip?)null) },
            { "W_SONIC2", (new Clip(1.533f, 0.832f), (Clip?)null) },
            { "W_UPPER", (new Clip(1.700f, 1.000f, 0.534f, 1.000f), (Clip?)null) },
        };

        /// <summary>스킬별 내딛기 속도 (m/s). 여기 없는 스킬은 무기 계열 속도 (exe 0x42ae74 스위치 — 확인)</summary>
        static readonly Dictionary<int, float> SpeedBySkill = new Dictionary<int, float>
        {
            { 110030002, 6f }, { 110030006, 3.8f }, { 110030007, 8f }, { 110030102, 6f },
            { 110030106, 3.8f }, { 110030107, 8f }, { 110030202, 6f }, { 110030206, 3.8f },
            { 110030207, 8f }, { 110030302, 6f }, { 110030306, 3.8f }, { 120050021, 17.8f },
            { 120050121, 17.8f }, { 120050221, 17.8f }, { 210030012, 3.6f }, { 210030016, 8f },
            { 210030112, 3.6f }, { 210030116, 8f }, { 210030212, 3.6f }, { 210030216, 8f },
            { 210030312, 3.6f }, { 210030316, 8f }, { 210050005, 16f }, { 210050105, 16f },
            { 210050205, 16f }, { 210050305, 16f }, { 220050021, 1.66f }, { 220050121, 1.66f },
            { 220050221, 1.66f }, { 310030003, 6f }, { 310030103, 6f }, { 310030203, 6f },
            { 310030303, 6f }, { 510030006, 1.2f }, { 510030008, 6f }, { 510030010, 3.8f },
            { 510030016, 2.4f }, { 510030017, 2.4f }, { 510030019, 3.6f }, { 510030106, 1.2f },
            { 510030108, 6f }, { 510030110, 3.8f }, { 510030116, 2.4f }, { 510030117, 2.4f },
            { 510030119, 3.6f }, { 510030206, 1.2f }, { 510030208, 6f }, { 510030210, 3.8f },
            { 510030216, 2.4f }, { 510030217, 2.4f }, { 510030219, 3.6f },
        };

        static readonly HashSet<string> s_warned = new HashSet<string>();

        /// <summary>그 스킬 동작의 원작 구간. 표에 없는 동작이면 false (Console 경고 한 번 — 이동 없이 재생)</summary>
        public static bool TryGet(string anim, bool female, out Clip clip)
        {
            clip = default;
            if (string.IsNullOrEmpty(anim)) return false;
            if (!Clips.TryGetValue(anim, out var c))
            {
                if (s_warned.Add(anim)) Debug.LogWarning($"[GhostX] 스킬 동작 {anim} 의 원작 이동 구간 표가 없음 → 이동 없이 재생 (View/SkillMotion.cs 에 추가 필요)");
                return false;
            }
            clip = female && c.female.HasValue ? c.female.Value : c.male;
            return true;
        }

        public static float Speed(int skillId, int family) =>
            SpeedBySkill.TryGetValue(skillId, out var s) ? s : ComboTiming.LungeSpeed(family);
    }
}
