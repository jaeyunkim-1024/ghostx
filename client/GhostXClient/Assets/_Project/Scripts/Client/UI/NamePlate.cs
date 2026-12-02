using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.UIElements;
using FontAsset = UnityEngine.TextCore.Text.FontAsset;

namespace GhostX.Client.UI
{
    /// <summary>
    /// 머리 위 이름표 (사용자 개선 항목 2026-11-26 — 원작과 다른 그래픽 결정: "좀 예쁘게, 3D 느낌, 크기는 지금, 안 깨지게").
    /// 구성(플레이어 "이름 (Lv)", 몬스터 "Lv N. 이름" + HP 막대)은 원작 규칙 그대로, 겉모습만 새로.
    ///
    /// 3D 느낌 = 글자 한 겹에 외곽선 + 아래쪽 진한 그림자(두께감)를 SDF 로 함께 그림 (겹 레이어 금지 — 어긋나 이중으로 보였음, Segment 주석).
    /// 안 깨지게 = 이름표 전용 고품질 SDF FontAsset (샘플링 크기·아틀라스·여백을 크게) + 화면 좌표 정수 반올림(TownHud).
    ///
    /// 글꼴 바꾸기: <see cref="Selected"/> 상수 하나만 바꾸면 됨. 후보 비교: 01.Rebuild/05-이름표_글꼴_비교.html
    /// </summary>
    public sealed class NamePlate
    {
        /// <summary>이름표 글꼴 후보 (모두 SIL OFL, Assets/_Project/Fonts/Resources/GhostXFonts — 라이선스 txt 는 Fonts/ 폴더)</summary>
        public enum PlateFont { DoHyeon, Jua, BlackHanSans, PretendardBold }

        /// <summary>★ 이름표 글꼴 — 이 값 하나만 바꾸면 됨 (사용자가 비교 HTML 보고 고름)</summary>
        public const PlateFont Selected = PlateFont.DoHyeon;

        /// <summary>
        /// 글꼴마다 같은 눈 크기가 되도록 맞춘 글자 크기.
        /// 2026-11-26 사용자: "계정과 레벨이 되게 보기 힘들어 … 너무 안 보이지 않아?" → 16px → 21px (약 1.3배).
        /// 이전 "크기는 지금이 좋다"는 글자가 깨지던 때의 말이라, 실제 게임 화면 가독성을 우선함 (밝은 하늘색 바닥 위에서 16px 은 획이 묻힘)
        /// </summary>
        static float SizeFor(PlateFont f) => f switch
        {
            PlateFont.DoHyeon => 21f,
            PlateFont.Jua => 20f,
            PlateFont.BlackHanSans => 20f,
            _ => 19f,
        };

        /// <summary>이름표 글자 크기 (숫자 크기 비율 계산용 — TownHud)</summary>
        public static float TextSize => SizeFor(Selected);

        static string ResPath(PlateFont f) => f switch
        {
            PlateFont.DoHyeon => "GhostXFonts/DoHyeon-Regular",
            PlateFont.Jua => "GhostXFonts/Jua-Regular",
            PlateFont.BlackHanSans => "GhostXFonts/BlackHanSans-Regular",
            _ => "GhostXFonts/Pretendard-Bold",
        };

        // ---- 색 (프로젝트 UI 체계: UiKit 색 바탕, 3D 용 위/아래 톤)
        public static readonly Color LevelColor = new Color(1f, 0.82f, 0.26f);
        static readonly Color Outline = new Color(0.01f, 0.015f, 0.03f, 1f);   // 거의 검정 (밝은 바닥에서도 테두리가 보이게)
        const float OutlinePx = 2f;                                              // 1px → 2px (가독성)
        static readonly Color ShadowColor = new Color(0f, 0f, 0f, 0.55f);

        public readonly VisualElement Root;
        readonly VisualElement _row;
        readonly VisualElement _barRoot, _barFill;
        /// <summary>플레이어 이름 글자 색 (원작 영상 0:31·2:30 흰 이름) — 보스 창 HP 숫자도 이 색 (MapUiBossInfo, 2026-12-03)</summary>
        public static readonly Color PlayerNameColor = Color.white;
        Color _nameColor = PlayerNameColor;
        string _lastText;

