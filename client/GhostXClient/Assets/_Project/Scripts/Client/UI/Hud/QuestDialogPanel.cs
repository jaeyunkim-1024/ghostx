using System;
using System.Collections.Generic;
using GhostX.Client.Audio;
using GhostX.Client.Town;
using GhostX.Shared.Data;
using GhostX.Shared.Rules;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// 퀘스트 대화 (원작 dlg.xml 5700 그대로 — NPC 대화창과 같은 틀·자리). 근거 01.Rebuild/03.원작_동작_분석/22-퀘스트_시스템.md §4-2 · §4-6 · §5 · §7-3.
    /// - 수락: dlgQuest 쪽(이전/다음) → (보상이 있으면) 한국판 보상 칸 쪽 → 마지막 쪽 [거절]·[수락] (원작 단추 자리 REFUSE 361 · ACCEPT 452).
    ///   수락 결과가 오면 dlgAccept 쪽 → [확인], 거절이면 dlgRefuse 쪽 → [확인] → 닫힘. 휴대폰으로 온 퀘스트도 같은 흐름 (NPC 0).
    /// - 완료: dlgFinish 쪽 → (보상 쪽, sel_count &lt; 아이템 수면 하나 고름) → [확인] = 완료 요청.
    /// - 쪽 그림(&lt;pic&gt;, questpic~5 · characterbox · bosspic · icon_item) = 원작 SPR_PIC 자리(406,43 128×128). 그림이 있는 쪽은 본문을 그림 왼쪽까지로 (추정 — 한국판 그림 위치 미확인 22 §5).
    /// - 보상 쪽 = 한국판 dlg.xml 보상 칸(경험치 보상 · 돈 보상 · 아이템 보상 + 값 + 아이템 3칸 개수 + "아이템 중 보상을 N개 선택할 수 있습니다."). 어느 때 보이는지는 추정 (한국판 exe 보호).
    /// 표기: [name] · [subject1·2] · [object] = QuestRules.Format, 색 · [nl] = NpcDialogPanel.ToRich.
    /// </summary>
    public sealed class QuestDialogPanel
    {
        const string Xml = "dlg.xml";
        static readonly string[] Hidden =
        {
            "ID_DLG_SPR_PICDUMMY", "ID_DLG_SPR_OVER", "ID_DLG_SPR_EXCHANGEITEM", "ID_DLG_TXT_NPCSAY", "ID_DLG_HIS_DLG", "ID_DLG_LST_CHOICE",
            "ID_DLG_SPR_CHOICEBACK", "ID_DLG_BTN_CHOICE_UP", "ID_DLG_BTN_CHOICE_DN",
        };
        static readonly string[] RewardIds =
        {
            "ID_DLG_SPR_REWARD_BACK0", "ID_DLG_SPR_REWARD1", "ID_DLG_SPR_REWARD_BACK1", "ID_DLG_SPR_REWARD2", "ID_DLG_SPR_REWARD_BACK2",
            "ID_DLG_SPR_REWARD3", "ID_DLG_SPR_REWARD_BACK3", "ID_DLG_SPR_REWARD_BACK4", "ID_DLG_SPR_REWARD_EXP", "ID_DLG_SPR_REWARD_MONEY",
            "ID_DLG_SPR_REWARD_SEL", "ID_DLG_TXT_REWARD_EXP", "ID_DLG_TXT_REWARD_MONEY", "ID_DLG_TXT_REWARD_ITEM", "ID_DLG_TXT_REWARD_ITEM_COMMENT",
            "ID_DLG_TXT_REWARD_EXP_VALUE", "ID_DLG_TXT_REWARD_MONEY_VALUE", "ID_DLG_TXT_REWARD_CNT1", "ID_DLG_TXT_REWARD_CNT2", "ID_DLG_TXT_REWARD_CNT3",
        };
        /// <summary>한국판 list_item.gml 보상 표시 전용 아이템 (아이콘만): 경험치 110000040 (png 9 61) · 돈 110000030 (png 8 61) — 피드백 #38</summary>
        public const int RewardExpIcon = 110000040, RewardMoneyIcon = 110000030;
        static readonly string[] Buttons = { "ID_DLG_BTN_PREV", "ID_DLG_BTN_NEXT", "ID_DLG_BTN_OK", "ID_DLG_BTN_ACCEPT", "ID_DLG_BTN_REFUSE" };

        public enum Mode { None, Offer, Accepted, Refused, Finish }

        readonly VisualElement _root, _layer;
        readonly OriginalPanel _p;
        readonly Label _page;
        readonly VisualElement _pic;
        readonly VisualElement[] _rewardIcon = new VisualElement[3];
        /// <summary>보상 칸 설명창 (가방과 같은 InventoryPanel.Describe — 피드백 18 「퀘스트 아이템 보상 능력치 안 보임」)</summary>
        readonly ItemTip _tip;
        /// <summary>내 캐릭터 (설명창 성별 · 레벨 빨강 · 세트 낀 수)</summary>
        public Func<GhostX.Client.Net.SessionState> Viewer;

        QuestDef _q;
        int _npcId;
        Mode _mode;
        List<QuestPageDef> _pages = new List<QuestPageDef>();
        bool _rewardPage;   // 마지막에 보상 쪽이 붙는지
        int _pageNo;
        int _pick;          // 선택 보상 칸 번호 (1~3, 0 = 안 고름)

        public string PlayerName = "";
        /// <summary>수락 단추 (퀘스트, NPC 0 = 휴대폰)</summary>
        public Action<QuestDef, int> OnAccept;
        /// <summary>완료 요청 (퀘스트, NPC, 고른 보상 칸)</summary>
        public Action<QuestDef, int, byte[]> OnComplete;
        public Action OnClosed;
        /// <summary>
        /// 수락 대화에서 받지 않고 끝냄 (퀘스트, NPC 0 = 휴대폰) — [거절] 또는 수락 쪽에서 닫기(X · ESC). 수락 성공 뒤 닫힘 · 맵 이동 등 코드로 닫힘은 아님.
        /// 휴대폰 전화 거절 → 10분 뒤 다시 전화 (사용자 개선 2026-12-03, TownController.Quest.cs)
        /// </summary>
        public Action<QuestDef, int> OnOfferDeclined;

        public bool Visible => _layer.style.display == DisplayStyle.Flex;
        public QuestDef Quest => _q;
        /// <summary>대화 상대 NPC (0 = 휴대폰 전화 대화)</summary>
        public int NpcId => _npcId;
        public Mode Current => _mode;

        public QuestDialogPanel(VisualElement root)
        {
            _root = root;
            _layer = new VisualElement { name = "quest-dialog", pickingMode = PickingMode.Ignore };
            _layer.style.position = Position.Absolute;
            _layer.style.left = 0; _layer.style.top = 0; _layer.style.right = 0; _layer.style.bottom = 0;
            _layer.style.display = DisplayStyle.None;
            root.Add(_layer);

            _p = new OriginalPanel(_layer, Xml, Hidden);
            if (!_p.Loaded) { Debug.LogError("[GhostX] 원작 대화창(dlg.xml) 을 만들지 못함 → python -I tools/ui/import_hud_assets.py 로 반입 후 다시 (퀘스트 대화)"); return; }

            // 쪽 본문 = 원작 HIS_DLG 자리 (44,37 ~ 536,187)
            _page = new Label { pickingMode = PickingMode.Ignore, enableRichText = true };
            _page.style.position = Position.Absolute;
            _page.style.left = 44; _page.style.top = 37; _page.style.width = 492; _page.style.height = 146;
            _page.style.fontSize = 14; _page.style.color = Color.white;
            _page.style.whiteSpace = WhiteSpace.Normal; _page.style.unityTextAlign = TextAnchor.UpperLeft;
            _page.style.paddingLeft = 0; _page.style.paddingTop = 0; _page.style.marginLeft = 0; _page.style.marginTop = 0;
            _p.Root.Add(_page);
            // 쪽 그림 = 원작 SPR_PIC (자리 그대로, 그림은 쪽마다 바꿔 끼움)
            _pic = _p.Get("ID_DLG_SPR_PIC");
            if (_pic != null) _p.SetSprite("ID_DLG_SPR_PIC", null);
            else Debug.LogError("[GhostX] dlg.xml 에 ID_DLG_SPR_PIC 이 없음 — 퀘스트 대화 그림을 못 그림");

            // 보상 칸 안 아이콘 (원작 SPR_REWARD1~3 — 시트 전체 자리표시라 비우고 그 안에 아이템 아이콘)
            for (int i = 0; i < 3; i++)
            {
                int slot = i + 1;
                var cell = _p.Get($"ID_DLG_SPR_REWARD{slot}");
                if (cell == null) continue;
                _p.SetSprite($"ID_DLG_SPR_REWARD{slot}", null);
                var icon = new VisualElement { pickingMode = PickingMode.Ignore };
                icon.style.position = Position.Absolute; icon.style.left = 0; icon.style.top = 0; icon.style.right = 0; icon.style.bottom = 0;
                icon.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
                cell.Add(icon);
                _rewardIcon[i] = icon;
                // 선택 보상: 아이템 칸 바탕(BACK0~2)을 누르면 고름
                var back = _p.Get($"ID_DLG_SPR_REWARD_BACK{i}");
                if (back != null) _p.OnClick($"ID_DLG_SPR_REWARD_BACK{i}", () => Pick(slot));
                cell.pickingMode = PickingMode.Position;
                cell.RegisterCallback<PointerDownEvent>(e => { if (e.button == 0) { Pick(slot); e.StopPropagation(); } });
                cell.RegisterCallback<PointerEnterEvent>(_ => ShowRewardTip(slot, cell));
                cell.RegisterCallback<PointerLeaveEvent>(_ => _tip?.Hide());
            }
            _tip = new ItemTip(root);   // 창보다 뒤에 만들어 위에 뜸 (보일 때 BringToFront)
            // 경험치·돈 칸 그림(SPR_REWARD_EXP·MONEY)도 아이템 칸과 같은 시트 전체 자리표시(icon_item_01 0 0 512 512) = 실행 중 아이콘을 끼우는 칸.
            // 피드백 #38 (12-01): 한국판 list_item.gml 에 보상 표시 전용 가짜 아이템 2개가 있음 — 값 · 설명 없이 아이콘만:
            //   110000030 「돈」 png 8 61 (금색 ₩ 동전) · 110000040 「경험치」 png 9 61 (EXP 화살표). 중국판 list_item 엔 없음(중국판 dlg.xml 도 보상 칸을 지움).
            // → 이 두 아이콘을 칸에 끼움 (자료 확인, 끼우는 코드는 한국판 exe 보호로 미확인 — 추정). 근거 22-퀘스트_시스템.md §7-3 · 23-원작_UI_창.md
            _p.SetSprite("ID_DLG_SPR_REWARD_EXP", InventoryPanel.ItemIcon(RewardExpIcon));
            _p.SetSprite("ID_DLG_SPR_REWARD_MONEY", InventoryPanel.ItemIcon(RewardMoneyIcon));
            AlignRewardCells();
            _p.SetText("ID_DLG_TXT_REWARD_EXP", "경험치 보상");
            _p.SetText("ID_DLG_TXT_REWARD_MONEY", "돈 보상");
            _p.SetText("ID_DLG_TXT_REWARD_ITEM", "아이템 보상");

            _p.OnClick("ID_DLG_BTN_CLOSE", () => { GxAudio.Play("ui_btn_01"); UserClose(); });
            _p.OnClick("ID_DLG_BTN_PREV", () => { GxAudio.Play("ui_btn_01"); _pageNo--; Show(); });
            _p.OnClick("ID_DLG_BTN_NEXT", () => { GxAudio.Play("ui_btn_01"); _pageNo++; Show(); });
            _p.OnClick("ID_DLG_BTN_ACCEPT", () => { GxAudio.Play("ui_btn_01"); if (_mode == Mode.Offer && _q != null) OnAccept?.Invoke(_q, _npcId); });
            _p.OnClick("ID_DLG_BTN_REFUSE", () => { GxAudio.Play("ui_btn_01"); if (_mode == Mode.Offer && _q != null) Refused(); });
            _p.OnClick("ID_DLG_BTN_OK", () => { GxAudio.Play("ui_btn_01"); Ok(); });

            root.RegisterCallback<GeometryChangedEvent>(_ => Relayout());
            Relayout();
        }

        void Relayout()
        {
            float w = _root.layout.width, h = _root.layout.height;
            if (float.IsNaN(w) || w <= 0 || h <= 0 || !_p.Loaded) return;
            _p.Layout(w, h, Mathf.Clamp(h / 1080f, 0.6f, 2f));   // NPC 대화창과 같은 배율·자리
        }

        // ------------------------------------------------------------------ 열기

        /// <summary>수락 대화 (dlgQuest). npcId 0 = 휴대폰으로 온 퀘스트</summary>
        public void OpenOffer(QuestDef q, int npcId) => Open(q, npcId, Mode.Offer, "quest", HasReward(q));

        /// <summary>수락 성공 → dlgAccept (없으면 닫힘)</summary>
        public void ShowAccepted(QuestDef q)
        {
            if (_q == null || _q.Id != q.Id || !Visible) return;
            if (q.Pages("accept").Count == 0) { Close(); return; }
            Open(q, _npcId, Mode.Accepted, "accept", false);
        }

        /// <summary>완료 대화 (dlgFinish) → [확인] = 완료 요청</summary>
        public void OpenFinish(QuestDef q, int npcId) => Open(q, npcId, Mode.Finish, "finish", HasReward(q));

        void Refused()
        {
            OnOfferDeclined?.Invoke(_q, _npcId);
            if (_q.Pages("refuse").Count == 0) { Close(); return; }
            Open(_q, _npcId, Mode.Refused, "refuse", false);
        }

        static bool HasReward(QuestDef q) => q.Exp > 0 || q.Money > 0 || q.Rewards.Count > 0;

        void Open(QuestDef q, int npcId, Mode mode, string kind, bool rewardPage)
        {
            if (!_p.Loaded) { Debug.LogError("[GhostX] 퀘스트 대화창을 열 수 없음 (dlg.xml 반입 안 됨)"); return; }
            _q = q; _npcId = npcId; _mode = mode;
            _keyOpenFrame = Time.frameCount;   // 연 Enter · D 가 같은 프레임에 넘김으로 먹히지 않게 (QA-25)
            _pages = new List<QuestPageDef>(q.Pages(kind));
            _rewardPage = rewardPage;
            _pageNo = 0;
            _pick = 0;
            if (_pages.Count == 0 && !_rewardPage)
                Debug.LogError($"[GhostX] 퀘스트 {q.Id} {q.Title} 의 대사({kind})가 quest_dialogs.csv 에 없음 — 단추만 보임");
            _layer.style.display = DisplayStyle.Flex;
            _layer.BringToFront();
            Show();
        }

        /// <summary>사용자가 닫음 (X · ESC) — 수락 쪽이면 받지 않은 것 = 거절 (OnOfferDeclined)</summary>
        void UserClose()
        {
            if (Visible && _mode == Mode.Offer && _q != null) OnOfferDeclined?.Invoke(_q, _npcId);
            Close();
        }

        public void Close()
        {
            if (!Visible) return;
            _layer.style.display = DisplayStyle.None;
            _tip?.Hide();
            _mode = Mode.None;
            _q = null;
            OnClosed?.Invoke();
        }

        /// <summary>보상 칸 마우스 올림 = 아이템 설명창 (피드백 18 — 원작 같은 설명창, 개수 = 보상 개수)</summary>
        void ShowRewardTip(int slot, VisualElement cell)
        {
            var rw = _q != null && Visible ? _q.Rewards.Find(x => x.Slot == slot) : null;
            if (rw == null || _tip == null) { _tip?.Hide(); return; }
            _tip.ShowItem(new GhostX.Shared.Net.ItemSlotInfo { ItemId = rw.ItemId, Count = Math.Max(1, rw.Count) }, Viewer?.Invoke(), cell.worldBound,
                null, GhostX.Client.Net.ItemExtraCache.FromQuestReward(rw));   // 원작 보상 고정 속성(list_quest_item — 565 · 615 선택 보상 칸마다 다른 옵션, 40 문서 §7)
        }

        int PageCount => Math.Max(1, _pages.Count + (_rewardPage ? 1 : 0));
        bool NeedPick => _q != null && _q.SelCount > 0 && _q.SelCount < _q.Rewards.Count;

        void Show()
        {
            _pageNo = Mathf.Clamp(_pageNo, 0, PageCount - 1);
            bool reward = _rewardPage && _pageNo == _pages.Count;
            bool last = _pageNo >= PageCount - 1;
            _tip?.Hide();   // 쪽이 바뀌면 보상 칸 설명창을 닫음
            GhostX.Client.Quest.StoryQuestLabel.SetTitle(_p, "ID_DLG_TXT_TITLE", _q, QuestRules.Plain(_q.Title));   // 메인스토리 태그 (STORY)
            foreach (var id in RewardIds) _p.Show(id, reward);
            if (reward) ShowReward();
            QuestPageDef pg = !reward && _pageNo < _pages.Count ? _pages[_pageNo] : null;
            var sp = pg != null ? PicOf(pg) : null;
            if (_pic != null)
            {
                _p.SetSprite("ID_DLG_SPR_PIC", sp);
                _pic.style.display = sp != null ? DisplayStyle.Flex : DisplayStyle.None;
            }
            _page.style.width = sp != null ? 356 : 492;   // 그림(406~) 왼쪽까지 (추정)
            _page.style.display = reward ? DisplayStyle.None : DisplayStyle.Flex;
            _page.text = pg != null ? NpcDialogPanel.ToRich(QuestRules.Format(pg.Text, PlayerName)) : "";

            foreach (var b in Buttons) _p.Show(b, false);
            _p.Show("ID_DLG_BTN_PREV", _pageNo > 0);
            if (!last) _p.Show("ID_DLG_BTN_NEXT", true);
            else if (_mode == Mode.Offer) { _p.Show("ID_DLG_BTN_REFUSE", true); _p.Show("ID_DLG_BTN_ACCEPT", true); }
            else _p.Show("ID_DLG_BTN_OK", true);
        }

        /// <summary>쪽 그림: pic 파일(소문자) + "x y w h" (원본 px) → 잘라 쓰기. 그림이 없으면 Error (HudArt.Tex 가 남김)</summary>
        static Sprite PicOf(QuestPageDef pg)
        {
            if (string.IsNullOrEmpty(pg.Pic)) return null;
            var r = pg.PicRect.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (r.Length < 4 || !int.TryParse(r[0], out var x) || !int.TryParse(r[1], out var y) || !int.TryParse(r[2], out var w) || !int.TryParse(r[3], out var h))
            {
                Debug.LogError($"[GhostX] 퀘스트 대화 그림 칸 '{pg.PicRect}' 을 못 읽음 ({pg.Pic})");
                return null;
            }
            return HudArt.Crop(HudArt.Key(pg.Pic), x, y, x + w, y + h);
        }

        /// <summary>
        /// 피드백 #46 (12-01 「퀘스트 보상에서 칸과 아이콘의 위치가 맞지 않아」): 한국판 dlg.xml 보상 칸 좌표가 칸 테두리(BACK, cash_01 62×58)와 아이콘(50×50)끼리 어긋남.
        ///   돈: 테두리 BACK4 190~252 (가운데 221) 인데 아이콘 MONEY 180~230 (가운데 205) · 글 「돈 보상」 132~232 (가운데 182) · 값 138~238 (가운데 188) → 아이콘이 테두리 왼쪽으로 16px 삐져나옴 (스크린샷 그대로).
        ///   그 밖: 경험치 아이콘 가로 +1 · 아이템 칸 1·2 아이콘 세로 +1 · 칸 2 가로 +1 (원작 xml 그대로면 1px 치우침).
        /// → 원작 테두리 그림(BACK) 자리는 그대로 두고 아이콘을 테두리 한가운데로, 돈 글 · 값은 돈 테두리 가운데 기준으로(경험치 칸과 같은 규칙 — 글 · 값 가운데 = 테두리 가운데 63).
        ///   개수 글(CNT, 오른쪽 맞춤)은 원작처럼 아이콘 오른쪽 아래: 오른쪽 끝 = 아이콘 오른쪽 + 2 (원작 CNT1 349 = 아이콘 347 + 2), 아래 끝 = 아이콘 아래 + 5 (원작 145 = 140 + 5).
        /// 근거 · 비교 그림: 22-퀘스트_시스템.md §7-3 (#46)
        /// </summary>
        void AlignRewardCells()
        {
            CenterIn("ID_DLG_SPR_REWARD1", "ID_DLG_SPR_REWARD_BACK0", "ID_DLG_TXT_REWARD_CNT1");
            CenterIn("ID_DLG_SPR_REWARD2", "ID_DLG_SPR_REWARD_BACK1", "ID_DLG_TXT_REWARD_CNT2");
            CenterIn("ID_DLG_SPR_REWARD3", "ID_DLG_SPR_REWARD_BACK2", "ID_DLG_TXT_REWARD_CNT3");
            CenterIn("ID_DLG_SPR_REWARD_EXP", "ID_DLG_SPR_REWARD_BACK3", null);
            CenterIn("ID_DLG_SPR_REWARD_MONEY", "ID_DLG_SPR_REWARD_BACK4", null);
            var back = _p.Get("ID_DLG_SPR_REWARD_BACK4");
            if (back == null) return;
            float cx = Px(back.style.left) + Px(back.style.width) * 0.5f;
            foreach (var id in new[] { "ID_DLG_TXT_REWARD_MONEY", "ID_DLG_TXT_REWARD_MONEY_VALUE" })
            {
                var l = _p.Get(id);
                if (l == null) { Debug.LogError($"[GhostX] dlg.xml 에 {id} 가 없음 — 돈 보상 글 자리를 못 맞춤"); continue; }
                float w = Px(l.style.width);
                l.style.left = cx - w * 0.5f;   // 가운데 맞춤 글(원작 align 1) — 칸 폭은 그대로
            }
        }

        static float Px(StyleLength s) => s.value.value;

        void CenterIn(string iconId, string backId, string cntId)
        {
            var icon = _p.Get(iconId); var back = _p.Get(backId);
            if (icon == null || back == null) { Debug.LogError($"[GhostX] dlg.xml 보상 칸 {iconId} / {backId} 가 없음 — 아이콘 자리를 못 맞춤"); return; }
            float iw = Px(icon.style.width), ih = Px(icon.style.height);
            float left = Mathf.Round(Px(back.style.left) + (Px(back.style.width) - iw) * 0.5f);
            float top = Mathf.Round(Px(back.style.top) + (Px(back.style.height) - ih) * 0.5f);
            icon.style.left = left; icon.style.top = top;
            var cnt = cntId != null ? _p.Get(cntId) : null;
            if (cnt != null)
            {
                cnt.style.left = left + iw + 2f - Px(cnt.style.width);
                cnt.style.top = top + ih + 5f - Px(cnt.style.height);
            }
        }

        void ShowReward()
        {
            _p.SetText("ID_DLG_TXT_REWARD_EXP_VALUE", $"{_q.Exp}Exp");     // 원작 xml 견본 "20Exp"
            _p.SetText("ID_DLG_TXT_REWARD_MONEY_VALUE", $"{_q.Money}원");   // 원작 xml 견본 "10원"
            for (int i = 0; i < 3; i++)
            {
                var rw = _q.Rewards.Find(x => x.Slot == i + 1);
                if (_rewardIcon[i] != null)
                {
                    var icon = rw != null ? InventoryPanel.ItemIcon(rw.ItemId) : null;
                    _rewardIcon[i].style.backgroundImage = icon != null ? new StyleBackground(icon) : new StyleBackground(StyleKeyword.None);
                }
                _p.Show($"ID_DLG_SPR_REWARD{i + 1}", rw != null);
                _p.Show($"ID_DLG_TXT_REWARD_CNT{i + 1}", rw != null);
                _p.SetText($"ID_DLG_TXT_REWARD_CNT{i + 1}", rw != null ? rw.Count.ToString() : "");
                if (rw != null && !ClientData.Data.Items.ContainsKey(rw.ItemId))
                    Debug.LogError($"[GhostX] 퀘스트 {_q.Id} 보상 아이템 {rw.ItemId} 이 items.csv 에 없음 (서버도 완료 거절)");
            }
            _p.Show("ID_DLG_TXT_REWARD_ITEM_COMMENT", NeedPick);
            _p.SetText("ID_DLG_TXT_REWARD_ITEM_COMMENT", NeedPick ? $"아이템 중 보상을 {_q.SelCount}개 선택할 수 있습니다." : "");   // 한국판 dlg.xml 문장 (숫자만 sel_count)
            _p.Show("ID_DLG_SPR_REWARD_SEL", NeedPick && _pick > 0);
            PlaceSel();
        }

        void Pick(int slot)
        {
            if (_mode != Mode.Finish || !NeedPick || !_q.Rewards.Exists(r => r.Slot == slot)) return;
            GxAudio.Play("ui_btn_01");
            _pick = slot;
            _p.Show("ID_DLG_SPR_REWARD_SEL", true);
            PlaceSel();
        }

        /// <summary>선택 틀(SPR_REWARD_SEL 79×73)을 고른 칸 바탕(62×58) 가운데로</summary>
        void PlaceSel()
        {
            var sel = _p.Get("ID_DLG_SPR_REWARD_SEL");
            var back = _pick > 0 ? _p.Get($"ID_DLG_SPR_REWARD_BACK{_pick - 1}") : null;
            if (sel == null || back == null) return;
            float bl = back.style.left.value.value, bt = back.style.top.value.value, bw = back.style.width.value.value, bh = back.style.height.value.value;
            float sw = sel.style.width.value.value, sh = sel.style.height.value.value;
            sel.style.left = bl + (bw - sw) / 2f;
            sel.style.top = bt + (bh - sh) / 2f;
        }

        void Ok()
        {
            if (_mode == Mode.Finish && _q != null)
            {
                if (NeedPick && _pick == 0)
                {
                    // 고르기 전: 보상 쪽에 머묾 (원작 거절 문구 못 찾음 — 보상 칸의 "N개 선택할 수 있습니다." 가 안내)
                    _pageNo = PageCount - 1; Show();
                    Debug.Log($"[GhostX] 퀘스트 {_q.Id} 완료: 선택 보상을 먼저 고름");
                    return;
                }
                var picks = NeedPick ? new[] { (byte)_pick } : Array.Empty<byte>();
                OnComplete?.Invoke(_q, _npcId, picks);
                Close();
                return;
            }
            Close();
        }

        /// <summary>ESC = 닫기 (NPC 대화창과 같게). QA-25 「퀘스트 확인 : Enter」 — Enter · D = [다음] / [수락] / [확인]</summary>
        public void Tick()
        {
            if (!Visible) return;
            var kb = Keyboard.current;
            if (kb == null) return;
            if (kb.escapeKey.wasPressedThisFrame) { UserClose(); return; }
            // 원작 대화창 키 0x711fb0: Enter(0xd) · D(key_ensure) → [다음](0x1651) · [확인](0x164f). 마지막 쪽 [수락]도 Enter 로 (한국판 도움말 「퀘스트 확인」 — 추정)
            bool ok = kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame || kb.dKey.wasPressedThisFrame;
            if (!ok || Time.frameCount == _keyOpenFrame || Time.frameCount == NpcDialogPanel.KeyEnterFrame) return;
            NpcDialogPanel.KeyEnterFrame = Time.frameCount;
            GxAudio.Play("ui_btn_01");
            if (_pageNo < PageCount - 1) { _pageNo++; Show(); }
            else if (_mode == Mode.Offer) { if (_q != null) OnAccept?.Invoke(_q, _npcId); }
            else Ok();
        }

        int _keyOpenFrame = -1;
    }
}
