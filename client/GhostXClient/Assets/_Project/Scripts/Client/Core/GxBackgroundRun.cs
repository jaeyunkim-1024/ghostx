using UnityEngine;

namespace GhostX.Client
{
    /// <summary>
    /// 창 포커스를 잃어도(Alt+Tab · 다른 창 클릭 · 최소화) 게임과 접속이 그대로 유지되게 (QA 3-2 #4, QA-C 2026-11-29).
    /// 원작 클라는 창을 바꿔도 접속이 유지됨 → 리메이크도 같게.
    /// - Player 설정 Run In Background 가 꺼져 있으면 Unity 가 포커스 잃을 때 프레임(Update)을 멈춤 → NetPump 처리가 멈추고
    ///   서버 무응답 30초(TcpGameServer IdleTimeoutSeconds)에 "응답이 없어 연결을 종료합니다" 로 끊겼음.
    ///   ProjectSettings runInBackground: 1 로 고쳤고, 여기서도 시작 때 한 번 더 켠다(에디터 Play · 릴리스 빌드 모두).
    /// - 하트비트(C2S_Ping)는 GameConnection 의 백그라운드 타이머가 보냄 → 메인 스레드 프레임과 무관.
    /// - 포커스를 잃은 동안만 프레임을 BackgroundFrameRate 로 제한(전력 · 발열), 돌아오면 원래 값으로.
    /// </summary>
    public sealed class GxBackgroundRun : MonoBehaviour
    {
        /// <summary>포커스 잃은 동안 프레임 상한 (원작 숫자 없음 — 게임 진행 · 접속 유지에 충분한 값)</summary>
        public const int BackgroundFrameRate = 30;

        static GxBackgroundRun _instance;
        int _savedFrameRate = -1;
        bool _limited;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Init()
        {
            if (!Application.runInBackground)
                Debug.LogWarning("[GhostX] Player 설정 Run In Background 가 꺼져 있음 → 코드로 켬 (Alt+Tab 때 게임 · 접속 유지). ProjectSettings 의 runInBackground: 1 을 확인하세요");
            Application.runInBackground = true;

            if (_instance != null) return;
            var go = new GameObject("GhostX BackgroundRun");
            DontDestroyOnLoad(go);
            _instance = go.AddComponent<GxBackgroundRun>();
        }

        void OnApplicationFocus(bool focus)
        {
            if (!focus)
            {
                if (_limited) return;
                _savedFrameRate = Application.targetFrameRate;
                Application.targetFrameRate = BackgroundFrameRate;
                _limited = true;
            }
            else Restore();
        }

        void Restore()
        {
            if (!_limited) return;
            Application.targetFrameRate = _savedFrameRate;
            _limited = false;
        }

        void OnDestroy()
        {
            Restore();
            if (_instance == this) _instance = null;
        }
    }
}
