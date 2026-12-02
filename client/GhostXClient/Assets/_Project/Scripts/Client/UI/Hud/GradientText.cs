using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.UIElements;
using FontAsset = UnityEngine.TextCore.Text.FontAsset;

namespace GhostX.Client.UI
{
    /// <summary>
    /// 위→아래 그라데이션 채우기 + 외곽선 + 기울임 글자 (COMBO 카운터·캐릭터 체력 숫자 — 사용자 확정 시안 07, 2026-11-26).
    ///
    /// 왜 직접 그리나: UI Toolkit Label 은 글자 그라데이션 채우기를 지원하지 않음. 같은 글자를 여러 장 겹쳐 흉내 내면
    /// 이름표 때처럼 어긋나 이중으로 보임(겹 레이어 금지). 그래서 글꼴 아틀라스의 글리프를 한 번만 메시로 그리고
    /// 정점 색으로 그라데이션을 넣음 — 같은 기준점·같은 메시라 어긋날 수 없음.
    ///   외곽선 = 같은 글리프를 정수 px 만큼 8방향으로 어둡게 먼저 깔고 그 위에 채우기 (정수 px 라 번지지 않음).
    ///   기울임 = 정점 x 를 기준선 위 높이에 비례해 밀어 냄 (CSS skewX 와 같음).
    /// 글꼴은 고해상도 비트맵(SMOOTH) 아틀라스를 만든 뒤 흰색 RGBA + 밉맵 텍스처로 옮겨 씀 → 작게 그려도 선명.
    /// 글꼴·글자를 못 불러오면 Console 에 한글 Error 를 남기고 아무것도 그리지 않음 (조용한 대체 없음).
    /// </summary>
    public sealed class GradientText : VisualElement
    {
        // ---- 글꼴 캐시 (Resources 경로 → 아틀라스)
        sealed class Atlas
        {
            public FontAsset Fa;
            public Texture2D White;   // 아틀라스 알파를 흰색 RGBA 로 옮긴 것 (UI Toolkit 메시는 Alpha8 을 색으로 못 씀)
            public float Scale1;       // 1px 글자 크기당 글꼴 단위 배율 (= 1 / pointSize)
        }
        static readonly Dictionary<string, Atlas> s_atlas = new Dictionary<string, Atlas>();

        /// <summary>미리 아틀라스에 넣는 글자 (숫자·COMBO·CRITICAL·MISS·부호)</summary>
        const string Preload = "0123456789+-,COMBRITLAS";   // ',' = 천 단위 (몬스터 숫자 #11)

        static Atlas Load(string resPath)
        {
            if (s_atlas.TryGetValue(resPath, out var a)) return a;
            s_atlas[resPath] = null;
            var font = Resources.Load<Font>(resPath);
            if (font == null) { Debug.LogError($"[GhostX] 글꼴 파일 없음: Assets/_Project/Fonts/Resources/{resPath} → 콤보·체력 숫자가 안 그려짐"); return null; }
            try
            {
                // 샘플링 128pt · 여백 8 · 비트맵(SMOOTH, 알파 = 덮임 정도) · 1024 아틀라스
                var fa = FontAsset.CreateFontAsset(font, 128, 8, GlyphRenderMode.SMOOTH, 1024, 1024);
                if (fa == null) { Debug.LogError($"[GhostX] 글꼴 아틀라스 만들기 실패: {resPath}"); return null; }
                fa.name = "GradientText_" + font.name;
                if (!fa.TryAddCharacters(Preload, out var missing) && !string.IsNullOrEmpty(missing))
                    Debug.LogError($"[GhostX] 글꼴 {font.name} 에 없는 글자: {missing}");
                var src = fa.atlasTexture;
                if (src == null) { Debug.LogError($"[GhostX] 글꼴 아틀라스 텍스처 없음: {resPath}"); return null; }
                var px = src.GetPixels32();
                for (int i = 0; i < px.Length; i++) px[i] = new Color32(255, 255, 255, px[i].a);
                var tex = new Texture2D(src.width, src.height, TextureFormat.RGBA32, true) { name = fa.name + "_White" };
                tex.SetPixels32(px);
                tex.filterMode = FilterMode.Trilinear;
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.Apply(true, true);
                a = new Atlas { Fa = fa, White = tex, Scale1 = 1f / Mathf.Max(1f, fa.faceInfo.pointSize) };
                s_atlas[resPath] = a;
                return a;
            }
            catch (Exception e) { Debug.LogError($"[GhostX] 글꼴 아틀라스 만들기 실패 ({resPath}): {e.Message}"); return null; }
        }

