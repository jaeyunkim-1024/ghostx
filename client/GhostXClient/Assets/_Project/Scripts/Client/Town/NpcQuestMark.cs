using System.Collections.Generic;
using UnityEngine;

namespace GhostX.Client.Town
{
    /// <summary>
    /// NPC 머리 위 퀘스트 표시 (QA-41, 원작 = 중국판 hmzy.exe — 한국판 exe 는 보호돼 같은 엔진인 중국판을 따름).
    /// <para>원작 근거 (01.Rebuild/03.원작_동작_분석/22-퀘스트_시스템.md §7-4 정정):</para>
    /// - 상태 설정 0x5379f0: NPC +0x698 = 퀘스트 상태 → 상태 2 = "!", 3 · 4 = "?" 글자를 D3DXCreateText(0x7fda4e, 굵은 글꼴, 편차 0.001 · 두께 0.4)
    ///   로 **입체(돌출) 글자 메시**로 만듦. interface/NPCRecog.png(노란 요괴병기 그림 3칸)는 NPC 생성 0x537021 에서 불러만 놓고
    ///   바로 놓아 버림 — 그리는 곳 없음 (문자열 참조도 그 한 곳뿐). 예전 "NPCRecog 2.5×2.5 빌보드"(0x5370f2)는 실제로는 NPC 이름표 판(+0x590, 이름 글자 텍스처 +0x6b0).
    /// - 그리기 0x537dc0: 자리 = 머리 뼈(Bip01 Head) + (−0.15, 0.6, 0) (NPC 종류 6 은 +0.3 더 — 리메이크 종류 표 없음),
    ///   행렬 = 크기(s, s, 0.5) × 위치 (카메라를 따라 돌지 않음 — 측면 고정 카메라 정면), 조명 켬 · 깊이 검사 · 앞뒤 다 그림,
    ///   재질 = 상태 3(진행 중) 회색 0.604, 그 밖(받을 수 있음 · 보고 가능) 초록 (0, 1, 0).
    /// - 움직임 (NPC 시계 +0x6a4 += dt, 0x5388a8): 5초 주기. 처음 2초 동안 두 번 —
    ///   종류 0 = 크기 0.4 → 0.7 → 0.4 (0.5초씩) 두 번 · 종류 1 = 크기 0.4 그대로 위로 0.2 튀었다 내려옴 두 번. 5초가 되면 시계 0 + 종류 = rand() % 2 (+0x6ac).
    /// <para>리메이크: 글자 = 굵은 "!" · "?" 를 같은 크기 단위(글자 높이 1 = em)로 만든 돌출 메시(두께 0.4 × 0.5), 가운데 맞춤
    /// (원작 x −0.15 = D3DX 글자 원점이 왼쪽 아래라 가운데로 당긴 값 — 원작 글꼴 폭이 없어 글자 가운데를 머리 위에 둠, 크기도 바닥 가운데 기준).
    /// 그래픽 = 룩뎁 GX_Toon(조명 · 외곽선), 방향 = 카메라 수평 방향을 정면으로(측면 고정 카메라에선 원작과 같음).</para>
    /// </summary>
    public sealed class NpcQuestMark : MonoBehaviour
    {
        /// <summary>원작 머리 뼈 위 높이 (0x537e1c push 0.6)</summary>
        public const float AboveHead = 0.6f;
        const float BaseScale = 0.4f, PulseScale = 0.7f, BounceHeight = 0.2f, DepthScale = 0.5f;
        const float Cycle = 5f, Half = 0.5f;
        /// <summary>D3DXCreateText 두께 (0x537b0f push 0.4)</summary>
        const float Extrusion = 0.4f;
        static readonly Color Green = new Color(0f, 1f, 0f, 1f);                  // 0x5384bc 재질 (0, 1, 0, 1)
        static readonly Color Gray = new Color(0.6039f, 0.6039f, 0.6039f, 1f);    // 0x538486 재질 0x3f1a9a9b

        static Mesh s_bang, s_question;
        static readonly Dictionary<Shader, Material[]> s_mats = new Dictionary<Shader, Material[]>();

        CharacterViewHeight _height;
        MeshFilter _mf;
        MeshRenderer _mr;
        Shader _toon;
        int _cell = -1;
        float _clock;
        int _mode;

        /// <summary>머리 높이 (뷰 원점 위 m) — 리메이크는 몸 최고점(BodyTop) = 원작 머리 뼈 자리 (이름판 · 감정 말풍선과 같은 규칙)</summary>
        public delegate float CharacterViewHeight();

