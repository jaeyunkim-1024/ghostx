using System;
using System.Collections.Generic;
using System.Linq;
using GhostX.Client.Audio;
using GhostX.Client.View;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// NPC 기능 창 공통 (원작 interface xml 한 장 = OriginalPanel, 업스케일 그림·도현체, 화면 높이 1080 기준 배율).
    /// 근거 01.Rebuild/03.원작_동작_분석/25-NPC_기능.md. 칸에 아이템 올리기 = 창이 열려 있을 때 가방 칸 왼쪽 클릭 (원작 끌어놓기 대신 — 그래픽·조작 개선, TownController.NpcFn.cs).
    /// </summary>
    public abstract class NpcXmlWindow
    {
        protected readonly VisualElement RootEl, Layer;
        protected readonly OriginalPanel P;
        readonly List<OriginalPanel> _extra = new List<OriginalPanel>();
        public NpcDef Npc { get; protected set; }
        public int Code { get; protected set; }
        public bool Visible => Layer.style.display == DisplayStyle.Flex;
        public Action OnClosed;
        /// <summary>내 캐릭터 — 아이템 설명창(ItemTip)의 성별 · 레벨 빨강 · 칸 옵션 (GitHub #18, TownController.NpcFn.cs 가 채움)</summary>
        public Func<GhostX.Client.Net.SessionState> Viewer;
        /// <summary>아이템 설명창 = 가방과 같은 ItemTip (GitHub #18 — 예전 tooltip 이름 글자 대신)</summary>
        protected readonly GhostX.Client.Town.ItemTip Tip;

        protected NpcXmlWindow(VisualElement root, string xml, ICollection<string> hide = null)
        {
            RootEl = root;
            Layer = new VisualElement { name = "npcfn-" + xml, pickingMode = PickingMode.Ignore };
            Layer.style.position = Position.Absolute;
            Layer.style.left = 0; Layer.style.top = 0; Layer.style.right = 0; Layer.style.bottom = 0;
            Layer.style.display = DisplayStyle.None;
            root.Add(Layer);
            P = new OriginalPanel(Layer, xml, hide);
            if (!P.Loaded) Debug.LogError($"[GhostX] 원작 창({xml}) 을 만들지 못함 → python -I tools/ui/import_hud_assets.py 로 반입 후 다시");
            Tip = new GhostX.Client.Town.ItemTip(root);
            root.RegisterCallback<GeometryChangedEvent>(_ => Relayout());
        }

        /// <summary>
        /// 칸 e 에 마우스를 올리면 아이템 설명창 (가방과 같은 ItemTip). 칸의 아이템은 item() 이 그때 돌려줌 (없으면 숨김).
        /// extra = 맨 아래 조작 안내 (예: 창고 "오른쪽 클릭: 가방으로")
        /// </summary>
        protected void HookTip(VisualElement e, Func<ItemSlotInfo> item, string extra = null)
        {
            if (e == null) return;
            if (e.pickingMode == PickingMode.Ignore) e.pickingMode = PickingMode.Position;   // 원작 그림 칸은 기본 Ignore — 올림 이벤트를 받게
            e.RegisterCallback<PointerEnterEvent>(_ =>
            {
                var it = item();
                if (it == null || it.ItemId == 0) { Tip.Hide(); return; }
                Tip.ShowItem(it, Viewer?.Invoke(), e.worldBound, extra);
            });
            e.RegisterCallback<PointerLeaveEvent>(_ => Tip.Hide());
        }

        readonly HashSet<VisualElement> _tipHooked = new HashSet<VisualElement>();

        protected OriginalPanel Extra(string xml, ICollection<string> hide = null)
        {
            var e = new OriginalPanel(Layer, xml, hide);
            if (!e.Loaded) Debug.LogError($"[GhostX] 원작 창({xml}) 을 만들지 못함 → python -I tools/ui/import_hud_assets.py");
            _extra.Add(e);
            return e;
        }

        protected void Relayout()
        {
            float w = RootEl.layout.width, h = RootEl.layout.height;
            if (float.IsNaN(w) || w <= 0 || h <= 0) return;
            float s = Mathf.Clamp(h / 1080f, 0.6f, 2f);
            if (P.Loaded) P.Layout(w, h, s);
            foreach (var e in _extra) if (e.Loaded) e.Layout(w, h, s);
        }

        /// <summary>원작 xml 의 아이콘 칸(icon_item 시트 통째) 그림을 비움 — 게임이 아이콘을 채움</summary>
        protected static void ClearSlot(OriginalPanel p, string id) => p.SetSprite(id, null);

        /// <summary>
        /// 칸에 원작 아이템 아이콘 — 가방과 같은 한 곳(InventoryPanel.ItemIcon: 리메이크 전용 시험 아이템 = 원작 겉모습, 요괴병기 = 원작 초상).
        /// 아이콘이 없으면 ItemIcon 이 Error 를 남기고, 칸엔 이름 글자(원작 그림이 없을 때만)
        /// </summary>
        protected void SetIcon(OriginalPanel p, string id, int itemId, ItemSlotInfo slotItem = null)
        {
            var e = p.Get(id);
            if (e == null) return;
            var sp = itemId != 0 ? GhostX.Client.Town.InventoryPanel.ItemIcon(itemId) : null;
            p.SetSprite(id, sp);
            // 설명창 (GitHub #18): 칸 아이템(가방 칸이면 그 칸 — 옵션 · 강화 포함, 아니면 아이템 번호만)
            e.userData = itemId != 0 ? (slotItem != null && slotItem.ItemId == itemId ? slotItem : new ItemSlotInfo { ItemId = itemId, Count = 1 }) : null;
            if (_tipHooked.Add(e)) HookTip(e, () => e.userData as ItemSlotInfo);
            var nm = e.Q<Label>("npcfn-name");
            if (nm == null)
            {
                nm = new Label { name = "npcfn-name", pickingMode = PickingMode.Ignore };
                nm.style.position = Position.Absolute; nm.style.left = 0; nm.style.right = 0; nm.style.top = 0; nm.style.bottom = 0;
                nm.style.fontSize = 10; nm.style.color = Color.white; nm.style.whiteSpace = WhiteSpace.Normal; nm.style.unityTextAlign = TextAnchor.MiddleCenter;
                e.Add(nm);
            }
            nm.text = itemId != 0 && sp == null ? NameOf(itemId) : "";
        }

        protected static string NameOf(int itemId) => ClientData.Data.Items.TryGetValue(itemId, out var d) ? d.Name : $"아이템 {itemId}";

        protected void OpenFor(NpcDef npc, int code)
        {
            if (!P.Loaded) return;
            Npc = npc; Code = code;
            Layer.style.display = DisplayStyle.Flex;
            Layer.BringToFront();
            Relayout();
        }

        public void Close()
        {
            if (!Visible) return;
            Tip.Hide();
            Layer.style.display = DisplayStyle.None;
            OnClose();
            OnClosed?.Invoke();
        }

        protected virtual void OnClose() { }

        /// <summary>창이 열려 있을 때 가방 칸 왼쪽 클릭 → true 면 이 창이 씀</summary>
        public virtual bool PickBagItem(ItemSlotInfo item) => false;

        public void Tick()
        {
            if (!Visible) return;
            var kb = Keyboard.current;
            if (kb != null && kb.escapeKey.wasPressedThisFrame) Close();   // 원작 키 처리 못 찾음 — 다른 창과 같게 (추정)
        }

        protected static Label MakeLabel(float x, float y, float w, float h, float size, Color c)
        {
            var l = new Label { pickingMode = PickingMode.Ignore, enableRichText = true };
            l.style.position = Position.Absolute; l.style.left = x; l.style.top = y; l.style.width = w; l.style.height = h;
            l.style.fontSize = size; l.style.color = c; l.style.whiteSpace = WhiteSpace.Normal;
            l.style.paddingLeft = 0; l.style.paddingTop = 0; l.style.marginLeft = 0; l.style.marginTop = 0;
            return l;
        }
    }

    // ====================================================================== 창고 (bank.xml 8800)

    /// <summary>
    /// [창고] (원작 bank.xml ID_PARTITION_BANK 8800): 한 쪽 5열 × 6줄 = 30칸 × 탭 3 (원작 칸은 코드가 만듦 — ID_BANK_SPR_SLOT%d, 0x7988da),
    /// 열린 칸 밖 줄은 잠금 그림(LOCKSLOT). 창고 칸 오른쪽 클릭 = 가방으로, 가방 칸 오른쪽 클릭 = 창고로 (원작 이벤트 2, 묶음째). 연·닫는 소리 ui_eft_06 / ui_eft_07.
    /// </summary>
    public sealed class StoragePanel : NpcXmlWindow
    {
        const int Cols = 5, Rows = 6, PerPage = Cols * Rows;
        readonly List<VisualElement> _cells = new List<VisualElement>();
        int _page, _slots;
        List<ItemSlotInfo> _items = new List<ItemSlotInfo>();
        public Action<long> OnTakeOut;

        public StoragePanel(VisualElement root) : base(root, "bank.xml")
        {
            if (!P.Loaded) return;
            var back = P.Get("ID_BANK_SPR_BACK"); if (back != null) back.pickingMode = PickingMode.Position;
            for (int r = 0; r < Rows; r++)
                for (int c = 0; c < Cols; c++)
                {
                    var cell = new VisualElement { pickingMode = PickingMode.Position };
                    cell.style.position = Position.Absolute;
                    cell.style.left = 21 + c * 58.8f + 6; cell.style.top = 64 + r * 56 + 3; cell.style.width = 46; cell.style.height = 46;
                    cell.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
                    var nm = new Label { name = "nm", pickingMode = PickingMode.Ignore };
                    nm.style.position = Position.Absolute; nm.style.left = 0; nm.style.right = 0; nm.style.top = 0; nm.style.bottom = 0;
                    nm.style.fontSize = 10; nm.style.color = Color.white; nm.style.whiteSpace = WhiteSpace.Normal; nm.style.unityTextAlign = TextAnchor.MiddleCenter;
                    cell.Add(nm);
                    // 개수 = 가방 칸과 같은 모양 (왼위 14px 하늘색 — 원작 quick.xml SPR_COUNT, InventoryPanel)
                    var cnt = new Label { name = "cnt", pickingMode = PickingMode.Ignore };
                    cnt.style.position = Position.Absolute; cnt.style.left = 1; cnt.style.top = -1; cnt.style.fontSize = 14; cnt.style.color = new Color(0f, 1f, 1f);
                    cnt.style.unityTextOutlineColor = Color.black; cnt.style.unityTextOutlineWidth = 1f;
                    cell.Add(cnt);
                    int idx = r * Cols + c;
                    HookTip(cell, () => ItemAt(_page * PerPage + idx), "오른쪽 클릭: 가방으로");   // 가방과 같은 설명창 (GitHub #18)
                    cell.RegisterCallback<PointerDownEvent>(e =>
                    {
                        e.StopPropagation();
                        var it = ItemAt(_page * PerPage + idx);
                        if (it != null && e.button == 1) { Tip.Hide(); GxAudio.Play("ui_btn_01"); OnTakeOut?.Invoke(it.ItemUid); }
                    });
                    P.Root.Add(cell);
                    _cells.Add(cell);
                }
            for (int t = 1; t <= 3; t++) { int tt = t - 1; P.OnClick($"ID_BANK_BTN_TAB{t}", () => { GxAudio.Play("ui_btn_01"); _page = tt; Refresh(); }); }
            P.OnClick("ID_BANK_BTN_CLOSE", () => { GxAudio.Play("ui_btn_01"); Close(); });
            // 정렬 단추 2개 (GitHub #18 · 게시판 #56): 가방 창과 같은 알약 단추 · 같은 규칙(Rules.BagSortMode). 원작 한국판 bank.xml 엔 없음 —
            // 창 아래 오른쪽 (창 344×441 — 가방 창처럼 창 밑에 붙임, 오른쪽 끝 = 창 오른쪽 − 6)
            const float right = BankW - 6f, y = BankH + 2f;
            var w = GhostX.Client.Town.InventoryPanel.SortBtnWidth;
            GhostX.Client.Town.InventoryPanel.SortButton(P, right - 2 * w - 4f, y, "종류별 정렬", "bank-sort-1", () => Tip.Hide(), () => RequestSort(BagSortMode.Kind));
            GhostX.Client.Town.InventoryPanel.SortButton(P, right - w, y, "수량순 정렬", "bank-sort-2", () => Tip.Hide(), () => RequestSort(BagSortMode.Count));
        }

        /// <summary>원작 bank.xml 창 크기 (ID_BANK_SPR_BACK)</summary>
        const float BankW = 344f, BankH = 441f;
        /// <summary>창고 정렬 요청 (Rules.BagSortMode) → C2S_StorageSort (TownController.NpcFn.cs)</summary>
        public Action<BagSortMode> OnSort;

        void RequestSort(BagSortMode mode)
        {
            if (OnSort == null) { Debug.LogError("[GhostX] 창고 정렬 요청 처리가 연결되지 않음 (StoragePanel.OnSort)"); return; }
            OnSort(mode);
        }

        ItemSlotInfo ItemAt(int slot) => _items.FirstOrDefault(i => i.Slot == slot);

        /// <summary>열린 창고 칸 수 (서버 값 — [창고확장] 확인 문구 고를 때)</summary>
        public int Slots => _slots;

        public void Open(NpcDef npc, int code, int slots, IEnumerable<ItemSlotInfo> items)
        {
            OpenFor(npc, code);
            _slots = slots; _items = items.ToList(); _page = 0;
            GxAudio.Play("ui_eft_06");
            Refresh();
        }

        protected override void OnClose() => GxAudio.Play("ui_eft_07");

        /// <summary>창고 칸 수·아이템 갱신 (서버 결과)</summary>
        public void Apply(int slots, IEnumerable<ItemSlotInfo> changed, IEnumerable<long> removed)
        {
            if (slots > 0) _slots = slots;
            foreach (var uid in removed) _items.RemoveAll(i => i.ItemUid == uid);
            foreach (var c in changed)
            {
                _items.RemoveAll(i => i.ItemUid == c.ItemUid);
                if (c.Container == NpcFnRules.StorageContainer && c.Count > 0) _items.Add(c);
            }
            Refresh();
        }

        void Refresh()
        {
            if (!Visible) return;
            for (int i = 0; i < _cells.Count; i++)
            {
                int slot = _page * PerPage + i;
                var it = ItemAt(slot);
                var sp = it != null ? GhostX.Client.Town.InventoryPanel.ItemIcon(it.ItemId) : null;   // 가방과 같은 아이콘 한 곳 (없으면 Error + 이름 글자)
                _cells[i].style.backgroundImage = sp != null ? new StyleBackground(sp) : new StyleBackground(StyleKeyword.None);
                var bg = it != null ? GhostX.Client.Town.InventoryPanel.TypeColor(ClientData.Data.Items.TryGetValue(it.ItemId, out var d) ? d : null, it.ItemId) : Color.clear;
                _cells[i].style.backgroundColor = it != null && sp == null ? new Color(bg.r, bg.g, bg.b, 0.9f) : new Color(0, 0, 0, 0);
                _cells[i].Q<Label>("nm").text = it != null && sp == null ? NameOf(it.ItemId) : "";
                _cells[i].Q<Label>("cnt").text = it != null && it.Count > 1 ? it.Count.ToString() : "";
                _cells[i].style.display = slot < _slots ? DisplayStyle.Flex : DisplayStyle.None;
            }
            for (int r = 0; r < Rows; r++) P.Show($"ID_BANK_SPR_LOCKSLOT{r + 1}", _page * PerPage + r * Cols >= _slots);
        }
    }

    // ====================================================================== 소마 분리 (itemsoma.xml 86000 + itemsomawear.xml 88000)

    /// <summary>
    /// [소마분리] (X-1): 옷을 올리면 붙은 소마·비용 문의(원작 0x2399 → 0x239a, "예상 소요비용 : %d원" s_00265) → [분리] → 0x2447.
    /// 오른쪽 itemsomawear = 지금 입은 옷 5벌(머리·상의·하의·장갑·신발). [소켓] 탭 = 원작도 "아직 구현되지 않은 기능입니다."(s_00266).
    /// </summary>
    public sealed class SomaPanel : NpcXmlWindow
    {
        readonly OriginalPanel _wear;
        ItemSlotInfo _cloth;
        int _soma;
        public Action<long> OnQuery;
        public Action<long> OnDetach;
        public Action<string> OnMessage;
        public Func<IEnumerable<ItemSlotInfo>> Equipped = () => Enumerable.Empty<ItemSlotInfo>();

        public SomaPanel(VisualElement root) : base(root, "itemsoma.xml", new[] { "ID_ITEMSOMA_SPR_SLOTATTACH2", "ID_ITEMSOMA_SPR_ITEMSLOT_DISABLE" })
        {
            _wear = Extra("itemsomawear.xml", new[] { "ID_ITEMSOMAWEAR_SPR_SELECT" });
            if (!P.Loaded) return;
            foreach (var id in new[] { "ID_ITEMSOMA_SPR_SLOTITEM", "ID_ITEMSOMA_SPR_SLOTATTACH1", "ID_ITEMSOMA_SPR_SLOTSOMA" }) ClearSlot(P, id);
            for (int i = 1; i <= 5; i++) { int k = i; ClearSlot(_wear, $"ID_ITEMSOMAWEAR_SPR_ITEM{i}"); _wear.OnClick($"ID_ITEMSOMAWEAR_SPR_ITEM{i}", () => PickWorn(k)); }
            P.OnClick("ID_ITEMSOMA_BTN_DETACH", () =>
            {
                GxAudio.Play("ui_btn_01");
                if (_cloth == null || _soma == 0) { OnMessage?.Invoke("해제할 소마가 없습니다."); return; }   // s_01520
                OnDetach?.Invoke(_cloth.ItemUid);
                SetCloth(null);
            });
            P.OnClick("ID_ITEMSOMA_BTN_RESET", () => { GxAudio.Play("ui_eft_14"); SetCloth(null); });
            P.OnClick("ID_ITEMSOMA_BTN_SOCKET", () => OnMessage?.Invoke("아직 구현되지 않은 기능입니다."));   // s_00266 (원작도 미구현 탭)
            P.OnClick("ID_ITEMSOMA_BTN_ITEM", () => GxAudio.Play("ui_btn_01"));
            P.OnClick("ID_ITEMSOMA_BTN_CLOSE", () => { GxAudio.Play("ui_btn_01"); Close(); });
            P.OnClick("ID_ITEMSOMA_BTN_CLOSE2", () => { GxAudio.Play("ui_btn_01"); Close(); });
            _wear.OnClick("ID_ITEMSOMAWEAR_BTN_CLOSE", () => { GxAudio.Play("ui_btn_01"); Close(); });
        }

        public void Open(NpcDef npc, int code)
        {
            OpenFor(npc, code);
            SetCloth(null);
            var worn = Equipped().Where(i => NpcFnRules.IsCloth(i.ItemId)).ToList();
            for (int i = 1; i <= 5; i++) SetIcon(_wear, $"ID_ITEMSOMAWEAR_SPR_ITEM{i}", worn.FirstOrDefault(w => NpcFnRules.Kind(w.ItemId) == i)?.ItemId ?? 0);
        }

        void PickWorn(int kind)
        {
            var w = Equipped().FirstOrDefault(i => NpcFnRules.Kind(i.ItemId) == kind);
            if (w != null) PickBagItem(w);
        }

        public override bool PickBagItem(ItemSlotInfo item)
        {
            if (!Visible) return false;
            if (!NpcFnRules.IsCloth(item.ItemId)) { SetCloth(null); return true; }   // 원작: 옷(분류 1~5)이 아니면 창을 비움 (0x7604c0)
            SetCloth(item);
            GxAudio.Play("ui_eft_14");
            OnQuery?.Invoke(item.ItemUid);
            return true;
        }

        void SetCloth(ItemSlotInfo cloth)
        {
            _cloth = cloth; _soma = 0;
            SetIcon(P, "ID_ITEMSOMA_SPR_SLOTITEM", cloth?.ItemId ?? 0, cloth);
            SetIcon(P, "ID_ITEMSOMA_SPR_SLOTSOMA", 0);
            SetIcon(P, "ID_ITEMSOMA_SPR_SLOTATTACH1", 0);
            P.SetText("ID_ITEMSOMA_TXT_PRICE", "");
        }

        /// <summary>서버 문의 결과 (원작 0x239a)</summary>
        public void Info(S2C_SomaInfo m)
        {
            if (!Visible || _cloth == null || _cloth.ItemUid != m.ItemUid) return;
            _soma = m.SomaItemId;
            SetIcon(P, "ID_ITEMSOMA_SPR_SLOTSOMA", m.SomaItemId);
            SetIcon(P, "ID_ITEMSOMA_SPR_SLOTATTACH1", m.SomaItemId);
            P.SetText("ID_ITEMSOMA_TXT_PRICE", m.SomaItemId != 0 ? $"예상 소요비용 : {m.Cost}원" : "");   // s_00265
        }
    }

    // ====================================================================== 증폭옥 생성 (makejewel.xml 192000)

    /// <summary>
    /// [증폭옥생성] (트위너 Lv20~ · 비샤포 Lv50~, 한국판 전용): 목록(LST_JEWEL) = list_jewel 36줄, 고르면 결과·재료 3칸 "가방/창고/필요", 촉매 칸(가방에서 촉매 클릭).
    /// 원작 문구는 xml 기본 글(제목 "증폭옥 생성", "생성 재료(가방/창고/필요)", "참고 : 촉매제 없이 증폭옥 생성 가능.", "촉매제").
    /// </summary>
    public sealed class JewelPanel : NpcXmlWindow
    {
        readonly ScrollView _list;
        readonly Label _material;
        JewelRecipeDef _sel;
        int _catalyst;
        public Func<int, (int Bag, int Storage)> Have = _ => (0, 0);
        public Action<int, int> OnMake;

        public JewelPanel(VisualElement root) : base(root, "makejewel.xml", new[] { "ID_MAKEJEWEL_SPR_GUAGE00", "ID_MAKEJEWEL_SPR_GUAGE01" })
        {
            if (!P.Loaded) return;
            foreach (var id in new[] { "ID_MAKEJEWEL_SPR_MATERIAL_TARGET00", "ID_MAKEJEWEL_SPR_MATERIAL_TARGET01", "ID_MAKEJEWEL_SPR_MATERIAL_TARGET02", "ID_MAKEJEWEL_SPR_MATERIAL_TARGET03", "ID_MAKEJEWEL_SPR_MATERIAL_TARGET04" }) ClearSlot(P, id);
            P.SetText("ID_MAKEJEWEL_TXT_TITLE", "증폭옥 생성");
            P.SetText("ID_MAKEJEWEL_TXT_STATIC00", "생성 재료(가방/창고/필요)");
            P.SetText("ID_MAKEJEWEL_TXT_STATIC01", "촉매제");
            P.SetText("ID_MAKEJEWEL_TXT_STATIC03", "참고 : 촉매제 없이 증폭옥 생성 가능.");
            P.SetText("ID_MAKEJEWEL_TXT_ARROW", "◀");
            var bg = P.Get("ID_MAKEJEWEL_SPR_BG04"); if (bg != null) bg.pickingMode = PickingMode.Position;
            _list = new ScrollView(ScrollViewMode.Vertical) { pickingMode = PickingMode.Position };
            _list.style.position = Position.Absolute; _list.style.left = 34; _list.style.top = 82; _list.style.width = 280; _list.style.height = 97;
            P.Root.Add(_list);
            _material = MakeLabel(31, 384, 300, 76, 12, Color.white);
            P.Root.Add(_material);
            P.Show("ID_MAKEJEWEL_TXT_MATERIAL", false);
            P.OnClick("ID_MAKEJEWEL_BTN_MAKE", () =>
            {
                GxAudio.Play("ui_btn_01");
                if (_sel != null) OnMake?.Invoke(_sel.Id, _catalyst);
            });
            P.OnClick("ID_MAKEJEWEL_BTN_RESET", () => { GxAudio.Play("ui_btn_01"); _catalyst = 0; Refresh(); });
            P.OnClick("ID_MAKEJEWEL_BTN_CLOSE", () => { GxAudio.Play("ui_btn_01"); Close(); });
        }

        public void Open(NpcDef npc, int code)
        {
            OpenFor(npc, code);
            _list.Clear();
            foreach (var r in ClientData.Data.JewelRecipes.Values.OrderBy(r => r.Id))
            {
                var row = new Label(r.Title) { pickingMode = PickingMode.Position };
                row.style.fontSize = 14; row.style.color = Color.white; row.style.height = 20; row.style.unityTextAlign = TextAnchor.MiddleLeft;
                var rr = r;
                row.RegisterCallback<PointerDownEvent>(e => { e.StopPropagation(); if (e.button == 0) { GxAudio.Play("ui_btn_01"); _sel = rr; Refresh(); } });
                _list.Add(row);
            }
            _sel = null; _catalyst = 0;
            Refresh();
        }

        public override bool PickBagItem(ItemSlotInfo item)
        {
            if (!Visible) return false;
            if (NpcFnRules.CatalystGrade(item.ItemId) == 0) return false;
            _catalyst = item.ItemId;
            GxAudio.Play("ui_btn_01");
            Refresh();
            return true;
        }

        public void Refresh()
        {
            if (!Visible) return;
            foreach (var row in _list.Children()) row.style.backgroundColor = _sel != null && ((Label)row).text == _sel.Title ? new Color(0.1f, 0.45f, 0.5f, 0.6f) : new Color(0, 0, 0, 0);
            int result = _sel != null ? NpcFnRules.JewelResult(_sel, _catalyst) : 0;
            SetIcon(P, "ID_MAKEJEWEL_SPR_MATERIAL_TARGET00", result);
            P.SetText("ID_MAKEJEWEL_TXT_STATIC02", result != 0 ? NameOf(result) : "");
            var lines = new List<string>();
            for (int i = 0; i < 3; i++)
            {
                var has = _sel != null && i < _sel.Req.Count;
                var (item, need) = has ? _sel.Req[i] : (0, 0);
                SetIcon(P, $"ID_MAKEJEWEL_SPR_MATERIAL_TARGET0{i + 1}", item);
                P.SetText($"ID_MAKEJEWEL_TXT_MATERIAL0{i}_COUNT", has ? need.ToString() : "");
                P.SetText($"ID_MAKEJEWEL_TXT_MATERIAL0{i + 1}", has ? (i == 2 ? "요혼" : i == 0 ? "부품" : "조각") : "");
                if (has) { var (b, s) = Have(item); lines.Add($"{(b >= need ? "" : "<color=#FF6A6A>")}{NameOf(item)} : {b}/ {s}/ {need}{(b >= need ? "" : "</color>")}"); }
            }
            SetIcon(P, "ID_MAKEJEWEL_SPR_MATERIAL_TARGET04", _catalyst);
            _material.text = string.Join("\n", lines);
        }
    }

    // ====================================================================== 아이템 강화 (itemenchant.xml 94000)

    /// <summary>
    /// [아이템강화] (랲어랲어 Lv8~ · 데끼): 리매로 노란 옵션 추출(탭 ITEM, 단추 ENCHANT「추출」) / 강화(탭 SOCKET, 단추 DETACH「능력치강화」).
    /// 장비 칸 = 반지·목걸이·소마, 리매 칸 = 리매 1개. 옵션 3줄 + 라디오(추출은 직접 고름, 강화는 리매와 같은 종류 줄 자동). "예상 소요비용 : %d원"(s_00265).
    /// </summary>
    public sealed class EnchantPanel : NpcXmlWindow
    {
        /// <summary>옵션 이름 (도감 option_names 1~14)</summary>
        static readonly string[] OptionNames = { "", "힘", "기", "체", "속", "인", "모든 능력치", "HP", "GP", "물리 공격력", "정신 공격력", "물리 방어력", "정신 방어력", "크리티컬", "방어율" };
        byte _mode;
        ItemSlotInfo _item, _rimae;
        S2C_ItemOptions _itemOpt, _rimaeOpt;
        int _line = -1;
        Sprite _radioOff, _radioOn;
        public Action<long> OnQueryOptions;
        public Action<byte, long, long, byte> OnEnchant;
        public Action<string> OnMessage;

        public EnchantPanel(VisualElement root) : base(root, "itemenchant.xml")
        {
            if (!P.Loaded) return;
            ClearSlot(P, "ID_ITEMENCHANT_SPR_SLOTITEM"); ClearSlot(P, "ID_ITEMENCHANT_SPR_SLOTSOMA");
            _radioOff = HudArt.Crop("petbank_01", 387, 276, 403, 292);
            _radioOn = HudArt.Crop("petbank_01", 387, 292, 403, 308);
            for (int i = 1; i <= 3; i++) { int k = i - 1; P.OnClick($"ID_ITEMENCHANT_SPR_ATTR{i}", () => { if (_mode == 0) { GxAudio.Play("ui_btn_01"); _line = k; Refresh(); } }); }
            P.OnClick("ID_ITEMENCHANT_BTN_ITEM", () => { GxAudio.Play("ui_btn_01"); SetMode(0); });
            P.OnClick("ID_ITEMENCHANT_BTN_SOCKET", () => { GxAudio.Play("ui_btn_01"); SetMode(1); });
            P.OnClick("ID_ITEMENCHANT_BTN_ENCHANT", Send);
            P.OnClick("ID_ITEMENCHANT_BTN_DETACH", Send);
            P.OnClick("ID_ITEMENCHANT_BTN_RESET", () => { GxAudio.Play("ui_btn_01"); Clear(); });
            P.OnClick("ID_ITEMENCHANT_BTN_CLOSE", () => { GxAudio.Play("ui_btn_01"); Close(); });
            P.OnClick("ID_ITEMENCHANT_BTN_CLOSE2", () => { GxAudio.Play("ui_btn_01"); Close(); });
        }

        public void Open(NpcDef npc, int code) { OpenFor(npc, code); SetMode(0); }

        void SetMode(byte m) { _mode = m; Clear(); }

        void Clear() { _item = _rimae = null; _itemOpt = _rimaeOpt = null; _line = -1; Refresh(); }

        void Send()
        {
            GxAudio.Play("ui_btn_01");
            if (_item == null || _rimae == null || _line < 0) return;   // 원작 0x760c70: 두 칸 + 고른 줄
            OnEnchant?.Invoke(_mode, _item.ItemUid, _rimae.ItemUid, (byte)_line);
            Clear();
        }

        public override bool PickBagItem(ItemSlotInfo item)
        {
            if (!Visible) return false;
            if (item.ItemId == NpcFnRules.Rimae)
            {
                if (item.Count > 1) { OnMessage?.Invoke("하나의 리매만 올려야합니다."); return true; }   // s_00260
                _rimae = item; _rimaeOpt = null; OnQueryOptions?.Invoke(item.ItemUid);
            }
            else
            {
                if (!NpcFnRules.EnchantTarget(item.ItemId)) { OnMessage?.Invoke("소마, 반지, 목걸이 아이템을 올려야 합니다."); return true; }   // s_00254
                if (NpcFnRules.IsNamed(item.ItemId)) { OnMessage?.Invoke(_mode == 0 ? "고유아이템 능력치는 추출하실 수 없습니다." : "고유아이템에는 인첸트하실 수 없습니다."); return true; }   // s_00248 · s_00249
                _item = item; _itemOpt = null; _line = -1; OnQueryOptions?.Invoke(item.ItemUid);
            }
            GxAudio.Play("ui_btn_01");
            Refresh();
            return true;
        }

        public void Options(S2C_ItemOptions m)
        {
            if (!Visible) return;
            if (_item != null && _item.ItemUid == m.ItemUid)
            {
                _itemOpt = m;
                if (m.Grade < 2) OnMessage?.Invoke("일반 등급 아이템은 올릴 수 없습니다.");   // s_00250
                else if (m.Lines.All(l => l.Type == 0)) OnMessage?.Invoke(_mode == 0 ? "추출가능한 능력치가 없습니다." : "강화가능한 능력치가 없습니다.");   // s_00251 · s_00252
            }
            if (_rimae != null && _rimae.ItemUid == m.ItemUid)
            {
                _rimaeOpt = m;
                bool used = m.Lines.Count > 0 && m.Lines[0].Type != 0;
                if (_mode == 0 && used) OnMessage?.Invoke("사용하지 않은 리매를 올려야 합니다.");   // s_00259
                if (_mode == 1 && !used) OnMessage?.Invoke("능력치가 추출된 리매를 올려야 합니다.");   // s_00261
            }
            if (_mode == 1 && _itemOpt != null && _rimaeOpt != null && _rimaeOpt.Lines.Count > 0)
            {
                var t = _rimaeOpt.Lines[0].Type;
                _line = _itemOpt.Lines.FindIndex(l => l.Type == t && t != 0);   // 원작: 같은 종류 줄 자동 선택 (0x761a90)
                if (_line < 0) OnMessage?.Invoke("아이템에 리매의 속성과 일치하는 속성이 없습니다.");   // s_00256
            }
            Refresh();
        }

        void Refresh()
        {
            if (!Visible) return;
            P.Show("ID_ITEMENCHANT_BTN_ENCHANT", _mode == 0);
            P.Show("ID_ITEMENCHANT_BTN_DETACH", _mode == 1);
            SetIcon(P, "ID_ITEMENCHANT_SPR_SLOTITEM", _item?.ItemId ?? 0, _item);
            SetIcon(P, "ID_ITEMENCHANT_SPR_SLOTSOMA", _rimae?.ItemId ?? 0);
            for (int i = 0; i < 3; i++)
            {
                var l = _itemOpt != null && i < _itemOpt.Lines.Count ? _itemOpt.Lines[i] : null;
                P.SetText($"ID_ITEMENCHANT_TXT_ATTR{i + 1}", l != null && l.Type != 0 ? $"{(l.Type < OptionNames.Length ? OptionNames[l.Type] : $"옵션 {l.Type}")} {(l.Value >= 0 ? "+" : "")}{l.Value}" : "");
                P.SetText($"ID_ITEMENCHANT_TXT_RESULT_ATTR{i + 1}", "");   // 원작: 예상 수치는 안 보여 줌 (0x762833)
                P.SetSprite($"ID_ITEMENCHANT_SPR_ATTR{i + 1}", i == _line ? _radioOn : _radioOff);
            }
            int level = _item != null && ClientData.Data.Items.TryGetValue(_item.ItemId, out var d) ? d.Level : 0;
            P.SetText("ID_ITEMENCHANT_TXT_PRICE", _item != null ? $"예상 소요비용 : {NpcFnRules.EnchantCost(level)}원" : "");   // s_00265
            P.SetText("ID_ITEMENCHANT_TXT_COMMANT", _item != null && _rimae != null && _line >= 0
                ? (_mode == 0 ? "(-)능력치는 강화용으로 쓸 수 있습니다." : "강화 실패시 능력치가 하락할 수 있음") : "");   // s_00246 · s_00247
        }
    }
}
