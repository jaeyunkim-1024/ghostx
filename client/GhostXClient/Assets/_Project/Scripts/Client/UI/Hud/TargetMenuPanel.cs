using System;
using System.Collections.Generic;
using GhostX.Client.Audio;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// 다른 캐릭터 대상 메뉴 (원작 targetmenu.xml ID_PARTITION_TARGETMENU 61200, 26-거래_친구_마켓_크루.md §1).
    /// 원작은 모든 단추 target 이 (0,1~102,25) 라 클라가 위에서 아래로 쌓음 → 이름 칸(SPR_NAME 38px) 아래로 24px 씩.
    /// 그림 글 = yogeect_03: 정보보기 · 파티맺기 · 파티끊기 · 친구맺기 · 거래 · 귓말보내기 · 채널이동 · 친구채널가기 · 문자보내기 · 크루초대 · 연습대전신청.
    /// 리메이크: 채널이동·친구채널가기(채널 없음) · 연습대전(PvP 없음) · 정보보기(다른 작업) 숨김. 여는 법 = 오른쪽 클릭 (추정).
    /// </summary>
    public sealed class TargetMenuPanel
    {
        const string Xml = "targetmenu.xml";
        /// <summary>쌓는 순서 (원작 그림 순서 — 실제 원작 쌓는 순서는 추정)</summary>
        public static readonly string[] Order =
        {
            "ID_TARGETMENU_BTN_PARTYSEND", "ID_TARGETMENU_BTN_PARTYEND", "ID_TARGETMENU_BTN_FRIEND", "ID_TARGETMENU_BTN_DEAL",
            "ID_TARGETMENU_BTN_SCRETSEND", "ID_TARGETMENU_BTN_MSGSEND", "ID_TARGETMENU_BTN_INVITECREW",
        };
        static readonly string[] Hidden =
        {
            "ID_TARGETMENU_BTN_INFO", "ID_TARGETMENU_BTN_MOVECHAN", "ID_TARGETMENU_BTN_MOVEFCHAN", "ID_TARGETMENU_BTN_INVITEPVP", "ID_TARGETMENU_TXT_PARTYINFO",
        };

        readonly VisualElement _root, _layer;
        readonly OriginalPanel _p;
        long _targetId;
        string _targetName = "";

        /// <summary>(단추 id, 대상 charId, 대상 이름)</summary>
        public Action<string, long, string> OnPick;
        public bool Visible => _layer.style.display == DisplayStyle.Flex;

        public TargetMenuPanel(VisualElement root)
        {
            _root = root;
            _layer = SocialKit.Layer(root, "target-menu");
            _layer.pickingMode = PickingMode.Position;   // 메뉴 밖을 누르면 닫힘
            _layer.RegisterCallback<PointerDownEvent>(e => { if (e.target == _layer) Close(); });
            _p = new OriginalPanel(_layer, Xml, Hidden);
            if (!_p.Loaded) { Debug.LogError("[GhostX] 원작 대상 메뉴(targetmenu.xml) 없음 → python -I tools/ui/import_hud_assets.py"); return; }
            float y = 38;
            foreach (var id in Order)
            {
                var b = _p.Get(id);
                if (b == null) continue;
                b.style.top = y; y += 24;
                var bid = id;
                _p.OnClick(id, () => { GxAudio.Play("ui_btn_01"); Close(); OnPick?.Invoke(bid, _targetId, _targetName); });
            }
            var bottom = _p.Get("ID_TARGETMENU_SPR_BOTTOM");
            if (bottom != null) bottom.style.top = y;
            var top = _p.Get("ID_TARGETMENU_SPR_TOP");
            if (top != null) top.style.display = DisplayStyle.None;
            var name = _p.Get("ID_TARGETMENU_SPR_NAME");
            if (name != null) name.style.top = 0;
            var txt = _p.Get("ID_TARGETMENU_TXT_USERNAME");
            if (txt != null) txt.style.top = 8;
        }

        /// <summary>화면 좌표(패널, 위가 0) 근처에 연다</summary>
        public void Open(long targetId, string name, Vector2 panelPos, bool inMyParty)
        {
            if (!_p.Loaded) return;
            _targetId = targetId; _targetName = name;
            _p.SetText("ID_TARGETMENU_TXT_USERNAME", name);
            _p.Show("ID_TARGETMENU_BTN_PARTYSEND", !inMyParty);
            _p.Show("ID_TARGETMENU_BTN_PARTYEND", inMyParty);
            float w = _root.layout.width, h = _root.layout.height;
            float s = Mathf.Clamp(h / 1080f, 0.6f, 2f);
            // 원작 partition 은 가운데 기준(posoption 4, −511,−383) → 마우스 자리로 옮김
            _p.OverridePt(new Vector2((panelPos.x - w * 0.5f) / s + 8, (panelPos.y - h * 0.5f) / s));
            _p.Layout(w, h, s);
            _layer.style.display = DisplayStyle.Flex;
            _layer.BringToFront();
        }

        public void Close() => _layer.style.display = DisplayStyle.None;

        public void Tick()
        {
            if (Visible && Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame) Close();
        }
    }
}