        public static NpcQuestMark Create(Transform parent, CharacterViewHeight headHeight, Shader toon)
        {
            var go = new GameObject("퀘스트 표시 (원작 입체 글자 !/?)");
            go.transform.SetParent(parent, false);
            var m = go.AddComponent<NpcQuestMark>();
            m._height = headHeight;
            m._toon = toon;
            m._mf = go.AddComponent<MeshFilter>();
            m._mr = go.AddComponent<MeshRenderer>();
            m._mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            m._mr.receiveShadows = false;
            m._mr.enabled = false;
            if (toon == null) Debug.LogError("[GhostX] NPC 머리 위 퀘스트 표시: 룩뎁 셰이더(GX_Toon)가 연결되지 않아 표시를 그리지 못함 (TownController.ToonShader 확인)");
            return m;
        }

        /// <summary>QuestLog.RecogCell: 0 받을 수 있음 "!" 초록 · 1 진행 중 퀘스트의 완료 NPC "?" 회색 · 2 보고 가능 "?" 초록 · −1 숨김</summary>
        public void Show(int cell)
        {
            if (cell == _cell) return;
            _cell = cell;
            if (cell < 0 || _toon == null) { _mr.enabled = false; return; }
            var mats = Materials(_toon);
            _mf.sharedMesh = cell == 0 ? Bang() : Question();
            _mr.sharedMaterial = cell == 1 ? mats[1] : mats[0];
            _mr.enabled = true;
        }

        /// <summary>매 프레임 (TownController.UpdateQuest): 원작 시계 · 움직임 + 카메라 수평 정면</summary>
        public void Tick(Camera cam, float dt)
        {
            _clock += dt;   // 원작은 표시가 없어도 NPC 갱신에서 늘 더함 (0x5388a8)
            if (_mr == null || !_mr.enabled) return;
            float s = BaseScale, up = 0f;
            float t = _clock;
            if (t <= 2f)
            {
                // 0.5초 구간 4개: 올라감 · 내려감 · 올라감 · 내려감 (0x537eb9~0x537fb6 · 0x53800d~0x53810a)
                int seg = Mathf.Min(3, (int)(t / Half));
                float f = (t - seg * Half) / Half;
                float k = (seg % 2 == 0) ? f : 1f - f;
                if (_mode == 0) s = BaseScale + (PulseScale - BaseScale) * k;
                else up = BounceHeight * k;
            }
            else if (t >= Cycle)
            {
                _clock = 0f;
                _mode = Random.Range(0, 2);   // 원작 rand() % 2 (0x537fde)
            }

            var parent = transform.parent;
            float head = _height != null ? _height() : 1.7f;
            if (parent != null) transform.position = parent.position + Vector3.up * (head + AboveHead + up);
            if (cam != null)
            {
                var fwd = cam.transform.forward;
                fwd.y = 0f;
                if (fwd.sqrMagnitude > 1e-6f) transform.rotation = Quaternion.LookRotation(fwd.normalized, Vector3.up);
            }
            var lossy = parent != null ? parent.lossyScale : Vector3.one;
            transform.localScale = new Vector3(s / Mathf.Max(1e-4f, lossy.x), s / Mathf.Max(1e-4f, lossy.y), DepthScale / Mathf.Max(1e-4f, lossy.z));
        }

        // ------------------------------------------------------------------ 재질

        static Material[] Materials(Shader toon)
        {
            if (s_mats.TryGetValue(toon, out var a) && a[0] != null && a[1] != null) return a;
            a = new[] { Make(toon, Green, "퀘스트 표시 초록"), Make(toon, Gray, "퀘스트 표시 회색") };
            s_mats[toon] = a;
            return a;
        }

        static Material Make(Shader toon, Color c, string name)
        {
            var m = new Material(toon) { name = name };
            m.SetColor("_BaseColor", c);
            m.SetFloat("_Cull", 0f);             // 원작 CULLMODE NONE (0x538291)
            m.SetFloat("_ReceiveShadows", 0f);
            return m;
        }

        // ------------------------------------------------------------------ 글자 메시 (글자 높이 단위 em, 바닥 = 0, 가운데 x = 0)

        static Mesh Bang()
        {
            if (s_bang != null) return s_bang;
            var b = new GlyphBuilder();
            // 굵은 "!": 위가 조금 넓은 막대 + 둥근 점
            b.Stroke(new List<Vector2> { new Vector2(0f, 0.68f), new Vector2(0f, 0.26f) }, new List<float> { 0.075f, 0.05f });
            b.Disc(new Vector2(0f, 0.075f), 0.075f);
            return s_bang = b.Build("퀘스트 표시 !");
        }