        public NamePlate(float barWidth)
        {
            Root = new VisualElement { pickingMode = PickingMode.Ignore };
            Root.style.alignItems = Align.Center;
            var fa = Font();
            if (fa != null) Root.style.unityFontDefinition = FontDefinition.FromSDFFont(fa);

            _row = new VisualElement { pickingMode = PickingMode.Ignore };
            _row.style.flexDirection = FlexDirection.Row;
            _row.style.alignItems = Align.FlexEnd;
            Root.Add(_row);

            // HP 막대 = 원작 그림 그대로 (2026-11-26, 원작 영상 xcsyicgiPtw 3:08~3:15 측정 — 13-타격_연출_영상분석.md §6):
            //   바탕 infobar_02(검정) 위에 채움 infobar(몬스터 빨강→주황) / infobar_01(캐릭터 파랑) 128×2 가로 그라데이션.
            //   테두리·둥근 모서리·광택 없음, 얇은 줄. 남은 HP 만큼 왼쪽부터 잘라 보임 (빈 곳은 검정 — 영상 3:10.85)
            _barRoot = new VisualElement { pickingMode = PickingMode.Ignore };
            var s = _barRoot.style;
            s.width = barWidth; s.height = BarHeightPx; s.marginTop = PlayerGapPx;
            s.overflow = Overflow.Hidden;
            _barFill = new VisualElement { pickingMode = PickingMode.Ignore };
            _barFill.style.height = Length.Percent(100);
            _barFill.style.width = Length.Percent(100);
            _barFill.style.overflow = Overflow.Hidden;
            _barImg = new VisualElement { pickingMode = PickingMode.Ignore };
            _barImg.style.position = Position.Absolute;
            _barImg.style.left = 0; _barImg.style.top = 0; _barImg.style.bottom = 0;
            _barImg.style.width = barWidth;
            _barFill.Add(_barImg);
            _barRoot.Add(_barFill);
            Root.Add(_barRoot);
            SetBarKind(false);
        }

        Label _title;

        /// <summary>
        /// 칭호 줄이 차지하는 높이 (안 보이거나 아직 레이아웃 전이면 0). 플레이어 이름표는 이만큼 위로 올려
        /// 이름 · HP 막대가 칭호 없을 때와 같은 자리에 오게 함 (TownHud.LateUpdate — 칭호가 이름 · 막대를 아래로 밀어 머리와 겹치던 문제, 12-02)
        /// </summary>
        public float TitleHeight
        {
            get
            {
                if (_title == null || _title.resolvedStyle.display == DisplayStyle.None) return 0f;
                float h = _title.layout.height;
                return float.IsNaN(h) || h <= 0f ? 0f : h + _title.resolvedStyle.marginBottom;
            }
        }

        /// <summary>
        /// 이름 위 명예칭호 한 줄 (피드백 5 후속 2026-11-30 사용자 결정 「머리 위 이름표에 칭호」 — 원작 이름표엔 칭호 줄 없음, 리메이크 개선).
        /// 빈 글이면 숨김. 이름과 같은 글꼴 · 외곽선, 조금 작게 · 금색
        /// </summary>
        public void SetTitle(string title)
        {
            if (string.IsNullOrEmpty(title)) { if (_title != null) _title.style.display = DisplayStyle.None; return; }
            if (_title == null)
            {
                _title = L("", Mathf.Max(11f, SizeFor(Selected) - 2f), new Color(1f, 0.84f, 0.29f));
                _title.style.unityFontStyleAndWeight = FontStyle.Bold;
                _title.style.unityTextOutlineColor = Outline;
                _title.style.unityTextOutlineWidth = OutlinePx;
                _title.style.unityTextAlign = TextAnchor.LowerCenter;
                _title.style.marginBottom = 1;
                Root.Insert(0, _title);
            }
            _title.text = title;
            _title.style.display = DisplayStyle.Flex;
        }

        public VisualElement BarFill => _barFill;
        public VisualElement Bar => _barRoot;
        readonly VisualElement _barImg;

        // ---- HP 막대 치수 (원작 영상 측정, 1280×720 · 기본 카메라 거리. 글자 눈높이(한글 높이) 대비 비율로 옮김)
        //   캐릭터 "덧없는명예 (14)": 글자 13px · 글자 아래 → 막대 위 18px(1.4배) · 막대 94×2px(폭 7.2배)   (3:08.000)
        //   몬스터 "Lv 5. 썩은 눈빛 놀": 글자 12.5~16px · 간격 1.06~1.3배 · 막대 폭 11배 · 두께 2~3px     (3:08.000 · 3:09.967 · 3:10.300)
        //   원작은 막대·글자가 3D 판이라 거리 따라 크기가 변함 (exe 0x6d3a0b 막대 판 1.0 × 0.05) — 리메이크 이름표는 화면 고정 크기라 평소 거리 값을 씀
        static float GlyphPx => SizeFor(Selected) * 0.75f;                       // 도현체 한글 눈높이 ≈ 글자 크기 × 0.75
        const float DescentPx = 4.5f;                                              // 글자 상자 아래 여백(밑줄 자리) — 간격에서 뺌
        static float BarHeightPx => Mathf.Max(2f, Mathf.Round(GlyphPx * 0.2f));   // 영상 2~3px / 글자 12.5px
        static float PlayerGapPx => Mathf.Round(GlyphPx * 1.4f - DescentPx);
        static float MonsterGapPx => Mathf.Round(GlyphPx * 1.3f - DescentPx);
        public static float PlayerBarWidthPx => Mathf.Round(GlyphPx * 7.2f);
        public static float MonsterBarWidthPx => Mathf.Round(GlyphPx * 11f);

