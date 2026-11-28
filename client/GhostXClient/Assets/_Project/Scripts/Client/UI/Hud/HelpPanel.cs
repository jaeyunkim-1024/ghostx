using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// 원작 도움말 ghelp_1~21.xml (ID_PARTITION_GSTARHELPKEY 56000, 가운데 (−367,−209), 760×379 — 쪽마다 xml 한 장, 내용은 전부 원작 그림 Ghelp_1~6).
    /// 근거 23-원작_UI_창.md §3-4 (중국판 exe 0x6bf130 "ghelp_%d.xml" 쪽 열기 · 0x6bf330 표):
    /// - 닫기 KEYCLOSE 56002 · 확인 OK 56020(21쪽) = 닫기, 이전 PREV 56003(최소 1쪽), 다음 NEXT 56004(최대 21쪽), 처음 STARTPAGE 56006 → 1쪽
    /// - 1쪽 목차 TAB1~10 → 2 · 4 · 10 · 12 · 14 · 16 · 17 · 18 · 19 · 21쪽
    /// - 여는 곳: 원작 keyinfo key_help = F1(112) · ESC 시스템 메뉴 [키정보](창 이름 GSTARHELPKEY — 추정)
    /// 쪽은 처음 볼 때 만들고(21장 × 그림 수십 개), 끌어 옮긴 자리는 다음 쪽에 넘김 (한 창처럼, WINDRAG)
    /// </summary>
    public sealed class HelpPanel
    {
        public const int Pages = 21;
        const string Id = "ID_GSTARHELPKEY_";
        static readonly int[] TabPage = { 2, 4, 10, 12, 14, 16, 17, 18, 19, 21 };   // exe 0x6bf330 표

        readonly VisualElement _root, _layer;
        readonly Dictionary<int, OriginalPanel> _pages = new Dictionary<int, OriginalPanel>();
        int _page;

        public bool Visible => _layer.style.display == DisplayStyle.Flex;
        public int Page => _page;

        public HelpPanel(VisualElement root)
        {
            _root = root;
            _layer = MapUiKit.Layer(root, "opthelp-help");
            _layer.style.display = DisplayStyle.None;
            root.RegisterCallback<GeometryChangedEvent>(_ => Relayout());
        }

        static string Xml(int n) => $"ghelp_{n}.xml";

        OriginalPanel PageOf(int n)
        {
            if (_pages.TryGetValue(n, out var p)) return p;
            p = new OriginalPanel(_layer, Xml(n));
            _pages[n] = p;
            if (!p.Loaded) { Debug.LogError($"[GhostX] 도움말 {n}쪽({Xml(n)})을 만들지 못함 → python -I tools/ui/import_hud_assets.py"); return p; }
            p.Root.style.display = DisplayStyle.None;
            // 단추는 쪽마다 있는 것만 붙임 (1쪽 = 목차 · 다음, 2~20쪽 = 처음 · 이전 · 다음, 21쪽 = 처음 · 이전 · 확인)
            if (p.Get(Id + "BTN_KEYCLOSE") != null) p.OnClick(Id + "BTN_KEYCLOSE", Close);
            if (p.Get(Id + "BTN_OK") != null) p.OnClick(Id + "BTN_OK", Close);
            if (p.Get(Id + "BTN_PREV") != null) p.OnClick(Id + "BTN_PREV", () => Go(_page - 1));
            if (p.Get(Id + "BTN_NEXT") != null) p.OnClick(Id + "BTN_NEXT", () => Go(_page + 1));
            if (p.Get(Id + "BTN_STARTPAGE") != null) p.OnClick(Id + "BTN_STARTPAGE", () => Go(1));
            for (int t = 0; t < TabPage.Length; t++)
            {
                int target = TabPage[t];
                if (p.Get(Id + "BTN_TAB" + (t + 1)) != null) p.OnClick(Id + "BTN_TAB" + (t + 1), () => Go(target));
            }
            return p;
        }

        /// <summary>도움말 열기 (F1 · 시스템 메뉴 [키정보] = 1쪽)</summary>
        public void Open(int page = 1)
        {
            _layer.BringToFront();
            _layer.style.display = DisplayStyle.Flex;
            _page = 0;
            Go(page);
            Debug.Log($"[GhostX] 도움말 열림 ({_page}쪽)");
        }

        public void Close()
        {
            _layer.style.display = DisplayStyle.None;
            foreach (var p in _pages.Values) p.Root.style.display = DisplayStyle.None;
        }

        void Go(int n)
        {
            n = Mathf.Clamp(n, 1, Pages);   // 원작: 이전 최소 1쪽 · 다음 최대 21쪽
            if (n == _page) return;
            var next = PageOf(n);
            if (!next.Loaded) return;
            if (_page > 0)
            {
                OriginalPanel.OptHelpShareDrag(Xml(_page), Xml(n));   // 끌어 옮긴 자리 그대로 다음 쪽
                if (_pages.TryGetValue(_page, out var cur)) cur.Root.style.display = DisplayStyle.None;
            }
            _page = n;
            next.Root.style.display = DisplayStyle.Flex;
            Relayout();
        }

        void Relayout()
        {
            if (_page <= 0 || !_pages.TryGetValue(_page, out var p)) return;
            float w = _root.layout.width, h = _root.layout.height;
            if (float.IsNaN(w) || w <= 0 || h <= 0) return;
            p.Layout(w, h, MapUiKit.HudScale(h));
        }
    }
}
