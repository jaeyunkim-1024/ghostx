using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// MAPUI 창들 공용 (시티맵 · 월드맵 · 옵션 · 시스템 메뉴 · 도움말 — 23-원작_UI_창.md).
    /// - 전체 화면 원작 창(1024×768 원작 px, posoption 없음 = 왼위)은 화면에 맞게 비율 유지 확대 + 가운데 (원작은 1024×768 해상도에서 화면 전체)
    /// - 그 밖 창은 OriginalHud 와 같은 화면 높이 1080 기준 배율
    /// </summary>
    public static class MapUiKit
    {
        /// <summary>OriginalHud 와 같은 배율 (원작 px 고정 크기를 1080 기준으로)</summary>
        public static float HudScale(float h) => Mathf.Clamp(h / 1080f, 0.6f, 2f);

        public static VisualElement Layer(VisualElement root, string name)
        {
            var l = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            l.style.position = Position.Absolute;
            l.style.left = 0; l.style.top = 0; l.style.right = 0; l.style.bottom = 0;
            root.Add(l);
            return l;
        }

        /// <summary>1024×768 원작 전체 화면 창을 화면에 맞춤 (비율 유지, 남는 곳은 검은 띠)</summary>
        public static void LayoutFull(OriginalPanel p, VisualElement backdrop, float w, float h)
        {
            float s = Mathf.Min(w / 1024f, h / 768f);
            p.Root.style.left = (w - 1024f * s) * 0.5f;
            p.Root.style.top = (h - 768f * s) * 0.5f;
            p.Root.style.scale = new Scale(new Vector3(s, s, 1f));
            if (backdrop != null) backdrop.style.backgroundColor = Color.black;
        }

        /// <summary>전체 화면 창 뒤 검은 판 (클릭 막음)</summary>
        public static VisualElement Backdrop(VisualElement layer)
        {
            var b = new VisualElement { pickingMode = PickingMode.Position };
            b.style.position = Position.Absolute;
            b.style.left = 0; b.style.top = 0; b.style.right = 0; b.style.bottom = 0;
            b.style.backgroundColor = Color.black;
            layer.Add(b);
            return b;
        }
    }

    /// <summary>
    /// 원작 공용 메시지 상자 msgbox.xml (ID_PARTITION_MSGBOX 14000, 화면 가운데 (−140,−109)) 로 예/아니오 · 확인 묻기.
    /// 제목은 모든 메시지 상자가 "확인" (s_00436, 03 문서 §7). ESC = 아니오/확인
    /// </summary>
    public sealed class ConfirmBox
    {
        const string Yes = "ID_MSGBOX_BTN_YES", No = "ID_MSGBOX_BTN_NO", Ok = "ID_MSGBOX_BTN_OK", Cancel = "ID_MSGBOX_BTN_CANCEL";
        readonly VisualElement _root, _layer;
        readonly OriginalPanel _box;
        Action _yes, _no;

        public bool Visible => _box.Root.style.display == DisplayStyle.Flex;

        public ConfirmBox(VisualElement root)
        {
            _root = root;
            _layer = MapUiKit.Layer(root, "mapui-confirm");
            _box = new OriginalPanel(_layer, "msgbox.xml");
            _box.Root.style.display = DisplayStyle.None;
            if (!_box.Loaded) { Debug.LogError("[GhostX] 원작 메시지 상자(msgbox.xml) 없음 → python -I tools/ui/import_hud_assets.py"); return; }
            _box.SetText("ID_MSGBOX_TXT_TITLE", "확인");
            var msg = _box.Get<Label>("ID_MSGBOX_TXT_MSG");
            if (msg != null) { msg.style.whiteSpace = WhiteSpace.Normal; msg.style.unityTextAlign = TextAnchor.UpperLeft; }
            _box.OnClick(Yes, () => Close(true));
            _box.OnClick(No, () => Close(false));
            _box.OnClick(Ok, () => Close(true));
            _box.OnClick(Cancel, () => Close(false));
            root.RegisterCallback<GeometryChangedEvent>(_ => Relayout());
            Relayout();
        }

        void Relayout()
        {
            float w = _root.layout.width, h = _root.layout.height;
            if (float.IsNaN(w) || w <= 0 || h <= 0) return;
            _box.Layout(w, h, MapUiKit.HudScale(h));
        }

        /// <summary>예/아니오 묻기 (okOnly = [확인] 하나)</summary>
        public void Ask(string text, Action yes, Action no = null, bool okOnly = false)
        {
            if (!_box.Loaded) { Debug.LogError($"[GhostX] 메시지 상자가 없어 물을 수 없음: {text}"); return; }
            _yes = yes; _no = no;
            _box.SetText("ID_MSGBOX_TXT_MSG", text);
            _box.Show(Yes, !okOnly); _box.Show(No, !okOnly);
            _box.Show(Ok, okOnly); _box.Show(Cancel, false);
            _layer.BringToFront();
            _box.Root.style.display = DisplayStyle.Flex;
        }

        public void Close(bool yes)
        {
            if (!Visible) return;
            _box.Root.style.display = DisplayStyle.None;
            var a = yes ? _yes : _no;
            _yes = _no = null;
            a?.Invoke();
        }
    }
}
