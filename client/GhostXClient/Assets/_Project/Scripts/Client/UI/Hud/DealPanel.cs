using System;
using System.Linq;
using GhostX.Client.Audio;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// 플레이어 거래 창 (원작 deal.xml ID_PARTITION_USERDEAL 65300, 26-거래_친구_마켓_크루.md §2).
    /// 왼쪽 = 상대(이름·6칸·돈·상태), 오른쪽 = 나(6칸·돈 입력·상태). 상태 글 "거래 대기중!!"(s_00148) · "거래 확인 완료!!"(s_00149).
    /// 같은 자리 단추: [대기](READYMINE) → 누르면 [확인](CONFIRMMINE, 양쪽 대기 뒤에만 누름).
    /// 올리기 = 원작 그대로 가방 아이템을 거래 창에 끌어다 놓기 (s_01474 "즉시 거래: 아이템 드래그 앤 드랍" — 가방 InventoryPanel.OnDropElsewhere → TryDrop).
    /// 대기 풀기 = Ctrl + 왼 클릭 (s_01474 "거래 대기 취소: Ctrl + 왼 클릭"). 내 칸 클릭 = 내리기. 대기 뒤 바꾸려면 s_00152 물음 → 대기 풀기. 닫기 = 올린 것이 있으면 s_00150 물음.
    /// </summary>
    public sealed class DealPanel
    {
        const string Xml = "deal.xml";
        readonly VisualElement _root, _layer;
        readonly OriginalPanel _p;
        readonly SocialMsgBox _box;
        readonly Label[] _mineCnt = new Label[6], _otherCnt = new Label[6];
        S2C_TradeState _st = new S2C_TradeState();

        public Action<byte, long, int> OnOffer;
        public Action<long> OnGold;
        public Action<bool> OnReady;
        public Action OnConfirm, OnCancel;
        public bool Visible => _layer.style.display == DisplayStyle.Flex;
        public bool Typing => Visible && SocialKit.AnyFocused(_layer);

        public DealPanel(VisualElement root, SocialMsgBox box)
        {
            _root = root; _box = box;
            _layer = SocialKit.Layer(root, "deal");
            _p = new OriginalPanel(_layer, Xml);
            if (!_p.Loaded) { Debug.LogError("[GhostX] 원작 거래 창(deal.xml) 없음 → python -I tools/ui/import_hud_assets.py"); return; }
            SocialKit.Dark(_p, "ID_USERDEAL_SPR_BACK");
            for (int i = 0; i < 6; i++)
            {
                int slot = i;
                var m = _p.Get($"ID_USERDEAL_SPR_MINE{i + 1}");
                var o = _p.Get($"ID_USERDEAL_SPR_OTHER{i + 1}");
                if (m != null) { _mineCnt[i] = SocialKit.CountOn(m); SocialKit.PaintItem(m, 0, 0); }
                if (o != null) { _otherCnt[i] = SocialKit.CountOn(o); SocialKit.PaintItem(o, 0, 0); }
                _p.OnClick($"ID_USERDEAL_SPR_MINE{i + 1}", () => RemoveSlot((byte)slot));
                _p.Get<Label>($"ID_USERDEAL_TXT_MINE{i + 1}")?.style.SetWrap();
                _p.Get<Label>($"ID_USERDEAL_TXT_OTHER{i + 1}")?.style.SetWrap();
            }
            _p.OnClick("ID_USERDEAL_BTN_READYMINE", () => { GxAudio.Play("ui_btn_01"); OnReady?.Invoke(true); });
            _p.OnClick("ID_USERDEAL_BTN_CONFIRMMINE", () =>
            {
                GxAudio.Play("ui_btn_01");
                if (_st.Other.Ready && !_st.Mine.Confirmed) OnConfirm?.Invoke();
            });
            _p.OnClick("ID_USERDEAL_BTN_CLOSE", AskClose);
            var money = _p.Get<TextField>("ID_USERDEAL_EDT_MONEY");
            if (money != null)
            {
                money.maxLength = 11;
                money.RegisterCallback<KeyDownEvent>(e => { if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) { SendMoney(); money.Blur(); } });
                money.RegisterCallback<FocusOutEvent>(_ => SendMoney());
            }
            var msg = _p.Get<Label>("ID_USERDEAL_TXT_MSG");
            if (msg != null) { msg.style.whiteSpace = WhiteSpace.Normal; msg.style.overflow = Overflow.Visible; }
            _p.SetText("ID_USERDEAL_TXT_MSG", "거래 대기 취소: Ctrl + 왼 클릭\n즉시 거래: 아이템 드래그 앤 드랍");   // s_01474 그대로
            // 원작 s_01474: 창 위 Ctrl + 왼 클릭 = 거래 대기 취소 (확인 뒤엔 못 바꿈 s_00151)
            _p.Root.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 0 || !e.ctrlKey || !_st.Mine.Ready) return;
                e.StopPropagation();
                if (_st.Mine.Confirmed) { _box.Tell("거래 내용을 변경할 수 없습니다."); return; }   // s_00151
                GxAudio.Play("ui_btn_01");
                OnReady?.Invoke(false);
            }, TrickleDown.TrickleDown);
            SocialKit.AutoLayout(root, () => new[] { _p });
        }

        public void Open(string partner)
        {
            if (!_p.Loaded) return;
            _st = new S2C_TradeState();
            _p.SetText("ID_USERDEAL_TXT_NAMEOTHER", partner);
            _p.SetText("ID_USERDEAL_TXT_NAMEMINE", NetName);
            var money = _p.Get<TextField>("ID_USERDEAL_EDT_MONEY");
            money?.SetValueWithoutNotify("0");
            Refresh();
            _layer.style.display = DisplayStyle.Flex;
            _layer.BringToFront();
        }

        /// <summary>내 이름 (TownController 가 채움)</summary>
        public string NetName = "";

        public void Close() => _layer.style.display = DisplayStyle.None;

        public void SetState(S2C_TradeState st)
        {
            _st = st ?? new S2C_TradeState();
            Refresh();
        }

        void Refresh()
        {
            if (!_p.Loaded) return;
            for (int i = 0; i < 6; i++)
            {
                var m = _st.Mine.Items.FirstOrDefault(x => x.Slot == i);
                var o = _st.Other.Items.FirstOrDefault(x => x.Slot == i);
                SocialKit.PaintItem(_p.Get($"ID_USERDEAL_SPR_MINE{i + 1}"), m?.ItemId ?? 0, m?.Count ?? 0, _mineCnt[i]);
                SocialKit.PaintItem(_p.Get($"ID_USERDEAL_SPR_OTHER{i + 1}"), o?.ItemId ?? 0, o?.Count ?? 0, _otherCnt[i]);
                _p.SetTextEllipsis($"ID_USERDEAL_TXT_MINE{i + 1}", m != null ? $"{SocialKit.ItemName(m.ItemId)}{(m.Count > 1 ? $" {m.Count}개" : "")}" : "");
                _p.SetTextEllipsis($"ID_USERDEAL_TXT_OTHER{i + 1}", o != null ? $"{SocialKit.ItemName(o.ItemId)}{(o.Count > 1 ? $" {o.Count}개" : "")}" : "");
            }
            _p.SetText("ID_USERDEAL_TXT_MONEYOTHER", SocialKit.Won(_st.Other.Gold));   // 원작 견본 "333만 3333원" — 단위까지 (UIBIG: 숫자만이면 원인지 구분 안 됨)
            var money = _p.Get<TextField>("ID_USERDEAL_EDT_MONEY");
            if (money != null && money.panel?.focusController?.focusedElement != money) money.SetValueWithoutNotify(_st.Mine.Gold.ToString());
            _p.SetText("ID_USERDEAL_TXT_MSGMINE", _st.Mine.Confirmed ? "거래 확인 완료!!" : _st.Mine.Ready ? "거래 대기중!!" : "");
            _p.SetText("ID_USERDEAL_TXT_MSGOTHER", _st.Other.Confirmed ? "거래 확인 완료!!" : _st.Other.Ready ? "거래 대기중!!" : "");
            _p.Show("ID_USERDEAL_BTN_READYMINE", !_st.Mine.Ready);
            _p.Show("ID_USERDEAL_BTN_CONFIRMMINE", _st.Mine.Ready);
            var confirm = _p.Get("ID_USERDEAL_BTN_CONFIRMMINE");
            if (confirm != null) confirm.style.opacity = _st.Other.Ready && !_st.Mine.Confirmed ? 1f : 0.45f;
        }

        /// <summary>가방 칸을 거래 창 위에 놓음 → 내 빈 칸에 묶음째 올림 (원작 s_01474). 창 위가 아니면 false (가방이 다른 판정으로)</summary>
        public bool TryDrop(long uid, int count, Vector2 pos)
        {
            if (!Visible || !_p.Loaded) return false;
            if (!SocialKit.Over(_p.Get("ID_USERDEAL_SPR_BACK"), pos)) return false;
            AddItem(uid, count);
            return true;
        }

        /// <summary>빈 칸에 올리기</summary>
        public void AddItem(long uid, int count)
        {
            if (!Visible) return;
            if (_st.Mine.Ready) { AskUnready(); return; }
            for (byte i = 0; i < SocialRules.TradeSlots; i++)
                if (!_st.Mine.Items.Any(x => x.Slot == i)) { OnOffer?.Invoke(i, uid, count); return; }
        }

        void RemoveSlot(byte slot)
        {
            if (!_st.Mine.Items.Any(x => x.Slot == slot)) return;
            GxAudio.Play("ui_btn_01");
            if (_st.Mine.Confirmed) { _box.Tell("거래 내용을 변경할 수 없습니다."); return; }   // s_00151
            if (_st.Mine.Ready) { AskUnready(); return; }
            OnOffer?.Invoke(slot, 0, 0);
        }

        void AskUnready()
        {
            if (_st.Mine.Confirmed) { _box.Tell("거래 내용을 변경할 수 없습니다."); return; }
            _box.Ask("거래대기 내용을 수정하시겠습니까?", yes => { if (yes) OnReady?.Invoke(false); });   // s_00152
        }

        void SendMoney()
        {
            var money = _p.Get<TextField>("ID_USERDEAL_EDT_MONEY");
            if (money == null || !Visible) return;
            if (!long.TryParse(money.value.Replace(",", "").Trim(), out var g) || g < 0) g = 0;
            if (g == _st.Mine.Gold) return;
            if (_st.Mine.Ready) { money.SetValueWithoutNotify(_st.Mine.Gold.ToString()); AskUnready(); return; }
            if (g > SocialRules.TradeGoldMax) { _box.Tell("한번에 100억원까지 거래할 수 있습니다."); money.SetValueWithoutNotify(_st.Mine.Gold.ToString()); return; }   // s_00154
            OnGold?.Invoke(g);
        }

        void AskClose()
        {
            GxAudio.Play("ui_btn_01");
            if (_st.Mine.Items.Count > 0 || _st.Other.Items.Count > 0 || _st.Mine.Gold > 0 || _st.Other.Gold > 0)
                _box.Ask("현재 거래 대기중인 품목들이 있습니다.\n창을 닫으시겠습니까?", yes => { if (yes) OnCancel?.Invoke(); });   // s_00150
            else OnCancel?.Invoke();
        }

        public void Tick()
        {
            if (!Visible) return;
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb != null && kb.escapeKey.wasPressedThisFrame && !_box.Visible) AskClose();
        }
    }

    /// <summary>거래 창 전용 스타일 확장 (OriginalHud.cs 의 StyleExt 와 이름이 겹쳐 CS0101 — 이름 분리)</summary>
    static class DealStyleExt
    {
        public static void SetWrap(this IStyle s) { s.whiteSpace = WhiteSpace.Normal; s.unityTextAlign = TextAnchor.MiddleLeft; }
    }
}
