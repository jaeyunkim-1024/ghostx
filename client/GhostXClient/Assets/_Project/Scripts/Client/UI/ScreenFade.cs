using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.UI
{
    /// <summary>
    /// 모든 맵 이동 공용 화면 전환 (사용자 지정 2026-11-28 — 원작과 다름: 원작은 D 를 누르면 화면이 번쩍이며 바로 바뀜, 04-포털_맵_표지.md §5-2).
    /// 페이드아웃 → (새 맵 씬 로드 · 내 캐릭터 스폰 · 카메라 자리잡기 · 원작 맵 프리팹 준비) → 다 끝난 뒤 페이드인.
    /// 서버 S2C_EnterMap 한 곳(NetPump)에서 부름. <b>마을↔마을(던전 · 몬스터 맵이 아닌 맵 사이) 이동에만</b> 씀 —
    /// 첫 입장 · 던전 입장/귀환은 원작처럼 바로 전환 (사용자 지정 2026-11-28: "던전은 원래처럼").
    ///
    /// 공개 API (다른 작업자용 — 미션 이동 등도 이것만 쓸 것)
    ///   ScreenFade.FadeOutSeconds / FadeInSeconds   — 시간 상수 (아웃 0.35초 · 인 0.45초)
    ///   ScreenFade.FadeOut(Action then)              — 화면을 점점 검게 덮고, 다 덮이면 then 실행 (이미 덮여 있으면 바로). then 은 한 번만
    ///   ScreenFade.MapReady()                        — 새 맵 진입이 다 끝났다는 신호 → 페이드인 시작 (TownController 가 카메라 첫 자리 뒤 부름)
    ///   ScreenFade.Busy                              — 덮이는 중·덮임·걷히는 중 (내 캐릭터 입력 막기용)
    ///   ScreenFade.Clear()                           — 즉시 걷음 (로그인 화면으로 돌아갈 때 등)
    /// 덮인 채 MapReady 가 MapReadyTimeout 초 안에 안 오면 Console Error 를 남기고 걷음 (화면이 영원히 검게 남지 않게 — 몰래 넘어가지 않음).
    /// </summary>
    public sealed class ScreenFade : MonoBehaviour
    {
        public const float FadeOutSeconds = 0.35f;
        public const float FadeInSeconds = 0.45f;
        /// <summary>덮인 뒤 새 맵 진입 신호를 기다리는 최대 시간 (초)</summary>
        public const float MapReadyTimeout = 20f;

        enum Phase { Clear, Out, Covered, In }

        static ScreenFade s_i;
        Phase _phase = Phase.Clear;
        float _alpha;
        float _coveredFor;
        Action _then;
        VisualElement _veil;
        UIDocument _doc;

        public static bool Busy => s_i != null && s_i._phase != Phase.Clear;

        static ScreenFade I
        {
            get
            {
                if (s_i != null) return s_i;
                var go = new GameObject("GhostX ScreenFade");
                DontDestroyOnLoad(go);
                s_i = go.AddComponent<ScreenFade>();
                s_i.Build();
                return s_i;
            }
        }

        public static void FadeOut(Action then)
        {
            var f = I;
            if (f._phase == Phase.Covered) { then?.Invoke(); return; }
            if (f._then != null && then != null)
            {
                // 덮이는 중에 또 부르면 앞 것을 먼저 실행해 버리지 않고 뒤 것만 남김 (맵 이동이 연달아 오면 마지막 것이 이김)
                Debug.LogWarning("[GhostX] 화면 전환: 덮이는 중에 다시 요청 → 마지막 요청만 실행");
            }
            f._then = then;
            f._phase = Phase.Out;
            f._coveredFor = 0f;
        }

        public static void MapReady()
        {
            if (s_i == null) return;
            if (s_i._phase == Phase.Covered) s_i._phase = Phase.In;   // 덮이는 중(Out)이면 then 이 아직 안 돌았으므로 무시
        }

        public static void Clear()
        {
            if (s_i == null) return;
            s_i._phase = Phase.Clear;
            s_i._then = null;
            s_i._alpha = 0f;
            s_i.Apply();
        }

        void Build()
        {
            // 런타임 UI Toolkit 패널을 따로 만들어 다른 모든 UI(HUD·창) 위에 그림
            var ps = ScriptableObject.CreateInstance<PanelSettings>();
            ps.name = "GhostX ScreenFade Panel";
            ps.sortingOrder = 30000;
            ps.scaleMode = PanelScaleMode.ConstantPixelSize;
            foreach (var other in Resources.FindObjectsOfTypeAll<PanelSettings>())
                if (other != ps && other.themeStyleSheet != null) { ps.themeStyleSheet = other.themeStyleSheet; break; }
            _doc = gameObject.AddComponent<UIDocument>();
            _doc.panelSettings = ps;
            var root = _doc.rootVisualElement;
            _veil = new VisualElement { name = "screen-fade", pickingMode = PickingMode.Ignore };
            _veil.style.position = Position.Absolute;
            _veil.style.left = 0; _veil.style.top = 0; _veil.style.right = 0; _veil.style.bottom = 0;
            _veil.style.backgroundColor = Color.black;
            root.Add(_veil);
            Apply();
        }

        void Apply()
        {
            if (_veil == null) return;
            _veil.style.opacity = _alpha;
            _veil.style.display = _alpha > 0.001f ? DisplayStyle.Flex : DisplayStyle.None;
            // 덮여 있는 동안은 클릭을 막음 (이전 맵 UI 를 누르지 않게)
            _veil.pickingMode = _alpha > 0.001f ? PickingMode.Position : PickingMode.Ignore;
        }

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            switch (_phase)
            {
                case Phase.Out:
                    _alpha = Mathf.MoveTowards(_alpha, 1f, dt / FadeOutSeconds);
                    if (_alpha >= 1f)
                    {
                        _phase = Phase.Covered;
                        var t = _then; _then = null;
                        try { t?.Invoke(); }
                        catch (Exception e) { Debug.LogException(e); }
                    }
                    break;
                case Phase.Covered:
                    _coveredFor += dt;
                    if (_coveredFor > MapReadyTimeout)
                    {
                        Debug.LogError($"[GhostX] 화면 전환: 새 맵 진입 완료 신호(ScreenFade.MapReady)가 {MapReadyTimeout:0}초 동안 없음 → 화면을 걷음. 맵 씬 로드·TownController 시작을 확인하세요");
                        _phase = Phase.In;
                    }
                    break;
                case Phase.In:
                    _alpha = Mathf.MoveTowards(_alpha, 0f, dt / FadeInSeconds);
                    if (_alpha <= 0f) _phase = Phase.Clear;
                    break;
            }
            Apply();
        }
    }
}
