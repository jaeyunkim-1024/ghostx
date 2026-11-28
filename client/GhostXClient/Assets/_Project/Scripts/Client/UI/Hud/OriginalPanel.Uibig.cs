using System;
using System.Collections.Generic;
using System.Xml;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// UIBIG (사용자 지시 2026-11-29 — 그래픽 개선, 원작 배치 · 동작 그대로): 원작 xml 팝업 창의 가독성.
    /// 근거 · 결정: 01.Rebuild/03.원작_동작_분석/23-원작_UI_창.md §10. 값 = UibigSettings 에셋 한 곳.
    /// - 창 배율: 화면 배율(높이 1080 기준)에 WindowScale 을 곱함. 원작 기준점(posoption) 둘레로 커지므로 같은 기준점 창끼리의 배치(가방 ↔ 정보 창 등)는 그대로.
    ///   화면에 맞춰 그리는 전체 화면 창(요괴병기 메뉴 · 큐브 · 미션 — 배율이 화면 높이 1080 기준보다 큼)과 다른 창 안에 든 창은 더 키우지 않음.
    /// - 글자: 공통 글꼴(도현체, UiKit.KoreanFontAsset) · 원작 크기 + FontDelta · 외곽선 · 아래 그림자(어두운 글자색은 제외).
    ///   칸 폭(원작 target rect — 같은 줄에 걸친 단추 앞까지)에 안 들어가면 그 칸만 0.5px 단위로 줄임(하한 MinFontPx · 원작 × MinFontRatio).
    ///   여러 줄 칸(줄바꿈 글)은 칸 높이에 맞춰 줄임. 글이 바뀔 때마다 다시 잼(값 · 이름 길이가 실행 중 바뀜).
    /// - 단추 글자: 원작 단추 그림에 박힌 글자는 업스케일로 뭉개져 안 읽힘 → 검은 알약 단추는 안쪽 판으로 덮고 같은 글자를 도현체로 다시 씀
    ///   (목록 Resources/GhostXSettings/uibig_button_captions.csv — 원작 1배 그림에서 읽은 글자 · 색). 원작 은색 테두리 · 누름 빛은 그대로 보임.
    /// - HUD(상태바 · 퀵바 · 채팅 · 미니맵 · 퀘스트 진행창 · D 안내 판 · 연출 · 지도)는 손대지 않음.
    /// </summary>
    public sealed partial class OriginalPanel
    {
        /// <summary>대상 아님 — 화면 고정 HUD · 연출 · 지도 · 오른쪽 클릭 메뉴 (tools/ui/check_uibig_text_fit.py HUD 와 같은 목록)</summary>
        static readonly HashSet<string> UibigHud = new HashSet<string>
        {
            "userbar", "quick", "chat", "phone_minimap", "progressquest", "phone_menu", "pet_skill", "guide", "quest_time",
            "mission_title", "missionscene_complete", "missionscene_fail", "missionscene_perfect", "targetmenu",
            "enemybar", "bossinfo", "hpwarn", "sysmsg", "tooltip", "worldzone", "zone_seoul", "zone_tibet",
        };

        sealed class UibigFit
        {
            public Label L;
            public float Nominal, Floor, BoxH;
            public string Last;
            public float LastW = -1f;
            public bool Settling;
        }

        sealed class UibigCaption
        {
            public string Text;
            public Color Color;
        }

        bool _uibigText, _uibigScale;
        List<UibigFit> _uibigFits;
        List<(XmlNode n, Label l)> _uibigTexts;     // 만들 때만 — 단추 자리를 다 모은 뒤 칸 폭을 정함
        List<RectInt> _uibigButtons;

        static Dictionary<string, UibigCaption> s_uibigCaptions;

        /// <summary>생성자 처음 — 이 창이 대상인지 · 공통 글꼴</summary>
        void UibigInit(VisualElement parent)
        {
            var st = UibigSettings.S;
            var key = WinDragKeyOf(Name);
            _uibigText = st.Enabled && !UibigHud.Contains(key);
            if (!_uibigText) return;
            bool nested = false;
            for (var a = parent; a != null; a = a.parent)
                if (a.name != null && a.name.StartsWith("orig-")) { nested = true; break; }   // 다른 창 안에 든 작은 창 = 바깥 창 배율을 따름
            _uibigScale = !nested;
            _uibigFits = new List<UibigFit>();
            _uibigTexts = new List<(XmlNode, Label)>();
            _uibigButtons = new List<RectInt>();
            var fa = UiKit.KoreanFontAsset();   // 게임 공통 글꼴 = 도현체 (HUD 이름표 · 상태바와 같은 파일)
            if (fa != null) Root.style.unityFontDefinition = FontDefinition.FromSDFFont(fa);
            else Debug.LogError($"[GhostX] 팝업 창 가독성: 공통 글꼴(도현체)을 못 불러옴 → {Name} 은 상속 글꼴로 그림");
        }

        /// <summary>생성자에서 원작 요소마다 (Build 뒤)</summary>
        void UibigNote(XmlNode n, string id, VisualElement e, bool hidden)
        {
            if (!_uibigText) return;
            var st = UibigSettings.S;
            switch (n.Name)
            {
                case "textout":
                    if (e is Label l) _uibigTexts.Add((n, l));
                    break;
                case "edit":
                    if (e is TextField tf)
                    {
                        float.TryParse(Child(n, "source/size"), out var size);
                        tf.style.fontSize = (size > 0 ? size : 12) + st.FontDelta;
                    }
                    break;
                case "button":
                {
                    var r = Rect(Child(n, "target/rect"));
                    if (r.width > 0 && r.height > 0) _uibigButtons.Add(r);
                    if (st.ButtonCaptions && !hidden && UibigCaptions().TryGetValue(id, out var cap)) UibigAddCaption(id, e, r, cap);
                    break;
                }
            }
        }

        /// <summary>생성자 끝 — 글자 칸 모양 · 크기 · 외곽선, 자동 축소 시작</summary>
        void UibigFinish()
        {
            if (!_uibigText) return;
            var st = UibigSettings.S;
            foreach (var (n, l) in _uibigTexts)
            {
                float.TryParse(Child(n, "source/size"), out var s0);
                if (s0 <= 0) s0 = 12;
                var r = Rect(Child(n, "target/rect"));
                int.TryParse(Child(n, "target/align"), out var align);
                float nominal = s0 + st.FontDelta;
                l.style.fontSize = nominal;
                UibigOutline(l);
                // 같은 줄에 걸친 단추 앞까지만 (원작 견본 글이 이미 그 단추에 닿으면 원작이 겹쳐 쓰는 자리 — 그대로)
                var (a, b) = UibigLimit(r, align, UibigSampleWidth(Child(n, "target/content"), s0));
                if (a != r.x || b != r.xMax) { l.style.left = a; l.style.width = b - a; }
                var f = new UibigFit { L = l, Nominal = nominal, Floor = Mathf.Min(nominal, Mathf.Max(st.MinFontPx, s0 * st.MinFontRatio)), BoxH = Mathf.Max(1, r.height) };
                _uibigFits.Add(f);
                UibigWatch(f);
            }
            _uibigTexts = null;
            _uibigButtons = null;
            if (_uibigFits.Count > 0) Root.schedule.Execute(UibigTick).Every(100);   // 코드가 label.text 를 바로 바꾸는 창도 있어 주기적으로 확인 (글이 그대로면 아무 일 없음)
        }

        /// <summary>
        /// 팝업 창 글자 모양 하나로 (값 글씨 · 단추 글자 · 가방 원/BP): 원작 창 틀 그림에 박힌 라벨("이름 :" · "레벨" · "HP :" · "힘" · "물리공격 :")이
        /// 굵은 흰 글자 + 어두운 테두리라, 값 글씨도 같은 계열로 — 도현체 굵게(SDF 굵기, 2026-11-29 사용자: "라벨과 수치 글씨가 너무 다르다") + 외곽선 + 아래 그림자
        /// (어두운 글자색은 외곽선 · 그림자 빼고 굵기만). 창 코드가 붙이는 글자도 같은 모양으로 쓸 수 있게 공개
        /// </summary>
        public static void UibigOutline(Label l)
        {
            var st = UibigSettings.S;
            if (l == null || !st.Enabled) return;
            if (st.ValueBold)
            {
                var fa = UibigValueFont();
                if (fa != null) { l.style.unityFontDefinition = FontDefinition.FromSDFFont(fa); l.style.unityFontStyleAndWeight = FontStyle.Bold; }
            }
            var c = l.style.color.keyword == StyleKeyword.Undefined && l.style.color.value.a > 0f ? l.style.color.value : Color.white;   // 색을 안 정한 글자 = 상속(흰색 계열)
            float luma = 0.299f * c.r + 0.587f * c.g + 0.114f * c.b;
            if (luma < st.DarkTextLuma) return;
            if (st.OutlinePx > 0f) { l.style.unityTextOutlineWidth = st.OutlinePx; l.style.unityTextOutlineColor = st.OutlineColor; }
            if (st.ShadowOffsetY > 0f) l.style.textShadow = new TextShadow { offset = new Vector2(0f, st.ShadowOffsetY), blurRadius = 0f, color = st.ShadowColor };
        }

        static UnityEngine.TextCore.Text.FontAsset s_uibigFont;
        static bool s_uibigFontMissing;

        /// <summary>
        /// 팝업 값 글씨 전용 도현체 SDF (이름표와 같은 고품질 샘플링). 도현체는 굵기가 하나라 굵게 = SDF 굵기(ValueBoldWeight),
        /// 굵게일 때 글자 사이 추가 간격(TextCore 기본 0.07em)은 ValueBoldSpacing 으로 줄여 칸 폭을 덜 먹게. 없는 글자는 공통 UI 글꼴로 대체
        /// </summary>
        static UnityEngine.TextCore.Text.FontAsset UibigValueFont()
        {
            if (s_uibigFont != null && s_uibigFont.material != null) return s_uibigFont;   // Play 를 끝내면 런타임 FontAsset 이 파괴됨 → 다시 만듦 (NamePlate 와 같은 이유)
            if (s_uibigFontMissing) return null;
            var font = Resources.Load<Font>(UiKit.MainFont);
            if (font == null) { s_uibigFontMissing = true; Debug.LogError($"[GhostX] 팝업 창 가독성: 값 글씨 글꼴 파일 없음 (Resources/{UiKit.MainFont}) → 상속 글꼴로 그림"); return null; }
            try
            {
                var st = UibigSettings.S;
                s_uibigFont = UnityEngine.TextCore.Text.FontAsset.CreateFontAsset(font, 96, 12, UnityEngine.TextCore.LowLevel.GlyphRenderMode.SDFAA, 2048, 2048);
                if (s_uibigFont == null) { s_uibigFontMissing = true; Debug.LogError("[GhostX] 팝업 창 가독성: 값 글씨 FontAsset 만들기 실패"); return null; }
                s_uibigFont.name = "Uibig_" + font.name;
                s_uibigFont.boldStyleWeight = st.ValueBoldWeight;
                s_uibigFont.boldStyleSpacing = st.ValueBoldSpacing;
                var ui = UiKit.KoreanFontAsset();
                if (ui != null) s_uibigFont.fallbackFontAssetTable = new List<UnityEngine.TextCore.Text.FontAsset> { ui };
            }
            catch (Exception e) { s_uibigFontMissing = true; s_uibigFont = null; Debug.LogError("[GhostX] 팝업 창 가독성: 값 글씨 FontAsset 만들기 실패 — " + e); }
            return s_uibigFont;
        }

        /// <summary>창 코드가 쓰는 실제 배율: Layout 에 넘긴 화면 배율 s → 이 창이 그려지는 배율 (s × WindowScale, 대상 아니면 s)</summary>
        public float EffectiveScale(float s, float h) => UibigEff(s, h);

        float UibigEff(float s, float h)
        {
            if (!_uibigScale) return s;
            var st = UibigSettings.S;
            if (!st.Enabled) return s;
            float hud = Mathf.Clamp(h / 1080f, 0.6f, 2f);
            if (s > hud * 1.02f) return s;   // 화면에 맞춰 그리는 전체 화면 창 (요괴병기 메뉴 · 큐브 · 미션) — 이미 화면을 채움
            return s * Mathf.Max(1f, st.WindowScale);
        }

        // ------------------------------------------------------------------ 자동 축소

        void UibigWatch(UibigFit f)
        {
            f.L.RegisterCallback<ChangeEvent<string>>(_ => UibigFitOne(f, true));
            f.L.RegisterCallback<GeometryChangedEvent>(_ => UibigFitOne(f, false));
        }

        void UibigTick()
        {
            if (_uibigFits == null) return;
            foreach (var f in _uibigFits) UibigFitOne(f, false);
        }

        /// <summary>SetText 뒤 바로 (OriginalPanel.cs)</summary>
        void UibigOnText(Label l)
        {
            if (_uibigFits == null || l == null) return;
            foreach (var f in _uibigFits) if (f.L == l) { UibigFitOne(f, true); return; }
        }

        void UibigFitOne(UibigFit f, bool textChanged)
        {
            var l = f.L;
            if (l.panel == null) return;
            string t = l.text ?? "";
            float w = l.resolvedStyle.width;
            if (float.IsNaN(w) || w <= 2f) return;
            bool changed = t != f.Last || Mathf.Abs(w - f.LastW) > 0.5f;
            if (!changed && !f.Settling) return;
            var st = UibigSettings.S;
            float cur = l.resolvedStyle.fontSize;
            if (cur <= 0f || float.IsNaN(cur)) return;
            if (t.Length == 0)
            {
                if (l.style.fontSize.value.value != f.Nominal) l.style.fontSize = f.Nominal;
                f.Last = t; f.LastW = w; f.Settling = false;
                return;
            }
            float avail = w - 2f * st.OutlinePx;
            if (l.resolvedStyle.whiteSpace == WhiteSpace.NoWrap)
            {
                // 한 줄: 폭은 글자 크기에 비례 → 지금 크기로 한 번 재고 비율로 맞춤
                var m = l.MeasureTextSize(t, 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined);
                if (m.x <= 0f || float.IsNaN(m.x)) return;
                float wNom = m.x * f.Nominal / cur;
                float size = f.Nominal;
                if (wNom > avail + 0.5f) size = Mathf.Max(f.Floor, Mathf.Floor(f.Nominal * avail / wNom * 2f) / 2f);
                if (Mathf.Abs(l.style.fontSize.value.value - size) > 0.01f) l.style.fontSize = size;
                f.Settling = false;
            }
            else
            {
                // 여러 줄: 줄바꿈이 달라져 비례하지 않음 → 글이 바뀌면 원래 크기부터, 칸 높이를 넘으면 0.5px 씩 (주기마다 한 단계)
                if (changed) { f.Settling = true; if (Mathf.Abs(l.style.fontSize.value.value - f.Nominal) > 0.01f) { l.style.fontSize = f.Nominal; f.Last = t; f.LastW = w; return; } }
                if (Mathf.Abs(cur - l.style.fontSize.value.value) > 0.01f) { f.Last = t; f.LastW = w; return; }   // 아직 새 크기가 안 들어감
                float boxH = l.resolvedStyle.height;
                if (float.IsNaN(boxH) || boxH <= 1f) boxH = f.BoxH;
                var m = l.MeasureTextSize(t, avail, VisualElement.MeasureMode.Exactly, 0f, VisualElement.MeasureMode.Undefined);
                if (m.y > boxH + 0.5f && cur > f.Floor) l.style.fontSize = Mathf.Max(f.Floor, cur - 0.5f);
                else f.Settling = false;
            }
            f.Last = t; f.LastW = w;
        }

        (int a, int b) UibigLimit(RectInt r, int align, float w0) => UibigLimitFor(r, align, w0, _uibigButtons);

        /// <summary>이 xml 창이 개편 대상이 아닌 HUD · 연출 · 지도인지 (에디터 검사도 씀)</summary>
        public static bool UibigIsHud(string xmlName) => UibigHud.Contains(WinDragKeyOf(xmlName));

        /// <summary>글자 칸 가로 범위에서 같은 줄에 걸친 단추 자리를 뺌 (check_uibig_text_fit.py limit · 에디터 검사와 같은 규칙)</summary>
        public static (int a, int b) UibigLimitFor(RectInt r, int align, float w0, IList<RectInt> buttons)
        {
            int x1 = r.x, x2 = r.xMax, a = x1, b = x2;
            float o0a = align == 1 ? (x1 + x2 - w0) * 0.5f : align == 2 ? x2 - w0 : x1;
            float o0b = o0a + w0;
            foreach (var bt in buttons)
            {
                if (bt.y >= r.yMax || bt.yMax <= r.y || bt.x >= x2 || bt.xMax <= x1) continue;
                if (bt.x <= x1 && bt.xMax >= x2) continue;                 // 단추 위에 얹힌 글자
                if (o0a < bt.xMax && bt.x < o0b) continue;                 // 원작 견본 글도 닿음 — 원작 배치 그대로
                if (align == 2) { if (bt.xMax <= x2) a = Mathf.Max(a, bt.xMax + 2); }
                else if (align == 1)
                {
                    float c = (x1 + x2) * 0.5f;
                    float half = bt.x >= c ? bt.x - 2 - c : c - (bt.xMax + 2);
                    half = Mathf.Max(0f, half);
                    a = Mathf.Max(a, Mathf.CeilToInt(c - half)); b = Mathf.Min(b, Mathf.FloorToInt(c + half));
                }
                else if (bt.x > x1) b = Mathf.Min(b, bt.x - 2);
            }
            return b - a > 4 ? (a, b) : (x1, x2);
        }

        /// <summary>원작 견본 글 폭 (원작 크기) — 단추 자리 판정용. 도현체 평균 글자 폭(크기 대비, 글꼴 파일에서 잼): 한글 0.77 · 공백 0.30 · 숫자/영문 0.50 · 기호 0.31
        /// (check_uibig_text_fit.py sample_w 와 같은 식 — 판정이 검사와 같게)</summary>
        public static float UibigSampleWidth(string content, float size)
        {
            if (string.IsNullOrEmpty(content)) return 0f;
            var t = System.Text.RegularExpressions.Regex.Replace(content, @"\[/?[a-zA-Z]+\]", "").Trim();
            float w = 0f;
            foreach (var ch in t) w += size * (ch >= 0x1100 ? 0.77f : ch == ' ' ? 0.30f : char.IsLetterOrDigit(ch) ? 0.50f : 0.31f);
            return w;
        }

        // ------------------------------------------------------------------ 단추 글자

        /// <summary>단추 글자 표 (id → 글자) — 에디터 검사용</summary>
        public static Dictionary<string, string> UibigCaptionTexts()
        {
            var d = new Dictionary<string, string>();
            foreach (var kv in UibigCaptions()) d[kv.Key] = kv.Value.Text;
            return d;
        }

        static Dictionary<string, UibigCaption> UibigCaptions()
        {
            if (s_uibigCaptions != null) return s_uibigCaptions;
            s_uibigCaptions = new Dictionary<string, UibigCaption>();
            var ta = Resources.Load<TextAsset>("GhostXSettings/uibig_button_captions");
            if (ta == null) { Debug.LogError("[GhostX] 팝업 창 가독성: 단추 글자 표 없음 (Resources/GhostXSettings/uibig_button_captions.csv) → 단추는 원작 그림 그대로"); return s_uibigCaptions; }
            foreach (var raw in ta.text.Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                var p = line.Split(',');
                if (p.Length < 3 || !ColorUtility.TryParseHtmlString("#" + p[2].Trim(), out var c))
                {
                    Debug.LogError($"[GhostX] 팝업 창 가독성: 단추 글자 표 줄을 읽지 못함 \"{line}\"");
                    continue;
                }
                s_uibigCaptions[p[0].Trim()] = new UibigCaption { Text = p[1].Trim(), Color = c };
            }
            return s_uibigCaptions;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void UibigResetSession() { s_uibigCaptions = null; s_uibigFontMissing = false; }   // Domain Reload 끈 Play 에서 표 · 글꼴을 다시 읽음

        void UibigAddCaption(string id, VisualElement b, RectInt r, UibigCaption cap) => AddButtonCaption(b, r.width, r.height, cap.Text, cap.Color, id);

        /// <summary>
        /// 단추 위에 안쪽 판(원작 글자 덮개) + 도현체 글자 — 원작 xml 단추는 표(uibig_button_captions.csv)로 자동, 창 코드가 직접 만든 원작 그림 단추도
        /// 이걸 부르면 같은 규칙(여백 · 굵기 · 외곽선 · 자동 축소 · 올림/누름/막힘 색)이 걸림. b = 단추 요소(이 창 Root 안, 원작 px 크기 w × h),
        /// dimId = SetDim 으로 막힘 표시를 받을 원작 id (없으면 null). 누름 처리는 단추 그대로(자식은 누름을 받지 않음)
        /// </summary>
        public void AddButtonCaption(VisualElement b, float w, float h, string text, Color color, string dimId = null)
        {
            if (b == null) { Debug.LogError($"[GhostX] 팝업 창 가독성: {Name} 단추 글자 \"{text}\" — 단추 요소가 없음"); return; }
            if (_uibigFits == null)
            {
                _uibigFits = new List<UibigFit>();
                Root.schedule.Execute(UibigTick).Every(100);
            }
            var r = new RectInt(0, 0, Mathf.RoundToInt(w), Mathf.RoundToInt(h));
            var cap = new UibigCaption { Text = text ?? "", Color = color };
            string id = dimId ?? "";
            var st = UibigSettings.S;
            float inset = Mathf.Max(2f, r.height * st.PlateInset);
            float innerH = Mathf.Max(4f, r.height - 2f * inset);
            float radius = innerH * 0.5f;
            var plate = new VisualElement { name = "uibig-plate", pickingMode = PickingMode.Ignore };
            plate.style.position = Position.Absolute;
            plate.style.left = inset; plate.style.right = inset; plate.style.top = inset; plate.style.bottom = inset;
            plate.style.backgroundColor = st.PlateColor;
            plate.style.borderTopLeftRadius = radius; plate.style.borderTopRightRadius = radius;
            plate.style.borderBottomLeftRadius = radius; plate.style.borderBottomRightRadius = radius;
            if (st.PlateGloss > 0f)
            {
                var gloss = new VisualElement { pickingMode = PickingMode.Ignore };
                gloss.style.position = Position.Absolute;
                gloss.style.left = radius * 0.5f; gloss.style.right = radius * 0.5f; gloss.style.top = 1f;
                gloss.style.height = Length.Percent(42);
                gloss.style.backgroundColor = new Color(1f, 1f, 1f, st.PlateGloss);
                gloss.style.borderTopLeftRadius = radius; gloss.style.borderTopRightRadius = radius;
                gloss.style.borderBottomLeftRadius = radius * 0.4f; gloss.style.borderBottomRightRadius = radius * 0.4f;
                plate.Add(gloss);
            }
            // 글자 칸 = 단추에서 좌우 CaptionPadX · 위아래 CaptionPadY 만큼 안쪽 (2026-11-29 사용자: 글자가 여백 없이 꽉 참) — 안 들어가면 자동 축소
            float padX = r.width * st.CaptionPadX, padY = r.height * st.CaptionPadY;
            var l = new Label(cap.Text) { name = "uibig-caption", pickingMode = PickingMode.Ignore, enableRichText = false };
            l.style.position = Position.Absolute;
            l.style.left = padX; l.style.right = padX; l.style.top = padY; l.style.bottom = padY;
            l.style.unityTextAlign = TextAnchor.MiddleCenter;
            l.style.whiteSpace = WhiteSpace.NoWrap;
            l.style.marginLeft = 0; l.style.marginRight = 0; l.style.marginTop = 0; l.style.marginBottom = 0;
            l.style.paddingLeft = 0; l.style.paddingRight = 0; l.style.paddingTop = 0; l.style.paddingBottom = 0;
            float nominal = Mathf.Clamp(Mathf.Round(r.height * st.CaptionHeightRatio * 2f) / 2f, st.CaptionMinPx, st.CaptionMaxPx);
            nominal = Mathf.Max(st.CaptionMinPx, Mathf.Min(nominal, Mathf.Floor((r.height - 2f * padY) / 0.78f * 2f) / 2f));   // 획 높이(크기 × 0.78)가 위아래 여백 안
            l.style.fontSize = nominal;
            l.style.color = cap.Color;
            UibigOutline(l);
            b.Add(plate);
            b.Add(l);
            var f = new UibigFit { L = l, Nominal = nominal, Floor = Mathf.Min(nominal, st.CaptionMinPx), BoxH = Mathf.Max(1f, r.height - 2f * padY) };
            _uibigFits.Add(f);
            UibigWatch(f);

            // 상태: 마우스 올림 = 흰색 쪽으로 밝게 · 누름 = 1px 아래 · 막힘(SetDim) = 회색
            bool over = false, down = false;
            void Paint()
            {
                bool dim = _dim.Contains(id);
                l.style.color = dim ? new Color(0.55f, 0.55f, 0.55f, 1f) : over ? Color.Lerp(cap.Color, Color.white, st.HoverBrighten) : cap.Color;
                l.style.translate = new Translate(0, down && over ? 1f : 0f);
            }
            b.RegisterCallback<PointerEnterEvent>(_ => { over = true; Paint(); });
            b.RegisterCallback<PointerLeaveEvent>(_ => { over = false; down = false; Paint(); });
            b.RegisterCallback<PointerDownEvent>(_ => { down = true; Paint(); });
            b.RegisterCallback<PointerUpEvent>(_ => { down = false; Paint(); });
            if (id.Length > 0 && _refresh.TryGetValue(id, out var old)) _refresh[id] = () => { old(); Paint(); };
        }
    }
}
