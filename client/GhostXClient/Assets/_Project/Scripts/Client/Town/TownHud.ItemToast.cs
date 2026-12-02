using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 아이템 획득 알림 (이슈 #13, 사용자 확정 2026-12-02 — 시안 01.Rebuild/10-아이템_획득_알림_시안.html 2판 기본값).
    /// 한 줄 = [가방 아이콘] (이름) × N 개 획득하였습니다.
    ///   - 색: 이름만 파랑 #5AA8FF(원작 s_01982 [blue]) · 나머지 흰. 크기: 아이콘 44 · 수량 숫자 30(Chakra Petch) · 이름 18 · 문장 15.
    ///   - 1개도 「× 1 개」 (사용자 지정 — 을/를 조사 처리 없음). 숫자와 「개」 사이 한 칸. 이름 괄호 유지. 아이콘 바탕 없음.
    ///   - 위치: 위 17% (맵 이동 알림 Toast 는 28% 그대로). 여러 줄 = 아이콘 세로줄 맞춤(줄은 왼쪽 맞춤, 묶음 전체는 화면 가운데).
    ///   - 같은 아이템 id 가 떠 있는 줄에 또 오면 새 줄 대신 개수만 더하고 남은 시간을 1.5초로 되돌림.
    ///   - 관리자 · 레벨 업 배너(_banner, 위 28%)가 떠 있어도 제자리. 쌓인 줄이 배너에 닿으면 가장 오래된 줄부터 지움(맨 새 줄 하나는 남김).
    ///   - 움직임은 기존 Toast 그대로(들어올 때 0.15초 · 끝 0.5초 흐려짐 · 최대 ToastMax 줄).
    /// 아이콘 = InventoryPanel.ItemIcon (없으면 그쪽이 Error 를 남기고 여기선 글만 — 다른 그림으로 대체하지 않음).
    /// </summary>
    public sealed partial class TownHud
    {
        public const int ItemToastIconPx = 44, ItemToastCountFont = 30, ItemToastNameFont = 18, ItemToastRestFont = 15;
        /// <summary>화면 위에서 % (대상 창 위 10px · 약 90px 아래 — 1343×635 기준 17% ≈ 108px)</summary>
        public const float ItemToastTopPercent = 17f;
        public static readonly Color ItemToastNameColor = new Color32(0x5A, 0xA8, 0xFF, 0xFF);
        static readonly Color ItemToastRestColor = Color.white;
        /// <summary>떠 있는 줄에 개수가 더해질 때 숫자가 커졌다 돌아오는 시간 · 배율 (시안 bump .25s · 1.45)</summary>
        const float ItemToastBumpSec = 0.25f, ItemToastBumpScale = 1.45f;
        /// <summary>
        /// UI Toolkit 은 바닥선(baseline) 정렬이 없어 글 칸을 아래 맞춤 → 큰 글자는 글자 아래 여백(descent)만큼 기준선이 떠 보임.
        /// 크기 차이 × 이 비율만큼 큰 글자를 내려 기준선을 맞춤 (추정값 0.2em — Play 화면에서 확인)
        /// </summary>
        const float ItemToastDescentRatio = 0.2f;

        sealed class ItemToastRow
        {
            public VisualElement Row;
            public Label Count;
            public int ItemId, N;
            public float Total, Age, Bump;
        }

        VisualElement _itemToastCol;
        readonly List<ItemToastRow> _itemToasts = new List<ItemToastRow>();
        static Font s_itemToastNumFont;
        static bool s_itemToastNumFontMissing;

        /// <summary>아이템 획득 한 줄 (같은 아이템이 떠 있으면 개수만 더함). count = 이번에 얻은 개수(아이템 id 로 모은 합계)</summary>
        public void ItemToast(int itemId, string name, int count, float seconds = ToastPickupSeconds)
        {
            EnsureBuilt();
            if (count <= 0 || string.IsNullOrEmpty(name)) return;
            seconds = Mathf.Max(seconds, ToastFadeIn + 0.05f);
            foreach (var t in _itemToasts)
            {
                if (t.ItemId != itemId || t.Age >= t.Total) continue;
                t.N += count;
                t.Count.text = t.N.ToString();
                t.Total = Mathf.Max(t.Age, ToastFadeIn) + seconds;   // 남은 시간 = 다시 1.5초 (이미 다 나타난 줄은 다시 흐려졌다 나타나지 않음)
                t.Bump = ItemToastBumpSec;
                return;
            }

            if (_itemToastCol == null)
            {
                _itemToastCol = new VisualElement { pickingMode = PickingMode.Ignore, name = "ItemToasts" };
                _itemToastCol.style.position = Position.Absolute;
                _itemToastCol.style.top = Length.Percent(ItemToastTopPercent);
                _itemToastCol.style.left = Length.Percent(50);
                _itemToastCol.style.translate = new Translate(Length.Percent(-50), 0);   // 묶음 전체는 화면 가운데
                _itemToastCol.style.flexDirection = FlexDirection.Column;
                _itemToastCol.style.alignItems = Align.FlexStart;                          // 줄은 왼쪽 맞춤 → 아이콘끼리 세로 한 줄
                _root.Add(_itemToastCol);
            }

            var row = new VisualElement { pickingMode = PickingMode.Ignore };
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;   // 아이콘 세로 가운데 = 글 줄 가운데
            row.style.marginBottom = 4;
            row.style.opacity = 0f;

            var sp = InventoryPanel.ItemIcon(itemId);   // 없으면 ItemIcon 이 Error → 글만
            if (sp != null)
            {
                var icon = new VisualElement { pickingMode = PickingMode.Ignore };
                icon.style.width = ItemToastIconPx; icon.style.height = ItemToastIconPx;
                icon.style.flexShrink = 0;
                icon.style.marginRight = 8;
                icon.style.backgroundImage = new StyleBackground(sp);
                icon.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
                row.Add(icon);
            }

            var text = new VisualElement { pickingMode = PickingMode.Ignore };
            text.style.flexDirection = FlexDirection.Row;
            text.style.alignItems = Align.FlexEnd;
            text.Add(ItemToastLabel($"({name})", ItemToastNameFont, ItemToastNameColor));
            var x = ItemToastLabel("×", ItemToastRestFont, ItemToastRestColor);
            x.style.marginLeft = 6; x.style.marginRight = 3;
            text.Add(x);
            var cnt = ItemToastLabel(count.ToString(), ItemToastCountFont, Color.white);
            var nf = ItemToastNumFont();
            if (nf != null) { cnt.style.unityFontDefinition = FontDefinition.FromFont(nf); cnt.style.unityFontStyleAndWeight = FontStyle.Normal; }   // 글꼴 파일 자체가 굵은 기울임
            cnt.style.transformOrigin = new TransformOrigin(Length.Percent(50), Length.Percent(70));
            text.Add(cnt);
            var rest = ItemToastLabel("개 획득하였습니다.", ItemToastRestFont, ItemToastRestColor);
            rest.style.marginLeft = 5;   // 숫자와 「개」 사이 한 칸 (사용자 지정 12-02)
            text.Add(rest);
            row.Add(text);

            _itemToastCol.Add(row);
            _itemToasts.Add(new ItemToastRow { Row = row, Count = cnt, ItemId = itemId, N = count, Total = seconds });
            while (_itemToasts.Count > ToastMax) { _itemToasts[0].Row.RemoveFromHierarchy(); _itemToasts.RemoveAt(0); }
        }

        static Label ItemToastLabel(string s, int size, Color color)
        {
            var l = new Label(s) { pickingMode = PickingMode.Ignore, enableRichText = false };
            l.style.fontSize = size;
            l.style.unityFontStyleAndWeight = FontStyle.Bold;
            l.style.color = color;
            l.style.unityTextOutlineColor = Color.black;
            l.style.unityTextOutlineWidth = 1.5f;
            l.style.whiteSpace = WhiteSpace.NoWrap;
            l.style.marginTop = 0; l.style.marginLeft = 0; l.style.marginRight = 0;
            l.style.paddingTop = 0; l.style.paddingBottom = 0; l.style.paddingLeft = 0; l.style.paddingRight = 0;
            l.style.marginBottom = -Mathf.Round((size - ItemToastRestFont) * ItemToastDescentRatio);   // 기준선 맞춤 (위 주석)
            return l;
        }

        static Font ItemToastNumFont()
        {
            if (s_itemToastNumFont != null) return s_itemToastNumFont;
            if (s_itemToastNumFontMissing) return null;
            s_itemToastNumFont = Resources.Load<Font>(VitalFont);
            if (s_itemToastNumFont == null)
            {
                s_itemToastNumFontMissing = true;
                Debug.LogError($"[GhostX] 아이템 획득 알림: 수량 숫자 글꼴 파일 없음 (Resources/{VitalFont}) → 수량 숫자가 기본 글꼴로 보임");
            }
            return s_itemToastNumFont;
        }

        void TickItemToasts()
        {
            if (_itemToastCol == null || _itemToasts.Count == 0) return;
            // 위 가운데 보스 정보 창(사용자 지정 2026-12-02)이 떠 있고 17% 자리와 겹치면 그 아래로 비켜남, 닫히면 17% 로 돌아옴
            float h = _root.resolvedStyle.height;
            if (TopCenterReserve > 0f && !float.IsNaN(h) && TopCenterReserve + TopCenterGap > h * ItemToastTopPercent / 100f)
                _itemToastCol.style.top = TopCenterReserve + TopCenterGap;
            else
                _itemToastCol.style.top = Length.Percent(ItemToastTopPercent);
            float dt = Mathf.Min(Time.unscaledDeltaTime, ToastMaxStep);
            for (int i = _itemToasts.Count - 1; i >= 0; i--)
            {
                var t = _itemToasts[i];
                t.Age += dt;
                if (t.Age >= t.Total) { t.Row.RemoveFromHierarchy(); _itemToasts.RemoveAt(i); continue; }
                float left = t.Total - t.Age;
                t.Row.style.opacity = Mathf.Min(Mathf.Clamp01(t.Age / ToastFadeIn), Mathf.Clamp01(left / ToastFadeOut));
                if (t.Bump > 0f)
                {
                    t.Bump = Mathf.Max(0f, t.Bump - dt);
                    float k = 1f - t.Bump / ItemToastBumpSec;
                    float s = Mathf.Lerp(ItemToastBumpScale, 1f, 1f - (1f - k) * (1f - k));   // ease-out
                    t.Count.style.scale = new Scale(new Vector3(s, s, 1f));
                }
            }
            // 관리자 · 레벨 업 배너가 떠 있어도 제자리. 쌓인 줄 아래 끝이 배너 위 끝에 닿으면 가장 오래된 줄부터 지움 (한 프레임에 한 줄, 다음 프레임 배치로 다시 판정)
            if (_banner != null && _itemToasts.Count > 1 && _banner.style.display.value == DisplayStyle.Flex)
            {
                var b = _banner.layout; var c = _itemToastCol.layout;
                if (!float.IsNaN(b.yMin) && b.height > 0f && !float.IsNaN(c.yMax) && c.height > 0f && c.yMax > b.yMin)
                {
                    _itemToasts[0].Row.RemoveFromHierarchy();
                    _itemToasts.RemoveAt(0);
                }
            }
        }
    }
}
