using System;
using System.Collections.Generic;
using GhostX.Client.Audio;
using GhostX.Client.Net;
using GhostX.Shared.Net;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// 명예칭호 변경 창 (원작 reputation.xml 11400 — 평판 = 명예칭호). 근거 01.Rebuild/03.원작_동작_분석/28-장비_능력치_평판_도감.md §6
    /// - 원작 배치 그대로: 제목 "명예칭호 변경"(u_00377) · 목록 머리 [이름][기한] · 목록(HIS_REPUTATION 18,71~276,269 · 줄 18px)
    ///   · "대기 명예칭호"(u_00378) HIS_STANDBY + 기한 HIS_STANDBY_DUE · [정식] [삭제] [변경] · 닫기.
    /// - 열기: NPC 선택지 [명예칭호](d_00102, kind title) · 키 N (원작 keyinfo "Title UI").
    /// - 목록 맨 위 줄 = "없음 (명예칭호 장착 해제)"(원작 s_00599) → [변경] = 해제. 장착 중인 칭호는 노란 글자.
    /// - [삭제] 확인 = 원작 s_00598 "명예칭호를 삭제하시겠습니까?". [정식] = 대기 명예칭호 → 목록.
    /// - 기한: 리메이크는 무기한(원작 기한 길이는 서버 값 — 결정 필요) → "-".
    /// </summary>
    public sealed class ReputationPanel
    {
        const string Xml = "reputation.xml";
        const float RowH = 18f;
        const int NoneRow = 0;   // 선택 = 칭호 번호 (0 = "없음" 줄)
        static readonly Color CurrentColor = new Color(1f, 1f, 0f);

        readonly VisualElement _root, _layer, _list;
        readonly OriginalPanel _p;
        readonly ConfirmBox _confirm;
        UnityEngine.Sprite _barSprite, _barSelSprite;
        S2C_TitleList _data;
        int _selected = -1;   // −1 = 고른 것 없음
        bool _selectedStandby;

        public Action<int> OnSet, OnDelete, OnPromote;
        public bool Visible => _layer.style.display == DisplayStyle.Flex;

        public ReputationPanel(VisualElement root)
        {
            _root = root;
            _layer = MapUiKit.Layer(root, "reputation");
            _layer.style.display = DisplayStyle.None;
            _p = new OriginalPanel(_layer, Xml, new[] { "ID_REPUTATION_SPR_BACK" });
            _confirm = new ConfirmBox(root);
            if (!_p.Loaded) { Debug.LogError("[GhostX] 원작 명예칭호 창(reputation.xml) 을 만들지 못함 → python -I tools/ui/import_hud_assets.py"); return; }

            _p.SetText("ID_REPUTATION_TXT_STATIC01", "명예칭호 변경");   // 원작 u_00377
            _p.SetText("ID_REPUTATION_TXT_STATIC04", "대기 명예칭호");   // 원작 u_00378
            // 줄 바탕 그림 2장(보통 · 고른 줄)은 원작이 실행 중 줄마다 그리는 견본 → 숨기고 그림만 씀
            _barSprite = BgOf(_p.Get("ID_REPUTATION_SPR_BAR"));
            _barSelSprite = BgOf(_p.Get("ID_REPUTATION_SPR_BARSELECTED"));
            _p.Show("ID_REPUTATION_SPR_BAR", false);
            _p.Show("ID_REPUTATION_SPR_BARSELECTED", false);

            // 창 안 클릭이 월드로 새지 않게 (틀 0,−10 ~ 288,397)
            var hit = new VisualElement { pickingMode = PickingMode.Position };
            hit.style.position = Position.Absolute;
            hit.style.left = 0; hit.style.top = -10; hit.style.width = 288; hit.style.height = 407;
            hit.RegisterCallback<PointerDownEvent>(e => e.StopPropagation());
            _p.Root.Insert(0, hit);

            _list = new VisualElement { pickingMode = PickingMode.Ignore };
            _list.style.position = Position.Absolute;
            _list.style.left = 18; _list.style.top = 71; _list.style.width = 258; _list.style.height = 198;
            _list.style.overflow = Overflow.Hidden;
            _p.Root.Add(_list);

            _p.OnClick("ID_REPUTATION_BTN_CLOSE", () => { GxAudio.Play("ui_btn_01"); SetVisible(false); });
            _p.OnClick("ID_REPUTATION_BTN_NAME", () => { });   // 원작 목록 머리(이름) — 정렬 기능 근거 없음
            _p.OnClick("ID_REPUTATION_BTN_DUE", () => { });    // 원작 목록 머리(기한)
            _p.OnClick("ID_REPUTATION_BTN_CHANGE", () =>
            {
                GxAudio.Play("ui_btn_01");
                if (_selected < 0 || _selectedStandby) return;
                OnSet?.Invoke(_selected);
            });
            _p.OnClick("ID_REPUTATION_BTN_DEL", () =>
            {
                GxAudio.Play("ui_btn_01");
                if (_selected <= 0) return;
                int id = _selected;
                _confirm.Ask("명예칭호를 삭제하시겠습니까?", () => OnDelete?.Invoke(id));   // 원작 s_00598
            });
            _p.OnClick("ID_REPUTATION_BTN_FORMAL", () =>
            {
                GxAudio.Play("ui_btn_01");
                if (_selected <= 0 || !_selectedStandby) return;
                OnPromote?.Invoke(_selected);
            });

            root.RegisterCallback<GeometryChangedEvent>(_ => Relayout());
            Relayout();
        }

        static UnityEngine.Sprite BgOf(VisualElement e)
        {
            if (e == null) return null;
            var bg = e.style.backgroundImage;
            return bg.keyword == StyleKeyword.Undefined ? bg.value.sprite : null;
        }

        void Relayout()
        {
            float w = _root.layout.width, h = _root.layout.height;
            if (float.IsNaN(w) || w <= 0 || h <= 0 || !_p.Loaded) return;
            _p.Layout(w, h, MapUiKit.HudScale(h));
        }

        public void Toggle() => SetVisible(!Visible);

        public void SetVisible(bool v)
        {
            if (v && !_p.Loaded) { Debug.LogError("[GhostX] 명예칭호 창을 열 수 없음 (reputation.xml 반입 안 됨)"); return; }
            _layer.style.display = v ? DisplayStyle.Flex : DisplayStyle.None;
            if (v) { _layer.BringToFront(); Relayout(); Redraw(); }
        }

        /// <summary>서버 목록 (S2C_TitleList) — 창이 닫혀 있어도 받아 둠</summary>
        public void Set(S2C_TitleList list)
        {
            _data = list;
            if (_selected > 0 && (list == null || !list.Titles.Exists(t => t.TitleId == _selected))) _selected = -1;
            if (Visible) Redraw();
        }

        static string Name(int id) =>
            id == NoneRow ? "없음 (명예칭호 장착 해제)"   // 원작 s_00599
            : ClientData.Data.Titles.TryGetValue(id, out var t) ? t.Name : $"칭호 {id}";

        static string Due(TitleInfo t) =>
            t.ExpiresAt <= 0 ? "-" : DateTimeOffset.FromUnixTimeSeconds(t.ExpiresAt).ToLocalTime().ToString("yyyy-MM-dd");

        void Redraw()
        {
            _list.Clear();
            int cur = _data?.Current ?? 0;
            var rows = new List<TitleInfo> { new TitleInfo { TitleId = NoneRow } };
            TitleInfo standby = null;
            if (_data != null)
                foreach (var t in _data.Titles)
                {
                    if (t.Standby) { if (standby == null) standby = t; }
                    else rows.Add(t);
                }
            for (int i = 0; i < rows.Count; i++) _list.Add(Row(rows[i], i * RowH, rows[i].TitleId == cur && rows[i].TitleId != NoneRow, false));

            var sb = _p.Get<ScrollView>("ID_REPUTATION_HIS_STANDBY");
            var sd = _p.Get<ScrollView>("ID_REPUTATION_HIS_STANDBY_DUE");
            sb?.Clear(); sd?.Clear();
            if (standby != null)
            {
                sb?.Add(Row(standby, 0, false, true, 173f));
                sd?.Add(Text(Due(standby), 12, Color.white));
            }
            // 원작 단추는 늘 보임 — 고른 줄에 맞지 않으면 눌러도 아무 일 없음(막힘 표시)
            _p.SetDim("ID_REPUTATION_BTN_CHANGE", _selected < 0 || _selectedStandby);
            _p.SetDim("ID_REPUTATION_BTN_DEL", _selected <= 0);
            _p.SetDim("ID_REPUTATION_BTN_FORMAL", _selected <= 0 || !_selectedStandby);
        }

        VisualElement Row(TitleInfo t, float top, bool current, bool standby, float width = 258f)
        {
            bool sel = _selected == t.TitleId && _selectedStandby == standby;
            var row = new VisualElement { pickingMode = PickingMode.Position };
            row.style.position = Position.Absolute;
            row.style.left = 0; row.style.top = top; row.style.width = width; row.style.height = RowH;
            var bg = sel ? _barSelSprite : null;
            if (bg != null)
            {
                row.style.backgroundImage = new StyleBackground(bg);
                row.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
            }
            var color = current ? CurrentColor : Color.white;
            var name = Text(Name(t.TitleId), 12, color);
            name.style.left = 4; name.style.width = standby ? width - 4 : 164;
            row.Add(name);
            if (!standby)
            {
                var due = Text(t.TitleId == NoneRow ? "" : Due(t), 12, color);
                due.style.left = 170; due.style.width = 84;
                due.style.unityTextAlign = TextAnchor.MiddleCenter;
                row.Add(due);
            }
            int id = t.TitleId;
            row.RegisterCallback<PointerDownEvent>(e =>
            {
                e.StopPropagation();
                if (e.button != 0) return;
                GxAudio.Play("ui_btn_01");
                _selected = id; _selectedStandby = standby;
                if (e.clickCount >= 2 && !standby) OnSet?.Invoke(id);   // 두 번 클릭 = [변경] (리메이크 편의)
                Redraw();
            });
            if (_barSprite != null && !sel)
            {
                row.RegisterCallback<PointerEnterEvent>(_ => { row.style.backgroundImage = new StyleBackground(_barSprite); row.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100)); });
                row.RegisterCallback<PointerLeaveEvent>(_ => row.style.backgroundImage = new StyleBackground(StyleKeyword.None));
            }
            return row;
        }

        static Label Text(string s, float size, Color c)
        {
            var l = new Label(s) { pickingMode = PickingMode.Ignore, enableRichText = false };
            l.style.position = Position.Absolute;
            l.style.top = 0; l.style.height = RowH;
            l.style.fontSize = size; l.style.color = c;
            l.style.unityTextAlign = TextAnchor.MiddleLeft;
            l.style.whiteSpace = WhiteSpace.NoWrap; l.style.overflow = Overflow.Hidden;
            l.style.paddingLeft = 0; l.style.paddingRight = 0; l.style.paddingTop = 0; l.style.paddingBottom = 0;
            l.style.marginLeft = 0; l.style.marginRight = 0; l.style.marginTop = 0; l.style.marginBottom = 0;
            return l;
        }
    }
}
