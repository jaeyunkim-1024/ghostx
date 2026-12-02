using System;
using System.Collections.Generic;
using System.Text;
using GhostX.Client.Audio;
using GhostX.Shared.Data;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// NPC 대화창 (원작 dlg.xml ID_PARTITION_DLG 5700). 근거 01.Rebuild/03.원작_동작_분석/15-NPC_제노바.md
    /// 동작·문구 = 원작 (interface/&lt;NPC&gt;.xml → data/npc_dialogs.csv), 그림 = 원작 xml 배치 + 업스케일 그림 + 도현체(루트 상속).
    /// - 처음: 인사말(TXT_NPCSAY) + 선택지 목록(LST_CHOICE, 바탕 CHOICEBACK, 커서 OVER, 위아래 단추). 보이는 선택지 = reqlv ≤ 레벨 &lt; dellv.
    /// - [대화]: 제목(TXT_TITLE 주황) + 페이지(HIS_DLG), [이전](PREV)·[다음](NEXT), 마지막 쪽 [확인](OK) → 처음 선택지로 (추정).
    /// - 그 밖 선택지는 OnChoose 로 넘김 (TownController.Npc.cs 기능 표 — 종류 → 창). 표에 없는 기능(마켓·크루 등)은 흐리게 (25-NPC_기능.md).
    /// - 위치: 원작 기준점 규칙(posoption 7 + ptterm, 화면 높이 1080 기준 배율) — exe 가 옮기는 값은 못 찾음 (추정).
    /// 원작 색 표기 [yellow]·[green]·[blue]·[gray]·[red]·[white] 는 색 글자로, [nl] 은 줄바꿈으로.
    /// </summary>
    public sealed class NpcDialogPanel
    {
        const string Xml = "dlg.xml";
        static readonly string[] Hidden =
        {
            "ID_DLG_SPR_PICDUMMY", "ID_DLG_SPR_PIC", "ID_DLG_SPR_OVER",
            "ID_DLG_SPR_REWARD_BACK0", "ID_DLG_SPR_REWARD1", "ID_DLG_SPR_REWARD_BACK1", "ID_DLG_SPR_REWARD2", "ID_DLG_SPR_REWARD_BACK2",
            "ID_DLG_SPR_REWARD3", "ID_DLG_SPR_REWARD_BACK3", "ID_DLG_SPR_REWARD_BACK4", "ID_DLG_SPR_REWARD_EXP", "ID_DLG_SPR_REWARD_MONEY",
            "ID_DLG_SPR_REWARD_SEL", "ID_DLG_TXT_REWARD_EXP", "ID_DLG_TXT_REWARD_MONEY", "ID_DLG_TXT_REWARD_ITEM", "ID_DLG_TXT_REWARD_ITEM_COMMENT",
            "ID_DLG_TXT_REWARD_EXP_VALUE", "ID_DLG_TXT_REWARD_MONEY_VALUE", "ID_DLG_TXT_REWARD_CNT1", "ID_DLG_TXT_REWARD_CNT2", "ID_DLG_TXT_REWARD_CNT3",
        };
        /// <summary>
        /// 이 리메이크가 처리하는 선택지 종류인지 (TownController.Npc.cs 의 기능 표 — 등록 안 된 종류는 흐리게).
        /// [대화](talk) 는 이 창이 직접 처리.
        /// </summary>
        public Func<string, bool> Works = _ => false;
        /// <summary>대사 안 [name] (원작 플레이어 이름 자리, 중국판 d_00819 등)</summary>
        public string PlayerName = "";
        /// <summary>
        /// 그 NPC 의 아이템 교환 줄 (원작: 클라가 list_exchange 에서 NPC 줄을 찾아 `[아이템교환] %s`(s_00171, 초록) 선택지를 붙임 — 중국판 exe 0x486bb8·0x710ca0, 기능 0x11).
        /// 고르면 대화창에 설명(dlg) + 보상 아이콘(SPR_EXCHANGEITEM 5720) + [수락](BTN_ACCEPT)/[거절](BTN_REFUSE) — 한국판 dlg.xml 근거 (25-NPC_기능.md §교환, 추정)
        /// </summary>
        public Func<NpcDef, IList<NpcExchangeDef>> Exchanges;
        public Action<NpcDef, NpcExchangeDef> OnExchange;
        /// <summary>내 캐릭터 — 교환 보상 칸 설명창(가방과 같은 ItemTip, GitHub #18). TownController.NpcFn.cs 가 채움</summary>
        public Func<GhostX.Client.Net.SessionState> Viewer;
        GhostX.Client.Town.ItemTip _tip;
        NpcExchangeDef _exch;
        VisualElement _exIcon;
        Label _exCount;
        const float RowH = 20f;   // 원작 목록 글자 14 + OVER 높이 20

        readonly VisualElement _root, _layer;
        readonly OriginalPanel _p;
        readonly ScrollView _list;
        readonly Label _say, _page;
        readonly Sprite _over;

        NpcDef _npc;
        int _level;
        NpcDialogDef _talk;
        int _pageNo;

        /// <summary>대화 말고 다른 기능 선택지 (요괴병기 메뉴·상점·BP상점)</summary>
        public Action<NpcDef, NpcDialogDef> OnChoose;
        public Action OnClosed;
        /// <summary>
        /// 퀘스트 선택지 (QUEST — TownController.Quest.cs): NPC → (줄 글, 고르면) 목록. 원작은 클라가 NPC 퀘스트 목록으로 `[퀘스트완료] 제목`(s_00172) · `[퀘스트] 제목`(s_00173) 줄을 붙임
        /// (22-퀘스트_시스템.md §4-2, 0x711039/0x710ffc). 다른 선택지보다 위 (순서 추정)
        /// </summary>
        public Func<NpcDef, List<KeyValuePair<string, Action>>> ExtraRows;

        public bool Visible => _layer.style.display == DisplayStyle.Flex;
        public NpcDef Npc => _npc;

        public NpcDialogPanel(VisualElement root)
        {
            _root = root;
            _layer = new VisualElement { name = "npc-dialog", pickingMode = PickingMode.Ignore };
            _layer.style.position = Position.Absolute;
            _layer.style.left = 0; _layer.style.top = 0; _layer.style.right = 0; _layer.style.bottom = 0;
            _layer.style.display = DisplayStyle.None;
            root.Add(_layer);

            _p = new OriginalPanel(_layer, Xml, Hidden);
            if (!_p.Loaded) { Debug.LogError("[GhostX] 원작 대화창(dlg.xml) 을 만들지 못함 → python -I tools/ui/import_hud_assets.py 로 반입 후 다시"); return; }
            _over = HudArt.Crop("yogeect_02", 531, 492, 920, 512);   // 원작 ID_DLG_SPR_OVER (선택지 커서)

            // 인사말: 원작 TXT_NPCSAY 자리(44,8~536,68) — 여러 줄·색 글자라 직접 만든 Label 로 바꿈
            _say = Rich(44, 8, 492, 64, 16);
            _p.Root.Add(_say);
            // 선택지 목록: 원작 LST_CHOICE (55,76 ~ 505,176)
            _list = new ScrollView(ScrollViewMode.Vertical) { pickingMode = PickingMode.Position };
            _list.style.position = Position.Absolute;
            _list.style.left = 55; _list.style.top = 76; _list.style.width = 450; _list.style.height = 100;
            _list.verticalScrollerVisibility = ScrollerVisibility.Hidden;
            _list.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            _p.Root.Add(_list);
            // 페이지 본문: 원작 HIS_DLG (44,37 ~ 536,187)
            _page = Rich(44, 37, 492, 146, 14);
            _p.Root.Add(_page);
            _p.Show("ID_DLG_TXT_NPCSAY", false);   // 원작 칸(한 줄 Label)은 숨기고 위 Label 사용
            _p.Show("ID_DLG_HIS_DLG", false);

            _p.OnClick("ID_DLG_BTN_CLOSE", () => { GxAudio.Play("ui_btn_01"); Close(); });
            _p.OnClick("ID_DLG_BTN_NEXT", () => { GxAudio.Play("ui_btn_01"); _pageNo++; ShowPage(); });
            _p.OnClick("ID_DLG_BTN_PREV", () => { GxAudio.Play("ui_btn_01"); _pageNo--; ShowPage(); });
            _p.OnClick("ID_DLG_BTN_OK", () => { GxAudio.Play("ui_btn_01"); ShowMenu(); });
            _p.OnClick("ID_DLG_BTN_ACCEPT", () => { GxAudio.Play("ui_btn_01"); var x = _exch; ShowMenu(); if (x != null) OnExchange?.Invoke(_npc, x); });
            _p.OnClick("ID_DLG_BTN_REFUSE", () => { GxAudio.Play("ui_btn_01"); ShowMenu(); });
            foreach (var id in new[] { "ID_DLG_SPR_EXCHANGEITEM", "ID_DLG_BTN_ACCEPT", "ID_DLG_BTN_REFUSE" }) _p.Show(id, false);
            // 보상 아이콘 = 원작 칸(SPR_EXCHANGEITEM) 안쪽에 46px 아이콘 + 개수
            var exSlot = _p.Get("ID_DLG_SPR_EXCHANGEITEM");
            if (exSlot != null)
            {
                _exIcon = new VisualElement { pickingMode = PickingMode.Ignore };
                _exIcon.style.position = Position.Absolute; _exIcon.style.left = 4; _exIcon.style.top = 4; _exIcon.style.right = 4; _exIcon.style.bottom = 4;
                _exIcon.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
                _exCount = new Label { pickingMode = PickingMode.Ignore };
                _exCount.style.position = Position.Absolute; _exCount.style.right = 2; _exCount.style.bottom = 0; _exCount.style.fontSize = 12; _exCount.style.color = Color.white;
                exSlot.Add(_exIcon); exSlot.Add(_exCount);
                // 보상 칸에 올리면 가방과 같은 설명창 (GitHub #18 — 예전 tooltip 이름 글자 대신)
                _tip = new GhostX.Client.Town.ItemTip(root);
                exSlot.pickingMode = PickingMode.Position;
                exSlot.RegisterCallback<PointerEnterEvent>(_ =>
                {
                    var x = _exch;
                    if (x == null || x.Reward == 0) { _tip.Hide(); return; }
                    _tip.ShowItem(new GhostX.Shared.Net.ItemSlotInfo { ItemId = x.Reward, Count = Math.Max(1, x.RewardCount) }, Viewer?.Invoke(), exSlot.worldBound);
                });
                exSlot.RegisterCallback<PointerLeaveEvent>(_ => _tip.Hide());
            }
            _p.OnClick("ID_DLG_BTN_CHOICE_UP", () => Scroll(-1));
            _p.OnClick("ID_DLG_BTN_CHOICE_DN", () => Scroll(+1));

            root.RegisterCallback<GeometryChangedEvent>(_ => Relayout());
            Relayout();
        }

        static Label Rich(float x, float y, float w, float h, float size)
        {
            var l = new Label { pickingMode = PickingMode.Ignore, enableRichText = true };
            l.style.position = Position.Absolute;
            l.style.left = x; l.style.top = y; l.style.width = w; l.style.height = h;
            l.style.fontSize = size;
            l.style.color = Color.white;
            l.style.whiteSpace = WhiteSpace.Normal;
            l.style.unityTextAlign = TextAnchor.UpperLeft;
            l.style.paddingLeft = 0; l.style.paddingTop = 0; l.style.marginLeft = 0; l.style.marginTop = 0;
            return l;
        }

        void Relayout()
        {
            float w = _root.layout.width, h = _root.layout.height;
            if (float.IsNaN(w) || w <= 0 || h <= 0 || !_p.Loaded) return;
            _p.Layout(w, h, Mathf.Clamp(h / 1080f, 0.6f, 2f));   // 원작 HUD 창과 같은 배율 (OriginalHud·사망 창)
        }

        // ------------------------------------------------------------------ 원작 색 표기 → 색 글자

        static readonly Dictionary<string, string> Colors = new Dictionary<string, string>
        {
            // 원작 색 값은 못 찾음 → 어두운 창에서 잘 읽히는 색 (그래픽 개선 범위)
            { "yellow", "#FFE14A" }, { "green", "#7CFF8A" }, { "blue", "#6FC8FF" }, { "gray", "#A8A8A8" }, { "red", "#FF6A6A" }, { "white", "#FFFFFF" },
        };

        public static string ToRich(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Replace("<", "&lt;").Replace("[nl]", "\n"));
            foreach (var kv in Colors)
            {
                sb.Replace($"[{kv.Key}]", $"<color={kv.Value}>");
                sb.Replace($"[/{kv.Key}]", "</color>");
            }
            return sb.ToString();
        }

        // ------------------------------------------------------------------ 열기·닫기

        public void Open(NpcDef npc, int level)
        {
            if (!_p.Loaded) { Debug.LogError("[GhostX] 대화창을 열 수 없음 (dlg.xml 반입 안 됨)"); return; }
            _npc = npc; _level = level;
            _keyOpenFrame = Time.frameCount;   // 연 D 가 같은 프레임에 선택으로 먹히지 않게 (QA-25)
            _layer.style.display = DisplayStyle.Flex;
            _layer.BringToFront();
            ShowMenu();
        }

        public void Close()
        {
            if (!Visible) return;
            _tip?.Hide();
            _layer.style.display = DisplayStyle.None;
            _talk = null;
            OnClosed?.Invoke();
        }

        void ShowMenu()
        {
            _talk = null;
            var say = _npc.Dialogs.Find(d => d.Code == 0);
            if (say == null) Debug.LogError($"[GhostX] NPC {_npc.Id} {_npc.Name} 인사말(code 0)이 npc_dialogs.csv 에 없음");
            _say.text = ToRich(say?.Title);
            _say.style.display = DisplayStyle.Flex;
            _page.style.display = DisplayStyle.None;
            _p.SetText("ID_DLG_TXT_TITLE", "");
            _p.Show("ID_DLG_SPR_CHOICEBACK", true);
            _p.Show("ID_DLG_BTN_CHOICE_UP", true); _p.Show("ID_DLG_BTN_CHOICE_DN", true);
            foreach (var b in new[] { "ID_DLG_BTN_PREV", "ID_DLG_BTN_NEXT", "ID_DLG_BTN_OK" }) _p.Show(b, false);
            _list.style.display = DisplayStyle.Flex;
            _list.Clear();
            if (ExtraRows != null) foreach (var x in ExtraRows(_npc)) _list.Add(ExtraRow(x.Key, x.Value));   // 퀘스트 줄 (QUEST)
            foreach (var d in _npc.Dialogs)
            {
                if (d.Code == 0 || !d.VisibleAt(_level)) continue;
                _list.Add(Row(d));
            }
            // 아이템 교환 줄: 대사 선택지 뒤에 `[아이템교환] %s`(s_00171) — 교환 레벨(양쪽 포함, 중국판 exe 0x6ef4a3 jb / 0x6ef4bb ja) 안인 줄만
            HideExchange();
            if (Exchanges != null)
                foreach (var x in Exchanges(_npc))
                    if (x.LevelOk(_level)) _list.Add(ExchangeRow(x));
            _list.scrollOffset = Vector2.zero;
            _keySel = -1;   // 원작 0x70d8f0: 목록을 새로 채우면 고른 줄 −1 (QA-25)
        }

        VisualElement ExchangeRow(NpcExchangeDef x)
        {
            var row = new VisualElement { pickingMode = PickingMode.Position };
            row.style.height = RowH; row.style.flexShrink = 0;
            row.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
            var l = new Label(ToRich($"[green][아이템교환] {x.Title}[/green]")) { pickingMode = PickingMode.Ignore, enableRichText = true };
            l.style.fontSize = 14; l.style.color = Color.white; l.style.unityTextAlign = TextAnchor.MiddleLeft;
            l.style.paddingLeft = 4; l.style.marginTop = 0; l.style.marginBottom = 0;
            row.Add(l);
            row.userData = (Action)(() => { GxAudio.Play("ui_btn_01"); ShowExchange(x); });   // 키보드 고르기 (QA-25 KeyNav)
            row.RegisterCallback<PointerEnterEvent>(_ => { if (_over != null) row.style.backgroundImage = new StyleBackground(_over); });
            row.RegisterCallback<PointerLeaveEvent>(_ => row.style.backgroundImage = new StyleBackground(StyleKeyword.None));
            row.RegisterCallback<PointerDownEvent>(e =>
            {
                e.StopPropagation();
                if (e.button != 0) return;
                GxAudio.Play("ui_btn_01");
                ShowExchange(x);
            });
            return row;
        }

        /// <summary>교환 줄을 고름 → 제목 + 설명(dlg) + 보상 아이콘·개수 + [수락]/[거절] (한국판 dlg.xml SPR_EXCHANGEITEM · BTN_ACCEPT · BTN_REFUSE)</summary>
        void ShowExchange(NpcExchangeDef x)
        {
            _talk = null; _exch = x;
            _say.style.display = DisplayStyle.None;
            _list.style.display = DisplayStyle.None;
            _p.Show("ID_DLG_SPR_CHOICEBACK", false);
            _p.Show("ID_DLG_BTN_CHOICE_UP", false); _p.Show("ID_DLG_BTN_CHOICE_DN", false);
            foreach (var b in new[] { "ID_DLG_BTN_PREV", "ID_DLG_BTN_NEXT", "ID_DLG_BTN_OK" }) _p.Show(b, false);
            _p.SetText("ID_DLG_TXT_TITLE", StripTags(x.Title));
            _page.text = ToRich((x.Dlg ?? "").Replace("[name]", PlayerName ?? ""));
            _page.style.display = DisplayStyle.Flex;
            foreach (var id in new[] { "ID_DLG_SPR_EXCHANGEITEM", "ID_DLG_BTN_ACCEPT", "ID_DLG_BTN_REFUSE" }) _p.Show(id, true);
            if (_exIcon != null)
            {
                var sp = GhostX.Client.Town.InventoryPanel.ItemIcon(x.Reward);   // 가방과 같은 아이콘 한 곳 (없으면 Error)
                _exIcon.style.backgroundImage = sp != null ? new StyleBackground(sp) : new StyleBackground(StyleKeyword.None);
                _exCount.text = x.RewardCount > 1 ? x.RewardCount.ToString() : "";
            }
        }

        void HideExchange()
        {
            _exch = null;
            _tip?.Hide();
            foreach (var id in new[] { "ID_DLG_SPR_EXCHANGEITEM", "ID_DLG_BTN_ACCEPT", "ID_DLG_BTN_REFUSE" }) _p.Show(id, false);
        }

        VisualElement Row(NpcDialogDef d)
        {
            bool works = d.Kind == "talk" || (Works != null && Works(d.Kind));
            var row = new VisualElement { pickingMode = PickingMode.Position };
            row.style.height = RowH; row.style.flexShrink = 0;
            row.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
            var l = new Label(ToRich(d.Title)) { pickingMode = PickingMode.Ignore, enableRichText = true };
            l.style.fontSize = 14; l.style.color = Color.white; l.style.unityTextAlign = TextAnchor.MiddleLeft;
            l.style.paddingLeft = 4; l.style.marginTop = 0; l.style.marginBottom = 0;
            row.Add(l);
            if (!works) row.style.opacity = 0.4f;   // 리메이크에 아직 없는 기능 (요괴병기창고 등)
            else row.userData = (Action)(() =>   // 키보드 고르기 (QA-25 KeyNav) — 아래 누름과 같은 동작
            {
                GxAudio.Play("ui_btn_01");
                if (d.Kind == "talk") { _talk = d; _pageNo = 0; ShowPage(); }
                else OnChoose?.Invoke(_npc, d);
            });
            row.RegisterCallback<PointerEnterEvent>(_ => { if (works && _over != null) row.style.backgroundImage = new StyleBackground(_over); });
            row.RegisterCallback<PointerLeaveEvent>(_ => row.style.backgroundImage = new StyleBackground(StyleKeyword.None));
            row.RegisterCallback<PointerDownEvent>(e =>
            {
                e.StopPropagation();
                if (e.button != 0) return;
                if (!works) { Debug.LogWarning($"[GhostX] NPC 선택지 '{d.Title}' ({d.Kind}) 는 리메이크에 아직 없는 기능"); return; }
                GxAudio.Play("ui_btn_01");
                if (d.Kind == "talk") { _talk = d; _pageNo = 0; ShowPage(); }
                else OnChoose?.Invoke(_npc, d);
            });
            return row;
        }

        /// <summary>퀘스트 줄 (QUEST): 다른 선택지와 같은 모양 (글자 14 · 커서 OVER)</summary>
        VisualElement ExtraRow(string title, Action act)
        {
            var row = new VisualElement { pickingMode = PickingMode.Position };
            row.style.height = RowH; row.style.flexShrink = 0;
            row.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
            var l = new Label(GhostX.Client.Quest.StoryQuestLabel.Colorize(ToRich(title))) { pickingMode = PickingMode.Ignore, enableRichText = true };   // [메인스토리] 색 (STORY)
            l.style.fontSize = 14; l.style.color = Color.white; l.style.unityTextAlign = TextAnchor.MiddleLeft;
            l.style.paddingLeft = 4; l.style.marginTop = 0; l.style.marginBottom = 0;
            row.Add(l);
            row.userData = (Action)(() => { GxAudio.Play("ui_btn_01"); act?.Invoke(); });   // 키보드 고르기 (QA-25 KeyNav)
            row.RegisterCallback<PointerEnterEvent>(_ => { if (_over != null) row.style.backgroundImage = new StyleBackground(_over); });
            row.RegisterCallback<PointerLeaveEvent>(_ => row.style.backgroundImage = new StyleBackground(StyleKeyword.None));
            row.RegisterCallback<PointerDownEvent>(e =>
            {
                e.StopPropagation();
                if (e.button != 0) return;
                GxAudio.Play("ui_btn_01");
                act?.Invoke();
            });
            return row;
        }

        void Scroll(int dir)
        {
            GxAudio.Play("ui_btn_01");
            _list.scrollOffset = new Vector2(0, Mathf.Max(0, _list.scrollOffset.y + dir * RowH));
        }

        void ShowPage()
        {
            if (_talk == null || _talk.Pages.Count == 0) { ShowMenu(); return; }
            HideExchange();
            _pageNo = Mathf.Clamp(_pageNo, 0, _talk.Pages.Count - 1);
            _say.style.display = DisplayStyle.None;
            _list.style.display = DisplayStyle.None;
            _p.Show("ID_DLG_SPR_CHOICEBACK", false);
            _p.Show("ID_DLG_BTN_CHOICE_UP", false); _p.Show("ID_DLG_BTN_CHOICE_DN", false);
            _p.SetText("ID_DLG_TXT_TITLE", StripTags(_talk.Title));
            _page.text = ToRich(_talk.Pages[_pageNo].Replace("[name]", PlayerName ?? ""));
            _page.style.display = DisplayStyle.Flex;
            bool last = _pageNo >= _talk.Pages.Count - 1;
            _p.Show("ID_DLG_BTN_PREV", _pageNo > 0);
            _p.Show("ID_DLG_BTN_NEXT", !last);
            _p.Show("ID_DLG_BTN_OK", last);
        }

        static string StripTags(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            foreach (var k in Colors.Keys) s = s.Replace($"[{k}]", "").Replace($"[/{k}]", "");
            return s.Replace("[nl]", " ");
        }

        /// <summary>ESC = 닫기 (원작 0x7120bd Esc). QA-25: ↑↓(Ctrl 같이 눌러도 됨) = 선택지 이동, Enter · D = 고르기 / 다음 / 확인 / 수락</summary>
        public void Tick()
        {
            if (!Visible) return;
            var kb = Keyboard.current;
            if (kb != null && kb.escapeKey.wasPressedThisFrame) { Close(); return; }
            if (kb != null) KeyNav(kb);
        }

        // ---- QA-25 키보드 (한국판 도움말 1-2 「NPC 대화 목록 이동 : Ctrl + ↑↓ (방향키)」 · 「퀘스트 확인 : Enter」)
        //   원작 대화창 키 0x711fb0: 위 키(keymap 0) = 고른 줄 −1(0보다 클 때), 아래 키(keymap 1) = +1(마지막 전까지), Enter(0xd) · D(key_ensure) = 고르기,
        //   쪽 화면이면 [다음](0x1651) · [확인](0x164f) 누름 (0x7122f7 · 0x712313). Ctrl 은 이동 입력을 막는 키(0x4e9559)라 같이 눌러도 됨
        int _keySel = -1;
        int _keyOpenFrame = -1;
        /// <summary>대화창(NPC · 퀘스트)이 Enter · D 를 먹은 프레임 — 그 프레임과 다음 프레임엔 채팅 입력을 열지 않음 (TownHud.EnterTaken)</summary>
        public static int KeyEnterFrame = -10;

        void KeyNav(Keyboard kb)
        {
            bool menu = _list.style.display == DisplayStyle.Flex;
            if (menu && (kb.upArrowKey.wasPressedThisFrame || kb.downArrowKey.wasPressedThisFrame))
            {
                var rows = new List<VisualElement>();
                foreach (var c in _list.contentContainer.Children()) if (c.userData is Action) rows.Add(c);
                if (rows.Count == 0) return;
                if (kb.upArrowKey.wasPressedThisFrame) { if (_keySel > 0) _keySel--; }
                else if (_keySel < rows.Count - 1) _keySel++;
                if (_keySel < 0) return;
                foreach (var r in rows) r.style.backgroundImage = new StyleBackground(StyleKeyword.None);
                if (_over != null) rows[_keySel].style.backgroundImage = new StyleBackground(_over);
                _list.ScrollTo(rows[_keySel]);
                return;
            }
            bool ok = kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame || kb.dKey.wasPressedThisFrame;
            if (!ok || Time.frameCount == _keyOpenFrame) return;
            KeyEnterFrame = Time.frameCount;
            if (menu)
            {
                var rows = new List<VisualElement>();
                foreach (var c in _list.contentContainer.Children()) if (c.userData is Action) rows.Add(c);
                if (_keySel >= 0 && _keySel < rows.Count) ((Action)rows[_keySel].userData).Invoke();
                return;
            }
            GxAudio.Play("ui_btn_01");
            if (_exch != null) { var x = _exch; ShowMenu(); OnExchange?.Invoke(_npc, x); return; }   // [수락]
            if (_talk != null && _pageNo < _talk.Pages.Count - 1) { _pageNo++; ShowPage(); return; }   // [다음]
            ShowMenu();   // [확인]
        }
    }
}