        /// <summary>막대 종류: 몬스터(빨강→주황, 넓게) / 캐릭터(파랑). 원작 그림이 없으면 Error 후 단색 (원작 자료 대체 금지 원칙상 Error 로 알림)</summary>
        public void SetBarKind(bool monster)
        {
            float w = monster ? MonsterBarWidthPx : PlayerBarWidthPx;
            _barRoot.style.width = w;
            _barRoot.style.height = BarHeightPx;
            _barRoot.style.marginTop = monster ? MonsterGapPx : PlayerGapPx;
            _barImg.style.width = w;
            var bg = GhostX.Client.UI.Hud.HudArt.Tex("infobar_02");
            var fill = GhostX.Client.UI.Hud.HudArt.Tex(monster ? "infobar" : "infobar_01");
            if (bg != null) _barRoot.style.backgroundImage = new StyleBackground(bg);
            else _barRoot.style.backgroundColor = Color.black;
            if (fill != null) { _barImg.style.backgroundImage = new StyleBackground(fill); _barImg.style.backgroundColor = StyleKeyword.Null; }
            else _barImg.style.backgroundColor = monster ? new Color(0.84f, 0.16f, 0.13f) : new Color(0.25f, 0.58f, 0.86f);
        }

        // ---- 캐릭터 체력 숫자 자리 (사용자 확정 시안 07 "머리 옆 · x +0px · y +0px"):
        //      이름 글자 줄의 오른쪽 끝 + 6px, 세로는 이름 글자 줄 가운데. 새 숫자가 오면 이전 숫자는 바로 지움 (합산 없음 — 07 규칙)
        VisualElement _side;

        public void ShowSide(VisualElement e)
        {
            ClearSide();
            _sideAtBar = false;
            if (e == null) return;
            e.style.position = Position.Absolute;
            e.style.left = Length.Percent(100);
            e.style.marginLeft = 6;
            e.style.top = Length.Percent(50);
            e.style.translate = new Translate(0, Length.Percent(-50));
            _row.Add(e);
            _side = e;
        }

        /// <summary>
        /// 몬스터 데미지 숫자 자리 (사용자 2026-11-26: "몬스터 체력바랑 줄을 맞춰야지"):
        /// HP 막대와 같은 줄 — 막대 오른쪽 끝 + 6px, 세로 중심 = 막대 세로 중심. 막대는 overflow hidden 이라 Root 에 붙이고 위치를 계산
        /// </summary>
        public void ShowSideAtBar(VisualElement e)
        {
            ClearSide();
            if (e == null) return;
            e.style.position = Position.Absolute;
            e.style.translate = new Translate(0, Length.Percent(-50));
            Root.Add(e);
            _side = e;
            _sideAtBar = true;
            PlaceAtBar(e);
            if (!_barHooked)
            {
                // 한 번만 등록 (숫자마다 등록하면 콜백이 쌓임)
                _barHooked = true;
                Root.RegisterCallback<GeometryChangedEvent>(_ => { if (_side != null && _sideAtBar) PlaceAtBar(_side); });
                _barRoot.RegisterCallback<GeometryChangedEvent>(_ => { if (_side != null && _sideAtBar) PlaceAtBar(_side); });
                _row.RegisterCallback<GeometryChangedEvent>(_ => { if (_side != null && _sideAtBar) PlaceAtBar(_side); });
            }
        }

        bool _barHooked, _sideAtBar;

        // ---- 몬스터 데미지 숫자 기준점 (사용자 확정 시안 08-데미지_크기_시안 12-02 #11 + 08-2-데미지_쌓임_시안 12-03):
        //      이름 글자 줄 사각형의 왼쪽 위 모서리에 놓인 크기 0 요소 — 쌓이는 숫자들(최대 6)이 모두 이 안에 들어감
        //      (각 숫자: translate −50% · −100% → 가운데 x = 글자 줄 왼쪽 끝, 아랫변 = 글자 줄 윗변. 세로 미세 위치 · 쌓임 · 떠오름 · 흐려짐 · 기울임은 TownHud 가).
        //      Root 맨 앞에 넣어 이름 글자보다 뒤에 그림 — "몬스터 이름 뒤에서 시작하듯이"
        VisualElement _numAnchor;

