using System;
using System.Collections.Generic;
using GhostX.Client.Audio;
using GhostX.Client.Net;
using GhostX.Client.UI;
using GhostX.Client.UI.Hud;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 가방 창(B · 오른쪽 아래 메뉴 맨 끝 가방 단추) + 아이템 퀵바(키 1~4). 근거 01.Rebuild/03.원작_동작_분석/31-가방_창.md
    /// - 창 = 원작 inven.xml (ID_PARTITION_INVENTORY 5150) 배치 그대로: 위(TOP) · 위 보탬(TOPADD) · 칸 줄(BODY) · 아래(BOTTOM, 원·BP 숫자) · 닫기 · 탭 Ⅰ/Ⅱ.
    ///   칸 = 5열, 줄 수만큼 BODY 를 늘리고 BOTTOM 을 내림 (원작 줄 반복 — 중국판 exe 0x7141eb·0x713b90). 한 쪽 30칸 = 6줄
    ///   (원작 inven_01 그림에 6번째 줄이 그려져 있음 — 같은 그림을 쓰는 창고 bank.xml 은 6줄).
    ///   가방 90칸 = 한 쪽 30칸 × 탭 Ⅰ·Ⅱ·Ⅲ (사용자 결정 2026-11-28 N2 · B1). 탭 그림 = 원작 market_01 의 Ⅰ·Ⅱ·Ⅲ 단추(800 · 861 · 922, 24px 상태 4칸 — 0 보통 · 2 고름),
    ///   탭 Ⅲ 자리 = Ⅰ·Ⅱ 와 같은 61px 간격(추정). 끄는 중에 탭 위에 올리면 그 쪽으로 넘어감.
    /// - 조작 (원작 도움말 s_01475 "사용: 오른 클릭 / 개수 분리: Ctrl + 왼클릭으로 빈칸 위에 드래그 / 버리기: 아이템 창 밖으로 드래그"):
    ///   끌어 다른 칸에 놓기 = 옮기기·합치기·바꾸기(원작 0x2397 → C2S_BagMove), Ctrl + 끌기 = 개수 분리(원작 item_divide 개수 창, s_00192),
    ///   창 밖으로 끌기 = 버리기 확인(s_01504), 퀵바 칸에 놓기 = 퀵슬롯 등록, 장비 창 칸에 놓기 = 장착(OnDropElsewhere).
    ///   오른쪽 클릭 = 원작처럼 바로 사용·장착 (사용자 결정 2026-11-28 B2 — 메뉴 없앰. 원작 오른쪽 클릭 처리 중국판 exe 0x467600~0x46851b:
    ///   창고 열림 → 창고로 · NPC 창 → 칸 올리기 · 시드 s_01408 · 재계약 s_01410/s_01411 확인 · 그 밖 0x717980 사용 요청), 두 번 클릭 = 사용·장착.
    ///   소마 → 옷 칸에 끌어 놓기 = 결합 확인(원작 가방 놓기 0x476436, s_01489). 마우스 올림 = 원작 설명창(tooltip.xml).
    /// - 아이콘 = 원작 아이템 아이콘 (items.csv png "열 행" → icon_item 시트, CubeAssets), 요괴병기 = 원작 초상(ArmAssets). 아이콘이 없으면 Error + 이름 글자.
    /// - 장비 칸은 가방에서 뺌 → 캐릭터 정보 창(phone_info + phone_infoequip, CharInfoPanel).
    /// - 정렬 단추 [종류별 정렬] · [수량순 정렬] (게시판 #54 · GitHub #15, 사용자 지정): 창 아래 오른쪽 — 원작 중국판 [정리] 단추(CLEANUP 5666 → 0x241f) 자리 · 모양.
    ///   누르면 OnSort → C2S_BagSort, 서버가 가방 전체를 재배치(규칙 Shared BagSortRules). 확인 창 없음(원작 [정리]와 같음).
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

        /// <summary>원작 가방 열 수 (inven.xml 칸 줄 5칸 — LOCK1~5 · CASH1~5 자리)</summary>
        public const int Cols = 5;
        public const int QuickFirst = 3;     // 퀵슬롯 3~6 = 키 4~7
        public const int QuickCount = 4;
        const float QuickCellSize = 52f;

        // 원작 inven.xml 좌표 (원작 px): 칸 줄은 BODY y 80 부터 56px 마다, 칸은 x 21 부터 59px 마다 58×53 (inven_01 칸 선 측정), 아이콘 46px
        const string Xml = "inven.xml", Tex = "inven_01";
        const float BodyY = 80f, RowH = 56f, CellX0 = 21f, ColW = 59f, CellW = 58f, CellH = 53f, IconSize = 46f;
        const int XmlRows = 5;        // 원작 xml 의 BODY = 5줄 (src 64~344)
        const float BottomH = 53f;    // 원작 BOTTOM target 높이
        /// <summary>한 쪽(탭) 칸 수 · 쪽 수 (가방 90칸 = 30 × 3)</summary>
        const int PageSlots = GhostX.Shared.Rules.BagPlanner.BagPageSlots;
        static int Pages => (SessionState.BagSlots + PageSlots - 1) / PageSlots;
        static int Rows => (PageSlots + Cols - 1) / Cols;
        /// <summary>지금 보이는 쪽 (0 = Ⅰ)</summary>
        int _page;
        int PageBase => _page * PageSlots;
        readonly List<VisualElement> _tabs = new List<VisualElement>();
        static readonly int[] TabSrcX = { 800, 861, 922 };   // 원작 market_01 Ⅰ · Ⅱ · Ⅲ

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
        /// <summary>「요괴병기 스킬의 재계약」(240000003) 사용 → 스킬 트리 초기화 (TownController.SkillTree.cs)</summary>
        public Action<long> OnArmSkillReset;
        /// <summary>「스킬의 재계약」(240000002) 사용 → 캐릭터 패시브 트리 초기화 (TownController.PassiveTree.cs, 29-캐릭터_패시브_트리.md §6)</summary>
        public Action<long> OnPassiveReset;
        /// <summary>NPC 기능 창이 열려 있을 때 가방 칸 왼쪽 클릭 → 그 창 칸에 올리기 (true = 창이 씀). TownController.NpcFn.cs (25-NPC_기능.md)</summary>
        public Func<ItemSlotInfo, bool> OnBagPick;
        /// <summary>창고가 열려 있을 때 가방 칸 오른쪽 클릭 → 창고로 (원작 이벤트 2, true = 처리함)</summary>
        public Func<ItemSlotInfo, bool> OnBagRightClick;
        /// <summary>소마 → 옷 결합 (소마 uid, 옷 uid) — 원작 가방에서 소마를 옷 위로 (확인 s_01489)</summary>
        public Action<long, long> OnSomaAttach;
        /// <summary>가방 칸 끌어 옮기기 (아이템 uid, 받는 칸, 개수 — 0 = 묶음 전부). 원작 0x2397 → C2S_BagMove (31-가방_창.md §4)</summary>
        public Action<long, short, int> OnMove;
        /// <summary>가방 창 밖에 놓았을 때 다른 창(장비 창 등)이 받는지 (아이템, 화면 위치) → true 면 버리기 확인을 안 띄움</summary>
        public Func<ItemSlotInfo, Vector2, bool> OnDropElsewhere;
        /// <summary>증폭옥 오른쪽 · 두 번 클릭 → G 창 요괴병기 슬롯 빈 칸에 장착 (GitHub #17 → C2S_JewelEquip Slot −1)</summary>
        public Action<long> OnJewelEquip;
        /// <summary>짧은 안내 한 줄 (HUD 알림) — 받을 수 없는 창 위에 놓았을 때 (GitHub #17 ①)</summary>
        public Action<string> OnNotice;
        /// <summary>받을 수 없는 열린 창 위에 놓았을 때 안내 (리메이크 문구 — 원작 자료 없음)</summary>
        public const string DropRefusedText = "이 창에는 아이템을 놓을 수 없습니다.";

        readonly VisualElement _root, _layer, _hit;
        readonly OriginalPanel _p, _div;
        readonly VisualElement _divLayer;
        readonly VisualElement _quickBar, _menu, _ghost;
        readonly ItemTip _tip;
        readonly ConfirmBox _confirm;
        readonly Label _money, _bp;
        readonly VisualElement _select;
        readonly List<VisualElement> _bagCells = new List<VisualElement>();
        readonly List<VisualElement> _quickCells = new List<VisualElement>();
        readonly List<VisualElement> _quickMasks = new List<VisualElement>();
        /// <summary>원작 HUD 퀵바에 붙었는지 — 붙으면 빈 칸은 투명(원작 은색 칸이 보이게)</summary>
        bool _quickAttached;
        SessionState _s;

        // 끌기 상태
        int _dragSlot = -1;
        bool _dragging, _dragSplit;
        Vector2 _downPos;
        long _divUid; short _divTo; int _divMax;

        public bool Visible => _layer.style.display == DisplayStyle.Flex;

        public InventoryPanel(VisualElement root)
        {
            _root = root;
            _layer = MapUiKit.Layer(root, "bag");
            _layer.style.display = DisplayStyle.None;

            // 원작에 있지만 리메이크에 기능이 없는 것 (캐시 줄 · 심부름 · 상점 판매/구입 표시 · 잠금 · 보물상자 · 잠긴 줄 · 가격 변화) + 탭(상태를 직접 그림)
            var hide = new List<string>
            {
                "ID_INVENTORY_SPR_CASH1", "ID_INVENTORY_SPR_CASH2", "ID_INVENTORY_SPR_CASH3", "ID_INVENTORY_SPR_CASH4", "ID_INVENTORY_SPR_CASH5",
                "ID_INVENTORY_SPR_CASH6", "ID_INVENTORY_SPR_CASH7", "ID_INVENTORY_BTN_CASHL", "ID_INVENTORY_BTN_CASHR",
                "ID_INVENTORY_BTN_DELIVERY", "ID_INVENTORY_SPR_SELL", "ID_INVENTORY_SPR_BUY", "ID_INVENTORY_SPR_LOCK", "ID_INVENTORY_SPR_ITEMCHEST",
                "ID_INVENTORY_SPR_EFFECT", "ID_INVENTORY_SPR_EMPTY", "ID_INVENTORY_TXT_CLKMONEY", "ID_INVENTORY_TXT_CLKBP",
                "ID_INVENTORY_BTN_TAB1", "ID_INVENTORY_BTN_TAB2",
            };
            for (int i = 1; i <= 5; i++) hide.Add($"ID_INVENTORY_SPR_LOCK{i}");
            _p = new OriginalPanel(_layer, Xml, hide);
            if (!_p.Loaded) Debug.LogError("[GhostX] 원작 가방 창(inven.xml) 을 만들지 못함 → python -I tools/ui/import_hud_assets.py 로 반입 후 다시");

            int rows = Rows;
            float dy = (rows - XmlRows) * RowH;
            float winH = BodyY + rows * RowH + BottomH;

            // 창 안 클릭이 월드로 새지 않게 (원작 칸 사이 · 테두리)
            _hit = new VisualElement { pickingMode = PickingMode.Position };
            _hit.style.position = Position.Absolute;
            _hit.style.left = 0; _hit.style.top = 0; _hit.style.width = 345; _hit.style.height = winH;
            _hit.RegisterCallback<PointerDownEvent>(e => { HideMenu(); e.StopPropagation(); });
            _p.Root.Insert(0, _hit);

            if (_p.Loaded)
            {
                // 줄 반복: BODY 를 줄 수만큼 (원작 그림 inven_01 은 6줄까지 그려져 있음 — 원본을 그만큼 잘라 씀), BOTTOM·원·BP 를 아래로
                var body = _p.Get("ID_INVENTORY_SPR_BODY");
                if (body != null)
                {
                    body.style.height = rows * RowH;
                    _p.SetSprite("ID_INVENTORY_SPR_BODY", HudArt.Crop(Tex, 0, 64, 345, 64 + (int)(rows * RowH)));
                }
                else Debug.LogError("[GhostX] 원작 가방 창 요소 없음: ID_INVENTORY_SPR_BODY");
                Shift("ID_INVENTORY_SPR_BOTTOM", dy);
                Shift("ID_INVENTORY_TXT_MONEY", dy);
                Shift("ID_INVENTORY_TXT_BP", dy);
                _p.OnClick("ID_INVENTORY_BTN_CLOSE", () => { GxAudio.Play("ui_btn_01"); SetVisible(false); });

                // 탭 Ⅰ · Ⅱ · Ⅲ (원작 market_01 800 · 861 · 922, 136 부터 24px 씩 상태 — 고름 = 셋째 칸, 보통 = 첫째 칸). 자리 x 21 · 82 · 143 (원작 TAB1 · TAB2 간격 61)
                for (int t = 0; t < Pages && t < TabSrcX.Length; t++) AddTab(t);
                ShowTabs();

                // 정렬 단추 2개 (게시판 #54 · GitHub #15) — 창 아래 오른쪽 (원작 중국판 [정리] CLEANUP 자리 · 한국판 [심부름보내기] 단추 오른쪽 끝 x 338)
                AddSortButton(SortBtnRight - 2 * SortBtnW - SortBtnGap, winH + SortBtnGapY, "종류별 정렬", GhostX.Shared.Rules.BagSortMode.Kind);
                AddSortButton(SortBtnRight - SortBtnW, winH + SortBtnGapY, "수량순 정렬", GhostX.Shared.Rules.BagSortMode.Count);
            }

            _money = _p.Get<Label>("ID_INVENTORY_TXT_MONEY") ?? new Label();
            _bp = _p.Get<Label>("ID_INVENTORY_TXT_BP") ?? new Label();
            HoverTip(_money, "소지금 (원)");
            HoverTip(_bp, "BP");
            // UIBIG (사용자 2026-11-29): 원작 가방은 원 · BP 를 숫자만 두 줄(단위 · 그림 없음 — inven.xml TXT_MONEY · TXT_BP, inven_01 BOTTOM 그림도 빈 판,
            // 한국판 · 중국판 같음, 31 문서 §1) → 어느 쪽이 원인지 구분이 안 됨 → 숫자 앞에 "원" · "BP" 표시 (리메이크 개편, 숫자는 원작 견본 "222,222" 처럼 쉼표)
            var ub = UibigSettings.S;
            if (ub.Enabled && ub.MoneyLabels && _p.Loaded)
            {
                MoneyChip(_money, "원", ub.WonLabelColor);
                MoneyChip(_bp, "BP", ub.BpLabelColor);
            }

            // ---- 칸 30개 (5열 × 6줄 = 한 쪽). 칸 i 의 가방 칸 번호 = 지금 쪽 × 30 + i ----
            for (int i = 0; i < PageSlots; i++)
            {
                int cellNo = i;
                var c = MakeCell(IconSize);
                c.userData = cellNo;
                c.style.position = Position.Absolute;
                c.style.left = CellX0 + (i % Cols) * ColW;
                c.style.top = BodyY + (i / Cols) * RowH;
                c.style.width = CellW; c.style.height = CellH;
                var icon = c.Q("icon");
                icon.style.left = (CellW - IconSize) * 0.5f; icon.style.top = (CellH - IconSize) * 0.5f;
                c.RegisterCallback<PointerDownEvent>(e => OnCellDown(PageBase + cellNo, c, e));
                c.RegisterCallback<PointerMoveEvent>(e => OnCellMove(c, e));
                c.RegisterCallback<PointerUpEvent>(e => OnCellUp(PageBase + cellNo, c, e));
                c.RegisterCallback<PointerEnterEvent>(_ => { if (!_dragging) { ShowSelect(PageBase + cellNo); ShowTip(_s?.BagAt(PageBase + cellNo), c); } });
                c.RegisterCallback<PointerLeaveEvent>(_ => { if (!_dragging) { ShowSelect(-1); _tip.Hide(); } });
                _bagCells.Add(c);
                _p.Root.Add(c);
            }
            // 고른 칸 테두리 (원작 SPR_SELECT — petbank_01 노란 둥근 틀 56px) 는 칸 위에
            _select = _p.Get("ID_INVENTORY_SPR_SELECT") ?? new VisualElement();
            _select.pickingMode = PickingMode.Ignore;
            _select.BringToFront();
            ShowSelect(-1);

            // ---- 아이템 퀵바 (원작 HUD quick.xml 에 붙기 전 임시 자리) ----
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
                var c = MakeCell(QuickCellSize - 6f);
                c.style.width = QuickCellSize; c.style.height = QuickCellSize; c.style.marginRight = 4;
                c.style.backgroundColor = new Color(0.14f, 0.15f, 0.18f, 0.9f);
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
                c.RegisterCallback<PointerLeaveEvent>(_ => _tip.Hide());
                _quickCells.Add(c);
                _quickMasks.Add(mask);
                _quickBar.Add(c);
            }

            // ---- 개수 창 (원작 item_divide.xml — Ctrl + 끌기 개수 분리, s_00192) ----
            _divLayer = MapUiKit.Layer(_layer, "bag-divide");
            _div = new OriginalPanel(_divLayer, "item_divide.xml", new[] { "ID_ITEMDIVIDE_TXT_EMPTY" });
            _div.Root.style.display = DisplayStyle.None;
            if (_div.Loaded)
            {
                var bg = _div.Get("ID_ITEMDIVIDE_SPR_BG");
                if (bg != null) bg.pickingMode = PickingMode.Position;
                _div.OnClick("ID_ITEMDIVIDE_BTN_OK", () => { GxAudio.Play("ui_btn_01"); ConfirmDivide(); });
                _div.OnClick("ID_ITEMDIVIDE_BTN_CANCEL", () => { GxAudio.Play("ui_btn_01"); HideDivide(); });
            }
            else Debug.LogError("[GhostX] 원작 개수 창(item_divide.xml) 이 없음 → python -I tools/ui/import_hud_assets.py");

            // ---- 오른쪽 클릭 메뉴 (리메이크 — 원작 가방엔 메뉴가 없음) · 끄는 아이콘 · 설명창 · 확인 상자 ----
            _menu = new VisualElement();
            _menu.style.position = Position.Absolute;
            _menu.style.backgroundColor = new Color(0.04f, 0.05f, 0.08f, 0.94f);
            Border(_menu, new Color(0.55f, 0.75f, 0.85f, 0.7f));
            _menu.style.paddingTop = 3; _menu.style.paddingBottom = 3;
            _menu.style.display = DisplayStyle.None;
            root.Add(_menu);

            _ghost = new VisualElement { pickingMode = PickingMode.Ignore };
            _ghost.style.position = Position.Absolute;
            _ghost.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
            _ghost.style.opacity = 0.85f;
            _ghost.style.display = DisplayStyle.None;
            root.Add(_ghost);

            _tip = new ItemTip(root);
            _confirm = new ConfirmBox(root);

            // 다른 곳을 누르면 메뉴 닫기
            root.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.target is VisualElement t && (t == _menu || _menu.Contains(t))) return;   // 메뉴 안 줄은 눌려야 함
                HideMenu();
            }, TrickleDown.TrickleDown);
            root.RegisterCallback<GeometryChangedEvent>(_ => Relayout());
            Relayout();
        }

        void Shift(string id, float dy)
        {
            var e = _p.Get(id);
            if (e == null) { Debug.LogError($"[GhostX] 원작 가방 창 요소 없음: {id}"); return; }
            e.style.top = e.style.top.value.value + dy;
        }

        // 정렬 단추 그림 = 원작 한국판 inven_01 [심부름보내기] 알약 단추 (inven.xml BTN_DELIVERY 354,11 · 104×31, 세로 상태 4칸 — 보통 · 올림 · 누름 · 못 씀).
        // 원작 글자는 UIBIG 단추 글자(OriginalPanel.AddButtonCaption — 안쪽 판으로 덮고 도현체)로 바꿔 씀
        const float SortBtnW = 104f, SortBtnH = 31f, SortBtnRight = 338f, SortBtnGap = 4f, SortBtnGapY = 2f;
        const int SortSrcX = 354, SortSrcY = 11;
        /// <summary>정렬 단추 폭 (창고 창이 같은 단추를 놓을 때 — GitHub #18)</summary>
        public const float SortBtnWidth = SortBtnW;
        readonly List<VisualElement> _sortBtns = new List<VisualElement>();
        /// <summary>가방 정렬 요청 (Rules.BagSortMode — 1 종류별 · 2 수량순). 원작 중국판 [정리] 0x241f → C2S_BagSort (서버가 가방 전체 재배치)</summary>
        public Action<GhostX.Shared.Rules.BagSortMode> OnSort;

        void AddSortButton(float x, float y, string caption, GhostX.Shared.Rules.BagSortMode mode)
        {
            var b = SortButton(_p, x, y, caption, "bag-sort-" + (int)mode, () => HideMenu(), () =>
            {
                if (_dragging) return;
                _tip.Hide();
                if (OnSort == null) { Debug.LogError("[GhostX] 가방 정렬 요청 처리가 연결되지 않음 (InventoryPanel.OnSort)"); return; }
                OnSort(mode);
            });
            _sortBtns.Add(b);
        }

        /// <summary>
        /// 정렬 단추 하나 (가방 창 · 창고 창 공용 — GitHub #15 · #18). 그림 = 원작 inven_01 알약 단추(354,11 · 104×31, 보통 · 올림 · 누름),
        /// 글자 = OriginalPanel.AddButtonCaption (UIBIG 단추 글자). host 패널 좌표 (x, y) 에 붙임. onDown = 누를 때(메뉴 닫기 등), onClick = 눌렀다 뗌
        /// </summary>
        public static VisualElement SortButton(OriginalPanel host, float x, float y, string caption, string name, Action onDown, Action onClick)
        {
            var b = new VisualElement { name = name, focusable = false, pickingMode = PickingMode.Position };
            b.style.position = Position.Absolute;
            b.style.left = x; b.style.top = y; b.style.width = SortBtnW; b.style.height = SortBtnH;
            b.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
            var states = new Sprite[3];
            for (int i = 0; i < 3; i++) states[i] = HudArt.Crop(Tex, SortSrcX, SortSrcY + i * (int)SortBtnH, SortSrcX + (int)SortBtnW, SortSrcY + (i + 1) * (int)SortBtnH);
            if (states[0] == null) Debug.LogError("[GhostX] 정렬 단추 그림(inven_01 354,11) 없음 → python -I tools/ui/import_hud_assets.py");
            bool over = false, down = false;
            void Paint()
            {
                var s = states[down && over ? 2 : over ? 1 : 0] ?? states[0];
                b.style.backgroundImage = s != null ? new StyleBackground(s) : new StyleBackground(StyleKeyword.None);
            }
            b.RegisterCallback<PointerEnterEvent>(_ => { over = true; Paint(); });
            b.RegisterCallback<PointerLeaveEvent>(_ => { over = false; down = false; Paint(); });
            b.RegisterCallback<PointerDownEvent>(e => { e.StopPropagation(); onDown?.Invoke(); if (e.button != 0) return; down = true; Paint(); });
            b.RegisterCallback<PointerUpEvent>(e =>
            {
                bool click = down && over;
                down = false; Paint();
                e.StopPropagation();
                if (!click) return;
                GxAudio.Play("ui_btn_01");
                onClick?.Invoke();
            });
            Paint();
            host.Root.Add(b);
            host.AddButtonCaption(b, SortBtnW, SortBtnH, caption, new Color(0f, 1f, 1f));   // 원작 알약 단추 글자 색 (하늘색)
            return b;
        }

        void AddTab(int page)
        {
            var t = new VisualElement { pickingMode = PickingMode.Position };
            t.style.position = Position.Absolute;
            t.style.left = 21 + page * 61; t.style.top = 19; t.style.width = 60; t.style.height = 24;
            t.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
            t.RegisterCallback<PointerDownEvent>(e =>
            {
                e.StopPropagation();
                if (e.button != 0 || page == _page) return;
                GxAudio.Play("ui_btn_01");
                ShowPage(page);
            });
            _p.Root.Add(t);
            _tabs.Add(t);
        }

        /// <summary>탭 그림: 고른 쪽 = 원작 셋째 칸(밝은 틀), 나머지 = 첫째 칸(보통)</summary>
        void ShowTabs()
        {
            for (int t = 0; t < _tabs.Count; t++)
            {
                int state = t == _page ? 2 : 0, srcX = TabSrcX[t];
                var sp = HudArt.Crop("market_01", srcX, 136 + state * 24, srcX + 60, 136 + (state + 1) * 24);
                if (sp == null) Debug.LogError($"[GhostX] 가방 탭 {t + 1} 그림(market_01) 없음 → python -I tools/ui/import_hud_assets.py");
                _tabs[t].style.backgroundImage = sp != null ? new StyleBackground(sp) : new StyleBackground(StyleKeyword.None);
            }
        }

        /// <summary>가방 쪽 넘기기 (탭 클릭 · 끄는 중 탭 위)</summary>
        void ShowPage(int page)
        {
            if (page < 0 || page >= Pages || page == _page) return;
            _page = page;
            ShowTabs();
            _tip.Hide();
            if (_s != null) Refresh(_s);
        }

        /// <summary>UIBIG: 숫자 칸 앞 30px 에 단위 글자 (원 · BP) — 숫자 칸은 그만큼 오른쪽으로 (칸 폭 160 → 130, "999,999,999" 도 들어감)</summary>
        void MoneyChip(Label num, string text, Color color)
        {
            const float ChipW = 30f;
            if (num == null || num.parent == null) { Debug.LogError($"[GhostX] 가방 {text} 숫자 칸이 없어 단위 표시를 못 붙임"); return; }
            var chip = new Label(text) { name = "uibig-money-" + text, pickingMode = PickingMode.Ignore, enableRichText = false };
            chip.style.position = Position.Absolute;
            chip.style.left = num.style.left; chip.style.top = num.style.top;
            chip.style.width = ChipW; chip.style.height = num.style.height;
            chip.style.fontSize = num.style.fontSize;
            chip.style.color = color;
            chip.style.unityTextAlign = TextAnchor.MiddleLeft;
            chip.style.whiteSpace = WhiteSpace.NoWrap;
            chip.style.marginLeft = 0; chip.style.marginRight = 0; chip.style.marginTop = 0; chip.style.marginBottom = 0;
            chip.style.paddingLeft = 0; chip.style.paddingRight = 0; chip.style.paddingTop = 0; chip.style.paddingBottom = 0;
            OriginalPanel.UibigOutline(chip);
            num.parent.Add(chip);
            num.style.left = num.style.left.value.value + ChipW;
            num.style.width = Mathf.Max(20f, num.style.width.value.value - ChipW);
        }

        void HoverTip(Label l, string text)
        {
            l.pickingMode = PickingMode.Position;
            l.RegisterCallback<PointerEnterEvent>(_ => _tip.ShowText(text, null, l.worldBound));
            l.RegisterCallback<PointerLeaveEvent>(_ => _tip.Hide());
        }

        void Relayout()
        {
            float w = _root.layout.width, h = _root.layout.height;
            if (float.IsNaN(w) || w <= 0 || h <= 0) return;
            float s = MapUiKit.HudScale(h);   // 원작 HUD 창과 같은 배율 (화면 높이 1080 기준)
            if (_p.Loaded) _p.Layout(w, h, s);
            if (_div.Loaded) _div.Layout(w, h, s);
        }

        float Scale => _p.EffectiveScale(MapUiKit.HudScale(_root.layout.height > 0 ? _root.layout.height : 1080f), _root.layout.height > 0 ? _root.layout.height : 1080f);   // UIBIG 창 배율 포함 (끄는 아이콘 = 칸 아이콘 크기)

        // ------------------------------------------------------------------ 표시

        public void Toggle() => SetVisible(!Visible);

        public void SetVisible(bool v)
        {
            if (v && !_p.Loaded) { Debug.LogError("[GhostX] 가방 창을 열 수 없음 (inven.xml 반입 안 됨) → python -I tools/ui/import_hud_assets.py"); return; }
            _layer.style.display = v ? DisplayStyle.Flex : DisplayStyle.None;
            if (v) { _layer.BringToFront(); Relayout(); if (_s != null) Refresh(_s); }
            else { HideMenu(); _tip.Hide(); HideDivide(); CancelDrag(); ShowSelect(-1); }
        }

        public void Refresh(SessionState s)
        {
            _s = s;
            if (s == null) return;
            for (int i = 0; i < _bagCells.Count; i++) Paint(_bagCells[i], s.BagAt(PageBase + i));   // 지금 쪽(탭)의 30칸
            // 원작 TXT_MONEY · TXT_BP: 견본 "222,222" — 가방은 단위 없이 숫자만 (12-화폐_GP_BP_용어.md)
            _money.text = s.Gold.ToString("N0");
            _bp.text = s.Bp.ToString("N0");
            for (int q = 0; q < QuickCount; q++)
            {
                var itemId = QuickItem(q);
                var cell = _quickCells[q];
                if (itemId == 0) Paint(cell, null);
                else
                {
                    int have = s.CountInBag(itemId);
                    Paint(cell, new ItemSlotInfo { ItemId = itemId, Count = have }, dim: have == 0);
                }
                if (_quickAttached) cell.style.backgroundColor = Color.clear;   // 원작 칸 그림(petbank_01)이 보이게
            }
        }

        /// <summary>퀵바 칸 q 의 아이템 id (없으면 0)</summary>
        public int QuickItem(int q)
        {
            var info = _s?.Quick[QuickFirst + q];
            return info != null && info.Kind == QuickslotKind.Item ? (int)info.RefId : 0;
        }

        /// <summary>
        /// 원작 HUD 퀵바(quick.xml)의 칸 4개에 퀵 칸을 옮겨 붙임 — 칸 틀·자리는 원작 그림, 칸 안(아이콘·개수·쿨타임)은 여기서 그림.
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
                var icon = c.Q("icon");
                icon.style.left = 0; icon.style.top = 0; icon.style.right = 0; icon.style.bottom = 0;
                icon.style.width = StyleKeyword.Auto; icon.style.height = StyleKeyword.Auto;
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

        void ShowSelect(int slot)
        {
            if (slot < PageBase || slot >= PageBase + PageSlots || _s?.BagAt(slot) == null && !_dragging) { _select.style.display = DisplayStyle.None; return; }
            int cellNo = slot - PageBase;
            // 원작 SELECT 56×56 을 칸(58×53) 가운데에
            _select.style.left = CellX0 + (cellNo % Cols) * ColW + (CellW - 56f) * 0.5f;
            _select.style.top = BodyY + (cellNo / Cols) * RowH + (CellH - 56f) * 0.5f;
            _select.style.display = DisplayStyle.Flex;
        }

        // ------------------------------------------------------------------ 입력: 누르기 · 끌기 · 놓기

        void OnCellDown(int slot, VisualElement cell, PointerDownEvent e)
        {
            var item = _s?.BagAt(slot);
            e.StopPropagation();
            if (item == null) { HideMenu(); return; }
            if (e.button == 0 && e.clickCount == 1 && OnBagPick != null && OnBagPick(item)) { HideMenu(); return; }   // NPC 기능 창 칸에 올리기
            if (e.button == 0 && e.clickCount >= 2) { HideMenu(); CancelDrag(); Primary(item); return; }
            if (e.button == 1 && OnBagRightClick != null && OnBagRightClick(item)) { HideMenu(); return; }            // 창고로 (NPC 기능 창 규칙 먼저)
            if (e.button == 1) { HideMenu(); CancelDrag(); RightUse(item); return; }                                  // 원작: 바로 사용 · 장착 (결정 B2)
            if (e.button != 0) return;
            // 끌기 준비 (움직이면 시작). Ctrl = 개수 분리 (원작 s_01475)
            HideMenu();
            _dragSlot = slot; _dragging = false; _dragSplit = e.ctrlKey; _downPos = e.position;
            cell.CapturePointer(e.pointerId);
        }

        void OnCellMove(VisualElement cell, PointerMoveEvent e)
        {
            if (_dragSlot < 0 || !cell.HasPointerCapture(e.pointerId)) return;
            Vector2 pos = e.position;
            if (!_dragging)
            {
                if ((pos - _downPos).sqrMagnitude < 36f) return;
                var item = _s?.BagAt(_dragSlot);
                if (item == null) { CancelDrag(); return; }
                _dragging = true;
                _tip.Hide();
                float size = IconSize * Scale;
                _ghost.style.width = size; _ghost.style.height = size;
                var sp = ItemIcon(item.ItemId);
                _ghost.style.backgroundImage = sp != null ? new StyleBackground(sp) : new StyleBackground(StyleKeyword.None);
                _ghost.style.backgroundColor = sp != null ? Color.clear : TypeColor(Def(item.ItemId), item.ItemId);
                _ghost.style.display = DisplayStyle.Flex;
                _ghost.BringToFront();
            }
            float half = IconSize * Scale * 0.5f;
            _ghost.style.left = pos.x - half; _ghost.style.top = pos.y - half;
            // 끄는 중 탭 위 = 그 쪽으로 넘김 (다른 쪽 칸으로 옮기기)
            for (int t = 0; t < _tabs.Count; t++) if (t != _page && _tabs[t].worldBound.Contains(pos)) { ShowPage(t); break; }
            int over = CellAt(pos);
            ShowSelect(over >= 0 ? over : -1);
        }

        void OnCellUp(int slot, VisualElement cell, PointerUpEvent e)
        {
            if (!cell.HasPointerCapture(e.pointerId)) return;
            cell.ReleasePointer(e.pointerId);
            e.StopPropagation();
            bool dragged = _dragging;
            var item = _dragSlot >= 0 ? _s?.BagAt(_dragSlot) : null;
            bool split = _dragSplit;
            CancelDrag();
            if (!dragged || item == null) return;
            Drop(item, e.position, split);
        }

        void CancelDrag()
        {
            _dragSlot = -1; _dragging = false; _dragSplit = false;
            _ghost.style.display = DisplayStyle.None;
            ShowSelect(-1);
        }

        /// <summary>화면 위치(패널 좌표)에 있는 가방 칸 번호 — 지금 쪽 기준 (없으면 −1)</summary>
        int CellAt(Vector2 pos)
        {
            if (!Visible) return -1;
            for (int i = 0; i < _bagCells.Count; i++) if (_bagCells[i].worldBound.Contains(pos)) return PageBase + i;
            return -1;
        }

        void Drop(ItemSlotInfo item, Vector2 pos, bool split)
        {
            var def = Def(item.ItemId);
            // 1) 가방 칸
            int to = CellAt(pos);
            if (to >= 0)
            {
                if (to == item.Slot) return;
                if (split)
                {
                    // 원작: Ctrl + 끌기 = 개수 분리, 빈 칸 위에만 (s_01475) → 개수 창 (s_00192)
                    if (item.Count < 2) { OnMove?.Invoke(item.ItemUid, (short)to, 0); return; }
                    if (_s.BagAt(to) != null) { _confirm.Ask("빈 슬롯에만 넣을 수 있습니다.", null, okOnly: true); return; }   // 원작 s_02061
                    ShowDivide(item, (short)to);
                    return;
                }
                // 원작 가방 놓기(0x476436~): 소마를 맞는 옷 위에 놓으면 결합 확인(s_01489, 기존 소마는 사라짐 s_01490) — 옮기기 대신
                var onto = _s.BagAt(to);
                if (onto != null && OnSomaAttach != null && def != null && (def.Kind == 19 || def.Kind == 20) && GhostX.Shared.Rules.NpcFnRules.SomaFits(item.ItemId, onto.ItemId))
                {
                    AskSomaAttach(item, def, onto);
                    return;
                }
                GxAudio.Play("ui_btn_02");
                OnMove?.Invoke(item.ItemUid, (short)to, 0);
                return;
            }
            // 2) 퀵바 칸 → 퀵슬롯 등록 (소비 아이템만 — 원작 quick.xml 아이템 4칸)
            for (int q = 0; q < QuickCount; q++)
                if (_quickCells[q].worldBound.Contains(pos))
                {
                    if (def != null && def.Type == ItemType.Consumable) OnSetQuick?.Invoke(QuickFirst + q, item.ItemId);
                    return;
                }
            // 3) 가방 창 안(칸 사이) = 취소
            if (Visible && _hit.worldBound.Contains(pos)) return;
            if (Visible && _sortBtns.Exists(b => b.worldBound.Contains(pos))) return;   // 창 아래 정렬 단추 위 = 창 안과 같게 취소 (버리기 확인 안 띄움)
            // 4) 다른 창 (장비 창 칸 · NPC 기능 창)
            if (OnDropElsewhere != null && OnDropElsewhere(item, pos)) return;
            if (OnBagPick != null && OnBagPick(item)) return;
            // 5) 받을 수 없는 열린 창 위 = 취소 + 안내 (GitHub #17 ①, 게시판 #55 — 창 위에 놓았는데 버리기 확인이 뜨던 것)
            if (OverWindow(pos))
            {
                if (OnNotice != null) OnNotice(DropRefusedText);
                else Debug.LogError("[GhostX] 가방 놓기 안내 연결 없음 (InventoryPanel.OnNotice)");
                return;
            }
            // 6) 창 밖(게임 화면) = 버리기 (원작 s_01475 · 확인 s_01504)
            AskDiscard(item, def);
        }

        /// <summary>
        /// 놓은 자리가 화면에 보이는 창(UI) 위인지 — 맨 위 UI 요소를 골라(panel.Pick) 판정. 화면 거의 전체(85% 이상)를 덮는 투명 판은 창으로 안 봄
        /// (UI 층 · 클릭 막이 — 배경 그림이나 색이 있으면 전체 화면 창으로 봄). 게임 화면(월드)이면 false → 버리기 확인
        /// </summary>
        bool OverWindow(Vector2 pos)
        {
            var panel = _root.panel;
            if (panel == null) return false;
            var e = panel.Pick(pos);
            if (e == null || e == _root || e == _ghost) return false;
            var rb = _root.worldBound;
            float full = rb.width * rb.height * 0.85f;
            for (var x = e; x != null && x != _root; x = x.parent)
            {
                var wb = x.worldBound;
                if (wb.width * wb.height < full) return true;   // 창 크기 요소 (그림 · 글자 · 칸 · 창 판)
                var bi = x.resolvedStyle.backgroundImage;
                bool drawn = bi.texture != null || bi.sprite != null || x.resolvedStyle.backgroundColor.a > 0.05f;
                if (drawn) return true;   // 전체 화면 창 (지도 · 도감 등 — 배경이 그려짐)
            }
            return false;
        }

        void Primary(ItemSlotInfo item)
        {
            var def = Def(item.ItemId);
            if (def == null) return;
            if (JewelRules.IsJewel(ClientData.Data, item.ItemId)) { JewelEquip(item); return; }   // #17 증폭옥 두 번 클릭 = G 창 요괴병기 슬롯에 장착
            if (def.Type == ItemType.Consumable) OnUse?.Invoke(item.ItemUid);
            else if (def.IsEquipment || GhostX.Shared.Rules.EquipRules.SlotsFor(def).Length > 0) OnEquip?.Invoke(item.ItemUid);   // 원작 의상 · 반지 · 목걸이 · 율패도 (장비 10칸 — EQUIP)
            // 큐브 두 번 클릭 = 연성 창 → 없앰 (2026-11-26): 원작은 제노바 대화 [요괴병기] 로만 엶 — 15-NPC_제노바.md
        }

        // ------------------------------------------------------------------ 오른쪽 클릭 = 바로 사용 · 장착 (원작, 사용자 결정 2026-11-28 B2 — 메뉴 없앰)

        /// <summary>
        /// 원작 가방 칸 오른쪽 클릭 (중국판 exe 0x467600~0x46851b — 창고·NPC 창 처리는 OnBagPick/OnBagRightClick 이 먼저):
        /// 재계약 아이템 = 확인 s_01411 / s_01410, 시드 = 확인 s_01408, 요혼 = 순도 낮추기, 소비 = 사용, 장비 · 요괴병기 · 장비 10칸 아이템 = 장착.
        /// 그 밖(재료 · 큐브 · 소마 등)은 아무것도 안 함 — 큐브는 제노바 [요괴병기](15 문서), 소마는 옷 칸에 끌어 놓기(결합).
        /// 퀵슬롯 등록 = 퀵바 칸에 끌어 놓기(결정 B3), 버리기 = 창 밖으로 끌기(s_01475). 요괴병기 대기 칸 넣기는 메뉴와 함께 없어짐(장비 창 요괴병기 칸 — H)
        /// </summary>
        void RightUse(ItemSlotInfo item)
        {
            var def = Def(item.ItemId);
            if (def == null) return;
            _tip.Hide();
            if (JewelRules.IsJewel(ClientData.Data, item.ItemId)) JewelEquip(item);   // #17 원작 퀘스트 1247 "G키를 눌러 요괴병기 슬롯에 넣으면" — 오른쪽 클릭 = 빈 칸에 장착
            else if (item.ItemId == GhostX.Shared.Rules.SkillTreeRules.ResetItemId)
                // 원작 「요괴병기 스킬의 재계약」 → 확인 s_01411 (0x467f00) → 활성 요괴병기 스킬 트리 초기화 (21-요괴병기_스킬트리.md)
                _confirm.Ask("요괴병기스킬트리를 초기화하시겠습니까?\n\n현재 장착중인 요괴병기의\n스킬트리만이 초기화됩니다.", () => OnArmSkillReset?.Invoke(item.ItemUid));
            else if (item.ItemId == GhostX.Shared.Rules.PassiveTreeRules.ResetItemId)
                // 원작 「스킬의 재계약」 → 확인 s_01410 (0x467e68) → 캐릭터 패시브 트리 초기화 (29-캐릭터_패시브_트리.md §6)
                _confirm.Ask("캐릭터 스킬트리를 초기화하시겠습니까?\n\n보유 요괴병기의 현재 스킬 중 캐릭터\n 선행스킬이 필요한 경우 이전 단계의\n스킬로 초기화됩니다.", () => OnPassiveReset?.Invoke(item.ItemUid));
            else if (def.Type == ItemType.Seed)
                _confirm.Ask("시드를 도감에 등록하시겠습니까?", () => OnSeedRegister?.Invoke(item.ItemUid));   // 원작 s_01408 (0x467c2a)
            else if (def.Type == ItemType.Soul)
            {
                if (GhostX.Shared.Rules.CubeRules.LowerSoul(ClientData.Data, item.ItemId) != null) OnSoulConvert?.Invoke(item.ItemUid);   // 원작: 요혼 오른쪽 클릭 = 순도 조절
            }
            else if (def.Type == ItemType.Consumable) OnUse?.Invoke(item.ItemUid);
            else if (def.IsEquipment || GhostX.Shared.Rules.EquipRules.SlotsFor(def).Length > 0) OnEquip?.Invoke(item.ItemUid);   // 장비 10칸 아이템 포함 (EQUIP)
        }

        /// <summary>소마 → 옷 결합 확인 (원작 s_01489 + 기존 소마 안내 s_01490 — 클라는 옷에 소마가 붙었는지 몰라 늘 같이 보여 줌)</summary>
        void AskSomaAttach(ItemSlotInfo soma, ItemDef somaDef, ItemSlotInfo cloth)
        {
            var clName = Def(cloth.ItemId)?.Name ?? cloth.ItemId.ToString();
            _confirm.Ask($"{clName}에\n{somaDef.Name}을 결합 합니다.\n결합 하시겠습니까?\n(기존에 결합된 소마가 있으면 사라집니다.)", () => OnSomaAttach?.Invoke(soma.ItemUid, cloth.ItemUid));
        }

        void JewelEquip(ItemSlotInfo item)
        {
            if (OnJewelEquip == null) { Debug.LogError("[GhostX] 증폭옥 장착 요청 처리가 연결되지 않음 (InventoryPanel.OnJewelEquip)"); return; }
            GxAudio.Play("ui_btn_02");
            OnJewelEquip(item.ItemUid);
        }

        void AskDiscard(ItemSlotInfo item, ItemDef def)
        {
            // 원작 s_01504 "이 아이템을 버리시겠습니까?" (msgbox 예/아니오) → 묶음째 버림
            _confirm.Ask("이 아이템을 버리시겠습니까?", () => OnDiscard?.Invoke(item.ItemUid, 0));
        }

        void OpenMenu(Vector2 panelPos)
        {
            _menu.Clear();
            _menu.style.left = panelPos.x + 4;
            _menu.style.top = panelPos.y + 4;
            _menu.style.display = DisplayStyle.Flex;
            _menu.BringToFront();
        }

        void MenuItem(string text, Action act)
        {
            var l = new Label(text) { pickingMode = PickingMode.Position };
            l.style.fontSize = 14; l.style.color = Color.white;
            l.style.paddingLeft = 12; l.style.paddingRight = 16; l.style.paddingTop = 4; l.style.paddingBottom = 4;
            l.style.minWidth = 150; l.style.unityTextAlign = TextAnchor.MiddleLeft;
            l.RegisterCallback<PointerEnterEvent>(_ => l.style.backgroundColor = new Color(0.15f, 0.55f, 0.7f, 0.55f));
            l.RegisterCallback<PointerLeaveEvent>(_ => l.style.backgroundColor = Color.clear);
            l.RegisterCallback<PointerDownEvent>(e => { e.StopPropagation(); if (e.button != 0) return; GxAudio.Play("ui_btn_01"); HideMenu(); act(); });
            _menu.Add(l);
        }

        void HideMenu() => _menu.style.display = DisplayStyle.None;

        // ------------------------------------------------------------------ 개수 창 (Ctrl + 끌기)

        void ShowDivide(ItemSlotInfo item, short to)
        {
            if (!_div.Loaded) { Debug.LogError("[GhostX] 개수 창(item_divide.xml) 이 없어 나눌 수 없음"); return; }
            _divUid = item.ItemUid; _divTo = to; _divMax = item.Count - 1;
            _div.SetText("ID_ITEMDIVIDE_TXT_MSG", "분리할 아이템 갯수를 입력해주세요.");   // 원작 s_00192
            _div.SetText("ID_ITEMDIVIDE_TXT_MAX", _divMax.ToString());
            var tf = _div.Get<TextField>("ID_ITEMDIVIDE_EDT_CNT");
            if (tf != null) tf.value = "1";
            _div.Root.style.display = DisplayStyle.Flex;
            _divLayer.BringToFront();
            tf?.Focus();
        }

        void ConfirmDivide()
        {
            var tf = _div.Get<TextField>("ID_ITEMDIVIDE_EDT_CNT");
            if (tf == null || !int.TryParse(tf.value.Trim(), out var n) || n < 1 || n > _divMax) { _div.SetText("ID_ITEMDIVIDE_TXT_MSG", "분리할 아이템 갯수를 입력해주세요."); return; }
            HideDivide();
            OnMove?.Invoke(_divUid, _divTo, n);
        }

        void HideDivide()
        {
            if (_div != null && _div.Loaded) _div.Root.style.display = DisplayStyle.None;
        }

        /// <summary>개수 창이 열려 있는지 (글자 입력 중 — 키 단축키 막기)</summary>
        public bool Typing => _div != null && _div.Loaded && _div.Root.style.display == DisplayStyle.Flex;

        /// <summary>개수 창에서 Enter = 확인, ESC = 닫기 (TownController 가 매 프레임)</summary>
        public void Tick()
        {
            if (!Typing) return;
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb == null) return;
            if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame) ConfirmDivide();
            else if (kb.escapeKey.wasPressedThisFrame) HideDivide();
        }

        // ------------------------------------------------------------------ 칸 그리기

        static ItemDef Def(int itemId) => ClientData.Data.Items.TryGetValue(itemId, out var d) ? d : null;

        static readonly HashSet<int> s_noIcon = new HashSet<int>();

        /// <summary>
        /// 원작 아이템 아이콘. 요괴병기 = 원작 초상(ArmAssets — arm_assets.csv), 그 밖 = items.csv · cubes.csv · souls.csv · arm_items.csv 의 png "열 행"
        /// (CubeAssets — icon_item 시트 46px, 출처 판 시트). 없으면 Error 한 번 + null (칸엔 이름 글자)
        /// </summary>
        public static Sprite ItemIcon(int itemId)
        {
            var def = Def(itemId);
            if (def != null && def.Type == ItemType.Weapon) return HudArt.ArmPortrait(itemId);   // 없으면 ArmAssets·HudArt 가 Error
            var sp = GhostX.Client.View.CubeAssets.Icon(itemId);
            if (sp == null && s_noIcon.Add(itemId))
                Debug.LogError($"[GhostX] 아이템 {itemId} {def?.Name ?? "(아이템 표에 없음)"} 의 원작 아이콘이 없음 (items.csv png 비어 있음 또는 시트 미반입) → 칸에 이름 글자로 표시");
            return sp;
        }

        static VisualElement MakeCell(float iconSize)
        {
            var c = new VisualElement { pickingMode = PickingMode.Position };
            var icon = new VisualElement { name = "icon", pickingMode = PickingMode.Ignore };
            icon.style.position = Position.Absolute;
            icon.style.left = 3; icon.style.top = 3; icon.style.width = iconSize; icon.style.height = iconSize;
            icon.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
            c.Add(icon);
            var name = new Label { name = "name", pickingMode = PickingMode.Ignore };
            name.style.position = Position.Absolute; name.style.left = 0; name.style.right = 0; name.style.top = 0; name.style.bottom = 0;
            name.style.unityTextAlign = TextAnchor.MiddleCenter;
            name.style.fontSize = 11;
            name.style.whiteSpace = WhiteSpace.Normal;
            name.style.color = Color.white;
            c.Add(name);
            // 개수: 원작 퀵 칸 ID_QUICK_SPR_COUNT 와 같은 모양 (칸 왼위, 14px, 하늘색 ff00ffff — quick.xml). 가방 칸 개수 글자는 원작 xml 에 없어 같은 엔진 퀵 칸을 따름 (추정)
            var count = new Label { name = "count", pickingMode = PickingMode.Ignore };
            count.style.position = Position.Absolute; count.style.left = 1; count.style.top = -1;
            count.style.fontSize = 14; count.style.color = new Color(0f, 1f, 1f);
            count.style.unityTextOutlineColor = Color.black; count.style.unityTextOutlineWidth = 1f;
            c.Add(count);
            return c;
        }

        static void Paint(VisualElement cell, ItemSlotInfo item, bool dim = false)
        {
            var icon = cell.Q("icon");
            var name = cell.Q<Label>("name");
            var count = cell.Q<Label>("count");
            if (item == null || item.ItemId == 0)
            {
                icon.style.backgroundImage = new StyleBackground(StyleKeyword.None);
                icon.style.backgroundColor = Color.clear;
                name.text = ""; count.text = "";
                return;
            }
            var def = Def(item.ItemId);
            var sp = ItemIcon(item.ItemId);
            icon.style.backgroundImage = sp != null ? new StyleBackground(sp) : new StyleBackground(StyleKeyword.None);
            var bg = TypeColor(def, item.ItemId); bg.a = 0.9f;
            icon.style.backgroundColor = sp != null ? Color.clear : bg;   // 아이콘 없는 아이템만 종류 색 + 이름 (Error 는 ItemIcon 이 남김)
            icon.style.unityBackgroundImageTintColor = dim ? new Color(0.45f, 0.45f, 0.45f, 1f) : Color.white;
            name.text = sp != null ? "" : ShortName(def, item.ItemId);
            count.text = item.Count > 1 || dim ? item.Count.ToString() : "";
        }

        /// <summary>종류별 칸 색 (원작 아이콘이 없는 아이템)</summary>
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

        // ------------------------------------------------------------------ 설명창 (원작 tooltip.xml)

        void ShowTip(ItemSlotInfo item, VisualElement anchor, string extra = null)
        {
            if (item == null || item.ItemId == 0) { _tip.Hide(); return; }
            _tip.ShowItem(item, _s, anchor.worldBound, extra);   // 칸 옵션 · 박힌 소마는 서버 답이 오면 다시 그림 (피드백 16)
        }

        /// <summary>옵션 종류 1~14 이름 (원작 s_00214~s_00225 · HP/GP — 28 문서 §2)</summary>
        static string OptName(int kind) => kind switch
        {
            1 => "힘", 2 => "기", 3 => "체", 4 => "속", 5 => "인", 6 => "모든능력치", 7 => "HP", 8 => "GP",
            9 => "물리공격력", 10 => "요력공격력", 11 => "물리방어력", 12 => "요력방어력", 13 => "크리티컬", 14 => "방어율",
            101 => "스턴저항력",   // 원작 s_00226 (옵션 종류 0x65 — 설명창 0x725703)
            _ => null,
        };

        static int[] AttrInts(string attr)
        {
            var parts = (attr ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var r = new int[parts.Length];
            for (int i = 0; i < parts.Length; i++) int.TryParse(parts[i], out r[i]);
            return r;
        }

        /// <summary>설명창 빨간 줄 (원작 [red] — 성별 · 레벨이 안 맞음)</summary>
        const string TipRed = "#FF5A5A";
        /// <summary>원작 설명창 색 (중국판 exe): 회색 0xff9b9b9b(성별/분류/레벨 · 기본 방어 · 소마 장착가능 · 세트 안 찬 줄) · 노랑 0xffffff64(노란 옵션 · 찬 세트 효과 · 소마 부위)</summary>
        const string TipGray = "#9B9B9B", TipYellow = "#FFFF64";

        /// <summary>등급 색 (원작 표 0x88bdac: 0 · 1 흰색, 2 고급 #008EFF, 3 희귀 #00FF00, 4 궁극 #FFD700, 5 전설 #FF00A8) — null = 흰색</summary>
        static string GradeColor(int g) => g switch { 2 => "#008EFF", 3 => "#00FF00", 4 => "#FFD700", 5 => "#FF00A8", _ => null };

        /// <summary>이름 앞 등급 (원작 s_00102 "고급 %s" · s_00339 희귀 · s_00340 궁극 · s_00341 전설, 등급 2~5만)</summary>
        static string GradeName(int g, string name) => g switch { 2 => $"고급 {name}", 3 => $"희귀 {name}", 4 => $"궁극 {name}", 5 => $"전설 {name}", _ => name };

        static string Colored(string text, string color) => color == null ? text : $"<color={color}>{text}</color>";

        /// <summary>고유 장비 등급 (items.csv grade — 없으면 1 일반)</summary>
        static int DataGrade(int itemId) => ClientData.Data.ItemGrades.TryGetValue(itemId, out var g) ? g : 1;

        /// <summary>노란 옵션 한 줄 (원작 0x7258c1 "%s +%d" · 0x7258d5 "%s %d"(음수))</summary>
        static string OptLine(int type, int value)
        {
            var n = OptName(type);
            if (n == null) { Debug.LogError($"[GhostX] 아이템 설명창: 모르는 옵션 종류 {type} (값 {value}) — 줄을 못 그림 (28 문서 §2 옵션 종류 1~14 · 101)"); return null; }
            return Colored(value > 0 ? $"{n} +{value}" : $"{n} {value}", TipYellow);
        }

        /// <summary>
        /// items.csv 효과 그대로 (무기는 요괴병기 계열). 첫 줄 = 이름 (등급 색 · 등급 이름, 리치 텍스트).
        /// 피드백 8 (2026-11-30): 원작 설명창 순서(중국판 exe 0x7232c0~) — 이름 → 성별(의상 남자/여자 s_00312/s_00311, 내 성별과 다르면 빨강 s_00742/s_00743 · 장비 공통 s_00741)
        /// / 분류(머리 s_00744 · 상의 s_00328 · 하의 s_00329 · 장갑 s_00330 · 신발 s_00331 · 반지 s_00242 · 목걸이 s_00243 · 율패 s_00745 · 소마 s_00750)
        /// / 레벨(레벨%d s_00755, 내 레벨이 모자라면 빨강 s_00754 — 원작은 분류 21 특수에선 안 씀) — 원작은 한 줄 "%s/%s/%s" 회색(0x723d12). who = 내 캐릭터(없으면 빨강 판정 안 함).
        /// 피드백 16 · 18 (2026-11-30, 40-아이템_설명창_능력치.md): 아이템 +0x2a4 덩어리(옷 = 박힌 소마 · 반지 · 목걸이 · 율패 · 소마 = 자기)의
        /// 기본 방어(회색) → 노란 옵션 3줄(노랑, 칸마다 = 서버 ItemExtraCache · 없으면 고유 장비 고정 옵션 items.csv opts) → 세트 → 소마 부위.
        /// 옷은 박힌 소마 줄(등급 색 "등급 소마이름") 또는 회색 "소마진/소마인 장착가능"(s_00771 · s_00772)
        /// </summary>
        public static string Describe(ItemSlotInfo item, SessionState who = null, ItemExtraCache.Entry given = null)
        {
            if (!ClientData.Data.Items.TryGetValue(item.ItemId, out var d)) return $"아이템 {item.ItemId}";
            bool gearLike = d.Type == ItemType.Costume || d.Type == ItemType.Gear;
            bool cloth = d.Type == ItemType.Costume && d.Kind >= 1 && d.Kind <= 5;
            // 칸마다 값 (가방 · 장비 칸 = 서버에 물은 값 · 미션 보상 칸 = 원작 표 "번호 등급 종류 값…"(given) · 퀘스트 보상 칸 = list_quest_item 고정 속성(given, 있으면) — 상점 · 그 밖 보상 칸은 아이템 표 값만)
            var ex = !gearLike ? null : given ?? (item.ItemUid != 0 && who != null ? who.Extras.Get(item.ItemUid) : null);
            bool exKnown = item.ItemUid == 0 || ex != null;   // 아직 묻는 중이면 소마 줄을 비워 둠 (답이 오면 ItemTip 이 다시 그림)
            int somaId = cloth && ex != null ? ex.SomaItemId : 0;
            ItemDef somaDef = null;
            if (somaId != 0 && !ClientData.Data.Items.TryGetValue(somaId, out somaDef))
                Debug.LogError($"[GhostX] 아이템 설명창: 옷 {item.ItemUid}({d.Id}) 에 박힌 소마 {somaId} 가 items.csv 에 없음 — 소마 줄을 못 그림");
            // 덩어리 등급 (원작 +0x511 — 옷이면 박힌 소마의 것) · 이름 등급 = max(아이템 +0x278, +0x511) (0x722362)
            int blockGrade = somaDef != null ? Math.Max(ex.Grade, DataGrade(somaDef.Id)) : Math.Max(ex?.Grade ?? 0, gearLike ? DataGrade(d.Id) : 0);
            int nameGrade = gearLike ? Math.Max(DataGrade(d.Id), blockGrade) : 0;
            string name = GradeName(nameGrade, d.Name);
            if (item.Count > 1) name += $"  ×{item.Count}";
            var lines = new List<string> { Colored(name, GradeColor(nameGrade)) };
            if (gearLike)
            {
                var head = new List<string>();
                if (d.Type == ItemType.Costume && (d.Gender == 1 || d.Gender == 2))
                {
                    bool bad = who != null && who.Gender >= 0 && (d.Gender == 1 ? who.Gender != 0 : who.Gender != 1);
                    string g = d.Gender == 1 ? "남자" : "여자";
                    head.Add(bad ? $"<color={TipRed}>{g}</color>" : g);
                }
                else head.Add("공통");
                string kind = d.Kind switch { 1 => "머리", 2 => "상의", 3 => "하의", 4 => "장갑", 5 => "신발", 6 => "반지", 7 => "목걸이", 9 => "율패", 19 => "소마", 20 => "소마", _ => null };
                if (kind != null) head.Add(kind);
                if (d.Level > 0 && d.Kind != 21)
                    head.Add(who != null && who.Level < d.Level ? $"<color={TipRed}>레벨{d.Level}</color>" : $"레벨{d.Level}");
                lines.Add(Colored(string.Join("/", head), TipGray));
                if (NpcFnRules.IsNamed(d.Id)) lines.Add(Colored("고유아이템", TipGray));   // s_00758 (원작 +0x7b0 고유 표시, 0x723dfd)
            }
            else if (JewelRules.TryGet(ClientData.Data, d.Id, out var jw))
            {
                // 증폭옥 (GitHub #17 — 18-요괴병기_메뉴.md §9): 사용 레벨 범위(원작 attr 1·2번째, 벗어나면 빨강) · 효과(노랑, 원작 fixattr ‰ — 단위 추정) ·
                // 내구도 남은/전체(원작 attr 마지막) · 원작 comment "요괴병기 슬롯에 장착하여 사용"
                bool inLv = who == null || JewelRules.InLevel(jw, who.Level);
                string lv = $"레벨{jw.MinLevel}~{jw.MaxLevel}";
                lines.Add(inLv ? lv : $"<color={TipRed}>{lv}</color>");
                // 요방옥 = 일반(물리) 방어에도 적용 (사용자 확정 12-02) → 두 능력치를 같이 적음
                string jwKind = jw.Kind == JewelKind.MagDef ? "물리방어력 · 요력방어력" : JewelRules.KindName(jw.Kind);
                lines.Add(Colored($"{jwKind} +{jw.Permille / 10f:0.#}%", TipYellow));
                lines.Add($"내구도 {JewelRules.Left(jw, item.JewelUsed)}/{jw.Durability}");
                lines.Add(JewelRules.OrigComment);
            }
            else if (d.Level > 0 && d.Kind != 21)
                lines.Add(who != null && who.Level < d.Level ? $"<color={TipRed}>레벨{d.Level}</color>" : $"레벨{d.Level}");

            // 소마 칸 (옷, 원작 0x72464f~0x724b9d): 박힌 소마 = 등급 색 "등급 이름" (원작은 소마 아이콘 + 줄) · 없으면 회색 "소마진/소마인 장착가능"
            if (cloth && exKnown)
            {
                if (somaDef != null) lines.Add(Colored(GradeName(blockGrade, somaDef.Name), GradeColor(blockGrade)));
                else if (somaId == 0) lines.Add(Colored(d.Kind == 2 || d.Kind == 3 ? "소마진 장착가능" : "소마인 장착가능", TipGray));
            }
            // 능력치 덩어리 (원작 0x724ddb~0x725aa4): 옷 = 박힌 소마, 반지 · 목걸이 · 율패 · 소마 = 자기
            ItemDef block = cloth ? somaDef : (d.Type == ItemType.Gear ? d : null);
            if (block != null)
            {
                // 기본 방어 (attr — 반지 물리방어력 · 목걸이 요력방어력 · 소마 둘 다, 회색 0x724fcc)
                var a = AttrInts(block.OrigAttr);
                if (block.Kind == 6 && a.Length >= 3 && a[2] > 0) lines.Add(Colored($"물리방어력 +{a[2]}", TipGray));
                else if (block.Kind == 7 && a.Length >= 3 && a[2] > 0) lines.Add(Colored($"요력방어력 +{a[2]}", TipGray));
                else if ((block.Kind == 19 || block.Kind == 20) && a.Length >= 4)
                {
                    if (a[2] > 0) lines.Add(Colored($"물리방어력 +{a[2]}", TipGray));
                    if (a[3] > 0) lines.Add(Colored($"요력방어력 +{a[3]}", TipGray));
                }
                // 노란 옵션 3줄 (원작 +0x514 종류 · +0x518 값, 0x72521d~): 칸 값(강화 · 미션 보상 · 박힌 소마) → 없으면 고유 장비 고정 옵션(fixattr = 같은 꼴)
                if (ex != null && ex.Lines.Count > 0)
                    foreach (var (t, v) in ex.Lines) { var s = OptLine(t, v); if (s != null) lines.Add(s); }
                else if (ClientData.Data.ItemFixOpts.TryGetValue(block.Id, out var fix))
                    foreach (var o in fix) { if (o.Value == 0) continue; var s = OptLine(o.Kind, o.Value); if (s != null) lines.Add(s); }
            }
            // 세트 (원작 0x726aa3~0x727375 — 아이템 세트, 없으면 박힌 소마의 세트)
            int setId = d.SetId != 0 ? d.SetId : somaDef?.SetId ?? 0;
            if (gearLike && setId != 0) AddSetLines(lines, setId, nameGrade, who);
            // 소마 부위 (원작 0x727375~: 진 s_00781 · 인 s_00782, 노랑)
            if (d.Type == ItemType.Gear && d.Kind == 19) lines.Add(Colored("상의/하의에 장착가능", TipYellow));
            else if (d.Type == ItemType.Gear && d.Kind == 20) lines.Add(Colored("머리/장갑/신발에 장착가능", TipYellow));
            switch (d.Type)
            {
                case ItemType.Consumable: lines.Add("소비"); break;
                case ItemType.Weapon: lines.Add($"요괴병기 · {ClientData.FamilyName(d.Family)}"); break;
                case ItemType.Armor: lines.Add("방어구"); break;
                case ItemType.Accessory: lines.Add("장신구"); break;
                case ItemType.Material: lines.Add("재료"); AddDropSourceLines(lines, d.Id); break;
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

        /// <summary>
        /// 재료 「얻는 곳」 (GitHub #31, 12-02 사용자 — 원작엔 없음): 떨어뜨리는 몬스터 이름 Lv · 맵/미션 이름('작은따옴표'), 드롭률 숫자 없음.
        /// 몬스터 3줄 · 곳 2개까지(넘치면 "외 N종" · "외 N곳") — Shared DropSourceRules (drops.csv · spawns.csv, 콘텐츠 단계 밖 · 배치 없는 몬스터 뺌).
        /// 떨어뜨리는 몬스터가 없으면(퀘스트 · 상점으로만 얻음) 줄을 넣지 않음. 생성 창 재료 칸 설명창도 이 줄을 씀 (ArmCreateTab)
        /// </summary>
        static void AddDropSourceLines(List<string> lines, int itemId)
        {
            var src = DropSourceRules.Lines(ClientData.Data, itemId, GhostX.Client.Quest.QuestLog.CurrentContentPhase);
            if (src.Count == 0) return;
            lines.Add(Colored("얻는 곳", TipGray));
            foreach (var s in src) lines.Add("  " + s);
        }

        /// <summary>
        /// 세트 줄 (원작 0x726aa3~0x727375): "세트이름 (낀 수/전체)" 회색 → 세트 아이템 " 이름"(낀 것 = 이 아이템 등급 색, 안 낀 것 = 회색)
        /// → 효과 "(N)세트 : 옵션 +값"(s_00780, 낀 수 ≥ N 이면 노랑 · 아니면 회색). 낀 것 = 장비 칸 아이템 + 입은 옷에 박힌 소마 (세트 952 = 소마로만 된 세트)
        /// </summary>
        static void AddSetLines(List<string> lines, int setId, int grade, SessionState who)
        {
            if (!ClientData.Data.Sets.TryGetValue(setId, out var set))
            {
                Debug.LogError($"[GhostX] 아이템 설명창: 세트 {setId} 가 sets.csv 에 없음 — 세트 줄을 못 그림");
                return;
            }
            var worn = new HashSet<int>();
            if (who != null)
                foreach (var it in who.Items.Values)
                {
                    if (it.Container != 1) continue;
                    worn.Add(it.ItemId);
                    if (NpcFnRules.IsCloth(it.ItemId)) { var e = who.Extras.Get(it.ItemUid); if (e != null && e.SomaItemId != 0) worn.Add(e.SomaItemId); }
                }
            int have = 0;
            foreach (var id in set.Items) if (worn.Contains(id)) have++;
            lines.Add(Colored($"{set.Name} ({have}/{set.Items.Length})", TipGray));
            foreach (var id in set.Items)
            {
                string n = ClientData.Data.Items.TryGetValue(id, out var md) ? md.Name : $"아이템 {id}";
                lines.Add(Colored(" " + n, worn.Contains(id) ? GradeColor(grade) : TipGray));
            }
            foreach (var b in set.Bonus)
            {
                var on = OptName(b.Kind);
                if (on == null) { Debug.LogError($"[GhostX] 아이템 설명창: 세트 {setId} 효과 옵션 종류 {b.Kind} 를 모름 — 줄을 못 그림"); continue; }
                lines.Add(Colored($"({b.Need})세트 : {on} +{b.Value}", have >= b.Need ? TipYellow : TipGray));
            }
        }

        // ------------------------------------------------------------------ 작은 도우미

        static void Border(VisualElement e, Color c)
        {
            e.style.borderTopWidth = 1; e.style.borderBottomWidth = 1; e.style.borderLeftWidth = 1; e.style.borderRightWidth = 1;
            e.style.borderTopColor = c; e.style.borderBottomColor = c; e.style.borderLeftColor = c; e.style.borderRightColor = c;
        }
    }

    /// <summary>
    /// 원작 아이템 설명창 tooltip.xml (ID_PARTITION_TOOLTIP 2100): yogeect_03 104,89~243,138 을 3×3 조각(모서리 16px)으로 늘린 틀,
    /// 이름 14px 흰색(TXT_NAME 9,9) + 설명 12px 줄 간격 15(HIS_INFO 9,30). 글꼴은 도현체(루트 상속), 화면 높이 1080 기준 배율.
    /// </summary>
    public sealed class ItemTip
    {
        const string Tex = "yogeect_03";
        const float Corner = 16f, MaxW = 260f;
        readonly VisualElement _root, _box;
        readonly Label _name, _info;

        public ItemTip(VisualElement root)
        {
            _root = root;
            _box = new VisualElement { name = "item-tip", pickingMode = PickingMode.Ignore };
            _box.style.position = Position.Absolute;
            _box.style.display = DisplayStyle.None;
            _box.style.transformOrigin = new TransformOrigin(0, 0, 0);
            root.Add(_box);
            // 3×3 조각 (원작 LEFTTOP·TOP·RIGHTTOP / LEFTBODY·BODY·RIGHTBODY / LEFTBOTTOM·BOTTOM·RIGHTBOTTOM)
            int[] xs = { 104, 120, 121, 226, 227, 243 }, ys = { 89, 105, 105, 121, 122, 138 };
            for (int r = 0; r < 3; r++)
                for (int c = 0; c < 3; c++)
                {
                    var piece = new VisualElement { pickingMode = PickingMode.Ignore };
                    piece.style.position = Position.Absolute;
                    var sp = HudArt.Crop(Tex, xs[c * 2], ys[r * 2], xs[c * 2 + 1], ys[r * 2 + 1]);
                    piece.style.backgroundImage = sp != null ? new StyleBackground(sp) : new StyleBackground(StyleKeyword.None);
                    piece.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
                    if (sp == null) piece.style.backgroundColor = new Color(0.02f, 0.02f, 0.03f, 0.92f);   // HudArt 가 Error 를 남김
                    if (c == 0) { piece.style.left = 0; piece.style.width = Corner; }
                    else if (c == 2) { piece.style.right = 0; piece.style.width = Corner; }
                    else { piece.style.left = Corner; piece.style.right = Corner; }
                    if (r == 0) { piece.style.top = 0; piece.style.height = Corner; }
                    else if (r == 2) { piece.style.bottom = 0; piece.style.height = Corner; }
                    else { piece.style.top = Corner; piece.style.bottom = Corner; }
                    _box.Add(piece);
                }
            _box.style.paddingLeft = 9; _box.style.paddingRight = 12; _box.style.paddingTop = 8; _box.style.paddingBottom = 10;
            _box.style.maxWidth = MaxW;
            _name = new Label { pickingMode = PickingMode.Ignore, enableRichText = true };   // 등급 색 이름 (원작 0x72311b — 피드백 16). 아이템 이름에 '<' 없음
            _name.style.fontSize = 14; _name.style.color = Color.white;
            _name.style.marginBottom = 4;
            GhostX.Client.UI.UiKit.Ellipsis(_name);   // 이름 = 한 줄, 설명창 폭(MaxW)을 넘치면 … (시드 "비류(GX-101W)" 등)
            _name.style.maxWidth = MaxW - 21;          // 안쪽 여백 9 + 12
            _box.Add(_name);
            _info = new Label { pickingMode = PickingMode.Ignore, enableRichText = true };   // 설명 줄 빨강(원작 [red] — 성별 · 레벨, 피드백 8)
            _info.style.fontSize = 12; _info.style.color = Color.white; _info.style.whiteSpace = WhiteSpace.Normal;
            _box.Add(_info);
            // UIBIG: 글자 · 배율이 커져 아래 칸 설명창이 화면 밑으로 나가지 않게 위로 올림
            _box.RegisterCallback<GeometryChangedEvent>(_ =>
            {
                float h = _root.layout.height;
                var wb = _box.worldBound;
                if (float.IsNaN(h) || h <= 0 || float.IsNaN(wb.height) || wb.yMax <= h - 4f) return;
                _box.style.top = Mathf.Max(4f, h - 4f - wb.height);
            });
        }

        // 아이템 설명 (ShowItem) — 서버에서 칸 옵션(ItemExtraCache)이 늦게 오면 그때 다시 그림
        ItemSlotInfo _item;
        SessionState _who;
        GhostX.Client.Net.ItemExtraCache _extras;
        string _extra;
        Rect _anchor;
        GhostX.Client.Net.ItemExtraCache.Entry _given;

        /// <summary>
        /// 아이템 설명창 = InventoryPanel.Describe (가방 · 장비 칸 · 퀵슬롯 · 상점 · 퀘스트 보상 칸 공용, 피드백 8 · 16 · 18).
        /// 칸(ItemUid)의 등급 · 노란 옵션 · 박힌 소마를 아직 안 받았으면 서버에 묻고, 답이 오면 이 창이 그 아이템을 보이는 동안 다시 그림. extra = 맨 아래 조작 안내
        /// </summary>
        public void ShowItem(ItemSlotInfo item, SessionState who, Rect anchor, string extra = null, GhostX.Client.Net.ItemExtraCache.Entry given = null)
        {
            if (item == null || item.ItemId == 0) { Hide(); return; }
            Unhook();
            _item = item; _who = who; _anchor = anchor; _extra = extra; _given = given;
            if (who != null) { _extras = who.Extras; _extras.Changed += OnExtras; }
            RenderItem();
        }

        void RenderItem()
        {
            var lines = InventoryPanel.Describe(_item, _who, _given);
            var nl = lines.IndexOf('\n');
            string title = nl >= 0 ? lines.Substring(0, nl) : lines, body = nl >= 0 ? lines.Substring(nl + 1) : "";
            if (!string.IsNullOrEmpty(_extra)) body = body.Length > 0 ? body + "\n" + _extra : _extra;
            Show(title, body, _anchor);
        }

        void OnExtras(long uid)
        {
            // 그 칸 또는 세트 줄에 쓰는 입은 옷의 박힌 소마가 왔을 때도 다시 그림
            if (_item != null && _box.style.display == DisplayStyle.Flex) RenderItem();
        }

        void Unhook()
        {
            if (_extras != null) _extras.Changed -= OnExtras;
            _extras = null; _item = null;
        }

        /// <summary>제목·설명을 anchor(패널 좌표 사각형) 오른쪽 위에 — 화면 밖이면 왼쪽으로</summary>
        public void ShowText(string title, string body, Rect anchor)
        {
            Unhook();
            Show(title, body, anchor);
        }

        void Show(string title, string body, Rect anchor)
        {
            _name.text = title ?? "";
            _info.text = body ?? "";
            _info.style.display = string.IsNullOrEmpty(body) ? DisplayStyle.None : DisplayStyle.Flex;
            float s = MapUiKit.HudScale(_root.layout.height > 0 ? _root.layout.height : 1080f);
            var ub = UibigSettings.S;   // UIBIG: 설명창도 팝업 창과 같은 배율 · 글자 + FontDelta (이름 14 · 설명 12 원작)
            if (ub.Enabled) s *= Mathf.Max(1f, ub.WindowScale);
            _name.style.fontSize = 14f + (ub.Enabled ? ub.FontDelta : 0f);
            _info.style.fontSize = 12f + (ub.Enabled ? ub.FontDelta : 0f);
            _box.style.scale = new Scale(new Vector3(s, s, 1f));
            float w = _root.layout.width;
            float x = anchor.xMax + 6f;
            if (!float.IsNaN(w) && x + MaxW * s > w) x = Mathf.Max(4f, anchor.xMin - MaxW * s - 6f);
            _box.style.left = x;
            _box.style.top = Mathf.Max(4f, anchor.yMin);
            _box.style.display = DisplayStyle.Flex;
            _box.BringToFront();
        }

        public void Hide() { Unhook(); _box.style.display = DisplayStyle.None; }
    }
}
