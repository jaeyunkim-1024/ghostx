using System;
using System.Collections.Generic;
using System.Xml;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// 원작 interface xml 한 장(partition)을 UI Toolkit 요소로 그림. 레이아웃·구성 = 원작 xml 그대로 (확인: raw/interface/*.xml).
    /// - 위치: partition 의 posoption(0 왼위 1 위가운데 2 오른위 3 왼가운데 4 가운데 5 오른가운데 6 왼아래 7 아래가운데 8 오른아래) 기준점
    ///   + ptterm(원작 px). 자식 target rect 는 partition 원점 기준 원작 px (확인: quick.xml 370,706 = 아래가운데(512,767) + (−141,−61)).
    /// - 크기: 원작은 화면 해상도와 무관하게 픽셀 고정 (확인: 1080p 녹화 영상에서 userbar 461px 그대로). 여기서는 화면 높이 1080 기준 배율 s 를 곱함.
    /// - sprite: 텍스처 조각 (원본보다 크면 늘림). texture 가 없는 sprite 는 빈 칸(아이콘 자리).
    ///   progress: 왼쪽부터 채우는 막대. textout: 글자 (원작 크기·색, 글꼴은 게임 공통 도현체 — 사용자 결정. 팝업 창은 +크기 · 외곽선 · 자동 축소 = OriginalPanel.Uibig.cs).
    ///   button: 세로 상태 4칸(보통·올림·누름·못 씀, 한 칸 높이 = target 높이). edit: 입력칸. history: 스크롤 글 목록.
    /// </summary>
    public sealed partial class OriginalPanel   // 창 마우스 끌기 = OriginalPanel.WinDrag.cs (WINDRAG, 사용자 결정 B4)
    {
        public readonly VisualElement Root;
        public readonly string Name;
        int _pos;
        Vector2 _pt;
        Vector2? _ptOverride;
        int? _posOverride;
        readonly Dictionary<string, VisualElement> _els = new Dictionary<string, VisualElement>();
        readonly Dictionary<string, (VisualElement clip, float fullW)> _bars = new Dictionary<string, (VisualElement, float)>();
        readonly Dictionary<string, Action> _clicks = new Dictionary<string, Action>();

        public bool Loaded { get; private set; }

        /// <param name="hide">처음부터 숨길 요소 id (원작에 있지만 이 게임에 기능이 없는 것)</param>
        public OriginalPanel(VisualElement parent, string xmlName, ICollection<string> hide = null)
        {
            Name = xmlName;
            Root = new VisualElement { name = "orig-" + xmlName, pickingMode = PickingMode.Ignore };
            Root.style.position = Position.Absolute;
            Root.style.transformOrigin = new TransformOrigin(0, 0, 0);
            parent.Add(Root);

            var text = HudArt.Xml(xmlName);
            if (text == null) return;
            var doc = new XmlDocument();
            try { doc.LoadXml(text); }
            catch (XmlException e) { Debug.LogWarning($"[GhostX] 원작 HUD xml {xmlName} 읽기 실패: {e.Message}"); return; }
            var part = doc.SelectSingleNode("//partition");
            if (part == null) return;
            int.TryParse(Child(part, "posoption"), out _pos);
            _pt = Vec(Child(part, "ptterm"));
            // 원작 엔진 규칙: partition 에 posoption · ptterm 이 둘 다 없으면 partition rect 왼위(x1, y1)가 창 위치(기준점 0 왼위)
            //   (이슈 #19 — quest_time.xml rect 395 126 = 22 문서 §4-5 시계 자리. 원작 UI xml 전수(한국판 406 · 중국판 522 · 반입 94):
            //    이 경우에 rect 가 0 이 아닌 창 = 반입된 것 중 quest_time 하나뿐 — pvprankindi(PvP 없음) · mg*(중국판 미니게임)은 반입 안 함)
            if (part.SelectSingleNode("posoption") == null && part.SelectSingleNode("ptterm") == null)
            {
                var r = Rect(Child(part, "rect"));
                _pt = new Vector2(r.x, r.y);
            }
            UibigInit(parent);   // 팝업 창 가독성 (UIBIG 2026-11-29): 대상 창 · 공통 글꼴 — OriginalPanel.Uibig.cs
            foreach (XmlNode n in part.ChildNodes)
            {
                if (n.NodeType != XmlNodeType.Element) continue;
                var id = IdOf(Child(n, "id"));
                if (id == null) continue;
                bool hidden = hide != null && hide.Contains(id);
                var e = Build(n, loadArt: !hidden);   // 숨긴 요소(이 게임에 없는 기능)는 그림을 읽지 않음 — 반입 안 한 그림 오류 방지
                if (e == null) continue;
                e.name = id;
                _els[id] = e;
                if (n.Name == "button") _buttonNodes[id] = n;   // 같은 그림 단추 하나 더 (OriginalPanel.Clone.cs)
                if (hide != null && hide.Contains(id)) e.style.display = DisplayStyle.None;
                Root.Add(e);
                WinDragNote(n, id, e, hidden);   // 창 끌기: 위쪽 영역 후보 (WINDRAG)
                UibigNote(n, id, e, hidden);     // 글자 · 단추 글자 (UIBIG)
            }
            UibigFinish();   // 글자 크기 · 외곽선 · 칸 넘침 자동 축소 (UIBIG)
            Loaded = true;
            WinDragInit(parent);   // 창 위쪽을 끌어 옮기기 (사용자 결정 B4)
        }

        /// <summary>"ID_USERBAR_TXT_HP : 4011" → "ID_USERBAR_TXT_HP"</summary>
        static string IdOf(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            int c = raw.IndexOf(':');
            return (c > 0 ? raw.Substring(0, c) : raw).Trim();
        }

        static string Child(XmlNode n, string path) => n.SelectSingleNode(path)?.InnerText;

        static Vector2 Vec(string s)
        {
            var p = (s ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return p.Length >= 2 && float.TryParse(p[0], out var x) && float.TryParse(p[1], out var y) ? new Vector2(x, y) : Vector2.zero;
        }

        static RectInt Rect(string s)
        {
            var p = (s ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (p.Length < 4) return new RectInt();
            int.TryParse(p[0], out var x1); int.TryParse(p[1], out var y1); int.TryParse(p[2], out var x2); int.TryParse(p[3], out var y2);
            return new RectInt(x1, y1, x2 - x1, y2 - y1);
        }

        static void Place(VisualElement e, RectInt r)
        {
            e.style.position = Position.Absolute;
            e.style.left = r.x; e.style.top = r.y; e.style.width = r.width; e.style.height = r.height;
        }

        static void Image(VisualElement e, UnityEngine.Sprite sp)
        {
            e.style.backgroundImage = sp != null ? new StyleBackground(sp) : new StyleBackground(StyleKeyword.None);
            e.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
        }

        VisualElement Build(XmlNode n, bool loadArt = true)
        {
            var tex = loadArt ? HudArt.Key(Child(n, "source/texture")) : null;
            var src = Rect(Child(n, "source/rect"));
            var dst = Rect(Child(n, "target/rect"));
            switch (n.Name)
            {
                case "sprite":
                {
                    var e = new VisualElement { pickingMode = PickingMode.Ignore };
                    Place(e, dst);
                    if (tex != null && src.width > 0) Image(e, HudArt.Crop(tex, src.x, src.y, src.xMax, src.yMax));
                    return e;
                }
                case "progress":
                {
                    var clip = new VisualElement { pickingMode = PickingMode.Ignore };
                    Place(clip, dst);
                    clip.style.overflow = Overflow.Hidden;
                    var img = new VisualElement { pickingMode = PickingMode.Ignore };
                    img.style.position = Position.Absolute;
                    img.style.left = 0; img.style.top = 0; img.style.width = dst.width; img.style.height = dst.height;
                    if (tex != null) Image(img, HudArt.Crop(tex, src.x, src.y, src.xMax, src.yMax));
                    clip.Add(img);
                    _bars[IdOf(Child(n, "id"))] = (clip, dst.width);
                    return clip;
                }
                case "textout":
                {
                    var l = new Label { pickingMode = PickingMode.Ignore, enableRichText = false };
                    Place(l, dst);
                    float.TryParse(Child(n, "source/size"), out var size);
                    l.style.fontSize = size > 0 ? size : 12;
                    l.style.color = HudArt.Argb(Child(n, "source/color"), Color.white);
                    if (Child(n, "source/bold") == "1") l.style.unityFontStyleAndWeight = FontStyle.Bold;
                    int.TryParse(Child(n, "target/align"), out var align);
                    l.style.unityTextAlign = align == 1 ? TextAnchor.MiddleCenter : align == 2 ? TextAnchor.MiddleRight : TextAnchor.MiddleLeft;
                    l.style.whiteSpace = WhiteSpace.NoWrap;
                    l.style.paddingLeft = 0; l.style.paddingRight = 0; l.style.paddingTop = 0; l.style.paddingBottom = 0;
                    l.style.marginLeft = 0; l.style.marginRight = 0; l.style.marginTop = 0; l.style.marginBottom = 0;
                    l.style.overflow = Overflow.Visible;
                    // 원작 content 는 자리 확인용 예시 글("193 / 200" 등) — 비워 두고 게임 값으로 채움
                    l.text = "";
                    return l;
                }
                case "button":
                {
                    var id = IdOf(Child(n, "id"));
                    var b = new VisualElement { focusable = false };
                    Place(b, dst);
                    _buttons.Add(b);
                    int h = Mathf.Max(1, dst.height);
                    var states = new UnityEngine.Sprite[4];
                    if (tex != null)
                        for (int i = 0; i < 4; i++)
                            if (src.y + (i + 1) * h <= src.yMax + 1) states[i] = HudArt.Crop(tex, src.x, src.y + i * h, src.xMax, src.y + (i + 1) * h);
                    bool over = false, down = false;
                    void Refresh()
                    {
                        // 막힘 표시(SetDim): 원작 4번째 칸이 빈 그림인 단추가 많아(base_02 등) 보통 칸을 어둡게 칠함. 눌림 처리는 그대로 (막힌 단추를 눌러 안내 문구)
                        bool dim = _dim.Contains(id);
                        var s = dim ? states[0] : states[(down && over) || _held.Contains(id) ? 2 : over ? 1 : 0] ?? states[0];   // _held = 눌린 채 둔 탭 (OriginalPanel.Held.cs, QA-27)
                        Image(b, s);
                        b.style.unityBackgroundImageTintColor = dim ? new Color(0.42f, 0.42f, 0.42f, 0.85f) : Color.white;
                    }
                    _refresh[id] = Refresh;
                    b.RegisterCallback<PointerEnterEvent>(_ => { over = true; Refresh(); });
                    b.RegisterCallback<PointerLeaveEvent>(_ => { over = false; down = false; Refresh(); });
                    b.RegisterCallback<PointerDownEvent>(e => { down = true; Refresh(); e.StopPropagation(); });
                    b.RegisterCallback<PointerUpEvent>(e =>
                    {
                        bool click = down && over;
                        down = false; Refresh();
                        if (click && _clicks.TryGetValue(id, out var a)) a?.Invoke();
                        e.StopPropagation();
                    });
                    Refresh();
                    return b;
                }
                case "edit":
                {
                    var tf = new TextField { maxLength = 100 };
                    Place(tf, dst);
                    float.TryParse(Child(n, "source/size"), out var size);
                    tf.style.fontSize = size > 0 ? size : 12;
                    tf.style.marginLeft = 0; tf.style.marginRight = 0; tf.style.marginTop = 0; tf.style.marginBottom = 0;
                    tf.style.paddingLeft = 0; tf.style.paddingRight = 0; tf.style.paddingTop = 0; tf.style.paddingBottom = 0;
                    var input = tf.Q(className: TextField.inputUssClassName);
                    if (input != null)
                    {
                        input.style.backgroundColor = Color.clear;
                        input.style.borderTopWidth = 0; input.style.borderBottomWidth = 0; input.style.borderLeftWidth = 0; input.style.borderRightWidth = 0;
                        input.style.paddingLeft = 0; input.style.paddingRight = 0; input.style.paddingTop = 0; input.style.paddingBottom = 0;
                        input.style.color = HudArt.Argb(Child(n, "source/color"), Color.white);
                    }
                    return tf;
                }
                case "history":
                {
                    var sv = new ScrollView(ScrollViewMode.Vertical);
                    Place(sv, dst);
                    sv.verticalScrollerVisibility = ScrollerVisibility.Hidden;
                    sv.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
                    return sv;
                }
                default:
                    return null;   // scrollbar 등: 스크롤은 history 자체로 함
            }
        }

        // ------------------------------------------------------------------ 위치

        /// <summary>원작 ptterm 대신 쓸 위치 (원작 실행 중 다른 창 때문에 옮겨지는 창 — 영상 측정값)</summary>
        public void OverridePt(Vector2? pt) => _ptOverride = pt;

        /// <summary>원작 posoption(기준점 0~8) 대신 쓸 기준점 — 사용자 지정으로 원작과 다른 자리에 두는 창 (예: 보스 정보 오른위 → 위 가운데, 23 §1-1). null = 원작</summary>
        public void OverridePos(int? pos)
        {
            if (pos is int p && (p < 0 || p > 8)) { Debug.LogError($"[GhostX] {Name}: 기준점 {p} 은 0~8 이 아님 — 원작 posoption 그대로 둠"); pos = null; }
            _posOverride = pos;
        }

        /// <summary>화면(패널) 크기와 배율로 위치·크기 맞춤</summary>
        public void Layout(float w, float h, float s)
        {
            int pos = _posOverride ?? _pos;
            float ax = pos % 3 == 0 ? 0f : pos % 3 == 1 ? 0.5f : 1f;
            float ay = pos / 3 == 0 ? 0f : pos / 3 == 1 ? 0.5f : 1f;
            var pt = _ptOverride ?? _pt;
            s = UibigEff(s, h);   // 팝업 창은 WindowScale 배 (UIBIG — 기준점 둘레로 커짐, HUD · 전체 화면 창은 그대로)
            LayoutAt(ax * w + pt.x * s, ay * h + pt.y * s, s, w, h);   // 원작 자리 + 사용자가 끌어 옮긴 양 (OriginalPanel.WinDrag.cs)
        }

        // ------------------------------------------------------------------ 값

        public VisualElement Get(string id) => _els.TryGetValue(id, out var e) ? e : null;
        public T Get<T>(string id) where T : VisualElement => Get(id) as T;

        public void Show(string id, bool on)
        {
            var e = Get(id);
            if (e != null) e.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
        }

        public void SetText(string id, string text)
        {
            if (Get(id) is Label l) { l.text = text ?? ""; UibigOnText(l); }
        }

        /// <summary>SetText + 한 줄 말줄임 (아이템 이름 칸 — 원작 칸 폭을 넘치면 …, 줄바꿈 없음)</summary>
        public void SetTextEllipsis(string id, string text)
        {
            if (Get(id) is Label l) { UiKit.Ellipsis(l); l.text = text ?? ""; UibigOnText(l); }
        }

        /// <summary>막대 채움 0~1 (왼쪽부터)</summary>
        public void SetBar(string id, float frac)
        {
            if (!_bars.TryGetValue(id, out var b)) return;
            b.clip.style.width = b.fullW * Mathf.Clamp01(frac);
        }

        public void SetSprite(string id, UnityEngine.Sprite sp)
        {
            var e = Get(id);
            if (e != null) Image(e, sp);
        }

        /// <summary>원작 단추(button)는 4상태 그림 그대로 누름 처리, 그림(sprite)도 누를 수 있게 함 (예: 대기 요괴병기 초상)</summary>
        public void OnClick(string id, Action a)
        {
            bool first = !_clicks.ContainsKey(id);
            _clicks[id] = a;
            var e = Get(id);
            if (e == null) { Debug.LogError($"[GhostX] 원작 HUD 요소 없음: {id} (누름 처리 못 붙임)"); return; }
            if (!first || e.pickingMode == PickingMode.Position && e.focusable == false && IsButton(e)) return;
            if (IsButton(e)) return;   // 단추는 생성 때 이미 PointerUp 처리
            e.pickingMode = PickingMode.Position;
            e.RegisterCallback<PointerDownEvent>(ev =>
            {
                if (ev.button != 0) return;
                if (_clicks.TryGetValue(id, out var act)) act?.Invoke();
                ev.StopPropagation();
            });
        }

        readonly HashSet<VisualElement> _buttons = new HashSet<VisualElement>();
        readonly HashSet<string> _dim = new HashSet<string>();
        readonly Dictionary<string, Action> _refresh = new Dictionary<string, Action>();

        /// <summary>단추를 막힘 표시(어둡게)로 — 누름은 그대로 받음 (MAPUI: 아직 갈 수 없는 시티맵·월드맵 단추)</summary>
        public void SetDim(string id, bool dim)
        {
            if (dim) _dim.Add(id); else _dim.Remove(id);
            if (_refresh.TryGetValue(id, out var r)) r();
        }
        bool IsButton(VisualElement e) => _buttons.Contains(e);
    }
}
