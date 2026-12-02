using System;
using System.Collections.Generic;
using GhostX.Client.Town;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// 원작 미션 정보 창 mission.xml (ID_PARTITION_MISSION 62000) — 시티맵에서 미션 단추를 누르면 가운데에 뜸.
    /// 근거: 23-원작_UI_창.md §4-1 (중국판 exe 0x7a45b0 채우기), 05-던전_입장_흐름.md §1, 영상 k7JwK2qLNXw 0:03~0:05
    /// (악마의 발톱: 제목 · Lv. 10 · 그림 · 퍼펙트 클리어 조건 "노데쓰 여부 : 노데쓰 클리어" · 필요 아이템 3칸 · 설명 · [시작] ·
    ///  PERFECT CLEAR보상 3칸 · 보상칭호 : 악마의 발톱 돌파 · High Score 0 · [랭킹보기] · 닫기 — 확인).
    /// - 위치: 가운데 (−199,−243) 원작 px. 시티맵(1024×768 전체 화면)과 같은 배율로 그림 (원작은 같은 해상도 위에 겹쳐 그림)
    /// - 제목: 미션 키 ≤ 1000 → "미션 %d.  %s" (s_00421), 추가 던전은 제목만 (exe 0x7a4624)
    /// - 그림: m_missionPic1 을 6×6 칸(158×148)으로 잘라 missions.csv png "1 열 행" 칸 (exe 0x7a4730)
    /// - 퍼펙트 조건: 있는 조건만 위 줄부터 (s_00422~424), 달성한 줄 = REDLINE, 클리어했으면 CLEARMARK (exe 0x7a4850 · 0x7a28ee)
    /// - [시작] = 원작 0x7677 → C2S_MissionStart (서버 판정 · 결과는 S2C_DungeonEnterResult). 창 닫음
    /// - [랭킹보기] = 랭킹 창(MISSION 작업자 N) 아직 없음 → 안내
    /// - [BOSS] = 원작에 없는 리메이크 개선 (2026-12-03 사용자 요청): 클리어한 미션만 [시작] 오른쪽에 → C2S_MissionStart.Boss (보스 방부터 다시 돌기, 기록 없음)
    /// 이 창은 MAPUI(시티맵) 흐름용 — MISSION 작업자의 미션 창(MissionWindow)이 생기면 그쪽으로 합칠 것.
    /// </summary>
    public sealed class MapUiMissionInfo
    {
        const string Pic = "m_missionpic1";
        const int PicCellW = 158, PicCellH = 148;   // xml source 0 0 948 888 = 6×6 칸

        readonly VisualElement _root, _layer;
        readonly OriginalPanel _p;
        readonly Label _story;
        MissionDef _m;
        /// <summary>아이템 칸 설명창 (피드백 18 후속) · 칸 id → 원작 표 "번호 등급 종류 값…"</summary>
        readonly ItemTip _tip;
        readonly Dictionary<string, string> _cellRaw = new Dictionary<string, string>();
        /// <summary>내 캐릭터 (설명창 성별 · 레벨 빨강 · 세트 낀 수)</summary>
        public Func<GhostX.Client.Net.SessionState> Viewer;

        /// <summary>[시작] → 미션 키</summary>
        public Action<int> OnStart;
        public Action<int> OnRanking;
        /// <summary>
        /// [BOSS] (2026-12-03 사용자 요청, 원작에 없음): 보이는지(클리어한 미션 · 보스 방 있음 — Shared MissionBossEntryRules.ButtonVisible) · 누름 → 미션 키.
        /// [시작]과 같은 그림 · 크기 · 글꼴 · 색 (OriginalPanel.CloneButton), 순서 [시작][BOSS] — 보일 때만 [시작]을 왼쪽 칸으로 옮기고 설명 글을 단추 줄 위까지로 줄임
        /// </summary>
        public Func<MissionDef, bool> CanBoss;
        public Action<int> OnBoss;
        const string BossBtn = "GX_MISSION_BTN_BOSS";
        /// <summary>원작 [시작] 자리 x (mission.xml 402~492) · [BOSS] 가 보일 때 [시작] x (BOSS 가 원작 [시작] 자리, 사이 4px) · 설명 글 칸 위 · 원작 높이 · 단추 줄 위 2px 까지 높이</summary>
        const int StartX = 402, StartXWithBoss = 402 - 90 - 4, StoryH = 59, StoryHWithBoss = 221 - 2 - 173;
        readonly VisualElement _bossBtn;

        public bool Visible => _layer.style.display == DisplayStyle.Flex;
        public int MissionId => _m != null ? _m.Id : 0;

        static readonly string[] Hide = { "ID_MISSION_BTN_GROUPSTART" };

        public MapUiMissionInfo(VisualElement root)
        {
            _root = root;
            _layer = MapUiKit.Layer(root, "mapui-mission");
            _layer.style.display = DisplayStyle.None;
            _p = new OriginalPanel(_layer, "mission.xml", Hide);
            if (!_p.Loaded) { Debug.LogError("[GhostX] 미션 정보 창(mission.xml)을 만들지 못함 → python -I tools/ui/import_hud_assets.py"); return; }
            // 원작 그림 글자가 아닌 xml 글(textout)은 OriginalPanel 이 비워 두므로 원작 글을 다시 넣음
            _p.SetText("ID_MISSION_TXT_IFTITLE", "퍼펙트 클리어 조건");
            _p.SetText("ID_MISSION_TXT_NEED", "필요");
            _p.SetText("ID_PETMAKE_ONLY_SPR_PETCU56", "보상칭호 :");
            var his = _p.Get<ScrollView>("ID_MISSION_HIS_STORY");
            _story = new Label { pickingMode = PickingMode.Ignore, enableRichText = false };
            _story.style.fontSize = 12;
            _story.style.color = Color.white;
            _story.style.whiteSpace = WhiteSpace.Normal;
            _story.style.marginLeft = 0; _story.style.marginTop = 0; _story.style.paddingLeft = 0; _story.style.paddingTop = 0;
            if (his != null) his.Add(_story);
            _p.OnClick("ID_MISSION_BTN_START", () => { var id = MissionId; Close(); if (id != 0) OnStart?.Invoke(id); });
            _bossBtn = _p.CloneButton("ID_MISSION_BTN_START", BossBtn, StartX, "BOSS");   // 못 만들면 CloneButton 이 Error — 단추 없이 엶
            if (_bossBtn != null)
            {
                _bossBtn.style.display = DisplayStyle.None;
                _p.OnClick(BossBtn, () => { var id = MissionId; Close(); if (id != 0) OnBoss?.Invoke(id); });
            }
            _p.OnClick("ID_MISSION_BTN_RANKING", () => { if (_m != null) OnRanking?.Invoke(_m.Id); });
            _p.OnClick("ID_MISSION_BTN_CLOSE", Close);
            // 필요 · 보상 아이템 칸 마우스 올림 = 아이템 설명창 (가방과 같은 InventoryPanel.Describe, 보상 등급 · 노란 옵션 = 원작 표 값 — 피드백 18 후속)
            _tip = new ItemTip(root);
            for (int i = 1; i <= 3; i++)
                foreach (var id in new[] { $"ID_MISSION_SPR_ITEM{i}", $"ID_MISSION_SPR_RWITEM{i}" })
                {
                    var cell = _p.Get(id);
                    if (cell == null) { Debug.LogError($"[GhostX] mission.xml 에 {id} 가 없음 — 그 칸 설명창 없음"); continue; }
                    string key = id;
                    cell.pickingMode = PickingMode.Position;
                    cell.RegisterCallback<PointerEnterEvent>(_ => ShowItemTip(key, cell));
                    cell.RegisterCallback<PointerLeaveEvent>(_ => _tip.Hide());
                }
            root.RegisterCallback<GeometryChangedEvent>(_ => Relayout());
        }

        void ShowItemTip(string id, VisualElement cell)
        {
            if (!Visible || !_cellRaw.TryGetValue(id, out var raw) || string.IsNullOrEmpty(raw)) { _tip.Hide(); return; }
            var t = raw.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (t.Length == 0 || !int.TryParse(t[0], out var itemId) || !ClientData.Data.Items.ContainsKey(itemId)) { _tip.Hide(); return; }
            _tip.ShowItem(new ItemSlotInfo { ItemId = itemId, Count = 1 }, Viewer?.Invoke(), cell.worldBound, null, GhostX.Client.Net.ItemExtraCache.FromOriginal(raw));
        }

        public void Open(MissionDef m, MissionRecordInfo rec)
        {
            if (!_p.Loaded || m == null) return;
            _m = m;
            Fill(rec);
            _layer.BringToFront();
            _layer.style.display = DisplayStyle.Flex;
            Relayout();
        }

        /// <summary>기록이 새로 왔을 때 (S2C_MissionRecords)</summary>
        public void Refresh(MissionRecordInfo rec)
        {
            if (Visible && _m != null) Fill(rec);
        }

        public void Close() { _layer.style.display = DisplayStyle.None; _tip?.Hide(); }

        void Fill(MissionRecordInfo rec)
        {
            var m = _m;
            GhostX.Client.Quest.StoryQuestLabel.SetMissionTitle(_p, "ID_MISSION_TXT_TITLE", ClientData.Data, m.Id, m.Id <= 1000 ? $"미션 {m.Id}.  {m.Title}" : m.Title);   // 메인스토리 태그 (STORY)
            _p.SetText("ID_MISSION_TXT_LEVEL", $"Lv. {m.Level}");
            _p.SetSprite("ID_MISSION_SPR_PIC", PicOf(m));
            _story.text = (m.Dlg ?? "").Replace("[nl]", "\n");

            // 퍼펙트 클리어 조건: 있는 것만 위 줄부터 (원작 s_00422 · 00423(초 ÷ 60) · 00424)
            var lines = new List<(string Text, bool Ok)>();
            if (m.PerfectScore > 0) lines.Add(($"점수 : {m.PerfectScore}점 이상", rec != null && rec.ScoreOk));
            if (m.PerfectTime > 0) lines.Add(($"시간 : {m.PerfectTime / 60}분 이내", rec != null && rec.TimeOk));
            if (m.PerfectNoDeath) lines.Add(("노데쓰 여부 : 노데쓰 클리어", rec != null && rec.NoDeathOk));
            for (int i = 0; i < 3; i++)
            {
                bool has = i < lines.Count;
                _p.SetText($"ID_MISSION_TXT_IF{i + 1}", has ? lines[i].Text : "");
                _p.Show($"ID_MISSION_SPR_MISS{62 + i}", has);
                _p.Show($"ID_MISSION_SPR_REDLINE{i + 1}", has && lines[i].Ok);
            }

            // 입장 필요 아이템 · 보상 아이템 (원문 "번호 옵션…" 의 첫 수 = 원작 아이템 번호)
            for (int i = 0; i < 3; i++)
            {
                SetItem($"ID_MISSION_SPR_ITEM{i + 1}", i < m.NeedItems.Count ? m.NeedItems[i] : null);
                SetItem($"ID_MISSION_SPR_RWITEM{i + 1}", i < m.Rewards.Count ? m.Rewards[i] : null);
                int cnt = i < m.Rewards.Count ? (i < m.RewardCounts.Count ? m.RewardCounts[i] : 1) : 0;
                _p.SetText($"ID_MISSION_SPR_RWCNT{i + 1}", cnt > 1 ? cnt.ToString() : "");   // 원작: 1보다 클 때만
                _p.Show($"ID_MISSION_SPR_REDCHECK{i + 1}", rec != null && (rec.RewardGot & (1 << i)) != 0);
            }
            _p.SetText("ID_MISSION_TXT_RWTITLE", string.IsNullOrEmpty(m.RewardTitle) ? "(없음)" : m.RewardTitle);   // s_00425

            // 클리어 표시: 퍼펙트 = 칸 (0,0), 그 밖 클리어 = (0,1) — 어느 칸이 퍼펙트인지는 추정 (23 문서 §4-1)
            bool cleared = rec != null && rec.Cleared;
            if (cleared)
            {
                bool perfect = (m.PerfectScore <= 0 || rec.ScoreOk) && (m.PerfectTime <= 0 || rec.TimeOk) && (!m.PerfectNoDeath || rec.NoDeathOk);
                int y0 = 186 + (perfect ? 0 : 73);
                _p.SetSprite("ID_MISSION_SPR_CLEARMARK", HudArt.Crop("yogeect_02", 288, y0, 418, y0 + 73));
            }
            _p.Show("ID_MISSION_SPR_CLEARMARK", cleared);
            _p.SetText("ID_MISSION_TXT_MYSCORE", (rec != null ? rec.BestScore : 0).ToString());   // 영상: 기록 없으면 0
            LayoutBoss(_bossBtn != null && CanBoss != null && CanBoss(m));
        }

        /// <summary>[BOSS] 보임: [시작]을 왼쪽 칸으로 · BOSS = 원작 [시작] 자리 · 설명 글(스크롤)은 단추 줄 위까지. 숨김: 원작 배치 그대로</summary>
        void LayoutBoss(bool boss)
        {
            if (_bossBtn != null) _bossBtn.style.display = boss ? DisplayStyle.Flex : DisplayStyle.None;
            var start = _p.Get("ID_MISSION_BTN_START");
            if (start != null) start.style.left = boss ? StartXWithBoss : StartX;
            var his = _p.Get("ID_MISSION_HIS_STORY");
            if (his != null) his.style.height = boss ? StoryHWithBoss : StoryH;
        }

        static Sprite PicOf(MissionDef m)
        {
            var p = (m.Png ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (p.Length < 3 || !int.TryParse(p[0], out var sheet) || !int.TryParse(p[1], out var col) || !int.TryParse(p[2], out var row))
            {
                Debug.LogError($"[GhostX] 미션 {m.Id} 그림 칸(png \"{m.Png}\")을 읽지 못함 → 그림 없이 엶");
                return null;
            }
            if (sheet != 1) { Debug.LogError($"[GhostX] 미션 {m.Id} 그림 시트 m_missionPic{sheet} 는 반입 안 됨 (한국판은 1장) → 그림 없이 엶"); return null; }
            return HudArt.Crop(Pic, col * PicCellW, row * PicCellH, (col + 1) * PicCellW, (row + 1) * PicCellH);
        }

        void SetItem(string id, string raw)
        {
            _cellRaw[id] = raw;   // 설명창 (ShowItemTip)
            Sprite icon = null;
            if (!string.IsNullOrEmpty(raw))
            {
                var first = raw.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (first.Length > 0 && int.TryParse(first[0], out var itemId) && itemId > 0)
                {
                    icon = ClientData.Data.Items.ContainsKey(itemId) ? InventoryPanel.ItemIcon(itemId) : null;
                    if (icon == null) Debug.LogError($"[GhostX] 미션 {MissionId} 아이템 {itemId} 아이콘 없음 (items.csv 에 없거나 png 칸 없음) → 빈 칸");
                }
            }
            _p.SetSprite(id, icon);
            _p.Show(id, icon != null);
        }

        void Relayout()
        {
            float w = _root.layout.width, h = _root.layout.height;
            if (float.IsNaN(w) || w <= 0 || h <= 0) return;
            _p.Layout(w, h, Mathf.Min(w / 1024f, h / 768f));   // 시티맵(1024×768 전체 화면)과 같은 배율
        }
    }
}
