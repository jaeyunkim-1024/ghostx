using System;
using System.Collections.Generic;
using GhostX.Client.UI.Hud;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.Mission
{
    /// <summary>
    /// 원작 파티원 부활 창 party_rebirth.xml (ID_PARTITION_PARTYREBIRTH 93000, 화면 가운데 (−141,−110)).
    /// 근거: 30-미션_진행.md §10 (중국판 exe 창 생성 0x6be080 · 목록 0x6c1c20 · 줄 35px 0x6be230 · 선택 색 0x6be500 · [확인] 0xc89 0x6bdfd0)
    /// - 제목 u_00143 「파티원 부활」, 설명 u_00144 「부활시킬 파티원을 선택해주십시오.」(원문 가운데 공백 그대로 — 칸 폭에서 두 줄로 나뉨)
    /// - 목록 = 같은 맵의 쓰러진 파티원 최대 3명. 줄 수만큼 창 높이 (줄당 35px: 3명보다 적으면 MIDDLE 을 줄이고 아래·단추를 올림)
    /// - 줄 클릭 = 선택 (글자 색 선택 0xff1eebff · 보통 0xffebebeb), [확인] = 고른 사람에게 부활 요청 · [취소] = 닫기
    /// </summary>
    public sealed class PartyRevivePanel
    {
        const string P = "ID_PARTYREBIRTH_";
        const float RowStep = 35f;
        static readonly Color Sel = MissionUiKit.Argb(0xff1eebff), Normal = MissionUiKit.Argb(0xffebebeb);

        readonly VisualElement _root, _layer;
        readonly OriginalPanel _p;
        readonly List<(long Id, string Name)> _rows = new List<(long, string)>();
        readonly Dictionary<string, float> _baseTop = new Dictionary<string, float>();
        float _middleH;
        int _sel = -1;

        public Action<long> OnRevive;
        public bool Visible => _layer.style.display == DisplayStyle.Flex;

        public PartyRevivePanel(VisualElement root)
        {
            _root = root;
            _layer = MapUiKit.Layer(root, "mission-party-revive");
            _layer.style.display = DisplayStyle.None;
            _p = new OriginalPanel(_layer, "party_rebirth.xml");
            if (!_p.Loaded) { Debug.LogError("[GhostX] 파티원 부활 창(party_rebirth.xml)을 만들지 못함 → python -I tools/ui/import_hud_assets.py"); return; }
            _p.Root.pickingMode = PickingMode.Position;
            _p.SetText(P + "TXT_TITLE", "파티원 부활");   // u_00143
            _p.SetText(P + "TXT_EXPLAIN", "부활시킬 파티원을                   선택해주십시오.");   // u_00144 원문
            var ex = _p.Get<Label>(P + "TXT_EXPLAIN");
            if (ex != null) { ex.style.whiteSpace = WhiteSpace.Normal; ex.style.unityTextAlign = TextAnchor.UpperLeft; }
            for (int i = 1; i <= 3; i++)
            {
                int idx = i - 1;
                _p.OnClick($"{P}BTN_PARTY{i}", () => Select(idx));
                _p.OnClick($"{P}TXT_PARTY{i}", () => Select(idx));
            }
            _p.OnClick(P + "BTN_OK", Ok);
            _p.OnClick(P + "BTN_CANCEL", Close);
            foreach (var id in new[] { "SPR_BOTTOM", "BTN_OK", "BTN_CANCEL" })
                if (_p.Get(P + id) is VisualElement e) _baseTop[id] = e.style.top.value.value;
            if (_p.Get(P + "SPR_MIDDLE") is VisualElement mid) _middleH = mid.style.height.value.value;
            root.RegisterCallback<GeometryChangedEvent>(_ => Relayout());
        }

        /// <summary>쓰러진 파티원 (같은 맵, 최대 3명 — 넘치면 앞 3명)</summary>
        public void Open(IReadOnlyList<(long Id, string Name)> dead)
        {
            if (!_p.Loaded) return;
            _rows.Clear();
            for (int i = 0; i < dead.Count && i < 3; i++) _rows.Add(dead[i]);
            int n = _rows.Count;
            for (int i = 0; i < 3; i++)
            {
                bool has = i < n;
                _p.Show($"{P}BTN_PARTY{i + 1}", has);
                _p.Show($"{P}TXT_PARTY{i + 1}", has);
                _p.SetText($"{P}TXT_PARTY{i + 1}", has ? _rows[i].Name : "");
            }
            // 줄 수만큼 창 높이 (원작 0x6be230: 줄당 35px)
            float cut = RowStep * (3 - n);
            if (_p.Get(P + "SPR_MIDDLE") is VisualElement mid) mid.style.height = _middleH - cut;
            foreach (var kv in _baseTop)
                if (_p.Get(P + kv.Key) is VisualElement e) e.style.top = kv.Value - cut;
            Select(n > 0 ? 0 : -1);
            _layer.BringToFront();
            _layer.style.display = DisplayStyle.Flex;
            Relayout();
        }

        void Select(int i)
        {
            _sel = i >= 0 && i < _rows.Count ? i : -1;
            for (int k = 0; k < 3; k++)
                if (_p.Get<Label>($"{P}TXT_PARTY{k + 1}") is Label l) l.style.color = k == _sel ? Sel : Normal;
        }

        void Ok()
        {
            if (_sel < 0) return;
            var id = _rows[_sel].Id;
            Close();
            OnRevive?.Invoke(id);
        }

        public void Close() => _layer.style.display = DisplayStyle.None;

        void Relayout()
        {
            float w = _root.layout.width, h = _root.layout.height;
            if (float.IsNaN(w) || w <= 0 || h <= 0) return;
            _p.Layout(w, h, MapUiKit.HudScale(h));   // 던전 HUD 위 작은 창 — OriginalHud 와 같은 배율
        }
    }
}
