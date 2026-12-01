using System;
using System.Collections.Generic;
using GhostX.Client.Audio;
using GhostX.Client.Town;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// 휴대폰 퀘스트 창 (원작 phone_quest.xml 8190). 근거 22-퀘스트_시스템.md §7-2 · §4-9.
    /// - 목록 LST_QUEST (31,101~271,241): 묶음 머리 "일반퀘스트"(s_00592) · "미션N. 미션이름"(s_00593), 그 아래 진행 중 퀘스트 제목 (색 = 진행창 규칙 0x70c4ed).
    /// - 고른 퀘스트: 목표 3줄 TXT_ORDER1~3 (dlgOrder + (현재/목표)), 보상 HIS_REWARD "경험치 %d"(s_00596) · "돈 %d"(s_00597) + 아이템 칸 SPR_ITEM1~3,
    ///   남은 시간 TXT_TIME(시간 제한 퀘스트만), [포기] BTN_GIVEUP = "[ 제목 ]\n이 퀘스트를 포기하시겠습니까?"(s_00594) 확인 뒤 포기. 원작은 실패(상태 5)만, 아니면 "실패한 퀘스트만 포기가 가능합니다."(s_00595)
    ///   → 사용자 결정(12-01, 피드백 #32): 원작은 실패 시에만 → 언제든 포기 가능 (진행 · 달성 · 실패 모두, QuestRules.CanGiveUp),
    ///   [연락] BTN_CALL = finish/phone=1 이고 달성(4)일 때 휴대폰 보고 (추정 — 한국판 phone_quest.xml 에만 있는 단추).
    /// - BTN_STAGEMAP = 원작 그림 「진행창」 → 퀘스트 진행창 켜고 끄기(OnStageMap, 중국판 0x480d2e), BTN_REPEAT = 「다시듣기」 → 고른 퀘스트 dlgQuest 를
    ///   상세 창(QuestDetailPanel, phone_questdetail.xml)으로 (OnRepeat, 중국판 0x498840). 근거 22 문서 §13 (PARTYQ 2026-11-29).
    /// 여는 키: L (원작 도움말 s_01459 "퀘스트 L·End" — 진행창인지 이 창인지 미확인, 추정)
    /// </summary>
    public sealed class QuestPhonePanel
    {
        const string Xml = "phone_quest.xml";
        static readonly string[] Hidden =
        {
            "ID_PHONEQUEST_SPR_OVER", "ID_PHONEQUEST_SPR_CLICK", "ID_PHONEQUEST_SPR_FOLDER",
        };
        const float RowH = 17f;   // 원작 SPR_FOLDER·OVER 높이 (28,97~276,114)

        readonly VisualElement _root, _layer;
        readonly OriginalPanel _p;
        readonly ScrollView _list;
        readonly VisualElement[] _itemIcon = new VisualElement[3];
        /// <summary>보상 칸 설명창 (피드백 18)</summary>
        readonly ItemTip _tip;
        /// <summary>내 캐릭터 (설명창 성별 · 레벨 빨강 · 세트 낀 수)</summary>
        public Func<GhostX.Client.Net.SessionState> Viewer;
        readonly ConfirmBox _confirm;
        readonly Func<GhostX.Client.Quest.QuestLog> _log;
        readonly Func<int> _level;
        int _sel;
        int _drawn = -1;

        public Action<int> OnGiveUp;
        /// <summary>휴대폰 보고 (퀘스트) → 완료 대화(NPC 0)</summary>
        public Action<QuestDef> OnCall;
        /// <summary>전화 온(제안받은) 퀘스트 다시 받기 → 수락 대화(NPC 0). 리메이크 묶음 "전화 온 퀘스트" (사용자 지정 2026-11-28: 전화는 한 번만 자동, 거절해도 여기서 다시)</summary>
        public Action<QuestDef> OnReaccept;
        public Action<string> OnNotice;
        /// <summary>[다시듣기] — 고른 퀘스트 (PARTYQ: 상세 창)</summary>
        public Action<QuestDef> OnRepeat;
        /// <summary>[진행창] — 퀘스트 진행창 켜고 끄기 (PARTYQ)</summary>
        public Action OnStageMap;

        public bool Visible => _layer.style.display == DisplayStyle.Flex;

        public QuestPhonePanel(VisualElement root, Func<GhostX.Client.Quest.QuestLog> log, Func<int> level)
        {
            _root = root; _log = log; _level = level;
            _layer = new VisualElement { name = "quest-phone", pickingMode = PickingMode.Ignore };
            _layer.style.position = Position.Absolute;
            _layer.style.left = 0; _layer.style.top = 0; _layer.style.right = 0; _layer.style.bottom = 0;
            _layer.style.display = DisplayStyle.None;
            root.Add(_layer);
            _confirm = new ConfirmBox(root);

            _p = new OriginalPanel(_layer, Xml, Hidden);
            if (!_p.Loaded) { Debug.LogError("[GhostX] 원작 휴대폰 퀘스트 창(phone_quest.xml) 없음 → python -I tools/ui/import_hud_assets.py"); return; }
            _p.Show("ID_PHONEQUEST_LST_QUEST", false);
            _list = new ScrollView(ScrollViewMode.Vertical) { pickingMode = PickingMode.Position };
            _list.style.position = Position.Absolute;
            _list.style.left = 31; _list.style.top = 101; _list.style.width = 240; _list.style.height = 140;
            _list.verticalScrollerVisibility = ScrollerVisibility.Hidden;
            _list.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            _p.Root.Add(_list);
            for (int i = 0; i < 3; i++)
            {
                var cell = _p.Get($"ID_PHONEQUEST_SPR_ITEM{i + 1}");
                if (cell == null) continue;
                _p.SetSprite($"ID_PHONEQUEST_SPR_ITEM{i + 1}", null);
                // 피드백 #46: 원작 xml 아이콘 칸(45×45)이 칸 바탕 BG1~3(58×53) 가운데보다 1~2px 왼쪽 위 → 바탕 가운데로 (대화창 보상 칸과 같은 규칙)
                var bg = _p.Get($"ID_PHONEQUEST_SPR_BG{i + 1}");
                if (bg != null)
                {
                    cell.style.left = Mathf.Round(bg.style.left.value.value + (bg.style.width.value.value - cell.style.width.value.value) * 0.5f);
                    cell.style.top = Mathf.Round(bg.style.top.value.value + (bg.style.height.value.value - cell.style.height.value.value) * 0.5f);
                }
                else Debug.LogError($"[GhostX] phone_quest.xml 에 ID_PHONEQUEST_SPR_BG{i + 1} 가 없음 — 보상 아이콘 자리를 못 맞춤");
                var icon = new VisualElement { pickingMode = PickingMode.Ignore };
                icon.style.position = Position.Absolute; icon.style.left = 0; icon.style.top = 0; icon.style.right = 0; icon.style.bottom = 0;
                icon.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
                cell.Add(icon);
                _itemIcon[i] = icon;
                // 보상 칸 마우스 올림 = 아이템 설명창 (가방과 같은 InventoryPanel.Describe — 피드백 18)
                int slot = i + 1;
                cell.pickingMode = PickingMode.Position;
                cell.RegisterCallback<PointerEnterEvent>(_ => ShowRewardTip(slot, cell));
                cell.RegisterCallback<PointerLeaveEvent>(_ => _tip?.Hide());
            }
            _tip = new ItemTip(root);
            _p.OnClick("ID_PHONEQUEST_BTN_CLOSE", () => { GxAudio.Play("ui_btn_01"); SetVisible(false); });
            _p.OnClick("ID_PHONEQUEST_BTN_GIVEUP", GiveUp);
            _p.OnClick("ID_PHONEQUEST_BTN_CALL", Call);
            _p.OnClick("ID_PHONEQUEST_BTN_STAGEMAP", () =>
            {
                GxAudio.Play("ui_btn_01");
                if (OnStageMap != null) OnStageMap(); else Debug.LogError("[GhostX] 휴대폰 퀘스트 [진행창]: 연결 없음 (TownController.PartyQ)");
            });
            _p.OnClick("ID_PHONEQUEST_BTN_REPEAT", () =>
            {
                GxAudio.Play("ui_btn_01");
                if (_sel == 0 || !ClientData.Data.Quests.TryGetValue(_sel, out var q)) return;   // 고른 퀘스트가 없으면 아무것도 안 함 (원작 0x498873)
                if (OnRepeat != null) OnRepeat(q); else Debug.LogError("[GhostX] 휴대폰 퀘스트 [다시듣기]: 연결 없음 (TownController.PartyQ)");
            });
            root.RegisterCallback<GeometryChangedEvent>(_ => Relayout());
            Relayout();
        }

        void Relayout()
        {
            float w = _root.layout.width, h = _root.layout.height;
            if (float.IsNaN(w) || w <= 0 || h <= 0 || !_p.Loaded) return;
            _p.Layout(w, h, Mathf.Clamp(h / 1080f, 0.6f, 2f));
        }

        public void Toggle() => SetVisible(!Visible);

        public void SetVisible(bool on)
        {
            if (!_p.Loaded) { if (on) Debug.LogError("[GhostX] 휴대폰 퀘스트 창을 열 수 없음 (phone_quest.xml 반입 안 됨)"); return; }
            _layer.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            if (on) { _layer.BringToFront(); _drawn = -1; Refresh(); }
            else _tip?.Hide();
        }

        /// <summary>고른 퀘스트의 보상 칸 설명창 (피드백 18)</summary>
        void ShowRewardTip(int slot, VisualElement cell)
        {
            QuestDef q = null;
            if (Visible && _sel != 0) ClientData.Data.Quests.TryGetValue(_sel, out q);
            var rw = q?.Rewards.Find(x => x.Slot == slot);
            if (rw == null || _tip == null) { _tip?.Hide(); return; }
            _tip.ShowItem(new ItemSlotInfo { ItemId = rw.ItemId, Count = Math.Max(1, rw.Count) }, Viewer?.Invoke(), cell.worldBound,
                null, GhostX.Client.Net.ItemExtraCache.FromQuestReward(rw));   // 원작 보상 고정 속성 (list_quest_item, 40 문서 §7)
        }

        /// <summary>기록이 바뀌면 다시 그림 (매 프레임 Tick 이 Version 으로 확인), 시간은 매 프레임</summary>
        public void Tick()
        {
            if (!Visible) return;
            var kb = Keyboard.current;
            if (kb != null && kb.escapeKey.wasPressedThisFrame && !_confirm.Visible) { SetVisible(false); return; }
            var log = _log();
            if (log.Version != _drawn) Refresh();
            int remain = _sel != 0 ? log.Remain(_sel) : -1;
            _p.Show("ID_PHONEQUEST_TXT_TIME", remain >= 0);
            _p.Show("ID_PHONEQUEST_SPR_CLOCK", remain >= 0);
            if (remain >= 0) _p.SetText("ID_PHONEQUEST_TXT_TIME", Hms(remain));
        }

        public static string Hms(int s) => $"{s / 3600:00}:{s / 60 % 60:00}:{s % 60:00}";

        void Refresh()
        {
            var log = _log();
            _drawn = log.Version;
            var d = ClientData.Data;
            _list.Clear();
            // 묶음: 일반 (missioncode 0) → 미션 번호 순
            var groups = new SortedDictionary<int, List<QuestDef>>();
            foreach (var id in log.Active.Keys)
            {
                if (!d.Quests.TryGetValue(id, out var q)) { Debug.LogError($"[GhostX] 진행 중 퀘스트 {id} 의 정의가 quests.csv 에 없음"); continue; }
                if (!groups.TryGetValue(q.Mission, out var l)) groups[q.Mission] = l = new List<QuestDef>();
                l.Add(q);
            }
            var offered = log.OfferedAcceptable(d, _level());
            if (_sel != 0 && !log.Active.ContainsKey(_sel) && !offered.Exists(x => x.Id == _sel)) _sel = 0;
            foreach (var g in groups)
            {
                string head = g.Key == 0 ? "일반퀘스트"
                    : d.Missions.TryGetValue(g.Key, out var mi) ? (g.Key < 1000 ? $"미션{g.Key}. {mi.Title}" : mi.Title) : $"미션{g.Key}";
                _list.Add(Row(head, new Color(0.89f, 0.99f, 0.8f), null));
                g.Value.Sort((a, b) => a.Id.CompareTo(b.Id));
                foreach (var q in g.Value)
                {
                    if (_sel == 0) _sel = q.Id;
                    var c = QuestRules.TitleColor(q, _level());
                    _list.Add(Row("  " + GhostX.Client.Quest.StoryQuestLabel.Rich(q, QuestRules.Plain(q.Title)),Argb(c), q));
                }
            }
            if (offered.Count > 0)
            {
                _list.Add(Row("전화 온 퀘스트", new Color(0.89f, 0.99f, 0.8f), null));   // 리메이크 묶음 (원작 문구 없음)
                foreach (var q in offered)
                {
                    if (_sel == 0) _sel = q.Id;
                    _list.Add(Row("  " + GhostX.Client.Quest.StoryQuestLabel.Rich(q, QuestRules.Plain(q.Title)),Argb(QuestRules.TitleColor(q, _level())), q));
                }
            }
            ShowSelected();
        }

        VisualElement Row(string text, Color color, QuestDef q)
        {
            var row = new VisualElement { pickingMode = PickingMode.Position };
            row.style.height = RowH; row.style.flexShrink = 0;
            if (q != null && q.Id == _sel) row.style.backgroundColor = new Color(1f, 1f, 1f, 0.12f);
            var l = new Label(text) { pickingMode = PickingMode.Ignore, enableRichText = true };   // 메인스토리 태그 색 (STORY — StoryQuestLabel)
            l.style.fontSize = 12; l.style.color = color; l.style.unityTextAlign = TextAnchor.MiddleLeft;
            l.style.marginTop = 0; l.style.marginBottom = 0; l.style.paddingLeft = 2;
            // 한 줄 고정 + 칸보다 길면 그 줄만 글자 축소 ([메인스토리] 태그로 길어진 제목 — 최장 「여기서도 반성문에서…」, STORY 측정 11.6px 면 맞음)
            l.style.whiteSpace = WhiteSpace.NoWrap; l.style.overflow = Overflow.Hidden;
            l.RegisterCallback<GeometryChangedEvent>(_ => StoryRowFit(l));
            row.Add(l);
            if (q != null)
                row.RegisterCallback<PointerDownEvent>(e =>
                {
                    if (e.button != 0) return;
                    GxAudio.Play("ui_btn_01");
                    _sel = q.Id; _drawn = -1; Refresh();
                    e.StopPropagation();
                });
            return row;
        }

        /// <summary>목록 한 줄이 칸 폭을 넘으면 0.5px 씩 줄임 (하한 9px — UIBIG MinFontPx 와 같음)</summary>
        static void StoryRowFit(Label l)
        {
            float w = l.resolvedStyle.width - l.resolvedStyle.paddingLeft;
            if (float.IsNaN(w) || w <= 2f || string.IsNullOrEmpty(l.text)) return;
            float cur = l.resolvedStyle.fontSize;
            if (float.IsNaN(cur) || cur <= 0f) return;
            var m = l.MeasureTextSize(l.text, 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined);
            if (float.IsNaN(m.x) || m.x <= 0f) return;
            float need12 = m.x * 12f / cur;   // 원래 크기 12 에서 필요한 폭 (폭은 글자 크기에 비례)
            float size = need12 <= w ? 12f : Mathf.Max(9f, Mathf.Floor(12f * w / need12 * 2f) / 2f);   // 0.5px 단위 내림
            if (Mathf.Abs(size - cur) > 0.01f) l.style.fontSize = size;
        }

        static Color Argb(uint c) => new Color(((c >> 16) & 0xff) / 255f, ((c >> 8) & 0xff) / 255f, (c & 0xff) / 255f, ((c >> 24) & 0xff) / 255f);

        void ShowSelected()
        {
            var log = _log();
            QuestDef q = null;
            if (_sel != 0) ClientData.Data.Quests.TryGetValue(_sel, out q);
            for (int i = 1; i <= 3; i++)
            {
                var o = q?.Objective(i);
                string t = o == null || string.IsNullOrEmpty(o.OrderText) ? "" : QuestRules.Plain(o.OrderText);
                if (o != null && t.Length > 0 && o.Type != 4 && o.Count > 0) t += $" ({log.Count(q.Id, i)}/{o.Count})";
                _p.SetText($"ID_PHONEQUEST_TXT_ORDER{i}", t);
                _p.Show($"ID_PHONEQUEST_SPR_ORDER{i}", t.Length > 0);
            }
            var his = _p.Get<ScrollView>("ID_PHONEQUEST_HIS_REWARD");
            if (his != null)
            {
                his.Clear();
                if (q != null)
                {
                    if (q.Exp > 0) his.Add(Line($"경험치 {q.Exp}"));   // s_00596
                    if (q.Money > 0) his.Add(Line($"돈 {q.Money}"));   // s_00597
                }
            }
            for (int i = 0; i < 3; i++)
            {
                var rw = q?.Rewards.Find(x => x.Slot == i + 1);
                var icon = rw != null ? InventoryPanel.ItemIcon(rw.ItemId) : null;
                if (_itemIcon[i] != null) _itemIcon[i].style.backgroundImage = icon != null ? new StyleBackground(icon) : new StyleBackground(StyleKeyword.None);
            }
            bool offeredSel = q != null && log.State(q.Id) == QuestState.None && log.Offered.Contains(q.Id);
            bool call = q != null && q.FinishPhone && log.State(q.Id) == QuestState.Ready;
            _p.Show("ID_PHONEQUEST_BTN_CALL", call || offeredSel);
            _p.SetText("ID_PHONEQUEST_TXT_CALL", call ? $"{GhostX.Client.Quest.QuestNames.Npc(q.FinishNpc)}에게 연락한다."
                : offeredSel ? $"{GhostX.Client.Quest.QuestNames.Npc(q.AcceptNpc)}에게 다시 연락한다." : "");   // 다시 받기 = 리메이크 문구
            _p.Show("ID_PHONEQUEST_BTN_GIVEUP", q != null && !offeredSel);
        }

        static Label Line(string s)
        {
            var l = new Label(s) { pickingMode = PickingMode.Ignore };
            l.style.fontSize = 12; l.style.color = Color.white; l.style.marginTop = 0; l.style.marginBottom = 0;
            return l;
        }

        void GiveUp()
        {
            GxAudio.Play("ui_btn_01");
            if (_sel == 0 || !ClientData.Data.Quests.TryGetValue(_sel, out var q)) return;
            // 원작은 실패(상태 5)만 — 아니면 "실패한 퀘스트만 포기가 가능합니다."(s_00595).
            // 사용자 결정(12-01, 피드백 #32): 원작은 실패 시에만 → 언제든 포기 가능 (진행 · 달성 · 실패 구분 없음, 서버와 같은 QuestRules.CanGiveUp)
            if (!QuestRules.CanGiveUp(_log().State(_sel))) { OnNotice?.Invoke("퀘스트 포기가 불가능합니다."); return; }   // 받은 퀘스트가 아님 (s_01959)
            int id = _sel;
            _confirm.Ask($"[ {QuestRules.Plain(q.Title)} ]\n이 퀘스트를 포기하시겠습니까?", () => OnGiveUp?.Invoke(id));   // s_00594
        }

        void Call()
        {
            GxAudio.Play("ui_btn_01");
            if (_sel == 0 || !ClientData.Data.Quests.TryGetValue(_sel, out var q)) return;
            var log = _log();
            if (log.State(_sel) == QuestState.None && log.Offered.Contains(_sel)) { OnReaccept?.Invoke(q); return; }
            if (!q.FinishPhone || log.State(_sel) != QuestState.Ready) return;
            OnCall?.Invoke(q);
        }
    }
}
