using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// 출구·조사·대화 안내 「[D] 들어간다」 — 사용자 결정(2026-11-26): 원작 info.png 대신 세련된 새 디자인.
    /// 언제 뜨는지·문구·자리(원작 guide.xml, 캐릭터 머리 왼쪽)는 원작 그대로, 겉모습만 프로젝트 UI(Pretendard·UiKit 색) 로 다시 그림.
    /// 비트맵 없이 UI Toolkit 도형만 써서 해상도와 무관하게 선명. 밝은 마을·어두운 던전 모두에서 읽히게 어두운 반투명 판 + 밝은 글자 + 외곽선.
    /// 등장: 0.18초 페이드 + 6px 위로. 사라짐: 0.15초 페이드 후 숨김.
    /// </summary>
    public sealed class KeyPrompt : VisualElement
    {
        /// <summary>원작 안내 문구 5종 (info.png 칸 글자 — 한국판 raw/interface 확인)</summary>
        public static readonly IReadOnlyList<string> Verbs = new[] { "나간다", "들어간다", "조사한다", "맵선택", "대화한다" };

        /// <summary>실행 키 (원작 keyinfo: D = 입장/실행). 키 설정 기능이 생기면 여기만 바꿈</summary>
        public const string ActionKey = "D";

        /// <summary>안내가 새로 보일 때 (문구). UI 소리 훅용</summary>
        public event Action<string> OnShown;

        const float ShowSec = 0.18f, HideSec = 0.15f, Rise = 6f;

        static readonly Color PlateBg = new Color(0.05f, 0.06f, 0.08f, 0.78f);
        static readonly Color PlateBorder = new Color(1f, 1f, 1f, 0.16f);
        static readonly Color CapTop = new Color(0.96f, 0.97f, 0.99f, 1f);
        static readonly Color CapEdge = new Color(0.62f, 0.66f, 0.74f, 1f);   // 아래쪽 두꺼운 테두리 = 키캡 입체감
        static readonly Color CapText = new Color(0.10f, 0.11f, 0.14f, 1f);

        readonly Label _key, _verb;
        string _current;
        IVisualElementScheduledItem _hideJob;

        public KeyPrompt()
        {
            pickingMode = PickingMode.Ignore;
            style.position = Position.Absolute;
            style.flexDirection = FlexDirection.Row;
            style.alignItems = Align.Center;
            style.paddingLeft = 6; style.paddingRight = 14; style.paddingTop = 6; style.paddingBottom = 6;
            style.backgroundColor = PlateBg;
            Radius(this, 20);
            Border(this, 1, PlateBorder, PlateBorder);

            _key = new Label(ActionKey) { pickingMode = PickingMode.Ignore };
            var k = _key.style;
            k.width = 30; k.height = 30;
            k.unityTextAlign = TextAnchor.MiddleCenter;
            k.fontSize = 17;
            k.unityFontStyleAndWeight = FontStyle.Bold;
            k.color = CapText;
            k.backgroundColor = CapTop;
            Radius(_key, 7);
            Border(_key, 1, CapEdge, CapEdge);
            k.borderBottomWidth = 3;   // 눌리는 키 느낌
            k.marginRight = 10;
            k.paddingTop = 0; k.paddingBottom = 2;
            Add(_key);

            _verb = new Label { pickingMode = PickingMode.Ignore };
            var v = _verb.style;
            v.fontSize = 18;
            v.unityFontStyleAndWeight = FontStyle.Bold;
            v.color = new Color(1f, 1f, 1f, 0.97f);
            v.unityTextOutlineColor = new Color(0f, 0f, 0f, 0.55f);
            v.unityTextOutlineWidth = 0.6f;
            v.letterSpacing = 0.5f;
            Add(_verb);

            style.transitionProperty = new List<StylePropertyName> { new StylePropertyName("opacity"), new StylePropertyName("translate") };
            style.transitionDuration = new List<TimeValue> { new TimeValue(ShowSec, TimeUnit.Second), new TimeValue(ShowSec, TimeUnit.Second) };
            style.transitionTimingFunction = new List<EasingFunction> { new EasingFunction(EasingMode.EaseOutCubic), new EasingFunction(EasingMode.EaseOutCubic) };

            style.opacity = 0f;
            style.translate = new Translate(0, Rise);
            style.display = DisplayStyle.None;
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
                _hideJob?.Pause();
                _hideJob = schedule.Execute(() => { if (_current == null) style.display = DisplayStyle.None; }).StartingIn((long)(HideSec * 1000));
                return;
            }

            _hideJob?.Pause();
            _verb.text = verb;
            if (wasHidden)
            {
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

        static void Radius(VisualElement e, float r)
        {
            e.style.borderTopLeftRadius = r; e.style.borderTopRightRadius = r;
            e.style.borderBottomLeftRadius = r; e.style.borderBottomRightRadius = r;
        }

        static void Border(VisualElement e, float w, Color top, Color bottom)
        {
            e.style.borderTopWidth = w; e.style.borderLeftWidth = w; e.style.borderRightWidth = w; e.style.borderBottomWidth = w;
            e.style.borderTopColor = top; e.style.borderLeftColor = top; e.style.borderRightColor = top; e.style.borderBottomColor = bottom;
        }
    }
}
