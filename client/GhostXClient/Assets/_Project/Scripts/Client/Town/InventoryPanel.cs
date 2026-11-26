using System;
using System.Collections.Generic;
using GhostX.Client.Net;
using GhostX.Client.UI;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 가방 창(B) + 아이템 퀵바(키 1~4, 원작 keyinfo).
    /// - 가방 30칸(6×5) + 장비 3칸(무기·방어구·장신구) + 골드. 칸 위에 마우스 = 설명, 더블클릭 = 사용·장착(장비 칸은 해제),
    ///   오른쪽 클릭 = 메뉴(사용·장착·퀵슬롯 등록·버리기). 버리기는 한 번 더 확인.
    /// - 퀵바: 원작 quick.xml 처럼 아이템 4칸(개수 표시), 스킬 바 오른쪽. 퀵슬롯 번호 3~6 으로 서버에 저장(C2S_SetQuickslot).
    /// 아이콘: 원작 아이템 아이콘 묶음(icon_item_*.png)과 아이템 번호의 대응을 찾지 못해 종류별 색 칸 + 글자로 그린다.
    /// 화면만 그리고, 요청은 TownController 가 서버로 보낸다 (가방은 서버 응답 S2C_InventoryDelta 로만 바뀜).
    /// </summary>
    public sealed class InventoryPanel
    {
        /// <summary>
        /// 원작 금액 표기 (만 단위): 56762346 → "5676만 2346원", 120000 → "12만원", 400 → "400원".
        /// 근거: 원작 market.xml "소지금 : 5676만 2346원", "12만 4062원", "12만원", "400원"
        /// </summary>
        public static string Won(long v)
        {
            if (v < 0) return "-" + Won(-v);
            long man = v / 10000, rest = v % 10000;
            if (man == 0) return $"{rest}원";
            return rest == 0 ? $"{man}만원" : $"{man}만 {rest}원";
        }

        public const int Cols = 6;
        public const int QuickFirst = 3;     // 퀵슬롯 3~6 = 키 4~7
        public const int QuickCount = 4;
        const float Cell = 44f;

        public Action<long> OnUse;
        public Action<long> OnEquip;
        public Action<byte> OnUnequip;
        /// <summary>요괴병기를 데리고 다니는 대기 칸(1·2)에 넣기 (원작 userbar 대기 2칸)</summary>
        public Action<long, byte> OnSetWait;
        public Action<long, int> OnDiscard;
        /// <summary>(퀵슬롯 번호, 아이템 id — 0 이면 비움)</summary>
        public Action<int, int> OnSetQuick;
        /// <summary>퀵바 칸 사용 (0~3)</summary>
        public Action<int> OnQuickUse;
        /// <summary>큐브 → 연성 창 열기 (14-큐브_요혼.md)</summary>
        public Action<long> OnOpenCube;
        /// <summary>요혼 순도 낮추기 (원작: 요혼 오른쪽 클릭)</summary>
        public Action<long> OnSoulConvert;
        /// <summary>GX-Seed 도감 등록 (원작: 시드 오른쪽 클릭 → "시드를 도감에 등록하시겠습니까?" s_01408)</summary>
        public Action<long> OnSeedRegister;

        readonly VisualElement _root;
        readonly VisualElement _window, _bagGrid, _equipRow, _quickBar, _menu, _confirm, _tooltip;
        readonly Label _gold, _tipText, _confirmText;
        readonly List<VisualElement> _bagCells = new List<VisualElement>();
        readonly List<VisualElement> _equipCells = new List<VisualElement>();
        readonly List<VisualElement> _quickCells = new List<VisualElement>();
        readonly List<VisualElement> _quickMasks = new List<VisualElement>();
        /// <summary>원작 HUD 퀵바에 붙었는지 — 붙으면 빈 칸은 투명(원작 은색 칸이 보이게), 찬 칸은 반투명</summary>
        bool _quickAttached;
        SessionState _s;
        Action _confirmYes;

        static readonly string[] EquipNames = { "무기", "방어구", "장신구" };

        public bool Visible => _window.style.display == DisplayStyle.Flex;

        public InventoryPanel(VisualElement root)
        {
            _root = root;

            // ---- 가방 창 (오른쪽 가운데) ----
            _window = new VisualElement();
            _window.style.position = Position.Absolute;
            _window.style.right = 12; _window.style.top = 90;
            _window.style.width = Cols * (Cell + 4) + 20;
            _window.style.backgroundColor = new Color(0.07f, 0.08f, 0.1f, 0.92f);
            Pad(_window, 10);
            Round(_window, 6);
            _window.style.display = DisplayStyle.None;
            root.Add(_window);

            var head = UiKit.Row();
            var title = new Label("가방  (I)");
            title.style.unityFontStyleAndWeight = FontStyle.Bold; title.style.fontSize = 15; title.style.color = UiKit.Text;
            title.style.flexGrow = 1;
            head.Add(title);
            var close = new Button(() => SetVisible(false)) { text = "닫기" };
            close.style.height = 22;
            head.Add(close);
            _window.Add(head);

            _window.Add(Caption("장비"));
            _equipRow = UiKit.Row();
            _window.Add(_equipRow);
            for (int i = 0; i < SessionState.EquipSlots; i++)
            {
                int slot = i;
                var c = MakeCell(EquipNames[i]);
                c.RegisterCallback<PointerDownEvent>(e => OnEquipPointer(slot, e));
                c.RegisterCallback<PointerEnterEvent>(e => ShowTip(_s?.Equipped(slot), c));
                c.RegisterCallback<PointerLeaveEvent>(_ => HideTip());
                _equipCells.Add(c);
                _equipRow.Add(c);
            }

            _window.Add(Caption("가방"));
            _bagGrid = new VisualElement();
            _bagGrid.style.flexDirection = FlexDirection.Row;
            _bagGrid.style.flexWrap = Wrap.Wrap;
            _window.Add(_bagGrid);
            for (int i = 0; i < SessionState.BagSlots; i++)
            {
                int slot = i;
                var c = MakeCell("");
                c.RegisterCallback<PointerDownEvent>(e => OnBagPointer(slot, e));
                c.RegisterCallback<PointerEnterEvent>(e => ShowTip(_s?.BagAt(slot), c));
                c.RegisterCallback<PointerLeaveEvent>(_ => HideTip());
                _bagCells.Add(c);
                _bagGrid.Add(c);
            }

            _gold = new Label();
            _gold.style.marginTop = 6; _gold.style.color = new Color(1f, 0.85f, 0.35f); _gold.style.fontSize = 14;
            _window.Add(_gold);
            var help = new Label("더블클릭 = 사용·장착 · 오른쪽 클릭 = 메뉴");
            help.style.fontSize = 11; help.style.color = UiKit.Dim; help.style.marginTop = 2;
            _window.Add(help);

            // ---- 아이템 퀵바 (스킬 바 오른쪽, 원작 4칸) ----
            _quickBar = new VisualElement();
            _quickBar.style.position = Position.Absolute;
            _quickBar.style.left = Length.Percent(50);
            _quickBar.style.marginLeft = 140;
            _quickBar.style.bottom = 18;
            _quickBar.style.flexDirection = FlexDirection.Row;
            root.Add(_quickBar);
            for (int i = 0; i < QuickCount; i++)
            {
                int q = i;
                var c = MakeCell("", 52f);
                var key = new Label((q + 1).ToString()) { pickingMode = PickingMode.Ignore };
                key.style.position = Position.Absolute; key.style.left = 2; key.style.top = 0;
                key.style.fontSize = 11; key.style.color = UiKit.Notice;
                c.Add(key);
                var mask = new VisualElement { pickingMode = PickingMode.Ignore };
                mask.style.position = Position.Absolute;
                mask.style.left = 0; mask.style.right = 0; mask.style.bottom = 0;
                mask.style.height = Length.Percent(0);
                mask.style.backgroundColor = new Color(0f, 0f, 0f, 0.65f);
                c.Add(mask);
                c.RegisterCallback<PointerDownEvent>(e =>
                {
                    if (e.button == 1) OnSetQuick?.Invoke(QuickFirst + q, 0);
                    else if (e.button == 0) OnQuickUse?.Invoke(q);
                    e.StopPropagation();
                });
                c.RegisterCallback<PointerEnterEvent>(e =>
                {
                    var itemId = QuickItem(q);
                    if (itemId != 0 && _s != null) ShowTip(_s.FirstInBag(itemId) ?? new ItemSlotInfo { ItemId = itemId }, c, extra: "왼쪽 클릭·키 = 사용 · 오른쪽 클릭 = 비우기");
                });
                c.RegisterCallback<PointerLeaveEvent>(_ => HideTip());
                _quickCells.Add(c);
                _quickMasks.Add(mask);
                _quickBar.Add(c);
            }

            // ---- 메뉴·확인·설명 ----
            _menu = new VisualElement();
            _menu.style.position = Position.Absolute;
            _menu.style.backgroundColor = new Color(0.12f, 0.13f, 0.16f, 0.97f);
            Pad(_menu, 4); Round(_menu, 4);
            _menu.style.display = DisplayStyle.None;
            root.Add(_menu);

            _confirm = UiKit.Panel(300);
            _confirm.style.position = Position.Absolute;
            _confirm.style.left = Length.Percent(50);
            _confirm.style.top = Length.Percent(40);
            _confirm.style.translate = new Translate(Length.Percent(-50), 0);
            _confirm.style.display = DisplayStyle.None;
            _confirmText = UiKit.Line("");
            _confirm.Add(_confirmText);
            var row = UiKit.Row();
            var yes = UiKit.Btn("버리기", () => { _confirm.style.display = DisplayStyle.None; _confirmYes?.Invoke(); }, primary: true);
            var no = UiKit.Btn("취소", () => _confirm.style.display = DisplayStyle.None);
            yes.style.flexGrow = 1; no.style.flexGrow = 1; no.style.marginLeft = 6;
            row.Add(yes); row.Add(no);
            _confirm.Add(row);
            root.Add(_confirm);

            _tooltip = new VisualElement { pickingMode = PickingMode.Ignore };
            _tooltip.style.position = Position.Absolute;
            _tooltip.style.backgroundColor = new Color(0.02f, 0.02f, 0.03f, 0.95f);
            Pad(_tooltip, 6); Round(_tooltip, 4);
            _tooltip.style.maxWidth = 260;
            _tooltip.style.display = DisplayStyle.None;
            _tipText = new Label { pickingMode = PickingMode.Ignore, enableRichText = false };
            _tipText.style.whiteSpace = WhiteSpace.Normal; _tipText.style.color = UiKit.Text; _tipText.style.fontSize = 13;
            _tooltip.Add(_tipText);
            root.Add(_tooltip);

            // 다른 곳을 누르면 메뉴 닫기
            root.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.target is VisualElement t && (t == _menu || _menu.Contains(t))) return;   // 메뉴 안 버튼은 눌려야 함
                HideMenu();
            }, TrickleDown.TrickleDown);
        }

        // ------------------------------------------------------------------ 표시

        public void Toggle() => SetVisible(!Visible);

        public void SetVisible(bool v)
        {
            _window.style.display = v ? DisplayStyle.Flex : DisplayStyle.None;
            if (!v) { HideMenu(); HideTip(); }
        }

        public void Refresh(SessionState s)
        {
            _s = s;
            if (s == null) return;
            for (int i = 0; i < _bagCells.Count; i++) Paint(_bagCells[i], s.BagAt(i), "");
            for (int i = 0; i < _equipCells.Count; i++) Paint(_equipCells[i], s.Equipped(i), EquipNames[i]);
            // 원작 화폐 = 원, 표기도 원작대로 (사용자 확정 2026-11-26: "통화 단위는 원작처럼, 마음대로 의역하지 말고").
            // 원작 market.xml "소지금 : 5676만 2346원" — 만 단위 표기 (내부 이름 Gold 는 그대로)
            _gold.text = $"소지금 : {Won(s.Gold)}    BP  {s.Bp:N0}";
            for (int q = 0; q < QuickCount; q++)
            {
                var itemId = QuickItem(q);
                var cell = _quickCells[q];
                int have = 0;
                if (itemId == 0) Paint(cell, null, "");
                else
                {
                    have = s.CountInBag(itemId);
                    Paint(cell, new ItemSlotInfo { ItemId = itemId, Count = have }, "", dim: have == 0);
                }
                if (_quickAttached)
                {
                    // 원작 칸 그림 위: 빈 칸은 투명, 아이템 칸은 종류 색을 옅게 (원작 아이템 아이콘 대응표가 아직 없음 — 09-인게임_HUD.md 남은 것)
                    if (itemId == 0) cell.style.backgroundColor = Color.clear;
                    else
                    {
                        ClientData.Data.Items.TryGetValue(itemId, out var def);
                        var tc = TypeColor(def, itemId);
                        if (have == 0) tc *= 0.45f;
                        tc.a = 0.55f;
                        cell.style.backgroundColor = tc;
                    }
                    Round(cell, 4);
                }
            }
        }

        /// <summary>퀵바 칸 q 의 아이템 id (없으면 0)</summary>
        public int QuickItem(int q)
        {
            var info = _s?.Quick[QuickFirst + q];
            return info != null && info.Kind == QuickslotKind.Item ? (int)info.RefId : 0;
        }

        /// <summary>
        /// 원작 HUD 퀵바(quick.xml)의 칸 4개에 퀵 칸을 옮겨 붙임 — 칸 틀·자리는 원작 그림, 칸 안(아이템·개수·쿨타임)은 여기서 그림.
        /// 원작 HUD 가 없으면(그림 미반입) 아무것도 안 함
        /// </summary>
        public void AttachQuick(IList<VisualElement> slots)
        {
            if (slots == null || slots.Count < QuickCount) return;
            for (int q = 0; q < QuickCount; q++)
            {
                var c = _quickCells[q];
                c.RemoveFromHierarchy();
                c.style.position = Position.Absolute;
                c.style.left = 0; c.style.top = 0; c.style.right = 0; c.style.bottom = 0;
                c.style.width = StyleKeyword.Auto; c.style.height = StyleKeyword.Auto;
                c.style.marginRight = 0; c.style.marginBottom = 0;
                c.style.backgroundColor = Color.clear;
                c.style.borderTopWidth = 0; c.style.borderBottomWidth = 0; c.style.borderLeftWidth = 0; c.style.borderRightWidth = 0;
                // 원작 칸 그림(petbank_01)에 번호 1~4 가 이미 그려져 있음 → 우리 번호 글자는 숨김
                foreach (var l in c.Query<Label>().ToList()) if (l.name != "name" && l.name != "count") l.style.display = DisplayStyle.None;
                // 개수: 원작 ID_QUICK_SPR_COUNT 자리·모양 (칸 왼위, 14px, 하늘색 ff00ffff — quick.xml)
                var count = c.Q<Label>("count");
                if (count != null)
                {
                    count.style.right = StyleKeyword.Auto; count.style.bottom = StyleKeyword.Auto;
                    count.style.left = -2; count.style.top = -1;
                    count.style.fontSize = 14;
                    count.style.color = new Color(0f, 1f, 1f);
                }
                slots[q].Add(c);
            }
            _quickAttached = true;
            _quickBar.style.display = DisplayStyle.None;
            if (_s != null) Refresh(_s);
        }

        public void SetQuickCooldown(int q, float remainFrac)
        {
            if (q < 0 || q >= _quickMasks.Count) return;
            _quickMasks[q].style.height = Length.Percent(Mathf.Clamp01(remainFrac) * 100f);
        }

        // ------------------------------------------------------------------ 입력

        void OnBagPointer(int slot, PointerDownEvent e)
        {
            var item = _s?.BagAt(slot);
            e.StopPropagation();
            if (item == null) { HideMenu(); return; }
            if (e.button == 0 && e.clickCount >= 2) { HideMenu(); Primary(item); return; }
            if (e.button == 1) ShowBagMenu(item, e.position);
        }

        void OnEquipPointer(int slot, PointerDownEvent e)
        {
            var item = _s?.Equipped(slot);
            e.StopPropagation();
            if (item == null) { HideMenu(); return; }
            if ((e.button == 0 && e.clickCount >= 2) || e.button == 1)
            {
                if (e.button == 1)
                {
                    OpenMenu(e.position);
                    MenuItem("해제", () => OnUnequip?.Invoke((byte)slot));
                }
                else OnUnequip?.Invoke((byte)slot);
            }
        }

        void Primary(ItemSlotInfo item)
        {
            if (!ClientData.Data.Items.TryGetValue(item.ItemId, out var def)) return;
            if (def.Type == ItemType.Consumable) OnUse?.Invoke(item.ItemUid);
            else if (def.IsEquipment) OnEquip?.Invoke(item.ItemUid);
            // 큐브 두 번 클릭 = 연성 창 → 없앰 (2026-11-26): 원작은 제노바 대화 [요괴병기] 로만 엶 — 15-NPC_제노바.md
        }

        void ShowBagMenu(ItemSlotInfo item, Vector2 panelPos)
        {
            if (!ClientData.Data.Items.TryGetValue(item.ItemId, out var def)) return;
            OpenMenu(panelPos);
            if (def.Type == ItemType.Consumable)
            {
                MenuItem("사용", () => OnUse?.Invoke(item.ItemUid));
                for (int q = 0; q < QuickCount; q++)
                {
                    int qq = q;
                    MenuItem($"퀵슬롯 {q + 1} 에 등록", () => OnSetQuick?.Invoke(QuickFirst + qq, item.ItemId));
                }
            }
            else if (def.IsEquipment)
            {
                MenuItem("장착", () => OnEquip?.Invoke(item.ItemUid));
                // 요괴병기면 대기 칸에도 넣을 수 있음 (데리고 다니는 3칸 = 활성 + 대기 2, Space 로 교체)
                if (GhostX.Shared.Rules.BagPlanner.EquipSlotOf(def) == GhostX.Shared.Rules.BagPlanner.EquipWeapon)
                {
                    MenuItem("대기 칸 1 에 넣기", () => OnSetWait?.Invoke(item.ItemUid, 1));
                    MenuItem("대기 칸 2 에 넣기", () => OnSetWait?.Invoke(item.ItemUid, 2));
                }
            }
            // 큐브 "연성" 메뉴 없앰 (2026-11-26): 원작은 가방에서 못 엶 — 큐브 설명 "자세한 사항은 제노바에게 문의하세요!", 제노바 [요괴병기] 로 엶 (15-NPC_제노바.md)
            else if (def.Type == ItemType.Soul && GhostX.Shared.Rules.CubeRules.LowerSoul(ClientData.Data, item.ItemId) != null)
                MenuItem("순도 낮추기", () => OnSoulConvert?.Invoke(item.ItemUid));   // 원작: 요혼 오른쪽 클릭 = 순도 조절
            else if (def.Type == ItemType.Seed)
                MenuItem("도감에 등록", () => AskConfirm("시드를 도감에 등록하시겠습니까?", () => OnSeedRegister?.Invoke(item.ItemUid)));   // 원작 오른쪽 클릭 → s_01408
            MenuItem("버리기", () => AskDiscard(item, def));
        }

        void AskConfirm(string text, Action yes)
        {
            _confirmText.text = text;
            _confirmYes = yes;
            _confirm.style.display = DisplayStyle.Flex;
        }

        void AskDiscard(ItemSlotInfo item, ItemDef def)
        {
            _confirmText.text = item.Count > 1 ? $"{def.Name} {item.Count}개를 버릴까요? 되돌릴 수 없습니다." : $"{def.Name} 을(를) 버릴까요? 되돌릴 수 없습니다.";
            _confirmYes = () => OnDiscard?.Invoke(item.ItemUid, 0);
            _confirm.style.display = DisplayStyle.Flex;
        }

        void OpenMenu(Vector2 panelPos)
        {
            HideTip();
            _menu.Clear();
            _menu.style.left = panelPos.x + 4;
            _menu.style.top = panelPos.y + 4;
            _menu.style.display = DisplayStyle.Flex;
        }

        void MenuItem(string text, Action act)
        {
            var b = new Button(() => { HideMenu(); act(); }) { text = text };
            b.style.height = 24; b.style.minWidth = 140; b.style.unityTextAlign = TextAnchor.MiddleLeft;
            _menu.Add(b);
        }

        void HideMenu() => _menu.style.display = DisplayStyle.None;

        // ------------------------------------------------------------------ 칸 그리기

        static VisualElement MakeCell(string placeholder, float size = Cell)
        {
            var c = new VisualElement();
            c.style.width = size; c.style.height = size;
            c.style.marginRight = 4; c.style.marginBottom = 4;
            c.style.backgroundColor = new Color(0.14f, 0.15f, 0.18f, 0.9f);
            var bc = new Color(0.35f, 0.37f, 0.42f);
            c.style.borderTopWidth = 1; c.style.borderBottomWidth = 1; c.style.borderLeftWidth = 1; c.style.borderRightWidth = 1;
            c.style.borderTopColor = bc; c.style.borderBottomColor = bc; c.style.borderLeftColor = bc; c.style.borderRightColor = bc;
            Round(c, 3);
            var name = new Label(placeholder) { name = "name", pickingMode = PickingMode.Ignore };
            name.style.position = Position.Absolute; name.style.left = 0; name.style.right = 0; name.style.top = 0; name.style.bottom = 0;
            name.style.unityTextAlign = TextAnchor.MiddleCenter;
            name.style.fontSize = 12;
            name.style.whiteSpace = WhiteSpace.Normal;
            name.style.color = UiKit.Dim;
            c.Add(name);
            var count = new Label { name = "count", pickingMode = PickingMode.Ignore };
            count.style.position = Position.Absolute; count.style.right = 2; count.style.bottom = 0;
            count.style.fontSize = 11; count.style.color = Color.white;
            count.style.unityTextOutlineColor = Color.black; count.style.unityTextOutlineWidth = 1f;
            c.Add(count);
            return c;
        }

        static void Paint(VisualElement cell, ItemSlotInfo item, string placeholder, bool dim = false)
        {
            var name = cell.Q<Label>("name");
            var count = cell.Q<Label>("count");
            if (item == null || item.ItemId == 0)
            {
                cell.style.backgroundColor = new Color(0.14f, 0.15f, 0.18f, 0.9f);
                cell.style.backgroundImage = new StyleBackground(StyleKeyword.None);
                name.text = placeholder; name.style.color = UiKit.Dim;
                count.text = "";
                return;
            }
            ClientData.Data.Items.TryGetValue(item.ItemId, out var def);
            var c = TypeColor(def, item.ItemId);
            if (dim) c *= 0.45f;
            c.a = 0.95f;
            cell.style.backgroundColor = c;
            // 큐브·요혼·생성 재료·GX-Seed 는 원작 아이콘 (칸은 cubes.csv·souls.csv·arm_items.csv 표 — CubeAssets). 다른 아이템은 아직 아이콘 표 없음
            var icon = def != null && (def.Type == ItemType.Cube || def.Type == ItemType.Soul || ClientData.Data.ItemIcons.ContainsKey(item.ItemId)) ? GhostX.Client.View.CubeAssets.Icon(item.ItemId) : null;
            cell.style.backgroundImage = icon != null ? new StyleBackground(icon) : new StyleBackground(StyleKeyword.None);
            cell.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
            name.text = icon != null ? "" : ShortName(def, item.ItemId);
            name.style.color = Color.white;
            count.text = item.Count > 1 || dim ? item.Count.ToString() : "";
        }

        /// <summary>종류별 칸 색 (아이콘 대신)</summary>
        public static Color TypeColor(ItemDef def, int itemId)
        {
            if (def == null) return new Color(0.3f, 0.3f, 0.3f);
            switch (def.Type)
            {
                case ItemType.Consumable: return def.Mp > 0 && def.Hp <= 0 ? new Color(0.2f, 0.32f, 0.7f) : new Color(0.65f, 0.18f, 0.2f);
                case ItemType.Weapon: return new Color(0.42f, 0.44f, 0.5f);
                case ItemType.Armor: return new Color(0.48f, 0.34f, 0.2f);
                case ItemType.Accessory: return new Color(0.45f, 0.25f, 0.55f);
                case ItemType.Material: return new Color(0.22f, 0.45f, 0.28f);
                case ItemType.Cube: return new Color(0.12f, 0.3f, 0.42f);
                case ItemType.Soul: return new Color(0.16f, 0.2f, 0.32f);
                case ItemType.Seed: return new Color(0.4f, 0.36f, 0.12f);
                default: return new Color(0.3f, 0.3f, 0.3f);
            }
        }

        /// <summary>칸에 쓸 짧은 이름 ("체력 물약(소)" → "체력\n물약")</summary>
        static string ShortName(ItemDef def, int itemId)
        {
            if (def == null) return itemId.ToString();
            var n = def.Name;
            var paren = n.IndexOf('(');
            if (paren > 0) n = n.Substring(0, paren);
            return n.Trim().Replace(' ', '\n');
        }

        // ------------------------------------------------------------------ 설명

        void ShowTip(ItemSlotInfo item, VisualElement anchor, string extra = null)
        {
            if (item == null || item.ItemId == 0) { HideTip(); return; }
            _tipText.text = Describe(item) + (extra != null ? "\n" + extra : "");
            var b = anchor.worldBound;
            _tooltip.style.left = Mathf.Max(4f, b.xMin - 270f);
            _tooltip.style.top = Mathf.Max(4f, b.yMin - 10f);
            _tooltip.style.display = DisplayStyle.Flex;
        }

        void HideTip() => _tooltip.style.display = DisplayStyle.None;

        /// <summary>items.csv 효과 그대로 (무기는 요괴병기 계열)</summary>
        public static string Describe(ItemSlotInfo item)
        {
            if (!ClientData.Data.Items.TryGetValue(item.ItemId, out var d)) return $"아이템 {item.ItemId}";
            var lines = new List<string> { item.Count > 1 ? $"{d.Name}  ×{item.Count}" : d.Name };
            switch (d.Type)
            {
                case ItemType.Consumable: lines.Add("소비"); break;
                case ItemType.Weapon: lines.Add($"요괴병기 · {ClientData.FamilyName(d.Family)}"); break;
                case ItemType.Armor: lines.Add("방어구"); break;
                case ItemType.Accessory: lines.Add("장신구"); break;
                case ItemType.Material: lines.Add("재료"); break;
                case ItemType.Revive: lines.Add("부활 (쓰러졌을 때 사용 여부를 묻습니다)"); break;
                case ItemType.Cube:
                    // 원작 큐브 설명창 (exe 0x71efa6·0x723faf): 설명 l_06693 + "연성가능 요괴병기" 목록 + "충전: %d/%d"
                    lines.Add("요괴병기 연성용 봉인구, 자세한 사항은 제노바에게 문의하세요!");
                    if (ClientData.Data.Cubes.TryGetValue(item.ItemId, out var cube))
                    {
                        lines.Add("연성가능 요괴병기");
                        foreach (var a in cube.Arms) if (a != 0) lines.Add("  " + ClientData.WeaponName(a));
                        lines.Add($"충전: {item.Soul}/{cube.SoulMax}");
                    }
                    break;
                case ItemType.Soul: lines.Add("요괴병기 생성, 연성의 필수원료 - 순도 조절은 마우스 오른쪽 키를 누르십시오"); break;   // 원작 l_01600
                case ItemType.Seed:
                    // 원작 시드 설명창: "생성 가능한 요괴병기" (s_00668, exe 0x71e789) + "마우스 오른쪽 버튼을 눌러 도감에 등록할 수 있습니다." (s_00783)
                    lines.Add("요괴병기 시드");   // s_00283
                    if (ClientData.Data.SeedWeapons.TryGetValue(item.ItemId, out var sw))
                    {
                        lines.Add("생성 가능한 요괴병기");
                        lines.Add("  " + ClientData.WeaponName(sw));
                    }
                    lines.Add("마우스 오른쪽 버튼을 눌러 도감에 등록할 수 있습니다.");
                    break;
            }
            if (d.Atk != 0) lines.Add($"공격력 +{d.Atk}");
            if (d.Def != 0) lines.Add($"방어력 +{d.Def}");
            if (d.Type == ItemType.Consumable)
            {
                if (d.Hp > 0) lines.Add($"HP {d.Hp} 회복");
                if (d.Mp > 0) lines.Add($"GP {d.Mp} 회복");   // 원작 기력 이름 GP (내부 Mp)
                if (d.Cooldown > 0) lines.Add($"재사용 {d.Cooldown:0.#}초");
            }
            else
            {
                if (d.Hp > 0) lines.Add($"최대 HP +{d.Hp}");
                if (d.Mp > 0) lines.Add($"최대 GP +{d.Mp}");
            }
            if (d.Crit > 0) lines.Add($"치명타 +{d.Crit * 100f:0.#}%");
            if (d.Stack > 1) lines.Add($"최대 {d.Stack}개까지 겹침");
            return string.Join("\n", lines);
        }

        // ------------------------------------------------------------------ 작은 도우미

        static Label Caption(string text)
        {
            var l = new Label(text);
            l.style.fontSize = 12; l.style.color = UiKit.Dim; l.style.marginTop = 6; l.style.marginBottom = 2;
            return l;
        }

        static void Pad(VisualElement e, float p)
        {
            e.style.paddingLeft = p; e.style.paddingRight = p; e.style.paddingTop = p; e.style.paddingBottom = p;
        }

        static void Round(VisualElement e, float r)
        {
            e.style.borderTopLeftRadius = r; e.style.borderTopRightRadius = r; e.style.borderBottomLeftRadius = r; e.style.borderBottomRightRadius = r;
        }
    }
}
