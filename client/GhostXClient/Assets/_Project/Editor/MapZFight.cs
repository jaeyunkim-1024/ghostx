using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace GhostX.EditorTools
{
    /// <summary>
    /// z-fighting(같은 평면에 겹친 면의 깜빡임) 검사·분리. 사용자 원칙 (2026-11-25): 어떤 맵·화면에서도 생기면 안 되는 결함,
    /// 코드 린트처럼 항상 검사한다. 규칙 문서: data/maps/README.md "z-fighting 금지". 오프라인 린트: tools/maps/zfight_lint.py (같은 규칙·같은 값).
    ///
    /// 판정 — 삼각형 단위:
    /// - 기하 법선이 평행(≤ 0.5°)하고 두 면 거리 ≤ 1mm 인 곳이 1cm² 넘게 겹치면 겹침.
    ///   1mm 근거: Windows D3D11/12 Unity 는 reversed-Z 깊이라 300m 앞에서도 깊이 오차가 0.1mm 아래 → 1mm 넘게 떨어지면 깜빡이지 않음.
    /// - 같은 방향 면, 등을 맞댄 면 모두 겹침: 맵 재질(GX_Toon)은 윤곽선 패스가 뒷면(역방향 셸, 깊이는 원래 면과 같음)을 그린다.
    ///   실제 사례: map_120 천장 s_chunjang_02(아래를 봄)·s_chunjang_03(위를 봄) 이 y 5.553 에서 등을 맞대 천장이 번쩍임.
    /// - 같은 개체 안·다른 개체끼리·회전 개체·바닥·천장·벽 모두.
    /// - 투명 판(스프라이트, ZWrite Off) ↔ 불투명 면 = 겹침. 판 ↔ 판 = 정렬 순서(sortingOrder)로 고정이라 제외.
    /// - 위치·UV 가 완전히 같은 중복 삼각형(같은 메시·같은 서브메시)은 같은 색이라 제외.
    ///
    /// 분리 — 앞 개체는 확정, 뒤 개체만 맞춤 (반드시 끝남):
    /// - 불투명 개체를 원작 목록 순서로, 그다음 판을. j 의 상대 = 앞 불투명 개체 + 자기 자신(판이면 모든 불투명).
    /// - 기준 법선 n = 불투명끼리는 j 삼각형의 보이는 쪽, 판이면 상대 면의 보이는 쪽. j 면을 상대 면보다 n 방향으로 Step 앞에.
    ///   (같은 방향 = 나중 것이 보임 = 원작 순서, 등 맞댄 면 = j 뒷면이 상대 앞면 뒤로 숨음)
    /// - 먼저 개체 통째 이동 (방향이 서로 반대가 아니고 합 ≤ 3cm) → 메시·콜라이더 그대로. 안 되면 그 삼각형만 (메시 사본 Art/Maps/ZFix).
    /// </summary>
    public static class MapZFight
    {
        // ==================================================================== 두 도구 공통 규칙 (한 곳)
        // 아래 값 · 순서는 tools/maps/zfight_lint.py 의 "두 도구 공통 규칙" 블록과 **같은 줄**이어야 한다.
        // 하나를 바꾸면 다른 쪽도 같이 바꾸고, map_batch --steps zfight(Python) 와 이 메뉴(맵 일괄 조립) 결과가 같은지 확인할 것.
        // (ZFIX 2026-11-29: 두 쪽이 갈라져 Python 실패 0 · Unity 실패 25 — 스킨 메시 크기 · 크기 0 축 · 1mm 경계 판정 차이)
        /// <summary>같은 평면으로 보는 거리 (m) — 검사(전 · 후 숫자, Report) 기준. zfight_lint.TOL</summary>
        public const float Tol = 0.001f;
        /// <summary>분리할 때 쓰는 거리 (m) = Tol × 1.25. 분리 결과가 1mm 바로 위(1.000x mm)에 걸리면 double(Python) 은 통과 · float(여기) 은 겹침으로
        /// 갈라졌음(12 · 183 · 229 … 꺼진 개체 대각선 이동 뒤 1.000mm) → 1.25mm 안쪽까지 떼어 0.25mm 여유. zfight_lint.FIX_TOL</summary>
        public const float FixTol = 0.00125f;
        public const float Step = 0.002f;
        const float MinArea = 1e-4f;
        const float MaxObjShift = 0.03f;
        /// <summary>개체 하나 다시 보기 최대 횟수 (C4 11-29: 6 → 12). zfight_lint.FIX_ATTEMPTS</summary>
        const int FixAttempts = 12;
        /// <summary>분리 → 실제 메시 다시 모아 검사 → 남으면 다시 분리, 최대 횟수 (ZFIX 2). zfight_lint.FIX_PASSES</summary>
        const int FixPasses = 3;
        /// <summary>원작 크기 0 축 → 이 값 (MapAssembler.Parse 가 씀). 0 이면 삼각형 이동을 개체 로컬로 못 바꿔(역행렬 없음) 앞뒷면이 그대로 겹침
        /// (map_132 w_wall_05 · w_wall_09 scale z 0). 927 iz_stair_01 원작 1.4e-4 와 같은 납작한 판. zfight_lint.ZERO_SCALE</summary>
        public const float ZeroScale = 1e-4f;
        // 스킨 메시(원작 애니 개체 a_level_01 · b_sealmr_01 · 문 · 스크린 …): 정점 = Σ 가중치 × (뼈 월드 행렬 × bindpose) — 쉬는 자세.
        // 예전 BakeMesh(useScale true) + TRS(위치, 회전, 1) 는 개체 크기를 빼먹어(120163 b_sealmr 크기 2 와 2·4·1.6 사본이 같은 모양으로 겹쳐 보임) 실제 그림과 달랐음.
        // ====================================================================
        static readonly float CosPar = Mathf.Cos(0.5f * Mathf.Deg2Rad);

        sealed class Tri
        {
            public int Obj;            // 원작 개체 번호 (이름 앞 NNN_)
            public GameObject Root;    // 개체 루트
            public Component Src;      // MeshFilter / SkinnedMeshRenderer
            public int Sub, Index;     // 서브메시 · 그 서브메시 안 삼각형 순서
            public int I0, I1, I2;     // 원래 정점 번호
            public Vector3 A, B, C, N; // 월드
            public Vector2 UA, UB, UC;
            public bool HasUv, Sprite;
            public Vector3 Moved;      // 삼각형 단위로 옮긴 양 (월드)
            public Vector3 Min, Max;
            public void Bounds() { Min = Vector3.Min(A, Vector3.Min(B, C)); Max = Vector3.Max(A, Vector3.Max(B, C)); }
            public void Shift(Vector3 d) { A += d; B += d; C += d; Min += d; Max += d; }
        }

        public struct Finding
        {
            public string A, B, Kind; public int Pairs; public float Area, Sep;
            public override string ToString() => $"{A} ↔ {B} · {Kind} · 삼각형쌍 {Pairs} · 면적 {Area:0.000}㎡ · 거리 ≤{Sep * 1000f:0.00}mm";
        }

        // ------------------------------------------------------------------ 수집

        static int ObjIndex(GameObject go)
        {
            var n = go.name;
            int u = n.IndexOf('_');
            return u > 0 && int.TryParse(n.Substring(0, u), out var i) ? i : -1;
        }

        static List<Tri> Collect(GameObject root)
        {
            var list = new List<Tri>();
            var objects = new List<GameObject>();
            foreach (Transform group in root.transform)
                foreach (Transform t in group) if (ObjIndex(t.gameObject) >= 0) objects.Add(t.gameObject);
            foreach (var go in objects)
            {
                int obj = ObjIndex(go);
                foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                {
                    Mesh mesh; Matrix4x4 m; Component src; Vector3[] verts, norms;
                    if (r is SkinnedMeshRenderer smr && smr.sharedMesh != null)
                    {
                        // 스킨 메시 = 뼈 × bindpose 로 월드 정점을 직접 (공통 규칙 블록 — zfight_lint.load_glb skin_mats 와 같음)
                        mesh = smr.sharedMesh; src = smr; m = Matrix4x4.identity;
                        SkinWorld(smr, out verts, out norms, out _);
                    }
                    else
                    {
                        var mf = r.GetComponent<MeshFilter>();
                        if (mf == null || mf.sharedMesh == null) continue;
                        mesh = mf.sharedMesh; src = mf; m = r.transform.localToWorldMatrix;
                        verts = mesh.vertices; norms = mesh.normals;
                    }
                    var uvs = mesh.uv;
                    bool hasN = norms != null && norms.Length == verts.Length;
                    bool hasUv = uvs != null && uvs.Length == verts.Length;
                    var nm = m.inverse.transpose;
                    var mats = r.sharedMaterials;
                    for (int s = 0; s < mesh.subMeshCount; s++)
                    {
                        var mat = s < mats.Length ? mats[s] : null;
                        bool sprite = mat != null && (mat.renderQueue >= 3000 || (mat.HasProperty("_ZWrite") && mat.GetFloat("_ZWrite") < 0.5f));
                        var idx = mesh.GetTriangles(s);
                        for (int k = 0; k + 2 < idx.Length; k += 3)
                        {
                            var t = new Tri
                            {
                                Obj = obj, Root = go, Src = src, Sub = s, Index = k / 3,
                                I0 = idx[k], I1 = idx[k + 1], I2 = idx[k + 2],
                                A = m.MultiplyPoint3x4(verts[idx[k]]), B = m.MultiplyPoint3x4(verts[idx[k + 1]]), C = m.MultiplyPoint3x4(verts[idx[k + 2]]),
                                Sprite = sprite, HasUv = hasUv,
                            };
                            var g = Vector3.Cross(t.B - t.A, t.C - t.A);
                            if (g.sqrMagnitude < 1e-18f) continue;
                            g.Normalize();
                            // 평면은 기하 법선, 보이는 쪽은 꼭짓점 법선 (꼭짓점 법선은 부드럽게 다듬어져 기울어 있음)
                            var vn = hasN ? nm.MultiplyVector(norms[idx[k]] + norms[idx[k + 1]] + norms[idx[k + 2]]) : g;
                            t.N = Vector3.Dot(g, vn) < 0f ? -g : g;
                            if (hasUv) { t.UA = uvs[idx[k]]; t.UB = uvs[idx[k + 1]]; t.UC = uvs[idx[k + 2]]; }
                            t.Bounds();
                            list.Add(t);
                        }
                    }
                }
            }
            return list;
        }

        /// <summary>
        /// 스킨 메시 쉬는 자세의 월드 정점 · 법선 · 정점마다 스킨 행렬 (Σ 가중치 × 뼈.localToWorld × bindpose, 가중치 합 1 로).
        /// 뼈 · 가중치가 없으면(스킨 아님) Error 로그 후 렌더러 transform 행렬로 (몰래 빼지 않음 — 검사에서 빠지면 겹침을 못 봄)
        /// </summary>
        static void SkinWorld(SkinnedMeshRenderer smr, out Vector3[] pos, out Vector3[] nrm, out Matrix4x4[] perVertex)
        {
            var mesh = smr.sharedMesh;
            var v = mesh.vertices;
            var n = mesh.normals;
            bool hasN = n != null && n.Length == v.Length;
            var bones = smr.bones;
            var bp = mesh.bindposes;
            var bw = mesh.boneWeights;
            perVertex = new Matrix4x4[v.Length];
            if (bones == null || bones.Length == 0 || bw == null || bw.Length != v.Length || bp == null || bp.Length < bones.Length || bones.Any(b => b == null))
            {
                Debug.LogError($"[GhostX] z-fighting: {smr.name} 스킨 메시에 뼈 · 가중치가 없음 (뼈 {bones?.Length ?? 0} · 가중치 {bw?.Length ?? 0}/{v.Length}) — 렌더러 위치로 검사");
                var lw = smr.transform.localToWorldMatrix;
                for (int i = 0; i < v.Length; i++) perVertex[i] = lw;
            }
            else
            {
                var sk = new Matrix4x4[bones.Length];
                for (int i = 0; i < bones.Length; i++) sk[i] = bones[i].localToWorldMatrix * bp[i];
                for (int i = 0; i < v.Length; i++) perVertex[i] = BlendSkin(sk, bw[i]);
            }
            pos = new Vector3[v.Length];
            nrm = hasN ? new Vector3[v.Length] : null;
            for (int i = 0; i < v.Length; i++)
            {
                pos[i] = perVertex[i].MultiplyPoint3x4(v[i]);
                if (hasN) nrm[i] = perVertex[i].inverse.transpose.MultiplyVector(n[i]);
            }
        }

        static Matrix4x4 BlendSkin(Matrix4x4[] sk, BoneWeight w)
        {
            var r = new Matrix4x4();
            float s = 0f;
            void Acc(int bi, float wt)
            {
                if (wt <= 0f || bi < 0 || bi >= sk.Length) return;
                var m = sk[bi];
                for (int e = 0; e < 16; e++) r[e] += wt * m[e];
                s += wt;
            }
            Acc(w.boneIndex0, w.weight0); Acc(w.boneIndex1, w.weight1); Acc(w.boneIndex2, w.weight2); Acc(w.boneIndex3, w.weight3);
            if (s <= 1e-9f) return Matrix4x4.identity;
            if (Mathf.Abs(s - 1f) > 1e-6f) for (int e = 0; e < 16; e++) r[e] /= s;
            return r;
        }

        // ------------------------------------------------------------------ 기하

        // 판정 기하는 double 로 계산한다 (tools/maps/zfight_lint.py 와 같은 정밀도·허용치).
        // float 로 자르면 같은 면에서 모서리를 맞댄 이웃 삼각형(겹침 아님)에 오차로 가짜 면적이 생김 —
        // 2026-11-25 map_120 139_s_buil_01 "자기 자신과 겹침 · 면적 0.000㎡ · 거리 0" 1쌍이 이것 (Python 396쌍 vs C# 397쌍)
        struct D3 { public double x, y, z; public D3(Vector3 v) { x = v.x; y = v.y; z = v.z; } public D3(double a, double b, double c) { x = a; y = b; z = c; }
            public static D3 operator -(D3 a, D3 b) => new D3(a.x - b.x, a.y - b.y, a.z - b.z);
            public static D3 operator +(D3 a, D3 b) => new D3(a.x + b.x, a.y + b.y, a.z + b.z);
            public static D3 operator *(double k, D3 a) => new D3(k * a.x, k * a.y, k * a.z);
            public static double Dot(D3 a, D3 b) => a.x * b.x + a.y * b.y + a.z * b.z;
            public static D3 Cross(D3 a, D3 b) => new D3(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
            public D3 Norm() { double l = Math.Sqrt(Dot(this, this)); return l > 0 ? new D3(x / l, y / l, z / l) : this; } }
        struct D2 { public double x, y; public D2(double a, double b) { x = a; y = b; } }

        static void Basis(D3 n, out D3 u, out D3 w)
        {
            var a = Math.Abs(n.x) < 0.9 ? new D3(1, 0, 0) : new D3(0, 1, 0);
            u = D3.Cross(n, a).Norm(); w = D3.Cross(n, u);
        }

        static double Area(List<D2> p)
        {
            double s = 0;
            for (int i = 0; i < p.Count; i++) { var a = p[i]; var b = p[(i + 1) % p.Count]; s += a.x * b.y - a.y * b.x; }
            return 0.5 * s;
        }

        /// <summary>Sutherland–Hodgman (Python clip 과 같은 허용치: 안쪽 ≥ −1e-12, 평행 1e-18)</summary>
        static List<D2> Clip(List<D2> subject, List<D2> clipper)
        {
            var output = new List<D2>(subject);
            for (int i = 0; i < clipper.Count && output.Count > 0; i++)
            {
                var a = clipper[i]; var b = clipper[(i + 1) % clipper.Count];
                double ex = b.x - a.x, ey = b.y - a.y;
                var input = output; output = new List<D2>();
                bool Inside(D2 p) => ex * (p.y - a.y) - ey * (p.x - a.x) >= -1e-12;
                D2 Isect(D2 p1, D2 p2)
                {
                    double dx = p2.x - p1.x, dy = p2.y - p1.y, den = dx * ey - dy * ex;
                    if (Math.Abs(den) < 1e-18) return p2;
                    double t = ((a.x - p1.x) * ey - (a.y - p1.y) * ex) / den;
                    return new D2(p1.x + t * dx, p1.y + t * dy);
                }
                var s = input[input.Count - 1];
                foreach (var p in input)
                {
                    if (Inside(p)) { if (!Inside(s)) output.Add(Isect(s, p)); output.Add(p); }
                    else if (Inside(s)) output.Add(Isect(s, p));
                    s = p;
                }
            }
            return output;
        }

        /// <summary>같은 평면에서 겹치면 (면적, 최대 거리). tol = 거리 기준 (검사 Tol · 분리 중 FixTol)</summary>
        static bool Overlap(Tri a, Tri b, float tol, out float area, out float sep)
        {
            area = 0f; sep = 0f;
            var an = new D3(a.N); var bn = new D3(b.N);
            if (Math.Abs(D3.Dot(an, bn)) < CosPar) return false;
            Basis(an, out var u, out var w);
            var o = new D3(a.A);
            D2 P(Vector3 p) { var d = new D3(p) - o; return new D2(D3.Dot(d, u), D3.Dot(d, w)); }
            var pa = new List<D2> { P(a.A), P(a.B), P(a.C) };
            var pb = new List<D2> { P(b.A), P(b.B), P(b.C) };
            if (Area(pa) < 0) pa.Reverse();
            if (Math.Abs(Area(pa)) < 1e-9 || Math.Abs(Area(pb)) < 1e-9) return false;
            var poly = Clip(pb, pa);
            if (poly.Count < 3) return false;
            double ar = Math.Abs(Area(poly));
            if (ar < MinArea) return false;
            double sp = 0, bd = D3.Dot(bn, new D3(b.A));
            foreach (var q in poly)
            {
                var p3 = o + q.x * u + q.y * w;
                sp = Math.Max(sp, Math.Abs(D3.Dot(bn, p3) - bd));
            }
            area = (float)ar; sep = (float)sp;
            return sp <= tol;
        }

        static bool SameDup(Tri a, Tri b)
        {
            if (a.Src != b.Src || a.Sub != b.Sub || !a.HasUv || !b.HasUv) return false;
            var av = new[] { a.A, a.B, a.C }; var au = new[] { a.UA, a.UB, a.UC };
            var bv = new[] { b.A, b.B, b.C }; var bu = new[] { b.UA, b.UB, b.UC };
            for (int i = 0; i < 3; i++)
            {
                int k = 0; float best = float.MaxValue;
                for (int j = 0; j < 3; j++) { float d = (bv[j] - av[i]).sqrMagnitude; if (d < best) { best = d; k = j; } }
                if (best > 1e-10f || (bu[k] - au[i]).sqrMagnitude > 1e-10f) return false;
            }
            return true;
        }

        /// <summary>깜빡이는 쌍인가 (판끼리·완전 중복은 아님)</summary>
        static bool Fights(Tri a, Tri b) => !(a.Sprite && b.Sprite) && !SameDup(a, b);

        struct Pair { public Tri A, B; public float Area, Sep; }

        static List<Pair> FindPairs(List<Tri> tris, HashSet<Tri> only = null, float tol = Tol)
        {
            var buckets = new Dictionary<(int, int, int), List<(float d, Tri t)>>();
            foreach (var t in tris)
            {
                var n = t.N;
                float ax = Mathf.Abs(n.x), ay = Mathf.Abs(n.y), az = Mathf.Abs(n.z);
                float big = ax >= ay && ax >= az ? n.x : ay >= az ? n.y : n.z;
                var c = big > 0f ? n : -n;
                var key = (Mathf.RoundToInt(c.x * 100f), Mathf.RoundToInt(c.y * 100f), Mathf.RoundToInt(c.z * 100f));
                if (!buckets.TryGetValue(key, out var l)) buckets[key] = l = new List<(float, Tri)>();
                l.Add((Vector3.Dot(c, t.A), t));
            }
            var pairs = new List<Pair>();
            foreach (var l in buckets.Values)
            {
                l.Sort((x, y) => x.d.CompareTo(y.d));
                for (int i = 0; i < l.Count; i++)
                {
                    var a = l[i].t;
                    for (int k = i + 1; k < l.Count; k++)
                    {
                        if (l[k].d - l[i].d > tol * 2f) break;
                        var b = l[k].t;
                        if (only != null && !only.Contains(a) && !only.Contains(b)) continue;
                        if (a.Max.x + tol < b.Min.x || a.Max.y + tol < b.Min.y || a.Max.z + tol < b.Min.z ||
                            b.Max.x + tol < a.Min.x || b.Max.y + tol < a.Min.y || b.Max.z + tol < a.Min.z) continue;
                        if (!Fights(a, b)) continue;
                        if (!Overlap(a, b, tol, out var area, out var sep)) continue;
                        pairs.Add(new Pair { A = a, B = b, Area = area, Sep = sep });
                    }
                }
            }
            return pairs;
        }

        static string Kind(Vector3 n) => n.y > 0.9f ? "바닥(윗면)" : n.y < -0.9f ? "천장(아랫면)" : "벽(옆면)";

        static List<Finding> Group(List<Pair> pairs)
        {
            var g = new Dictionary<(string, string, string), Finding>();
            foreach (var p in pairs)
            {
                string na = p.A.Root.name, nb = p.B.Root.name;
                if (string.CompareOrdinal(na, nb) > 0) (na, nb) = (nb, na);
                var key = (na, nb, Kind(p.A.N));
                g.TryGetValue(key, out var f);
                f.A = na; f.B = nb; f.Kind = key.Item3; f.Pairs++; f.Area += p.Area; f.Sep = Mathf.Max(f.Sep, p.Sep);
                g[key] = f;
            }
            return g.Values.OrderByDescending(f => f.Area).ToList();
        }

        // ------------------------------------------------------------------ 검사

        /// <summary>조립된 맵 루트에서 깜빡이는 면 목록</summary>
        public static List<Finding> Detect(GameObject root) => Group(FindPairs(Collect(root)));

        /// <summary>검사 결과를 Console 에 (겹침이 있으면 Error). 겹친 개체쌍 수를 돌려줌</summary>
        public static int Report(GameObject root, string label)
        {
            var found = Detect(root);
            if (found.Count == 0) { Debug.Log($"[GhostX] z-fighting 검사 {label}: 겹침 0"); return 0; }
            Debug.LogError($"[GhostX] z-fighting 검사 {label}: 겹친 개체쌍 {found.Count} — 깜빡임이 생기는 결함 (규칙: data/maps/README.md)\n" +
                           string.Join("\n", found.Take(60).Select(f => "  " + f)) + (found.Count > 60 ? $"\n  … 외 {found.Count - 60}" : ""));
            return found.Count;
        }

        [MenuItem("GhostX/Map/z-fighting 검사 (조립된 맵 전부)", priority = 20)]
        public static void CheckAllAssembled()
        {
            int bad = 0, maps = 0;
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { MapAssembler.MapRootPath }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (!Path.GetFileName(path).StartsWith("map_", StringComparison.Ordinal)) continue;
                var root = PrefabUtility.LoadPrefabContents(path);
                try { maps++; if (Report(root, Path.GetFileNameWithoutExtension(path)) > 0) bad++; }
                finally { PrefabUtility.UnloadPrefabContents(root); }
            }
            GxDialog.DisplayDialog("GhostX z-fighting 검사", bad == 0 ? $"조립된 맵 {maps}개: 겹침 없음" : $"조립된 맵 {maps}개 중 {bad}개에 겹침 — Console 의 빨간 목록 확인", "확인");
        }

        // ------------------------------------------------------------------ 분리

        public struct FixStats { public int Before, ObjMoved, TriMoved, After; }

        /// <summary>꺼진 개체 대각선 이동 후보 (축마다 Step × k = 3~30mm) — tools/maps/zfight_lint.py HIDDEN_STEPS 와 같음</summary>
        static readonly float[] HiddenSteps = { 1.5f, 2.5f, 3.5f, 5f, 7f, 9f, 12f, 15f };

        /// <summary>
        /// 조립 직후 루트에서 겹침을 없앤다. 삼각형 단위로 옮긴 메시는 assetDir 에 사본으로 저장하고 MeshFilter·MeshCollider 에 연결.
        /// late = 맨 뒤에 맞출 개체 (원작 투명도 0 → "Hidden" 아래 꺼진 개체, 퀘스트 연출이 켬 — 27-이벤트장면_트리거_연출.md §4).
        /// 보이는 개체 결과는 late 가 없을 때와 똑같고, late 개체만 옮김: 먼저 개체 통째로 대각선 몇 mm (보이는 개체의 같은 모델·같은 자리 사본이 많아
        /// 상자 면이 ±x·±z 로 맞서 보통 이동이 안 됨), 안 되면 보통 규칙. 판과 겹친 불투명 면은 판 뒤로 (판은 늘 불투명 면 앞).
        /// </summary>
        public static FixStats Fix(GameObject root, string assetDir, Func<GameObject, bool> late = null)
        {
            var st = new FixStats();
            var tris = Collect(root);
            st.Before = FindPairs(tris).Count;
            if (st.Before == 0) return st;
            // ZFIX 2 (2026-11-29): 분리 한 번 뒤 **실제 메시를 다시 모아** 검사하고, 남으면 그 상태에서 분리를 다시 (최대 FixPasses 번).
            // 한 번만 하면 메모리 속 삼각형(float 이동 누적)과 저장된 메시가 µm 단위로 달라, 크기 1.4e-4 로 납작한 927 iz_stair_01(윗면 · 아랫면 간격 µm)
            // · 10150926 ix_leftup_01 자기 쌍(1.2cm²)이 Unity 에서만 남았음. zfight_lint.fix_passes 와 같음 (Python 은 1번째에 0 이라 결과 그대로)
            var movedObjAll = new HashSet<int>();
            int triMoved = 0;
            for (int pass = 1; ; pass++)
            {
                var (mo, mt) = FixPass(tris, assetDir, late);
                movedObjAll.UnionWith(mo);
                triMoved += mt;
                tris = Collect(root);
                var left = FindPairs(tris);
                st.After = left.Count;
                if (st.After == 0 || pass >= FixPasses) break;
                Debug.Log($"[GhostX] {root.name}: z-fighting 분리 {pass}번째 뒤 실제 메시에 겹친 삼각형쌍 {st.After} 남음 → 다시 분리 ({pass + 1}/{FixPasses})\n" +
                          string.Join("\n", Group(left).Take(10).Select(f => "  " + f)));
            }
            st.ObjMoved = movedObjAll.Count;
            st.TriMoved = triMoved;
            return st;
        }

        /// <summary>분리 한 번 (개체 순서대로 확정). 옮긴 개체 번호 · 옮긴 삼각형 수를 돌려주고, 옮긴 삼각형은 메시 사본으로 저장</summary>
        static (HashSet<int> movedObj, int movedTri) FixPass(List<Tri> tris, string assetDir, Func<GameObject, bool> late)
        {
            var byObj = tris.GroupBy(t => t.Obj).ToDictionary(g => g.Key, g => g.ToList());
            bool IsLate(int o) => late != null && late(byObj[o][0].Root);
            var solids = byObj.Keys.Where(o => !byObj[o][0].Sprite && !IsLate(o)).OrderBy(o => o).ToList();
            var sprites = byObj.Keys.Where(o => byObj[o][0].Sprite && !IsLate(o)).OrderBy(o => o).ToList();
            var lateList = byObj.Keys.Where(o => !byObj[o][0].Sprite && IsLate(o)).OrderBy(o => o)
                .Concat(byObj.Keys.Where(o => byObj[o][0].Sprite && IsLate(o)).OrderBy(o => o)).ToList();
            var done = new HashSet<int>();
            var movedObj = new HashSet<int>();
            var movedTri = new HashSet<Tri>();

            List<(Tri mine, Tri other, Vector3 n)> FightsFor(int j)
            {
                var mine = byObj[j];
                var lo = mine[0].Min; var hi = mine[0].Max;
                foreach (var t in mine) { lo = Vector3.Min(lo, t.Min); hi = Vector3.Max(hi, t.Max); }
                lo -= Vector3.one * FixTol; hi += Vector3.one * FixTol;
                var sub = new List<Tri>(mine);
                foreach (var o in done)
                    foreach (var t in byObj[o])
                        if (t.Max.x >= lo.x && t.Max.y >= lo.y && t.Max.z >= lo.z && t.Min.x <= hi.x && t.Min.y <= hi.y && t.Min.z <= hi.z) sub.Add(t);
                var res = new List<(Tri, Tri, Vector3)>();
                foreach (var p in FindPairs(sub, new HashSet<Tri>(mine), FixTol))   // 분리는 FixTol (공통 규칙 블록)
                {
                    var a = p.A; var b = p.B;
                    if (a.Obj == j && b.Obj == j)
                    {
                        bool bLater = b.Sub > a.Sub || (b.Sub == a.Sub && b.Index > a.Index);
                        var late = bLater ? b : a; var early = bLater ? a : b;
                        res.Add((late, early, late.N));
                        continue;
                    }
                    var mj = a.Obj == j ? a : b; var other = a.Obj == j ? b : a;
                    // 판은 늘 불투명 면 앞: 판을 맞출 땐 상대 면 쪽으로 앞, 불투명(late — 판보다 뒤에 맞춤)이 판과 겹치면 자기 면을 판 뒤로
                    res.Add((mj, other, mj.Sprite ? other.N : other.Sprite ? -mj.N : mj.N));
                }
                return res;
            }

            bool HiddenDiag(int j)
            {
                var objRoot = byObj[j][0].Root.transform;
                // 실패한 후보는 원래 값으로 **정확히** 되돌림 (ZFIX 2: +d · −d 를 64번 하면 float 반올림이 쌓여 납작한 메시의 µm 간격이 흐트러짐)
                var mine = byObj[j];
                var saved = mine.Select(t => (t.A, t.B, t.C, t.Min, t.Max)).ToArray();
                var pos0 = objRoot.position;
                foreach (var k in HiddenSteps)
                    for (int sy = 1; sy >= -1; sy -= 2)
                        for (int sx = 1; sx >= -1; sx -= 2)
                            for (int sz = 1; sz >= -1; sz -= 2)
                            {
                                var d = new Vector3(sx, sy, sz) * (Step * k);
                                foreach (var t in mine) t.Shift(d);
                                objRoot.position = pos0 + d;
                                if (FightsFor(j).Count == 0) return true;
                                for (int i = 0; i < mine.Count; i++) (mine[i].A, mine[i].B, mine[i].C, mine[i].Min, mine[i].Max) = saved[i];
                                objRoot.position = pos0;
                            }
                return false;
            }

            foreach (var j in solids.Concat(sprites).Concat(lateList))
            {
                if (IsLate(j) && FightsFor(j).Count > 0 && HiddenDiag(j)) { movedObj.Add(j); done.Add(j); continue; }
                for (int attempt = 0; attempt < FixAttempts; attempt++)   // C4 11-29: 6 → 12 (zfight_lint.py 와 같음, 927 계단)
                {
                    var fs = FightsFor(j);
                    if (fs.Count == 0) break;
                    if (attempt == 0)
                    {
                        var groups = new List<(Vector3 n, float d)>();
                        foreach (var (mj, other, n) in fs)
                        {
                            if (other.Obj == j) continue;
                            float d = Step - Vector3.Dot(n, mj.A - other.A);
                            int gi = groups.FindIndex(g => Vector3.Dot(g.n, n) > 0.999f);
                            if (gi >= 0) groups[gi] = (groups[gi].n, Mathf.Max(groups[gi].d, d)); else groups.Add((n, d));
                        }
                        bool conflict = groups.Any(g1 => groups.Any(g2 => Vector3.Dot(g1.n, g2.n) < -0.999f));
                        var shift = Vector3.zero;
                        foreach (var g in groups) shift += g.n * Mathf.Max(g.d, 0f);
                        if (groups.Count > 0 && !conflict && shift.sqrMagnitude > 0f && shift.magnitude <= MaxObjShift)
                        {
                            foreach (var t in byObj[j]) t.Shift(shift);
                            byObj[j][0].Root.transform.position += shift;
                            movedObj.Add(j);
                            continue;
                        }
                    }
                    foreach (var (mj, other, n) in fs.OrderBy(f => f.mine.Sub).ThenBy(f => f.mine.Index))
                    {
                        float dist = Vector3.Dot(n, mj.A - other.A);
                        float d = Step - dist;
                        if (d > 0f && Mathf.Abs(dist) <= Tol * 1.5f)
                        {
                            mj.Shift(n * d); mj.Moved += n * d; movedTri.Add(mj);
                        }
                        else if (other.Obj == mj.Obj)
                        {
                            // C4 2026-11-29: 같은 개체 안 살짝 기운 두 평면(927 iz_stair_01) — 꼭짓점 거리 > 1.5mm 여도 겹친 곳 ≤ 1mm → 나중 삼각형을 Step (zfight_lint.py 와 같음)
                            mj.Shift(n * Step); mj.Moved += n * Step; movedTri.Add(mj);
                        }
                    }
                }
                // C3 2026-11-29: 판이 2mm 안쪽으로 쌓인 여러 면 사이에서 6번 안에 못 빠져나오면(map_152 그림자 판) 꺼진 개체와 같은 대각선 통째 이동 — zfight_lint.py 와 같음
                if (byObj[j][0].Sprite && FightsFor(j).Count > 0 && HiddenDiag(j)) movedObj.Add(j);
                done.Add(j);
            }
            if (movedTri.Count > 0) WriteMeshCopies(movedTri, assetDir);
            return (movedObj, movedTri.Count);
        }

        /// <summary>삼각형 단위로 옮긴 메시: 그 삼각형의 정점을 따로 떼어(이웃 삼각형은 그대로) 옮긴 사본을 만든다</summary>
        static void WriteMeshCopies(HashSet<Tri> moved, string assetDir)
        {
            EnsureFolder(assetDir);
            foreach (var bySrc in moved.GroupBy(t => t.Src))
            {
                var mf = bySrc.Key as MeshFilter;
                var smr = bySrc.Key as SkinnedMeshRenderer;
                var src = mf != null ? mf.sharedMesh : smr != null ? smr.sharedMesh : null;
                if (src == null)
                {
                    Debug.LogError($"[GhostX] z-fighting: {bySrc.Key.name} 메시가 없어 삼각형 {bySrc.Count()}개를 옮기지 못함 — 겹침이 남음");
                    continue;
                }
                // 스킨 메시(ZFIX 2026-11-29): 월드 이동량을 정점마다 스킨 행렬의 역으로 bindpose 공간 이동량으로 (뼈 · 가중치 그대로 → 쉬는 자세에서 정확히 그만큼)
                Matrix4x4[] skin = null;
                if (smr != null) SkinWorld(smr, out _, out _, out skin);
                var mesh = Object.Instantiate(src);
                mesh.name = src.name + "_zfix";
                var verts = new List<Vector3>(); mesh.GetVertices(verts);
                var norms = new List<Vector3>(); mesh.GetNormals(norms);
                var tans = new List<Vector4>(); mesh.GetTangents(tans);
                var cols = new List<Color>(); mesh.GetColors(cols);
                var uvs = new List<List<Vector4>>();
                for (int ch = 0; ch < 8; ch++) { var u = new List<Vector4>(); mesh.GetUVs(ch, u); uvs.Add(u); }
                var bws = new List<BoneWeight>(smr != null ? src.boneWeights : new BoneWeight[0]);
                var subs = new List<int[]>();
                for (int s = 0; s < mesh.subMeshCount; s++) subs.Add(mesh.GetTriangles(s));
                foreach (var t in bySrc)
                {
                    var local = mf != null ? mf.transform.InverseTransformVector(t.Moved) : Vector3.zero;
                    var tri = subs[t.Sub];
                    for (int c = 0; c < 3; c++)
                    {
                        int old = tri[t.Index * 3 + c];
                        int before = verts.Count;   // 정점마다 붙은 값(법선·UV …)은 정점 수와 같은 길이일 때만 함께 늘림
                        if (skin != null) local = skin[old].inverse.MultiplyVector(t.Moved);
                        verts.Add(verts[old] + local);
                        if (norms.Count == before) norms.Add(norms[old]);
                        if (tans.Count == before) tans.Add(tans[old]);
                        if (cols.Count == before) cols.Add(cols[old]);
                        if (bws.Count == before) bws.Add(bws[old]);
                        foreach (var u in uvs) if (u.Count == before) u.Add(u[old]);
                        tri[t.Index * 3 + c] = before;
                    }
                }
                if (verts.Count > 65535) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                mesh.SetVertices(verts);
                if (norms.Count == verts.Count) mesh.SetNormals(norms);
                if (tans.Count == verts.Count) mesh.SetTangents(tans);
                if (cols.Count == verts.Count) mesh.SetColors(cols);
                if (smr != null && bws.Count == verts.Count) mesh.boneWeights = bws.ToArray();
                for (int ch = 0; ch < 8; ch++) if (uvs[ch].Count == verts.Count) mesh.SetUVs(ch, uvs[ch]);
                for (int s = 0; s < subs.Count; s++) mesh.SetTriangles(subs[s], s, false);
                mesh.RecalculateBounds();

                var holder = (Component)mf ?? smr;
                var path = $"{assetDir}/{bySrc.First().Root.name}__{Sanitize(holder.name)}.asset";
                if (AssetDatabase.LoadAssetAtPath<Mesh>(path) != null) AssetDatabase.DeleteAsset(path);
                AssetDatabase.CreateAsset(mesh, path);
                if (mf != null)
                {
                    mf.sharedMesh = mesh;
                    var mc = mf.GetComponent<MeshCollider>();
                    if (mc != null) mc.sharedMesh = mesh;   // 바닥 콜라이더 = 보이는 면
                }
                else
                {
                    smr.sharedMesh = mesh;
                    if (bws.Count != verts.Count)
                        Debug.LogError($"[GhostX] z-fighting: {smr.name} 스킨 가중치 {bws.Count} ≠ 정점 {verts.Count} — 옮긴 삼각형이 뼈를 못 따라감");
                }
            }
        }

        static string Sanitize(string s)
        {
            foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s;
        }

        static void EnsureFolder(string path)
        {
            var parts = path.Split('/');
            var cur = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                var next = cur + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(cur, parts[i]);
                cur = next;
            }
        }
    }
}