        static Mesh Question()
        {
            if (s_question != null) return s_question;
            var pts = new List<Vector2>();
            // 갈고리: 중심 (0, 0.52) 반지름 0.17, 왼쪽(165°)에서 위를 지나 오른쪽 아래(−50°)까지
            const float r = 0.17f;
            var c = new Vector2(0f, 0.52f);
            const int arcN = 28;
            for (int i = 0; i <= arcN; i++)
            {
                float a = Mathf.Lerp(165f, -50f, i / (float)arcN) * Mathf.Deg2Rad;
                pts.Add(c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r);
            }
            // 꼬리: 갈고리 끝에서 접선 방향으로 이어 가운데 아래로 (3차 베지어, 끝은 수직)
            var p0 = pts[pts.Count - 1];
            float ae = -50f * Mathf.Deg2Rad;
            var tan = new Vector2(Mathf.Sin(ae), -Mathf.Cos(ae));
            var p1 = p0 + tan * 0.06f;
            var p2 = new Vector2(0f, 0.33f);
            var p3 = new Vector2(0f, 0.25f);
            const int bzN = 10;
            for (int i = 1; i <= bzN; i++)
            {
                float u = i / (float)bzN, v = 1f - u;
                pts.Add(v * v * v * p0 + 3f * v * v * u * p1 + 3f * v * u * u * p2 + u * u * u * p3);
            }
            var w = new List<float>();
            for (int i = 0; i < pts.Count; i++) w.Add(0.065f);
            var b = new GlyphBuilder();
            b.Stroke(pts, w);
            b.Disc(new Vector2(0f, 0.075f), 0.075f);
            return s_question = b.Build("퀘스트 표시 ?");
        }

        /// <summary>
        /// 2D 획(둥근 끝) · 원 → 앞(−z) · 뒤(+z = 두께) 면 + 옆면(바깥 법선, 부드럽게) 돌출 메시.
        /// 삼각형 감김은 원하는 법선과 비교해 자동으로 맞춤 (Unity 앞면 = Cross(b−a, c−a) 쪽).
        /// </summary>
        sealed class GlyphBuilder
        {
            readonly List<Vector3> _v = new List<Vector3>();
            readonly List<Vector3> _n = new List<Vector3>();
            readonly List<int> _t = new List<int>();
            const int CapN = 8, DiscN = 28;

            public void Stroke(List<Vector2> c, List<float> w)
            {
                int n = c.Count;
                var left = new List<Vector2>(n);
                var right = new List<Vector2>(n);
                for (int i = 0; i < n; i++)
                {
                    var d = (c[Mathf.Min(n - 1, i + 1)] - c[Mathf.Max(0, i - 1)]).normalized;
                    var nl = new Vector2(-d.y, d.x);
                    left.Add(c[i] + nl * w[i]);
                    right.Add(c[i] - nl * w[i]);
                }
                var dEnd = (c[n - 1] - c[n - 2]).normalized;
                var dStart = (c[0] - c[1]).normalized;
                var capEnd = Cap(c[n - 1], dEnd, w[n - 1]);       // left 끝 → right 끝 (앞쪽으로 반원)
                var capStart = Cap(c[0], dStart, w[0]);           // right 처음 → left 처음
                // 앞 · 뒤 면: 몸통 띠 + 끝 부채
                for (int i = 0; i < n - 1; i++)
                {
                    Face(left[i], right[i], left[i + 1]);
                    Face(right[i], right[i + 1], left[i + 1]);
                }
                Fan(c[n - 1], capEnd);
                Fan(c[0], capStart);
                // 옆면: 바깥 둘레 한 바퀴
                var loop = new List<Vector2>();
                loop.AddRange(left);
                loop.AddRange(capEnd.GetRange(1, capEnd.Count - 2));
                for (int i = n - 1; i >= 0; i--) loop.Add(right[i]);
                loop.AddRange(capStart.GetRange(1, capStart.Count - 2));
                Side(loop);
            }

            public void Disc(Vector2 c, float r)
            {
                var ring = new List<Vector2>(DiscN + 1);
                for (int i = 0; i <= DiscN; i++)
                {
                    float a = i / (float)DiscN * Mathf.PI * 2f;
                    ring.Add(c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r);
                }
                Fan(c, ring);
                ring.RemoveAt(ring.Count - 1);
                Side(ring);
            }

