using System;
using System.Collections.Generic;
using GhostX.Client.Audio;
using GhostX.Client.View;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// NPC 상점 창 (원작 shop.xml ID_PARTITION_SHOP 5000) + 개수 창 (원작 item_divide.xml 56100). 근거 01.Rebuild/03.원작_동작_분석/15-NPC_제노바.md
    /// - 품목·값·화폐 = data/npc_shops.csv (제노바 [상점] 요혼 3종 원, [BP상점] 슈퍼큐브 BP). 서버가 거리·돈·가방을 다시 확인.
    /// - 칸 12개(BBN57~68, 150×50, 2열 × 6줄)에 아이콘·이름·값, 쪽 넘김 PREV·NEXT + "쪽/전체".
    /// - 칸 클릭 = 고르기(SPR_SEL), [확인](DEALOK) = 사기 → 묶음 아이템이면 개수 창(추정) → OnBuy. [취소]·[닫기]·ESC = 닫기(추정).
    /// - 소지금 줄은 원작 문구 "소지금: %s"(s_00269) / "BP   : %d점"(s_00186) — 창 아래에 더함 (그래픽 개선).
    /// - 다른 NPC 용 탭(LVTAB·JEWELTAB·CLOTHTAB)·라디오·[모두 교환]은 숨김.
    /// </summary>
    public sealed class ShopPanel
    {
        const string Xml = "shop.xml", DivideXml = "item_divide.xml";
        const int PerPage = 12;
        static readonly string[] Hidden =
        {
            "ID_SHOP_BTN_LVTAB1", "ID_SHOP_BTN_LVTAB2", "ID_SHOP_BTN_LVTAB3", "ID_SHOP_BTN_LVTAB4",
            "ID_SHOP_BTN_JEWELTAB1", "ID_SHOP_BTN_JEWELTAB2",
            "ID_SHOP_BTN_CLOTHTAB1", "ID_SHOP_BTN_CLOTHTAB2", "ID_SHOP_BTN_CLOTHTAB3", "ID_SHOP_BTN_CLOTHTAB4", "ID_SHOP_BTN_CLOTHTAB5", "ID_SHOP_BTN_CLOTHTAB6",
            "ID_SHOP_BTN_ALLEXCHANGE", "ID_SHOP_SPR_RADIOTXT", "ID_SHOP_BTN_RADIO1", "ID_SHOP_BTN_RADIO2", "ID_SHOP_SPR_OVER",
        };
        /// <summary>원작 칸 순서: 왼쪽 열 57·59·61·63·65·67, 오른쪽 열 58·60·…·68 → 왼쪽 위부터 오른쪽으로 (추정 — 원작 목록 두 개 LST_ITEM·LST_ITEM2)</summary>
        static readonly int[] Cells = { 57, 58, 59, 60, 61, 62, 63, 64, 65, 66, 67, 68 };

        readonly VisualElement _root, _layer, _divLayer;
        readonly OriginalPanel _p, _div;
        readonly List<VisualElement> _cells = new List<VisualElement>();
        readonly Label _money;

        NpcDef _npc;
        int _code;
        List<ShopItemDef> _items = new List<ShopItemDef>();
        int _page, _sel = -1;
        Func<(long Gold, long Bp)> _wallet;
        /// <summary>마우스 올림 설명창 (가방과 같은 원작 tooltip.xml — 피드백 8, 2026-11-30: 상점에서 레벨 제한 · 성별 등 설명이 없었음)</summary>
        readonly GhostX.Client.Town.ItemTip _tip;
        /// <summary>내 캐릭터 (설명창 레벨 · 성별 빨강 판정)</summary>
        public Func<GhostX.Client.Net.SessionState> Viewer;

        /// <summary>(npc, 선택지 code, 아이템, 개수) → 서버 C2S_ShopBuy</summary>
        public Action<int, int, int, int> OnBuy;
        /// <summary>팔 수 있는 품목이 하나도 없을 때 (npc, 아이템 표에 없어 뺀 품목 수) — 창을 열지 않음</summary>
        public Action<NpcDef, int> OnEmpty;
        public bool Visible => _layer.style.display == DisplayStyle.Flex;
        public NpcDef Npc => _npc;
        /// <summary>상점 창을 연 선택지 번호 (팔기 C2S_ShopSell.Code — 피드백 14)</summary>
        public int Code => _code;

        public ShopPanel(VisualElement root, Func<(long Gold, long Bp)> wallet)
        {
            _root = root;
            _wallet = wallet;
            _layer = new VisualElement { name = "npc-shop", pickingMode = PickingMode.Ignore };
            _layer.style.position = Position.Absolute;
            _layer.style.left = 0; _layer.style.top = 0; _layer.style.right = 0; _layer.style.bottom = 0;
            _layer.style.display = DisplayStyle.None;
            root.Add(_layer);

            _p = new OriginalPanel(_layer, Xml, Hidden);
            _tip = new GhostX.Client.Town.ItemTip(root);
            if (!_p.Loaded) { Debug.LogError("[GhostX] 원작 상점 창(shop.xml) 을 만들지 못함 → python -I tools/ui/import_hud_assets.py 로 반입 후 다시"); return; }
            // 원작 BACK 은 그림 없는 칸 → 어두운 반투명 판 (그래픽 개선, CubePanel 과 같은 톤)
            var back = _p.Get("ID_SHOP_SPR_BACK");
            if (back != null) { back.style.backgroundColor = new Color(0.05f, 0.07f, 0.1f, 0.9f); back.pickingMode = PickingMode.Position; }

            for (int i = 0; i < Cells.Length; i++)
            {
                var frame = _p.Get($"ID_SHOP_SPR_BBN{Cells[i]}");
                var cell = new VisualElement { pickingMode = PickingMode.Position };
                cell.style.position = Position.Absolute;
                if (frame != null)
                {
                    cell.style.left = frame.style.left; cell.style.top = frame.style.top;
                    cell.style.width = frame.style.width; cell.style.height = frame.style.height;
                }
                else Debug.LogError($"[GhostX] 상점 창 칸 없음: ID_SHOP_SPR_BBN{Cells[i]}");
                var icon = new VisualElement { name = "icon", pickingMode = PickingMode.Ignore };
                icon.style.position = Position.Absolute; icon.style.left = 3; icon.style.top = 2; icon.style.width = 46; icon.style.height = 46;
                icon.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
                cell.Add(icon);
                var name = new Label { name = "name", pickingMode = PickingMode.Ignore };
                name.style.position = Position.Absolute; name.style.left = 52; name.style.top = 5; name.style.width = 96;
                name.style.fontSize = 13; name.style.color = Color.white; UiKit.Ellipsis(name);   // 넘치면 … (시드 이름 등)
                cell.Add(name);
                var price = new Label { name = "price", pickingMode = PickingMode.Ignore };
                price.style.position = Position.Absolute; price.style.left = 52; price.style.top = 26; price.style.width = 96;
                price.style.fontSize = 12; price.style.color = new Color(1f, 0.86f, 0.35f); price.style.whiteSpace = WhiteSpace.NoWrap;
                cell.Add(price);
                int idx = i;
                cell.RegisterCallback<PointerDownEvent>(e => { e.StopPropagation(); if (e.button == 0) Select(idx); });
                cell.RegisterCallback<PointerEnterEvent>(_ => ShowTip(idx, cell));
                cell.RegisterCallback<PointerLeaveEvent>(_ => _tip.Hide());
                _p.Root.Add(cell);
                _cells.Add(cell);
            }
            _money = new Label { pickingMode = PickingMode.Ignore, enableRichText = true };
            _money.style.position = Position.Absolute; _money.style.left = 24; _money.style.top = 440; _money.style.width = 300;
            _money.style.fontSize = 14; _money.style.color = Color.white;
            _p.Root.Add(_money);

            _p.OnClick("ID_SHOP_BTN_CLOSE", () => { GxAudio.Play("ui_btn_01"); Close(); });
            _p.OnClick("ID_SHOP_BTN_DEALCANCEL", () => { GxAudio.Play("ui_btn_01"); Close(); });
            _p.OnClick("ID_SHOP_BTN_DEALOK", () => { GxAudio.Play("ui_btn_01"); PressBuy(); });
            _p.OnClick("ID_SHOP_BTN_PREV", () => { GxAudio.Play("ui_btn_01"); _page = Mathf.Max(0, _page - 1); _sel = -1; Refresh(); });
            _p.OnClick("ID_SHOP_BTN_NEXT", () => { GxAudio.Play("ui_btn_01"); _page = Mathf.Min(Pages - 1, _page + 1); _sel = -1; Refresh(); });

            // 개수 창 (원작 item_divide.xml)
            _divLayer = new VisualElement { pickingMode = PickingMode.Ignore };
            _divLayer.style.position = Position.Absolute;
            _divLayer.style.left = 0; _divLayer.style.top = 0; _divLayer.style.right = 0; _divLayer.style.bottom = 0;
            _layer.Add(_divLayer);
            _div = new OriginalPanel(_divLayer, DivideXml, new[] { "ID_ITEMDIVIDE_TXT_EMPTY" });
            _div.Root.style.display = DisplayStyle.None;
            if (_div.Loaded)
            {
                var bg = _div.Get("ID_ITEMDIVIDE_SPR_BG");
                if (bg != null) bg.pickingMode = PickingMode.Position;
                _div.OnClick("ID_ITEMDIVIDE_BTN_OK", () => { GxAudio.Play("ui_btn_01"); ConfirmCount(); });
                _div.OnClick("ID_ITEMDIVIDE_BTN_CANCEL", () => { GxAudio.Play("ui_btn_01"); HideDivide(); });
            }
            else Debug.LogError("[GhostX] 원작 개수 창(item_divide.xml) 이 없음 → python -I tools/ui/import_hud_assets.py");

            root.RegisterCallback<GeometryChangedEvent>(_ => Relayout());
            Relayout();
        }

        int Pages => Mathf.Max(1, (_items.Count + PerPage - 1) / PerPage);
        bool IsBp => _items.Count > 0 && _items[0].Currency == ShopCurrency.Bp;

        void Relayout()
        {
            float w = _root.layout.width, h = _root.layout.height;
            if (float.IsNaN(w) || w <= 0 || h <= 0 || !_p.Loaded) return;
            float s = Mathf.Clamp(h / 1080f, 0.6f, 2f);   // 원작 HUD 창과 같은 배율
            _p.Layout(w, h, s);
            if (_div.Loaded) _div.Layout(w, h, s);
        }

        public void Open(NpcDef npc, NpcDialogDef dlg)
        {
            if (!_p.Loaded) { Debug.LogError("[GhostX] 상점 창을 열 수 없음 (shop.xml 반입 안 됨)"); return; }
            // 아이템 표에 아직 없는 원작 번호 품목은 뺌 (아이템 변환기가 원작 번호로 넣으면 보임 — 25-NPC_기능.md §상점)
            var list = npc.ShopItems(dlg.Code, ClientData.Data.Items, out var pending);
            if (pending > 0)
                Debug.LogWarning($"[GhostX] NPC {npc.Id} {npc.Name} 선택지 {dlg.Code} 상점: 원작 품목 {pending}종이 아이템 표(items.csv)에 아직 없어 빠짐 (아이템 변환기 대기)");
            if (list.Count == 0)
            {
                Debug.LogError($"[GhostX] NPC {npc.Id} {npc.Name} 선택지 {dlg.Code} 상점에 팔 수 있는 품목이 없음 (npc_shops.csv {(npc.Shops.ContainsKey(dlg.Code) ? "품목이 전부 아이템 표에 없음" : "에 원작 품목 자료 없음")})");
                OnEmpty?.Invoke(npc, pending);
                return;
            }
            _npc = npc; _code = dlg.Code; _items = list; _page = 0; _sel = -1;
            // 제목: 원작 "%s의 판매 품목"(s_01597) + 머리말 [상점]/[BP상점](s_00156/s_00155) — 어느 문자열을 쓰는지는 추정
            _p.SetText("ID_SHOP_TXT_TITLE", $"{npc.Name}의 판매 품목 {(IsBp ? "[BP상점]" : "[상점]")}");
            _layer.style.display = DisplayStyle.Flex;
            _layer.BringToFront();
            HideDivide();
            Refresh();
        }

        public void Close()
        {
            if (!Visible) return;
            HideDivide();
            _tip?.Hide();
            _layer.style.display = DisplayStyle.None;
        }

        /// <summary>칸·쪽·소지금 다시 그림 (가방·돈이 바뀌면 TownController 가 부름)</summary>
        public void Refresh()
        {
            if (!Visible) return;
            for (int i = 0; i < _cells.Count; i++)
            {
                int k = _page * PerPage + i;
                var cell = _cells[i];
                var icon = cell.Q("icon"); var name = cell.Q<Label>("name"); var price = cell.Q<Label>("price");
                if (k >= _items.Count) { cell.style.display = DisplayStyle.None; continue; }
                cell.style.display = DisplayStyle.Flex;
                var it = _items[k];
                // QA #44: 아이콘은 가방과 같은 한 곳(InventoryPanel.ItemIcon — 리메이크 id → 출처 → 원작 칸, 요괴병기 = 초상)으로. 없으면 ItemIcon 이 Error 한 번
                var sp = GhostX.Client.Town.InventoryPanel.ItemIcon(it.ItemId);
                icon.style.backgroundImage = sp != null ? new StyleBackground(sp) : new StyleBackground(StyleKeyword.None);
                name.text = ClientData.Data.Items.TryGetValue(it.ItemId, out var def) ? def.Name : it.ItemId.ToString();
                price.text = it.Currency == ShopCurrency.Bp ? $"{it.Price:N0} BP" : GhostX.Client.Town.InventoryPanel.Won(it.Price);
                bool sel = k == _sel;
                cell.style.backgroundColor = sel ? new Color(0.1f, 0.45f, 0.5f, 0.5f) : new Color(0, 0, 0, 0);
            }
            // 원작 고른 칸 표시 SPR_SEL (159×60) 을 고른 칸 위로
            var selSpr = _p.Get("ID_SHOP_SPR_SEL");
            int si = _sel - _page * PerPage;
            if (selSpr != null)
            {
                bool on = _sel >= 0 && si >= 0 && si < _cells.Count;
                selSpr.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
                if (on) { selSpr.style.left = _cells[si].style.left.value.value - 4; selSpr.style.top = _cells[si].style.top.value.value - 5; selSpr.BringToFront(); }
            }
            _p.SetText("ID_SHOP_TXT_PAGE", $"{_page + 1}/{Pages}");
            var (gold, bp) = _wallet();
            _money.text = IsBp ? $"<color=#7CFF8A>BP   : {bp:N0}점</color>" : $"소지금: {GhostX.Client.Town.InventoryPanel.Won(gold)}";
        }

        /// <summary>상점 칸 설명창 = 가방과 같은 내용(InventoryPanel.Describe) + 값</summary>
        void ShowTip(int cellIndex, VisualElement cell)
        {
            int k = _page * PerPage + cellIndex;
            if (_tip == null || k >= _items.Count) { _tip?.Hide(); return; }
            var it = _items[k];
            var lines = GhostX.Client.Town.InventoryPanel.Describe(new ItemSlotInfo { ItemId = it.ItemId, Count = 1 }, Viewer?.Invoke());
            var nl = lines.IndexOf('\n');
            _tip.ShowText(nl >= 0 ? lines.Substring(0, nl) : lines, nl >= 0 ? lines.Substring(nl + 1) : "", cell.worldBound);
        }

        void Select(int cellIndex)
        {
            int k = _page * PerPage + cellIndex;
            if (k >= _items.Count) return;
            GxAudio.Play("ui_btn_01");
            _sel = k;
            Refresh();
        }

        void PressBuy()
        {
            if (_sel < 0 || _sel >= _items.Count) return;
            var it = _items[_sel];
            int stack = ClientData.Data.Items.TryGetValue(it.ItemId, out var def) ? Mathf.Max(1, def.Stack) : 1;
            if (stack <= 1 || !_div.Loaded) { OnBuy?.Invoke(_npc.Id, _code, it.ItemId, 1); return; }
            // 묶음 아이템: 개수 창 (최대 = 묶음 크기 — 원작 MAX 칸 뜻은 추정)
            _div.SetText("ID_ITEMDIVIDE_TXT_MSG", def.Name);
            _div.SetText("ID_ITEMDIVIDE_TXT_MAX", stack.ToString());
            var tf = _div.Get<TextField>("ID_ITEMDIVIDE_EDT_CNT");
            if (tf != null) tf.value = "1";
            _div.Root.style.display = DisplayStyle.Flex;
            _divLayer.pickingMode = PickingMode.Position;
            _divLayer.BringToFront();
            tf?.Focus();
        }

        void ConfirmCount()
        {
            if (_sel < 0 || _sel >= _items.Count) { HideDivide(); return; }
            var it = _items[_sel];
            var tf = _div.Get<TextField>("ID_ITEMDIVIDE_EDT_CNT");
            int stack = ClientData.Data.Items.TryGetValue(it.ItemId, out var def) ? Mathf.Max(1, def.Stack) : 1;
            if (tf == null || !int.TryParse(tf.value.Trim(), out var n) || n < 1 || n > stack) { _div.SetText("ID_ITEMDIVIDE_TXT_MSG", "구입 개수를 확인해주세요."); return; }   // 원작 s_00281
            HideDivide();
            OnBuy?.Invoke(_npc.Id, _code, it.ItemId, n);
        }

        void HideDivide()
        {
            if (_div == null || !_div.Loaded) return;
            _div.Root.style.display = DisplayStyle.None;
            _divLayer.pickingMode = PickingMode.Ignore;
        }

        bool DivideOpen => _div != null && _div.Loaded && _div.Root.style.display == DisplayStyle.Flex;

        /// <summary>ESC = 개수 창 → 상점 닫기 (추정). 개수 창에서 Enter = 확인</summary>
        public void Tick()
        {
            if (!Visible) return;
            var kb = Keyboard.current;
            if (kb == null) return;
            if (kb.escapeKey.wasPressedThisFrame) { if (DivideOpen) HideDivide(); else Close(); }
            else if (DivideOpen && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame)) ConfirmCount();
        }

        /// <summary>개수 입력 중이면 이동·채팅 키를 막아야 함</summary>
        public bool Typing => DivideOpen;
    }
}
