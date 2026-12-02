using System;
using System.Collections.Generic;
using GhostX.Client.Town;
using GhostX.Shared.Data;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// 원작 시티맵(지역 선택 화면 — 서울 지도 초록 원형 레이더) zone_seoul.xml / zone_tibet.xml (ID_PARTITION_ZONE 92000).
    /// 근거: 23-원작_UI_창.md §3-2, 05-던전_입장_흐름.md §1, 영상 k7JwK2qLNXw 0:00~0:06 (프레임으로 확인).
    /// - 여는 곳: 마을 시티맵 출구(route tomap 0 "시티맵", 코드 4000)에서 D (exe 0x491490)
    /// - 영상 확인: 열린 것만 보임 — 지역 단추 6개(수련의 방 · 고스트코퍼레이션 · 강남역 · 시민의 숲 · 지하수로 · 쇼핑타운),
    ///   아래 MISSION 1~4, 왼쪽 위 최종훈련코스 · 악마의 발톱, 클리어한 것엔 도장(MSNSTAMP), 열린 지역엔 붉은 구역(OVER), 왼쪽 CAUTION 판.
    ///   열린 목록은 원작 서버 값 → 리메이크: 들어갈 수 있게 조립된 것만 엶 (지역 = 조립된 마을 맵, 미션 = 시작 맵이 조립된 미션 — TownController.MapUi)
    /// - 지역 단추 FIELD1~13 → 맵 (CityZones, exe 0x76f040). 같은 맵이면 창만 닫음, 다르면 이동(원작 0x5ed → C2S_CityMapMove)
    /// - 비행장 → 월드맵 (exe 0x490870). 요괴왕의 탑(0x5ef, 서버가 여는 곳)은 탑 콘텐츠 전까지 숨김
    /// - 미션 단추: 아래 MSN1~6 = 본편 "MISSION %d" (아래부터 위로), 위 MSN7~10 = 추가 던전(미궁, 제목 글, 위부터 아래로 — 영상 순서 최종훈련코스(Lv3) → 악마의 발톱(Lv10))
    ///   → 누르면 가운데 미션 정보 창(mission.xml, MapUiMissionInfo). 넘김 단추(±1, exe 0x774070)는 목록이 칸보다 많을 때만
    /// - 잠긴 미션(사용자 결정 2026-11-30, 원작엔 없음): 막힘(어둡게) + 회색 글자, 올림 · 누름 = 원작 설명창 틀에 열림 조건(퀘스트 · 받는 곳 · 선행 · 레벨). 처음 쪽 = 첫 잠긴 미션이 보이는 곳
    /// - 닫기 BTN_BACK · ESC. 진행 중 미션 표시(MSNSTATE · CONTINUE) · 미션 그림(PIC) · 아지트(AGIT)는 숨김 (기능 없음)
    /// </summary>
    public sealed class CityMapWindow
    {
        const int BottomSlots = 6, TopSlots = 4;

        readonly VisualElement _root, _layer, _backdrop;
        readonly OriginalPanel _seoul, _tibet;
        OriginalPanel _cur;
        int _zone, _mapId, _bottomPage, _topPage;
        IList<MissionDef> _story = Array.Empty<MissionDef>(), _extra = Array.Empty<MissionDef>();

        /// <summary>지역 맵으로 이동 요청 (C2S_CityMapMove)</summary>
        public Action<int> OnMove;
        public Action OnAirport;
        /// <summary>미션 단추 → 미션 정보 창</summary>
        public Action<MissionDef> OnMissionPick;
        /// <summary>그 맵으로 갈 수 있는지 (조립된 마을 맵)</summary>
        public Func<int, bool> CanGo;
        /// <summary>월드맵으로 갈 수 있는 다른 지역이 있는지 (비행장 단추 보임)</summary>
        public Func<bool> CanFly;
        /// <summary>그 미션을 클리어했는지 (도장)</summary>
        public Func<int, bool> Cleared;
        /// <summary>
        /// 잠긴 미션 (사용자 결정 2026-11-30 — 원작은 열린 미션만 보이고 잠긴 표시 · 조건 문구가 없음 → 사용자 지정 개선):
        /// 목록에 막힘(어둡게, SetDim — 시티맵 · 월드맵 막힘 단추와 같은 규칙)으로 보이고, 마우스를 올리거나 누르면 원작 설명창 틀(tooltip.xml, ItemTip)에 열림 조건
        /// </summary>
        public Func<MissionDef, bool> IsLocked;
        /// <summary>잠긴 미션의 열림 조건 안내 (제목, 본문 — 리치 텍스트). TownController.MapUi.MissionLockGuide</summary>
        public Func<MissionDef, (string Title, string Body)> LockGuide;
        /// <summary>
        /// 열린 미션의 권장 레벨 안내 (이슈 #22 사용자 요청 2026-12-02, 원작에 없음): 잠긴 미션과 같은 창 · 같은 상호작용 — 마우스를 올리면 안내,
        /// 누르면 원래대로 미션 정보 창(안내는 닫음). TownController.MapUi.MissionOpenGuide
        /// </summary>
        public Func<MissionDef, (string Title, string Body)> OpenGuide;
        /// <summary>
        /// 지역 단추 몬스터 레벨 범위 안내 (GitHub #41 사용자 요청 2026-12-03, 원작에 없음 — 원작 필드 단추는 이름 · 이동뿐): 미션 권장 레벨(#22)과 같은 창 · 같은 상호작용 —
        /// 열린 지역 단추에 마우스를 올리면 안내, 누르면 바로 이동(안내는 닫음). 맵 단추만 (비행장 · 요괴왕의 탑 없음). null = 안내 없음(배치 없음 — 부르는 쪽이 Error 로그).
        /// TownController.MapUi.FieldLevelGuide
        /// </summary>
        public Func<CityZones.Field, (string Title, string Body)?> FieldGuide;

        readonly ItemTip _tip;
        readonly Dictionary<Label, Color> _txtColor = new Dictionary<Label, Color>();
        static readonly Color LockedText = new Color(0.55f, 0.56f, 0.6f);

        public bool Visible => _layer.style.display == DisplayStyle.Flex;

        static readonly string[] Hidden =
        {
            "ID_ZONE_SPR_AGITOVER", "ID_ZONE_SPR_AGITEFT", "ID_ZONE_BTN_AGIT", "ID_ZONE_SPR_PIC", "ID_ZONE_TXT_MSNSTATE",
            "ID_ZONE_BTN_CONTINUE",
        };

        public CityMapWindow(VisualElement root)
        {
            _root = root;
            _layer = MapUiKit.Layer(root, "mapui-citymap");
            _layer.style.display = DisplayStyle.None;
            _backdrop = MapUiKit.Backdrop(_layer);
            _seoul = Build("zone_seoul.xml", CityZones.Seoul);
            _tibet = Build("zone_tibet.xml", CityZones.Tibet);
            _tip = new ItemTip(root);   // 원작 설명창 틀 — 보일 때 맨 앞으로 (BringToFront)
            root.RegisterCallback<GeometryChangedEvent>(_ => Relayout());
        }

        OriginalPanel Build(string xml, int zone)
        {
            var p = new OriginalPanel(_layer, xml, Hidden);
            p.Root.style.display = DisplayStyle.None;
            if (!p.Loaded) { Debug.LogError($"[GhostX] 시티맵 {xml} 을 만들지 못함 → python -I tools/ui/import_hud_assets.py"); return p; }
            p.SetText("ID_ZONE_TXT_TITLE", "");
            foreach (var f in CityZones.FieldsOf(zone))
            {
                var field = f;
                p.SetText($"ID_ZONE_TXT_FIELD{f.Index}", f.Name);
                p.Get($"ID_ZONE_TXT_FIELD{f.Index}")?.style.Apply(st => st.unityTextAlign = TextAnchor.MiddleCenter);
                p.OnClick($"ID_ZONE_BTN_FIELD{f.Index}", () => PressField(field));
                if (f.Kind == CityZones.FieldKind.Map && p.Get($"ID_ZONE_BTN_FIELD{f.Index}") is { } fb)   // #41 몬스터 레벨 범위 안내
                {
                    fb.RegisterCallback<PointerEnterEvent>(_ => ShowFieldTip(field, fb));
                    fb.RegisterCallback<PointerLeaveEvent>(_ => _tip?.Hide());
                }
            }
            for (int i = 1; i <= BottomSlots + TopSlots; i++)
            {
                int slot = i;
                p.OnClick($"ID_ZONE_BTN_MSN{i}", () => PressMission(slot));
                p.Get($"ID_ZONE_TXT_MSN{i}")?.style.Apply(st => st.unityTextAlign = TextAnchor.MiddleCenter);
                if (p.Get($"ID_ZONE_TXT_MSN{i}") is Label tl) _txtColor[tl] = tl.style.color.value;   // 원작 xml 글자 색 (잠김 해제 때 되돌림)
                var btn = p.Get($"ID_ZONE_BTN_MSN{i}");
                if (btn != null)
                {
                    btn.RegisterCallback<PointerEnterEvent>(_ => ShowLockTip(slot));
                    btn.RegisterCallback<PointerLeaveEvent>(_ => _tip?.Hide());
                }
            }
            // 목록 넘김 (원작 ±1, exe 0x774070). 방향은 추정: 아래 목록 UP = 다음 번호(위로 쌓임), 위 목록 DOWN = 다음 항목(아래로 쌓임)
            p.OnClick("ID_ZONE_BTN_MSNBOTTOMUP", () => { _bottomPage++; RefreshMissions(); });
            p.OnClick("ID_ZONE_BTN_MSNBOTTOMDOWN", () => { _bottomPage--; RefreshMissions(); });
            p.OnClick("ID_ZONE_BTN_MSNTOPDOWN", () => { _topPage++; RefreshMissions(); });
            p.OnClick("ID_ZONE_BTN_MSNTOPUP", () => { _topPage--; RefreshMissions(); });
            p.OnClick("ID_ZONE_BTN_BACK", Close);
            return p;
        }

        /// <summary>열린 미션 목록 (본편 = 키 순, 추가 던전 = 보일 순서)</summary>
        public void SetMissions(IList<MissionDef> story, IList<MissionDef> extra)
        {
            _story = story ?? Array.Empty<MissionDef>();
            _extra = extra ?? Array.Empty<MissionDef>();
            RefreshMissions();
        }

        public void Open(int mapId)
        {
            _mapId = mapId;
            _zone = CityZones.ZoneOf(mapId);
            _seoul.Root.style.display = DisplayStyle.None;
            _tibet.Root.style.display = DisplayStyle.None;
            _cur = _zone == CityZones.Tibet ? _tibet : _seoul;
            if (!_cur.Loaded) { Debug.LogError("[GhostX] 시티맵 화면 자료가 없어 열지 못함 (zone_seoul/zone_tibet.xml)"); return; }
            int shown = 0;
            foreach (var f in CityZones.FieldsOf(_zone))
            {
                bool open = Opened(f);
                if (open) shown++;
                _cur.Show($"ID_ZONE_BTN_FIELD{f.Index}", open);
                _cur.Show($"ID_ZONE_TXT_FIELD{f.Index}", open);
                _cur.Show($"ID_ZONE_SPR_OVER{f.Index}", open);   // 영상: 열린 지역 수만큼 붉은 구역 (단추 ↔ 구역 짝은 번호가 같은 것으로 추정)
            }
            // 잠긴 미션도 목록에 있으므로 처음 쪽 = 첫 잠긴 미션(다음에 열 것)이 보이는 곳 (넘김 단추로 앞 · 뒤 이동)
            _bottomPage = Mathf.Max(0, FirstLocked(_story) - BottomSlots + 1);
            _topPage = Mathf.Max(0, FirstLocked(_extra) - TopSlots + 1);
            RefreshMissions();
            _cur.Root.style.display = DisplayStyle.Flex;
            _layer.BringToFront();
            _layer.style.display = DisplayStyle.Flex;
            Relayout();   // 여닫는 소리: 원작 시티맵 소리는 확인 못 함 → 넣지 않음
            Debug.Log($"[GhostX] 시티맵 열림: {(_zone == CityZones.Tibet ? "티벳" : "서울")} · 지금 맵 {mapId} · 열린 지역 {shown}곳 · 미션 본편 {_story.Count}개 · 추가 던전 {_extra.Count}개 (잠김 {CountLocked(_story) + CountLocked(_extra)}개 포함)");
        }

        bool Locked(MissionDef m) => m != null && IsLocked != null && IsLocked(m);

        int FirstLocked(IList<MissionDef> list)
        {
            for (int i = 0; i < list.Count; i++) if (Locked(list[i])) return i;
            return 0;
        }

        int CountLocked(IList<MissionDef> list)
        {
            int n = 0;
            foreach (var m in list) if (Locked(m)) n++;
            return n;
        }

        /// <summary>
        /// 미션 단추에 마우스를 올렸을 때 안내: 잠긴 미션 = 열림 조건(누를 때도), 열린 미션 = 권장 레벨 (#22 — 같은 설명창 틀)
        /// </summary>
        void ShowLockTip(int slot)
        {
            var m = MissionAt(slot);
            if (!Visible || _cur == null || m == null) { _tip?.Hide(); return; }
            bool locked = Locked(m);
            var guide = locked ? LockGuide : OpenGuide;
            if (guide == null) { Debug.LogError($"[GhostX] 시티맵: 미션 {m.Id} {(locked ? "잠김 안내(LockGuide)" : "권장 레벨 안내(OpenGuide)")} 함수가 연결 안 됨 → 안내 못 띄움"); return; }
            var btn = _cur.Get($"ID_ZONE_BTN_MSN{slot}");
            if (btn == null) return;
            var (title, body) = guide(m);
            _tip.ShowText(title, body, btn.worldBound);
        }

        /// <summary>#41 지역 단추 몬스터 레벨 범위 (#22 미션 안내와 같은 원작 설명창 틀)</summary>
        void ShowFieldTip(CityZones.Field f, VisualElement btn)
        {
            if (!Visible || _cur == null || btn == null || btn.resolvedStyle.display == DisplayStyle.None) { _tip?.Hide(); return; }
            if (FieldGuide == null) { Debug.LogError($"[GhostX] 시티맵: 지역 {f.Name} 몬스터 레벨 안내(FieldGuide) 함수가 연결 안 됨 → 안내 못 띄움"); return; }
            var g = FieldGuide(f);
            if (g == null) { _tip?.Hide(); return; }
            _tip.ShowText(g.Value.Title, g.Value.Body, btn.worldBound);
        }

        /// <summary>열린 지역 단추: 지금 맵 · 조립된 마을 맵 · (다른 지역에 갈 수 있으면) 비행장. 요괴왕의 탑은 숨김</summary>
        bool Opened(CityZones.Field f)
        {
            switch (f.Kind)
            {
                case CityZones.FieldKind.Airport: return CanFly != null && CanFly();
                case CityZones.FieldKind.Tower: return false;   // 원작: 빈 0x5ef 를 보냄(exe 0x773070) — 탑 입장 맵은 서버 값이라 클라 자료에 없음 → 탑 콘텐츠 넣을 때 연결
                default: return f.MapId == _mapId || (CanGo != null && CanGo(f.MapId));
            }
        }

        void RefreshMissions()
        {
            if (_cur == null || !_cur.Loaded) return;
            _bottomPage = Mathf.Clamp(_bottomPage, 0, Mathf.Max(0, _story.Count - BottomSlots));
            _topPage = Mathf.Clamp(_topPage, 0, Mathf.Max(0, _extra.Count - TopSlots));
            for (int i = 0; i < BottomSlots + TopSlots; i++)
            {
                var m = MissionAt(i + 1);
                _cur.Show($"ID_ZONE_BTN_MSN{i + 1}", m != null);
                _cur.Show($"ID_ZONE_TXT_MSN{i + 1}", m != null);
                _cur.SetText($"ID_ZONE_TXT_MSN{i + 1}", m == null ? "" : i < BottomSlots ? $"MISSION {m.Id}" : m.Title);
                _cur.Show($"ID_ZONE_SPR_MSNSTAMP{i + 1}", m != null && Cleared != null && Cleared(m.Id));
                bool locked = Locked(m);
                _cur.SetDim($"ID_ZONE_BTN_MSN{i + 1}", locked);
                if (_cur.Get($"ID_ZONE_TXT_MSN{i + 1}") is Label tl && _txtColor.TryGetValue(tl, out var c0))
                    tl.style.color = locked ? LockedText : c0;
            }
            _tip?.Hide();   // 넘김으로 칸 내용이 바뀜
            _cur.Show("ID_ZONE_BTN_MSNBOTTOMUP", _story.Count > BottomSlots);
            _cur.Show("ID_ZONE_BTN_MSNBOTTOMDOWN", _story.Count > BottomSlots);
            _cur.Show("ID_ZONE_BTN_MSNTOPUP", _extra.Count > TopSlots);
            _cur.Show("ID_ZONE_BTN_MSNTOPDOWN", _extra.Count > TopSlots);
        }

        /// <summary>단추 번호 1~10 → 미션 (1~6 아래 본편, 7~10 위 추가 던전)</summary>
        MissionDef MissionAt(int slot)
        {
            if (slot <= BottomSlots)
            {
                int i = _bottomPage + slot - 1;
                return i < _story.Count ? _story[i] : null;
            }
            int j = _topPage + slot - BottomSlots - 1;
            return j < _extra.Count ? _extra[j] : null;
        }

        void PressMission(int slot)
        {
            var m = MissionAt(slot);
            if (m == null) return;
            if (Locked(m)) { ShowLockTip(slot); return; }   // 잠김: 미션 정보 창 대신 열림 조건 (서버도 OnMissionStart 에서 거절)
            _tip?.Hide();   // #22 열린 미션: 권장 레벨 안내를 닫고 원래대로 미션 정보 창
            OnMissionPick?.Invoke(m);
        }

        void PressField(CityZones.Field f)
        {
            if (f.Kind == CityZones.FieldKind.Airport) { Close(); OnAirport?.Invoke(); return; }
            if (f.Kind != CityZones.FieldKind.Map) return;
            if (f.MapId == _mapId) { Close(); return; }   // 원작: 같은 맵이면 창만 닫음
            Close();
            OnMove?.Invoke(f.MapId);
        }

        /// <summary>미션 기록이 새로 왔을 때 도장 갱신</summary>
        public void RefreshStamps() { if (Visible) RefreshMissions(); }

        public void Close()
        {
            if (!Visible) return;
            _layer.style.display = DisplayStyle.None;
            _tip?.Hide();
        }

        void Relayout()
        {
            if (_cur == null) return;
            float w = _root.layout.width, h = _root.layout.height;
            if (float.IsNaN(w) || w <= 0 || h <= 0) return;
            MapUiKit.LayoutFull(_cur, _backdrop, w, h);
        }
    }
}
