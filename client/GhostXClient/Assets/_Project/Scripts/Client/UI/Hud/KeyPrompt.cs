using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// 출구·조사·대화 안내 「[D] 들어간다」 — 원작 info.png 칸(200×85)을 그대로 살려 선명하게 다시 그림 (DKEY 2026-11-28, 34-입장_D_안내.md).
    /// 사용자: "원작처럼 3D 입체 키캡이어야 하는데 평면 버튼으로 만들어 버렸다 → 원작 느낌을 최대한 살려 개선".
    ///  - 판: 원작 칸과 같은 흰 반투명(흰 · 알파 128/255) + 흰 테두리 + 둥근 모서리 — UI Toolkit 도형이라 배율과 무관하게 선명.
    ///  - 키캡: 원작 연두 입체 D 키캡 그림 그대로 (guide_key.png = info.png 1줄 키캡을 판 없이 잘라 Real-ESRGAN ×2,
    ///    tools/ui/import_guide_key.py). 칸 안 자리 (22,8) 70×72 = 원작 좌표.
    ///  - 글자: 원작 자리(칸 가운데 x 138 · y 42.5)·크기(글자 높이 약 15px)·검은색, 글꼴만 도현체(게임 전체 글꼴).
    ///    조사한다는 원작처럼 아래에 작은 부제 "누르고 있어야 작동됩니다!" + 밑줄.
    ///  - 원작 px 기준 크기 — 원작 HUD 칸(OriginalHud.Guide, 화면 배율 scale) 안에서 그대로 키워짐.
    /// 언제 뜨는지·문구·자리(원작 guide.xml, 화면 가운데 (−99,−42) = 캐릭터 머리 왼쪽)는 원작 그대로.
    /// 등장: 0.18초 페이드 + 6px 위로 (지난 디자인에서 이어받은 개선 — 원작은 바로 나타남). 사라짐: 0.15초 페이드 후 숨김.
    /// </summary>
    public sealed class KeyPrompt : VisualElement
    {
        /// <summary>원작 안내 문구 5종 (info.png 칸 글자 — 한국판 raw/interface 확인)</summary>
        public static readonly IReadOnlyList<string> Verbs = new[] { "나간다", "들어간다", "조사한다", "맵선택", "대화한다", ChooseVerb, HopVerb };

        /// <summary>
        /// 같은 맵 안 복귀 칸 (GitHub #40, 12-05 사용자 결정 — Shared InMapHopRules). 원작에 없는 리메이크 추가라 원작 info.png 칸 글자 없음 → 리메이크 문구
        /// </summary>
        public const string HopVerb = "이동한다";

        /// <summary>
        /// 튜토리얼 통제구역 요괴병기 고르기 (QA-T2 #16). 원작 info.png 칸에 없는 리메이크 문구(추정) — 원작은 D 안내 없이 가까이 가면 고름
        /// (중국판 hmzy.exe 11901 에 D 안내 0x4857b0 호출 없음 · tyro.png 칸 5 "Make choice by moving near"), 리메이크는 D 로 고름(결정 T7)이라
        /// es2 대사 「우리 중 하나를 데리고 나가 주세요」에 맞춤.
        /// </summary>
        public const string ChooseVerb = "데려간다";

        /// <summary>실행 키 (원작 keyinfo: D = 입장/실행). 키캡 그림에 D 가 그려져 있으므로 키를 바꾸면 그림도 바꿔야 함</summary>
        public const string ActionKey = "D";

        /// <summary>원작 칸 크기 (guide.xml target 200×85, 원작 px)</summary>
        public const float Width = 200f, Height = 85f;

        /// <summary>안내가 새로 보일 때 (문구). UI 소리 훅용</summary>
        public event Action<string> OnShown;

        const float ShowSec = 0.18f, HideSec = 0.15f, Rise = 6f;

        /// <summary>
        /// 원작 시트의 두 열(키캡 기울기만 다른 두 장)을 번갈아 보일 간격(초). 0 = 왼쪽 열만.
        /// 원작 간격 숫자는 exe 에서 못 찾음 → 사용자 결정 J3(2026-11-28): 켬, 0.5초 (34-입장_D_안내.md §4)
        /// </summary>
        static readonly float FrameSwapSec = 0.5f;

        const string KeyArt = "guide_key";
        // 원작 칸 화소 측정 (info.png 1줄): 안쪽 흰 255·알파 128, 테두리 흰 불투명 1~2px, 모서리 반지름 약 4px
        static readonly Color PlateBg = new Color(1f, 1f, 1f, 128f / 255f);
        static readonly Color PlateBorder = new Color(1f, 1f, 1f, 1f);
        static readonly Color TextColor = new Color(0.04f, 0.04f, 0.04f, 1f);

        readonly VisualElement _cap;
        readonly Label _verb, _sub;
        readonly Sprite[] _frames = new Sprite[2];
        string _current;
        int _frame;
        IVisualElementScheduledItem _hideJob, _swapJob;
        static bool s_artErr;

        public KeyPrompt()
        {
            pickingMode = PickingMode.Ignore;
            style.position = Position.Absolute;
            style.left = 0; style.top = 0;
            style.width = Width; style.height = Height;
            style.backgroundColor = PlateBg;
            style.borderTopWidth = 1.5f; style.borderBottomWidth = 1.5f; style.borderLeftWidth = 1.5f; style.borderRightWidth = 1.5f;
            style.borderTopColor = PlateBorder; style.borderBottomColor = PlateBorder; style.borderLeftColor = PlateBorder; style.borderRightColor = PlateBorder;
            style.borderTopLeftRadius = 4; style.borderTopRightRadius = 4; style.borderBottomLeftRadius = 4; style.borderBottomRightRadius = 4;

            // 원작 입체 키캡 (그림자 포함). 테두리 1.5 만큼 안쪽 좌표가 밀리므로 빼서 원작 칸 좌표에 맞춤
            _cap = new VisualElement { pickingMode = PickingMode.Ignore };
            _cap.style.position = Position.Absolute;
            _cap.style.left = 22f - 1.5f; _cap.style.top = 8f - 1.5f;
            _cap.style.width = 70f; _cap.style.height = 72f;
            Add(_cap);
            LoadFrames();
            SetFrame(0);

            // 원작 글자: 칸 x 105..170 · y 35..50 (가운데 138, 42.5) → 92..184 칸에 가운데 정렬
            _verb = MakeText(92f, 27f, 92f, 31f, 18f);
            Add(_verb);

            // 조사한다 부제 (원작 칸 2줄: x 90..194 · y 68..78, 밑줄 포함)
            _sub = MakeText(90f, 65f, 104f, 13f, 10f);
            _sub.text = "누르고 있어야 작동됩니다!";
            _sub.style.borderBottomWidth = 1f;
            _sub.style.borderBottomColor = new Color(0f, 0f, 0f, 0.75f);
            _sub.style.display = DisplayStyle.None;
            Add(_sub);

            style.transitionProperty = new List<StylePropertyName> { new StylePropertyName("opacity"), new StylePropertyName("translate") };
            style.transitionDuration = new List<TimeValue> { new TimeValue(ShowSec, TimeUnit.Second), new TimeValue(ShowSec, TimeUnit.Second) };
            style.transitionTimingFunction = new List<EasingFunction> { new EasingFunction(EasingMode.EaseOutCubic), new EasingFunction(EasingMode.EaseOutCubic) };

            style.opacity = 0f;
            style.translate = new Translate(0, Rise);
            style.display = DisplayStyle.None;
        }

        static Label MakeText(float left, float top, float w, float h, float size)
        {
            var l = new Label { pickingMode = PickingMode.Ignore };
            var s = l.style;
            s.position = Position.Absolute;
            s.left = left - 1.5f; s.top = top - 1.5f; s.width = w; s.height = h;
            s.marginLeft = 0; s.marginRight = 0; s.marginTop = 0; s.marginBottom = 0;
            s.paddingLeft = 0; s.paddingRight = 0; s.paddingTop = 0; s.paddingBottom = 0;
            s.unityTextAlign = TextAnchor.MiddleCenter;
            s.fontSize = size;
            s.color = TextColor;
            s.whiteSpace = WhiteSpace.NoWrap;
            return l;
        }

        /// <summary>guide_key.png = [왼쪽 열 | 오른쪽 열] 두 장 가로. 텍스처 절반씩 잘라 씀 (업스케일 배율과 무관)</summary>
        void LoadFrames()
        {
            var t = HudArt.Tex(KeyArt);   // 없으면 HudArt 가 Error 를 남김
            if (t == null)
            {
                if (!s_artErr)
                {
                    s_artErr = true;
                    Debug.LogError("[GhostX] 출구 안내 키캡 그림이 없어 키캡이 안 보임 → python -I tools/ui/import_guide_key.py (03.Dev/ghostx 에서)");
                }
                return;
            }
            float half = t.width / 2f;
            for (int i = 0; i < 2; i++)
                _frames[i] = Sprite.Create(t, new Rect(i * half, 0, half, t.height), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
        }

        void SetFrame(int i)
        {
            _frame = i;
            var sp = _frames[i];
            _cap.style.backgroundImage = sp != null ? new StyleBackground(sp) : new StyleBackground(StyleKeyword.None);
        }

        /// <summary>verb = 원작 문구 5종 중 하나. null(또는 모르는 문구) 이면 숨김</summary>
        public void Set(string verb)
        {
            if (verb != null && !Contains(verb))
            {
                Debug.LogError($"[GhostX] 출구 안내: 모르는 문구 '{verb}' (지원: {string.Join(", ", Verbs)})");
                verb = null;
            }
            if (verb == _current) return;
            bool wasHidden = _current == null;
            _current = verb;

            if (verb == null)
            {
                style.opacity = 0f;
                style.translate = new Translate(0, Rise * 0.6f);
                _swapJob?.Pause();
                _hideJob?.Pause();
                _hideJob = schedule.Execute(() => { if (_current == null) style.display = DisplayStyle.None; }).StartingIn((long)(HideSec * 1000));
                return;
            }

            _hideJob?.Pause();
            _verb.text = verb;
            _sub.style.display = verb == "조사한다" ? DisplayStyle.Flex : DisplayStyle.None;
            if (wasHidden)
            {
                SetFrame(0);
                if (FrameSwapSec > 0f)
                {
                    long ms = (long)(FrameSwapSec * 1000);
                    if (_swapJob == null) _swapJob = schedule.Execute(() => SetFrame(1 - _frame)).Every(ms).StartingIn(ms);
                    else _swapJob.Resume();
                }
                // 아래서 살짝 올라오며 나타남: 첫 프레임은 시작값, 다음 프레임에 목표값 (전환이 걸리게)
                style.display = DisplayStyle.Flex;
                style.opacity = 0f;
                style.translate = new Translate(0, Rise);
                schedule.Execute(() =>
                {
                    if (_current == null) return;
                    style.opacity = 1f;
                    style.translate = new Translate(0, 0);
                });
            }
            OnShown?.Invoke(verb);
        }

        static bool Contains(string verb)
        {
            foreach (var v in Verbs) if (v == verb) return true;
            return false;
        }
    }
}