        // ---- 설정
        Atlas _a;
        string _text = "";
        float _size = 20f;
        Color _top = Color.white, _mid = Color.white, _bot = Color.white;
        float _midAt = 0.5f;
        Color _outline = new Color(0f, 0f, 0f, 0.85f);
        int _outlinePx = 1;
        float _skewDeg;
        float _spacingEm;
        // 몬스터 데미지 숫자 스티커 모양 (사용자 확정 시안 08-데미지_크기_시안 12-02, #11) — 기본 꺼짐(콤보 · 캐릭터 숫자 그대로)
        bool _wobble;              // 글자마다 번갈아 ±3~6° 회전 + 높이 ±0.04em
        bool _outlineFollowsAlpha; // 외곽선도 채우기 색의 위→아래 알파를 따라 투명해짐

        public GradientText(string fontResPath)
        {
            pickingMode = PickingMode.Ignore;
            _a = Load(fontResPath);
            generateVisualContent += OnGenerate;
        }

        public bool Ready => _a != null;
        public float TextWidth { get; private set; }
        public float TextHeight { get; private set; }
        /// <summary>요소 위쪽에서 기준선(숫자 아랫단)까지 px</summary>
        public float BaselineY { get; private set; }

        /// <summary>글자별 흔들림 · 외곽선 알파 따라가기 (몬스터 데미지 숫자 #11). Style 뒤에 부름</summary>
        public GradientText Sticker(bool wobble, bool outlineFollowsAlpha)
        {
            _wobble = wobble; _outlineFollowsAlpha = outlineFollowsAlpha;
            MarkDirtyRepaint();
            return this;
        }

        /// <param name="sizePx">글자 크기(px, 글꼴 pointSize 기준)</param>
        public GradientText Style(float sizePx, Color top, Color mid, Color bottom, float midAt,
                                  Color outline, int outlinePx, float skewDeg, float letterSpacingEm)
        {
            _size = sizePx; _top = top; _mid = mid; _bot = bottom; _midAt = Mathf.Clamp(midAt, 0.05f, 0.95f);
            _outline = outline; _outlinePx = Mathf.Max(0, outlinePx); _skewDeg = skewDeg; _spacingEm = letterSpacingEm;
            Relayout();
            return this;
        }

        public string Text
        {
            get => _text;
            set { _text = value ?? ""; Relayout(); }
        }

        float Asc => _a.Fa.faceInfo.ascentLine * _a.Scale1 * _size;
        float Desc => -_a.Fa.faceInfo.descentLine * _a.Scale1 * _size;   // 양수

        void Relayout()
        {
            if (_a == null) return;
            float pen = 0f;
            for (int i = 0; i < _text.Length; i++)
            {
                if (!_a.Fa.characterLookupTable.TryGetValue(_text[i], out var ch)) continue;
                pen += ch.glyph.metrics.horizontalAdvance * _a.Scale1 * _size + (i < _text.Length - 1 ? _spacingEm * _size : 0f);
            }
            float h = Asc + Desc;
            float skewExtra = Mathf.Tan(Mathf.Abs(_skewDeg) * Mathf.Deg2Rad) * Asc;
            TextWidth = Mathf.Ceil(pen + skewExtra + _outlinePx * 2 + 2);
            TextHeight = Mathf.Ceil(h + _outlinePx * 2 + 2);
            BaselineY = Mathf.Round(_outlinePx + 1 + Asc);
            style.width = TextWidth;
            style.height = TextHeight;
            MarkDirtyRepaint();
        }

