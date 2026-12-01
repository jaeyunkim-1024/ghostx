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

        /// <summary>
        /// 한글 글꼴 = Pretendard (사용자 결정, HANDOFF §6. SIL OFL — Assets/_Project/Fonts/Pretendard_OFL_LICENSE.txt).
        /// UI Toolkit 은 FontAsset(SDF)이 있어야 글자를 그린다 — OS 글꼴 이름만 주면 "No Font Asset has been assigned" 로 글자가 안 나옴.
        /// 그래서 프로젝트 안 글꼴 파일(Resources/GhostXFonts)로 동적 FontAsset 을 만들고, 없는 글자는 OS 의
        /// Pretendard JP → Noto Sans CJK KR → 맑은 고딕 순서로 대체.
        /// </summary>
        public static void SetKoreanFont(VisualElement root)
        {
            var fa = KoreanFontAsset();
            if (fa != null) root.style.unityFontDefinition = FontDefinition.FromSDFFont(fa);
        }

        static UnityEngine.TextCore.Text.FontAsset s_fa, s_faBold;
        static bool s_tried;

        /// <summary>게임 전체 기본 글꼴 (Resources 경로, 확장자 없이). 도현체 — SIL OFL, Assets/_Project/Fonts/*-OFL.txt</summary>
        public const string MainFont = "GhostXFonts/DoHyeon-Regular";

        /// <summary>Pretendard 보통 굵기 FontAsset (한 번 만들어 같이 씀)</summary>
        public static UnityEngine.TextCore.Text.FontAsset KoreanFontAsset()
        {
            if (s_tried) return s_fa;
            s_tried = true;
            try
            {
                // 게임 전체 글꼴 = 도현체 (사용자 결정 2026-11-26: 이름표 시안에서 고르고 "모든 곳에 도입").
                // 도현체는 굵기가 하나뿐이라 굵게(Bold)도 같은 글꼴. 도현체에 없는 글자는 Pretendard → OS 글꼴 순서로 대체
                s_fa = Make(MainFont);
                s_faBold = s_fa;
                if (s_fa == null) { Debug.LogError($"[GhostX] 글꼴 파일 없음: Assets/_Project/Fonts/Resources/{MainFont}.ttf → 글자가 안 그려짐"); return null; }
                var fb = new System.Collections.Generic.List<UnityEngine.TextCore.Text.FontAsset>();
                var pre = Make("GhostXFonts/Pretendard-Regular");
                if (pre != null) fb.Add(pre);
                else Debug.LogError("[GhostX] 대체 글꼴 파일 없음: Assets/_Project/Fonts/Resources/GhostXFonts/Pretendard-Regular.otf");
                // OS 에 설치된 글꼴만 시도 — 없는 이름으로 CreateFontAsset 을 부르면 Console 에
                // "Unable to find a font file with the specified Family Name [Pretendard JP]" 경고가 찍힘
                var installed = new System.Collections.Generic.HashSet<string>(Font.GetOSInstalledFontNames(), StringComparer.OrdinalIgnoreCase);
                foreach (var fam in new[] { "Pretendard JP", "Noto Sans CJK KR", "Noto Sans KR", "Malgun Gothic" })
                {
                    // 맑은 고딕은 Windows 기본 글꼴 (한국어 OS 는 목록에 "맑은 고딕" 으로 나올 수 있어 이름 검사 생략)
                    if (fam != "Malgun Gothic" && !installed.Contains(fam) && !installed.Contains(fam + " Regular")) continue;
                    try { var os = UnityEngine.TextCore.Text.FontAsset.CreateFontAsset(fam, "Regular"); if (os != null) fb.Add(os); }
                    catch (Exception) { /* 만들기 실패하면 건너뜀 */ }
                }
                s_fa.fallbackFontAssetTable = fb;
                // 굵게(FontStyle.Bold)여도 도현체 그대로 (가짜 굵게로 뭉개지지 않게 굵기 표에 같은 글꼴 등록)
                var table = s_fa.fontWeightTable;
                if (table != null && table.Length > 7) table[7].regularTypeface = s_fa;
            }
            catch (Exception e) { Debug.LogError("[GhostX] 한글 글꼴 FontAsset 만들기 실패: " + e); }
            return s_fa;
        }

        static UnityEngine.TextCore.Text.FontAsset Make(string resPath)
        {
            var font = Resources.Load<Font>(resPath);
            if (font == null) return null;
            var fa = UnityEngine.TextCore.Text.FontAsset.CreateFontAsset(font);
            if (fa != null) fa.name = font.name;
            return fa;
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

        /// <summary>한 줄 + 칸을 넘치면 말줄임(…) — 줄바꿈·칸 밖 넘침 없음 (시드 이름 "비류(GX-101W)" 등 긴 이름 칸 공용)</summary>
        public static T Ellipsis<T>(T e) where T : VisualElement
        {
            e.style.whiteSpace = WhiteSpace.NoWrap;
            e.style.overflow = Overflow.Hidden;
            e.style.textOverflow = TextOverflow.Ellipsis;
            e.style.flexShrink = 1;
            e.style.minWidth = 0;
            return e;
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

        // ---- 포커스 판정 공통 (피드백 #48 · #49, 2026-12-02) ----
        // Unity 6 의 TextField 는 Focus() 하면 실제 포커스가 안쪽 글자 칸(unity-text-input)에 잡힌다 →
        // focusedElement == textField 로 비교하면 입력 중인데도 false. 채팅 · 상점 · 도감 · 소셜 입력칸이 모두 이 두 함수로 같은 기준을 씀.

        /// <summary>포커스가 이 요소 자신 또는 그 안쪽 요소(TextField 의 안쪽 글자 칸 등)에 있는지</summary>
        public static bool HasFocusWithin(VisualElement e)
        {
            var f = e?.focusController?.focusedElement as VisualElement;
            return f != null && (f == e || e.Contains(f));
        }

        /// <summary>root 안(root 포함)의 글 입력칸(TextField · 그 안쪽 글자 칸)에 포커스가 있는지 — 다른 창의 입력칸은 세지 않음</summary>
        public static bool TextFocusWithin(VisualElement root)
        {
            var f = root?.focusController?.focusedElement as VisualElement;
            if (f == null || !(f == root || root.Contains(f))) return false;
            return f is TextField || f.GetFirstAncestorOfType<TextField>() != null;
        }
    }
}
