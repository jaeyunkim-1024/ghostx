using System;
using System.Collections.Generic;
using GhostX.Client.Audio;
using GhostX.Client.Net;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// 캐릭터 정보 창 (원작 Y · 오른쪽 아래 메뉴 INFO 8103 → 휴대폰 슬롯 0) = phone_info.xml(8150) 틀 + phone_infoequip.xml(9180) 장비 10칸.
    /// 근거 01.Rebuild/03.원작_동작_분석/31-가방_창.md §6 · 23-원작_UI_창.md §5 · 28-장비_능력치_평판_도감.md §1.
    /// - 장비 칸 = 원작 10칸 그대로 그림 (모자·상의·하의·장갑·신발 / 악세서리·율패·반지A·반지B·목걸이). 원작 칸 0 요괴병기는 이 창에 그림이 없음
    ///   (중국판 exe 0x6ebd11 아이콘 배열 칸 0 = null) → 활성 요괴병기는 userbar 초상(PETSELECT) 그대로.
    /// - 서버 장비 칸 = 원작 칸 + 10 (EquipRules 11 모자 ~ 20 반지B — 2026-11-28 EQUIP). 리메이크 방어구는 상의(12), 장신구는 악세서리(16).
    /// - 칸: 마우스 올림 = 원작 덮개(*OVER, 첫 줄) + 설명창, 두 번 클릭·오른쪽 클릭 = 벗기(C2S_Unequip), 가방에서 끌어 놓기 = 그 칸에 장착(C2S_EquipTo).
    /// - 정보 줄(이름·칭호·레벨·HP·GP·NEXT) + 스탯 5줄(숫자 · 막대 2겹) · 능력치 6칸 · 스탯 포인트 · + 단추(남은 포인트가 있을 때만) · [능력치초기화](남은 횟수 0 이면 숨김)
    ///   = 서버 S2C_CharSheet 값 그대로 (원작 창 숫자 = 서버 값, 중국판 exe 0x6ee731). 패시브 트리 단추는 I(PTREE) 몫, PvP 탭은 PvP 없음이라 숨김.
    /// </summary>
    public sealed class CharInfoPanel
    {
        const string InfoXml = "phone_info.xml", EquipXml = "phone_infoequip.xml";
        const float IconSize = 46f;

        /// <summary>원작 장비 칸 (컨트롤 이름 · 원작 칸 번호 · 지금 서버 장비 칸 — −1 = 아직 없음)</summary>
        static readonly (string Ctl, string Over, int OrigSlot, int ServerSlot, string Label)[] Slots =
        {
            ("CAP", "CAPOVER", 1, EquipRules.SlotCap, "모자"), ("JACKET", "JACKETOVER", 2, EquipRules.SlotJacket, "상의"), ("PANTS", "PANTSOVER", 3, EquipRules.SlotPants, "하의"),
            ("GLOVE", "GLOVEOVER", 4, EquipRules.SlotGlove, "장갑"), ("SHOE", "SHOEOVER", 5, EquipRules.SlotShoe, "신발"),
            ("ACCESSORY1", null, 6, EquipRules.SlotAccessory, "악세서리"), ("ACCESSORY2", null, 7, EquipRules.SlotYulpae, "율패"), ("RING1", null, 9, EquipRules.SlotRingA, "반지A"),
            ("RING2", null, 10, EquipRules.SlotRingB, "반지B"), ("NECKLACE", null, 8, EquipRules.SlotNecklace, "목걸이"),
        };
        /// <summary>원작 칸 이름 글자 (phone_infoequip TXT_EQUIP6~10 — 둘째 줄만 있음)</summary>
        static readonly Dictionary<string, string> SlotText = new Dictionary<string, string>
        {
            { "ACCESSORY1", "ID_PHONEINFOEQUIP_TXT_EQUIP6" }, { "ACCESSORY2", "ID_PHONEINFOEQUIP_TXT_EQUIP7" },
            { "NECKLACE", "ID_PHONEINFOEQUIP_TXT_EQUIP8" }, { "RING1", "ID_PHONEINFOEQUIP_TXT_EQUIP9" }, { "RING2", "ID_PHONEINFOEQUIP_TXT_EQUIP10" },
        };

        static readonly string[] InfoHidden =
        {
            "ID_PHONEINFO_BTN_TAB1", "ID_PHONEINFO_BTN_TAB2",   // 스텟정보 · PvP전적 탭 (PvP 없음, 탭 하나뿐이라 숨김)
            // [스킬트리] 단추 · 남은 패시브 포인트 = PTREE 가 연결 (OnSkillTree · SkillPoints — TownController.PassiveTree.cs)
        };
        /// <summary>처음부터 숨김 (그림도 안 읽음): 소마 결합 표시 · 빈 바탕. 칸 덮개(*OVER)는 마우스 올릴 때 보이므로 그림은 읽고 숨김</summary>
        static readonly string[] EquipHidden = { "ID_PHONEINFOEQUIP_SPR_SOMAOVER", "ID_PHONEINFOEQUIP_SPR_BACK" };

        readonly VisualElement _root, _layer;
        readonly OriginalPanel _info, _equip;
        readonly GhostX.Client.Town.ItemTip _tip;
        readonly List<VisualElement> _cells = new List<VisualElement>();
        ConfirmBox _confirm;
        SessionState _s;

        /// <summary>원작 스탯 줄 컨트롤 접미사 — 힘 · 기 · 체 · 속 · 인 (23 문서 §5-1)</summary>
        static readonly string[] StatCtl = { "STR", "SPR", "VIT", "DEX", "PAT" };

        /// <summary>가방 아이템을 그 장비 칸에 (C2S_EquipTo — 칸 = EquipRules 11~20)</summary>
        public Action<long, byte> OnEquip;
        /// <summary>스탯 + 단추 (0 힘 ~ 4 인)</summary>
        public Action<byte> OnStatUp;
        /// <summary>[능력치초기화] 확인 뒤</summary>
        public Action OnStatReset;
        /// <summary>서버 장비 칸 벗기</summary>
        public Action<byte> OnUnequip;
        public Action<string> OnNotice;
        /// <summary>[스킬트리] 단추 = 캐릭터 패시브 트리 창 (원작 170087, 레벨 검사 없음 — 29-캐릭터_패시브_트리.md §1)</summary>
        public Action OnSkillTree;
        /// <summary>TXT_SKILLPOINT 에 쓸 남은 패시브 포인트 (null = 아직 모름)</summary>
        public Func<int?> SkillPoints;
        /// <summary>PTREE [스킬트리초기화] 남은 횟수 (null = 아직 모름, 0 이면 단추 숨김) · 배운 패시브가 있는지 · 확인 뒤 요청 (사용자 요청 2026-11-29)</summary>
        public Func<int?> PassiveResetsLeft;
        public Func<bool> PassiveAnyLearned;
        public Action OnPassiveReset;
        PassiveResetButton _passiveReset;

        public bool Visible => _layer.style.display == DisplayStyle.Flex;

        public CharInfoPanel(VisualElement root)
        {
            _root = root;
            _layer = MapUiKit.Layer(root, "charinfo");
            _layer.style.display = DisplayStyle.None;
            _tip = new GhostX.Client.Town.ItemTip(root);
            _info = new OriginalPanel(_layer, InfoXml, InfoHidden);
            _equip = new OriginalPanel(_layer, EquipXml, EquipHidden);
            if (!_info.Loaded || !_equip.Loaded) { Debug.LogError("[GhostX] 원작 캐릭터 정보 창(phone_info.xml · phone_infoequip.xml) 을 만들지 못함 → python -I tools/ui/import_hud_assets.py"); return; }

            // 창 안 클릭이 월드로 새지 않게 (원작 틀 WINB 조각 -1,30 ~ 319,594)
            var hit = new VisualElement { pickingMode = PickingMode.Position };
            hit.style.position = Position.Absolute;
            hit.style.left = -1; hit.style.top = 30; hit.style.width = 320; hit.style.height = 564;
            hit.RegisterCallback<PointerDownEvent>(e => e.StopPropagation());
            _info.Root.Insert(0, hit);
            _info.OnClick("ID_PHONEINFO_BTN_CLOSE", () => { GxAudio.Play("ui_btn_01"); SetVisible(false); });
            _confirm = new ConfirmBox(root);
            // 스탯 + 단추 (원작: 남은 포인트가 있을 때만 보임, 1포인트씩) · [능력치초기화] (원작 s_00799 / s_00800 확인 → 요청)
            for (int i = 0; i < StatCtl.Length; i++)
            {
                byte stat = (byte)i;
                _info.OnClick($"ID_PHONEINFO_BTN_{StatCtl[i]}PLUS", () => { GxAudio.Play("ui_btn_01"); OnStatUp?.Invoke(stat); });
                _info.Show($"ID_PHONEINFO_BTN_{StatCtl[i]}PLUS", false);
            }
            _info.OnClick("ID_PHONEINFO_BTN_RESET_STAT", AskReset);
            _info.Show("ID_PHONEINFO_BTN_RESET_STAT", false);
            _info.Show("ID_PHONEINFO_TXT_RESET_STAT", false);
            _info.OnClick("ID_PHONEINFO_BTN_SKILLTREE", () =>   // PTREE: 캐릭터 패시브 트리
            {
                if (OnSkillTree != null) OnSkillTree();
                else Debug.LogError("[GhostX] 정보 창 [스킬트리]: 캐릭터 패시브 트리 창 연결 없음 (TownController.PassiveTree)");
            });
            _passiveReset = new PassiveResetButton(_info) { OnClick = AskPassiveReset };   // PTREE [스킬트리초기화] (PassiveTreePanel.cs)

            // 원작 xml 의 아이콘 자리 그림은 아이콘 시트 전체(icon_item_01 0 0 512 512) — 실행 중 바꿔 끼우는 자리표시라 비움
            foreach (var sl in Slots)
            {
                var id = $"ID_PHONEINFOEQUIP_SPR_{sl.Ctl}";
                var frame = _equip.Get(id);
                if (frame == null) { Debug.LogError($"[GhostX] 원작 장비 칸 없음: {id}"); _cells.Add(null); continue; }
                _equip.SetSprite(id, null);
                var cell = new VisualElement { pickingMode = PickingMode.Position };
                cell.style.position = Position.Absolute;
                cell.style.left = frame.style.left; cell.style.top = frame.style.top;
                cell.style.width = frame.style.width; cell.style.height = frame.style.height;
                var icon = new VisualElement { name = "icon", pickingMode = PickingMode.Ignore };
                icon.style.position = Position.Absolute;
                icon.style.left = (frame.style.width.value.value - IconSize) * 0.5f; icon.style.top = (frame.style.height.value.value - IconSize) * 0.5f;
                icon.style.width = IconSize; icon.style.height = IconSize;
                icon.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
                cell.Add(icon);
                var name = new Label { name = "name", pickingMode = PickingMode.Ignore };
                name.style.position = Position.Absolute; name.style.left = 0; name.style.right = 0; name.style.top = 0; name.style.bottom = 0;
                name.style.unityTextAlign = TextAnchor.MiddleCenter; name.style.fontSize = 11; name.style.color = Color.white; name.style.whiteSpace = WhiteSpace.Normal;
                cell.Add(name);
                var s = sl;
                if (s.Over != null) _equip.Show($"ID_PHONEINFOEQUIP_SPR_{s.Over}", false);
                cell.RegisterCallback<PointerEnterEvent>(_ =>
                {
                    if (s.Over != null) _equip.Show($"ID_PHONEINFOEQUIP_SPR_{s.Over}", true);
                    var it = ItemOf(s.ServerSlot);
                    if (it != null) ShowTip(it, cell);
                    else _tip.ShowText(s.Label, null, cell.worldBound);
                });
                cell.RegisterCallback<PointerLeaveEvent>(_ => { if (s.Over != null) _equip.Show($"ID_PHONEINFOEQUIP_SPR_{s.Over}", false); _tip.Hide(); });
                cell.RegisterCallback<PointerDownEvent>(e =>
                {
                    e.StopPropagation();
                    var it = ItemOf(s.ServerSlot);
                    if (it == null) return;
                    if (e.button == 1 || (e.button == 0 && e.clickCount >= 2)) { GxAudio.Play("ui_btn_01"); _tip.Hide(); OnUnequip?.Invoke((byte)s.ServerSlot); }
                });
                _equip.Root.Add(cell);
                _cells.Add(cell);
            }
            BuildWeaponCell();   // 리메이크 요괴병기 칸 (사용자 결정 B5)

            root.RegisterCallback<GeometryChangedEvent>(_ => Relayout());
            Relayout();
        }

        // ------------------------------------------------------------------ 요괴병기 칸 (리메이크 — 사용자 결정 2026-11-28 B5)
        // 원작 장비 창엔 요괴병기 칸이 없음(exe 0x6ebd11 칸 0 = null). 활성 요괴병기(container 1 · 칸 0)를 보여 주고 끌어 놓기 장착 · 두 번 클릭/오른쪽 클릭 벗기
        // (예전 가방 "무기" 칸으로 하던 활성 요괴병기 벗기 복구). 자리 = 원작 xml 이 신발 칸 오른쪽에 둔 SOMAOVER 칸 자리(312,470 · 58×53 — 같은 칸 격자)를
        // 창 오른쪽 탭으로 씀, 칸 그림은 원작 장비 칸 바탕(BGCAP · BGEQ1) · 덮개(CAPOVER) 그대로. 아이콘 = InventoryPanel.ItemIcon(요괴병기 초상)
        // 칸 3개 = 데리고 다니는 요괴병기 (원작 userbar PETSELECT 활성 + PETWAIT1 · 2 대기 — 11 문서): 위 활성(서버 칸 0) · 가운데 대기1(칸 3) · 아래 대기2(칸 4).
        // 가방에서 끌어 놓기 = 그 칸에 넣기(활성 C2S_EquipTo · 대기 C2S_SetWaitWeapon), 대기 칸을 활성 칸에 끌기(또는 활성을 대기 칸에) = 교체
        // (Space 와 같은 C2S_SwapWeapon — 합체 중엔 안 됨, 원작 exe 0x431360), 두 번 클릭 · 오른쪽 클릭 = 벗기
        const float WeaponCellX = 312f, WeaponCellW = 58f, WeaponCellH = 53f;
        static readonly (int Slot, float Y, string Label)[] WeaponCells =
        {
            (BagPlanner.EquipWeapon, 415f, "요괴병기"), (BagPlanner.WeaponWait1, 470f, "대기 1"), (BagPlanner.WeaponWait2, 525f, "대기 2"),
        };
        readonly VisualElement[] _weaponCells = new VisualElement[3];
        int _weaponDragFrom = -1;

        /// <summary>대기 칸에 넣기 (가방 uid, 대기 1·2) · 교체 (대기 1·2) — TownController 가 원작 규칙(합체 중 막힘)으로 보냄</summary>
        public Action<long, byte> OnSetWait;
        public Action<byte> OnSwapWeapon;

        void BuildWeaponCell()
        {
            for (int i = 0; i < WeaponCells.Length; i++) BuildWeaponCell(i);
        }

        void BuildWeaponCell(int index)
        {
            var (wslot, wy, wlabel) = WeaponCells[index];
            var cell = new VisualElement { pickingMode = PickingMode.Position };
            cell.style.position = Position.Absolute;
            cell.style.left = WeaponCellX; cell.style.top = wy; cell.style.width = WeaponCellW; cell.style.height = WeaponCellH;
            VisualElement Layer(string fromId, string name = null)
            {
                var e = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
                e.style.position = Position.Absolute; e.style.left = 0; e.style.top = 0; e.style.width = WeaponCellW; e.style.height = WeaponCellH;
                var src = _equip.Get(fromId);
                if (src == null) Debug.LogError($"[GhostX] 요괴병기 칸 그림 원본 없음: {fromId}");
                else { e.style.backgroundImage = src.style.backgroundImage; e.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100)); }
                cell.Add(e);
                return e;
            }
            Layer("ID_PHONEINFOEQUIP_SPR_BGCAP");
            Layer("ID_PHONEINFOEQUIP_SPR_BGEQ1");
            var icon = new VisualElement { name = "icon", pickingMode = PickingMode.Ignore };
            icon.style.position = Position.Absolute;
            icon.style.left = (WeaponCellW - IconSize) * 0.5f; icon.style.top = (WeaponCellH - IconSize) * 0.5f;
            icon.style.width = IconSize; icon.style.height = IconSize;
            icon.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
            cell.Add(icon);
            var name = new Label { name = "name", pickingMode = PickingMode.Ignore };
            name.style.position = Position.Absolute; name.style.left = 0; name.style.right = 0; name.style.top = 0; name.style.bottom = 0;
            name.style.unityTextAlign = TextAnchor.MiddleCenter; name.style.fontSize = 11; name.style.color = Color.white; name.style.whiteSpace = WhiteSpace.Normal;
            cell.Add(name);
            var over = Layer("ID_PHONEINFOEQUIP_SPR_CAPOVER");
            over.style.display = DisplayStyle.None;
            cell.RegisterCallback<PointerEnterEvent>(_ =>
            {
                over.style.display = DisplayStyle.Flex;
                var it = ItemOf(wslot);
                if (it != null) ShowTip(it, cell);
                else _tip.ShowText(wlabel, wslot == BagPlanner.EquipWeapon ? "가방의 요괴병기를 끌어 놓으면 데리고 다닙니다." : "대기 요괴병기 — Space 로 활성 요괴병기와 바꿉니다.", cell.worldBound);
            });
            cell.RegisterCallback<PointerLeaveEvent>(_ => { over.style.display = DisplayStyle.None; _tip.Hide(); });
            cell.RegisterCallback<PointerDownEvent>(e =>
            {
                e.StopPropagation();
                var it = ItemOf(wslot);
                if (it == null) return;
                if (e.button == 1 || (e.button == 0 && e.clickCount >= 2)) { _weaponDragFrom = -1; GxAudio.Play("ui_btn_01"); _tip.Hide(); OnUnequip?.Invoke((byte)wslot); return; }
                if (e.button == 0) _weaponDragFrom = index;   // 다른 요괴병기 칸에서 떼면 교체
            });
            cell.RegisterCallback<PointerUpEvent>(e =>
            {
                int from = _weaponDragFrom;
                _weaponDragFrom = -1;
                if (e.button != 0 || from < 0 || from == index) return;
                e.StopPropagation();
                int a = WeaponCells[from].Slot, b = wslot;
                // 교체 = 활성 ↔ 대기 하나 (원작 Space 교체와 같은 C2S_SwapWeapon, 대기끼리는 원작에 없음)
                int wait = a == BagPlanner.EquipWeapon ? b : b == BagPlanner.EquipWeapon ? a : -1;
                if (wait < 0) { OnNotice?.Invoke("대기 요괴병기끼리는 바꿀 수 없습니다. 활성 칸과 바꾸세요."); return; }
                OnSwapWeapon?.Invoke((byte)(wait == BagPlanner.WeaponWait1 ? 1 : 2));
            });
            _equip.Root.Add(cell);
            _weaponCells[index] = cell;
        }

        void RefreshWeaponCell()
        {
            for (int i = 0; i < WeaponCells.Length; i++)
            {
                var cell = _weaponCells[i];
                if (cell == null) continue;
                var it = ItemOf(WeaponCells[i].Slot);
                var sp = it != null ? GhostX.Client.Town.InventoryPanel.ItemIcon(it.ItemId) : null;
                cell.Q("icon").style.backgroundImage = sp != null ? new StyleBackground(sp) : new StyleBackground(StyleKeyword.None);
                cell.Q<Label>("name").text = it == null ? WeaponCells[i].Label : sp == null && ClientData.Data.Items.TryGetValue(it.ItemId, out var d) ? d.Name : "";
            }
        }

        /// <summary>요괴병기 칸에 놓기: 활성 칸 = C2S_EquipTo(칸 0 = 종류로 → 요괴병기 칸 0), 대기 칸 = C2S_SetWaitWeapon</summary>
        bool TryDropWeapon(ItemSlotInfo item, Vector2 pos)
        {
            int index = Array.FindIndex(_weaponCells, c => c != null && c.worldBound.Contains(pos));
            if (index < 0) return false;
            if (!ClientData.Data.Items.TryGetValue(item.ItemId, out var def) || def.Type != ItemType.Weapon)
            {
                OnNotice?.Invoke(EquipRules.Text(EquipCode.BadSlot));
                return true;
            }
            GxAudio.Play("ui_btn_01");
            int slot = WeaponCells[index].Slot;
            if (slot == BagPlanner.EquipWeapon) OnEquip?.Invoke(item.ItemUid, 0);
            else OnSetWait?.Invoke(item.ItemUid, (byte)(slot == BagPlanner.WeaponWait1 ? 1 : 2));
            return true;
        }

        ItemSlotInfo ItemOf(int serverSlot) => serverSlot >= 0 ? _s?.Equipped(serverSlot) : null;

        void ShowTip(ItemSlotInfo item, VisualElement anchor)
        {
            _tip.ShowItem(item, _s, anchor.worldBound, "두 번 클릭·오른쪽 클릭 = 벗기");   // 가방과 같은 설명 (박힌 소마 · 노란 옵션 — 피드백 16)
        }

        void Relayout()
        {
            float w = _root.layout.width, h = _root.layout.height;
            if (float.IsNaN(w) || w <= 0 || h <= 0 || !_info.Loaded) return;
            float s = MapUiKit.HudScale(h);
            // 원작 자리 = 휴대폰 슬롯 0 (오른쪽 아래 기준 −1020,−764 → 1024×768 에선 왼쪽 위 (4,4), 가방(586,232)과 안 겹침).
            // 넓은 화면에서 기준점만 따르면 가방 창과 겹쳐 → 가로는 가방 창 왼쪽에 붙임 (가방 = 가운데 +74, 이 창 폭 약 320). 세로는 원작 그대로
            // (2026-11-28 B5: 오른쪽 요괴병기 칸 탭 312~370 이 가방 창에 안 닿게 330 → 382)
            float sk = _info.EffectiveScale(s, h);   // UIBIG: 팝업 창 배율(가방과 같은 값) — 가방 왼쪽에 붙는 계산도 그 배율로
            float x = (w * 0.5f + (74f - 382f) * sk - w) / sk;
            _info.OverridePt(new Vector2(x, -764f));
            _equip.OverridePt(new Vector2(x + 2f, -762f));   // 두 xml 의 원점 차이 (원작 −1020,−764 / −1018,−762)
            _info.Layout(w, h, s);
            _equip.Layout(w, h, s);
        }

        public void Toggle() => SetVisible(!Visible);

        public void SetVisible(bool v)
        {
            if (v && !_info.Loaded) { Debug.LogError("[GhostX] 캐릭터 정보 창을 열 수 없음 (phone_info.xml 반입 안 됨)"); return; }
            _layer.style.display = v ? DisplayStyle.Flex : DisplayStyle.None;
            if (v) { _layer.BringToFront(); Relayout(); if (_s != null) Refresh(_s); }
            else _tip.Hide();
        }

        /// <summary>가방에서 끌어 이 창 장비 칸에 놓음 → true = 받음 (가방이 버리기 확인을 띄우지 않음)</summary>
        public bool TryDrop(ItemSlotInfo item, Vector2 pos)
        {
            if (!Visible || item == null) return false;
            if (TryDropWeapon(item, pos)) return true;   // 리메이크 요괴병기 칸 (B5)
            int slot = -1;
            for (int i = 0; i < _cells.Count; i++) if (_cells[i] != null && _cells[i].worldBound.Contains(pos)) { slot = Slots[i].ServerSlot; break; }
            if (slot < 0)
            {
                // 창 안(칸 밖)에 놓으면 아무 일 없음
                return _info.Root.worldBound.Contains(pos) || InsideFrame(pos);
            }
            if (!ClientData.Data.Items.TryGetValue(item.ItemId, out var def) || EquipRules.SlotsFor(def).Length == 0)
            {
                OnNotice?.Invoke(EquipRules.Text(EquipCode.NotEquipment));   // 원작 s_00175 "착용아이템 오류" 를 풀어 씀
                return true;
            }
            if (!EquipRules.CanGoTo(def, slot))
            {
                OnNotice?.Invoke(EquipRules.Text(EquipCode.BadSlot));   // 원작 s_00176 "착용슬롯 오류"
                return true;
            }
            GxAudio.Play("ui_btn_01");
            OnEquip?.Invoke(item.ItemUid, (byte)slot);
            return true;
        }

        bool InsideFrame(Vector2 pos)
        {
            var b = _info.Root.worldBound;   // Root 는 크기가 0 → 틀 범위를 배율로 계산
            float s = _info.EffectiveScale(MapUiKit.HudScale(_root.layout.height), _root.layout.height);   // UIBIG 창 배율 포함
            return new Rect(b.x - 1f * s, b.y + 30f * s, 320f * s, 564f * s).Contains(pos);
        }

        /// <summary>
        /// 스탯 5줄 · 능력치 6칸 · 포인트 · 단추 (원작 23 문서 §5-1 표: NUM5~9 스탯 · NUM10~15 물공 · 물방 · 요공 · 요방 · 크리 "%d%%" · 방어율 "%d%%",
        /// TXT_SPOINT "%d stat point", 초기화 "남은 횟수 %d회" s_00798). 막대 2겹 = 분배 / 최종 (추정 — 가장 큰 최종 스탯을 가득으로)
        /// </summary>
        void RefreshStats(S2C_CharSheet sh)
        {
            bool have = sh != null && sh.Base != null && sh.Total != null && sh.Base.Length == 5 && sh.Total.Length == 5;
            int max = 1;
            if (have) foreach (var t in sh.Total) max = Math.Max(max, (int)t);
            for (int i = 0; i < StatCtl.Length; i++)
            {
                int b = have ? sh.Base[i] : 0, t = have ? sh.Total[i] : 0;
                _info.SetText($"ID_PHONEINFO_TXT_NUM{5 + i}", !have ? "" : t != b ? $"{t} (+{t - b})" : t.ToString());
                _info.SetBar($"ID_PHONEINFO_PRO_{StatCtl[i]}", have ? (float)b / max : 0f);
                _info.SetBar($"ID_PHONEINFO_PRO_{StatCtl[i]}2", have ? (float)t / max : 0f);
                _info.Show($"ID_PHONEINFO_BTN_{StatCtl[i]}PLUS", have && sh.Points > 0);
            }
            // #25 (2026-12-02 사용자 확정): 물리공격 · 요력공격 = 「최소~최대」 = 서버 값 × 플레이어 데미지 랜덤 범위 (Shared DamageVarianceRules).
            // 범위는 클라 StreamingAssets tuning.csv(combat.player_var_*) — 서버 운영값(live_override)을 받는 메시지가 없어 운영값으로 바꾸면 화면은 tuning.csv 기본 범위 그대로
            _info.SetText("ID_PHONEINFO_TXT_NUM10", have ? DamageVarianceRules.DisplayText(sh.PhysAtk, ClientData.Data.Tuning) : "");
            _info.SetText("ID_PHONEINFO_TXT_NUM11", have ? sh.PhysDef.ToString() : "");
            _info.SetText("ID_PHONEINFO_TXT_NUM12", have ? DamageVarianceRules.DisplayText(sh.MagAtk, ClientData.Data.Tuning) : "");
            _info.SetText("ID_PHONEINFO_TXT_NUM13", have ? sh.MagDef.ToString() : "");
            _info.SetText("ID_PHONEINFO_TXT_NUM14", have ? $"{sh.CritPermille / 10}%" : "");
            _info.SetText("ID_PHONEINFO_TXT_NUM15", have ? $"{sh.DefRatePermille / 10}%" : "");
            _info.SetText("ID_PHONEINFO_TXT_SPOINT", have ? $"스탯 포인트 {sh.Points}" : "");   // 원작 "%d stat point" → 한국어 (사용자 결정 P5 취지)
            bool reset = have && sh.ResetCount > 0;   // 원작: 0회면 단추 숨김
            _info.Show("ID_PHONEINFO_BTN_RESET_STAT", reset);
            _info.Show("ID_PHONEINFO_TXT_RESET_STAT", reset);
            if (reset) _info.SetText("ID_PHONEINFO_TXT_RESET_STAT", $"남은 횟수{sh.ResetCount}회");
        }

        void AskReset()
        {
            GxAudio.Play("ui_btn_01");
            var sh = _s?.Sheet;
            if (sh == null || sh.Base == null || _confirm == null) return;
            bool all10 = true;
            foreach (var b in sh.Base) if (b != sh.StartStat) { all10 = false; break; }   // 시작값 = 서버 운영값 (stat.start_stat)
            if (all10) { _confirm.Ask("현재 능력치 초기화 상태입니다.\n능력치 초기화를 할 수 없습니다.", null, okOnly: true); return; }   // 원작 s_00799
            _confirm.Ask("능력치 초기화를 하면,\n모든 능력치가 10으로 초기화됩니다.\n정말로 하시겠습니까?", () => OnStatReset?.Invoke());   // 원작 s_00800
        }

        /// <summary>PTREE [스킬트리초기화]: 배운 패시브가 없으면 원작 s_01872, 있으면 재계약 아이템과 같은 확인 s_01410 → 서버 (횟수 −1)</summary>
        void AskPassiveReset()
        {
            if (_confirm == null) return;
            if (PassiveAnyLearned != null && !PassiveAnyLearned()) { _confirm.Ask("이미 초기화 상태입니다.", null, okOnly: true); return; }
            _confirm.Ask("캐릭터 스킬트리를 초기화하시겠습니까?\n\n보유 요괴병기의 현재 스킬 중 캐릭터\n 선행스킬이 필요한 경우 이전 단계의\n스킬로 초기화됩니다.", () => OnPassiveReset?.Invoke());
        }

        /// <summary>정보 줄·장비 칸 다시 그림 (가방이 바뀌거나 HP·레벨이 바뀌면)</summary>
        public void Refresh(SessionState s)
        {
            _s = s;
            if (s == null || !_info.Loaded || !Visible) return;
            // 원작 값 형식 (23 문서 §5-1): 이름 · 크루 "없음" · 칭호 "없음" · "LV %d" · HP "%d / %d" · NEXT 경험치 · GP "%d / %d"
            _info.SetText("ID_PHONEINFO_TXT_NAME", s.Name);
            _info.SetText("ID_PHONEINFO_TXT_CLUB", "없음");
            var sh = s.Sheet;
            _info.SetText("ID_PHONEINFO_TXT_NICK", sh != null && sh.TitleId != 0 && ClientData.Data.Titles.TryGetValue(sh.TitleId, out var title) ? title.Name : "없음");
            _info.SetText("ID_PHONEINFO_TXT_NUM1", $"LV {s.Level}");
            _info.SetText("ID_PHONEINFO_TXT_NUM2", $"{s.Hp} / {s.MaxHp}");
            _info.SetText("ID_PHONEINFO_TXT_NUM3", Math.Max(0, s.Need - s.Exp).ToString());
            _info.SetText("ID_PHONEINFO_TXT_NUM4", $"{s.Mp} / {s.MaxMp}");
            // PTREE: 남은 캐릭터 패시브 포인트 — 원작 xml 견본은 "100 skill point"(한국어 문자열 없음), 사용자 결정 P5(2026-11-28) = 한국어 "스킬 포인트 N"
            var passivePoints = SkillPoints?.Invoke();
            _info.SetText("ID_PHONEINFO_TXT_SKILLPOINT", passivePoints.HasValue ? $"스킬 포인트 {passivePoints.Value}" : "");
            _passiveReset?.Set(PassiveResetsLeft?.Invoke());   // PTREE [스킬트리초기화] 남은 횟수
            RefreshStats(sh);
            RefreshWeaponCell();   // 요괴병기 칸 (B5)

            for (int i = 0; i < Slots.Length; i++)
            {
                var cell = _cells[i];
                if (cell == null) continue;
                var it = ItemOf(Slots[i].ServerSlot);
                var icon = cell.Q("icon"); var name = cell.Q<Label>("name");
                UnityEngine.Sprite sp = it != null ? GhostX.Client.Town.InventoryPanel.ItemIcon(it.ItemId) : null;
                icon.style.backgroundImage = sp != null ? new StyleBackground(sp) : new StyleBackground(StyleKeyword.None);
                name.text = it != null && sp == null && ClientData.Data.Items.TryGetValue(it.ItemId, out var d) ? d.Name : "";
                if (SlotText.TryGetValue(Slots[i].Ctl, out var txt)) _equip.SetText(txt, it == null ? Slots[i].Label : "");
            }
        }
    }
}
