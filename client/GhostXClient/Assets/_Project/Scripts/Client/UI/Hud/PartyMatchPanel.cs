using System;
using GhostX.Client.Audio;
using GhostX.Client.Town;
using GhostX.Shared.Data;
using GhostX.Shared.Rules;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// 파티 찾기 창 = 원작 한국판 partymatching.xml (119000, 「파티매칭 시스템」). 근거 01.Rebuild/03.원작_동작_분석/36-파티_찾기.md §1-1 · §2-2.
    /// - 「미션 파티」 목록 LST_MISSION (34,81~279,277) = 미션 번호 &lt; 1000 「미션 %d. %s」(s_00458), 「미궁 파티」 목록 LST_MIGOONG (34,321~279,421) = 미궁 이름 (원작 0x7d4000).
    /// - 줄 누름 = 고름(원작 SPR_MOUSECLK 막대 그림으로 강조), [신청] BTN_CONFIRM = OnApply(미션 번호), X BTN_CLOSEX · ESC = 닫기.
    /// - 목록에 넣는 미션 = PartyMatchRules.Listed (1차 · 조립된 미션, 추정).
    /// </summary>
    public sealed class PartyMatchPanel
    {
        const string Xml = "partymatching.xml";
        static readonly string[] Hidden =
        {
            "ID_PARTYMATCHING_SPR_MOUSEOVER", "ID_PARTYMATCHING_SPR_MOUSECLK", "ID_PARTYMATCHING_LST_MISSION", "ID_PARTYMATCHING_LST_MIGOONG",
        };
        const float RowH = 16f;

        readonly VisualElement _root, _layer;
        readonly OriginalPanel _p;
        readonly ScrollView _missions, _migoongs;
        readonly Sprite _selArt, _overArt;
        int _sel;

        /// <summary>[신청] — 고른 미션 번호</summary>
        public Action<int> OnApply;
        public Action<string> OnNotice;

        public bool Visible => _layer.style.display == DisplayStyle.Flex;

        public PartyMatchPanel(VisualElement root)
        {
            _root = root;
            _layer = new VisualElement { name = "party-match", pickingMode = PickingMode.Ignore };
            _layer.style.position = Position.Absolute;
            _layer.style.left = 0; _layer.style.top = 0; _layer.style.right = 0; _layer.style.bottom = 0;
            _layer.style.display = DisplayStyle.None;
            root.Add(_layer);

            _p = new OriginalPanel(_layer, Xml, Hidden);
            if (!_p.Loaded) { Debug.LogError("[GhostX] 원작 파티매칭 창(partymatching.xml) 없음 → python -I tools/ui/import_hud_assets.py"); return; }
            _p.SetText("ID_PARTYMATCHING_TXT_MISSION", "미션 파티");   // 원작 글 그대로 (한국판 xml content)
            _p.SetText("ID_PARTYMATCHING_TXT_MIGOONG", "미궁 파티");
            // 줄 강조 막대 = 원작 Ghost-x_ic2.png 127,483(누름) · 127,497(올림) 200×13
            var ic = HudArt.Key("Ghost-x_ic2.png");
            if (ic != null) { _selArt = HudArt.Crop(ic, 127, 483, 326, 496); _overArt = HudArt.Crop(ic, 127, 497, 326, 510); }
            _missions = List(34, 81, 245, 196);
            _migoongs = List(34, 321, 245, 100);
            _p.OnClick("ID_PARTYMATCHING_BTN_CLOSEX", () => { GxAudio.Play("ui_btn_01"); SetVisible(false); });
            _p.OnClick("ID_PARTYMATCHING_BTN_CONFIRM", Apply);
            root.RegisterCallback<GeometryChangedEvent>(_ => Relayout());
            Relayout();
        }

        ScrollView List(float l, float t, float w, float h)
        {
            var sv = new ScrollView(ScrollViewMode.Vertical) { pickingMode = PickingMode.Position };
            sv.style.position = Position.Absolute;
            sv.style.left = l; sv.style.top = t; sv.style.width = w; sv.style.height = h;
            sv.verticalScrollerVisibility = ScrollerVisibility.Hidden;
            sv.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            _p.Root.Add(sv);
            return sv;
        }

        void Relayout()
        {
            float w = _root.layout.width, h = _root.layout.height;
            if (float.IsNaN(w) || w <= 0 || h <= 0 || !_p.Loaded) return;
            _p.Layout(w, h, Mathf.Clamp(h / 1080f, 0.6f, 2f));
        }

        public void Toggle() => SetVisible(!Visible);

        public void SetVisible(bool on)
        {
            if (!_p.Loaded) { if (on) Debug.LogError("[GhostX] 파티매칭 창을 열 수 없음 (partymatching.xml 반입 안 됨)"); return; }
            _layer.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            if (on) { _layer.BringToFront(); Refresh(); }
        }

        public void Tick()
        {
            if (!Visible) return;
            var kb = Keyboard.current;
            if (kb != null && kb.escapeKey.wasPressedThisFrame) SetVisible(false);
        }

        void Refresh()
        {
            _missions.Clear(); _migoongs.Clear();
            var d = ClientData.Data;
            if (d == null) return;
            var list = PartyMatchRules.Listed(d);
            if (_sel != 0 && !list.Exists(m => m.Id == _sel)) _sel = 0;
            foreach (var m in list) (m.Id < 1000 ? _missions : _migoongs).Add(Row(m));
            if (list.Count == 0) Debug.LogWarning("[GhostX] 파티매칭 창: 신청할 수 있는(조립된) 1차 미션이 없음");
        }

        VisualElement Row(MissionDef m)
        {
            var row = new VisualElement { pickingMode = PickingMode.Position };
            row.style.height = RowH; row.style.flexShrink = 0;
            row.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
            void Paint(bool over) => row.style.backgroundImage = m.Id == _sel && _selArt != null ? new StyleBackground(_selArt)
                : over && _overArt != null ? new StyleBackground(_overArt) : new StyleBackground(StyleKeyword.None);
            Paint(false);
            var l = new Label(PartyMatchRules.Row(m)) { pickingMode = PickingMode.Ignore };
            l.style.fontSize = 12; l.style.color = Color.white; l.style.unityTextAlign = TextAnchor.MiddleLeft;
            l.style.marginTop = 0; l.style.marginBottom = 0; l.style.paddingLeft = 2;
            row.Add(l);
            row.RegisterCallback<PointerEnterEvent>(_ => Paint(true));
            row.RegisterCallback<PointerLeaveEvent>(_ => Paint(false));
            row.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 0) return;
                GxAudio.Play("ui_btn_01");
                _sel = m.Id;
                Refresh();
                e.StopPropagation();
            });
            return row;
        }

        void Apply()
        {
            GxAudio.Play("ui_btn_01");
            if (_sel == 0) return;   // 원작도 고른 줄이 없으면 아무것도 안 함 (0x7d3b44 고른 번호 −1 검사와 같은 꼴, 추정)
            OnApply?.Invoke(_sel);
        }
    }
}
