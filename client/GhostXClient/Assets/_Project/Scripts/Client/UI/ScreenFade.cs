using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.UI
{
    /// <summary>
    /// 모든 맵 이동 공용 화면 전환 (사용자 지정 2026-11-28 — 원작과 다름: 원작은 D 를 누르면 화면이 번쩍이며 바로 바뀜, 04-포털_맵_표지.md §5-2).
    /// 페이드아웃 → (새 맵 씬 로드 · 내 캐릭터 스폰 · 카메라 자리잡기 · 원작 맵 프리팹 준비) → 다 끝난 뒤 페이드인.
    /// 서버 S2C_EnterMap 한 곳(NetPump.FadeOnEnter)에서 부름. QA 37 (사용자 2026-11-29 "비슷한 곳 전부 공통"): 맵이 바뀌는 이동은 전부 기본 페이드,
    /// 예외는 첫 입장 · 마을/필드 → 미션(던전) 입장 둘뿐 (사용자 지정 2026-11-28: "던전은 원래처럼"). 이벤트 장면 시작 · 끝도 같은 페이드(Transition).
    ///
    /// 공개 API (다른 작업자용 — 미션 이동 등도 이것만 쓸 것)
    ///   ScreenFade.FadeOutSeconds / FadeInSeconds   — 시간 상수 (아웃 0.35초 · 인 0.45초)
    ///   ScreenFade.FadeOut(Action then)              — 화면을 점점 검게 덮고, 다 덮이면 then 실행 (이미 덮여 있으면 바로). then 은 한 번만
    ///   ScreenFade.MapReady()                        — 새 맵 진입이 다 끝났다는 신호 → 페이드인 시작 (TownController 가 카메라 첫 자리 뒤 부름)
    ///   ScreenFade.Busy                              — 덮이는 중·덮임·걷히는 중 (내 캐릭터 입력 막기용)
    ///   ScreenFade.Clear()                           — 즉시 걷음 (로그인 화면으로 돌아갈 때 등)
    ///   ScreenFade.Transition(Action swap, hold)     — 같은 맵 안 화면 전환(이벤트 장면 시작 · 끝, QA 37): 페이드아웃 → swap → hold 초 뒤 저절로 페이드인.
    ///                                                  맵 이동 페이드가 이미 진행 중이면(덮이는 중 · 덮임 · 걷히는 중) 겹치지 않게 swap 만 바로 (페이드 한 번만 보임)
    ///   ScreenFade.HoldCovered(seconds)              — 지금 덮여 있으면 그만큼 더 덮어 둠 (곧 맵 이동이 올 때 — 장면 끝 → 서버 이동이 페이드 한 번으로 이어지게)
    /// 덮인 채 MapReady 가 MapReadyTimeout 초 안에 안 오면 Console Error 를 남기고 걷음 (화면이 영원히 검게 남지 않게 — 몰래 넘어가지 않음).
    /// QA 37 (사용자 2026-11-29): 맵 이동은 예외 둘(첫 입장 · 마을/필드 → 미션 입장)만 빼고 전부 페이드 — 규칙은 NetPump S2C_EnterMap 한 곳(FadeOnEnter).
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
        bool _autoReveal;      // Transition: MapReady 를 기다리지 않고 _revealAt 초 덮인 뒤 저절로 걷음
        float _revealAt;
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
            f._autoReveal = false;   // 맵 이동: 새 맵 진입 신호(MapReady)까지 덮어 둠 — 장면 전환의 저절로 걷기는 취소
            if (f._phase == Phase.Covered) { then?.Invoke(); return; }
            if (f._phase == Phase.In) { f._phase = Phase.Out; f._then = then; f._coveredFor = 0f; return; }   // 걷히는 중이면 지금 어두운 정도에서 다시 덮음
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
            if (s_i._phase == Phase.Covered && !s_i._autoReveal) s_i._phase = Phase.In;   // 덮이는 중(Out)이면 then 이 아직 안 돌았으므로 무시
        }

        /// <summary>
        /// 같은 맵 안 화면 전환 (QA 37 — 이벤트 장면 시작 · 끝): 페이드아웃 → swap → hold 초 덮인 뒤 저절로 페이드인.
        /// 이미 다른 전환(맵 이동 페이드 등)이 진행 중이면 swap 만 바로 실행 — 연달아 오는 전환이 페이드 한 번으로 보이게
        /// </summary>
        public static void Transition(Action swap, float hold = 0f)
        {
            var f = I;
            if (f._phase != Phase.Clear)
            {
                try { swap?.Invoke(); }
                catch (Exception e) { Debug.LogException(e); }
                if (f._phase == Phase.Covered && f._autoReveal) f._revealAt = Mathf.Max(f._revealAt, f._coveredFor + hold);
                return;
            }
            f._then = () => { f._autoReveal = true; f._revealAt = hold; swap?.Invoke(); };
            f._phase = Phase.Out;
            f._coveredFor = 0f;
        }

        /// <summary>지금 덮여 있는(장면 전환으로) 화면을 seconds 초 더 덮어 둠 — 곧 서버 맵 이동이 오는 때(튜토리얼 끝 → 미션 1). 안 오면 그 뒤 저절로 걷힘</summary>
        public static void HoldCovered(float seconds)
        {
            if (s_i == null || s_i._phase != Phase.Covered || !s_i._autoReveal) return;
            s_i._revealAt = Mathf.Max(s_i._revealAt, s_i._coveredFor + seconds);
        }

        /// <summary>덮여 있으면 hold 초 뒤 저절로 걷고, 덮이는 중이었으면 바로 걷음 (로그인 · 캐릭터 선택 화면으로 돌아갈 때 — 검게 남지 않게, 페이드인으로 보여 줌)</summary>
        public static void RevealSoon(float hold)
        {
            if (s_i == null) return;
            if (s_i._phase == Phase.Covered) { s_i._autoReveal = true; s_i._revealAt = s_i._coveredFor + hold; s_i._then = null; return; }
            Clear();
        }

        // ------------------------------------------------------------------ 게임 종료 페이드 (QA 53, 사용자 2026-11-29 "게임 종료 될때도 페이드아웃되게")
        // 모든 종료 경로(ESC 메뉴 [게임 종료] · 시작화면 [종료] · 창 X · Alt+F4)가 여기로: 페이드아웃이 끝나면 서버 연결 끊기(로그아웃) → 종료.
        // 창 X · Alt+F4 = Application.wantsToQuit 로 한 번 막고 페이드. 페이드 중 다시 누르면 바로 종료, 상한 QuitTimeout 초가 지나도 끝나지 않으면 그냥 종료(무한 대기 없음).
        /// <summary>종료 페이드 상한 (초) — 페이드아웃 0.35초 + 여유</summary>
        public const float QuitTimeout = 1.5f;
        static bool s_quitting, s_quitAllowed;
        static float s_quitDeadline;

        /// <summary>페이드아웃 뒤 게임 종료. 이미 종료 페이드 중이면 바로 종료</summary>
        public static void QuitFaded(string why)
        {
            if (s_quitting) { Debug.Log($"[GhostX] 게임 종료: 페이드 중 다시 요청({why}) → 바로 종료"); DoQuit(); return; }
            s_quitting = true;
            s_quitDeadline = Time.unscaledTime + QuitTimeout;
            Debug.Log($"[GhostX] 게임 종료 ({why}): 화면 페이드아웃 뒤 로그아웃 · 종료");
            FadeOut(DoQuit);
        }

        static void DoQuit()
        {
            if (s_quitAllowed) return;
            s_quitAllowed = true;
            var pump = GhostX.Client.Net.NetPump.Existing;
            if (pump != null) pump.Disconnect(null);   // 서버 연결 닫기 = 로그아웃 (로그인 화면으로 가지 않음)
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        /// <summary>에디터에서 도메인 다시 불러오기 없이 Play 를 다시 시작해도 지난 종료 상태가 남지 않게</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetQuit() { s_quitting = false; s_quitAllowed = false; }

#if !UNITY_EDITOR
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void HookQuit()
        {
            // 창 X · Alt+F4: 처음 한 번은 막고 페이드 → DoQuit 이 다시 Quit (그때는 통과)
            Application.wantsToQuit += () =>
            {
                if (s_quitAllowed) return true;
                QuitFaded("창 닫기 · Alt+F4");
                return s_quitAllowed;   // 페이드가 바로 끝난 경우(이미 덮임)엔 통과
            };
        }
#endif

        public static void Clear()
        {
            if (s_i == null) return;
            s_i._phase = Phase.Clear;
            s_i._autoReveal = false;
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
            root.pickingMode = PickingMode.Ignore;   // #49: 덮여 있지 않을 땐 이 패널이 클릭 · 키보드 포커스를 절대 안 가져감 (막는 건 veil 만)
            _veil =new VisualElement { name = "screen-fade", pickingMode = PickingMode.Ignore };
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
            if (s_quitting && !s_quitAllowed && Time.unscaledTime > s_quitDeadline)
            {
                Debug.LogWarning($"[GhostX] 게임 종료: 페이드가 {QuitTimeout}초 안에 안 끝남 → 바로 종료");
                DoQuit();
            }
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
                    if (_autoReveal)
                    {
                        if (_coveredFor >= _revealAt) { _autoReveal = false; _phase = Phase.In; }
                    }
                    else if (_coveredFor > MapReadyTimeout)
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