        public VisualElement NumberAnchor
        {
            get
            {
                if (_numAnchor != null) return _numAnchor;
                _numAnchor = new VisualElement { pickingMode = PickingMode.Ignore };
                _numAnchor.style.position = Position.Absolute;
                _numAnchor.style.width = 0; _numAnchor.style.height = 0;
                Root.Insert(0, _numAnchor);   // 이름 글자 · 칭호보다 뒤
                PlaceNumAnchor();
                Root.RegisterCallback<GeometryChangedEvent>(_ => PlaceNumAnchor());
                _row.RegisterCallback<GeometryChangedEvent>(_ => PlaceNumAnchor());
                return _numAnchor;
            }
        }

        void PlaceNumAnchor()
        {
            var rw = _row.layout;
            if (float.IsNaN(rw.width) || rw.width <= 0f) return;
            _numAnchor.style.left = Mathf.Round(rw.x);
            _numAnchor.style.top = Mathf.Round(rw.y);
        }

        void PlaceAtBar(VisualElement e)
        {
            var b = _barRoot.layout;
            if (float.IsNaN(b.width) || b.width <= 0f) return;
            e.style.left = Mathf.Round(b.xMax + 6f);
            e.style.top = Mathf.Round(b.y + b.height * 0.5f);
        }

        public void ClearSide()
        {
            if (_side != null) { _side.RemoveFromHierarchy(); _side = null; }
        }

        public bool HasSide(VisualElement e) => _side != null && _side == e;

        public void SetBar(float cur, float max)
        {
            float f = max > 0 ? Mathf.Clamp01(cur / max) : 0f;
            _barFill.style.width = Length.Percent(f * 100f);
        }

        public void SetNameColor(Color c)
        {
            _nameColor = c;
            if (_lastText != null) Build(_lastText);
        }

        // 원작 글자 규칙 (TownHud.PlayerTagText / MonsterTagText 가 만드는 문자열)
        static readonly Regex PlayerRx = new Regex(@"^(.*) <color=#[0-9A-Fa-f]{6}>\((\d+)\)</color>$", RegexOptions.Compiled);
        static readonly Regex MonsterRx = new Regex(@"^Lv (\d+)\. (.*)$", RegexOptions.Compiled);

        public void SetText(string text)
        {
            if (text == _lastText) return;
            _lastText = text ?? "";
            Build(_lastText);
        }

        void Build(string text)
        {
            var side = _side;
            bool inRow = side != null && side.parent == _row;   // 막대 쪽 숫자(Root 에 붙음)는 그대로 둠
            _row.Clear();
            if (inRow) _row.Add(side);   // 글자를 다시 만들어도 체력 숫자는 유지
            var pm = PlayerRx.Match(text);
            if (pm.Success)
            {
                _row.Add(Segment(Unescape(pm.Groups[1].Value), _nameColor));
                _row.Add(Segment($" ({pm.Groups[2].Value})", LevelColor));
                return;
            }
            var mm = MonsterRx.Match(text);
            if (mm.Success)
            {
                // 원작 영상 xcsyicgiPtw 3:08: "Lv 5. 썩은 눈빛 놀" 전체가 한 색(노랑, 보스는 빨강) → 레벨 부분도 이름 색
                _row.Add(Segment($"Lv {mm.Groups[1].Value}. ", _nameColor));
                _row.Add(Segment(mm.Groups[2].Value, _nameColor));
                return;
            }
            _row.Add(Segment(Unescape(text), _nameColor));
        }

        static string Unescape(string s) => s.Replace("&lt;", "<");