        static readonly Vector2[] Dirs =
        {
            new Vector2(1, 0), new Vector2(-1, 0), new Vector2(0, 1), new Vector2(0, -1),
            new Vector2(0.7071f, 0.7071f), new Vector2(-0.7071f, 0.7071f), new Vector2(0.7071f, -0.7071f), new Vector2(-0.7071f, -0.7071f),
        };

        readonly List<Vertex> _v = new List<Vertex>();
        readonly List<ushort> _i = new List<ushort>();

        void OnGenerate(MeshGenerationContext mgc)
        {
            if (_a == null || string.IsNullOrEmpty(_text)) return;
            _v.Clear(); _i.Clear();
            float baseline = Mathf.Round(_outlinePx + 1 + Asc);
            float capTop = baseline - _a.Fa.faceInfo.capLine * _a.Scale1 * _size;
            if (capTop >= baseline - 1f) capTop = baseline - Asc;
            float tanSkew = Mathf.Tan(-_skewDeg * Mathf.Deg2Rad);   // 음수 각도(CSS skewX -n°) = 위가 오른쪽으로

            // 외곽선 (정수 px 8방향) → 채우기 순서
            if (_outlinePx > 0 && _outline.a > 0f)
                foreach (var d in Dirs)
                    AddRun(Mathf.Round(d.x * _outlinePx), Mathf.Round(d.y * _outlinePx), baseline, capTop, tanSkew, true);
            AddRun(0f, 0f, baseline, capTop, tanSkew, false);

            if (_v.Count == 0 || _v.Count > 65000) return;
            var md = mgc.Allocate(_v.Count, _i.Count, _a.White);
            md.SetAllVertices(_v.ToArray());
            md.SetAllIndices(_i.ToArray());
        }

