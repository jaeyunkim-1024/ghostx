using System;
using System.Collections.Generic;
using GhostX.Shared.Rules;
using UnityEngine;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 처치 녹색 구슬 = 요괴병기 경험치 (원작 그대로 움직임·시간·크기·그림, 그리는 품질은 프로젝트 렌더 기준).
    /// 근거 01.Rebuild/03.원작_동작_분석/16-요괴병기_경험치_레벨.md (중국판 hmzy.exe 0x447980·0x447f00·0x448160·0x448d60·0x449290)
    ///  - 나누기: WeaponExpRules.Split (0x447980) — 덩어리마다 구슬 1개
    ///  - 구슬 = 머리 1 + 꼬리 8 (0x447f00 9개, 0x449290 꼬리는 앞 입자 0.07 m 뒤를 따라감), 크기 (1 − i/8) × 0.3 / 0.6
    ///  - ① 나선 (상태 2): 출발점 = 몬스터 자리(없으면 내 자리). 시간 = 작은 구슬 1.00~1.99초 · 큰 구슬 1.00~2.99초 (rand),
    ///       각도 = u × 1080° (3바퀴), 반지름 = u × r (r 0.30~0.59), 높이 = u² × h (h 1.50~1.99) — u = 지난 시간 / 시간 (0x448203)
    ///  - ② 귀환 (상태 3): 0.9초. 매 프레임 목표 = 캐릭터 기준 (0, 1.2, 0.01~0.5) — 위치 += (목표 − 위치) × u. 0.25 m 안이면 도착 (0x448762)
    ///  - 그림: 초록 = soul4 + soul2, 빨강(큰 몫) = soul3 + soul1, 시트 4×4 의 첫 칸, 가산 (0x448d60 렌더 상태 SRCALPHA·ONE)
    ///  - 도착: ui_eft_13 (매 구슬), 경험치 더함 → 레벨이 넘어가면 레벨업 연출 (OnLevelUp)
    /// </summary>
    public sealed class WeaponExpFx
    {
        const int Trail = 8;
        const float TrailGap = 0.07f;
        const float HomeSeconds = 0.9f;
        const float ArriveDist = 0.25f;
        const float HomeHeight = 1.2f;

        sealed class Orb
        {
            public Batch B;
            public int Amount;
            public bool Red;
            public float Size;
            public int State = 2;          // 2 나선 → 3 귀환
            public float T, Dur;
            public Vector3 Origin, Pos;
            public float Radius, Rise, Phase;
            public readonly Vector3[] Tail = new Vector3[Trail];
            public bool TailInit;
            public Transform[] Quads;      // (머리+꼬리 9) × 두 겹
        }

        /// <summary>서버 S2C_WeaponExp 하나 = 처치 하나</summary>
        public sealed class Batch
        {
            public GhostX.Shared.Net.S2C_WeaponExp Msg;
            public int Left;
        }

        readonly Transform _root;
        readonly List<Orb> _orbs = new List<Orb>();
        static Material s_green1, s_green2, s_red1, s_red2;
        static Mesh s_quad;
        static bool s_failed;
        static readonly int FxColor = Shader.PropertyToID("_FxColor");
        static readonly int BaseMapST = Shader.PropertyToID("_BaseMap_ST");

        /// <summary>구슬 하나 도착 (몫, 묶음)</summary>
        public Action<Batch, int> OnArrive;
        /// <summary>묶음의 마지막 구슬 도착 — 서버 최종 값으로 맞춤</summary>
        public Action<Batch> OnBatchDone;

        public WeaponExpFx(Transform worldRoot)
        {
            _root = new GameObject("WeaponExpOrbs").transform;
            _root.SetParent(worldRoot, false);
        }

        public bool Busy => _orbs.Count > 0;

        /// <summary>구슬 띄우기. from = 출발점(몬스터 발밑 또는 내 자리), remain = 받기 전 이번 레벨 남은 양 (원작 0x484e00)</summary>
        public Batch Spawn(GhostX.Shared.Net.S2C_WeaponExp msg, Vector3 from)
        {
            long remain = msg.FromNeed > 0 ? Math.Max(0, msg.FromNeed - msg.FromExp) : 0;
            var parts = WeaponExpRules.Split(msg.Amount, remain);
            var b = new Batch { Msg = msg, Left = parts.Count };
            if (!EnsureMaterials()) { b.Left = 0; return b; }
            foreach (var p in parts)
            {
                var o = new Orb
                {
                    B = b, Amount = p.Amount, Red = p.Red, Size = p.Size,
                    Origin = from, Pos = from,
                    // 원작 rand: 나선 시간 (rand%100+100)/100 또는 (rand%200+100)/100 초, 반지름 (rand%30+30)/100, 높이 rand%50/100 + 1.5
                    Dur = p.Big ? UnityEngine.Random.Range(100, 300) / 100f : UnityEngine.Random.Range(100, 200) / 100f,
                    Radius = UnityEngine.Random.Range(30, 60) / 100f,
                    Rise = UnityEngine.Random.Range(0, 50) / 100f + 1.5f,
                };
                o.Quads = MakeQuads(o);
                _orbs.Add(o);
            }
            if (parts.Count == 0) OnBatchDone?.Invoke(b);
            return b;
        }

        Transform[] MakeQuads(Orb o)
        {
            var q = new Transform[(Trail + 1) * 2];
            for (int i = 0; i <= Trail; i++)
                for (int layer = 0; layer < 2; layer++)
                {
                    var go = new GameObject("soul");
                    go.transform.SetParent(_root, false);
                    go.AddComponent<MeshFilter>().sharedMesh = s_quad;
                    var mr = go.AddComponent<MeshRenderer>();
                    // 원작 그리는 순서: 초록 soul4 → soul2, 빨강 soul3 → soul1
                    mr.sharedMaterial = o.Red ? (layer == 0 ? s_red1 : s_red2) : (layer == 0 ? s_green1 : s_green2);
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                    GhostX.Client.View.WorldDrawOrder.Apply(mr, GhostX.Client.View.WorldDrawOrder.Effect);   // 맵 판에 덮이지 않게 (원작 순서 맵 → 이펙트)
                    float s = (1f - i / 8f) * o.Size;
                    go.transform.localScale = new Vector3(s, s, 1f);
                    go.transform.position = o.Pos;
                    q[i * 2 + layer] = go.transform;
                }
            return q;
        }

        /// <summary>매 프레임. me = 내 캐릭터 (귀환 목표 기준), cam = 빌보드 카메라</summary>
        public void Tick(float dt, Transform me, Camera cam)
        {
            for (int k = _orbs.Count - 1; k >= 0; k--)
            {
                var o = _orbs[k];
                bool arrived = false;
                if (o.T < o.Dur) o.T = Mathf.Min(o.Dur, o.T + dt);
                float u = o.Dur > 0f ? o.T / o.Dur : 1f;
                if (o.State == 2)
                {
                    float a = u * 1080f * Mathf.Deg2Rad + o.Phase;
                    o.Pos = o.Origin + new Vector3(Mathf.Cos(a) * u * o.Radius, u * u * o.Rise, Mathf.Sin(a) * u * o.Radius);
                    if (u >= 1f) { o.State = 3; o.T = 0f; o.Dur = HomeSeconds; }
                }
                else
                {
                    if (me == null) arrived = true;
                    else
                    {
                        var target = me.TransformPoint(new Vector3(0f, HomeHeight, UnityEngine.Random.Range(1, 51) / 100f));
                        o.Pos += (target - o.Pos) * u;
                        if ((target - o.Pos).magnitude <= ArriveDist) arrived = true;
                    }
                }
                // 꼬리: 앞 입자 0.07 m 뒤 (0x449290)
                var lead = o.Pos;
                for (int i = 0; i < Trail; i++)
                {
                    if (!o.TailInit) o.Tail[i] = lead;
                    else
                    {
                        var d = lead - o.Tail[i];
                        float len = d.magnitude;
                        if (len > 1e-5f) o.Tail[i] += d * ((len - TrailGap) / len);
                    }
                    lead = o.Tail[i];
                }
                o.TailInit = true;
                Draw(o, cam);
                if (arrived)
                {
                    foreach (var t in o.Quads) if (t != null) UnityEngine.Object.Destroy(t.gameObject);
                    _orbs.RemoveAt(k);
                    GhostX.Client.Audio.GxAudio.Play("ui_eft_13");   // 원작 0x448c9c (매 구슬)
                    OnArrive?.Invoke(o.B, o.Amount);
                    if (--o.B.Left == 0) OnBatchDone?.Invoke(o.B);
                }
            }
        }

        static void Draw(Orb o, Camera cam)
        {
            var rot = cam != null ? cam.transform.rotation : Quaternion.identity;
            for (int i = 0; i <= Trail; i++)
            {
                var p = i == 0 ? o.Pos : o.Tail[i - 1];
                for (int layer = 0; layer < 2; layer++)
                {
                    var t = o.Quads[i * 2 + layer];
                    t.position = p;
                    t.rotation = rot;
                }
            }
        }

        /// <summary>맵을 떠날 때 등: 남은 구슬을 바로 도착 처리하지 않고 지움 (값은 서버 값으로 맞춤 — 호출한 쪽)</summary>
        public void Clear()
        {
            foreach (var o in _orbs) foreach (var t in o.Quads) if (t != null) UnityEngine.Object.Destroy(t.gameObject);
            _orbs.Clear();
        }

        // ------------------------------------------------------------------ 재질

        static bool EnsureMaterials()
        {
            if (s_green1 != null) return true;
            if (s_failed) return false;
            var shader = Resources.Load<Shader>("GX_FxAdditiveGamma");
            if (shader == null) shader = Shader.Find("GhostX/FxAdditiveGamma");
            var t1 = GhostX.Client.UI.Hud.HudArt.Tex("soul1");
            var t2 = GhostX.Client.UI.Hud.HudArt.Tex("soul2");
            var t3 = GhostX.Client.UI.Hud.HudArt.Tex("soul3");
            var t4 = GhostX.Client.UI.Hud.HudArt.Tex("soul4");
            if (shader == null || t1 == null || t2 == null || t3 == null || t4 == null)
            {
                s_failed = true;
                Debug.LogError("[GhostX] 요괴병기 경험치 구슬을 못 그림: " + (shader == null ? "셰이더 GX_FxAdditiveGamma 없음" : "원작 그림 soul1~4 없음 → python -I tools/ui/import_hud_assets.py"));
                return false;
            }
            s_quad = Quad();
            s_green1 = Mat(shader, t4); s_green2 = Mat(shader, t2);
            s_red1 = Mat(shader, t3); s_red2 = Mat(shader, t1);
            return true;
        }

        static Material Mat(Shader sh, Texture2D tex)
        {
            var m = new Material(sh) { name = "WeaponExpOrb " + tex.name };
            m.SetTexture("_BaseMap", tex);
            // 원작: 시트 4×4 의 첫 칸만 씀 (+0x54 칸 번호는 0 에서 안 바뀜). 감마 색 흰색·알파 1 (원작 정점 색 없음)
            m.SetVector(BaseMapST, new Vector4(0.25f, 0.25f, 0f, 0.75f));
            m.SetVector(FxColor, new Vector4(1f, 1f, 1f, 1f));
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent + 20;
            return m;
        }

        static Mesh Quad()
        {
            var m = new Mesh { name = "WeaponExpOrbQuad" };
            m.vertices = new[] { new Vector3(-0.5f, -0.5f, 0), new Vector3(0.5f, -0.5f, 0), new Vector3(-0.5f, 0.5f, 0), new Vector3(0.5f, 0.5f, 0) };
            m.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) };
            m.triangles = new[] { 0, 2, 1, 2, 3, 1 };
            m.RecalculateBounds();
            return m;
        }
    }
}
