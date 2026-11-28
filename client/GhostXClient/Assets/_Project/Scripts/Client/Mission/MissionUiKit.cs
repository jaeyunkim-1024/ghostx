using GhostX.Client.UI.Hud;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.Mission
{
    /// <summary>
    /// 미션 창들 공용 (MISSION 2026-11-28, 01.Rebuild/03.원작_동작_분석/30-미션_진행.md).
    /// 원작은 1024×768 화면에 원작 px 그대로 그림 → 리메이크는 시티맵 · 미션 정보 창(MAPUI)과 같은 배율 min(w/1024, h/768).
    /// </summary>
    public static class MissionUiKit
    {
        public static float Scale(float w, float h) => Mathf.Min(w / 1024f, h / 768f);

        /// <summary>가운데 기준 원작 창 배치 (posoption 4)</summary>
        public static void Layout(OriginalPanel p, VisualElement root)
        {
            if (p == null || !p.Loaded) return;
            float w = root.layout.width, h = root.layout.height;
            if (float.IsNaN(w) || w <= 0 || h <= 0) return;
            p.Layout(w, h, Scale(w, h));
        }

        /// <summary>1024×768 전체 화면 원작 창 배치 (posoption 없음)</summary>
        public static void LayoutFull(OriginalPanel p, VisualElement root)
        {
            if (p == null || !p.Loaded) return;
            float w = root.layout.width, h = root.layout.height;
            if (float.IsNaN(w) || w <= 0 || h <= 0) return;
            MapUiKit.LayoutFull(p, null, w, h);
        }

        /// <summary>원작 px 사각형에 직접 만든 요소를 놓음 (OriginalPanel 이 그리지 않는 list 등)</summary>
        public static void Place(VisualElement e, float x1, float y1, float x2, float y2)
        {
            e.style.position = Position.Absolute;
            e.style.left = x1; e.style.top = y1; e.style.width = x2 - x1; e.style.height = y2 - y1;
        }

        public static Label Text(float size, Color color, TextAnchor align)
        {
            var l = new Label { pickingMode = PickingMode.Ignore, enableRichText = false };
            l.style.fontSize = size;
            l.style.color = color;
            l.style.unityTextAlign = align;
            l.style.whiteSpace = WhiteSpace.NoWrap;
            l.style.overflow = Overflow.Hidden;
            l.style.marginLeft = 0; l.style.marginRight = 0; l.style.marginTop = 0; l.style.marginBottom = 0;
            l.style.paddingLeft = 0; l.style.paddingRight = 0; l.style.paddingTop = 0; l.style.paddingBottom = 0;
            return l;
        }

        /// <summary>원작 ARGB 색 (0xff1eebff 등)</summary>
        public static Color Argb(uint v) =>
            new Color(((v >> 16) & 0xff) / 255f, ((v >> 8) & 0xff) / 255f, (v & 0xff) / 255f, ((v >> 24) & 0xff) / 255f);

        /// <summary>원작 PLAY TIME 형식 hh:mm:ss (03 문서 §8 영상 00:02:28)</summary>
        public static string Hms(int seconds)
        {
            if (seconds < 0) seconds = 0;
            return $"{seconds / 3600:00}:{seconds / 60 % 60:00}:{seconds % 60:00}";
        }

        /// <summary>
        /// 미션 제목 그림 (mission_title.xml, exe 0x6bfb60): 본편 = mission_N (그림 글자 "MISSION 01" 확인), 미궁 = migoong_N.
        /// migoong 번호는 그림을 열어 확인: 0 = 최종훈련코스(1003) · 1 = 악마의 발톱(1001) · 2 = 홍염(1002) · 3 = 북풍의 언덕(1004) · 15 = 악마의 뿔(1016)
        /// → 1004~1016 은 키 − 1001 (4~14 는 같은 규칙으로 추정). 중국판 전용 미션(2차)은 아직 그림 반입 안 함 → null
        /// </summary>
        public static string TitleArt(int missionId)
        {
            if (missionId >= 1 && missionId <= 29) return $"mission_{missionId}";
            if (missionId == 1003) return "migoong_0";
            if (missionId == 1001 || missionId == 1002) return $"migoong_{missionId - 1000}";
            if (missionId >= 1004 && missionId <= 1016) return $"migoong_{missionId - 1001}";
            return null;
        }

        /// <summary>결과 창 EXP 큰 숫자 = yogeect_04 숫자 그림 (334~744 × 5~57, 0~9 한 자 41px — 그림 확인)</summary>
        public static Sprite ExpDigit(int d) => HudArt.Crop("yogeect_04", 334 + 41 * d, 5, 334 + 41 * (d + 1), 57);
    }
}
