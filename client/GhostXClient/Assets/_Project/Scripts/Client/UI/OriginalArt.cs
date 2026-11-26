using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.UI
{
    /// <summary>
    /// 원작 interface 그림 (시작화면·캐릭터 선택만 — 사용자가 원작 그대로를 요청한 화면).
    /// 그림은 tools/ui/import_title_assets.py 가 Resources/GhostXOriginalUI 로 반입 (원작 에셋, gitignore).
    /// 좌표는 원작 xml 그대로: source rect = 텍스처 픽셀 (x1 y1 x2 y2, 위에서부터), target rect = 1024×768 화면 픽셀.
    /// 버튼 그림은 세로로 상태 4칸 (보통·올림·누름·못 씀), 한 칸 높이 = target 높이 (확인: main_button 152 = 38×4, m_1 136 = 34×4).
    /// </summary>
    public static class OriginalArt
    {
        const string Dir = "GhostXOriginalUI/";
        static readonly Dictionary<string, Texture2D> s_tex = new Dictionary<string, Texture2D>();

        public static Texture2D Tex(string name)
        {
            if (s_tex.TryGetValue(name, out var t)) return t;
            t = Resources.Load<Texture2D>(Dir + name);
            if (t == null) Debug.LogWarning($"[GhostX] 원작 그림 {name} 없음 → python -I tools/ui/import_title_assets.py");
            s_tex[name] = t;
            return t;
        }

        /// <summary>원작 source rect (x1,y1,x2,y2 — 위 기준) 를 잘라 Sprite 로</summary>
        public static UnityEngine.Sprite Crop(string tex, int x1, int y1, int x2, int y2)
        {
            var t = Tex(tex);
            if (t == null) return null;
            int w = x2 - x1, h = y2 - y1;
            y2 = Mathf.Min(y2, t.height);
            h = Mathf.Min(h, y2 - y1);
            if (w <= 0 || h <= 0) return null;
            return UnityEngine.Sprite.Create(t, new Rect(x1, t.height - y1 - h, w, h), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
        }

        /// <summary>1024×768 기준 화면 좌표에 그림 하나 (원작 sprite)</summary>
        public static VisualElement Sprite(VisualElement stage, string tex, RectInt src, RectInt dst)
        {
            var e = new VisualElement { pickingMode = PickingMode.Ignore };
            Place(e, dst);
            var sp = Crop(tex, src.x, src.y, src.x + src.width, src.y + src.height);
            if (sp != null) e.style.backgroundImage = new StyleBackground(sp);
            stage.Add(e);
            return e;
        }

        public static void Place(VisualElement e, RectInt dst)
        {
            e.style.position = Position.Absolute;
            e.style.left = dst.x; e.style.top = dst.y;
            e.style.width = dst.width; e.style.height = dst.height;
        }

        /// <summary>
        /// 원작 버튼: 상태 그림 4칸을 마우스에 따라 바꿈 (보통 0 · 올림 1 · 누름 2). 원작 xml button.
        /// src 는 원작 source rect 의 x·y·폭 (높이 = 상태 하나 = dst 높이)
        /// </summary>
        public static VisualElement Button(VisualElement stage, string tex, int srcX, int srcY, int srcW, RectInt dst, System.Action onClick)
        {
            int h = dst.height;
            var states = new UnityEngine.Sprite[3];
            for (int i = 0; i < 3; i++) states[i] = Crop(tex, srcX, srcY + i * h, srcX + srcW, srcY + (i + 1) * h);
            var b = new VisualElement { focusable = true };
            // 단추 소리 구분 (GxAudio): 시작화면 메뉴 단추(main_button = 원작 ID 1802~1805)는 ui_btn_03, 그 밖은 ui_btn_01 — exe 0x46cb4c
            b.AddToClassList(tex == "main_button" ? "gx-btn-main" : "gx-btn");
            Place(b, dst);
            bool over = false, down = false;
            void Refresh()
            {
                var s = states[down && over ? 2 : over ? 1 : 0];
                if (s != null) b.style.backgroundImage = new StyleBackground(s);
            }
            b.RegisterCallback<PointerEnterEvent>(_ => { over = true; Refresh(); });
            b.RegisterCallback<PointerLeaveEvent>(_ => { over = false; down = false; Refresh(); });
            b.RegisterCallback<PointerDownEvent>(_ => { down = true; Refresh(); });
            b.RegisterCallback<PointerUpEvent>(_ =>
            {
                bool click = down && over;
                down = false; Refresh();
                if (click) onClick?.Invoke();
            });
            Refresh();
            stage.Add(b);
            return b;
        }

        /// <summary>원작 xml rect "x1 y1 x2 y2" → RectInt</summary>
        public static RectInt R(int x1, int y1, int x2, int y2) => new RectInt(x1, y1, x2 - x1, y2 - y1);
    }
}
