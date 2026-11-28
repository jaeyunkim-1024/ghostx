using System.Collections.Generic;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// OPTHELP (설정 · ESC 시스템 메뉴 · 도움말, 23-원작_UI_창.md §7 · §3-4) 가 쓰는 OriginalPanel 도우미.
    /// - 열린 창이 있는지: ESC 를 창 닫기에 쓰지 않은 프레임에만 시스템 메뉴(gstar_syspop)를 엶
    /// - 도움말 21쪽(ghelp_1~21 = xml 21장)은 한 창처럼 같은 자리를 씀: 쪽을 넘길 때 끌어 옮긴 양을 다음 쪽에 넘김 (WINDRAG)
    /// </summary>
    public sealed partial class OriginalPanel
    {
        /// <summary>끄는 창(손잡이 있는 원작 창) 중 지금 화면에 보이는 것이 있는지. ignore = 창 이름(xml, 확장자 없이 소문자)</summary>
        public static bool OptHelpAnyWindowShown(ICollection<string> ignore)
        {
            foreach (var p in WinDragLive())
            {
                if (!p._dragLeader || p.Root.panel == null) continue;
                if (ignore != null && ignore.Contains(p._dragKey)) continue;
                if (WinDragShown(p.Root, null)) return true;
            }
            return false;
        }

        /// <summary>끌어 옮긴 양을 다른 xml 창으로 넘김 (도움말 쪽 넘김). 받은 창은 다음 Layout 때 그 자리로</summary>
        public static void OptHelpShareDrag(string fromXml, string toXml)
        {
            var from = WinDragKeyOf(fromXml);
            var to = WinDragKeyOf(toXml);
            if (from == to) return;
            s_dragOffset[to] = s_dragOffset.TryGetValue(from, out var v) ? v : WinDragStored(from);
            s_dragEff.Remove(to);
        }

        /// <summary>창 뿌리에 원작 px 좌표로 요소를 붙임 (원작 Build 가 그리지 않는 scrollbar 등 — 창 배율 · 끌기를 같이 따름)</summary>
        public void OptHelpAdd(VisualElement e, int x1, int y1, int x2, int y2)
        {
            Place(e, new UnityEngine.RectInt(x1, y1, x2 - x1, y2 - y1));
            Root.Add(e);
        }

        /// <summary>원작 그림 한 조각을 칠함 (창 안 요소용)</summary>
        public static void OptHelpImage(VisualElement e, UnityEngine.Sprite sp) => Image(e, sp);
    }
}