            /// <summary>끝 반원: 중심 c, 앞 방향 d, 반지름 w — 왼쪽(+90°)에서 앞을 지나 오른쪽(−90°)까지</summary>
            static List<Vector2> Cap(Vector2 c, Vector2 d, float w)
            {
                var res = new List<Vector2>(CapN + 1);
                float a0 = Mathf.Atan2(d.y, d.x);
                for (int i = 0; i <= CapN; i++)
                {
                    float a = a0 + Mathf.PI * 0.5f - Mathf.PI * i / CapN;
                    res.Add(c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * w);
                }
                return res;
            }

            void Fan(Vector2 c, List<Vector2> ring)
            {
                for (int i = 0; i < ring.Count - 1; i++) Face(c, ring[i], ring[i + 1]);
            }

            /// <summary>앞면(z 0, 법선 −z) · 뒷면(z = 두께, 법선 +z) 삼각형 하나씩</summary>
            void Face(Vector2 a, Vector2 b, Vector2 c)
            {
                Tri(new Vector3(a.x, a.y, 0f), new Vector3(b.x, b.y, 0f), new Vector3(c.x, c.y, 0f), Vector3.back, Vector3.back, Vector3.back, Vector3.back);
                Tri(new Vector3(a.x, a.y, Extrusion), new Vector3(b.x, b.y, Extrusion), new Vector3(c.x, c.y, Extrusion), Vector3.forward, Vector3.forward, Vector3.forward, Vector3.forward);
            }

            /// <summary>닫힌 둘레 옆면 — 꼭짓점 법선 = 이웃 두 변 바깥 법선 평균 (둥근 글자라 부드럽게, 외곽선 패스 틈 없음)</summary>
            void Side(List<Vector2> loop)
            {
                int n = loop.Count;
                float area = 0f;
                for (int i = 0; i < n; i++) { var p = loop[i]; var q = loop[(i + 1) % n]; area += p.x * q.y - q.x * p.y; }
                float sgn = area >= 0f ? 1f : -1f;   // 반시계(+)면 변 (dx, dy) 의 바깥 = (dy, −dx)
                var en = new Vector2[n];
                for (int i = 0; i < n; i++)
                {
                    var d = loop[(i + 1) % n] - loop[i];
                    en[i] = (new Vector2(d.y, -d.x) * sgn).normalized;
                }
                for (int i = 0; i < n; i++)
                {
                    int j = (i + 1) % n;
                    var ni = ((en[(i - 1 + n) % n] + en[i]) * 0.5f).normalized;
                    var nj = ((en[i] + en[j]) * 0.5f).normalized;
                    var a0 = new Vector3(loop[i].x, loop[i].y, 0f);
                    var b0 = new Vector3(loop[j].x, loop[j].y, 0f);
                    var a1 = new Vector3(loop[i].x, loop[i].y, Extrusion);
                    var b1 = new Vector3(loop[j].x, loop[j].y, Extrusion);
                    var face = new Vector3(en[i].x, en[i].y, 0f);
                    var N3i = new Vector3(ni.x, ni.y, 0f);
                    var N3j = new Vector3(nj.x, nj.y, 0f);
                    Tri(a0, b0, b1, face, N3i, N3j, N3j);
                    Tri(a0, b1, a1, face, N3i, N3j, N3i);
                }
            }

            void Tri(Vector3 a, Vector3 b, Vector3 c, Vector3 want, Vector3 na, Vector3 nb, Vector3 nc)
            {
                if (Vector3.Dot(Vector3.Cross(b - a, c - a), want) < 0f)
                {
                    var tv = b; b = c; c = tv;
                    var tn = nb; nb = nc; nc = tn;
                }
                int k = _v.Count;
                _v.Add(a); _v.Add(b); _v.Add(c);
                _n.Add(na); _n.Add(nb); _n.Add(nc);
                _t.Add(k); _t.Add(k + 1); _t.Add(k + 2);
            }

            public Mesh Build(string name)
            {
                var m = new Mesh { name = name };
                m.SetVertices(_v);
                m.SetNormals(_n);
                var uv = new List<Vector2>(_v.Count);
                for (int i = 0; i < _v.Count; i++) uv.Add(new Vector2(_v[i].x, _v[i].y));
                m.SetUVs(0, uv);
                m.SetTriangles(_t, 0);
                m.RecalculateBounds();
                return m;
            }
        }
    }
}
