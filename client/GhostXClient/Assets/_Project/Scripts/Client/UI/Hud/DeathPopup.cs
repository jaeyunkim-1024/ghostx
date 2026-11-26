using System;
using GhostX.Shared.Rules;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// 원작 사망 창. 따로 된 창이 아니라 공용 메시지 상자 msgbox.xml (ID_PARTITION_MSGBOX 14000, petbank_02 배경 268×160,
    /// m_1 단추 예/아니오/확인/취소, 화면 가운데 (−140,−109)) 를 종류별로 띄운다.
    /// 근거 (중국판 hmzy.exe — 한국판 exe 는 보호되어 같은 엔진인 중국판을 따름): 01.Rebuild/03.원작_동작_분석/03-몬스터_전투_UI.md §7
    ///  - 사망 0x49c290: 부활 아이템이 있으면 종류 9 "부활 아이템을 사용하겠습니까?\n\n%d초 후 후송됩니다." [예][아니오]
    ///    없고 파티원이 있으면 종류 44 "구원을 기다립니다.\n\n%d초 후 후송됩니다." [취소]
    ///    혼자면 0x49c620 "후송됩니다." [확인] (레벨 10 초과면 "후송됩니다.\n%d의 후송 비용이 차감됩니다.")
    ///  - 갱신 0x72f6e0: 남은 초 = 15 − 경과 (정수로 자름). 15초가 되면 9 → 후송 안내, 44 → 바로 후송
    ///  - 단추 0x72e040: 9 [예] = 아이템 사용 / [아니오] = 후송 안내. 44 [취소] = 바로 후송. 후송 안내 [확인] = 후송
    ///  - ESC 0x72f0b0: 9 → 아니오, 44 → 취소, 후송 안내 → 확인. 제목은 모든 메시지 상자가 "확인"(s_00436)
    /// 그림·좌표는 원작 그대로, 글꼴은 사용자 디자인(도현체, 루트에서 상속).
    /// </summary>
    public sealed class DeathPopup
    {
        enum Kind { None, AskItem, WaitRescue, Evac }

        const string Yes = "ID_MSGBOX_BTN_YES", No = "ID_MSGBOX_BTN_NO", Ok = "ID_MSGBOX_BTN_OK", Cancel = "ID_MSGBOX_BTN_CANCEL";
        const string Msg = "ID_MSGBOX_TXT_MSG", Title = "ID_MSGBOX_TXT_TITLE";

        readonly VisualElement _root;
        readonly OriginalPanel _box;
        Kind _kind;
        float _t;
        int _shownLeft = -1;

        /// <summary>true = 부활 아이템 사용, false = 후송</summary>
        public Action<bool> OnRevive;

        public bool Visible => _kind != Kind.None;

        public DeathPopup(VisualElement root)
        {
            _root = root;
            var layer = new VisualElement { name = "death-popup", pickingMode = PickingMode.Ignore };
            layer.style.position = Position.Absolute;
            layer.style.left = 0; layer.style.top = 0; layer.style.right = 0; layer.style.bottom = 0;
            root.Add(layer);   // 다른 HUD 위
            _box = new OriginalPanel(layer, "msgbox.xml");
            _box.Root.style.display = DisplayStyle.None;
            if (!_box.Loaded)
            {
                Debug.LogError("[GhostX] 원작 사망 창(msgbox.xml) 을 만들지 못함 → python -I tools/ui/import_hud_assets.py 로 반입 후 다시");
                return;
            }
            _box.SetText(Title, "확인");
            var msg = _box.Get<Label>(Msg);
            if (msg != null)
            {
                // 원작 글 칸 22,48 ~ 252,128 에 왼쪽 위부터 줄바꿈 (\n\n 포함)
                msg.style.whiteSpace = WhiteSpace.Normal;
                msg.style.unityTextAlign = TextAnchor.UpperLeft;
            }
            _box.OnClick(Yes, () => Press(Yes));
            _box.OnClick(No, () => Press(No));
            _box.OnClick(Ok, () => Press(Ok));
            _box.OnClick(Cancel, () => Press(Cancel));
            root.RegisterCallback<GeometryChangedEvent>(_ => Relayout());
            Relayout();
        }

        void Relayout()
        {
            float w = _root.layout.width, h = _root.layout.height;
            if (float.IsNaN(w) || w <= 0 || h <= 0) return;
            _box.Layout(w, h, Mathf.Clamp(h / 1080f, 0.6f, 2f));   // OriginalHud 와 같은 배율
        }

        /// <param name="reviveItems">가방의 부활 아이템 개수</param>
        /// <param name="partyOthers">같은 파티에 다른 파티원이 있음</param>
        public void ShowDeath(int reviveItems, bool partyOthers)
        {
            if (!_box.Loaded) { Debug.LogError("[GhostX] 원작 사망 창이 없어 후송을 바로 요청함"); OnRevive?.Invoke(false); return; }
            if (reviveItems > 0) Open(Kind.AskItem);
            else if (partyOthers) Open(Kind.WaitRescue);
            else Open(Kind.Evac);
        }

        /// <summary>부활 아이템 사용이 서버에서 거절됨 → 원작 [아니오] 와 같은 후송 안내로</summary>
        public void ItemRefused()
        {
            if (_box.Loaded) Open(Kind.Evac);
        }

        public void Hide()
        {
            _kind = Kind.None;
            _box.Root.style.display = DisplayStyle.None;
        }

        void Open(Kind k)
        {
            _kind = k;
            _t = 0f;
            _shownLeft = -1;
            _box.Show(Yes, k == Kind.AskItem);
            _box.Show(No, k == Kind.AskItem);
            _box.Show(Cancel, k == Kind.WaitRescue);
            _box.Show(Ok, k == Kind.Evac);
            // 원작 0x49c620: 레벨 10 이하 "후송됩니다." (이 게임 최고 레벨 10 — 후송 비용 글은 아직 안 씀)
            if (k == Kind.Evac) _box.SetText(Msg, "후송됩니다.");
            else UpdateCountdown();
            _box.Root.parent?.BringToFront();   // 나중에 붙은 창(가방 등)보다 위
            _box.Root.style.display = DisplayStyle.Flex;
        }

        void UpdateCountdown()
        {
            int left = Mathf.Max(0, (int)(DeathRules.EvacSeconds - _t));   // 원작 ftol: 소수점 버림 → 15,14,…,1
            if (left == _shownLeft) return;
            _shownLeft = left;
            _box.SetText(Msg, _kind == Kind.AskItem
                ? $"부활 아이템을 사용하겠습니까?\n\n{left}초 후 후송됩니다."
                : $"구원을 기다립니다.\n\n{left}초 후 후송됩니다.");
        }

        void Press(string button)
        {
            switch (_kind)
            {
                case Kind.AskItem when button == Yes: Hide(); OnRevive?.Invoke(true); break;
                case Kind.AskItem when button == No: Open(Kind.Evac); break;
                case Kind.WaitRescue when button == Cancel: Hide(); OnRevive?.Invoke(false); break;
                case Kind.Evac when button == Ok: Hide(); OnRevive?.Invoke(false); break;
            }
        }

        public void Tick(float dt)
        {
            if (_kind == Kind.None) return;
            var kb = Keyboard.current;
            if (kb != null && kb.escapeKey.wasPressedThisFrame)
            {
                Press(_kind == Kind.AskItem ? No : _kind == Kind.WaitRescue ? Cancel : Ok);
                return;
            }
            if (_kind == Kind.Evac) return;   // 후송 안내는 시간 제한 없음 (원작 0x72f6e0 에 종류 10 갱신 없음)
            _t += dt;
            if (_t >= DeathRules.EvacSeconds)
            {
                if (_kind == Kind.AskItem) Open(Kind.Evac);          // 0x49c620 후송 안내
                else { Hide(); OnRevive?.Invoke(false); }           // 종류 44: 바로 후송
                return;
            }
            UpdateCountdown();
        }
    }
}