        /// <summary>
        /// 글자 한 겹 (2026-11-26 수정 — 사용자: "겹쳐 보인다, 저게 3D냐").
        /// 예전 4겹(흐린 그림자 2.5px · 진한 두께 1.2px · 본문 · 위 절반 밝은 톤)은 같은 글자를 소수 px 만큼 어긋나게 겹쳐서
        /// 글자가 이중으로 번져 보였음. 이제 Label 하나에 외곽선 + 아래쪽 그림자 하나를 SDF 로 함께 그려 같은 기준점에서 나옴:
        ///   외곽선 1px(어두운 남색) + 아래 2px 진한 그림자(흐림 없음) → 바닥에 붙은 두께감(입체), 겹침·번짐 없음.
        /// UI Toolkit 글자는 위→아래 그라데이션 채우기를 지원하지 않아 그라데이션은 넣지 않음(가짜 겹침으로 흉내 내지 않음).
        /// </summary>
        static VisualElement Segment(string txt, Color baseColor)
        {
            var l = L(txt, SizeFor(Selected), baseColor);
            // 굵게 (사용자 결정 2026-11-26 "닉네임·레벨 글자는 굵게"). 원작도 굵은 글꼴: 중국판 exe 0x6d388d 이름표 글꼴 CreateFontIndirect
            // lfWeight 0x384 = 900(FW_HEAVY). 도현체는 Regular 하나뿐 → SDF 굵기(boldStyleWeight, Font() 에서 설정)로 획을 두껍게 — 번짐 없음
            l.style.unityFontStyleAndWeight = FontStyle.Bold;
            l.style.unityTextOutlineColor = Outline;
            l.style.unityTextOutlineWidth = OutlinePx;
            // 아래쪽 두께감 그림자: 글자색의 아주 어두운 톤 (거의 검정) — 밝은 배경에서도 대비가 남게
            Color.RGBToHSV(baseColor, out var h, out var sat, out var v);
            var depth = Color.HSVToRGB(h, Mathf.Min(1f, sat * 1.1f), v * 0.16f);
            depth.a = 1f;
            l.style.textShadow = new TextShadow { offset = new Vector2(0f, 2f), blurRadius = 0f, color = depth };
            return l;
        }

        static Label L(string txt, float size, Color c)
        {
            var l = new Label(txt) { pickingMode = PickingMode.Ignore, enableRichText = false };
            l.style.fontSize = size;
            l.style.color = c;
            l.style.marginLeft = l.style.marginRight = l.style.marginTop = l.style.marginBottom = 0;
            l.style.paddingLeft = l.style.paddingRight = l.style.paddingTop = l.style.paddingBottom = 0;
            l.style.unityTextAlign = TextAnchor.LowerLeft;
            l.style.whiteSpace = WhiteSpace.NoWrap;
            return l;
        }

        static void Abs(VisualElement e, float x, float y)
        {
            e.style.position = Position.Absolute;
            e.style.left = x; e.style.top = y;
        }

        // ---- 글꼴: 이름표 전용 고품질 SDF (런타임 기본값보다 큰 샘플링·아틀라스·여백 → 작은 글자·외곽선도 깔끔)
        static FontAsset s_font;
        static bool s_tried, s_fontMissing;

        public static FontAsset Font()
        {
            // Play 를 끝내면 런타임에 만든 FontAsset·머티리얼이 파괴됨 → 다음 Play 에서 정적 값이 파괴된 객체를 가리켜
            // 에디터에 "Material has been destroyed" 예외가 났음 (Editor.log 2026-11-26). 파괴됐으면 다시 만듦
            if (s_tried && (s_font == null ? s_fontMissing : s_font.material != null)) return s_font;
            s_tried = true;
            s_font = null;
            var path = ResPath(Selected);
            var font = Resources.Load<UnityEngine.Font>(path);
            if (font == null)
            {
                Debug.LogError($"[GhostX] 이름표 글꼴 파일 없음: Assets/_Project/Fonts/Resources/{path} — 이름표 글자가 안 그려짐");
                s_fontMissing = true;
                return null;
            }
            try
            {
                // 샘플링 96pt · 여백 12px(≈12%) · SDFAA · 2048 아틀라스 · 동적(한글은 쓰일 때 채움) · 다중 아틀라스
                s_font = FontAsset.CreateFontAsset(font, 96, 12, GlyphRenderMode.SDFAA, 2048, 2048);
                if (s_font == null) { Debug.LogError($"[GhostX] 이름표 FontAsset 만들기 실패: {path}"); return null; }
                s_font.name = "NamePlate_" + font.name;
                // 가짜 굵게(SDF 경계 확장) 세기: 기본 0.75 → 1.0 (원작 FW_HEAVY 에 가깝게, 여백 12px 안이라 깨지지 않음)
                s_font.boldStyleWeight = 1.0f;
                // 이 글꼴에 없는 글자(드문 한글 등)는 기본 UI 글꼴(Pretendard)로
                var ui = UiKit.KoreanFontAsset();
                if (ui != null && ui != s_font) s_font.fallbackFontAssetTable = new List<FontAsset> { ui };
            }
            catch (Exception e) { Debug.LogError("[GhostX] 이름표 FontAsset 만들기 실패: " + e); s_font = null; }
            return s_font;
        }
    }
}
