using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.UI
{
    /// <summary>UI Toolkit 코드로 화면을 만들 때 쓰는 작은 도우미 (어두운 테마는 ClientTheme.tss)</summary>
    public static class UiKit
    {
        public static readonly Color Text = new Color(0.92f, 0.92f, 0.92f);
        public static readonly Color Dim = new Color(0.7f, 0.72f, 0.76f);
        public static readonly Color Notice = new Color(0.98f, 0.85f, 0.35f);
        public static readonly Color Error = new Color(1f, 0.45f, 0.45f);
        public static readonly Color PanelBg = new Color(0.08f, 0.09f, 0.11f, 0.92f);

        /// <summary>한글 OS 글꼴 (빌드 전 정식 글꼴은 Pretendard 예정 — 설계 결정)</summary>
        public static void SetKoreanFont(VisualElement root)
        {
            try
            {
                var font = Font.CreateDynamicFontFromOSFont(new[] { "Malgun Gothic", "맑은 고딕", "Noto Sans CJK KR", "Apple SD Gothic Neo" }, 16);
                if (font != null) root.style.unityFontDefinition = FontDefinition.FromFont(font);
            }
            catch (Exception e) { Debug.LogWarning("[GhostX] 한글 글꼴 설정 실패: " + e.Message); }
        }

        public static VisualElement Panel(float width)
        {
            var p = new VisualElement();
            var s = p.style;
            s.width = width;
            s.backgroundColor = PanelBg;
            s.paddingLeft = 20; s.paddingRight = 20; s.paddingTop = 16; s.paddingBottom = 16;
            s.borderTopLeftRadius = 8; s.borderTopRightRadius = 8; s.borderBottomLeftRadius = 8; s.borderBottomRightRadius = 8;
            s.color = Text;
            s.fontSize = 15;
            return p;
        }

        /// <summary>화면 가운데 정렬 컨테이너</summary>
        public static VisualElement Center(VisualElement root)
        {
            var c = new VisualElement();
            c.style.position = Position.Absolute;
            c.style.left = 0; c.style.right = 0; c.style.top = 0; c.style.bottom = 0;
            c.style.alignItems = Align.Center;
            c.style.justifyContent = Justify.Center;
            root.Add(c);
            return c;
        }

        /// <summary>
        /// 가운데 정렬 + 화면보다 길면 세로 스크롤 (Boot 화면용 — Game 뷰가 작아도 아래 버튼이 잘리지 않게).
        /// 내용이 짧으면 화면 높이만큼 늘려 가운데에 둔다.
        /// </summary>
        public static VisualElement ScrollCenter(VisualElement root)
        {
            var sv = new ScrollView(ScrollViewMode.Vertical);
            sv.style.position = Position.Absolute;
            sv.style.left = 0; sv.style.right = 0; sv.style.top = 0; sv.style.bottom = 0;
            sv.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            var c = new VisualElement();
            c.style.alignItems = Align.Center;
            c.style.justifyContent = Justify.Center;
            c.style.paddingTop = 16; c.style.paddingBottom = 16;
            sv.Add(c);
            sv.contentViewport.RegisterCallback<GeometryChangedEvent>(e => c.style.minHeight = e.newRect.height);
            root.Add(sv);
            return c;
        }

        public static Label Title(string text)
        {
            var l = new Label(text);
            l.style.fontSize = 22;
            l.style.unityFontStyleAndWeight = FontStyle.Bold;
            l.style.marginBottom = 12;
            return l;
        }

        public static Label Line(string text, Color? color = null)
        {
            var l = new Label(text);
            l.style.whiteSpace = WhiteSpace.Normal;
            if (color.HasValue) l.style.color = color.Value;
            return l;
        }

        public static TextField Field(string label, bool password = false, int maxLength = 64)
        {
            var f = new TextField(label) { isPasswordField = password, maxLength = maxLength };
            f.labelElement.style.minWidth = 110;
            f.labelElement.style.width = 110;
            f.style.marginBottom = 6;
            return f;
        }

        public static Button Btn(string text, Action onClick, bool primary = false)
        {
            var b = new Button(onClick) { text = text };
            b.style.height = 34;
            b.style.marginTop = 6;
            if (primary) b.AddToClassList("gx-primary");
            return b;
        }

        public static VisualElement Row()
        {
            var r = new VisualElement();
            r.style.flexDirection = FlexDirection.Row;
            r.style.alignItems = Align.Center;
            return r;
        }
    }
}
