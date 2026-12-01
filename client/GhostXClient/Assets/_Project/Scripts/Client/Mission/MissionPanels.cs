using System;
using System.Collections.Generic;
using GhostX.Client.Town;
using GhostX.Client.UI.Hud;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.Mission
{
    /// <summary>
    /// 미션 결과 창 mission_result.xml (ID_PARTITION_MSNRESULT 62200) — 한국판 칸.
    /// 근거: 23-원작_UI_창.md §4-2 · 30-미션_진행.md §6 · 03 문서 §8 (영상 2:33 결과 창)
    /// - 왼쪽 "미션 플레이 정보": DEATH · PLAY TIME(hh:mm:ss) · MONSTER KILLS · BOSS KILLS · MAX COMBO (22pt)
    /// - 오른쪽 "미션 경험치": 최초 클리어 FCLEAR(처음 깼을 때만 — 추정) · 퀘스트 진행 "100 %" · 미션 점수 · EXP 큰 숫자(yogeect_04 숫자 그림)
    /// - 값마다 0.5초 동안 0 → 목표로 차례로 (exe 0x7a3360), 다 오른 뒤 5.5초에 CLICK · LIGHT 깜빡임
    /// - 보상(PERFECT CLEAR보상 칸 · 개수 · 보상칭호)은 클리어 byte = 1 일 때만 (exe 0x7a3c71)
    /// - [확인](닫기 단추 자리 BTN_OK) → 결과 창 숨김 → 랭킹2 (exe 0x7a3734)
    /// </summary>
    public sealed class MissionResultPanel
    {
        const string P = "ID_MSNRESULT_";
        readonly VisualElement _root, _layer;
        readonly OriginalPanel _p;
        readonly VisualElement _expRow;
        S2C_MissionResult _r;
        float _t = -1f;
        long[] _targets = Array.Empty<long>();
        /// <summary>보상 칸 설명창 (피드백 18 후속 — 미션 정보 창 MapUiMissionInfo 와 같은 방식) · 칸별 원작 표 "번호 등급 종류 값…" (보이는 칸만, 아니면 null)</summary>
        readonly ItemTip _tip;
        readonly string[] _rewardRaw = new string[3];
        /// <summary>내 캐릭터 (설명창 성별 · 레벨 빨강 · 세트 낀 수)</summary>
        public Func<GhostX.Client.Net.SessionState> Viewer;

        public Action<S2C_MissionResult> OnOk;
        public bool Visible => _layer.style.display == DisplayStyle.Flex;

        // 차례로 오르는 칸 (원작 순서는 xml 위→아래·왼→오른으로 추정)
        static readonly string[] Steps = { "TXT_DEATH", "TXT_TIME", "TXT_MONSTER", "TXT_BOSS", "TXT_COMBO", "TXT_MISSION_CLEAR", "TXT_MISSION_POINT", "EXP" };

        public MissionResultPanel(VisualElement root)
        {
            _root = root;
            _layer = MapUiKit.Layer(root, "mission-result");
            _layer.style.display = DisplayStyle.None;
            _p = new OriginalPanel(_layer, "mission_result.xml");
            if (!_p.Loaded) { Debug.LogError("[GhostX] 미션 결과 창(mission_result.xml)을 만들지 못함 → python -I tools/ui/import_hud_assets.py"); return; }
            _p.Root.pickingMode = PickingMode.Position;   // 뒤 게임 화면 클릭 막음
            _p.SetText(P + "SPR_RESLB60", "보상칭호 :");   // 미션 창 PETCU56 과 같은 자리 글 (원작 그림 글자 아님)
            _p.Show(P + "SPR_EXP_NUM", false);   // 한 자 칸 — 아래에서 자릿수만큼 다시 그림
            _expRow = new VisualElement { pickingMode = PickingMode.Ignore };
            _expRow.style.flexDirection = FlexDirection.RowReverse;   // 오른쪽 끝(741)을 기준으로 왼쪽으로 늘어남
            MissionUiKit.Place(_expRow, 741 - 41 * 12, 313, 741, 365);
            _p.Root.Add(_expRow);
            _p.OnClick(P + "BTN_OK", Ok);
            // PERFECT CLEAR 보상 칸 마우스 올림 = 아이템 설명창 (가방과 같은 InventoryPanel.Describe, 등급 · 노란 옵션 = 원작 list_mission rewardItem 표 값 — 서버 지급과 같은 해석)
            _tip = new ItemTip(root);   // 창보다 뒤에 만들어 위에 뜸 (보일 때 BringToFront)
            for (int i = 0; i < 3; i++)
            {
                var cell = _p.Get($"{P}SPR_RWITEM{i + 1}");
                if (cell == null) { Debug.LogError($"[GhostX] mission_result.xml 에 {P}SPR_RWITEM{i + 1} 가 없음 — 그 칸 설명창 없음"); continue; }
                int slot = i;
                cell.pickingMode = PickingMode.Position;
                cell.RegisterCallback<PointerEnterEvent>(_ => ShowRewardTip(slot, cell));
                cell.RegisterCallback<PointerLeaveEvent>(_ => _tip.Hide());
            }
            root.RegisterCallback<GeometryChangedEvent>(_ => MissionUiKit.Layout(_p, _root));
        }

        void ShowRewardTip(int slot, VisualElement cell)
        {
            var raw = _rewardRaw[slot];
            if (!Visible || string.IsNullOrEmpty(raw)) { _tip.Hide(); return; }
            var t = raw.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (t.Length == 0 || !int.TryParse(t[0], out var itemId) || !ClientData.Data.Items.ContainsKey(itemId)) { _tip.Hide(); return; }
            int cnt = _r != null && ClientData.Data.Missions.TryGetValue(_r.MissionId, out var m) ? Math.Max(1, m.RewardCount(slot)) : 1;
            _tip.ShowItem(new ItemSlotInfo { ItemId = itemId, Count = cnt }, Viewer?.Invoke(), cell.worldBound, null, GhostX.Client.Net.ItemExtraCache.FromOriginal(raw));
        }

        public void Open(S2C_MissionResult r, MissionDef m)
        {
            if (!_p.Loaded) return;
            _r = r;
            _targets = new long[] { r.Deaths, r.Seconds, r.MonsterKills, r.BossKills, r.MaxCombo, r.QuestPercent, r.Score, r.Exp };
            _p.Show(P + "SPR_FCLEAR", r.FirstClear);
            bool cleared = r.Kind != MissionRules.Fail;
            for (int i = 0; i < 3; i++)
            {
                int itemId = cleared && m != null ? m.RewardItemId(i) : 0;
                var icon = itemId > 0 ? InventoryPanel.ItemIcon(itemId) : null;
                if (itemId > 0 && icon == null) Debug.LogError($"[GhostX] 미션 {r.MissionId} 보상 {itemId} 아이콘 없음 → 빈 칸");
                _p.SetSprite($"{P}SPR_RWITEM{i + 1}", icon);
                _p.Show($"{P}SPR_RWITEM{i + 1}", icon != null);
                _rewardRaw[i] = icon != null ? m.Rewards[i] : null;   // 설명창 (ShowRewardTip)
                int cnt = itemId > 0 ? m.RewardCount(i) : 0;
                _p.SetText($"{P}SPR_RWCNT{i + 1}", cnt > 1 ? cnt.ToString() : "");   // 원작: 1보다 클 때만
            }
            _p.SetText(P + "TXT_RWTITLE", !cleared ? "" : m == null || string.IsNullOrEmpty(m.RewardTitle) ? "(없음)" : m.RewardTitle);   // s_00425
            _p.Show(P + "SPR_RESLB60", cleared);
            _t = 0f;
            SetValues(0f);
            _layer.BringToFront();
            _layer.style.display = DisplayStyle.Flex;
            MissionUiKit.Layout(_p, _root);
        }

        public void Tick(float dt)
        {
            if (!Visible || _t < 0f) return;
            _t += dt;
            SetValues(_t);
            float last = Steps.Length * MissionRules.ResultCountSeconds;
            bool blink = _t >= last + MissionRules.ResultClickDelay && Mathf.Repeat(_t, 0.8f) < 0.5f;   // 깜빡임 주기는 원작 값 못 읽음 (추정 0.8초)
            _p.Show(P + "SPR_CLICK", blink);
            _p.Show(P + "SPR_LIGHT", blink);
        }

        void SetValues(float t)
        {
            for (int i = 0; i < Steps.Length; i++)
            {
                float k = Mathf.Clamp01((t - i * MissionRules.ResultCountSeconds) / MissionRules.ResultCountSeconds);
                long v = (long)Math.Round(_targets[i] * (double)k);
                switch (Steps[i])
                {
                    case "TXT_TIME": _p.SetText(P + Steps[i], MissionUiKit.Hms((int)v)); break;
                    case "TXT_MISSION_CLEAR": _p.SetText(P + Steps[i], $"{v} %"); break;   // 원작 "100 %"
                    case "EXP": SetExp(v); break;
                    default: _p.SetText(P + Steps[i], v.ToString()); break;
                }
            }
        }

        void SetExp(long v)
        {
            _expRow.Clear();
            var s = Math.Max(0, v).ToString();
            for (int i = s.Length - 1; i >= 0; i--)
            {
                var d = new VisualElement { pickingMode = PickingMode.Ignore };
                d.style.width = 41; d.style.height = 52; d.style.flexShrink = 0;
                var sp = MissionUiKit.ExpDigit(s[i] - '0');
                if (sp != null) { d.style.backgroundImage = new StyleBackground(sp); d.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100)); }
                _expRow.Add(d);
            }
        }

        void Ok()
        {
            if (!Visible) return;
            _layer.style.display = DisplayStyle.None;
            _tip?.Hide();
            _t = -1f;
            var r = _r; _r = null;
            if (r != null) OnOk?.Invoke(r);
        }

        public void Close() => Ok();
    }

    /// <summary>
    /// 미션 랭킹 창 — mission_ranking.xml (62100, 미션 정보 창 [랭킹보기]) · mission_ranking2.xml (62300, 결과 창 [확인] 뒤).
    /// 근거: 23-원작_UI_창.md §4-5 · 30-미션_진행.md §7 (중국판 exe 0x594110 · 0x7a4310 · 0x7a4080)
    /// - 목록 LST_RANK: 원작 list 컨트롤은 OriginalPanel 이 그리지 않음 → 같은 자리에 줄을 직접 만듦. 열 폭 0.336 / 0.460 / 0.204 (순위 · 이름 · 점수)
    /// - 색: 1위 0xff0780fb · 내 이름 0xffffe404 · 그 밖 흰색. 내 칸 MYNAME · MYSCORE(· ranking2 는 MYRANK)
    /// - ranking2 는 CLICK · LIGHT 깜빡임, 닫으면 미션 창 다시 요청(exe 0x7a36f9 → 리메이크 C2S_MissionRecordsReq)
    /// </summary>
    public sealed class MissionRankingPanel
    {
        readonly VisualElement _root, _layer;
        readonly OriginalPanel _p;
        readonly ScrollView _list;
        readonly bool _second;
        readonly string _pre;
        readonly float _rowH, _font;
        float _t;

        public Action OnClose;
        public int MissionId { get; private set; }
        public bool Visible => _layer.style.display == DisplayStyle.Flex;

        /// <param name="second">true = mission_ranking2 (결과 뒤)</param>
        public MissionRankingPanel(VisualElement root, bool second)
        {
            _root = root;
            _second = second;
            _pre = second ? "ID_MSNRANKING2_" : "ID_MSNRANKING_";
            var xml = second ? "mission_ranking2.xml" : "mission_ranking.xml";
            _layer = MapUiKit.Layer(root, second ? "mission-ranking2" : "mission-ranking");
            _layer.style.display = DisplayStyle.None;
            _p = new OriginalPanel(_layer, xml);
            if (!_p.Loaded) { Debug.LogError($"[GhostX] 미션 랭킹 창({xml})을 만들지 못함 → python -I tools/ui/import_hud_assets.py"); return; }
            _p.Root.pickingMode = PickingMode.Position;
            // 줄 글 크기 = 같은 창의 내 칸 글 크기 (ranking 12 · ranking2 14), 줄 높이는 원작 값 못 읽음 → 글 크기 + 6 (추정)
            _font = second ? 14 : 12;
            _rowH = _font + 6;
            _list = new ScrollView(ScrollViewMode.Vertical);
            _list.verticalScrollerVisibility = ScrollerVisibility.Hidden;
            _list.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            if (second) MissionUiKit.Place(_list, 35, 95, 485, 395); else MissionUiKit.Place(_list, 29, 144, 294, 309);
            _p.Root.Add(_list);
            _p.OnClick(_pre + "BTN_CLOSE", Close);
            if (second) { _p.Show(_pre + "SPR_CLICK", false); _p.Show(_pre + "SPR_LIGHT", false); }
            root.RegisterCallback<GeometryChangedEvent>(_ => MissionUiKit.Layout(_p, _root));
        }

        /// <summary>요청을 보낸 뒤 바로 빈 창으로 엶 (응답이 오면 Fill)</summary>
        public void Open(MissionDef m)
        {
            if (!_p.Loaded) return;
            MissionId = m != null ? m.Id : 0;
            if (!_second) _p.SetText(_pre + "TXT_TITLE", m != null ? m.DisplayTitle : "");   // 미션 창과 같은 제목 (s_00421)
            _list.Clear();
            _p.SetText(_pre + "TXT_MYNAME", ""); _p.SetText(_pre + "TXT_MYSCORE", "");
            if (_second) _p.SetText(_pre + "TXT_MYRANK", "");
            _t = 0f;
            _layer.BringToFront();
            _layer.style.display = DisplayStyle.Flex;
            MissionUiKit.Layout(_p, _root);
        }

        public void Fill(S2C_MissionRanking r, string myName)
        {
            if (!_p.Loaded || r.MissionId != MissionId) return;
            _list.Clear();
            foreach (var e in r.Entries)
            {
                bool me = e.Rank == r.MyRank && r.MyRank > 0;
                var color = me ? MissionUiKit.Argb(0xffffe404) : e.Rank == 1 ? MissionUiKit.Argb(0xff0780fb) : Color.white;
                _list.Add(Row(e.Rank.ToString(), e.Name, e.Score.ToString(), color));
            }
            _p.SetText(_pre + "TXT_MYNAME", r.MyRank > 0 ? myName : "");
            _p.SetText(_pre + "TXT_MYSCORE", r.MyRank > 0 ? r.MyScore.ToString() : "");
            if (_second) _p.SetText(_pre + "TXT_MYRANK", r.MyRank > 0 ? r.MyRank.ToString() : "-");
        }

        VisualElement Row(string rank, string name, string score, Color color)
        {
            var row = new VisualElement { pickingMode = PickingMode.Ignore };
            row.style.flexDirection = FlexDirection.Row;
            row.style.height = _rowH; row.style.flexShrink = 0;
            void Cell(string text, float frac, TextAnchor align)
            {
                var l = MissionUiKit.Text(_font, color, align);
                l.text = text;
                l.style.width = Length.Percent(frac * 100f);
                l.style.height = _rowH;
                row.Add(l);
            }
            // 열 폭 = 원작 0.336 / 0.460 / 0.204 (exe 0x7a4310), 맞춤은 머리 글(순위 · 캐릭터명 · 포인트) 자리를 따라 가운데 (추정)
            Cell(rank, 0.336f, TextAnchor.MiddleCenter);
            Cell(name, 0.460f, TextAnchor.MiddleCenter);
            Cell(score, 0.204f, TextAnchor.MiddleCenter);
            return row;
        }

        public void Tick(float dt)
        {
            if (!Visible || !_second) return;
            _t += dt;
            bool blink = Mathf.Repeat(_t, 0.8f) < 0.5f;   // 깜빡임 주기 추정 (결과 창과 같게)
            _p.Show(_pre + "SPR_CLICK", blink);
            _p.Show(_pre + "SPR_LIGHT", blink);
        }

        public void Close()
        {
            if (!Visible) return;
            _layer.style.display = DisplayStyle.None;
            OnClose?.Invoke();
        }
    }
}
