using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace GhostX.Client.View.Fx
{
    /// <summary>
    /// 원작 이펙트 스크립트를 그대로 읽어 재생 (raw/effect 의 *.pps = EffectActor schedule, *.ppi = ParticleParent).
    /// 무엇을·언제·어디에(구성·시간·위치·움직임·색·크기·알파 곡선)는 원작 값 그대로.
    /// 그리는 방식 = GX_FxAdditiveGamma 셰이더: 원작 D3D9 감마 공간 SrcAlpha·One 가산을 Linear 프로젝트에서 재현 (원작 채도·명암),
    /// 텍스처는 밉맵·트라이리니어·이방성·고품질 압축 (렌더 기준 v2 "선명도만 올림, 색은 원본 그대로").
    /// 파일은 Editor/OriginalFxImporter 가 Resources/GhostXFx 로 반입 (원작 에셋, gitignore). 이름은 모두 소문자.
    ///
    /// 해석 (확인: map_mark_2.ppi·gx_arm.pps 를 영상과 대조 / 추정 표시):
    /// - pps: life_time 전체 길이, key_info "ppi" "finite" 시작초 x y z (오프셋)
    /// - ppi: emit_interval 마다 1개, life_time 동안 방출 (init_particles 는 시작에 한꺼번에), population_limit 상한,
    ///   particle_lifetime 최소~최대, position xyz + 무작위 범위 ±, direction 회전(65536 = 360°) + 무작위,
    ///   velocity_dir 속도(m/s) + velocity_scalar_range 만큼 크기 무작위(추정), angular_velocity_graph y = 초당 회전(65536 = 1바퀴),
    ///   color/scale/alpha_graph "중간키 위치 v0 v1 v2" = 수명 0 → 중간키 → 1 사이 직선 보간 (추정: 형식),
    ///   scale_range 최소~최대 = 기본 크기(m), dress "sprite…"(앞 6글자 비교 — sprite_fire 등 포함, IsSprite) = 1m 사각판 / "cylinder_31" = 원작 원통(반지름 0.25, 높이 0.25 아래로),
    ///   billboarding xyz = 카메라를 봄, no = direction 회전 그대로. blending_add = 가산.
    /// - 원작 좌표 (x, y, z) → 게임 (−x, y, −z) (data/maps/README.md)
    /// </summary>
    public sealed class OriginalFx : MonoBehaviour
    {
        const string Dir = "GhostXFx/";

        // ------------------------------------------------------------------ 정의
        public sealed class Graph
        {
            public float Mid = 0.5f;
            public Vector3 A, B, C;
            public Vector3 Eval(float t)
            {
                t = Mathf.Clamp01(t);
                if (Mid <= 0f) return Vector3.Lerp(B, C, t);
                if (Mid >= 1f) return Vector3.Lerp(A, B, t);
                return t < Mid ? Vector3.Lerp(A, B, t / Mid) : Vector3.Lerp(B, C, (t - Mid) / (1f - Mid));
            }
        }

        public sealed class Emitter
        {
            public string Name;
            public float EmitInterval = 0.1f, LifeTime = 1f, PLifeMin = 1f, PLifeMax = 1f;
            public int InitParticles = 1, PopulationLimit = 10;
            public Vector3 Position, PositionRange;
            public Vector3 Direction, DirectionRange;   // 도 단위
            public float VelocityScalarRange;
            public Vector3 VelocityDir;
            public float SpinYPerSec;                    // 도/초 (angular_velocity_graph 의 y, 가운데 값)
            public Vector3 Accel;
            public bool Additive = true;
            public Graph Color = new Graph { A = Vector3.one * 255, B = Vector3.one * 255, C = Vector3.one * 255 };
            public Graph Scale = new Graph { A = Vector3.one, B = Vector3.one, C = Vector3.one };
            public Graph Alpha = new Graph { A = Vector3.one * 255, B = Vector3.one * 255, C = Vector3.one * 255 };
            public string Image, Dress = "sprite";
            public bool Billboard;
            /// <summary>texture_partition 열·행 + texture_animation 켜짐·칸 시간 (원작 그림 시트 애니, 예 eff_mobcomposition_02_01 lightning02 3×2 0.02초)</summary>
            public int TileX = 1, TileY = 1;
            public bool TileAnim;
            public float TileSec = 0.02f;
            /// <summary>
            /// texture_partialusing 1 = 그림 시트에서 입자마다 칸 하나를 무작위로 (애니가 아닐 때). 예 atkd_5_4 의 atkd_2·atkd_2_2 는
            /// 2×2 시트에 금색·보라 별이 섞여 있고, 원작 영상 xcsyicgiPtw 3:10.8(흰·금) · 3:09.6(보라·파랑) 처럼 타마다 색이 다름 (추정: 칸 고르는 규칙)
            /// </summary>
            public bool PartialUse;
            public float ScaleMin = 1f, ScaleMax = 1f;
        }

        public sealed class Key { public string Ppi; public float Start; public Vector3 Offset; }
        public sealed class Actor { public string Name; public float LifeTime; public readonly List<Key> Keys = new List<Key>(); }

        static readonly Dictionary<string, Actor> s_actors = new Dictionary<string, Actor>();
        static readonly Dictionary<string, Emitter> s_emitters = new Dictionary<string, Emitter>();
        static readonly Dictionary<string, Material> s_mats = new Dictionary<string, Material>();
        static Mesh s_quad, s_cyl;
        static readonly HashSet<string> s_warned = new HashSet<string>();

        static float F(string s) => float.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);

        static string[] Lines(string resName)
        {
            var ta = Resources.Load<TextAsset>(Dir + resName.ToLowerInvariant());
            if (ta == null)
            {
                if (s_warned.Add(resName)) Debug.LogError($"[GhostX] 원작 이펙트 {resName} 없음 (그 이펙트는 안 보임) → 메뉴 GhostX/Client/원작 이펙트 반입");
                return null;
            }
            return ta.text.Replace("\r", "").Split('\n');
        }

        static List<string> Tok(string line)
        {
            var r = new List<string>();
            int i = 0;
            while (i < line.Length)
            {
                char c = line[i];
                if (char.IsWhiteSpace(c)) { i++; continue; }
                if (c == '"') { int j = line.IndexOf('"', i + 1); if (j < 0) j = line.Length; r.Add(line.Substring(i + 1, j - i - 1)); i = j + 1; continue; }
                int k = i; while (k < line.Length && !char.IsWhiteSpace(line[k])) k++;
                r.Add(line.Substring(i, k - i)); i = k;
            }
            return r;
        }

        public static Actor LoadActor(string name)
        {
            name = name.ToLowerInvariant();
            if (s_actors.TryGetValue(name, out var a)) return a;
            var lines = Lines(name + ".pps");
            if (lines == null) { s_actors[name] = null; return null; }
            a = new Actor { Name = name };
            foreach (var raw in lines)
            {
                var t = Tok(raw);
                if (t.Count == 0 || t[0].StartsWith(";")) continue;
                if (t[0] == "life_time" && t.Count > 1) a.LifeTime = F(t[1]);
                else if (t[0] == "key_info" && t.Count >= 7)
                    a.Keys.Add(new Key { Ppi = t[1].ToLowerInvariant(), Start = F(t[3]), Offset = ToGame(new Vector3(F(t[4]), F(t[5]), F(t[6]))) });
            }
            s_actors[name] = a;
            return a;
        }

        static Vector3 ToGame(Vector3 v) => new Vector3(-v.x, v.y, -v.z);
        static Vector3 V(List<string> t, int i) => new Vector3(F(t[i]), F(t[i + 1]), F(t[i + 2]));
        static float Deg(string units) => F(units) * 360f / 65536f;

        static Graph G(List<string> t)
        {
            // "name mid a0 a1 a2  b0 b1 b2  c0 c1 c2"
            var g = new Graph { Mid = F(t[1]) };
            if (t.Count >= 11) { g.A = V(t, 2); g.B = V(t, 5); g.C = V(t, 8); }
            else if (t.Count >= 5) { g.A = Vector3.one * F(t[2]); g.B = Vector3.one * F(t[3]); g.C = Vector3.one * F(t[4]); }
            return g;
        }

        public static Emitter LoadEmitter(string name)
        {
            name = name.ToLowerInvariant();
            if (s_emitters.TryGetValue(name, out var e)) return e;
            var lines = Lines(name + ".ppi");
            if (lines == null) { s_emitters[name] = null; return null; }
            e = new Emitter { Name = name };
            foreach (var raw in lines)
            {
                var t = Tok(raw);
                if (t.Count == 0 || t[0].StartsWith(";")) continue;
                try
                {
                    switch (t[0])
                    {
                        case "emit_interval": e.EmitInterval = F(t[1]); break;
                        case "life_time": e.LifeTime = F(t[1]); break;
                        case "particle_lifetime": e.PLifeMin = F(t[1]); e.PLifeMax = t.Count > 2 ? F(t[2]) : e.PLifeMin; break;
                        case "init_particles": e.InitParticles = (int)F(t[1]); break;
                        case "population_limit": e.PopulationLimit = Mathf.Max(1, (int)F(t[1])); break;
                        case "position": e.Position = ToGame(V(t, 1)); e.PositionRange = t.Count >= 7 ? V(t, 4) : Vector3.zero; break;
                        // 회전도 위치와 같은 좌표 변환: 원작 → 게임 = Y축 180° 회전 C 이므로 회전 R 은 C·R·C⁻¹ = x·z 축 각도 부호만 바뀜 (y 그대로).
                        // 메시(glb→glTFast)도 같은 C 로 바뀌어 있어 이렇게 해야 원작과 같은 방향 (2026-11-27 — 예전엔 부호를 안 바꿔 x·z 기울기가 반대였음)
                        case "direction": e.Direction = new Vector3(-Deg(t[1]), Deg(t[2]), -Deg(t[3])); e.DirectionRange = t.Count >= 7 ? new Vector3(Deg(t[4]), Deg(t[5]), Deg(t[6])) : Vector3.zero; break;
                        case "velocity_scalar_range": e.VelocityScalarRange = F(t[1]); break;
                        case "velocity_dir": e.VelocityDir = ToGame(V(t, 1)); break;
                        case "angular_velocity_graph": e.SpinYPerSec = t.Count >= 6 ? Deg(t[6]) : 0f; break;   // 가운데 키의 y
                        case "acceleration_static": e.Accel = ToGame(V(t, 1)); break;
                        case "blending_add": e.Additive = true; break;
                        case "color_graph": e.Color = G(t); break;
                        case "scale_graph": e.Scale = G(t); break;
                        case "alpha_graph": e.Alpha = G(t); break;
                        case "dress_image": e.Image = System.IO.Path.GetFileNameWithoutExtension(t[1]).ToLowerInvariant(); break;
                        case "dress": e.Dress = t[1].ToLowerInvariant(); break;
                        case "billboarding": e.Billboard = t[1] != "no"; break;
                        case "scale_range": e.ScaleMin = F(t[1]); e.ScaleMax = t.Count > 2 ? F(t[2]) : e.ScaleMin; break;
                        case "texture_partition": e.TileX = Mathf.Max(1, (int)F(t[1])); e.TileY = Mathf.Max(1, (int)F(t[2])); break;
                        case "texture_animation": e.TileAnim = F(t[1]) != 0f; e.TileSec = t.Count > 2 ? Mathf.Max(0.001f, F(t[2])) : e.TileSec; break;
                        case "texture_partialusing": e.PartialUse = F(t[1]) != 0f; break;
                    }
                }
                catch (Exception) { /* 모르는 형식 줄은 건너뜀 */ }
            }
            s_emitters[name] = e;
            return e;
        }

        // ------------------------------------------------------------------ 재생
        /// <summary>원작 이펙트(pps 이름, 확장자 없이)를 follow 위치에서 재생. 방출 위치는 매번 follow 를 따라감 (emit local),
        /// 나온 입자는 제자리 (proc global). follow 가 없어지면 그 자리에서 마저 재생</summary>
        public static OriginalFx Play(string pps, Transform follow, Vector3 offset = default)
        {
            var actor = LoadActor(pps);
            if (actor == null) return null;   // 스크립트 없음 Error 는 Lines 가 이름별 1회
            if (actor.Keys.Count == 0)
            {
                if (s_warned.Add("nokey|" + actor.Name)) Debug.LogError($"[GhostX] 원작 이펙트 {actor.Name} 에 key_info 가 하나도 없음 → 그 이펙트는 안 보임 (pps 내용 확인)");
                return null;
            }
            var go = new GameObject("Fx " + actor.Name);
            var fx = go.AddComponent<OriginalFx>();
            fx._actor = actor;
            fx._follow = follow;
            fx._offset = offset;
            fx._origin = (follow != null ? follow.position : Vector3.zero) + offset + Vector3.up * GroundClear;
            go.transform.position = fx._origin;
            foreach (var k in actor.Keys)
            {
                var em = LoadEmitter(k.Ppi);
                if (em != null) fx._runs.Add(new Run { E = em, Key = k });
            }
            return fx;
        }

        sealed class Run
        {
            public Emitter E; public Key Key;
            public float NextEmit; public bool Started;
            public readonly List<P> Alive = new List<P>();
        }

        sealed class P
        {
            public Transform T; public MeshRenderer R; public float Age, Life, Base, Spin; public int Cell;
            public Vector3 Pos, Vel, Acc; public Quaternion Rot;
        }

        /// <summary>
        /// 이펙트 좌표계의 방향 (스킬·휘두름 = 시전자 방향, 기본 = 월드 그대로). 원작 ppi "emit_coordsystem local / proc_coordsystem global":
        /// 입자가 나올 때 위치·속도·가속도·회전을 이 방향으로 돌려 월드에 놓고, 나온 뒤에는 월드에서 움직임. 빌보드는 카메라를 보므로 영향 없음.
        /// Play 직후 같은 프레임에 정해야 함 (첫 입자는 다음 Update 에 나옴).
        /// 2026-11-27: 예전 SkillFx 는 매 프레임 이미 놓인 입자를 시전자 기준으로 다시 돌렸음 → 빌보드 판이 옆을 보게 돼(시전자가 옆을 보면 판이 모서리만 보임)
        /// 사라지고, 시전자가 내딛는 동안 입자가 2배로 밀려남
        /// </summary>
        public Quaternion Facing = Quaternion.identity;

        /// <summary>
        /// 이펙트 입자의 그리기 순서(Renderer.sortingOrder). 투명 물체는 Unity 가 정렬 순서(sorting layer·order)를 렌더 큐보다 먼저 봄.
        /// 맵 판 스프라이트(바닥·배경 판 png, MapAssembler)는 깜빡임 방지로 sortingOrder = 원작 개체 번호(던전 10010004 바닥 yo_ground_01 = 27·28)라
        /// 정렬 0 인 이펙트보다 나중에 그려져, 깊이를 안 쓰는 이펙트를 반투명 바닥 판이 덮어 버렸음 (2026-11-27 "스킬 이펙트 하나도 안 나옴" 원인).
        /// 원작 순서(맵 → 캐릭터 → 이펙트)대로 이펙트를 맵 판보다 뒤에 그림
        /// </summary>
        public const int SortingOrder = WorldDrawOrder.Effect;

        /// <summary>입자가 카메라에 실제로 그려진 프레임 수 (진단용 — 스킬 이펙트 첫 재생 확인 로그)</summary>
        public int VisibleFrames;

        /// <summary>마지막 key 시작 시각 (초) — 진단 로그가 기다릴 시간</summary>
        public float LastKeyStart
        {
            get { float m = 0f; if (_actor != null) foreach (var k in _actor.Keys) m = Mathf.Max(m, k.Start); return m; }
        }

        /// <summary>재생 중인 원작 이펙트 이름 (pps)</summary>
        public string ActorName => _actor != null ? _actor.Name : "";

        Actor _actor;
        Transform _follow;
        Vector3 _offset;
        Vector3 _origin;   // 따라갈 대상이 없을 때 고정 위치
        float _t;
        /// <summary>
        /// z-fighting 금지 (data/maps/README.md): 원작 이펙트의 바닥 원판(고리·문양)은 y 0 = 발밑 바닥과 같은 높이 →
        /// 투명(ZWrite Off) 판이 불투명 바닥과 같은 깊이라 깜빡임. 이펙트 전체를 1cm 띄운다 (맵 분리 간격 2mm·깊이 오차 0.1mm 보다 충분히 큼)
        /// </summary>
        public const float GroundClear = 0.01f;
        readonly List<Run> _runs = new List<Run>();
        static MaterialPropertyBlock s_mpb;
        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        static readonly int FxColor = Shader.PropertyToID("_FxColor");
        static readonly int BaseMapST = Shader.PropertyToID("_BaseMap_ST");
        /// <summary>빌보드가 바라볼 카메라 (없으면 Camera.main). UI 3D 무대(UiStage)용</summary>
        public Camera BillboardCamera;
        /// <summary>
        /// 깊이 검사 없이 그림 (몸 가운데에서 터지는 몬스터 히트 이펙트용 — HitFx). Play 직후 같은 프레임에 켜면 모든 입자에 적용.
        /// 근거: 원작 영상 xcsyicgiPtw 3:10.800~3:10.900 별 섬광이 몬스터 몸 위에 그대로 보임 (몸 안 y+1m 에서 나오는 판이 가려지지 않음)
        /// </summary>
        public bool OnTop;
        /// <summary>
        /// 입자 크기 배율 (1 = 원작 pps·ppi 크기). 사용자 결정(12-01, 피드백 #34): 타격 · 스킬 이펙트를 원작보다 조금 크게 —
        /// 원작 exe 이펙트 생성(0x41e620 · 0x52b950)에는 크기 인자가 없어 원작은 늘 1. 입자 크기만 곱하고 방출 위치 · 퍼짐 · 속도는 원작 그대로
        /// (이펙트 중심 · 판정 범위가 바뀌지 않게). 값은 룩뎁 프로필 render_profile.json "effects" (HitSizeScale · SkillSizeScale)
        /// </summary>
        public float SizeScale = 1f;

        /// <summary>룩뎁 프로필의 타격(히트) 이펙트 배율 (render_profile.json effects.hitFxScale, 사용자 결정 12-01 피드백 #34)</summary>
        public static float HitSizeScale => ProfileEffects().hitFxScale;
        /// <summary>룩뎁 프로필의 요괴병기 스킬 이펙트 배율 (render_profile.json effects.skillFxScale, 사용자 결정 12-01 피드백 #34)</summary>
        public static float SkillSizeScale => ProfileEffects().skillFxScale;
        /// <summary>룩뎁 프로필의 기본 공격 · 대쉬 공격 궤적 배율 (render_profile.json effects.trailFxScale, 사용자 결정 12-01 "기본 공격 및 스킬 궤적 = 좀 키워")</summary>
        public static float TrailSizeScale => ProfileEffects().trailFxScale;

        /// <summary>
        /// 위치 배율 (1 = 원작). ScaleAroundCaster 로만 정함 — 방출 위치(키 오프셋 + position + 무작위 범위) · 속도 · 가속도를
        /// 이펙트 원점 위 _spreadPivotUp 높이의 점을 중심으로 이 배율만큼 곱함
        /// </summary>
        float _spread = 1f, _spreadPivotUp;

        /// <summary>
        /// 캐릭터 중심 기준으로 이펙트 전체를 k 배 (궤적 — 사용자 결정 12-01 trailFxScale).
        /// 원작 휘두름 궤적(atk_*_sl)은 캐릭터 루트 기준으로 모델링된 메시(dress atk_&lt;계열&gt;_&lt;n&gt;, 빌보드 아님)라 크기(SizeScale)만 키우면
        /// 입자 기준점(발 근처) 쪽으로 커져 궤적이 위로 밀려 올라감 → 중심점 c = 원점 + (0, pivotUp, 0) 에 대해 위치도 같이 곱함:
        /// 입자 자리 = c + k·(원작 자리 − c), 메시 크기 × k  ⇒ 메시 꼭짓점 전부 = c + k·(원작 꼭짓점 − c) (모양 그대로, 바깥으로 비례).
        /// 속도 · 가속도도 × k (총알처럼 날아가는 입자 atk_3_11_1 도 같은 비율의 길을 감). 방향(Facing) · 시각 · 판정 · 데미지는 그대로.
        /// Play 직후 같은 프레임에 불러야 함 (첫 입자는 다음 Update 에 나옴)
        /// </summary>
        public void ScaleAroundCaster(float k, float pivotUp)
        {
            SizeScale = k;
            _spread = k;
            _spreadPivotUp = pivotUp;
        }

        static GhostX.Rendering.EffectSizeSettings ProfileEffects()
        {
            var d = GhostX.Rendering.RenderProfileApplier.Instance != null ? GhostX.Rendering.RenderProfileApplier.Instance.Current : null;
            if (d != null && d.effects != null) return d.effects;
            // 렌더 프로필 적용기가 없는 장면(룩뎁 밖 도구 장면 등) — 적용기 자체의 기본(원작풍+ 기준값)과 같은 값을 씀
            return s_defaultEffects ??= new GhostX.Rendering.EffectSizeSettings();
        }
        static GhostX.Rendering.EffectSizeSettings s_defaultEffects;
        /// <summary>지금까지 만든 입자 수 (진단용 — 첫 타격 재생 확인 로그)</summary>
        public int SpawnCount;
        /// <summary>GX_FxAdditiveGamma 를 쓰는지 (못 찾으면 URP Unlit 가산으로 대체)</summary>
        static bool s_gammaShader;

        void Update()
        {
            float dt = Time.deltaTime;
            _t += dt;
            // (예전: 따라갈 대상이 없으면 transform.position + offset 을 매 프레임 다시 더해 위치가 계속 밀려났음)
            var origin = _follow != null ? _follow.position + _offset + Vector3.up * GroundClear : _origin;
            transform.position = origin;
            bool any = false;
            var cam = BillboardCamera != null ? BillboardCamera : Camera.main;   // UI 3D 무대(UiStage)에서 재생하면 그 카메라
            foreach (var r in _runs)
            {
                var e = r.E;
                float local = _t - r.Key.Start;
                if (local >= 0f)
                {
                    if (!r.Started)
                    {
                        r.Started = true;
                        for (int i = 0; i < e.InitParticles; i++) Spawn(r, origin);
                        r.NextEmit = e.EmitInterval;
                    }
                    while (local <= e.LifeTime && local >= r.NextEmit && e.EmitInterval > 0f)
                    {
                        Spawn(r, origin);
                        r.NextEmit += e.EmitInterval;
                    }
                }
                for (int i = r.Alive.Count - 1; i >= 0; i--)
                {
                    var p = r.Alive[i];
                    p.Age += dt;
                    if (p.Age >= p.Life) { Destroy(p.T.gameObject); r.Alive.RemoveAt(i); continue; }
                    float u = p.Age / p.Life;
                    if (p.R.isVisible) VisibleFrames++;   // 지난 프레임에 어느 카메라에든 그려졌는지 (진단)
                    p.Vel += p.Acc * dt;
                    p.Pos += p.Vel * dt;
                    var s = e.Scale.Eval(u) * p.Base * SizeScale;   // SizeScale: 사용자 결정 12-01 피드백 #34 (기본 1 = 원작)
                    p.T.position = p.Pos;
                    if (e.Billboard && cam != null) p.T.rotation = Quaternion.LookRotation(p.T.position - cam.transform.position, cam.transform.up);
                    else p.T.rotation = Quaternion.Euler(0f, p.Spin * p.Age, 0f) * p.Rot;
                    p.T.localScale = IsSprite(e.Dress) ? new Vector3(s.x, s.y, 1f) : new Vector3(s.x, s.y, s.z);
                    var c = e.Color.Eval(u) / 255f;
                    float a = Mathf.Clamp01(e.Alpha.Eval(u).x / 255f);
                    s_mpb ??= new MaterialPropertyBlock();
                    // 원작 값은 감마 값 → 변환 없이 그대로 (SetColor 는 Linear 프로젝트에서 감마→선형 변환을 한 번 더 함).
                    // 알파는 셰이더 블렌드에서 한 번만 곱함 (예전: 색×알파를 넘기고 SrcAlpha 로 또 곱해 알파²)
                    if (s_gammaShader) s_mpb.SetVector(FxColor, new Vector4(c.x, c.y, c.z, a));
                    else s_mpb.SetColor(BaseColor, new Color(c.x, c.y, c.z, a));
                    // 그림 시트 칸 (texture_partition) — 1×1 이 아니면 칸 하나만, texture_animation 이면 칸 시간마다 다음 칸 (추정: 왼위부터 가로로)
                    if (e.TileX * e.TileY > 1)
                    {
                        int n = e.TileX * e.TileY;
                        int cell = e.TileAnim ? (p.Cell + (int)(p.Age / e.TileSec)) % n : p.Cell;
                        float sx = 1f / e.TileX, sy = 1f / e.TileY;
                        s_mpb.SetVector(BaseMapST, new Vector4(sx, sy, (cell % e.TileX) * sx, 1f - sy - (cell / e.TileX) * sy));
                    }
                    else s_mpb.SetVector(BaseMapST, new Vector4(1f, 1f, 0f, 0f));   // 같은 블록을 여러 입자가 씀 — 앞 입자 칸 값이 남지 않게
                    p.R.SetPropertyBlock(s_mpb);
                }
                if (r.Alive.Count > 0 || !r.Started || local <= e.LifeTime) any = true;
            }
            if (!any || _t > Mathf.Max(_actor.LifeTime, 0.1f) + 5f) Destroy(gameObject);
        }

        void Spawn(Run r, Vector3 origin)
        {
            var e = r.E;
            if (r.Alive.Count >= e.PopulationLimit) return;
            var mat = MaterialFor(e.Image, OnTop);
            if (mat == null)
            {
                if (s_warned.Add("nomat|" + e.Name)) Debug.LogError($"[GhostX] 원작 이펙트 입자 {e.Name} 을 그릴 수 없음 (dress_image 없음 또는 머티리얼 실패) → 이 입자는 안 보임");
                return;
            }
            var go = new GameObject(e.Name);
            go.transform.SetParent(transform, true);
            go.AddComponent<MeshFilter>().sharedMesh = IsSprite(e.Dress) ? Quad() : (DressMesh(e.Dress) ?? Cylinder());   // 원작 메시 (없으면 DressMesh 가 Error)
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            WorldDrawOrder.Apply(mr, WorldDrawOrder.Effect);   // 맵 판 스프라이트(정렬 = 개체 번호)보다 나중에 — WorldDrawOrder 설명
            var rnd = new Vector3(UnityEngine.Random.Range(-1f, 1f) * e.PositionRange.x, UnityEngine.Random.Range(-1f, 1f) * e.PositionRange.y, UnityEngine.Random.Range(-1f, 1f) * e.PositionRange.z);
            var dir = e.Direction + new Vector3(UnityEngine.Random.Range(-1f, 1f) * e.DirectionRange.x, UnityEngine.Random.Range(-1f, 1f) * e.DirectionRange.y, UnityEngine.Random.Range(-1f, 1f) * e.DirectionRange.z);
            var vel = e.VelocityDir;
            if (e.VelocityScalarRange > 0f && vel.sqrMagnitude > 1e-6f) vel = vel.normalized * (vel.magnitude + UnityEngine.Random.Range(0f, e.VelocityScalarRange));
            // emit local: 키 오프셋·방출 위치·무작위 범위·속도·가속도·회전을 이펙트 방향(Facing)으로 돌려 놓음 → 그 뒤는 월드(proc global)
            var rel = Facing * (r.Key.Offset + e.Position + rnd);
            if (_spread != 1f)
            {
                // ScaleAroundCaster (궤적 배율, 사용자 결정 12-01): 캐릭터 중심(원점 위 _spreadPivotUp) 기준으로 자리 · 속도 · 가속도 × _spread
                var c = Vector3.up * _spreadPivotUp;
                rel = c + (rel - c) * _spread;
            }
            var p = new P
            {
                T = go.transform, R = mr, Life = UnityEngine.Random.Range(e.PLifeMin, e.PLifeMax),
                Base = UnityEngine.Random.Range(e.ScaleMin, e.ScaleMax), Spin = e.SpinYPerSec,
                Pos = origin + rel, Vel = Facing * vel * _spread, Acc = Facing * e.Accel * _spread,
                Rot = Facing * Quaternion.Euler(dir),
            };
            if (p.Life <= 0f) p.Life = 0.01f;
            if (e.PartialUse && !e.TileAnim && e.TileX * e.TileY > 1) p.Cell = UnityEngine.Random.Range(0, e.TileX * e.TileY);
            go.transform.position = p.Pos;
            SpawnCount++;
            r.Alive.Add(p);
        }

        static Shader s_fxShader;
        static bool s_fxShaderTried;

        static Material MaterialFor(string image, bool onTop)
        {
            if (string.IsNullOrEmpty(image)) return null;
            if (!onTop) return MaterialFor(image);
            var key = image + "|top";
            if (s_mats.TryGetValue(key, out var top)) return top;
            var baseMat = MaterialFor(image);
            if (baseMat == null) return null;
            top = new Material(baseMat) { name = baseMat.name + " (깊이 무시)" };
            if (top.HasProperty("_ZTest")) top.SetFloat("_ZTest", (float)UnityEngine.Rendering.CompareFunction.Always);
            else if (top.HasProperty("_ZTestMode")) top.SetFloat("_ZTestMode", (float)UnityEngine.Rendering.CompareFunction.Always);
            else Debug.LogError($"[GhostX] 이펙트 머티리얼 {baseMat.name} 에 깊이 검사 값(_ZTest)이 없음 → 몬스터 몸에 가려 히트 이펙트가 안 보일 수 있음 (GX_FxAdditiveGamma 셰이더 확인)");
            top.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent + 20;
            s_mats[key] = top;
            return top;
        }

        static Material MaterialFor(string image)
        {
            if (string.IsNullOrEmpty(image)) return null;
            if (s_mats.TryGetValue(image, out var m)) return m;
            var tex = Resources.Load<Texture2D>(Dir + image);
            if (tex == null && s_warned.Add(image)) Debug.LogError($"[GhostX] 원작 이펙트 그림 {image} 없음 (흰 사각판으로 잘못 보임) → 메뉴 GhostX/Client/원작 이펙트 반입");
            if (!s_fxShaderTried)
            {
                s_fxShaderTried = true;
                // Resources 에 두어 빌드에도 포함 (Rendering/Shaders/Resources/GX_FxAdditiveGamma.shader)
                s_fxShader = Resources.Load<Shader>("GX_FxAdditiveGamma");
                if (s_fxShader == null) s_fxShader = Shader.Find("GhostX/FxAdditiveGamma");
                if (s_fxShader != null && !s_fxShader.isSupported) s_fxShader = null;
                s_gammaShader = s_fxShader != null;
                if (!s_gammaShader) Debug.LogWarning("[GhostX] 이펙트 셰이더 GX_FxAdditiveGamma 없음 → URP Unlit 가산으로 대체 (원작보다 약하게 보임)");
            }
            if (s_gammaShader)
            {
                m = new Material(s_fxShader) { name = "Fx " + image };
                if (tex != null) m.SetTexture("_BaseMap", tex);
                m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent + 10;
                s_mats[image] = m;
                return m;
            }
            // 대체: URP Unlit 가산 (SrcAlpha·One, 알파는 한 번만)
            var sh = Shader.Find("Universal Render Pipeline/Unlit");
            if (sh == null) sh = Shader.Find("Sprites/Default");
            m = new Material(sh) { name = "Fx " + image };
            if (tex != null) { if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex); m.mainTexture = tex; }
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
            if (m.HasProperty("_Blend")) m.SetFloat("_Blend", 2f);   // Additive
            if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
            if (m.HasProperty("_SrcBlendAlpha")) m.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
            if (m.HasProperty("_DstBlendAlpha")) m.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.SetOverrideTag("RenderType", "Transparent");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent + 10;
            s_mats[image] = m;
            return m;
        }

        /// <summary>
        /// 원작 dress 가 사각판(sprite)인지. 원작 엔진은 이름 앞 6글자만 비교함 — 중국판 hmzy.exe 0x6199b1~0x6199e6:
        /// strncmp(dress, "sprite", strlen("sprite")) == 0 이면 사각판(±0.5 정점, 0x619a5d~), 아니면 메시 파일.
        /// 그래서 "sprite_fire"(126개 ppi)·"sprite_exp_out1~3"·"sprite_exp_inten"·"sprite_dome_smoke" 도 모두 사각판이다
        /// (exe 에 "sprite_fire" 문자열 없음, 두 판 effect.pak 에도 그런 메시 파일 없음). 근거 01.Rebuild/03.원작_동작_분석/08-스킬.md
        /// </summary>
        public static bool IsSprite(string dress) => dress != null && dress.StartsWith("sprite", StringComparison.OrdinalIgnoreCase);

        const string MeshDir = Dir + "mesh/";
        static readonly Dictionary<string, Mesh> s_dressMesh = new Dictionary<string, Mesh>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// sprite 가 아닌 dress = 원작 메시 파일 (같은 exe 분기의 else 쪽 — 이름 그대로 메시를 읽음, 특별 취급하는 이름 없음).
        /// cylinder·cylinder_3·cylinder_31 도 각각 원작 전용 메시다 (cylinder = 반지름 2.34·높이 0.47 넓은 원판형, cylinder_3·_31 = 반지름 0.25·높이 0.25,
        /// 정점 39·52 로 서로 다름). 변환본 glb(00.원본모델/glb/effect) 를 OriginalFxImporter 가 Resources/GhostXFx/mesh 로 반입.
        /// 없으면 Error 1회 후 null (부르는 쪽이 임시 원통으로 그림)
        /// </summary>
        public static Mesh DressMesh(string dress)
        {
            if (string.IsNullOrEmpty(dress) || IsSprite(dress)) return null;
            if (s_dressMesh.TryGetValue(dress, out var m)) return m;
            var go = Resources.Load<GameObject>(MeshDir + dress.ToLowerInvariant());
            if (go != null)
            {
                var mf = go.GetComponentInChildren<MeshFilter>(true);
                if (mf != null) m = mf.sharedMesh;
                if (m == null)
                {
                    var smr = go.GetComponentInChildren<SkinnedMeshRenderer>(true);
                    if (smr != null) m = smr.sharedMesh;
                }
            }
            if (m == null)
                Debug.LogError($"[GhostX] 원작 이펙트 메시 {dress} 없음 (Resources/{MeshDir}{dress.ToLowerInvariant()}) → 그 입자는 임시 원통으로 잘못 보임. 메뉴 GhostX/Client/원작 이펙트 반입");
            s_dressMesh[dress] = m;
            return m;
        }

        /// <summary>원작 sprite: 가운데 기준 1m 사각판 (XY 평면, direction 회전으로 눕힘)</summary>
        static Mesh Quad()
        {
            if (s_quad != null) return s_quad;
            s_quad = new Mesh { name = "fx_sprite" };
            s_quad.vertices = new[] { new Vector3(-0.5f, -0.5f, 0), new Vector3(0.5f, -0.5f, 0), new Vector3(0.5f, 0.5f, 0), new Vector3(-0.5f, 0.5f, 0) };
            s_quad.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
            s_quad.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            s_quad.RecalculateBounds();
            return s_quad;
        }

        /// <summary>임시 원통 (cylinder_31 모양 흉내: 반지름 0.25, y −0.25~0, 옆면만) — 원작 메시를 못 찾았을 때만 (DressMesh 가 Error 를 냄)</summary>
        static Mesh Cylinder()
        {
            if (s_cyl != null) return s_cyl;
            const int seg = 16; const float r = 0.25f, h = 0.25f;
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var tri = new List<int>();
            for (int i = 0; i <= seg; i++)
            {
                float a = i / (float)seg * Mathf.PI * 2f, x = Mathf.Cos(a) * r, z = Mathf.Sin(a) * r;
                v.Add(new Vector3(x, 0f, z)); uv.Add(new Vector2(i / (float)seg, 1f));
                v.Add(new Vector3(x, -h, z)); uv.Add(new Vector2(i / (float)seg, 0f));
            }
            for (int i = 0; i < seg; i++)
            {
                int a = i * 2, b = a + 1, c = a + 2, d = a + 3;
                tri.AddRange(new[] { a, c, b, b, c, d });
            }
            s_cyl = new Mesh { name = "fx_cylinder_31" };
            s_cyl.SetVertices(v); s_cyl.SetUVs(0, uv); s_cyl.SetTriangles(tri, 0);
            s_cyl.RecalculateBounds();
            return s_cyl;
        }
    }
}
