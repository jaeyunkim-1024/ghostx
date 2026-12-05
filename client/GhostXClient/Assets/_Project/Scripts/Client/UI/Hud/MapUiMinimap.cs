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
    /// - 퀘스트 "!" "?" · 이벤트 · 트리거 · PvP 점은 조건 못 찾음/기능 없음 → 그리지 않음
    /// - 사용자 요청 리메이크 개선 (12-02, 23 문서 §3-5): 다른 캐릭터 · 일반 몬스터 · 보스 몬스터 표시를 더함 (원작 미니맵은 파티원만 그림).
    ///   그림은 원작 petbank_01 점 묶음(972~1012, 192~216)에서 골라 원작 점과 같은 결:
    ///   일반 몬스터 = SPR_PVP 셋째 칸(빨강 점, 1004,208) 6px · 다른 캐릭터 = SPR_PVP 둘째 칸(하늘색 점, 1004,200) 7px
    ///   (PvP 는 이 게임에 없어 비어 있는 원작 점) · 파티원 = 원작 SPR_PARTY 연두 8px 그대로 ·
    ///   보스 = 빨간 해골 13px (사용자 지정 — 원작 SPR_BOSS 는 검붉은 점 988,192 이라 쓰지 않고, 원작 점처럼 둘레가 번진 작은 픽셀 그림을 코드로 만듦)
    ///   그리기 순서 (아래 → 위): NPC · 출구 → 몬스터 → 다른 캐릭터 → 파티원 → 보스 → 내 화살표.
    ///   겹침 정리: 내 화살표 · NPC · 출구를 먼저 놓고, 보스 → 파티원 → 다른 캐릭터 → 몬스터 순으로 빈자리를 찾아 최대 8px 까지 살짝 비킴.
    ///   몬스터는 그래도 자리가 없으면(무리 한가운데) 숨김 — 둘레 점이 무리를 대신 보여 줌. 보스 · 캐릭터는 숨기지 않고 가장 덜 겹치는 자리.
    ///   표시 요소는 종류별 풀에서 재사용 (매 프레임 새로 만들지 않음), 그림 칸 밖이면 숨김
    /// </summary>
    public sealed class MapUiMinimap
    {
        const float W = 250f, H = 120f;
        const int MineCell = 14;

        /// <summary>움직이는 표시 종류 — 값 = 겹침 정리 우선순위 (작을수록 먼저 자리 잡음)</summary>
        public enum MarkKind { Boss = 0, Party = 1, Player = 2, Monster = 3 }

        /// <summary>미니맵 움직이는 표시 하나 (게임 좌표)</summary>
        public struct Mark { public MarkKind Kind; public Vector3 Pos; public long Id; }

        // 종류별 표시 크기(px, 원작 그림 칸 250×120 기준) · 겹침 판정 반지름
        static readonly float[] MarkSize = { 13f, 8f, 7f, 6f };
        static readonly float[] MarkRadius = { 6f, 4f, 3.5f, 3f };
        const float MineRadius = 5f, MaxShift = 8f;

        readonly OriginalPanel _p;
        readonly VisualElement _map, _dots, _mine, _nomap, _layerPic;
        readonly Label _name;
        // 그리기 순서용 층: 몬스터 → 다른 캐릭터 → 파티원 → 보스 (모두 내 화살표 아래)
        readonly VisualElement[] _layers = new VisualElement[4];
        readonly List<VisualElement>[] _pools = { new List<VisualElement>(), new List<VisualElement>(), new List<VisualElement>(), new List<VisualElement>() };
        readonly int[] _used = new int[4];
        readonly Sprite[] _markSp = new Sprite[4];
        Sprite _npcSp, _rangeSp;
        readonly Sprite[] _mineSp = new Sprite[8];

        struct Placed { public Vector2 C; public float R; }
        readonly List<Placed> _statics = new List<Placed>();
        readonly List<Placed> _placed = new List<Placed>();
        readonly List<Mark> _marks = new List<Mark>();
        Dictionary<long, Vector2> _prevOff = new Dictionary<long, Vector2>(), _curOff = new Dictionary<long, Vector2>();

        int _mapId = int.MinValue, _section = -1;
        bool _locked;
        float _ox, _oz, _sx, _sz;

        /// <summary>내 캐릭터 (위치 · 방향)</summary>
        public Func<Transform> Self;
        /// <summary>같은 맵의 움직이는 표시(파티원 · 다른 캐릭터 · 살아 있는 몬스터 · 보스, 나 빼고)를 목록에 채움</summary>
        public Action<List<Mark>> FillMarks;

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
            _markSp[(int)MarkKind.Party] = Template("ID_PHONEMINIMAP_SPR_PARTY", 980, 192, 988, 200);
            _rangeSp = Template("ID_PHONEMINIMAP_SPR_RANGE", 182, 330, 193, 341);
            // SPR_PVP (1004,192 8×24 = 점 3칸) — PvP 없음이라 비어 있는 원작 점을 다른 캐릭터 · 몬스터에 씀 (사용자 요청 리메이크 개선)
            _p.Show("ID_PHONEMINIMAP_SPR_PVP", false);
            _markSp[(int)MarkKind.Player] = CropOrErr(1004, 200, 1012, 208, "다른 캐릭터 (SPR_PVP 둘째 칸)");
            _markSp[(int)MarkKind.Monster] = CropOrErr(1004, 208, 1012, 216, "몬스터 (SPR_PVP 셋째 칸)");
            _markSp[(int)MarkKind.Boss] = SkullSprite();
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
            for (int k = (int)MarkKind.Monster; k >= 0; k--)   // 몬스터 층이 맨 아래, 보스 층이 맨 위
            {
                _layers[k] = Box(W, H);
                _layers[k].style.left = 0; _layers[k].style.top = 0;
                _map.Add(_layers[k]);
            }
            _mine = Box(MineCell, MineCell);
            _map.Add(_mine);
        }

        Sprite Template(string id, int x1, int y1, int x2, int y2)
        {
            _p.Show(id, false);
            return CropOrErr(x1, y1, x2, y2, id);
        }

        static Sprite CropOrErr(int x1, int y1, int x2, int y2, string what)
        {
            var sp = HudArt.Crop("petbank_01", x1, y1, x2, y2);
            if (sp == null) Debug.LogError($"[GhostX] 미니맵 그림 견본 {what} (petbank_01 {x1},{y1}) 을 자르지 못함");
            return sp;
        }

        static Sprite s_skull;

        /// <summary>
        /// 보스 표시 = 빨간 해골 (사용자 요청 12-02, 원작 그림 없음 → 코드로 만든 11×11 픽셀 그림 + 둘레 1px 번짐 = 13×13).
        /// 색은 네온 빨강(사이버펑크) · 진한 테두리 · 눈코는 거의 검정이라 밝은 · 어두운 미니맵 그림 어디서나 읽힘. 번짐은 원작 점 둘레 번짐과 같은 결
        /// </summary>
        static Sprite SkullSprite()
        {
            if (s_skull != null) return s_skull;
            string[] pat =
            {
                "..OOOOOOO..",
                ".ORHHRRRRO.",
                "ORHRRRRRRRO",
                "ORRRRRRRRRO",
                "OREEEREEERO",
                "OREEEREEERO",
                "ORRRRERRRRO",
                ".OORRRRROO.",
                "..ORRRRRO..",
                "..ORERERO..",
                "..OOOOOOO..",
            };
            var red = new Color32(255, 46, 60, 255);
            const int N = 13;
            var px = new Color32[N * N];
            for (int y = 0; y < 11; y++)
                for (int x = 0; x < 11; x++)
                {
                    char ch = pat[y][x];
                    Color32 c = ch switch
                    {
                        'O' => new Color32(58, 0, 10, 255),
                        'R' => red,
                        'H' => new Color32(255, 160, 166, 255),
                        'E' => new Color32(20, 0, 8, 255),
                        _ => new Color32(0, 0, 0, 0),
                    };
                    px[(N - 2 - y) * N + x + 1] = c;   // 텍스처는 아래 줄부터
                }
            // 둘레 번짐: 빈 칸 중 그림과 맞닿은 칸 = 반투명 빨강
            var glow = (Color32[])px.Clone();
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    if (px[y * N + x].a != 0) continue;
                    bool near = false;
                    for (int dy = -1; dy <= 1 && !near; dy++)
                        for (int dx = -1; dx <= 1 && !near; dx++)
                        {
                            int nx = x + dx, ny = y + dy;
                            near = nx >= 0 && ny >= 0 && nx < N && ny < N && px[ny * N + nx].a == 255;
                        }
                    if (near) glow[y * N + x] = new Color32(red.r, red.g, red.b, 110);
                }
            var tex = new Texture2D(N, N, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave, name = "GhostX_MinimapBossSkull",
            };
            tex.SetPixels32(glow);
            tex.Apply(false, true);
            s_skull = Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
            return s_skull;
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
            if (_locked || _sx <= 0f || selfPos == null) { _mine.style.display = DisplayStyle.None; HideMarks(); return; }

            // 내 위치 · 방향 (게임 yaw 0 = +Z 게임 = 원작 −z = 그림 아래, 시계 방향 → 그림 왼쪽)
            var px = ToMap(selfPos.Value);
            _mine.style.display = DisplayStyle.Flex;
            _mine.style.left = px.x - MineCell * 0.5f;
            _mine.style.top = px.y - MineCell * 0.5f;
            float yaw = self != null ? self.eulerAngles.y : 0f;
            int cell = ((8 - Mathf.RoundToInt(yaw / 45f)) % 8 + 8) % 8;
            Img(_mine, _mineSp[cell]);
            UpdateMarks(px);
        }

        Vector2 ToMap(Vector3 game) => new Vector2(_sx * (-game.x - _ox), _sz * (_oz - (-game.z)));

        static bool InPic(Vector2 p) => p.x >= 0f && p.x <= W && p.y >= 0f && p.y <= H;

        // 비키기 후보: 제자리 다음 8방향 × 2 · 4 · 6 · 8 px (가까운 것부터)
        static readonly Vector2[] s_tries = BuildTries();
        static Vector2[] BuildTries()
        {
            var l = new List<Vector2> { Vector2.zero };
            for (float d = 2f; d <= MaxShift + 0.01f; d += 2f)
                for (int i = 0; i < 8; i++)
                {
                    float a = i * Mathf.PI / 4f;
                    l.Add(new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * d);
                }
            return l.ToArray();
        }

        static readonly Comparison<Mark> s_byPriority = (a, b) => a.Kind != b.Kind ? a.Kind.CompareTo(b.Kind) : a.Id.CompareTo(b.Id);

        /// <summary>겹친 정도 (0 = 안 겹침): 이미 놓은 표시들과 반지름 합보다 가까운 만큼의 합</summary>
        float Overlap(Vector2 c, float r)
        {
            float s = 0f;
            for (int i = 0; i < _placed.Count; i++)
            {
                var p = _placed[i];
                float need = r + p.R, d = Vector2.Distance(c, p.C);
                if (d < need) s += need - d;
            }
            return s;
        }

        /// <summary>파티원 · 다른 캐릭터 · 몬스터 · 보스 표시 — 풀 재사용, 겹침 정리 (클래스 주석 참고)</summary>
        void UpdateMarks(Vector2 minePx)
        {
            for (int k = 0; k < 4; k++) _used[k] = 0;
            _marks.Clear();
            FillMarks?.Invoke(_marks);
            _marks.Sort(s_byPriority);
            _placed.Clear();
            _placed.AddRange(_statics);
            _placed.Add(new Placed { C = minePx, R = MineRadius });
            _curOff.Clear();

            foreach (var m in _marks)
            {
                var c0 = ToMap(m.Pos);
                if (!InPic(c0)) continue;   // 미니맵 그림 밖 = 숨김
                int k = (int)m.Kind;
                float r = MarkRadius[k];
                Vector2 off = Vector2.zero;
                bool found = false;
                // 제자리가 비면 제자리, 아니면 지난 프레임에 비킨 자리부터 (깜빡임 줄임), 그다음 가까운 후보
                if (Overlap(c0, r) <= 0f) found = true;
                else if (_prevOff.TryGetValue(m.Id, out var po) && InPic(c0 + po) && Overlap(c0 + po, r) <= 0f) { off = po; found = true; }
                float best = float.MaxValue;
                Vector2 bestOff = Vector2.zero;
                for (int i = 1; !found && i < s_tries.Length; i++)
                {
                    var c = c0 + s_tries[i];
                    if (!InPic(c)) continue;
                    float o = Overlap(c, r);
                    if (o <= 0f) { off = s_tries[i]; found = true; }
                    else if (o < best) { best = o; bestOff = s_tries[i]; }
                }
                if (!found)
                {
                    if (m.Kind == MarkKind.Monster) continue;   // 몬스터 무리 한가운데 — 둘레 점이 대신 보여 줌
                    off = bestOff;                                  // 보스 · 캐릭터는 숨기지 않고 가장 덜 겹치는 자리
                }
                var at = c0 + off;
                if (off != Vector2.zero) _curOff[m.Id] = off;
                _placed.Add(new Placed { C = at, R = r });

                var pool = _pools[k];
                if (_used[k] >= pool.Count)
                {
                    var d = Box(MarkSize[k], MarkSize[k]);
                    Img(d, _markSp[k]);
                    _layers[k].Add(d);
                    pool.Add(d);
                }
                var e = pool[_used[k]++];
                e.style.display = DisplayStyle.Flex;
                e.style.left = at.x - MarkSize[k] * 0.5f; e.style.top = at.y - MarkSize[k] * 0.5f;
            }
            HideUnused();
            (_prevOff, _curOff) = (_curOff, _prevOff);
        }

        void HideMarks()
        {
            for (int k = 0; k < 4; k++) _used[k] = 0;
            HideUnused();
        }

        void HideUnused()
        {
            for (int k = 0; k < 4; k++)
                for (int i = _used[k]; i < _pools[k].Count; i++)
                    if (_pools[k][i].style.display != DisplayStyle.None) _pools[k][i].style.display = DisplayStyle.None;
        }

        void Rebuild(MapWalkArea area, int mapId, int section)
        {
            _mapId = mapId;
            _section = section;
            _dots.Clear();
            _statics.Clear();
            _prevOff.Clear();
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
            _statics.Add(new Placed { C = p, R = size * 0.5f });   // 움직이는 표시가 비켜 갈 고정 자리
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

        /// <summary>
        /// F-09 (게시판 #103, 12-05): 원작 반쪽 맵(154 = 15층 · 43층 관제실 등)에서 그 자리(게임 좌표)가 속한 반쪽의 원작 미니맵 이름. 반쪽 맵이 아니거나 이름이 없으면 null
        /// </summary>
        public static string SectionName(int mapId, Vector3 game)
        {
            int sec = SectionOf(mapId, -game.x);
            if (sec < 0) return null;
            var rows = RowsOf(mapId);
            if (rows == null) return null;
            foreach (var r in rows) if (r.Section == sec && r.Layer == 0 && !string.IsNullOrEmpty(r.Name)) return r.Name;
            return null;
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