        void AddRun(float ox, float oy, float baseline, float capTop, float tanSkew, bool outline)
        {
            var fa = _a.Fa;
            float W = fa.atlasWidth, H = fa.atlasHeight, k = _a.Scale1 * _size;
            float pen = _outlinePx + 1;
            for (int i = 0; i < _text.Length; i++)
            {
                if (!fa.characterLookupTable.TryGetValue(_text[i], out var ch)) continue;
                var g = ch.glyph; var m = g.metrics; var r = g.glyphRect;
                float x0 = pen + m.horizontalBearingX * k + ox;
                float yTop = baseline - m.horizontalBearingY * k + oy;
                float x1 = x0 + m.width * k, yBot = yTop + m.height * k;
                float u0 = r.x / W, u1 = (r.x + r.width) / W, vTop = (r.y + r.height) / H, vBot = r.y / H;
                int first = _v.Count;
                if (outline)
                {
                    if (_outlineFollowsAlpha)
                    {
                        var oa = _outline; oa.a *= ColorAt(yTop, capTop, baseline).a;
                        var ob = _outline; ob.a *= ColorAt(yBot, capTop, baseline).a;
                        Quad(x0, x1, yTop, yBot, u0, u1, vTop, vBot, baseline, tanSkew, oa, ob);
                    }
                    else Quad(x0, x1, yTop, yBot, u0, u1, vTop, vBot, baseline, tanSkew, _outline, _outline);
                }
                else
                {
                    // 위→아래 그라데이션: midAt 지점에서 둘로 나눠 3색
                    float yMid = capTop + (baseline - capTop) * _midAt;
                    if (yMid > yTop && yMid < yBot)
                    {
                        float vMid = Mathf.Lerp(vTop, vBot, (yMid - yTop) / (yBot - yTop));
                        Quad(x0, x1, yTop, yMid, u0, u1, vTop, vMid, baseline, tanSkew, ColorAt(yTop, capTop, baseline), _mid);
                        Quad(x0, x1, yMid, yBot, u0, u1, vMid, vBot, baseline, tanSkew, _mid, ColorAt(yBot, capTop, baseline));
                    }
                    else Quad(x0, x1, yTop, yBot, u0, u1, vTop, vBot, baseline, tanSkew, ColorAt(yTop, capTop, baseline), ColorAt(yBot, capTop, baseline));
                }
                if (_wobble && _v.Count > first)
                {
                    // 시안 stickerNum: 각 = (i 홀수 ? + : −)(3 + (i·37 mod 4))°, 높이 = ((i·53 mod 5) − 2)·0.02em. 글자 칸 가운데 기준 회전
                    //   (외곽선 8방향도 같은 글자 칸 가운데라 채우기와 함께 돎)
                    float ang = (i % 2 == 1 ? 1f : -1f) * (3 + (i * 37) % 4) * Mathf.Deg2Rad;
                    float dy = ((i * 53) % 5 - 2) * 0.02f * _size;
                    float cx = pen + m.horizontalBearingX * k + m.width * k * 0.5f;
                    float cy = baseline - m.horizontalBearingY * k + m.height * k * 0.5f;
                    float c = Mathf.Cos(ang), sn = Mathf.Sin(ang);
                    for (int vi = first; vi < _v.Count; vi++)
                    {
                        var v = _v[vi];
                        float dx = v.position.x - cx, dyy = v.position.y - cy;
                        v.position = new Vector3(cx + dx * c - dyy * sn, cy + dx * sn + dyy * c + dy, v.position.z);
                        _v[vi] = v;
                    }
                }
                pen += m.horizontalAdvance * k + _spacingEm * _size;
            }
        }

        Color ColorAt(float y, float capTop, float baseline)
        {
            float t = Mathf.Clamp01((y - capTop) / Mathf.Max(1f, baseline - capTop));
            return t <= _midAt ? Color.Lerp(_top, _mid, t / _midAt) : Color.Lerp(_mid, _bot, (t - _midAt) / (1f - _midAt));
        }

        void Quad(float x0, float x1, float y0, float y1, float u0, float u1, float v0, float v1,
                  float baseline, float tanSkew, Color c0, Color c1)
        {
            ushort b = (ushort)_v.Count;
            float s0 = (baseline - y0) * tanSkew, s1 = (baseline - y1) * tanSkew;
            _v.Add(new Vertex { position = new Vector3(x0 + s0, y0, Vertex.nearZ), tint = c0, uv = new Vector2(u0, v0) });
            _v.Add(new Vertex { position = new Vector3(x1 + s0, y0, Vertex.nearZ), tint = c0, uv = new Vector2(u1, v0) });
            _v.Add(new Vertex { position = new Vector3(x1 + s1, y1, Vertex.nearZ), tint = c1, uv = new Vector2(u1, v1) });
            _v.Add(new Vertex { position = new Vector3(x0 + s1, y1, Vertex.nearZ), tint = c1, uv = new Vector2(u0, v1) });
            _i.Add(b); _i.Add((ushort)(b + 1)); _i.Add((ushort)(b + 2));
            _i.Add(b); _i.Add((ushort)(b + 2)); _i.Add((ushort)(b + 3));
        }

        /// <summary>CSS color-mix(in srgb, a p%, b) 와 같음</summary>
        public static Color Mix(Color a, float pa, Color b) => new Color(
            a.r * pa + b.r * (1f - pa), a.g * pa + b.g * (1f - pa), a.b * pa + b.b * (1f - pa), 1f);

        public static Color Hex(string hex)
        {
            ColorUtility.TryParseHtmlString(hex, out var c);
            return c;
        }
    }
}
