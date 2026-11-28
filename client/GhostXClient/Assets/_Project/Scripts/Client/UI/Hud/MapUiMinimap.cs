using System;
using System.Collections.Generic;
using GhostX.Client.Town;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// 원작 미니맵 phone_minimap.xml (8210) 내용 — 23-원작_UI_창.md §3-1 · §3-4 (중국판 exe 0x6cc3e0 bbox · 0x6cf9d0 변환 · 0x6d0a42 그림 · 0x6d1cae 출구).
    /// - 그림: list_minimap img · png "열 행" 250×120 칸 (minimap_full.txt), layer 1 줄 = minimap_layer 덧그림, lock = 1 → NOMAP "CAUTION 네비게이션 시스템 접속불가"
    /// - section 하드코딩: 맵 109 는 원작 x &gt; 50, 154 · 70154 · 90154 는 x &gt; 40 이면 반쪽 1 (exe)
    /// - 좌표식 (확인 — 120 · 121 · 128 그림 위에 겹쳐 맞춤): bbox = rangelist 사각형 전체(출구 포함, 원작 좌표 = 게임 (−x, −z)),
    ///   Ox = xmin − 3, Oz = zmax + 3, Sx = 250 / (폭 + 6), Sz = 120 / (높이 + 6) (가로 · 세로 따로), 그림 안 px = Sx·(x − Ox), py = Sz·(Oz − z) (위 = +z)
    /// - 내 위치 SPR_MINE: petbank_01 14px 8칸 = 아래 · 오른아래 · 오른 · 오른위 · 위 · 왼위 · 왼 · 왼아래 (그림 확인). 칸 고르는 식 = 캐릭터 방향 8등분 (추정)
    /// - NPC 점 SPR_NPC(8px) · 파티원 SPR_PARTY(8px, 같은 맵) · 출구 SPR_RANGE(11px, list_minimap_cfg route) — 점에 마우스를 올리면 이름 (TXT_NAME 8pt, 추정)
    /// - 퀘스트 "!" "?" · 보스 · 이벤트 · 트리거 · PvP 점은 조건 못 찾음/기능 없음 → 그리지 않음
    /// </summary>
    public sealed class MapUiMinimap
    {
        const float W = 250f, H = 120f;
        const int MineCell = 14;

        readonly OriginalPanel _p;
        readonly VisualElement _map, _dots, _mine, _nomap, _layerPic;
        readonly Label _name;
        readonly List<VisualElement> _partyDots = new List<VisualElement>();
        Sprite _npcSp, _partySp, _rangeSp;
        readonly Sprite[] _mineSp = new Sprite[8];

        int _mapId = int.MinValue, _section = -1;
        bool _locked;
        float _ox, _oz, _sx, _sz;

        /// <summary>내 캐릭터 (위치 · 방향)</summary>
        public Func<Transform> Self;
        /// <summary>같은 맵 파티원 위치 (나 빼고)</summary>
        public Func<IEnumerable<Vector3>> Party;

        struct Row { public string Img, Name; public int Col, RowIdx, Section, Layer; public bool Lock; }
        static Dictionary<int, List<Row>> s_rows;

        public MapUiMinimap(OriginalPanel minimap)
        {
            _p = minimap;
            _map = _p.Get("ID_PHONEMINIMAP_SPR_MAP");
            if (_map == null) { Debug.LogError("[GhostX] 미니맵 SPR_MAP 없음 (phone_minimap.xml)"); return; }
            _map.style.overflow = Overflow.Hidden;
            // xml 의 점 · 칸 요소는 그림 견본 — 숨기고 그림만 빌려 그림 칸 안에 새로 그림
            _npcSp = Template("ID_PHONEMINIMAP_SPR_NPC", 972, 192, 980, 200);
            _partySp = Template("ID_PHONEMINIMAP_SPR_PARTY", 980, 192, 988, 200);
            _rangeSp = Template("ID_PHONEMINIMAP_SPR_RANGE", 182, 330, 193, 341);
            Template("ID_PHONEMINIMAP_SPR_MINE", 66, 328, 178, 342);
            for (int i = 0; i < 8; i++) _mineSp[i] = HudArt.Crop("petbank_01", 66 + i * MineCell, 328, 66 + (i + 1) * MineCell, 342);
            _nomap = _p.Get("ID_PHONEMINIMAP_SPR_NOMAP");
            if (_nomap != null) _nomap.style.display = DisplayStyle.None;
            _name = _p.Get<Label>("ID_PHONEMINIMAP_TXT_NAME");
            if (_name != null) { _name.style.display = DisplayStyle.None; _name.style.unityTextAlign = TextAnchor.MiddleCenter; _name.style.fontSize = 8; }

            _layerPic = Box(W, H);
            _layerPic.style.left = 0; _layerPic.style.top = 0;
            _map.Add(_layerPic);
            _dots = Box(W, H);
            _dots.style.left = 0; _dots.style.top = 0;
            _map.Add(_dots);
            _mine = Box(MineCell, MineCell);
            _map.Add(_mine);
        }

        Sprite Template(string id, int x1, int y1, int x2, int y2)
        {
            _p.Show(id, false);
            var sp = HudArt.Crop("petbank_01", x1, y1, x2, y2);
            if (sp == null) Debug.LogError($"[GhostX] 미니맵 그림 견본 {id} (petbank_01 {x1},{y1}) 을 자르지 못함");
            return sp;
        }

        static VisualElement Box(float w, float h)
        {
            var e = new VisualElement { pickingMode = PickingMode.Ignore };
            e.style.position = Position.Absolute;
            e.style.width = w; e.style.height = h;
            e.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
            return e;
        }

        static void Img(VisualElement e, Sprite sp) =>
            e.style.backgroundImage = sp != null ? new StyleBackground(sp) : new StyleBackground(StyleKeyword.None);

        /// <param name="selfPos">내 캐릭터 위치 (방향은 Self 에서)</param>
        public void Tick(MapWalkArea area, Vector3? selfPos)
        {
            if (_map == null) return;
            int mapId = area != null ? area.MapId : 0;
            var self = Self?.Invoke();
            int section = SectionOf(mapId, selfPos != null ? -selfPos.Value.x : 0f);
            if (mapId != _mapId || section != _section) Rebuild(area, mapId, section);
            if (_locked || _sx <= 0f || selfPos == null) { _mine.style.display = DisplayStyle.None; SetParty(null); return; }

            // 내 위치 · 방향 (게임 yaw 0 = +Z 게임 = 원작 −z = 그림 아래, 시계 방향 → 그림 왼쪽)
            var px = ToMap(selfPos.Value);
            _mine.style.display = DisplayStyle.Flex;
            _mine.style.left = px.x - MineCell * 0.5f;
            _mine.style.top = px.y - MineCell * 0.5f;
            float yaw = self != null ? self.eulerAngles.y : 0f;
            int cell = ((8 - Mathf.RoundToInt(yaw / 45f)) % 8 + 8) % 8;
            Img(_mine, _mineSp[cell]);
            SetParty(Party?.Invoke());
        }

        Vector2 ToMap(Vector3 game) => new Vector2(_sx * (-game.x - _ox), _sz * (_oz - (-game.z)));

        void SetParty(IEnumerable<Vector3> list)
        {
            int n = 0;
            if (list != null)
                foreach (var pos in list)
                {
                    if (n >= _partyDots.Count)
                    {
                        var d = Box(8, 8);
                        Img(d, _partySp);
                        _map.Add(d);
                        _partyDots.Add(d);
                    }
                    var p = ToMap(pos);
                    var dot = _partyDots[n++];
                    dot.style.display = DisplayStyle.Flex;
                    dot.style.left = p.x - 4; dot.style.top = p.y - 4;
                }
            for (int i = n; i < _partyDots.Count; i++) _partyDots[i].style.display = DisplayStyle.None;
            _mine.BringToFront();
        }

        void Rebuild(MapWalkArea area, int mapId, int section)
        {
            _mapId = mapId;
            _section = section;
            _dots.Clear();
            Img(_layerPic, null);
            var rows = RowsOf(mapId);
            Row? baseRow = null, layerRow = null;
            if (rows != null)
                foreach (var r in rows)
                {
                    if (r.Section != section && rows.Exists(x => x.Section == section)) continue;
                    if (r.Layer == 0 && baseRow == null) baseRow = r;
                    else if (r.Layer == 1 && layerRow == null) layerRow = r;
                }
            _locked = baseRow != null && baseRow.Value.Lock;
            string title = baseRow?.Name;
            if (string.IsNullOrEmpty(title) && ClientData.Data.Maps.TryGetValue(mapId, out var md)) title = md.Name;
            _p.SetText("ID_PHONEMINIMAP_TXT_TITLE", title ?? "");
            if (_nomap != null) _nomap.style.display = _locked ? DisplayStyle.Flex : DisplayStyle.None;
            Sprite pic = null;
            if (!_locked && baseRow != null && !string.IsNullOrEmpty(baseRow.Value.Img))
                pic = HudArt.Crop(baseRow.Value.Img, baseRow.Value.Col * 250, baseRow.Value.RowIdx * 120, baseRow.Value.Col * 250 + 250, baseRow.Value.RowIdx * 120 + 120);
            if (!_locked && pic == null && mapId != 0) Debug.LogError($"[GhostX] 미니맵 그림 없음: 맵 {mapId} (list_minimap 줄 없음 또는 그림 반입 안 됨)");
            _p.SetSprite("ID_PHONEMINIMAP_SPR_MAP", pic);
            if (!_locked && layerRow != null && !string.IsNullOrEmpty(layerRow.Value.Img))
                Img(_layerPic, HudArt.Crop(layerRow.Value.Img, layerRow.Value.Col * 250, layerRow.Value.RowIdx * 120, layerRow.Value.Col * 250 + 250, layerRow.Value.RowIdx * 120 + 120));

            // bbox (원작 좌표) — 걷는 칸 사각형 전체(출구 포함). 반쪽 맵이면 그 반쪽 사각형만
            _sx = 0f;
            if (area == null || area.Rects == null || area.Rects.Count == 0 || _locked) return;
            float x0 = float.MaxValue, x1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue;
            foreach (var r in area.Rects)
            {
                float ox0 = -r.X1, ox1 = -r.X0, oz0 = -r.Z1, oz1 = -r.Z0;
                if (section >= 0 && SectionOf(mapId, (ox0 + ox1) * 0.5f) != section) continue;
                x0 = Mathf.Min(x0, ox0); x1 = Mathf.Max(x1, ox1); z0 = Mathf.Min(z0, oz0); z1 = Mathf.Max(z1, oz1);
            }
            if (x1 <= x0 || z1 <= z0) return;
            _ox = x0 - 3f; _oz = z1 + 3f;
            _sx = W / (x1 - x0 + 6f); _sz = H / (z1 - z0 + 6f);

            // NPC 점 (마을 npcs.csv + 미션 맵 NPC)
            foreach (var n in ClientData.Data.Npcs.Values) if (n.MapId == mapId) AddDot(_npcSp, 8, new Vector3(n.X, 0, n.Z), n.Name);
            foreach (var n in ClientData.Data.MissionNpcs.Values) if (n.MapId == mapId) AddDot(_npcSp, 8, new Vector3(n.X, 0, n.Z), n.Name);
            // 출구 칸 (원작 list_minimap_cfg route)
            foreach (var (name, pos) in PortalMarkers.RoutesOf(mapId)) AddDot(_rangeSp, 11, pos, name);
        }

        void AddDot(Sprite sp, float size, Vector3 game, string name)
        {
            var p = ToMap(game);
            var d = Box(size, size);
            d.pickingMode = PickingMode.Position;
            Img(d, sp);
            d.style.left = p.x - size * 0.5f; d.style.top = p.y - size * 0.5f;
            if (_name != null && !string.IsNullOrEmpty(name))
            {
                d.RegisterCallback<PointerEnterEvent>(_ =>
                {
                    _name.text = name;
                    _name.style.display = DisplayStyle.Flex;
                    // 이름은 그 점 위 (TXT_NAME 100×10, 원작 패널 좌표 — 그림 칸 원점 (26,45))
                    _name.style.left = 26 + p.x - 50; _name.style.top = 45 + p.y - size * 0.5f - 11;
                    _name.BringToFront();
                });
                d.RegisterCallback<PointerLeaveEvent>(_ => _name.style.display = DisplayStyle.None);
            }
            _dots.Add(d);
        }

        /// <summary>원작 반쪽 맵 하드코딩 (exe): 109 = 원작 x &gt; 50, 154 · 70154 · 90154 = x &gt; 40 이면 1. 그 밖 −1 (반쪽 없음)</summary>
        static int SectionOf(int mapId, float origX)
        {
            if (mapId == 109) return origX > 50f ? 1 : 0;
            if (mapId == 154 || mapId == 70154 || mapId == 90154) return origX > 40f ? 1 : 0;
            return -1;
        }

        static List<Row> RowsOf(int mapId)
        {
            if (s_rows == null)
            {
                s_rows = new Dictionary<int, List<Row>>();
                var ta = Resources.Load<TextAsset>("GhostXOriginalUI/hud/minimap_full");
                if (ta == null) { Debug.LogError("[GhostX] 미니맵 표(minimap_full.txt) 없음 → python -I tools/ui/import_hud_assets.py"); return null; }
                foreach (var line in ta.text.Split('\n'))
                {
                    var c = line.TrimEnd('\r').Split('\t');
                    if (c.Length < 8 || !int.TryParse(c[0], out var id)) continue;
                    int.TryParse(c[2], out var col); int.TryParse(c[3], out var row);
                    int.TryParse(c[5], out var sec); int.TryParse(c[6], out var layer);
                    if (!s_rows.TryGetValue(id, out var list)) s_rows[id] = list = new List<Row>();
                    list.Add(new Row { Img = c[1], Col = col, RowIdx = row, Name = c[4], Section = sec, Layer = layer, Lock = c[7].Trim() == "1" });
                }
            }
            if (s_rows.TryGetValue(mapId, out var r)) return r;
            // 미션 맵(미션 × 10000 + 원래 번호)은 원래 맵 줄로 (list_minimap 에 없을 때)
            return mapId >= 10000 && s_rows.TryGetValue(mapId % 10000, out r) ? r : null;
        }
    }
}
