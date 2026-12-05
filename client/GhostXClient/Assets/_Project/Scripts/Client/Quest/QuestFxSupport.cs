using System;
using System.Collections.Generic;
using GhostX.Client.Town;
using GhostX.Client.View;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.Quest
{
    /// <summary>필드 씬이 퀘스트 연출에 넘기는 것 (TownController.QuestFx.cs 가 채움)</summary>
    public sealed class QuestFxContext
    {
        public int MapId;
        public Camera Cam;
        public CharacterView MeView;
        public VisualElement UiRoot;
        public GameObject Male, Female;
        public Shader Toon;
        public ModelCatalog Weapons;
        /// <summary>내 캐릭터 정보 (장면 USRINFO 복사본 · 대사 %s)</summary>
        public Func<SelfInfo> Self;
        /// <summary>의상 부위 모델 카탈로그 (2026-11-30)</summary>
        public GhostX.Client.View.ModelCatalog Costumes;
        /// <summary>
        /// 합체 중이면 실제로 합체 해제 (QA 39 — 사용자 결정 2026-11-29: 장면이 시작될 때 합체 중이면 풀어 둠, 장면이 끝나도 해제된 채로).
        /// Tab 해제와 같은 길 = 내 캐릭터 SetArmed(false) + 서버 C2S_SetArmed(false). 해제했으면 true
        /// </summary>
        public Func<bool> Disarm;
        /// <summary>퀘스트 상태 (QA-40 — 맵 입장 · 보스 처치 장면 조건): 0 = 안 받음 · 1 = 진행 중(진행 · 달성) · 2 = 완료</summary>
        public Func<int, int> QuestStage;

        public struct SelfInfo
        {
            public string Name;
            /// <summary>F-10: 장착 요괴병기 이름 (원작 장면 대사 %J 자리 — 지은 이름 ArmName, 없으면 요괴병기 이름)</summary>
            public string WeaponName;
            public byte Gender;
            public int Family, Weapon;
            public bool Armed;
            /// <summary>입은 의상 아이템 번호 (EquipRules.CostumeSlots 순서) — 장면 속 「나」 겉모습 (2026-11-30)</summary>
            public int[] Costumes;
        }
    }

    /// <summary>
    /// 맵 개체 찾기·투명도·동작 (trigger_cfg map · 장면 MMOT). 개체 키 = 원작 objectlist 순서 + 1 → 조립 프리팹 이름 "{키−1:D3}_{이름}" (MapAssembler).
    /// 원작 투명도 0 개체는 맵 조립 때 "Hidden" 아래 꺼진 채로 들어 있음 (MapAssembler — z-fighting·바닥 판정 밖).
    /// 원작: 0x557190(키, ARGB) — 상위 바이트 = 불투명도, 0x5572b0 = 개체 동작(OBJ_ON 등). 27 문서 §1-2·§2-2
    /// </summary>
    public static class QuestFxMap
    {
        static MapWalkArea s_for;
        static readonly Dictionary<int, GameObject> s_objs = new Dictionary<int, GameObject>();
        static readonly HashSet<string> s_warned = new HashSet<string>();
        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        static MaterialPropertyBlock s_mpb;

        static void Index()
        {
            var area = MapWalkArea.Current;
            if (area == s_for) return;
            s_for = area;
            s_objs.Clear();
            if (area == null) return;
            foreach (var t in area.GetComponentsInChildren<Transform>(true))
            {
                var n = t.name;
                int u = n.IndexOf('_');
                if (u < 3 || t.parent == null) continue;
                var pn = t.parent.name;
                if (pn != "Models" && pn != "Sprites" && pn != "Hidden") continue;   // 조립 개체는 이 셋 바로 아래
                if (!int.TryParse(n.Substring(0, u), out var idx)) continue;
                s_objs[idx + 1] = t.gameObject;
            }
        }

        public static GameObject Find(int key, string who)
        {
            Index();
            if (s_objs.TryGetValue(key, out var go) && go != null) return go;
            if (s_warned.Add($"{s_for?.MapId}|{key}"))
                Debug.LogError($"[GhostX] {who}: 맵 {s_for?.MapId} 에 개체 키 {key} 가 없음 (조립 프리팹 \"{key - 1:D3}_…\" — 원작 파일 없음이거나 맵을 다시 조립해야 함: 메뉴 GhostX/Map/맵 일괄 조립)");
            return null;
        }

        /// <summary>원작 ARGB 의 불투명도 적용. 0 = 숨김, 그 밖 = 보임 (255 미만이면 반투명 재질만 투명도 반영)</summary>
        public static void SetAlpha(int key, uint argb, string who)
        {
            var go = Find(key, who);
            if (go == null) return;
            int a = (int)(argb >> 24);
            if (a == 0) { go.SetActive(false); return; }
            go.SetActive(true);
            s_mpb ??= new MaterialPropertyBlock();
            bool any = false;
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                var m = r.sharedMaterial;
                if (m == null || !m.HasProperty(BaseColor)) continue;
                bool transparent = m.renderQueue >= 2450;
                if (!transparent) continue;
                var c = m.GetColor(BaseColor);
                r.GetPropertyBlock(s_mpb);
                s_mpb.SetColor(BaseColor, new Color(c.r, c.g, c.b, a / 255f));
                r.SetPropertyBlock(s_mpb);
                any = true;
            }
            if (a < 255 && !any && s_warned.Add($"alpha|{s_for?.MapId}|{key}"))
                Debug.LogWarning($"[GhostX] {who}: 맵 개체 {go.name} 는 불투명 재질이라 원작 불투명도 {a}/255 를 못 줌 → 불투명으로 보임");
        }

        static readonly int AddSmooth = Shader.PropertyToID("_GxAddSmooth");
        /// <summary>원작 강조 색 = 텍스처 단계 TFACTOR 0xff0000ff (파랑, 0x6748ca)</summary>
        static readonly Color HighlightColor = new Color(0f, 0f, 1f, 1f);

        /// <summary>
        /// 개체 강조 켜기·끄기 = 원작 0x557340(키, on) → 개체 +0x59d → 그리기 플래그 0x100 (0x544dd5) → 0x674810:
        /// 텍스처 단계 0 ADDSMOOTH(텍스처, 파랑) = 텍스처 + 파랑 − 텍스처×파랑 (빨강·초록 그대로, 파랑 가득). GX_Toon _GxAddSmooth 로 같은 식.
        /// 판 스프라이트(툰 아님)는 원작도 모델 그리기 경로가 아니라 해당 없음 → 툰 재질이 없으면 Warning.
        /// </summary>
        public static void SetHighlight(int key, bool on, string who)
        {
            var go = Find(key, who);
            if (go == null) return;
            s_mpb ??= new MaterialPropertyBlock();
            bool any = false;
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                var m = r.sharedMaterial;
                if (m == null || !m.HasProperty(AddSmooth)) continue;
                r.GetPropertyBlock(s_mpb);
                s_mpb.SetColor(AddSmooth, on ? HighlightColor : Color.clear);
                r.SetPropertyBlock(s_mpb);
                any = true;
            }
            if (!any && on && s_warned.Add($"hl|{s_for?.MapId}|{key}"))
                Debug.LogWarning($"[GhostX] {who}: 맵 개체 {go.name} 에 GX_Toon 재질이 없어 원작 강조(파랑 ADDSMOOTH)를 못 그림");
        }

        /// <summary>
        /// 개체 동작: [show] = 불투명 · [hide] = 숨김 · 그 밖(OBJ_ON · OBJ_OFF · OB_OPEN · OB_CLOSE) = 개체 모델의 그 이름 클립.
        /// OBJ_ON 은 반복(OBJ_OFF 도 있는 상태 쌍 모델은 끝 자세 유지 — F-11), 나머지는 끝 자세 유지 (추정 — 원작 개체 동작 반복 여부 미확인)
        /// </summary>
        public static void Motion(int key, string what, string who)
        {
            if (string.Equals(what, "show", StringComparison.OrdinalIgnoreCase)) { SetAlpha(key, 0xFFFFFFFFu, who); return; }
            if (string.Equals(what, "hide", StringComparison.OrdinalIgnoreCase)) { SetAlpha(key, 0u, who); return; }
            var go = Find(key, who);
            if (go == null) return;
            if (!go.activeSelf) go.SetActive(true);
            var anim = go.GetComponentInChildren<Animation>(true);
            // F-11 (게시판 #81, 12-05): OBJ_ON · OBJ_OFF 를 둘 다 가진 모델(봉인의 궤 b_sealmr_01 = 2초 열림 · 닫힘 자세, 레버 · 코어 컨테이너)은 상태 쌍 →
            //   OBJ_ON 도 끝 자세 유지. 반복하면 궤가 2초마다 다시 닫혀 es50 의 제니아를 가렸음. OBJ_ON 만 있는 모델(t_bostage_02)은 예전대로 반복
            bool statePair = false;
            if (anim != null) foreach (AnimationState s in anim) if (s.name.EndsWith("OBJ_OFF", StringComparison.OrdinalIgnoreCase)) { statePair = true; break; }
            if (anim != null)
                foreach (AnimationState s in anim)
                {
                    if (!s.name.EndsWith(what, StringComparison.OrdinalIgnoreCase)) continue;
                    s.wrapMode = string.Equals(what, "OBJ_ON", StringComparison.OrdinalIgnoreCase) && !statePair ? WrapMode.Loop : WrapMode.ClampForever;
                    anim.Stop(); s.time = 0f; anim.Play(s.name);
                    return;
                }
            if (s_warned.Add($"mot|{s_for?.MapId}|{key}|{what}"))
                Debug.LogError($"[GhostX] {who}: 맵 개체 {go.name} 에 동작 {what} 클립이 없음 (원작 개체 동작 — 맵 모델 반입 때 애니메이션 확인 필요) → 보이기만 함");
        }
    }

    /// <summary>
    /// 퀘스트 연출 카메라 흔들기 — 원작 0x667ff0(time, (120,120,120), val): 축마다 무작위 위상, 크기 val(m), 각속도 120 (HitFx.ShakeCamera 와 같은 해석 — 추정).
    /// 카메라(FollowCamera·장면 카메라)가 자리를 정한 뒤에 더함.
    /// </summary>
    [DefaultExecutionOrder(10001)]
    public sealed class QuestFxShake : MonoBehaviour
    {
        float _left, _dur, _w;
        Vector3 _amp, _phase, _applied, _setPos;

        public static void Begin(Camera cam, float seconds, Vector3 amp, float w)
        {
            if (cam == null) cam = Camera.main;
            if (cam == null) { Debug.LogError("[GhostX] 퀘스트 연출 흔들기: 카메라 없음"); return; }
            if (seconds <= 0f) return;
            var s = cam.GetComponent<QuestFxShake>();
            if (s == null) s = cam.gameObject.AddComponent<QuestFxShake>();
            s._dur = s._left = seconds; s._amp = amp; s._w = w;
            s._phase = new Vector3(UnityEngine.Random.Range(0f, 6.28f), UnityEngine.Random.Range(0f, 6.28f), UnityEngine.Random.Range(0f, 6.28f));
        }

        void LateUpdate()
        {
            if (_applied != Vector3.zero && transform.position == _setPos) transform.position -= _applied;
            _applied = Vector3.zero;
            if (_left <= 0f) return;
            _left -= Time.deltaTime;
            float t = _dur - _left;
            var o = new Vector3(Mathf.Sin(_w * t + _phase.x) * _amp.x, Mathf.Sin(_w * t + _phase.y) * _amp.y, Mathf.Sin(_w * t + _phase.z) * _amp.z);
            transform.position += o;
            _applied = o;
            _setPos = transform.position;
        }
    }
}
