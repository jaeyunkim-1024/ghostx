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
    /// - 다른 NPC 용 탭(LVTAB·JEWELTAB)·[모두 교환]은 숨김.
    /// - **의류 상점 (사용자 결정 12-01, 피드백 #33 — 원작에 없던 기능, 원작 확인 없이 진행하라는 지시. 23-원작_UI_창.md §상점 의류)**: 품목에 의상(costume)이 있는 상점
    ///   (의류 상인 7 · 닌체 21 의 [상점] · [BP상점])이면 shop.xml 에 원래 있던 의류 탭 CLOTHTAB1~5(머리 · 상의 · 하의 · 장갑 · 신발) + 6번 자리 「전체」,
    ///   성별 동그라미 RADIO1·2(남 · 여, 글 그림 petbank_02) 를 켜고 이름 검색칸을 더함. 분류 = items.csv kind(1~5) · gender(1 남 · 2 여, 0 성별 없음),
    ///   정렬 = 착용 레벨 → 상점 값 → 원래 목록 순. 의상 칸을 고르면 입어보기 창(ShopCostumePreview)이 상점 왼쪽에 뜸.
    /// </summary>
    public sealed class ShopPanel
    {
        const string Xml = "shop.xml", DivideXml = "item_divide.xml";
        const int PerPage = 12;
        static readonly string[] Hidden =
        {
            "ID_SHOP_BTN_LVTAB1", "ID_SHOP_BTN_LVTAB2", "ID_SHOP_BTN_LVTAB3", "ID_SHOP_BTN_LVTAB4",
            "ID_SHOP_BTN_JEWELTAB1", "ID_SHOP_BTN_JEWELTAB2",
            "ID_SHOP_BTN_ALLEXCHANGE", "ID_SHOP_SPR_RADIOTXT", "ID_SHOP_SPR_OVER",
        };
        /// <summary>의류 상점에서만 켜는 원작 부품 (피드백 #33). 탭 1~5 = 원작 종류 kind 1~5, 탭 6 = 전체(원작 그림 글자 「소마」 위에 「전체」로 다시 씀)</summary>
        static readonly string[] ClothTabs =
        {
            "ID_SHOP_BTN_CLOTHTAB1", "ID_SHOP_BTN_CLOTHTAB2", "ID_SHOP_BTN_CLOTHTAB3", "ID_SHOP_BTN_CLOTHTAB4", "ID_SHOP_BTN_CLOTHTAB5", "ID_SHOP_BTN_CLOTHTAB6",
        };
        static readonly string[] ClothRadios = { "ID_SHOP_BTN_RADIO1", "ID_SHOP_BTN_RADIO2" };
        /// <summary>원작 칸 순서: 왼쪽 열 57·59·61·63·65·67, 오른쪽 열 58·60·…·68 → 왼쪽 위부터 오른쪽으로 (추정 — 원작 목록 두 개 LST_ITEM·LST_ITEM2)</summary>
        static readonly int[] Cells = { 57, 58, 59, 60, 61, 62, 63, 64, 65, 66, 67, 68 };

        readonly VisualElement _root, _layer, _divLayer;
        readonly OriginalPanel _p, _div;
        readonly List<VisualElement> _cells = new List<VisualElement>();
        readonly Label _money;

        NpcDef _npc;
        int _code;
        /// <summary>상점 전체 품목 (npc_shops.csv 줄 순서) · 지금 보이는 품목 (의류 상점 = 거른 뒤 정렬)</summary>
        List<ShopItemDef> _all = new List<ShopItemDef>();
        List<ShopItemDef> _items = new List<ShopItemDef>();
        int _page, _sel = -1;
        Func<(long Gold, long Bp)> _wallet;
        /// <summary>마우스 올림 설명창 (가방과 같은 원작 tooltip.xml — 피드백 8, 2026-11-30: 상점에서 레벨 제한 · 성별 등 설명이 없었음)</summary>
        readonly GhostX.Client.Town.ItemTip _tip;
        /// <summary>내 캐릭터 (설명창 레벨 · 성별 빨강 판정)</summary>
        public Func<GhostX.Client.Net.SessionState> Viewer;
        /// <summary>입어보기 창 (TownController 가 캐릭터 모델 · 의상 카탈로그로 만들어 넣음 — 피드백 #33). 없으면 입어보기 없음</summary>
        public ShopCostumePreview Preview;

        // ---- 의류 상점 (피드백 #33)
        bool _cloth;
        int _kind;      // 0 = 전체, 1~5 = 원작 종류 (머리 · 상의 · 하의 · 장갑 · 신발)
        int _gender;    // 0 = 남녀 모두, 1 = 남, 2 = 여 (items.csv gender 와 같은 값)
        string _query = "";
        TextField _search;
        Label _searchHint, _empty, _allCaption;
        VisualElement _radioText, _allPlate;
        bool _allOver, _searchWasFocused;
        float _scale = 1f;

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
                // 의류 상점: 정렬 기준(착용 레벨)이 보이게 칸 오른쪽 아래 「Lv N」 (피드백 #33)
                var lv = new Label { name = "lv", pickingMode = PickingMode.Ignore };
                lv.style.position = Position.Absolute; lv.style.right = 4; lv.style.top = 27;
                lv.style.fontSize = 11; lv.style.color = new Color(0.62f, 0.69f, 0.76f); lv.style.whiteSpace = WhiteSpace.NoWrap;
                lv.style.unityTextAlign = TextAnchor.MiddleRight;
                lv.style.display = DisplayStyle.None;
                cell.Add(lv);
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
            _p.OnClick("ID_SHOP_BTN_PREV", () => { GxAudio.Play("ui_btn_01"); _page = Mathf.Max(0, _page - 1); if (!_cloth) _sel = -1; Refresh(); });
            _p.OnClick("ID_SHOP_BTN_NEXT", () => { GxAudio.Play("ui_btn_01"); _page = Mathf.Min(Pages - 1, _page + 1); if (!_cloth) _sel = -1; Refresh(); });
            BuildCloth();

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
        bool IsBp => _all.Count > 0 && _all[0].Currency == ShopCurrency.Bp;

        void Relayout()
        {
            float w = _root.layout.width, h = _root.layout.height;
            if (float.IsNaN(w) || w <= 0 || h <= 0 || !_p.Loaded) return;
            float s = Mathf.Clamp(h / 1080f, 0.6f, 2f);   // 원작 HUD 창과 같은 배율
            _p.Layout(w, h, s);
            _scale = _p.EffectiveScale(s, h);   // 입어보기 창도 상점 창과 같은 배율 (UIBIG 창 배율 포함)
            if (_div.Loaded) _div.Layout(w, h, s);
        }

        // ------------------------------------------------------------------ 의류 상점 (피드백 #33, 사용자 결정 12-01)

        /// <summary>
        /// 의류 탭 · 성별 동그라미 · 검색칸 만들기. 탭 · 동그라미 = shop.xml 원작 단추(4상태 그림, 고른 것은 눌린 그림으로 둠 — OriginalPanel.SetHeld).
        /// 탭 6 의 원작 그림 글자는 「소마」(이 상점들엔 소마가 없음 — npc_shops.csv 7·21 = 의상 + 율패 kind 9) → 같은 테두리 안을 덮고 「전체」로 다시 씀.
        /// 성별 글 그림 = 원작 RADIOTXT 가 가리키는 petbank_02 857,456~926,482 의 아래 줄(「○ 남 ○ 여」, 위 줄은 HP/GP) — 원작 자리 258,400.
        /// 검색칸 = 원작 그림 없음 → 칸 아래 빈 띠(389~416)에 어두운 입력칸 (도감 검색칸 피드백 13 과 같은 모양)
        /// </summary>
        void BuildCloth()
        {
            for (int i = 0; i < ClothTabs.Length; i++)
            {
                int kind = i < 5 ? i + 1 : 0;
                if (_p.Get(ClothTabs[i]) == null) { Debug.LogError($"[GhostX] 상점 창에 원작 의류 탭 {ClothTabs[i]} 이 없음 (shop.xml)"); continue; }
                _p.OnClick(ClothTabs[i], () => { GxAudio.Play("ui_btn_01"); _kind = kind; DrawClothButtons(); ApplyFilter(); Refresh(); });
            }
            // 탭 6 = 「전체」: 원작 탭 테두리는 그대로, 안쪽(글자 자리)을 상점 바탕색 판으로 덮고 도현체 글자 — 상태색은 원작 탭 글자와 같게(보통 회색 · 올림 흰색 · 고름 청록)
            var t6 = _p.Get("ID_SHOP_BTN_CLOTHTAB6");
            if (t6 != null)
            {
                _allPlate = new VisualElement { pickingMode = PickingMode.Ignore };
                _allPlate.style.position = Position.Absolute;
                _allPlate.style.left = 3; _allPlate.style.right = 3; _allPlate.style.top = 3; _allPlate.style.bottom = 3;
                _allPlate.style.backgroundColor = new Color(0.05f, 0.07f, 0.1f, 1f);
                t6.Add(_allPlate);
                _allCaption = new Label("전체") { pickingMode = PickingMode.Ignore, enableRichText = false };
                _allCaption.style.position = Position.Absolute;
                _allCaption.style.left = 0; _allCaption.style.right = 0; _allCaption.style.top = 0; _allCaption.style.bottom = 0;
                _allCaption.style.unityTextAlign = TextAnchor.MiddleCenter;
                _allCaption.style.fontSize = 13;
                _allCaption.style.marginLeft = 0; _allCaption.style.marginRight = 0; _allCaption.style.marginTop = 0; _allCaption.style.marginBottom = 0;
                _allCaption.style.paddingLeft = 0; _allCaption.style.paddingRight = 0; _allCaption.style.paddingTop = 0; _allCaption.style.paddingBottom = 0;
                OriginalPanel.UibigOutline(_allCaption);
                t6.Add(_allCaption);
                t6.RegisterCallback<PointerEnterEvent>(_ => { _allOver = true; DrawClothButtons(); });
                t6.RegisterCallback<PointerLeaveEvent>(_ => { _allOver = false; DrawClothButtons(); });
            }
            // 성별: 누른 것을 다시 누르면 풀림 (= 남녀 모두)
            for (int i = 0; i < ClothRadios.Length; i++)
            {
                int g = i + 1;
                if (_p.Get(ClothRadios[i]) == null) { Debug.LogError($"[GhostX] 상점 창에 원작 성별 단추 {ClothRadios[i]} 이 없음 (shop.xml)"); continue; }
                _p.OnClick(ClothRadios[i], () => { GxAudio.Play("ui_btn_01"); _gender = _gender == g ? 0 : g; DrawClothButtons(); ApplyFilter(); Refresh(); });
            }
            _radioText = new VisualElement { pickingMode = PickingMode.Ignore };
            _radioText.style.position = Position.Absolute; _radioText.style.left = 258; _radioText.style.top = 400; _radioText.style.width = 69; _radioText.style.height = 13;
            var rt = HudArt.Crop("petbank_02", 857, 469, 926, 482);
            if (rt != null) { _radioText.style.backgroundImage = new StyleBackground(rt); _radioText.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100)); }
            else Debug.LogError("[GhostX] 상점 성별 글 그림(petbank_02 857,469~926,482)을 못 자름");
            _p.Root.Add(_radioText);
            foreach (var id in ClothRadios) _p.Get(id)?.BringToFront();   // 동그라미 단추가 글 그림 위

            // 이름 검색칸 — #48 (12-02): 높이 20 → 24 · 글자 13 → 14(도감 검색칸과 같은 크기), 빈 띠 389~416 안 392~416(가운데 404 — 성별 동그라미 가운데 405.5 와 1.5px),
            // 입력 글자 · 안내 글 모두 세로 가운데 · 같은 시작 x(안쪽 칸 왼쪽 여백 5)
            const float SearchPadL = 5f, SearchFont = 14f;
            _search = new TextField { maxLength = 16 };
            _search.style.position = Position.Absolute;
            _search.style.left = 24; _search.style.top = 392; _search.style.width = 228; _search.style.height = 24;
            _search.style.marginLeft = 0; _search.style.marginRight = 0; _search.style.marginTop = 0; _search.style.marginBottom = 0;
            _search.style.paddingLeft = 0; _search.style.paddingRight = 0; _search.style.paddingTop = 0; _search.style.paddingBottom = 0;
            _search.style.fontSize = SearchFont;
            var input = _search.Q(className: TextField.inputUssClassName);
            if (input == null) Debug.LogError("[GhostX] 상점 이름 검색칸의 안쪽 입력 칸(unity-text-input)을 못 찾음 → 검색칸 모양 · 안내 글이 안 맞음");
            else
            {
                input.style.backgroundColor = new Color(0.03f, 0.05f, 0.08f, 0.95f);
                input.style.color = Color.white;
                var edge = new Color(0.3f, 0.36f, 0.42f, 1f);
                input.style.borderTopColor = edge; input.style.borderBottomColor = edge; input.style.borderLeftColor = edge; input.style.borderRightColor = edge;
                input.style.marginLeft = 0; input.style.marginRight = 0; input.style.marginTop = 0; input.style.marginBottom = 0;
                input.style.paddingTop = 0; input.style.paddingBottom = 0; input.style.paddingLeft = SearchPadL; input.style.paddingRight = 4;
                input.style.flexGrow = 1;
                input.style.justifyContent = Justify.Center;
                input.style.unityTextAlign = TextAnchor.MiddleLeft;
                // 안쪽 글자 요소도 칸 높이를 채우고 가운데 정렬 (기본은 글자 높이만 차지해 위에 붙음)
                var inner = input.Q<TextElement>();
                if (inner != null)
                {
                    inner.style.flexGrow = 1;
                    inner.style.marginLeft = 0; inner.style.marginRight = 0; inner.style.marginTop = 0; inner.style.marginBottom = 0;
                    inner.style.paddingLeft = 0; inner.style.paddingRight = 0; inner.style.paddingTop = 0; inner.style.paddingBottom = 0;
                    inner.style.unityTextAlign = TextAnchor.MiddleLeft;
                }
            }
            // 안내 글: 입력 칸 안(테두리 안쪽 기준)에 두고 입력 글자와 같은 시작 x · 크기 · 세로 가운데
            _searchHint = new Label("이름 검색") { pickingMode = PickingMode.Ignore };
            _searchHint.style.position = Position.Absolute;
            _searchHint.style.left = SearchPadL; _searchHint.style.right = 0; _searchHint.style.top = 0; _searchHint.style.bottom = 0;
            _searchHint.style.marginLeft = 0; _searchHint.style.marginRight = 0; _searchHint.style.marginTop = 0; _searchHint.style.marginBottom = 0;
            _searchHint.style.paddingLeft = 0; _searchHint.style.paddingRight = 0; _searchHint.style.paddingTop = 0; _searchHint.style.paddingBottom = 0;
            _searchHint.style.unityTextAlign = TextAnchor.MiddleLeft;
            _searchHint.style.fontSize = SearchFont; _searchHint.style.color = new Color(0.55f, 0.6f, 0.66f);
            (input ?? _search).Add(_searchHint);
            _search.RegisterValueChangedCallback(e =>
            {
                _query = (e.newValue ?? "").Trim();
                _searchHint.style.display = string.IsNullOrEmpty(e.newValue) ? DisplayStyle.Flex : DisplayStyle.None;
                ApplyFilter();
                Refresh();
            });
            _p.Root.Add(_search);

            // 결과 없음 (칸 자리 가운데)
            _empty = new Label("조건에 맞는 품목이 없습니다.") { pickingMode = PickingMode.Ignore };
            _empty.style.position = Position.Absolute; _empty.style.left = 23; _empty.style.top = 220; _empty.style.width = 308;
            _empty.style.fontSize = 14; _empty.style.color = new Color(0.75f, 0.8f, 0.86f);
            _empty.style.unityTextAlign = TextAnchor.MiddleCenter;
            OriginalPanel.UibigOutline(_empty);
            _p.Root.Add(_empty);
            ShowCloth(false);
        }

        void ShowCloth(bool on)
        {
            foreach (var id in ClothTabs) _p.Show(id, on);
            foreach (var id in ClothRadios) _p.Show(id, on);
            if (_radioText != null) _radioText.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            if (_search != null) _search.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            if (_empty != null) _empty.style.display = DisplayStyle.None;
            foreach (var c in _cells) { var lv = c.Q<Label>("lv"); if (lv != null) lv.style.display = on ? DisplayStyle.Flex : DisplayStyle.None; }
        }

        void DrawClothButtons()
        {
            for (int i = 0; i < ClothTabs.Length; i++) _p.SetHeld(ClothTabs[i], (i < 5 ? i + 1 : 0) == _kind);
            for (int i = 0; i < ClothRadios.Length; i++) _p.SetHeld(ClothRadios[i], i + 1 == _gender);
            if (_allCaption != null)
                _allCaption.style.color = _kind == 0 ? new Color(0f, 1f, 1f) : _allOver ? Color.white : new Color(0.78f, 0.79f, 0.8f);
        }

        /// <summary>의류 상점: 탭(kind) · 성별 · 이름 검색으로 거르고 착용 레벨 → 값 → 원래 순서로 정렬. 고른 품목은 남아 있으면 유지</summary>
        void ApplyFilter()
        {
            var prev = _sel >= 0 && _sel < _items.Count ? _items[_sel] : null;
            if (!_cloth) _items = _all;
            else
            {
                var items = ClientData.Data.Items;
                var keep = new List<(ShopItemDef It, int Level, int Order)>();
                for (int i = 0; i < _all.Count; i++)
                {
                    var it = _all[i];
                    items.TryGetValue(it.ItemId, out var d);   // Open 에서 아이템 표에 없는 품목은 이미 뺐음
                    if (_kind > 0 && (d == null || d.Type != ItemType.Costume || d.Kind != _kind)) continue;
                    if (_gender > 0 && d != null && d.Gender != 0 && d.Gender != _gender) continue;
                    if (_query.Length > 0 && (d == null || d.Name.IndexOf(_query, StringComparison.OrdinalIgnoreCase) < 0)) continue;
                    keep.Add((it, d != null ? d.Level : 0, i));
                }
                keep.Sort((a, b) =>
                {
                    int c = a.Level.CompareTo(b.Level);
                    if (c == 0) c = a.It.Price.CompareTo(b.It.Price);
                    return c != 0 ? c : a.Order.CompareTo(b.Order);
                });
                _items = new List<ShopItemDef>(keep.Count);
                foreach (var k in keep) _items.Add(k.It);
            }
            _sel = prev != null ? _items.IndexOf(prev) : -1;
            _page = 0;
        }

        /// <summary>검색칸(안쪽 글자 칸 포함)에 포커스 — #48: == 비교는 Unity 6 에서 입력 중에도 false 라 게임 키 · Enter 채팅이 같이 반응했음</summary>
        bool SearchFocused => UiKit.HasFocusWithin(_search);

        void UpdatePreview()
        {
            if (Preview == null) return;
            if (!_cloth || _sel < 0 || _sel >= _items.Count) { Preview.Hide(); return; }
            ClientData.Data.Items.TryGetValue(_items[_sel].ItemId, out var def);
            Preview.Show(def, Viewer?.Invoke());   // 의상이 아니면(율패 등) 숨김
            FollowPreview();
        }

        void FollowPreview()
        {
            if (Preview == null || !Preview.Visible) return;
            var back = _p.Get("ID_SHOP_SPR_BACK");
            if (back != null) Preview.Follow(back.worldBound, _scale);
        }

        // ------------------------------------------------------------------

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
            _npc = npc; _code = dlg.Code; _all = list; _page = 0; _sel = -1;
            // 의류 상점 = 품목에 의상이 하나라도 있음 (피드백 #33)
            _cloth = list.Exists(x => ClientData.Data.Items.TryGetValue(x.ItemId, out var d) && d.Type == ItemType.Costume);
            _kind = 0; _gender = 0; _query = ""; _allOver = false;
            if (_search != null) { _search.SetValueWithoutNotify(""); _searchHint.style.display = DisplayStyle.Flex; _search.Blur(); }
            ShowCloth(_cloth);
            if (_cloth) DrawClothButtons();
            ApplyFilter();
            Preview?.Hide();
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
            _search?.Blur();
            Preview?.Hide();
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
                var icon = cell.Q("icon"); var name = cell.Q<Label>("name"); var price = cell.Q<Label>("price"); var lv = cell.Q<Label>("lv");
                if (k >= _items.Count) { cell.style.display = DisplayStyle.None; continue; }
                cell.style.display = DisplayStyle.Flex;
                var it = _items[k];
                // QA #44: 아이콘은 가방과 같은 한 곳(InventoryPanel.ItemIcon — 리메이크 id → 출처 → 원작 칸, 요괴병기 = 초상)으로. 없으면 ItemIcon 이 Error 한 번
                var sp = GhostX.Client.Town.InventoryPanel.ItemIcon(it.ItemId);
                icon.style.backgroundImage = sp != null ? new StyleBackground(sp) : new StyleBackground(StyleKeyword.None);
                bool has = ClientData.Data.Items.TryGetValue(it.ItemId, out var def);
                name.text = has ? def.Name : it.ItemId.ToString();
                price.text = it.Currency == ShopCurrency.Bp ? $"{it.Price:N0} BP" : GhostX.Client.Town.InventoryPanel.Won(it.Price);
                if (lv != null) lv.text = _cloth && has && def.Level > 0 ? $"Lv {def.Level}" : "";
                bool sel = k == _sel;
                cell.style.backgroundColor = sel ? new Color(0.1f, 0.45f, 0.5f, 0.5f) : new Color(0, 0, 0, 0);
            }
            if (_empty != null) _empty.style.display = _cloth && _items.Count == 0 ? DisplayStyle.Flex : DisplayStyle.None;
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
            if (_cloth && Preview != null && Preview.Visible != (_sel >= 0)) UpdatePreview();   // 거르기로 고른 품목이 빠지면 입어보기도 닫음
        }

        /// <summary>상점 칸 설명창 = 가방과 같은 내용(InventoryPanel.Describe) + 값</summary>
        void ShowTip(int cellIndex, VisualElement cell)
        {
            int k = _page * PerPage + cellIndex;
            if (_tip == null || k >= _items.Count) { _tip?.Hide(); return; }
            var it = _items[k];
            _tip.ShowItem(new ItemSlotInfo { ItemId = it.ItemId, Count = 1 }, Viewer?.Invoke(), cell.worldBound);
        }

        void Select(int cellIndex)
        {
            int k = _page * PerPage + cellIndex;
            if (k >= _items.Count) return;
            GxAudio.Play("ui_btn_01");
            _sel = k;
            if (_cloth) UpdatePreview();   // 입어보기 (피드백 #33)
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

        /// <summary>ESC = 검색 입력 끝 → 개수 창 → 상점 닫기 (추정). 개수 창에서 Enter = 확인, 검색칸에서 Enter = 입력 끝</summary>
        public void Tick()
        {
            if (!Visible) return;
            FollowPreview();   // 상점 창을 끌어 옮기면 입어보기 창도 따라감
            var kb = Keyboard.current;
            bool searching = SearchFocused || _searchWasFocused;   // 같은 프레임에 UI 쪽이 먼저 포커스를 풀었어도 ESC 한 번은 입력 끝으로만
            _searchWasFocused = SearchFocused;
            if (kb == null) return;
            bool enter = kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame;
            if (searching && (kb.escapeKey.wasPressedThisFrame || enter)) { _search.Blur(); _searchWasFocused = false; return; }
            if (kb.escapeKey.wasPressedThisFrame) { if (DivideOpen) HideDivide(); else Close(); }
            else if (DivideOpen && enter) ConfirmCount();
        }

        /// <summary>개수 입력 · 검색칸 입력 중이면 이동·채팅 키를 막아야 함 (TownHud.TypingSources)</summary>
        /// 검색칸 · 개수 창에서 Enter 로 막 끝낸 프레임 + 다음 프레임도 입력 중으로 봄 — 그 Enter 로 채팅 입력이 열리지 않게 (#48 · #49, 소셜 입력칸과 같은 처리)
        public bool Typing
        {
            get
            {
                bool t = DivideOpen || SearchFocused;
                if (t) _typingFrame = Time.frameCount;
                return t || Time.frameCount <= _typingFrame + 1;
            }
        }
        int _typingFrame = -10;
    }
}
