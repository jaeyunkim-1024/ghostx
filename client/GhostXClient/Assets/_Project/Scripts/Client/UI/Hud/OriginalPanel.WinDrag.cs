using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// 리메이크 추가 (사용자 결정 B4, 2026-11-28 WINDRAG): 원작 xml 창을 <b>창 위쪽(제목줄 · 원작 TOP 그림)</b>을 누르고 끌면 옮김.
    /// 원작은 창 위치 고정 — xml partition 에 이동 속성이 없음(posoption · ptterm · changesize 만). 근거·규칙 표: 01.Rebuild/03.원작_동작_분석/23-원작_UI_창.md §9.
    /// - 모든 원작 xml 창이 OriginalPanel 하나로 만들어지므로 여기 한 곳에서 처리 (창마다 따로 넣지 않음).
    /// - 위쪽 영역 = ① 예외 표(WinDragTopId) ② 이름이 _SPR_TOP / _SPR_WNDTOP 인 원작 그림 ③ 닫기 단추(_BTN_CLOSE · _BTN_CLOSEX · _BTN_EXIT) 줄
    ///   (그 줄에 걸친 원작 그림의 가로 폭 × 창 윗변 ~ 닫기 단추 아래, 제목 글이 바로 밑이면 거기까지) ④ 제목 글(_TXT_TITLE) 줄 ⑤ 창 그림 윗변 24px.
    /// - 그 영역의 빈 곳(원작 그림 · 글 · 투명 손잡이)을 눌렀을 때만 끌기 시작. 단추 · 칸 · 입력칸 · 목록 · 창 주인이 붙인 요소(가방 탭 · 아이템 칸 등)는
    ///   위에 있거나 누름을 먼저 받아 그대로 동작 → 칸 · 단추 · 아이템 끌어 놓기와 겹치지 않음.
    /// - 원작 기본 위치는 그대로(옮기지 않은 창은 예전과 같은 좌표). 옮긴 양은 원작 px 로 기억 → 해상도가 바뀌어도 같은 비율, 제목줄이 화면 안에 남게 제한.
    /// - 같은 원작 xml 은 한 자리를 기억(세션 동안 — 닫았다 열어도 그 자리). 게임을 다시 켜면 원작 자리. 영구 저장 = <see cref="WinDragPersist"/> 한 줄.
    /// - 끄는 동안 다른 창 위로(맨 앞). 짝으로 뜨는 창(가방 + 정보 창, 창고 + 가방 …)은 각자 따로 움직임.
    ///   한 창이 xml 여러 장으로 된 경우(정보 창 틀 + 장비 칸, 휴대폰 + 탭 내용, 요괴병기 메뉴 막대 + 탭 화면)만 WinDragFollow 로 함께 움직임.
    /// </summary>
    public sealed partial class OriginalPanel
    {
        /// <summary>설정 한 줄: false = 이번 실행 동안만 기억(기본, 사용자 결정) · true = PlayerPrefs 에 저장해 게임을 다시 켜도 옮긴 자리</summary>
        public static bool WinDragPersist = false;

        const string WinDragPrefKey = "GhostX.WinDrag.";
        const float WinDragMinStrip = 24f;      // 위쪽 영역 최소 높이 (원작 px) — 사용자 지시 "없는 창은 위쪽 일정 높이(예 24px)"
        const float WinDragKeepVisible = 80f;   // 화면 가장자리로 끌어도 제목줄이 가로로 이만큼(화면 px)은 남게

        /// <summary>창이 아닌 원작 xml (HUD · 연출 · 오른쪽 클릭 메뉴) — 끌지 않음</summary>
        static readonly HashSet<string> WinDragExclude = new HashSet<string>
        {
            "userbar", "quick", "chat", "phone_minimap", "progressquest", "phone_menu", "pet_skill", "guide",   // OriginalHud 고정 HUD
            "quest_time",                                                                                     // 퀘스트 시간 제한 시계 (HUD)
            "mission_title", "missionscene_complete", "missionscene_fail", "missionscene_perfect",            // 미션 연출
            "targetmenu",                                                                                     // 대상 오른쪽 클릭 메뉴 (누른 자리에 뜸)
        };

        /// <summary>한 창을 이루는 딸린 xml → 끄는 창(손잡이 있는 쪽). 딸린 쪽은 손잡이 없이 같은 양만큼 따라감</summary>
        static readonly Dictionary<string, string> WinDragFollow = new Dictionary<string, string>
        {
            { "phone_infoequip", "phone_info" },                                       // 캐릭터 정보 창 = 틀 + 장비 10칸 (CharInfoPanel)
            { "pet_create", "pet_menu" }, { "petcombine", "pet_menu" }, { "petbank", "pet_menu" }, { "petmake", "pet_menu" },   // 요괴병기 메뉴 · 큐브 연성 = 위 막대 + 탭 화면
            { "phone_msgtab31", "phone_message" }, { "phone_msgtab32", "phone_message" },  // 휴대폰 쪽지 탭 내용
            { "phone_crew", "phone_message" }, { "phone_mgr_crew", "phone_message" },      // 휴대폰 크루 탭 내용
        };

        /// <summary>위쪽 영역 예외 표 (xml → 원작 요소 id) — 이름 규칙(_SPR_TOP · 닫기 단추 줄)로 못 찾는 창</summary>
        static readonly Dictionary<string, string> WinDragTopId = new Dictionary<string, string>
        {
            { "pet_menu", "ID_PETMENU_SPR_BAR" },   // 요괴병기 메뉴 위 막대 (1024×49, 탭 단추는 단추라 그대로 눌림)
            { "gstar_syspop", "ID_GSTARSYSPOP_SPR_SYSP19" },   // ESC 시스템 메뉴: 닫기 단추가 맨 아래라 위 「현재채널」 막대를 손잡이로 (OPTHELP)
        };

        static readonly Dictionary<string, Vector2> s_dragOffset = new Dictionary<string, Vector2>();   // 원하는 이동량 (원작 px)
        static readonly Dictionary<string, Vector2> s_dragEff = new Dictionary<string, Vector2>();      // 화면 제한을 건 실제 이동량 (딸린 창이 씀)
        static readonly List<WeakReference<OriginalPanel>> s_dragPanels = new List<WeakReference<OriginalPanel>>();

        // 만들 때 모으는 것 (위쪽 영역 계산용)
        List<RectInt> _dragDeco = new List<RectInt>();
        Dictionary<string, RectInt> _dragIds = new Dictionary<string, RectInt>();
        RectInt? _dragTop, _dragClose, _dragTitle;
        readonly HashSet<VisualElement> _dragPlain = new HashSet<VisualElement>();

        string _dragKey;     // null = 끌지 않는 창
        bool _dragLeader;
        RectInt _dragStrip;
        VisualElement _dragHandle;
        bool _hasLayout;
        Vector2 _base;
        float _lw, _lh, _ls;
        bool _dragging;
        int _dragPointer;
        Vector2 _dragStartPtr, _dragStartOff;

        /// <summary>Domain Reload 를 끈 Play 에서도 게임을 켤 때마다 원작 자리로</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void WinDragResetSession()
        {
            s_dragOffset.Clear();
            s_dragEff.Clear();
            s_dragPanels.Clear();
        }

        static string WinDragKeyOf(string xmlName)
        {
            var k = (xmlName ?? "").Trim().ToLowerInvariant();
            return k.EndsWith(".xml") ? k.Substring(0, k.Length - 4) : k;
        }

        // ------------------------------------------------------------------ 만들 때

        /// <summary>생성자에서 원작 요소마다 — 위쪽 영역 후보 · 끌기를 막지 않는 요소(그림 · 글 · 막대) 기록</summary>
        void WinDragNote(XmlNode n, string id, VisualElement e, bool hidden)
        {
            if (n.Name == "sprite" || n.Name == "textout" || n.Name == "progress")
            {
                _dragPlain.Add(e);
                foreach (var c in e.Children()) _dragPlain.Add(c);
            }
            if (hidden || _dragIds == null) return;
            var dst = Rect(Child(n, "target/rect"));
            _dragIds[id] = dst;
            switch (n.Name)
            {
                case "sprite":
                {
                    if (!_dragTop.HasValue && (id.EndsWith("_SPR_TOP") || id.EndsWith("_SPR_WNDTOP")) && dst.width > 0 && dst.height > 0) _dragTop = dst;
                    bool tex = !string.IsNullOrEmpty(Child(n, "source/texture")?.Trim()) && Rect(Child(n, "source/rect")).width > 0;
                    bool full = dst.width >= 1000 && dst.height >= 700;   // 화면 전체 바탕(검정 · 흰 판)은 창 틀이 아님
                    if (tex && !full && dst.width > 0 && dst.height > 0) _dragDeco.Add(dst);
                    break;
                }
                case "button":
                    if ((id.EndsWith("_BTN_CLOSE") || id.EndsWith("_BTN_CLOSEX") || id.EndsWith("_BTN_EXIT")) && (!_dragClose.HasValue || dst.y < _dragClose.Value.y)) _dragClose = dst;
                    break;
                case "textout":
                    if (!_dragTitle.HasValue && id.EndsWith("_TXT_TITLE")) _dragTitle = dst;
                    break;
            }
        }

        /// <summary>생성자 끝 — 끄는 창이면 위쪽에 투명 손잡이를 깔고 누름 처리</summary>
        void WinDragInit(VisualElement parent)
        {
            try
            {
                var key = WinDragKeyOf(Name);
                if (WinDragExclude.Contains(key)) return;
                for (var a = parent; a != null; a = a.parent)
                    if (a.name != null && a.name.StartsWith("orig-")) return;   // 다른 창 안에 든 작은 창(요괴병기 이름 짓기 등) = 바깥 창을 따라감
                s_dragPanels.Add(new WeakReference<OriginalPanel>(this));
                if (WinDragFollow.TryGetValue(key, out var leader)) { _dragKey = leader; return; }
                if (!WinDragStripOf(key, out var strip))
                {
                    Debug.LogError($"[GhostX] 창 끌기: {Name} 의 위쪽 영역을 정하지 못함 (원작 그림 · 닫기 단추 · 제목 글이 없음) → 23 문서 §9 예외 표에 추가");
                    return;
                }
                _dragKey = key;
                _dragLeader = true;
                _dragStrip = strip;
                _dragHandle = new VisualElement { name = "windrag-top", pickingMode = PickingMode.Position };
                Place(_dragHandle, strip);
                Root.Insert(0, _dragHandle);   // 맨 뒤 — 원작 단추 · 창 주인이 붙인 요소가 모두 이 위에 있어 누름을 먼저 받음
                Root.RegisterCallback<PointerDownEvent>(WinDragDown);
                Root.RegisterCallback<PointerMoveEvent>(WinDragMove);
                Root.RegisterCallback<PointerUpEvent>(WinDragUp);
                Root.RegisterCallback<PointerCaptureOutEvent>(_ => WinDragEnd());
            }
            finally
            {
                _dragDeco = null; _dragIds = null;   // 계산용 — 다 썼으면 버림
            }
        }

        /// <summary>위쪽 영역 (창 원점 기준 원작 px) — 규칙은 클래스 설명 ①~⑤</summary>
        bool WinDragStripOf(string key, out RectInt strip)
        {
            strip = default;
            if (WinDragTopId.TryGetValue(key, out var topId))
            {
                if (_dragIds.TryGetValue(topId, out strip) && strip.width > 0 && strip.height > 0) return true;
                Debug.LogError($"[GhostX] 창 끌기: 예외 표의 {Name} 위쪽 요소 {topId} 가 없음 → 규칙으로 정함");
            }
            if (_dragTop.HasValue) { strip = _dragTop.Value; return true; }

            bool any = false;
            RectInt frame = default;
            foreach (var r in _dragDeco)
            {
                if (!any) { frame = r; any = true; continue; }
                int x0 = Mathf.Min(frame.x, r.x), y0 = Mathf.Min(frame.y, r.y), x1 = Mathf.Max(frame.xMax, r.xMax), y1 = Mathf.Max(frame.yMax, r.yMax);
                frame = new RectInt(x0, y0, x1 - x0, y1 - y0);
            }
            var anchor = _dragClose ?? _dragTitle;
            if (anchor.HasValue)
            {
                var a = anchor.Value;
                int rx0 = int.MaxValue, rx1 = int.MinValue, ry0 = int.MaxValue;
                foreach (var r in _dragDeco)
                    if (r.y < a.yMax && r.yMax > a.y) { rx0 = Mathf.Min(rx0, r.x); rx1 = Mathf.Max(rx1, r.xMax); ry0 = Mathf.Min(ry0, r.y); }
                if (rx0 == int.MaxValue)
                {
                    if (!any) return false;
                    rx0 = frame.x; rx1 = frame.xMax; ry0 = frame.y;
                }
                int top = Mathf.Max(ry0, a.y - 12);   // 위로 튀어나온 장식 그림은 빼고 단추 · 제목 바로 위까지
                int bottom = _dragClose.HasValue ? a.yMax : a.yMax + 2;
                if (_dragClose.HasValue && _dragTitle.HasValue)
                {
                    var t = _dragTitle.Value;   // 닫기 단추 바로 밑 제목 글(상점 등)까지
                    if (t.y < bottom + 24 && t.yMax <= top + 72) bottom = Mathf.Max(bottom, t.yMax + 2);
                }
                if (bottom - top < WinDragMinStrip) bottom = top + (int)WinDragMinStrip;
                strip = new RectInt(rx0, top, rx1 - rx0, bottom - top);
                return strip.width > 0;
            }
            if (!any) return false;
            strip = new RectInt(frame.x, frame.y, frame.width, (int)WinDragMinStrip);
            return true;
        }

        // ------------------------------------------------------------------ 위치

        /// <summary>창 왼위 화면 좌표(원작 기본 자리)와 배율을 받아 놓음 — 옮긴 양을 더해 그림. Layout · MapUiKit.LayoutFull 이 부름</summary>
        public void LayoutAt(float left, float top, float s, float w, float h)
        {
            _base = new Vector2(left, top);
            _lw = w; _lh = h; _ls = s;
            _hasLayout = s > 0f;
            Root.style.scale = new Scale(new Vector3(s, s, 1f));
            WinDragApply();
        }

        void WinDragApply()
        {
            var off = Vector2.zero;
            if (_dragKey != null && _hasLayout)
            {
                if (_dragLeader)
                {
                    off = WinDragStored(_dragKey);
                    if (off != Vector2.zero) off = WinDragClamp(off);   // 옮기지 않은 창은 원작 자리 그대로 (제한도 안 걺)
                    bool changed = !s_dragEff.TryGetValue(_dragKey, out var old) || old != off;
                    s_dragEff[_dragKey] = off;
                    if (changed)
                        foreach (var p in WinDragLive())
                            if (p != this && p._dragKey == _dragKey && !p._dragLeader && p._hasLayout) p.WinDragApply();
                }
                else off = s_dragEff.TryGetValue(_dragKey, out var e) ? e : WinDragStored(_dragKey);
            }
            Root.style.left = _base.x + off.x * _ls;
            Root.style.top = _base.y + off.y * _ls;
        }

        /// <summary>제목줄이 화면 안에 남게: 세로는 전부, 가로는 최소 WinDragKeepVisible px</summary>
        Vector2 WinDragClamp(Vector2 off)
        {
            float s = _ls;
            if (s <= 0f) return off;
            var r = _dragStrip;
            float keep = Mathf.Min(r.width * s, WinDragKeepVisible);
            float minX = (keep - _base.x) / s - r.xMax, maxX = (_lw - keep - _base.x) / s - r.x;
            float minY = -_base.y / s - r.y, maxY = (_lh - _base.y) / s - r.yMax;
            off.x = minX <= maxX ? Mathf.Clamp(off.x, minX, maxX) : minX;
            off.y = minY <= maxY ? Mathf.Clamp(off.y, minY, maxY) : minY;
            return off;
        }

        static Vector2 WinDragStored(string key)
        {
            if (s_dragOffset.TryGetValue(key, out var v)) return v;
            v = Vector2.zero;
            if (WinDragPersist)
            {
                var t = PlayerPrefs.GetString(WinDragPrefKey + key, "");
                var p = t.Split(';');
                if (p.Length == 2 && float.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
                                  && float.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y)) v = new Vector2(x, y);
                else if (t.Length > 0) Debug.LogError($"[GhostX] 창 끌기: 저장된 {key} 창 자리 \"{t}\" 를 읽지 못함 → 원작 자리");
            }
            s_dragOffset[key] = v;
            return v;
        }

        static void WinDragSave(string key)
        {
            if (!WinDragPersist || key == null || !s_dragOffset.TryGetValue(key, out var v)) return;
            PlayerPrefs.SetString(WinDragPrefKey + key, v.x.ToString("0.##", CultureInfo.InvariantCulture) + ";" + v.y.ToString("0.##", CultureInfo.InvariantCulture));
            PlayerPrefs.Save();
        }

        static List<OriginalPanel> WinDragLive()
        {
            var list = new List<OriginalPanel>();
            for (int i = s_dragPanels.Count - 1; i >= 0; i--)
            {
                if (s_dragPanels[i].TryGetTarget(out var p)) list.Add(p);
                else s_dragPanels.RemoveAt(i);
            }
            return list;
        }

        // ------------------------------------------------------------------ 누름 · 끌기

        void WinDragDown(PointerDownEvent ev)
        {
            if (ev.button != 0 || _dragging || !_hasLayout || _ls <= 0f) return;
            if (!WinDragOnTitle(ev.target as VisualElement)) return;
            Vector2 lp = Root.WorldToLocal(ev.position);
            var r = _dragStrip;
            if (lp.x < r.x || lp.x > r.xMax || lp.y < r.y || lp.y > r.yMax) return;
            _dragging = true;
            _dragPointer = ev.pointerId;
            _dragStartPtr = ev.position;
            _dragStartOff = s_dragEff.TryGetValue(_dragKey, out var e) ? e : WinDragStored(_dragKey);
            Root.CapturePointer(ev.pointerId);
            WinDragFront();
            ev.StopPropagation();
        }

        /// <summary>누른 요소가 손잡이 · 원작 그림 · 글 · 막대뿐인지 (단추 · OnClick 그림 · 입력칸 · 목록 · 창 주인이 붙인 요소면 끌지 않음)</summary>
        bool WinDragOnTitle(VisualElement t)
        {
            for (var e = t; e != null; e = e.parent)
            {
                if (e == Root) return true;
                if (e == _dragHandle) continue;
                if (!_dragPlain.Contains(e) || (e.name != null && _clicks.ContainsKey(e.name))) return false;
            }
            return false;
        }

        void WinDragMove(PointerMoveEvent ev)
        {
            if (!_dragging || ev.pointerId != _dragPointer) return;
            var d = ((Vector2)ev.position - _dragStartPtr) / _ls;
            s_dragOffset[_dragKey] = WinDragClamp(_dragStartOff + d);
            foreach (var p in WinDragLive())
                if (p._dragKey == _dragKey && p._hasLayout) p.WinDragApply();
            ev.StopPropagation();
        }

        void WinDragUp(PointerUpEvent ev)
        {
            if (!_dragging || ev.pointerId != _dragPointer) return;
            if (Root.HasPointerCapture(ev.pointerId)) Root.ReleasePointer(ev.pointerId);
            WinDragEnd();
            ev.StopPropagation();
        }

        void WinDragEnd()
        {
            if (!_dragging) return;
            _dragging = false;
            WinDragSave(_dragKey);
        }

        /// <summary>
        /// 맨 앞으로: ① 같은 겹 안의 보이는 다른 창보다 앞 (딸린 xml 은 원래 앞뒤 순서 그대로 따라옴)
        /// ② 화면 최상위 겹(UiRoot 바로 아래)을 맨 앞 — 각 창이 열릴 때 _layer.BringToFront() 하는 것과 같음
        /// </summary>
        void WinDragFront()
        {
            var parent = Root.parent;
            if (parent == null) return;
            var layer = WinDragTopLayer();
            if (layer != Root)
            {
                int me = parent.IndexOf(Root), topIdx = me;
                VisualElement top = null;
                var below = new List<OriginalPanel>();
                var above = new List<OriginalPanel>();
                foreach (var p in WinDragLive())
                {
                    if (p == this || p.Root.parent != parent) continue;
                    int i = parent.IndexOf(p.Root);
                    if (p._dragKey == _dragKey && !p._dragLeader) { (i < me ? below : above).Add(p); continue; }
                    if (!p._dragLeader || !WinDragShown(p.Root, parent)) continue;
                    if (i > topIdx) { topIdx = i; top = p.Root; }
                }
                if (top != null)
                {
                    below.Sort((a, b) => parent.IndexOf(a.Root).CompareTo(parent.IndexOf(b.Root)));
                    above.Sort((a, b) => parent.IndexOf(a.Root).CompareTo(parent.IndexOf(b.Root)));
                    Root.PlaceInFront(top);
                    foreach (var f in below) f.Root.PlaceBehind(Root);
                    var prev = Root;
                    foreach (var f in above) { f.Root.PlaceInFront(prev); prev = f.Root; }
                }
            }
            layer?.BringToFront();
        }

        /// <summary>이 창을 담은 최상위 겹 (UIDocument 뿌리 바로 아래 요소). 창 뿌리가 바로 그 자리면 창 뿌리</summary>
        VisualElement WinDragTopLayer()
        {
            var tree = Root.panel?.visualTree;
            for (var a = Root; a.parent != null; a = a.parent)
            {
                var p = a.parent;
                if (p == tree) return null;
                if (p is TemplateContainer || p.parent == tree) return a;
            }
            return null;
        }

        static bool WinDragShown(VisualElement e, VisualElement stop)
        {
            for (var x = e; x != null && x != stop; x = x.parent)
                if (x.style.display == DisplayStyle.None || x.resolvedStyle.display == DisplayStyle.None) return false;
            return true;
        }
    }
}
