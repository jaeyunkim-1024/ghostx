using System;
using System.Collections.Generic;
using System.Linq;
using GhostX.Client.Audio;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// 마켓 창 4개 (원작 market.xml 100000 · market_buy 112000 · market_sell 110000 · market_mypage 111100, 26-거래_친구_마켓_크루.md §6).
    /// - 목록(market): 한 쪽 5줄(아이콘 · 이름 · 판매자 · 개당 가격 · [구입]) · 가격 머리 단추 = 정렬 · 쪽 [이전]·[다음] · 아이템 이름 검색 [찾기] · 소지금 ·
    ///   아래 내 판매 칸 5개(판매대기 · 판매중 그림 — market_01 721,0 줄 58px 3칸) · [판매 설정] → 판매 현황 창 · [나가기].
    ///   필터 드롭다운 5개(종류 · 성별 · 레벨 · 등급)는 원작 분류 목록이 서버 자료라 없음 → 숨김 (§8 결정 필요). 특혜(프리미엄) 칸·단추는 캐쉬라 숨김.
    /// - 판매 현황(mypage): "%s님의 판매현황"(s_00270) · 10칸(판매 칸 수 넘는 칸은 잠김 LOCK) · 판매수익 s_00348 · [판매등록] · [판매취소] · [인출].
    ///   가방 칸을 이 창(또는 목록 창 아래 판매 칸)에 끌어다 놓으면 올리기(원작 9712 push — 끌어 놓기는 추정).
    /// - 판매(sell): 판매대기 칸 [판매등록] → 개당 값 입력 [입력] → "판매 시작 시 5% 수수료가 차감" (s_00346) → [판매시작] 물음 s_00279.
    /// - 구입(buy): 판매개수 · 살 개수 ▲▼(s_00350 "구입: %d개") · 합계(빨강) · 보유금 · "이 아이템을 사시겠습니까?" → 나눠 사기.
    /// 창 자리: 원작 partition 은 모두 가상 화면 왼위(−510,−382) 기준이라 겹침 → 현황 창은 목록 창 오른쪽, 구입·판매 창은 가운데 (추정, 원작 클라 코드가 옮기는 자리 미확인).
    /// </summary>
    public sealed class MarketPanel
    {
        const string MainXml = "market.xml", BuyXml = "market_buy.xml", SellXml = "market_sell.xml", MineXml = "market_mypage.xml";
        const int Rows = SocialRules.MarketPageSize, MySellCells = 5, MineCells = 10;

        readonly VisualElement _root, _layer;
        readonly SocialMsgBox _box;
        readonly OriginalPanel _main, _buy, _sell, _mine;

        S2C_MarketList _list = new S2C_MarketList();
        S2C_MarketMine _st = new S2C_MarketMine { Slots = SocialRules.MarketSlots, FeePercent = SocialRules.MarketFeePercent };
        string _query = "";
        int _page;
        byte _sort;
        long _selMine;
        MarketEntryInfo _buyEntry;
        int _buyCount = 1;
        MarketEntryInfo _sellEntry;
        long _sellPrice;

        /// <summary>(검색어, 쪽, 정렬)</summary>
        public Action<string, int, byte> OnSearch;
        public Action OnMine, OnWithdraw;
        public Action<long, int> OnPush;
        public Action<long, long> OnSell;
        public Action<long> OnPop;
        /// <summary>(판매 번호, 개수, 본 개당 값)</summary>
        public Action<long, int, long> OnBuy;
        public Func<long> Gold = () => 0;
        public string MyName = "";

        public bool Visible => _layer.style.display == DisplayStyle.Flex;
        public bool Typing => Visible && SocialKit.AnyFocused(_layer);

        static readonly string[] MainHide = BuildMainHide();

        static string[] BuildMainHide()
        {
            var l = new List<string> { "ID_MARKET_BTN_FIND1", "ID_MARKET_SPR_DROPOVER", "ID_MARKET_BTN_FILTERBTSEARCH", "ID_MARKET_SPR_DROPTOPSC", "ID_MARKET_SPR_DROPMDSC", "ID_MARKET_SPR_DROPBTSC" };
            for (int i = 1; i <= 5; i++)
            {
                l.Add($"ID_MARKET_SPR_PREMIUM{i}"); l.Add($"ID_MARKET_BTN_PMBUY{i}");
                l.Add($"ID_MARKET_SPR_FILTER{i}"); l.Add($"ID_MARKET_BTN_FILTERBT{i}"); l.Add($"ID_MARKET_TXT_FILTER{i}");
                l.Add($"ID_MARKET_SPR_DROPTOP{i}"); l.Add($"ID_MARKET_SPR_DROPMD{i}"); l.Add($"ID_MARKET_SPR_DROPBT{i}");
                l.Add($"ID_MARKET_SPR_LISTBORDER_LOVR{i}"); l.Add($"ID_MARKET_SPR_LISTBORDER_MOVR{i}"); l.Add($"ID_MARKET_SPR_LISTBORDER_ROVR{i}");
            }
            return l.ToArray();
        }

        public MarketPanel(VisualElement root, SocialMsgBox box)
        {
            _root = root; _box = box;
            _layer = SocialKit.Layer(root, "market");
            _main = new OriginalPanel(_layer, MainXml, MainHide);
            _mine = new OriginalPanel(_layer, MineXml);
            _sell = new OriginalPanel(_layer, SellXml, new[] { "ID_MARKETSELL_SPR_NORMAL", "ID_MARKETSELL_SPR_PRIMIUM", "ID_MARKETSELL_SPR_PRIMIUM_OVER", "ID_MARKETSELL_SPR_VIP", "ID_MARKETSELL_TXT_NOTICE2" });
            _buy = new OriginalPanel(_layer, BuyXml);
            foreach (var p in new[] { _main, _mine, _sell, _buy })
                if (!p.Loaded) Debug.LogError($"[GhostX] 원작 마켓 창({p.Name}) 없음 → python -I tools/ui/import_hud_assets.py");
            if (!_main.Loaded) return;
            // 겹치는 창 자리 (추정 — 클래스 설명)
            _mine.OverridePt(new Vector2(-510 + 680, -382 + 20));
            _buy.OverridePt(new Vector2(-130, -180));
            _sell.OverridePt(new Vector2(-160, -155));
            foreach (var p in new[] { _mine, _sell, _buy }) { Back(p); p.Root.style.display = DisplayStyle.None; }
            Back(_main);
            BuildMain(); BuildMine(); BuildSell(); BuildBuy();
            SocialKit.AutoLayout(root, () => new[] { _main, _mine, _sell, _buy });
        }

        /// <summary>창 바탕(MOVEHANDLE 칸)이 클릭을 받아 뒤 월드로 새지 않게</summary>
        static void Back(OriginalPanel p)
        {
            foreach (var id in new[] { "ID_MARKET_SPR_MOVEHANDLE", "ID_MARKETBUY_SPR_MOVEHANDLE", "ID_MARKETSELL_SPR_MOVEHANDLE", "ID_MARKETMYPG_SPR_MOVEHANDLE" })
            {
                var e = p.Get(id);
                if (e != null) { e.pickingMode = PickingMode.Position; e.SendToBack(); }
            }
        }

        static void Show(OriginalPanel p, bool on) { if (p != null && p.Loaded) { p.Root.style.display = on ? DisplayStyle.Flex : DisplayStyle.None; if (on) p.Root.BringToFront(); } }
        static bool Shown(OriginalPanel p) => p != null && p.Loaded && p.Root.style.display == DisplayStyle.Flex;

        /// <summary>판매 상태 그림 (market_01 721,0~895,23 = 판매대기 · 판매중 · 시간초과 3칸 58px)</summary>
        static Sprite StateSprite(int k) => HudArt.Crop(HudArt.Key("market_01.png"), 721 + 58 * k, 0, 721 + 58 * (k + 1), 23);

        // ------------------------------------------------------------------ 목록 창

        void BuildMain()
        {
            _main.SetText("ID_MARKET_TXT_FILTERSEARCH", "아이템 이름");
            for (int i = 1; i <= Rows; i++)
            {
                int row = i - 1;
                _main.OnClick($"ID_MARKET_BTN_BUY{i}", () => OpenBuy(row));
                SocialKit.PaintItem(_main.Get($"ID_MARKET_SPR_LISTITEM{i}"), 0, 0);
                // 줄 위에 올리면 원작 OVR 테두리
                var m = _main.Get($"ID_MARKET_SPR_LISTBORDER_M{i}");
                if (m != null)
                {
                    m.pickingMode = PickingMode.Position;
                    int ii = i;
                    m.RegisterCallback<PointerEnterEvent>(_ => Hover(ii, true));
                    m.RegisterCallback<PointerLeaveEvent>(_ => Hover(ii, false));
                    m.RegisterCallback<PointerDownEvent>(e => { if (e.button == 0 && e.clickCount >= 2) OpenBuy(row); });
                }
            }
            for (int k = 1; k <= MySellCells; k++)
            {
                SocialKit.PaintItem(_main.Get($"ID_MARKET_SPR_MYSELLITEM{k}"), 0, 0);
                _main.OnClick($"ID_MARKET_SPR_SELLROUND{k}", OpenMine);
            }
            _main.OnClick("ID_MARKET_BTN_TITLE_PRICE", () => { GxAudio.Play("ui_btn_01"); _sort = (byte)((_sort + 1) % 3); _page = 0; Search(); });
            _main.OnClick("ID_MARKET_BTN_PREVPAGE", () => { if (_page > 0) { GxAudio.Play("ui_btn_01"); _page--; Search(); } });
            _main.OnClick("ID_MARKET_BTN_NEXTPAGE", () => { if (_page + 1 < Pages) { GxAudio.Play("ui_btn_01"); _page++; Search(); } });
            _main.OnClick("ID_MARKET_BTN_PREVMYSELL", () => { });   // 판매 칸 3 → 한 쪽뿐
            _main.OnClick("ID_MARKET_BTN_NEXTMYSELL", () => { });
            _main.SetDim("ID_MARKET_BTN_PREVMYSELL", true); _main.SetDim("ID_MARKET_BTN_NEXTMYSELL", true);
            _main.OnClick("ID_MARKET_BTN_FIND2", () => { GxAudio.Play("ui_btn_01"); FindNow(); });
            var edt = _main.Get<TextField>("ID_MARKET_EDT_SEARCH");
            if (edt != null)
            {
                edt.maxLength = 20;
                edt.RegisterCallback<KeyDownEvent>(e => { if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) { FindNow(); e.StopPropagation(); } });
            }
            _main.OnClick("ID_MARKET_BTN_SELL", () => { GxAudio.Play("ui_btn_01"); OpenMine(); });
            _main.OnClick("ID_MARKET_BTN_QUIT", () => { GxAudio.Play("ui_btn_01"); Close(); });
            _main.OnClick("ID_MARKET_BTN_CLOSEX", () => { GxAudio.Play("ui_btn_01"); Close(); });
        }

        void Hover(int i, bool on)
        {
            bool has = _list.Entries.Count >= i;
            foreach (var s in new[] { "LOVR", "MOVR", "ROVR" }) _main.Show($"ID_MARKET_SPR_LISTBORDER_{s}{i}", on && has);
        }

        int Pages => Math.Max(1, (_list.Total + Rows - 1) / Rows);

        void FindNow()
        {
            _query = _main.Get<TextField>("ID_MARKET_EDT_SEARCH")?.value?.Trim() ?? "";
            _page = 0;
            _searchAsked = true;
            Search();
        }

        bool _searchAsked;

        void Search() => OnSearch?.Invoke(_query, _page, _sort);

        public void Open()
        {
            if (!_main.Loaded) return;
            _layer.style.display = DisplayStyle.Flex;
            _layer.BringToFront();
            Show(_buy, false); Show(_sell, false); Show(_mine, false);
            _query = ""; _page = 0; _sort = 0;
            _main.Get<TextField>("ID_MARKET_EDT_SEARCH")?.SetValueWithoutNotify("");
            RefreshMoney();
            Search();
            OnMine?.Invoke();
        }

        public void Close()
        {
            _layer.style.display = DisplayStyle.None;
            Show(_buy, false); Show(_sell, false); Show(_mine, false);
        }

        public void SetList(S2C_MarketList l)
        {
            _list = l ?? new S2C_MarketList();
            _page = _list.Page;
            if (!_main.Loaded) return;
            for (int i = 1; i <= Rows; i++)
            {
                var e = i <= _list.Entries.Count ? _list.Entries[i - 1] : null;
                SocialKit.PaintItem(_main.Get($"ID_MARKET_SPR_LISTITEM{i}"), e?.ItemId ?? 0, e?.Count ?? 0);
                _main.SetText($"ID_MARKET_TXT_LISTITEMNUM{i}", e != null && e.Count > 1 ? e.Count.ToString() : "");
                _main.SetTextEllipsis($"ID_MARKET_TXT_ITEMNAME{i}1", e != null ? ItemLine(e) : "");
                _main.SetText($"ID_MARKET_TXT_ITEMNAME{i}2", e != null ? $"판매개수 : {e.Count}개" : "");
                _main.SetText($"ID_MARKET_TXT_SELLER{i}", e?.SellerName ?? "");
                _main.SetText($"ID_MARKET_TXT_PRICE{i}", e != null ? SocialKit.Won(e.Price) : "");
                _main.Show($"ID_MARKET_BTN_BUY{i}", e != null);
                _main.Show($"ID_MARKET_SPR_OUTLINE{i}", e != null);
                Hover(i, false);
            }
            _main.SetText("ID_MARKET_TXT_PAGENUM", $"{_page + 1} / {Pages}");
            _main.SetDim("ID_MARKET_BTN_PREVPAGE", _page <= 0);
            _main.SetDim("ID_MARKET_BTN_NEXTPAGE", _page + 1 >= Pages);
            RefreshMoney();
            if (_searchAsked && _list.Total == 0 && _query.Length > 0) _box.Tell("검색된 아이템이 없습니다.");   // s_01354
            _searchAsked = false;
        }

        static string ItemLine(MarketEntryInfo e) => SocialKit.ItemName(e.ItemId) + (e.Enhance > 0 ? $" +{e.Enhance}" : "");

        public void RefreshMoney()
        {
            if (_main.Loaded) _main.SetText("ID_MARKET_TXT_MYMONEY", $"소지금 : {SocialKit.Won(Gold())}");
            if (Shown(_buy)) RefreshBuy();
        }

        // ------------------------------------------------------------------ 판매 현황 창

        void BuildMine()
        {
            if (!_mine.Loaded) return;
            _mine.Show("ID_MARKETMYPG_SPR_MSSEL", false);
            for (int k = 1; k <= MineCells; k++)
            {
                int idx = k - 1;
                var cell = _mine.Get($"ID_MARKETMYPG_SPR_ITEM{k}");
                SocialKit.PaintItem(cell, 0, 0);
                if (cell == null) continue;
                cell.pickingMode = PickingMode.Position;
                cell.RegisterCallback<PointerDownEvent>(e =>
                {
                    if (e.button != 0) return;
                    e.StopPropagation();
                    var en = idx < _st.Entries.Count ? _st.Entries[idx] : null;
                    if (en == null) return;
                    GxAudio.Play("ui_btn_01");
                    _selMine = en.ListingId;
                    RefreshMine();
                    if (e.clickCount >= 2 && !en.Selling) OpenSell(en);
                });
            }
            _mine.OnClick("ID_MARKETMYPG_BTN_CLOSE", () => { GxAudio.Play("ui_btn_01"); Show(_mine, false); Show(_sell, false); });
            _mine.OnClick("ID_MARKETMYPG_BTN_PUSHITEM", () =>
            {
                GxAudio.Play("ui_btn_01");
                var en = _st.Entries.FirstOrDefault(x => x.ListingId == _selMine);
                if (en == null) { _box.Tell("판매할 아이템을 선택해주세요.\n(가방의 아이템을 이 창에 끌어다 놓으면 판매 칸에 올라갑니다)"); return; }   // 리메이크 안내 (원작 문구 없음)
                if (en.Selling) { _box.Tell("이미 판매중인 아이템입니다."); return; }   // 리메이크 안내
                OpenSell(en);
            });
            _mine.OnClick("ID_MARKETMYPG_BTN_CANCEL", () =>
            {
                GxAudio.Play("ui_btn_01");
                var en = _st.Entries.FirstOrDefault(x => x.ListingId == _selMine);
                if (en == null) { _box.Tell("판매를 취소할 아이템을 선택해주세요."); return; }   // 리메이크 안내
                OnPop?.Invoke(en.ListingId);
            });
            _mine.OnClick("ID_MARKETMYPG_BTN_WITHDRAW", () => { GxAudio.Play("ui_btn_01"); OnWithdraw?.Invoke(); });
        }

        void OpenMine()
        {
            if (!_mine.Loaded) return;
            if (!_st.Contracted) { _box.Tell("마켓 시스템과 계약한 뒤 판매할 수 있습니다.\n(마켓 NPC [마켓등록])"); return; }   // 리메이크 안내 — 원작 계약 물음은 NPC [마켓등록] (s_02022)
            Show(_mine, true);
            RefreshMine();
            OnMine?.Invoke();
        }

        public void SetMine(S2C_MarketMine m)
        {
            _st = m ?? new S2C_MarketMine();
            if (_selMine != 0 && !_st.Entries.Any(x => x.ListingId == _selMine)) _selMine = 0;
            if (_sellEntry != null && !_st.Entries.Any(x => x.ListingId == _sellEntry.ListingId && !x.Selling)) Show(_sell, false);
            RefreshMine();
        }

        void RefreshMine()
        {
            int slots = Math.Max(0, _st.Slots);
            if (_main.Loaded)
                for (int k = 1; k <= MySellCells; k++)
                {
                    var en = k <= _st.Entries.Count ? _st.Entries[k - 1] : null;
                    SocialKit.PaintItem(_main.Get($"ID_MARKET_SPR_MYSELLITEM{k}"), en?.ItemId ?? 0, en?.Count ?? 0);
                    _main.SetText($"ID_MARKET_TXT_ITEMNUM{k}", en != null && en.Count > 1 ? en.Count.ToString() : "");
                    _main.Show($"ID_MARKET_SPR_CLOSESLOT{k}", k > slots);
                    _main.Show($"ID_MARKET_SPR_SELLSTATE{k}", en != null);
                    if (en != null) _main.SetSprite($"ID_MARKET_SPR_SELLSTATE{k}", StateSprite(en.Selling ? 1 : 0));
                }
            if (!_mine.Loaded) return;
            _mine.SetText("ID_MARKETMYPG_TXT_TITLE", $"{MyName}님의 판매현황");   // s_00270
            _mine.SetText("ID_MARKETMYPG_TXT_GAINS", _st.Gains > 0 ? $"판매수익: {SocialKit.Won(_st.Gains)}" : "판매수익: 0원");   // s_00348 · s_00271
            var sel = _mine.Get("ID_MARKETMYPG_SPR_MSSEL");
            bool anySel = false;
            for (int k = 1; k <= MineCells; k++)
            {
                var en = k <= _st.Entries.Count ? _st.Entries[k - 1] : null;
                SocialKit.PaintItem(_mine.Get($"ID_MARKETMYPG_SPR_ITEM{k}"), en?.ItemId ?? 0, en?.Count ?? 0);
                _mine.SetText($"ID_MARKETMYPG_TXT_ITEMNUM{k}", en != null && en.Count > 1 ? en.Count.ToString() : "");
                _mine.Show($"ID_MARKETMYPG_SPR_LOCK{k}", k > slots);
                _mine.Show($"ID_MARKETMYPG_SPR_STATE{k}", en != null);
                if (en != null) _mine.SetSprite($"ID_MARKETMYPG_SPR_STATE{k}", StateSprite(en.Selling ? 1 : 0));
                if (en != null && en.ListingId == _selMine && sel != null)
                {
                    // 원작 고른 칸 틀 MSSEL (xml 은 창 밖 325,66 에 둔 견본) → 고른 칸 자리로
                    var lk = _mine.Get($"ID_MARKETMYPG_SPR_LOCK{k}");
                    if (lk != null) { sel.style.left = lk.style.left; sel.style.top = lk.style.top; }
                    anySel = true;
                }
            }
            if (sel != null) { sel.style.display = anySel ? DisplayStyle.Flex : DisplayStyle.None; sel.BringToFront(); }
        }

        /// <summary>가방 칸을 판매 현황 창 · 목록 창 아래 판매 칸에 놓음 → 올리기 (묶음째). 아니면 false</summary>
        public bool TryDrop(long uid, int count, Vector2 pos)
        {
            if (!Visible) return false;
            bool onMine = Shown(_mine) && SocialKit.Over(_mine.Get("ID_MARKETMYPG_SPR_MOVEHANDLE"), pos);
            bool onSlots = false;
            if (_main.Loaded)
                for (int k = 1; k <= MySellCells && !onSlots; k++) onSlots = SocialKit.Over(_main.Get($"ID_MARKET_SPR_SELLROUND{k}"), pos);
            if (!onMine && !onSlots) return false;
            if (!_st.Contracted) { _box.Tell("마켓 시스템과 계약한 뒤 판매할 수 있습니다.\n(마켓 NPC [마켓등록])"); return true; }
            GxAudio.Play("ui_btn_01");
            OnPush?.Invoke(uid, count);
            return true;
        }

        // ------------------------------------------------------------------ 판매 창

        void BuildSell()
        {
            if (!_sell.Loaded) return;
            _sell.Show("ID_MARKETSELL_SPR_NORMAL_OVER", true);
            SocialKit.PaintItem(_sell.Get("ID_MARKETSELL_SPR_ITEM"), 0, 0);
            var money = _sell.Get<TextField>("ID_MARKETSELL_EDT_MONEY");
            if (money != null)
            {
                money.maxLength = 11;
                money.RegisterCallback<KeyDownEvent>(e => { if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) { EnterPrice(); e.StopPropagation(); } });
            }
            _sell.OnClick("ID_MARKETSELL_BTN_MONEY", () => { GxAudio.Play("ui_btn_01"); EnterPrice(); });
            _sell.OnClick("ID_MARKETSELL_BTN_SELL", () =>
            {
                GxAudio.Play("ui_btn_01");
                if (_sellEntry == null) return;
                if (_sellPrice <= 0) { _box.Tell("금액 입력을 완료한 후에 판매시작해주세요."); return; }   // s_00276
                var e = _sellEntry; long price = _sellPrice;
                long fee = SocialRules.MarketFee(price, e.Count);
                _box.Ask($"판매를 시작합니다.\n{_st.FeePercent}% 수수료를 차감합니다: {SocialKit.Won(fee)}\n\n차감된 수수료는 돌려주지 않습니다.",   // s_00279
                    yes => { if (yes) { OnSell?.Invoke(e.ListingId, price); Show(_sell, false); } });
            });
            _sell.OnClick("ID_MARKETSELL_BTN_CANCEL", () => { GxAudio.Play("ui_btn_01"); Show(_sell, false); });
            _sell.OnClick("ID_MARKETSELL_BTN_CLOSE", () => { GxAudio.Play("ui_btn_01"); Show(_sell, false); });
            _sell.OnClick("ID_MARKETSELL_BTN_CLOSEX", () => { GxAudio.Play("ui_btn_01"); Show(_sell, false); });
        }

        void OpenSell(MarketEntryInfo e)
        {
            if (!_sell.Loaded) return;
            _sellEntry = e; _sellPrice = 0;
            SocialKit.PaintItem(_sell.Get("ID_MARKETSELL_SPR_ITEM"), e.ItemId, e.Count);
            _sell.SetText("ID_MARKETSELL_TXT_ITEMNUM", e.Count > 1 ? e.Count.ToString() : "");
            _sell.SetTextEllipsis("ID_MARKETSELL_TXT_ITEMNAME1", ItemLine(e));
            _sell.SetText("ID_MARKETSELL_TXT_ITEMNAME2", $"{e.Count}개");
            _sell.SetText("ID_MARKETSELL_TXT_ITEMNAME3", "");
            _sell.SetText("ID_MARKETSELL_TXT_DUE", "개당가격:");
            _sell.SetText("ID_MARKETSELL_TXT_NOTICE", "");
            _sell.Get<TextField>("ID_MARKETSELL_EDT_MONEY")?.SetValueWithoutNotify("");
            Show(_sell, true);
        }

        void EnterPrice()
        {
            if (_sellEntry == null) return;
            var money = _sell.Get<TextField>("ID_MARKETSELL_EDT_MONEY");
            if (!long.TryParse((money?.value ?? "").Replace(",", "").Trim(), out var p) || p <= 0 || p > SocialRules.MarketPriceMax)
            {
                _sellPrice = 0;
                _sell.SetText("ID_MARKETSELL_TXT_NOTICE", "");
                _box.Tell("금액 입력을 완료한 후에 판매시작해주세요.");   // s_00276
                return;
            }
            _sellPrice = p;
            money?.SetValueWithoutNotify(p.ToString());
            _sell.SetText("ID_MARKETSELL_TXT_DUE", "개당가격:");
            _sell.SetText("ID_MARKETSELL_TXT_NOTICE", $"판매 시작 시 {_st.FeePercent}% 수수료가 차감: {SocialKit.Won(SocialRules.MarketFee(p, _sellEntry.Count))}");   // s_00346
            money?.Blur();
        }

        // ------------------------------------------------------------------ 구입 창

        void BuildBuy()
        {
            if (!_buy.Loaded) return;
            _buy.OnClick("ID_MARKETBUY_BTN_BUYUP", () => { if (_buyEntry != null && _buyCount < _buyEntry.Count) { GxAudio.Play("ui_btn_01"); _buyCount++; RefreshBuy(); } });
            _buy.OnClick("ID_MARKETBUY_BTN_BUYDOWN", () => { if (_buyCount > 1) { GxAudio.Play("ui_btn_01"); _buyCount--; RefreshBuy(); } });
            _buy.OnClick("ID_MARKETBUY_BTN_OKAY", () =>
            {
                GxAudio.Play("ui_btn_01");
                if (_buyEntry == null) return;
                OnBuy?.Invoke(_buyEntry.ListingId, _buyCount, _buyEntry.Price);
                Show(_buy, false);
            });
            _buy.OnClick("ID_MARKETBUY_BTN_CANCEL", () => { GxAudio.Play("ui_btn_01"); Show(_buy, false); });
            _buy.OnClick("ID_MARKETBUY_BTN_CLOSEX", () => { GxAudio.Play("ui_btn_01"); Show(_buy, false); });
        }

        void OpenBuy(int row)
        {
            if (!_buy.Loaded || row >= _list.Entries.Count) return;
            GxAudio.Play("ui_btn_01");
            _buyEntry = _list.Entries[row];
            _buyCount = 1;
            RefreshBuy();
            Show(_buy, true);
        }

        void RefreshBuy()
        {
            var e = _buyEntry;
            if (e == null) return;
            _buy.SetTextEllipsis("ID_MARKETBUY_TXT_ITEMNAME1", ItemLine(e));
            _buy.SetText("ID_MARKETBUY_TXT_ITEMNAME2", $"판매액: 개당 {SocialKit.Won(e.Price)}");   // s_00787
            _buy.SetText("ID_MARKETBUY_TXT_ITEMNAME3", $"판매자 : {e.SellerName}");
            _buy.SetText("ID_MARKETBUY_TXT_SELLCOUNT", $"판매개수 : {e.Count}개");
            _buy.SetText("ID_MARKETBUY_TXT_BUYCOUNT", $"구입: {_buyCount}개");   // s_00350
            _buy.SetText("ID_MARKETBUY_TXT_SELLMONEY", $"(-{SocialKit.Won(e.Price * _buyCount)})");
            _buy.SetText("ID_MARKETBUY_TXT_MYMONEY", $"보유금 : {SocialKit.Won(Gold())}");
            _buy.SetText("ID_MARKETBUY_TXT_MSG", "이 아이템을 사시겠습니까?");
            _buy.SetDim("ID_MARKETBUY_BTN_BUYUP", _buyCount >= e.Count);
            _buy.SetDim("ID_MARKETBUY_BTN_BUYDOWN", _buyCount <= 1);
        }

        /// <summary>구입 · 판매 결과 뒤 지금 쪽 다시 받기</summary>
        public void Reload()
        {
            if (!Visible) return;
            Search();
            OnMine?.Invoke();
        }

        public void Tick()
        {
            if (!Visible || _box.Visible) return;
            var kb = Keyboard.current;
            if (kb == null || !kb.escapeKey.wasPressedThisFrame) return;
            if (Shown(_buy)) { Show(_buy, false); return; }
            if (Shown(_sell)) { Show(_sell, false); return; }
            if (Shown(_mine)) { Show(_mine, false); return; }
            Close();
        }
    }
}
