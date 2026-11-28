using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using GhostX.Client.Audio;
using GhostX.Shared.Data;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// 플레이어끼리 창(거래 · 휴대폰 · 마켓 · 크루) 공용 도구 (2026-11-28 SOCIAL, 26-거래_친구_마켓_크루.md).
    /// 원작 xml 의 list(목록) 요소는 OriginalPanel 이 그리지 않으므로, 같은 칸(target rect)에 스크롤 목록을 얹는다.
    /// 그림이 없는 BACK 칸은 어두운 반투명 판 (그래픽 개선 — 상점 창과 같은 톤).
    /// </summary>
    public static class SocialKit
    {
        public static readonly Color Back = new Color(0.05f, 0.07f, 0.1f, 0.9f);
        public static readonly Color RowSel = new Color(0.1f, 0.45f, 0.5f, 0.55f);
        public static readonly Color Dim = new Color(0.65f, 0.68f, 0.72f);
        public static readonly Color Gold = new Color(1f, 0.86f, 0.35f);

        /// <summary>화면 전체 겹 (처음엔 숨김)</summary>
        public static VisualElement Layer(VisualElement root, string name)
        {
            var l = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            l.style.position = Position.Absolute;
            l.style.left = 0; l.style.top = 0; l.style.right = 0; l.style.bottom = 0;
            l.style.display = DisplayStyle.None;
            root.Add(l);
            return l;
        }

        /// <summary>원작 HUD 와 같은 배율로 창 배치 (화면 크기가 바뀌면 다시)</summary>
        public static void AutoLayout(VisualElement root, Func<IEnumerable<OriginalPanel>> panels)
        {
            void Do()
            {
                float w = root.layout.width, h = root.layout.height;
                if (float.IsNaN(w) || w <= 0 || h <= 0) return;
                float s = Mathf.Clamp(h / 1080f, 0.6f, 2f);
                foreach (var p in panels()) if (p != null && p.Loaded) p.Layout(w, h, s);
            }
            root.RegisterCallback<GeometryChangedEvent>(_ => Do());
            Do();
        }

        /// <summary>그림 없는 바탕 칸 → 어두운 판 + 클릭이 뒤로 새지 않게</summary>
        public static void Dark(OriginalPanel p, string id)
        {
            var e = p.Get(id);
            if (e == null) return;
            e.style.backgroundColor = Back;
            e.pickingMode = PickingMode.Position;
        }

        static readonly Dictionary<string, string> s_xml = new Dictionary<string, string>();

        /// <summary>원작 xml 요소 id 의 target rect (x, y, w, h). 없으면 null + Error</summary>
        public static Rect? XmlRect(string xml, string id)
        {
            if (!s_xml.TryGetValue(xml, out var text)) s_xml[xml] = text = HudArt.Xml(xml) ?? "";
            var m = Regex.Match(text, "<id>" + Regex.Escape(id) + @"\s*:[^<]*</id>.*?<target>\s*<rect>\s*(-?\d+)\s+(-?\d+)\s+(-?\d+)\s+(-?\d+)", RegexOptions.Singleline);
            if (!m.Success) { Debug.LogError($"[GhostX] 원작 {xml} 에 {id} 칸 없음"); return null; }
            int x1 = int.Parse(m.Groups[1].Value), y1 = int.Parse(m.Groups[2].Value), x2 = int.Parse(m.Groups[3].Value), y2 = int.Parse(m.Groups[4].Value);
            return new Rect(x1, y1, x2 - x1, y2 - y1);
        }

        static void Place(VisualElement e, Rect r)
        {
            e.style.position = Position.Absolute;
            e.style.left = r.x; e.style.top = r.y; e.style.width = r.width; e.style.height = r.height;
        }

        /// <summary>원작 list 칸에 스크롤 목록</summary>
        public static ScrollView List(OriginalPanel p, string xml, string id, Rect? fallback = null)
        {
            var sv = new ScrollView(ScrollViewMode.Vertical) { name = id };
            var r = XmlRect(xml, id) ?? fallback ?? new Rect(0, 0, 100, 100);
            Place(sv, r);
            sv.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            p.Root.Add(sv);
            return sv;
        }

        public static Label Text(VisualElement parent, Rect r, float size, Color color, TextAnchor align = TextAnchor.MiddleLeft, bool wrap = false)
        {
            var l = new Label { pickingMode = PickingMode.Ignore, enableRichText = false };
            Place(l, r);
            l.style.fontSize = size; l.style.color = color; l.style.unityTextAlign = align;
            l.style.whiteSpace = wrap ? WhiteSpace.Normal : WhiteSpace.NoWrap;
            l.style.paddingLeft = 0; l.style.paddingRight = 0; l.style.paddingTop = 0; l.style.paddingBottom = 0;
            l.style.marginLeft = 0; l.style.marginRight = 0; l.style.marginTop = 0; l.style.marginBottom = 0;
            parent.Add(l);
            return l;
        }

        /// <summary>목록 한 줄 (누르면 고름 · 두 번 누르면 dbl)</summary>
        public static VisualElement Row(ScrollView list, string text, Color color, Action click, Action dbl = null, float size = 13)
        {
            var row = new Label(text) { enableRichText = false };
            var ub = UibigSettings.S;   // UIBIG: 휴대폰 · 크루 · 마켓 목록 줄도 원작 글자 + FontDelta (줄 높이도 같이 — 목록은 스크롤)
            if (ub.Enabled) size += ub.FontDelta;
            row.style.fontSize = size; row.style.color = color; row.style.height = size + 7;
            row.style.unityTextAlign = TextAnchor.MiddleLeft; row.style.whiteSpace = WhiteSpace.NoWrap; row.style.overflow = Overflow.Hidden;
            row.style.paddingLeft = 3; row.style.marginLeft = 0; row.style.marginTop = 0; row.style.marginBottom = 0;
            row.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 0) return;
                e.StopPropagation();
                GxAudio.Play("ui_btn_01");
                click?.Invoke();
                if (e.clickCount >= 2) dbl?.Invoke();
            });
            list.Add(row);
            return row;
        }

        public static void Select(ScrollView list, VisualElement row)
        {
            foreach (var c in list.Children()) c.style.backgroundColor = c == row ? RowSel : new Color(0, 0, 0, 0);
        }

        public static string ItemName(int id) => ClientData.Data != null && ClientData.Data.Items.TryGetValue(id, out var d) ? d.Name : id.ToString();

        /// <summary>
        /// 아이템 아이콘 = 가방과 같은 원작 아이콘 하나로 (InventoryPanel.ItemIcon — items.csv png · 요괴병기 초상 · 리메이크 물약 2001·2002 는 원작 삼각김밥·소다수 겉모습).
        /// 아이콘이 없으면 ItemIcon 이 Error 를 남기고, 칸은 종류 색 + 이름 글자(가방과 같은 규칙)
        /// </summary>
        public static void PaintItem(VisualElement cell, int itemId, int count, Label countLabel = null)
        {
            if (cell == null) return;
            var name = cell.Q<Label>("social-item-name");
            if (itemId == 0)
            {
                cell.style.backgroundImage = new StyleBackground(StyleKeyword.None);
                cell.style.backgroundColor = new Color(0, 0, 0, 0);
                if (countLabel != null) countLabel.text = "";
                if (name != null) name.text = "";
                return;
            }
            ItemDef def = null;
            ClientData.Data?.Items.TryGetValue(itemId, out def);
            var icon = GhostX.Client.Town.InventoryPanel.ItemIcon(itemId);
            cell.style.backgroundImage = icon != null ? new StyleBackground(icon) : new StyleBackground(StyleKeyword.None);
            cell.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
            var c = GhostX.Client.Town.InventoryPanel.TypeColor(def, itemId); c.a = icon != null ? 0f : 0.9f;
            cell.style.backgroundColor = c;
            if (icon == null)
            {
                if (name == null)
                {
                    name = new Label { name = "social-item-name", pickingMode = PickingMode.Ignore, enableRichText = false };
                    name.style.position = Position.Absolute; name.style.left = 0; name.style.right = 0; name.style.top = 0; name.style.bottom = 0;
                    name.style.unityTextAlign = TextAnchor.MiddleCenter; name.style.whiteSpace = WhiteSpace.Normal;
                    name.style.fontSize = 10; name.style.color = Color.white;
                    cell.Insert(0, name);
                }
                name.text = def?.Name ?? itemId.ToString();
            }
            else if (name != null) name.text = "";
            if (countLabel != null) countLabel.text = count > 1 ? count.ToString() : "";
        }

        /// <summary>원작 문자열 서식 표기([blue]…[/blue] · [red] · [green] · \n) 를 글자만 남김 — 라벨은 서식 해석을 끄고 씀</summary>
        public static string Plain(string s) => string.IsNullOrEmpty(s) ? "" : Regex.Replace(s, @"\[/?(blue|red|green|yellow|white|orange)\]", "");

        /// <summary>패널 좌표 pos 가 보이는 요소 e 위인지 (가방에서 끌어 놓기 판정)</summary>
        public static bool Over(VisualElement e, Vector2 pos)
        {
            for (var x = e; x != null; x = x.parent)
                if (x.resolvedStyle.display == DisplayStyle.None) return false;
            return e != null && e.worldBound.Contains(pos);
        }

        /// <summary>원 표기 (가방과 같은 "1만 2345원" 꼴)</summary>
        public static string Won(long v) => GhostX.Client.Town.InventoryPanel.Won(v);

        /// <summary>아이템 칸 위 개수 글</summary>
        public static Label CountOn(VisualElement cell)
        {
            var l = new Label { pickingMode = PickingMode.Ignore };
            l.style.position = Position.Absolute; l.style.right = 2; l.style.bottom = 0;
            l.style.fontSize = 12; l.style.color = Color.white;
            l.style.unityTextOutlineColor = Color.black; l.style.unityTextOutlineWidth = 1f;
            cell.Add(l);
            return l;
        }

        public static bool AnyFocused(VisualElement root) => root?.panel?.focusController?.focusedElement is TextField ||
                                                             (root?.panel?.focusController?.focusedElement as VisualElement)?.parent is TextField;
    }

    /// <summary>
    /// 원작 공용 메시지 상자 msgbox.xml (제목 "확인" s_00436) — 거래·친구·크루 신청 물음, 확인 물음, 알림.
    /// 여러 개가 겹치면 차례로 (원작 상자도 하나씩).
    /// </summary>
    public sealed class SocialMsgBox
    {
        const string Yes = "ID_MSGBOX_BTN_YES", No = "ID_MSGBOX_BTN_NO", Ok = "ID_MSGBOX_BTN_OK", Cancel = "ID_MSGBOX_BTN_CANCEL";
        readonly VisualElement _layer;
        readonly OriginalPanel _box;

        sealed class Item { public string Text, Title; public Action<bool> Answer; public bool Ask; public float Until; }
        readonly Queue<Item> _queue = new Queue<Item>();
        Item _cur;

        public bool Visible => _cur != null;

        public SocialMsgBox(VisualElement root)
        {
            _layer = SocialKit.Layer(root, "social-msgbox");
            _box = new OriginalPanel(_layer, "msgbox.xml");
            if (!_box.Loaded) { Debug.LogError("[GhostX] 원작 메시지 상자(msgbox.xml) 없음 → python -I tools/ui/import_hud_assets.py"); return; }
            _box.SetText("ID_MSGBOX_TXT_TITLE", "확인");
            var back = _box.Get("ID_MSGBOX_SPR_BACK");
            if (back != null) back.pickingMode = PickingMode.Position;
            var msg = _box.Get<Label>("ID_MSGBOX_TXT_MSG");
            if (msg != null) { msg.style.whiteSpace = WhiteSpace.Normal; msg.style.unityTextAlign = TextAnchor.UpperLeft; }
            _box.OnClick(Yes, () => Close(true));
            _box.OnClick(No, () => Close(false));
            _box.OnClick(Ok, () => Close(true));
            _box.OnClick(Cancel, () => Close(false));
            SocialKit.AutoLayout(root, () => new[] { _box });
        }

        /// <summary>[예][아니오] 물음. seconds &gt; 0 이면 그 시간 뒤 아니오 (응답 시간 — 서버도 같은 시간에 만료)</summary>
        public void Ask(string text, Action<bool> answer, float seconds = 0, string title = null)
        {
            _queue.Enqueue(new Item { Text = text, Title = title, Answer = answer, Ask = true, Until = seconds > 0 ? Time.time + seconds : 0 });
            Next();
        }

        /// <summary>[확인] 알림. answer = 확인을 누른 뒤 (없어도 됨)</summary>
        public void Tell(string text, string title = null, Action answer = null)
        {
            _queue.Enqueue(new Item { Text = text, Title = title, Ask = false, Answer = answer == null ? (Action<bool>)null : _ => answer() });
            Next();
        }

        void Next()
        {
            if (_cur != null || _queue.Count == 0 || !_box.Loaded) return;
            _cur = _queue.Dequeue();
            _box.SetText("ID_MSGBOX_TXT_TITLE", string.IsNullOrEmpty(_cur.Title) ? "확인" : _cur.Title);   // s_00436 확인 · 크루 창설 단계 제목 s_00131~
            _box.SetText("ID_MSGBOX_TXT_MSG", SocialKit.Plain(_cur.Text));
            _box.Show(Yes, _cur.Ask); _box.Show(No, _cur.Ask);
            _box.Show(Ok, !_cur.Ask); _box.Show(Cancel, false);
            _layer.style.display = DisplayStyle.Flex;
            _layer.BringToFront();
            GxAudio.Play("ui_btn_01");
        }

        void Close(bool yes)
        {
            if (_cur == null) return;
            GxAudio.Play("ui_btn_01");
            var c = _cur; _cur = null;
            _layer.style.display = DisplayStyle.None;
            try { c.Answer?.Invoke(yes); }
            finally { Next(); }
        }

        /// <summary>원작 keyinfo key_sociality = H "Answer phone" — 떠 있는 신청 물음에 [예] (추정: 이름만 확인)</summary>
        public bool AnswerYes()
        {
            if (_cur == null || !_cur.Ask) return false;
            Close(true);
            return true;
        }

        public void Tick()
        {
            if (_cur == null) return;
            if (_cur.Until > 0 && Time.time > _cur.Until) { Close(false); return; }
            var kb = Keyboard.current;
            if (kb == null) return;
            if (kb.escapeKey.wasPressedThisFrame) Close(false);
            else if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame) Close(true);
        }
    }
}
