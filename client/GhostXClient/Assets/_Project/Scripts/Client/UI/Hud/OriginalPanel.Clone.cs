using System.Collections.Generic;
using System.Xml;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// 원작 xml 단추와 같은 그림 · 크기 · 상태(보통 · 올림 · 누름 · 막힘) · 글자 모양의 단추를 하나 더 만듦 — 원작 창에 없는 리메이크 단추용
    /// (예: 미션 상세창 [BOSS] = [시작] ID_MISSION_BTN_START 와 같은 m_1.png 알약, 2026-12-03 사용자 요청).
    /// 원작 단추 그림엔 글자가 박혀 있어 새 글자는 단추 글자(AddButtonCaption — 안쪽 판으로 원작 글자를 덮고 도현체)로 씀.
    /// 색은 원본 단추의 단추 글자 표(uibig_button_captions.csv) 색 그대로 — 표에 원본이 없으면 만들지 않음(Error, 박힌 원작 글자가 보이는 단추를 내보내지 않게)
    /// </summary>
    public sealed partial class OriginalPanel
    {
        readonly Dictionary<string, XmlNode> _buttonNodes = new Dictionary<string, XmlNode>();

        /// <param name="srcId">원본 원작 단추 id</param>
        /// <param name="newId">새 단추 id (OnClick · Show · Get 에 씀)</param>
        /// <param name="x">새 단추 왼쪽 (원작 px, 이 창 원점 기준) — 크기는 원본과 같음</param>
        /// <param name="caption">단추 글자</param>
        /// <param name="y">새 단추 위 (원작 px, 이 창 원점 기준) — 없으면 원본과 같은 위 (ESC 메뉴 [쇼핑타운] = 원작 빈 칸 자리, 12-03)</param>
        /// <returns>새 단추 (못 만들면 null + Error 로그)</returns>
        public VisualElement CloneButton(string srcId, string newId, int x, string caption, int? y = null)
        {
            if (!_buttonNodes.TryGetValue(srcId, out var src)) { Debug.LogError($"[GhostX] {Name}: 원본 단추 {srcId} 가 없어 {newId} 를 만들지 못함"); return null; }
            if (_els.ContainsKey(newId)) { Debug.LogError($"[GhostX] {Name}: 단추 {newId} 가 이미 있음"); return null; }
            if (!UibigCaptions().TryGetValue(srcId, out var cap))
            {
                Debug.LogError($"[GhostX] {Name}: 원본 단추 {srcId} 의 단추 글자 색이 표(uibig_button_captions.csv)에 없어 {newId} 를 만들지 못함 (박힌 원작 글자가 보이게 됨)");
                return null;
            }
            var n = src.CloneNode(true);
            var idNode = n.SelectSingleNode("id");
            var rectNode = n.SelectSingleNode("target/rect");
            if (idNode == null || rectNode == null) { Debug.LogError($"[GhostX] {Name}: 원본 단추 {srcId} xml 에 id · target/rect 가 없음"); return null; }
            var r = Rect(rectNode.InnerText);
            idNode.InnerText = newId;
            int top = y ?? r.y;
            rectNode.InnerText = $"{x} {top} {x + r.width} {top + r.height}";
            var e = Build(n);
            if (e == null) { Debug.LogError($"[GhostX] {Name}: 단추 {newId} 를 만들지 못함"); return null; }
            e.name = newId;
            _els[newId] = e;
            Root.Add(e);
            AddButtonCaption(e, r.width, r.height, caption, cap.Color, newId);
            return e;
        }
    }
}
