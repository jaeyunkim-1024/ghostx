using System.Collections.Generic;
using GhostX.Shared.Net;
using GhostX.Client.View.Fx;
using UnityEngine;

namespace GhostX.Client.View
{
    /// <summary>
    /// 개체 겉모습: 플레이어 = 성별 모델(룩뎁 샘플 glb), 몬스터 = monsters.csv model 의 원작 glb(ModelCatalog),
    /// 없으면 캡슐. GX_Toon 머티리얼, 반복 동작(대기·달리기) + 한 번 동작(공격·피격·사망).
    /// 위치·회전은 LocalPlayer / RemoteEntity 가 이 오브젝트(루트)에 준다. 클릭 선택용 트리거 콜라이더를 단다.
    /// </summary>
    public sealed partial class CharacterView : MonoBehaviour   // partial: 대쉬 · 감정 표현 = CharacterView.Keys.cs (QA-25)
    {
        public long EntityId;
        public string DisplayName;
        public EntityKind Kind;
        /// <summary>이름표 위치 (머리 위)</summary>
        public float NameHeight = 2.0f;
        /// <summary>선택 원·경고 원 크기 기준 반지름</summary>
        public float Radius = 0.5f;

        Animation _anim;
        Shader _toon;
        readonly List<GameObject> _weaponParts = new List<GameObject>();
        /// <summary>지금 들고 있는 무기의 요괴병기 계열 (-1 = 아직 안 정함)</summary>
        public int WeaponFamily { get; private set; } = -1;
        MoveState _state = (MoveState)255;
        AnimKind _loopKind = AnimKind.Idle;
        float _oneShotLeft;
        bool _dead;
        readonly Dictionary<AnimKind, List<string>> _picks = new Dictionary<AnimKind, List<string>>();

        /// <summary>glb 원본 머티리얼 → GX_Toon 변환 캐시 (같은 원본이면 같은 머티리얼 공유)</summary>
        static readonly Dictionary<Material, Material> s_toonCache = new Dictionary<Material, Material>();

        public bool IsDead => _dead;

        public static CharacterView Create(string name, EntityInfo info, GameObject malePrefab, GameObject femalePrefab, Shader toon, Transform parent)
        {
            var prefab = info.Gender == 1 ? femalePrefab : malePrefab;
            var color = info.Gender == 1 ? new Color(0.85f, 0.3f, 0.4f) : new Color(0.25f, 0.35f, 0.7f);
            return Build(name, info, prefab, toon, parent, color, 1f);
        }

        static readonly System.Collections.Generic.HashSet<string> _monsterModelMissingLogged = new System.Collections.Generic.HashSet<string>();

        /// <summary>몬스터: 원작 모델 (없으면 초록 캡슐 + Error 로그, 보스는 크게)</summary>
        public static CharacterView CreateMonster(EntityInfo info, ModelCatalog catalog, Shader toon, Transform parent)
        {
            var prefab = catalog != null ? catalog.Find(info.Model) : null;
            // C7 2026-11-29: 모델이 없으면 몰래 캡슐로 넘기지 않고 모델마다 한 번 Error (원작 모델 파일 없음 · 짝 없음 = monsters.csv note, 또는 몹 모델 반입 안 함)
            if (prefab == null && _monsterModelMissingLogged.Add(info.Model ?? ""))
                Debug.LogError($"[GhostX] 몬스터 {info.Name} 모델 {info.Model} 이 몹 모델 카탈로그에 없음 → 캡슐로 표시. 메뉴 GhostX/Client/몹 모델 반입 — 그래도 없으면 원작 모델 파일 없음(monsters.csv note)");
            bool boss = info.MaxHp >= 1000;
            var color = boss ? new Color(0.8f, 0.3f, 0.15f) : new Color(0.35f, 0.65f, 0.30f);
            var name = string.IsNullOrEmpty(info.Name) ? info.Model : info.Name;
            return Build($"Monster {name}", info, prefab, toon, parent, color, boss ? 2f : 1f);
        }

        static CharacterView Build(string name, EntityInfo info, GameObject prefab, Shader toon, Transform parent, Color fallbackColor, float fallbackScale)
        {
            var root = new GameObject(name);
            root.transform.SetParent(parent, false);
            var view = root.AddComponent<CharacterView>();
            view.EntityId = info.EntityId;
            view.DisplayName = string.IsNullOrEmpty(info.Name) ? info.Model : info.Name;
            view.Kind = info.Kind;
            view._toon = toon;

            if (prefab != null)
            {
                var model = Instantiate(prefab, root.transform);
                model.name = "Model";
                model.transform.localPosition = Vector3.zero;
                model.transform.localRotation = Quaternion.identity;
                if (toon != null) ToToon(model, toon);
                foreach (var smr in model.GetComponentsInChildren<SkinnedMeshRenderer>(true)) smr.updateWhenOffscreen = true;
                view._anim = model.GetComponentInChildren<Animation>(true);
            }
            else
            {
                // 모델 파일이 없는 PC: 캡슐 (원작 에셋은 리포 밖 — 반입 메뉴로 생성)
                var cap = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                cap.name = "Model (캡슐)";
                Destroy(cap.GetComponent<Collider>());
                cap.transform.SetParent(root.transform, false);
                cap.transform.localPosition = new Vector3(0f, 0.9f * fallbackScale, 0f);
                cap.transform.localScale = new Vector3(0.6f, 0.9f, 0.6f) * fallbackScale;
                if (toon != null)
                {
                    var m = new Material(toon);
                    m.SetColor("_BaseColor", fallbackColor);
                    cap.GetComponent<Renderer>().sharedMaterial = m;
                }
            }
            view.FitBounds();
            view.SetState(info.State);
            if (info.Dead) view.SetDeadImmediate();
            return view;
        }

        /// <summary>모델 크기로 이름표 높이·선택 반지름·클릭 콜라이더를 맞춤</summary>
        void FitBounds()
        {
            var rs = GetComponentsInChildren<Renderer>(true);
            _bodyRs = rs;
            float top = 1.8f, radius = 0.5f;
            // QA-51: 몬스터는 같은 모델이면 잰 값이 같음 → 모델마다 한 번만 잼 (생길 · 리스폰될 때마다 몸 전체 BakeMesh + 정점 배열 할당이 사냥 중 프레임 튐)
            string fitKey = Kind == EntityKind.Monster && _anim != null ? _anim.gameObject.name + "|" + DisplayName : null;
            if (rs.Length > 0 && fitKey != null && s_fitCache.TryGetValue(fitKey, out var fit)) { top = fit.x; radius = fit.y; }
            else if (rs.Length > 0)
            {
                var b = PosedBounds(rs);
                top = Mathf.Clamp(b.max.y - transform.position.y, 0.8f, 12f);
                radius = Mathf.Clamp(Mathf.Max(b.extents.x, b.extents.z), 0.35f, 4f);
                if (fitKey != null) s_fitCache[fitKey] = new Vector2(top, radius);
            }
            NameHeight = top + 0.3f;
            BodyTop = top;
            // 몬스터: 이름표·HP 막대가 몸과 절대 겹치지 않게 (사용자 2026-11-26) — 대기 첫 프레임 하나가 아니라
            // 가진 클립 전체(대기·달리기·전투 태세·예비·공격·피격 등)의 여러 프레임 최고점 + 여유
            if (rs.Length > 0 && Kind == EntityKind.Monster)
            {
                float idleTop = top;
                BodyTop = Mathf.Clamp(MaxPosedTop(rs, top), 0.5f, 14f);
                NameHeight = BodyTop + MonsterNameMargin;
                if (s_plateLogged.Add(DisplayName))
                    Debug.Log($"[GhostX] 몬스터 이름표 높이: {DisplayName} 몸 최고점 {BodyTop:0.00}m (대기 첫 프레임 {idleTop:0.00}m) → 이름표 {NameHeight:0.00}m (데미지 숫자는 이름표 오른쪽 '머리 옆')");
            }
            Radius = radius;
            if (rs.Length > 0 && Kind == EntityKind.Player) GroundFeet(rs);
            var col = gameObject.AddComponent<CapsuleCollider>();
            col.isTrigger = true;
            col.center = new Vector3(0f, top * 0.5f, 0f);
            col.height = top;
            col.radius = Mathf.Min(radius, top * 0.5f);
        }

        /// <summary>몸 최고점 (루트 기준 m). 몬스터는 모든 클립·프레임 최고점, 그 밖은 대기 첫 프레임</summary>
        public float BodyTop { get; private set; } = 1.7f;

        Renderer[] _bodyRs;
        float _liveTop = -1f;
        int _liveTopFrame = -1;
        /// <summary>
        /// 지금 프레임의 몸 최고점 (루트 기준 m, 살짝 부드럽게). 몬스터 이름표를 몬스터마다 따로 정한 높이가 아니라
        /// "실제 몸 최고점 + 고정 여백 1개" 로 두기 위한 동적 값 (사용자 2026-11-27). 스킨 메시는 updateWhenOffscreen 이라 bounds 가 매 프레임 실제 자세.
        /// </summary>
        public float LiveBodyTop()
        {
            if (_liveTopFrame == Time.frameCount) return _liveTop;
            _liveTopFrame = Time.frameCount;
            float top = float.MinValue;
            if (_bodyRs != null)
                foreach (var r in _bodyRs)
                    if (r != null && r.enabled && r.gameObject.activeInHierarchy && (r is SkinnedMeshRenderer || r is MeshRenderer))
                        top = Mathf.Max(top, r.bounds.max.y);
            float now = top > float.MinValue ? Mathf.Clamp(top - transform.position.y, 0.3f, 14f) : BodyTop;
            // 동작마다 머리가 오르내려 이름표가 떨리지 않게 아주 짧게만 부드럽게 (0.1초 남짓)
            _liveTop = _liveTop < 0f ? now : Mathf.Lerp(_liveTop, now, 1f - Mathf.Exp(-Time.deltaTime * 18f));
            return _liveTop;
        }
        /// <summary>몬스터 이름표 = 몸 최고점 + 이 여유 (m). 화면에서도 겹치면 TownHud 가 위로 밀어 올림</summary>
        public const float MonsterNameMargin = 0.15f;   // 0.25 → 0.15: 머리 바로 위 (사용자: 허공에 떠 보임)
        static readonly HashSet<string> s_plateLogged = new HashSet<string>();
        static readonly Dictionary<string, float> s_maxTopCache = new Dictionary<string, float>();
        /// <summary>QA-51: 몬스터 모델별 대기 자세 (몸 최고점, 반지름) — FitBounds</summary>
        static readonly Dictionary<string, Vector2> s_fitCache = new Dictionary<string, Vector2>();

        /// <summary>
        /// 평소 자세 클립(대기·달리기·걷기·전투 태세·예비·공격) × 8 프레임의 최고점 (모델별로 한 번만 계산해 캐시).
        /// 2026-11-26 사용자: "체력바 위치 제대로 안 맞고" — 예전엔 가진 클립 전부(피격 MA_ATKD·넉다운·사망 KO/DIE 등)를 재서
        /// 날아가거나 튀는 프레임이 최고점이 돼 이름표가 머리 한참 위 허공에 떴음. 그런 클립은 뺌.
        /// 원작 근거: 한국판 list_mob.xml 에 이름표 높이 값 없음(id·이름·그림·보스만), enemybar.xml 은 화면 위 고정 대상 창 → 높이 규칙 데이터 없음 (추정 규칙)
        /// </summary>
        float MaxPosedTop(Renderer[] rs, float fallback)
        {
            if (_anim == null) return fallback;
            var key = _anim.gameObject.name + "|" + DisplayName;
            if (s_maxTopCache.TryGetValue(key, out var cached)) return cached;
            float best = fallback;
            var baked = new Mesh();
            var states = new List<AnimationState>();
            foreach (AnimationState s in _anim) states.Add(s);
            foreach (var st in states)
            {
                if (st == null || st.length <= 0f) continue;
                if (!IsPoseClipForPlate(st.name)) continue;
                for (int f = 0; f < 8; f++)
                {
                    foreach (var o in states) if (o != null) o.enabled = false;
                    st.enabled = true; st.weight = 1f; st.time = st.length * f / 7f;
                    _anim.Sample();
                    foreach (var r in rs)
                    {
                        if (r is SkinnedMeshRenderer smr && smr.sharedMesh != null)
                        {
                            smr.BakeMesh(baked, true);
                            var t = smr.transform;
                            var m = Matrix4x4.TRS(t.position, t.rotation, Vector3.one);
                            var vs = baked.vertices;
                            for (int i = 0; i < vs.Length; i++)
                            {
                                float y = m.MultiplyPoint3x4(vs[i]).y - transform.position.y;
                                if (y > best) best = y;
                            }
                        }
                        else if (r != null) best = Mathf.Max(best, r.bounds.max.y - transform.position.y);
                    }
                }
                st.enabled = false;
            }
            Destroy(baked);
            s_maxTopCache[key] = best;
            return best;
        }

        /// <summary>이름표 높이 계산에 쓰는 평소 자세 클립인지 (피격·넉백·넉다운·사망·특수 연출 제외)</summary>
        static bool IsPoseClipForPlate(string clip)
        {
            var n = clip.ToUpperInvariant();
            if (n.Contains("ATKD") || n.Contains("_KO") || n.Contains("DIE") || n.Contains("DOWN") || n.Contains("BUMP")
                || n.Contains("_KB") || n.Contains("GROGGY") || n.Contains("GETUP") || n.Contains("DEAD")) return false;
            return n.Contains("STAND") || n.Contains("RUN") || n.Contains("WALK") || n.Contains("WAIT") || n.Contains("WARMODE")
                || n.Contains("SIGN") || n.Contains("ATK");
        }

        /// <summary>모델(Model) 기본 높이. 발바닥이 루트보다 아래면 그만큼 올린 값 (GroundFeet)</summary>
        float _modelBaseY;
        static readonly HashSet<string> s_footLogged = new HashSet<string>();

        /// <summary>
        /// 발바닥을 루트(= 바닥 높이) 에 맞춤. 원작 데이터는 남녀·5계열 모두 대기·달리기·공격 자세의 발 뼈 최저점이 y 0 (glb FK 확인, 오차 1cm 미만)
        /// 이라 보통은 0 이지만, 임포트 결과가 다르면 여기서 바로잡고 Console 에 측정값을 남김 (사용자: "발이 바닥에 잠김")
        /// </summary>
        void GroundFeet(Renderer[] rs)
        {
            var model = transform.Find("Model");
            if (model == null) return;
            var b = PosedBounds(rs);
            float foot = b.min.y - transform.position.y;
            bool lift = foot < -0.005f && foot > -0.5f;
            if (lift) { _modelBaseY = -foot; model.localPosition = new Vector3(model.localPosition.x, _modelBaseY, model.localPosition.z); }
            var key = _anim != null ? _anim.gameObject.name : name;
            if (s_footLogged.Add(key))
                Debug.Log($"[GhostX] 발바닥 측정 {DisplayName}: 대기 자세 최저점 {foot:+0.000;-0.000}m (루트 기준){(lift ? $" → 모델을 {-foot:0.000}m 올림" : "")}");
        }

        // ---- 발 접지 (매 프레임, 신발 밑창 기준) — 사용자: "발 잠김. 신발과 발을 나눠서 생각 안 하고 있니?"
        // 확인 (glb 스키닝 계산, 2026-11-25):
        //  - 신발은 부위 파츠 i1 6 xxx(남)/i2 6 xxx(여). 87종 모두 바인드 자세 밑창이 루트 높이(−3mm ~ +4.5cm) — 원작에 신발 크기·높이 보정 값은 없음.
        //  - 위 GroundFeet 는 대기 첫 프레임 한 번만 잼(남 CA_STAND −0.7cm). 그런데 원작 클립은 동작 중에 밑창이 더 내려감:
        //    남 X_ATK_2 너클 −3.1cm·이도 −3.0cm, 너클 X_STAND/READY −1.2cm, LANDING1 −1.3cm / 여 LANDING1 −2.6cm, 너클 X_ATK_2 −2.6cm.
        //    원작 엔진은 루트를 바닥에 두므로 원작도 그만큼 묻힘 — 그래픽 품질 개선으로 매 프레임 밑창을 바닥 위로 맞춤(올리기만).
        //  - 밑창이 바닥과 같은 높이면 같은 평면(z-fighting 금지 규칙) → 3mm 띄움 (카메라 5m 거리 깊이 정밀도 ~0.02mm 이라 눈에 안 보임).
        // 점프·공중 공격 중에는 건드리지 않음(그 높이는 점프 처리가 정함). 앉은 자세(로비)처럼 밑창이 위에 있으면 내리지 않음.
        const float FootClearance = 0.003f, FootLiftMax = 0.10f;
        SkinnedMeshRenderer[] _shoes;
        Mesh _shoeBake;
        readonly List<Vector3> _shoeVerts = new List<Vector3>();

        /// <summary>신발 파츠 (원작 부위 번호 6: i16xxx·i26xxx). 없으면 무기를 뺀 모든 스킨 메시</summary>
        static SkinnedMeshRenderer[] FindShoes(Transform model)
        {
            var all = model.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            var shoes = new List<SkinnedMeshRenderer>();
            foreach (var s in all)
            {
                var n = s.name;
                if (n.Length >= 3 && (n[0] == 'i' || n[0] == 'I') && (n[1] == '1' || n[1] == '2') && n[2] == '6') shoes.Add(s);
            }
            if (shoes.Count > 0) return shoes.ToArray();
            foreach (var s in all)
            {
                bool weapon = false;
                for (var p = s.transform; p != null && p != model; p = p.parent) if (p.name.StartsWith("Weapon ")) { weapon = true; break; }
                if (!weapon) shoes.Add(s);
            }
            return shoes.ToArray();
        }

        /// <summary>장비(신발)가 바뀌면 부름 — 다음 프레임에 신발을 다시 찾음</summary>
        public void RefreshFeet() { _shoes = null; }

        void GroundFeetLate()
        {
            // 2026-11-27 몬스터·NPC 도 (사용자: 던전에서 몬스터 발도 잠김). 원작 몬스터 클립도 몸 최저점이 루트 아래로 내려감 —
            // glb 스키닝 측정: 미글 MA_STAND −6.5cm·WARMODE −5.8·RUN −2.4, 모스키 RUN −7.6·ATK −22, 앨리오 ATK_2 −19 (신발 파츠가 없어 몸 전체 최저점).
            // 띄우기(_kbLeft) 중엔 그 높이를 KnockTick 이 정하므로 건드리지 않음
            if (_dead || IsJumping || _airHold || _kbLeft > 0f || Climbing) return;   // 사다리 중엔 발이 루트(사다리 자리)와 상관없음 (QA-T)
            var model = ModelT;
            if (model == null) return;
            if (_shoes == null || _shoes.Length == 0 || _shoes[0] == null) _shoes = FindShoes(model);
            if (_shoes.Length == 0) return;
            var lp = model.localPosition;
            // QA-51 (몬스터 맵에서 달릴 때 끊김): 몬스터 · NPC 는 신발 파츠가 없어 _shoes = 몸 전체 스킨 메시 → 매 프레임 마리마다 몸 전체 BakeMesh(CPU 스키닝)
            // + 모든 정점 순회가 몬스터 수만큼 쌓여 프레임 시간이 크게 흔들렸음. → 캐릭터(플레이어, 신발만이라 가벼움)는 예전처럼 매 프레임,
            // 몬스터 · NPC 는 화면에 보일 때만 FootRebakeSec 마다(개체마다 엇갈림) 재고, 그 사이엔 잰 목표로 부드럽게 따라감
            if (Kind != EntityKind.Player)
            {
                if (!AnyShoeVisible()) return;
                bool first = _footNextBake <= 0f;
                if (Time.time >= _footNextBake)
                {
                    float m0 = BakeSoleMinY();
                    if (m0 != float.MaxValue)
                        _footWant = Mathf.Min(Mathf.Max(0f, FootClearance - (m0 - transform.position.y - lp.y)), FootLiftMax);
                    _footNextBake = Time.time + FootRebakeSec * (first ? UnityEngine.Random.Range(0.2f, 1f) : 1f);   // 처음 한 번은 개체마다 엇갈리게
                }
                float y = first ? _footWant : _modelBaseY + (_footWant - _modelBaseY) * (1f - Mathf.Exp(-FootFollowRate * Time.deltaTime));   // 처음 잰 값은 바로 (생길 때 잠겨 보이지 않게)
                if (Mathf.Abs(_footWant - y) < 1e-4f) y = _footWant;
                _modelBaseY = y;
                if (Mathf.Abs(lp.y - y) > 1e-5f) model.localPosition = new Vector3(lp.x, y, lp.z);
                return;
            }
            float minY = BakeSoleMinY();
            if (minY == float.MaxValue) return;
            float soleWithoutLift = minY - transform.position.y - lp.y;   // 지금 올린 값을 뺀 원래 밑창 높이
            float want = Mathf.Min(Mathf.Max(0f, FootClearance - soleWithoutLift), FootLiftMax);
            _modelBaseY = want;
            if (Mathf.Abs(lp.y - want) > 1e-5f) model.localPosition = new Vector3(lp.x, want, lp.z);
        }

        /// <summary>QA-51: 몬스터 · NPC 발 높이를 다시 재는 간격 (초) — 원작 숫자 없음(리메이크 그래픽 보정의 비용 조절)</summary>
        const float FootRebakeSec = 0.1f;
        /// <summary>QA-51: 잰 발 높이로 따라가는 속도 (1/초, 0.1초에 95%)</summary>
        const float FootFollowRate = 30f;
        float _footNextBake, _footWant;
        Transform _modelT;

        /// <summary>"Model" 자식 (매 프레임 transform.Find 문자열 검색 대신 캐시 — 모델이 바뀌어 지워지면 다시 찾음)</summary>
        Transform ModelT
        {
            get
            {
                if (_modelT == null || _modelT.parent != transform) _modelT = transform.Find("Model");
                return _modelT;
            }
        }

        bool AnyShoeVisible()
        {
            foreach (var s in _shoes)
                if (s != null && s.enabled && s.isVisible) return true;
            return false;
        }

        /// <summary>신발(없으면 몸) 스킨 메시를 지금 자세로 구워 가장 낮은 월드 y. 잴 메시가 없으면 float.MaxValue</summary>
        float BakeSoleMinY()
        {
            if (_shoeBake == null) _shoeBake = new Mesh();
            float minY = float.MaxValue;
            foreach (var s in _shoes)
            {
                if (s == null || !s.enabled || !s.gameObject.activeInHierarchy || s.sharedMesh == null) continue;
                s.BakeMesh(_shoeBake, true);
                _shoeBake.GetVertices(_shoeVerts);
                var t = s.transform;
                var m = Matrix4x4.TRS(t.position, t.rotation, Vector3.one);
                for (int i = 0; i < _shoeVerts.Count; i++)
                {
                    float y = m.MultiplyPoint3x4(_shoeVerts[i]).y;
                    if (y < minY) minY = y;
                }
            }
            return minY;
        }

        /// <summary>
        /// 대기 동작 첫 프레임 자세의 범위. 바인드 자세로 재면 안 됨: 원작 드라크(m00007)는 바인드 메시가 y −1.35~−0.44 인데
        /// MA_STAND·MA_RUN 의 루트(Bip01)가 +1.86m 올려 실제 몸통은 약 0.5~1.4m 에 떠 있음 (확인: glb 바인드 −0.647 → 애니 1.21).
        /// 원작 배치도 다른 몹과 같이 y 0 (list_mapmoblist mobregeny=0 — 확인) 이라 따로 띄우지 않는다
        /// </summary>
        Bounds PosedBounds(Renderer[] rs)
        {
            if (_anim != null)
            {
                var idle = AnimClipPicker.PickFor(_anim, AnimKind.Idle);
                if (idle.Count > 0 && _anim[idle[0]] != null)
                {
                    var st = _anim[idle[0]];
                    st.enabled = true; st.weight = 1f; st.time = 0f;
                    _anim.Sample();
                    st.enabled = false;
                }
            }
            bool any = false;
            var b = new Bounds();
            var baked = new Mesh();
            foreach (var r in rs)
            {
                Bounds rb;
                if (r is SkinnedMeshRenderer smr && smr.sharedMesh != null)
                {
                    smr.BakeMesh(baked, true);
                    var t = smr.transform;
                    var m = Matrix4x4.TRS(t.position, t.rotation, Vector3.one);
                    var vs = baked.vertices;
                    if (vs.Length == 0) continue;
                    rb = new Bounds(m.MultiplyPoint3x4(vs[0]), Vector3.zero);
                    for (int i = 1; i < vs.Length; i++) rb.Encapsulate(m.MultiplyPoint3x4(vs[i]));
                }
                else rb = r.bounds;
                if (!any) { b = rb; any = true; } else b.Encapsulate(rb);
            }
            Destroy(baked);
            return any ? b : rs[0].bounds;
        }

        List<string> Picks(AnimKind k)
        {
            k = Eff(k);
            // 사용자 결정 2026-11-29: 합체 안 한(요괴병기가 옆에 떠 있는) 상태의 2단 점프는 장착 계열과 상관없이 세검(계열 1) 동작 —
            // 원작은 장착 계열(+0x1f0c)로 고르므로 대검이면 맨몸에서도 가로 회전이었지만, 사용자: "합체 안 했는데 요괴병기를 따라가는 건 말이 안 됨"
            // (대검의 가로 회전 2단은 합체 중일 때만 — 대검이 무거워 백덤블링 못 하는 고증). 2단 뒤 낙하 · 착지(FALL2 · LANDING2)도 같은 세트로 자세를 이음
            if (Kind == EntityKind.Player && !Armed && (k == AnimKind.JumpUp2 || k == AnimKind.Fall2 || k == AnimKind.Land2))
            {
                if (!_picksUnarmedJump.TryGetValue(k, out var u)) { u = AnimClipPicker.PickFor(_anim, k, UnarmedJumpFamily); _picksUnarmedJump[k] = u; }
                return u;
            }
            var form = FormPicks(k);   // #23 형태 전환 중(이도 활 · 대검 총) 대기 · 달리기 · 전투 대기 · 연타 = CA_X_2_* / CA_X_B_* (CharacterView.WeaponForm.cs)
            if (form != null) return form;
            if (!_picks.TryGetValue(k, out var l)) { l = AnimClipPicker.PickFor(_anim, k, Mathf.Max(0, WeaponFamily)); _picks[k] = l; }
            return l;
        }

        /// <summary>합체 안 한 상태 2단 점프 동작 세트 = 세검(계열 1) — 사용자 결정 2026-11-29</summary>
        const int UnarmedJumpFamily = 1;
        readonly Dictionary<AnimKind, List<string>> _picksUnarmedJump = new Dictionary<AnimKind, List<string>>();

        /// <summary>요괴병기를 든 상태면 대기·달리기를 무기 든 자세로</summary>
        AnimKind Eff(AnimKind k)
        {
            if (Kind == EntityKind.Monster) return WarMode && k == AnimKind.Idle ? AnimKind.MonWarMode : k;   // 원작 몬스터 전투 태세 MA_WARMODE
            if (Kind != EntityKind.Player || !Armed) return k;
            if (WeaponFamily == 4) k = MountJumpKind(k);   // 탑승 합체 중 점프 동작 = _4 판 (원작 0x4182fd~0x418405, 없으면 AnimClipPicker 가 일반 판)
            return k == AnimKind.Idle ? AnimKind.ArmedIdle : k == AnimKind.Run ? AnimKind.ArmedRun : k;
        }

        static AnimKind MountJumpKind(AnimKind k)
        {
            switch (k)
            {
                case AnimKind.JumpUp:  return AnimKind.MountJumpUp;
                case AnimKind.JumpUp2: return AnimKind.MountJumpUp2;
                case AnimKind.Fall:    return AnimKind.MountFall;
                case AnimKind.Fall2:   return AnimKind.MountFall2;
                case AnimKind.Land:    return AnimKind.MountLand;
                case AnimKind.Land2:   return AnimKind.MountLand2;
                default:               return k;
            }
        }

        /// <summary>원작 엔진 보간·속도로 재생 (AnimClipPicker.FadeOf/SpeedOf). 돌려줌: 재생 시간(초)</summary>
        float PlayK(AnimKind k)
        {
            float fade = AnimClipPicker.FadeOf(Eff(k));
            if (_cancelFadeNext > 0f) { fade = Mathf.Max(fade, _cancelFadeNext); _cancelFadeNext = 0f; }
            if (_moveFadeNext > 0f) { fade = Mathf.Max(fade, _moveFadeNext); _moveFadeNext = 0f; }   // MOVE360 달리기 시작·멈춤 섞기
            NoteMountFade(fade);   // #59 탈것도 같은 보간으로 (CharacterView.Mount.cs)
            return AnimClipPicker.Play(_anim, Picks(k), k, fade);
        }

        // ---- MOVE360 (사용자 개편 2026-11-28, 35-360도_이동_개편.md — 원작에 없음): 달리기 시작·멈춤 섞기 · 느린 이동 재생 배율 · 회전 기울기
        /// <summary>대기 ↔ 달리기로 바뀔 때 다음 PlayK 에 한 번 쓸 섞기 시간 (Move360Settings.RunStartBlend / RunStopBlend)</summary>
        float _moveFadeNext;
        float _leanDeg, _leanTarget;
        Transform _leanModel;

        /// <summary>
        /// 달리기 클립 재생 배율 (1 = 원작 속도). 원작엔 걷기 클립이 없어(한국판 sap 전부 확인 — CA_WALK 없음)
        /// 스틱을 조금 기울이거나 가속·감속 중이면 달리기를 느리게 튼다. 남녀 · 5계열 · 맨손/무장 공통 (Eff 로 지금 달리기 클립)
        /// </summary>
        public void SetMoveAnimScale(float scale)
        {
            if (_anim == null || _dead || Kind == EntityKind.Monster) return;
            foreach (var n in Picks(AnimKind.Run))
            {
                var st = _anim[n];
                if (st != null && st.enabled) st.speed = scale;
            }
        }

        /// <summary>돌면서 달릴 때 안쪽으로 기울이기 — yawRate = 회전 속도(도/초, 오른쪽 +), speed01 = 지금 속도 / 최고 속도</summary>
        public void SetTurnLean(float yawRate, float speed01)
        {
            var s = Move360Settings.S;
            if (Kind != EntityKind.Player || _dead || s.LeanMaxDeg <= 0f) { _leanTarget = 0f; return; }
            // Unity 왼손 좌표: 앞 축 + 회전은 머리를 왼쪽으로 → 오른쪽으로 돌 때(+) 오른쪽으로 기울도록 부호 반대
            _leanTarget = -Mathf.Clamp(yawRate * s.LeanPerTurnRate, -s.LeanMaxDeg, s.LeanMaxDeg) * Mathf.Clamp01(speed01);
        }

        /// <summary>LateUpdate: 기울기를 모델(루트 자식 "Model")에 — 루트 앞 축 기준이라 모델의 원래 회전(identity)과 무관</summary>
        void ApplyTurnLate()
        {
            if (Kind != EntityKind.Player) return;
            if (_leanModel == null) { _leanModel = transform.Find("Model"); if (_leanModel == null) return; }
            var s = Move360Settings.S;
            _leanDeg = Mathf.Lerp(_leanDeg, IsJumping || IsTransforming ? 0f : _leanTarget, 1f - Mathf.Exp(-s.LeanSmooth * Time.deltaTime));
            if (Mathf.Abs(_leanDeg) < 0.01f && Mathf.Abs(_leanTarget) < 0.01f)
            {
                _leanDeg = 0f;
                if (_leanApplied) { _leanModel.localRotation = Quaternion.identity; _leanApplied = false; }   // 기울인 적 있을 때만 되돌림 (다른 코드의 Model 회전을 덮지 않게)
                return;
            }
            _leanModel.localRotation = Quaternion.AngleAxis(_leanDeg, Vector3.forward);
            _leanApplied = true;
        }
        bool _leanApplied;

        /// <summary>공격을 끊고 넘어간 다음 동작에 한 번만 쓸 보간 (원작엔 달리기 캔슬이 없어 원작 값 없음 — 추정 0.1초)</summary>
        float _cancelFadeNext;

        /// <summary>
        /// 한 번 동작(공격·피격·착지·합체 등)이 끝난 뒤 반복 동작으로 돌아감.
        /// 원작: 무장 상태면 CA_X_READY 를 0.3초 섞어 반복, 맨손이면 CA_STAND 0.08초 (exe 대기 복귀 함수 — 확인)
        /// </summary>
        void ReturnToLoop()
        {
            if (Kind == EntityKind.Player && Armed && _loopKind == AnimKind.Idle) EnterReady();
            else PlayK(_loopKind);
        }

        // ---- 전투 대기 → 무장 기본 대기 (사용자 확인 2026-11-25)
        // 공격·피격·착지 뒤 CA_X_READY(전투 대기). 일정 시간 아무 동작이 없으면 CA_X_STAND 로 돌아감.
        // 전투 대기 중 움직이면 전투 대기 끝 → 멈추면 CA_X_STAND (중국판 exe 0x42ab80 과 동일, 사용자 결정).
        // 중국판 exe: 공격 끝 → 대기 복귀 함수 0x423020 이 CA_X_READY 0.3초·상태 0xd 로 반복 (확인).
        //   멈춤 처리 0x42ab80 은 상태가 0xd(전투 대기)면 그대로 둠 (확인). READY → STAND 로 바꾸는 시간 값은 찾지 못함 (추정)
        /// <summary>전투 대기에서 무장 기본 대기로 돌아가기까지 무동작 시간 (초) — 추정값</summary>
        public const float ReadyToStandAfter = 5f;
        bool _combatReady;
        float _readySince;
        /// <summary>
        /// 원작 상태값 0xd 이상(0x14 제외)에 해당하는 "전투 상태" — 카메라 전투 거리용 (FollowCamera, 중국판 exe 0x4161dd).
        /// 전투 대기(0xd)·땅 공격·스킬(0xe~)·합체(0x1d). 점프 공격(0x14)은 제외
        /// </summary>
        public bool InCombatStance => Kind == EntityKind.Player && !_dead && (_combatReady || (_attacking && !IsJumping) || IsTransforming);

        void EnterReady()
        {
            _combatReady = true;
            _readySince = Time.time;
            PlayK(AnimKind.ArmedReady);
        }

        void UpdateReadyTimeout()
        {
            if (!_combatReady) return;
            if (Kind != EntityKind.Player || !Armed || _dead) { _combatReady = false; return; }
            if (_state != MoveState.Idle || IsJumping || _oneShotLeft > 0f) return;
            if (Time.time - _readySince < ReadyToStandAfter) return;
            _combatReady = false;
            PlayK(AnimKind.Idle);   // 무장이면 CA_X_STAND (보간 0.12, FadeOf)
        }

        /// <summary>대기/달리기 (한 번 동작 중이면 끝난 뒤 이 상태로 돌아감)</summary>
        public void SetState(MoveState s)
        {
            if (_dead) return;
            if (Climbing) return;   // 사다리 동작 중 (EndClimb · PlayClimbTop 이 끝냄 — QA-T)
            if (s == MoveState.Climb) s = MoveState.Idle;   // 피드백 #37: 남의 사다리 상태(서버 알림) — 남 캐릭터 사다리 동작은 아직 없음, 예전처럼 대기 동작
            if (IsTransforming)
            {
                // 합체·해제 동작 중: 점프·달리기로 끊지 않음 (남의 캐릭터도 — 서버 상태가 먼저 와도 동작은 끝까지). 끝나면 _loopKind 로 돌아감
                if (s != MoveState.Jump && s != MoveState.Jump2) { _state = s; _loopKind = s == MoveState.Run ? AnimKind.Run : AnimKind.Idle; }
                return;
            }
            if (SetStateDash(s)) return;   // 대쉬 (CharacterView.Keys.cs, QA-25)
            if (s == MoveState.Jump)
            {
                if (_state != MoveState.Jump && _state != MoveState.Jump2) StartHop();
                _state = s;
                return;
            }
            if (s == MoveState.Jump2)
            {
                // 남의 2단 점프 (원작: 받은 점프 종류 1 → 0x422160(1) — 0x440976~0x44099a). 1단을 못 받았으면 땅에서 바로 2단
                if (_state != MoveState.Jump2 && (!IsJumping || !_secondDone))
                {
                    if (!IsJumping) BeginHopState();
                    StartSecondJump();
                }
                _state = s;
                return;
            }
            var k = s == MoveState.Run ? AnimKind.Run : AnimKind.Idle;
            if (IsJumping) { _state = s; _loopKind = k; return; }   // 공중에서는 착지 뒤에 반영
            // 기본 공격 중에는 달리기로 덮어쓰지 않음 (사용자: "이동 중 공격이 안 됨" — 매 프레임 Run 이 공격 동작을 지웠음).
            // 원작 중국판 exe 0x41f618: 방향키로 달리기를 시작하는 건 상태가 대기(1)·전투 대기(0xd)·0xc 일 때뿐 → 공격 중엔 안 달림 (확인)
            if (_attacking && k == AnimKind.Run) { _state = s; _loopKind = k; _combatReady = false; return; }
            if (s == _state && _oneShotLeft <= 0f) return;
            // MOVE360: 대기 ↔ 달리기 섞기 (원작은 달리기 0 · 멈춤 0.08/0.12 — 사용자 개편, Move360Settings). 바로 아래 PlayK 에만 씀
            bool moveSwap = (s == MoveState.Run) != (_state == MoveState.Run);
            _state = s;
            _loopKind = k;
            if (_oneShotLeft > 0f && k == AnimKind.Idle) return;   // 공격 모션 중 대기로 바뀌면 끝까지 보여줌
            _oneShotLeft = 0f;
            // 중국판 exe 멈춤 처리 0x42ab80: 달리기(상태 2)에서 멈추면 CA_STAND(무장이면 CA_X_STAND) 0.12초·상태 1.
            // 즉 전투 대기 중 움직이면 전투 대기는 끝나고, 멈추면 무장 기본 대기 (사용자 결정: 중국판 exe 와 동일하게)
            if (k == AnimKind.Run) _combatReady = false;
            if (moveSwap) _moveFadeNext = k == AnimKind.Run ? Move360Settings.S.RunStartBlend : Move360Settings.S.RunStopBlend;
            PlayK(k);
        }

        // ---- 몬스터 동작 (서버 S2C_MonsterAction, 원작 MA_WARMODE · MA_SIGN_n → MA_ATK_n)
        /// <summary>몬스터가 대상을 잡은 전투 태세 (대기 동작이 MA_WARMODE 로)</summary>
        public bool WarMode { get; private set; }

        public void SetWarMode(bool on)
        {
            if (Kind != EntityKind.Monster || WarMode == on) return;
            WarMode = on;
            if (!_dead && _oneShotLeft <= 0f && _state != MoveState.Run) PlayK(AnimKind.Idle);
        }

        static readonly AnimKind[] MonSigns = { AnimKind.MonSign1, AnimKind.MonSign2, AnimKind.MonSign3, AnimKind.MonSign4, AnimKind.MonSign5 };
        static readonly AnimKind[] MonAtks = { AnimKind.Attack, AnimKind.MonAtk2, AnimKind.MonAtk3, AnimKind.MonAtk4, AnimKind.MonAtk5 };

        /// <summary>몬스터 예비 동작(sign=true) 또는 공격 동작 n (1~5)</summary>
        public void PlayMonsterSwing(bool sign, int no)
        {
            if (Kind != EntityKind.Monster) return;
            WarMode = true;
            var i = Mathf.Clamp(no, 1, 5) - 1;
            PlayOnce(sign ? MonSigns[i] : MonAtks[i]);
        }

        /// <summary>공격·피격 한 번 재생 (사망 중이면 무시)</summary>
        /// <summary>원작 스킬 동작(CA_X_&lt;anim&gt;) 한 번 재생. 돌려줌: 길이(초), 그 계열 세트에 클립이 없으면 0. 끝나면 ReturnToLoop 로 전투 대기</summary>
        public float PlaySkill(string anim, int skillId = 0)
        {
            if (_dead || _anim == null) return 0f;
            // 스킬 소리 = ask_<계열>_<스킬번호%100> — 원작은 동작이 아니라 스킬 ID 로 고름 (중국판 exe 0x424bb0).
            // 같은 동작을 쓰는 스킬이 있어서(건곤검·폭우검린 = W_SCALE2 등, exe 스위치 0x424c4f) GxAnimSound 가 이 값을 씀
            CurrentSkillId = skillId;
            _hitQueued = false;   // 예약 피격은 그 스킬 동안 맞은 것만
            var picks = AnimClipPicker.PickSkill(_anim, anim, Mathf.Max(0, WeaponFamily));
            if (picks.Count == 0) return 0f;
            var len = AnimClipPicker.Play(_anim, picks, AnimKind.Attack, AnimClipPicker.FadeOf(AnimKind.Attack));
            _oneShotLeft = len > 0f ? len : 0f;
            // 스킬 중 앞으로 나아가기 (원작 sap run→stop, 스킬별 속도 — SkillMotion). 땅 위에서만 (공중 스킬은 점프 곡선 그대로)
            _skillSegs = null;
            if (_oneShotLeft > 0f && !IsJumping)
            {
                // 스킬 중에는 방향키·점프가 먹지 않음 — 동작이 끝날 때까지 잠금 (사용자 지시 2026-11-26, 원작 0x41f618 과 같음: 스킬 상태에서 달리기 시작 안 함)
                _attacking = true;
                _skillCasting = true;
                _lungeTo = 0f;       // 기본 공격 내딛기 구간은 끔
                // QA-54 (사용자 지정 2026-11-30, 원작은 끝까지): tuning skill.after_ms(0.5초) 뒤엔 잠금 풀림 → 기본 공격 · 다른 스킬 · 이동 · 점프가 남은 동작을 끊고 나감
                _skillUnlockAt = Time.time + Mathf.Min(_oneShotLeft, SkillAfterSec());
                _cancelAt = _skillUnlockAt;
                if (SkillMotion.TryGet(anim, IsFemaleSet, out var sm))
                {
                    _skillStart = Time.time;
                    _skillSegs = sm.Segs != null && sm.Segs.Length >= 2 ? sm.Segs : null;
                    _lungeSpeed = SkillMotion.Speed(skillId, Mathf.Max(1, WeaponFamily));
                }
            }
            return _oneShotLeft;
        }

        float[] _skillSegs;
        float _skillStart;

        /// <summary>마지막으로 PlaySkill 한 스킬 ID (0 = 없음). 스킬 소리 고르기용</summary>
        public int CurrentSkillId { get; private set; }

        bool InSkillSegment()
        {
            if (_skillSegs == null) return false;
            float t = Time.time - _skillStart;
            for (int i = 0; i + 1 < _skillSegs.Length; i += 2)
                if (t >= _skillSegs[i] && t < _skillSegs[i + 1]) return true;
            return false;
        }

        public void PlayOnce(AnimKind k)
        {
            if (_dead || _anim == null) return;
            if (IsJumping && (k == AnimKind.Attack || k == AnimKind.Attack2 || k == AnimKind.Attack3)) k = AnimKind.JumpAttack;
            var len = PlayK(k);
            _oneShotLeft = len > 0f ? len : 0f;
        }

        // ---- 기본 공격 연타 (원작 A 키: CA_X_ATK_1 → 2 → 3 → 4). 타이밍은 원작 sap 이벤트 (ComboTiming)
        // 다음 타 입력은 이번 타의 combo 지점부터 클립이 끝나기 전까지. 클립이 끝나면 1타부터
        int _comboStep, _comboLen = -1;
        float _comboLastAt = -10f, _comboLastLen;
        /// <summary>마지막 타를 끊고 1타로 다시 시작할 때 보간 (QA #19 — 원작 값 없음, 달리기 캔슬 0.1초와 같게 추정)</summary>
        const float LastHitRestartFade = 0.1f;

        static AnimKind ComboKind(int step) =>
            step == 2 ? AnimKind.Combo2 : step == 3 ? AnimKind.Combo3 : step == 4 ? AnimKind.Combo4 : step == 5 ? AnimKind.Combo5 : AnimKind.Attack;

        /// <summary>이 계열 세트에 실제로 있는 연타 수 (1~4)</summary>
        public int ComboLength
        {
            get
            {
                if (InWeaponForm) return Mathf.Max(1, ComboTiming.CountForm(WeaponFamily, female: IsFemaleSet));   // #23 형태 연타 (이도 3 · 대검 총 5)
                if (_comboLen > 0) return _comboLen;
                _comboLen = 1;
                for (int n = 2; n <= 4; n++)
                {
                    var p = Picks(ComboKind(n));
                    bool has = false;
                    foreach (var name in p) if (name.ToUpperInvariant().Split('+')[0].EndsWith("X_ATK_" + n)) { has = true; break; }
                    if (!has) break;
                    _comboLen = n;
                }
                return _comboLen;
            }
        }

        // ---- 기본 공격 중 상태 (이동 잠금·내딛기)
        bool _attacking;
        float _lungeFrom, _lungeTo, _lungeSpeed;

        /// <summary>땅 기본 공격 동작 중 (방향키로 달리지 않음 — 원작 0x41f618)</summary>
        public bool IsAttacking => _attacking && !_dead;

        /// <summary>지금 공격 내딛기 속도 (m/s, 앞 방향). 내딛는 구간이 아니면 0</summary>
        public float LungeSpeedNow => IsAttacking && ((Time.time >= _lungeFrom && Time.time < _lungeTo) || InSkillSegment()) ? _lungeSpeed : 0f;

        void EndAttack() { _attacking = false; _skillCasting = false; _lungeTo = 0f; _skillSegs = null; _dashing = false; }

        bool _skillCasting;
        /// <summary>스킬 동작 중 입력 잠금 (방향키·점프·공격·스킬 입력 무시 — LocalPlayer · TownController). QA-54: 시작 뒤 skill.after_ms(0.5초)까지만</summary>
        public bool IsSkillCasting => _skillCasting && IsAttacking && Time.time < _skillUnlockAt;
        /// <summary>스킬 동작이 아직 재생 중 (잠금이 풀린 뒤 남은 부분 포함 — 카메라 거리 등 연출용)</summary>
        public bool IsSkillAnimating => _skillCasting && IsAttacking;

        // ---- QA-54 스킬 뒤 행동 잠금 (사용자 지정: "스킬도 한번 쓰고 나면 딜레이가 너무 길어. 0.5초 뒤에 이어서 공격이나 스킬 또 쓸 수 있게")
        // 원작: 스킬 상태 0x11 이면 키 처리 전체를 건너뜀(중국판 exe 0x41eec9) · 달리기 시작 안 함(0x41f618) → 동작 끝까지 잠금. 값은 data/tuning.csv skill.after_ms 한 곳
        float _skillUnlockAt;
        static bool s_skillAfterErr;

        static float SkillAfterSec()
        {
            int ms = ClientData.Data != null ? ClientData.Data.Tuning.SkillAfterMs : -1;
            if (ms >= 0) return ms / 1000f;
            if (!s_skillAfterErr) { s_skillAfterErr = true; Debug.LogError("[GhostX] 스킬 뒤 잠금: StreamingAssets/data/tuning.csv 에 skill.after_ms 가 없음 — 원작처럼 동작 끝까지 잠금. GhostX.Shared 다시 빌드(데이터 복사) 필요"); }
            return float.MaxValue;
        }

        // ---- 공격 캔슬 (사용자 2026-11-25: "첫 공격 누르고 방향키·점프 누르면 바로 그 동작이 나가야 한다")
        // 중국판 exe(같은 엔진) 확인:
        //   상태값 0xe = 땅 공격 CA_X_ATK_n (push 0xe → 0x4181a0), 0xc = 착지 CA_LANDING, 0xd = 전투 대기, 1 = 대기.
        //   sap "combo" 이벤트(0x41d185)가 전역 플래그 0x88cd26 을 켬 → 다음 A(0x41f6f2) 와 **점프(0x4221ac: 상태 0xe 면 플래그가 있어야 점프)** 를 허용.
        //   달리기 시작(0x41f618)은 상태 1·0xd·0xc 에서만 → 원작은 공격 중 달리기 캔슬이 없음(클립 끝까지 방향만 바뀜).
        // 구현: combo 지점(마지막 타는 combo 가 없어 타격 atk 시각)부터 점프·달리기로 캔슬.
        //   점프 캔슬 = 원작 그대로(확인). 달리기 캔슬 = 사용자 요구라 원작과 다름(원작은 클립 끝까지), 마지막 타의 atk 시각 기준은 추정
        float _cancelAt = float.MaxValue;

        /// <summary>지금 땅 공격을 달리기·점프로 끊을 수 있는지 (combo 지점, 마지막 타는 타격 시각 이후)</summary>
        public bool CanCancelAttack => IsAttacking && !IsJumping && Time.time >= _cancelAt;

        /// <summary>땅 공격을 끊음 (내딛기 멈춤, 연타는 다음 A 에서 이어질 수 있게 단계는 유지). 다음 동작은 짧게 섞임</summary>
        public void CancelAttack()
        {
            if (!IsAttacking) return;
            EndAttack();
            _oneShotLeft = 0f;
            _combatReady = false;
            _cancelAt = float.MaxValue;
            _cancelFadeNext = 0.1f;
            _state = (MoveState)255;   // 다음 SetState 가 같은 상태라고 건너뛰지 않게
        }

        // ---- 공중 공격: 점프 높이 곡선을 그대로 따라감 (사용자 규칙 2026-11-25: "공격하면서도 점프한 대로 올라가고 내려와야 한다.
        // 공격 안 할 때와 내려오는 시간·위치 변화는 똑같아야 한다" — 이전 구현은 공격 동안 높이를 붙잡아 연타로 공중에 머무는 글리치가 있었음).
        // 원작 JATK 클립의 루트(Bip01) 높이는 클립마다 제각각 (세검 JATK_1 골반 0.08→1.18→0.00, JATK_2 1.03→−0.16, 대기 0.80 — glb 확인)
        // 이라 그대로 틀면 몸이 위아래로 튐 → 공격 시작 순간의 "점프 곡선 대비 골반 높이"를 유지하도록 모델만 보정하고,
        // 점프 시간(Hop)은 공격과 상관없이 그대로 흐름. 착지하면 남은 공중 연타는 취소 (Hop 착지 처리)
        bool _airHold;
        float _airPelvisRel;   // 공격 시작 순간 골반 높이 (점프 곡선 위 모델 기준점 대비)
        Transform _pelvis;

        float ModelRestY => transform.position.y + _modelBaseY + _hopY;   // 점프 곡선을 따른 모델 기준 높이 (보정 전)

        void BeginAirHold()
        {
            if (_airHold) return;
            _airHold = true;
            if (_pelvis == null) { var m = transform.Find("Model"); if (m != null) _pelvis = FindDeep(m, "Bip01"); }
            _airPelvisRel = _pelvis != null ? _pelvis.position.y - ModelRestY : 0.8f;
        }

        void EndAirHold() { _airHold = false; }

        /// <summary>
        /// 궤적 이펙트 배율 중심 높이 (사용자 결정 12-01 trailFxScale — HitFx.ScaleTrail): 지금 골반(Bip01)이 모델 기준점(발바닥 = 루트, 점프 높이 뺌) 위로 몇 m 인지.
        /// 궤적 메시는 루트 기준이라 점프 높이는 빼고 잼. 동작마다 골반 높이가 달라(JATK 0.08~1.18) 0.3~1.3m 로 묶음. 골반 뼈가 없으면 −1 (부르는 쪽이 Error)
        /// </summary>
        public float TrailPivotHeight()
        {
            if (_pelvis == null) { var m = transform.Find("Model"); if (m != null) _pelvis = FindDeep(m, "Bip01"); }
            if (_pelvis == null) return -1f;
            return Mathf.Clamp(_pelvis.position.y - ModelRestY, 0.3f, 1.3f);
        }

        void LateUpdate()
        {
            GroundFeetLate();
            ApplyTurnLate();   // MOVE360 회전 기울기
            SyncMountLate();   // #59 탑승 합체 중 탈것 XA 동작 (CharacterView.Mount.cs)
            if (!_airHold || _pelvis == null || !IsJumping) return;
            var model = transform.Find("Model");
            if (model == null) return;
            // 애니가 놓은 골반 높이 → (지금 점프 높이 + 시작 때 골반 차이) 로 맞추도록 모델만 위아래로 옮김 (모양은 그대로).
            // Hop 이 매 프레임 model 높이를 점프 곡선으로 다시 놓으므로 보정이 쌓이지 않음
            float want = ModelRestY + _airPelvisRel;
            float delta = want - _pelvis.position.y;
            var lp = model.localPosition;
            model.localPosition = new Vector3(lp.x, lp.y + delta, lp.z);
        }

        static AnimKind AirComboKind(int step) =>
            step == 2 ? AnimKind.JumpCombo2 : step == 3 ? AnimKind.JumpCombo3 : AnimKind.JumpAttack;

        int _airStep;
        int _female = -1;
        /// <summary>여자 동작 세트(c2000N) 모델인지 — 클립 이름으로 판단</summary>
        bool IsFemaleSet
        {
            get
            {
                if (_female < 0)
                {
                    _female = 0;
                    if (_anim != null) foreach (AnimationState st in _anim) if (st.name.StartsWith("c2000")) { _female = 1; break; }
                }
                return _female == 1;
            }
        }
        float _airLastAt = -10f, _airLastLen;

        /// <summary>
        /// 연타 다음 타 재생 (땅: CA_X_ATK_n, 공중: CA_X_JATK_n — 계열마다 타수 다름, ComboTiming).
        /// 돌려줌: 이번 타 번호(1~)와 원작 타이밍
        /// </summary>
        public (int step, ComboTiming.Hit hit) PlayComboHit()
        {
            int fam = Mathf.Max(1, WeaponFamily);
            // QA-54: 잠금이 풀린(skill.after_ms 지난) 스킬 동작 중 A → 남은 스킬 동작을 끊고 1타부터 (끊는 보간 = 달리기 캔슬과 같은 0.1초)
            if (_skillCasting) { _skillCasting = false; _hitQueued = false; _skillSegs = null; _comboStep = 0; _airStep = 0; _cancelFadeNext = LastHitRestartFade; }
            if (IsJumping)
            {
                BeginAirHold();
                bool airForm = InWeaponForm && ComboTiming.CountForm(fam, air: true, female: IsFemaleSet) > 0;   // #23 이도 형태 점프 CA_X_2_JATK_1~2
                int na = airForm ? ComboTiming.CountForm(fam, air: true, female: IsFemaleSet) : ComboTiming.Count(fam, air: true, female: IsFemaleSet);
                if (Time.time - _airLastAt > _airLastLen || _airStep >= na) _airStep = 0;
                _airStep++;
                var ah = airForm ? ComboTiming.GetForm(fam, _airStep, air: true, female: IsFemaleSet) : ComboTiming.Get(fam, _airStep, air: true, female: IsFemaleSet);
                _airLastAt = Time.time;
                PlayOnce(AirComboKind(_airStep));
                _airLastLen = _oneShotLeft > 0f ? _oneShotLeft : ah.Len;
                _comboStep = 0;   // 땅 연타는 처음부터
                return (_airStep, ah);
            }
            bool groundForm = InWeaponForm;   // #23 형태 연타 표 (ComboTiming.GetForm)
            int n = groundForm ? ComboLength : Mathf.Min(ComboLength, ComboTiming.Count(fam, female: IsFemaleSet));
            // QA #19 (사용자 개선 2026-11-29): 마지막 타의 휘두르기가 끝나면(ComboTiming.Hit.Restart) 남은 클립을 끊고 바로 1타.
            // 원작은 마지막 타 클립 끝(0x422ed0 이 단계 0x1f10 = 0)까지 A 무시 — 끊는 보간이 원작에 없어 달리기 캔슬과 같은 0.1초 (추정)
            if (_attacking && !_skillCasting && _comboStep >= n && _oneShotLeft > 0f && Time.time - _comboLastAt <= _comboLastLen) _cancelFadeNext = LastHitRestartFade;
            if (Time.time - _comboLastAt > _comboLastLen || _comboStep >= n) _comboStep = 0;
            _comboStep++;
            var hit = groundForm ? ComboTiming.GetForm(fam, _comboStep, female: IsFemaleSet) : ComboTiming.Get(fam, _comboStep, female: IsFemaleSet);
            if (_comboStep >= n) hit = new ComboTiming.Hit(hit.Len, hit.Atk, 0f, hit.Run, hit.Stop);   // 이 계열 세트의 마지막 타
            _comboLastAt = Time.time;
            PlayOnce(ComboKind(_comboStep));
            _comboLastLen = _oneShotLeft > 0f ? _oneShotLeft : hit.Len;
            _airStep = 0;
            _skillSegs = null;   // 스킬 내딛기 구간은 끝냄 (기본 공격 구간만)
            _attacking = _oneShotLeft > 0f;
            _cancelAt = Time.time + (hit.Combo > 0f ? hit.Combo : hit.Atk);   // 캔슬 가능 시점 (CancelAttack 주석)
            // 공격 중 내딛기 (원작 sap run→stop 구간, 계열별 속도 — ComboTiming.LungeSpeed). 이동은 LocalPlayer 가 LungeSpeedNow 로 적용
            if (hit.HasLunge) { _lungeFrom = Time.time + hit.Run; _lungeTo = Time.time + hit.Stop; _lungeSpeed = ComboTiming.LungeSpeed(fam); }
            else _lungeTo = 0f;
            return (_comboStep, hit);
        }

        /// <summary>사망 동작. 돌려줌: 동작 길이(초, 없으면 0)</summary>
        public float PlayDie()
        {
            if (_dead) return 0f;
            _dead = true;
            _oneShotLeft = 0f;
            _hitQueued = false;
            EndAttack(); EndAirHold();
            return PlayK(AnimKind.Die);
        }

        /// <summary>이미 죽어 있는 개체로 생성될 때 (모델 숨김)</summary>
        public void SetDeadImmediate()
        {
            _dead = true;
            SetModelVisible(false);
        }

        // ---- 피격 동작 (원작 CA_ATKD_1~4). 순서대로 번갈아 씀 — 번갈아인지 맞은 방향인지는 미확인 (추정).
        // 탑승 계열(4)이 합체해 탄 상태면 _4 판. 넉백(KB)·쓰러짐(KO_1→GETUP)·기절(GROGGY) 은 서버가 피격 종류를 주지 않아 아직 못 씀
        int _hitStep;

        /// <summary>
        /// 원작 슈퍼아머 (확인: 중국판 hmzy.exe 캐릭터 피격 0x429600 → 0x429928~0x42997a): 상태가 스킬(0x11)·땅 공격(0xe)·점프 공격(0x14)·
        /// 0x12·0x13·0x1b·합체(0x1d)면 피격 동작·상태 변경 없이 숫자·몸 빨강(0x417850)만 내고 끝 (0x429a00) — 스킬 동작·이펙트·타격은 끝까지 진행.
        /// 이 동안엔 치명 피격 critical 폭발(0x429c3b~)도 건너뜀
        /// </summary>
        public bool HitArmor => Kind == EntityKind.Player && !_dead && (IsTransforming || (IsAttacking && !_dashing) || (IsJumping && _airHold));   // 대쉬(0x1a)는 슈퍼아머 목록에 없음 (QA-25)

        /// <summary>스킬 중 보통 피격으로 예약된 피격 동작 — 스킬 동작이 끝나면 한 번 (원작 +0x1fac = 1 → 0x422ed0 이 CA_ATKD)</summary>
        bool _hitQueued;

        /// <summary>맞았을 때 (몬스터는 기존 MA_ATKD 그대로). crit = 치명 피격 (원작 종류 2 — 스킬 중이면 예약도 안 함)</summary>
        public void PlayHit(bool crit = false)
        {
            if (Kind != EntityKind.Player) { PlayOnce(AnimKind.Hit); return; }
            if (HitArmor)
            {
                // 0x429983~0x4299b0: 스킬 상태(0x11)에서 보통 피격(종류 1)만 +0x1fac 에 예약 → 스킬 동작 끝(0x41c7bb → 0x422ed0)에 CA_ATKD.
                // 땅 공격·점프 공격·합체 중, 또는 치명 피격이면 동작 없음 (사용자 버그 2026-11-27: 예전엔 스킬 동작만 끊기고 스킬은 계속 진행됐음)
                if (_skillCasting && !crit) _hitQueued = true;
                return;
            }
            PlayHitClip();
        }

        void PlayHitClip()
        {
            _hitQueued = false;
            EndAttack();
            _hitStep = _hitStep % 4 + 1;
            bool mount = WeaponFamily == 4 && Armed;
            AnimKind k;
            if (mount) k = _hitStep == 1 ? AnimKind.MountHit1 : _hitStep == 2 ? AnimKind.MountHit2 : _hitStep == 3 ? AnimKind.MountHit3 : AnimKind.MountHit4;
            else k = _hitStep == 1 ? AnimKind.Hit : _hitStep == 2 ? AnimKind.Hit2 : _hitStep == 3 ? AnimKind.Hit3 : AnimKind.Hit4;
            PlayOnce(k);
        }

        public void Revive()
        {
            _dead = false;
            SetModelVisible(true);
            _state = (MoveState)255;
            SetState(MoveState.Idle);
        }

        public void SetModelVisible(bool v)
        {
            foreach (var r in GetComponentsInChildren<Renderer>(true)) r.enabled = v;
            var col = GetComponent<Collider>();
            if (col != null) col.enabled = v;
            ApplyArmedVisibility(v);
        }

        // ---- 점프 (원작 키 S, 2단) — 근거 전부: 01.Rebuild/03.원작_동작_분석/33-2단_점프.md (중국판 hmzy.exe, 한국판과 같은 엔진).
        //   1단 오름: CA_JUMP1(1.5배속, 0.355초) 동안 y = 시작 + 2.6·log10(1 + 10·t/0.533) (탑승 합체 2.8) — 0x4155dd~0x41573b
        //   2단 오름: 공중에서 S 한 번 더 → CA_JUMP2(1.0배속) 동안 y = 누른 높이 + 2.0·min(t, 0.767)/0.767 (탑승 2.4) — 0x415745~0x41586f
        //   낙하: 오름 동작이 끝나면(0x41a730 → 0x4223b0) 2단 뒤 CA_FALL2, 그 밖 CA_FALL1. y = 낙하 시작 − 6.8·(t² − t₀²) — 0x415880
        //   착지: 낙하 시간 0.9초 이상이면 CA_LANDING2, 아니면 CA_LANDING1 (0x4228a5). 점프 이펙트 eff_char_jump · 착지 eff_char_footdust (JumpFx)
        //   2단 조건: 1단 오름 중, 또는 1단 뒤 낙하 0.15초 안(+0x1f64 < 0.5 이고 +0x1f5c < 0.15 — 0x41f0e6~0x41f13f). 2단 오름·점프 공격 중엔 안 됨, 3단 없음
        // 높이는 모델만 띄우는 연출(서버는 평면). 공중 공격은 사용자 규칙(01 부록 G)대로 이 곡선을 그대로 따름 (원작은 공중에 멈춤 — 33 §8)
        public const float Jump1Height = 2.6f, Jump1MountHeight = 2.8f, Jump1Curve = 0.533f;
        public const float Jump2Height = 2.0f, Jump2MountHeight = 2.4f, Jump2Time = 0.767f;
        public const float FallGravity = 6.8f, Land2FallTime = 0.9f;
        public const float SecondJumpRiseLimit = 0.5f, SecondJumpFallWindow = 0.15f;
        /// <summary>공중 수평 속도 (m/s) — 1단 오름 3.2 · 2단 오름 2.6 · 낙하 3.6, 탑승 합체 3.6 · 3.0 · 3.6 (0x41563d~0x415693 · 0x4157b5~0x4157e5 · 0x415906)</summary>
        /// 탑승 합체 값은 Shared MountRules 한 곳 (12-05: 탑승 합체 중엔 J1 비율 없이 이 고정값 — LocalPlayer)
        public const float Air1Speed = 3.2f, Air1MountSpeed = GhostX.Shared.Rules.MountRules.ArmedAirRise1, Air2Speed = 2.6f,
            Air2MountSpeed = GhostX.Shared.Rules.MountRules.ArmedAirRise2, AirFallSpeed = 3.6f;

        /// <summary>공중 단계 번호 (MountRules.AirSpeed 용): 0 = 1단 오름 · 1 = 2단 오름 · 2 = 낙하 · −1 = 땅</summary>
        public int AirPhase => _phase == HopPhase.Rise1 ? 0 : _phase == HopPhase.Rise2 ? 1 : _phase == HopPhase.Fall ? 2 : -1;

        enum HopPhase { None, Rise1, Rise2, Fall }
        HopPhase _phase = HopPhase.None;
        float _phaseT;        // 이번 단계 시간
        float _riseLen;       // 이번 오름 길이 = 오름 동작 길이 (동작이 끝나면 낙하 — 0x41a730)
        float _hopFrom;       // 오름 기준 높이 (원작 +0x1f68) / 낙하 시작 높이
        float _fallT, _fallT0;   // 낙하 시간(원작 +0x1f5c, 착지에서만 0) · 이번 낙하를 시작할 때의 값
        float _rise1T;        // 1단 오름 시간 (원작 +0x1f64)
        float _windowT;       // 2단 판정용 낙하 시간 — 점프 공격 중이 아닌 낙하만 셈 (원작은 0x14 동안 +0x1f5c 가 멈춤)
        bool _secondDone, _fallFrom2;
        bool _dropFall;       // 점프가 아니라 걸어 떨어진 낙하 (StartDrop — QA-T)
        public bool IsJumping => _phase != HopPhase.None;
        /// <summary>이번 점프에서 2단까지 했는지 (LocalPlayer 가 MoveState.Jump2 로 알림)</summary>
        public bool DidSecondJump => IsJumping && _secondDone;
        /// <summary>지금 점프 높이 (모델이 루트보다 오른 양, m) — 카메라가 원작처럼 캐릭터 높이를 따라가게 (FollowCamera)</summary>
        public float HopHeight => IsJumping ? _hopY : 0f;
        bool Mounted => WeaponFamily == 4 && Armed;

        /// <summary>지금 S 를 누르면 2단 점프가 되는지 (원작 키 처리 0x41f0e6~0x41f179)</summary>
        public bool CanSecondJump =>
            !_dead && IsJumping && !_secondDone && !_dropFall && !_airHold
            && (_phase == HopPhase.Rise1
                || (_phase == HopPhase.Fall && !_fallFrom2 && _rise1T < SecondJumpRiseLimit && _windowT < SecondJumpFallWindow));

        /// <summary>2단 점프 오름 중에는 A(점프 공격)를 받지 않음 (원작 0x41f705: 상태 7 이면 공격 키 무시)</summary>
        public bool AirAttackBlocked => _phase == HopPhase.Rise2;

        /// <summary>공중 수평 속도 (m/s). 땅이면 0 (LocalPlayer 가 땅 속도를 씀)</summary>
        public float AirMoveSpeed =>
            _phase == HopPhase.Rise1 ? (Mounted ? Air1MountSpeed : Air1Speed)
            : _phase == HopPhase.Rise2 ? (Mounted ? Air2MountSpeed : Air2Speed)
            : _phase == HopPhase.Fall ? AirFallSpeed : 0f;

        /// <summary>
        /// 내 캐릭터의 S (LocalPlayer). 땅이면 1단, 공중이면 2단 조건(CanSecondJump)일 때 2단. 돌려줌: 점프했는지.
        /// 남의 캐릭터는 서버 상태(SetState Jump/Jump2)로 같은 동작을 함
        /// </summary>
        public bool JumpPressed()
        {
            if (_dead || IsTransforming) return false;
            if (SeizeHolding) return false;   // QA-27 너클 잡은 동안 점프 없음 (원작 0x41f0d5 — CharacterView.DashAttack.cs)
            if (!IsJumping) { StartHop(); _state = MoveState.Jump; return IsJumping; }
            if (!CanSecondJump) return false;
            StartSecondJump();
            _state = MoveState.Jump2;
            return true;
        }

        void StartHop()
        {
            if (_dead) return;
            BeginHopState();
            EndAttack(); EndAirHold();
            _oneShotLeft = 0f;
            var up = PlayK(AnimKind.JumpUp);   // 1.5배속 → 0.355초 (Play 가 속도를 반영한 길이를 돌려줌)
            _riseLen = up > 0f ? up : Jump1Curve / AnimClipPicker.SpeedOf(AnimKind.JumpUp);
            if (up <= 0f) Debug.LogError($"[GhostX] 점프 동작 CA_JUMP1 이 없음 ({DisplayName}) — 오름 시간은 원작 클립 길이 0.533초 ÷ 1.5 로 계산");
            JumpFx.PlayJump(this);
        }

        /// <summary>점프 상태값만 처음으로 (동작·이펙트 없음)</summary>
        void BeginHopState()
        {
            _phase = HopPhase.Rise1;
            _phaseT = 0f; _rise1T = 0f; _fallT = 0f; _windowT = 0f;
            _secondDone = false; _fallFrom2 = false; _dropFall = false;
            _hopFrom = 0f;
        }

        /// <summary>2단 점프 (원작 0x422160(1, 0)): 지금 높이에서 CA_JUMP2, 소리 c_jump_2 (GxAnimSound), 이펙트 eff_char_jump</summary>
        void StartSecondJump()
        {
            if (_dead || !IsJumping) return;
            // 낙하 중에 눌렀으면 낙하 시간(+0x1f5c)은 지우지 않음 → 2단 오름이 끝난 뒤 그 값부터 이어서 떨어짐 (원작: 착지에서만 0)
            _phase = HopPhase.Rise2;
            _phaseT = 0f;
            _secondDone = true;
            _hopFrom = _hopY;
            EndAttack(); EndAirHold();
            _oneShotLeft = 0f;
            var up = PlayK(AnimKind.JumpUp2);
            _riseLen = up > 0f ? up : Jump2Time;
            if (up <= 0f) Debug.LogError($"[GhostX] 2단 점프 동작 CA_JUMP2 가 없음 ({DisplayName}) — 오름 시간은 원작 높이 시간 0.767초로 계산");
            JumpFx.PlayJump(this);
        }

        void BeginFall()
        {
            _fallFrom2 = _phase == HopPhase.Rise2;
            _phase = HopPhase.Fall;
            _phaseT = 0f;
            _hopFrom = _hopY;
            _fallT0 = _fallT;
            _windowT = 0f;
            // 오름 동작이 끝나면 낙하 동작 (0x4223b0): 2단 뒤 FALL2, 1단 뒤 FALL1. 공중 공격 중이면 공격이 끝날 때 FALL1 (Update)
            if (_oneShotLeft <= 0f) PlayK(_fallFrom2 ? AnimKind.Fall2 : AnimKind.Fall);
        }

        float _hopY;

        void Hop()
        {
            if (_phase == HopPhase.None) return;
            // 원작은 dt 를 0.05 이하로 자름 (0x4154e4 · 0x4158a0). 공중 공격 중에도 점프 시간은 그대로 흐름 (연타로 체공 연장 없음 — 부록 G)
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            _phaseT += dt;
            if (_phase == HopPhase.Rise1)
            {
                _rise1T = _phaseT;
                float t = Mathf.Min(_phaseT, Jump1Curve);
                SetHopHeight(_hopFrom + (Mounted ? Jump1MountHeight : Jump1Height) * Move360Settings.S.JumpHeightScale * Mathf.Log10(1f + 10f * t / Jump1Curve));
                if (_phaseT >= _riseLen) BeginFall();
                return;
            }
            if (_phase == HopPhase.Rise2)
            {
                float t = Mathf.Min(_phaseT, Jump2Time);
                SetHopHeight(_hopFrom + (Mounted ? Jump2MountHeight : Jump2Height) * Move360Settings.S.JumpHeightScale * t / Jump2Time);
                if (_phaseT >= _riseLen) BeginFall();
                return;
            }
            _fallT += dt;
            if (!_airHold) _windowT += dt;
            float y = _hopFrom - FallGravity * (_fallT * _fallT - _fallT0 * _fallT0);
            if (y > 0f) { SetHopHeight(y); return; }
            LandNow();
        }

        // ---- 높이 있는 바닥 (QA-T 2026-11-29): 점프 중 발밑 바닥이 바뀜 · 턱/위층에서 걸어 떨어짐 — LocalPlayer 가 부름
        /// <summary>
        /// 점프 · 낙하 중 루트(땅)가 dy 만큼 올라감(턱 · 상자 위로 들어감) → 모델 높이는 그대로 두고 점프 높이만 그만큼 줄임.
        /// 발이 새 바닥보다 아래가 되면 바로 착지 (원작: 판정 상자 윗면 ± 0.3 에 서기 0x544f40). dy &lt; 0 이면 반대로 높아짐(공중에서 낮은 바닥 위로)
        /// </summary>
        public void ShiftHop(float dy)
        {
            if (!IsJumping || Mathf.Abs(dy) < 1e-5f) return;
            _hopY -= dy; _hopFrom -= dy;
            // 사용자 보고 2026-11-30 「경사에서 점프가 안 됨」(지하수로2 132 · 20132): 점프를 누른 프레임엔 아직 점프 높이가 0 이라
            // 그 프레임 이동으로 발밑이 조금만 올라가도(오르막 경사 · 계단 한 단) 여기서 바로 착지 → 점프가 취소됐음 (경사로 판정 32맵 · 계단 콜라이더 전 맵 공통).
            // 원작은 점프를 상태로만 막고(0x4221ac · 0x4221c8, 33 문서 §3) 시작 높이를 따로 둠(+0x1f6c) — 오르는 중엔 발밑이 원작 서기 여유(± 0.3, 0x544f40) 안에서
            // 올라가도 착지하지 않고 그 높이를 새 시작 높이로 이어 오름. 0.3 넘게 높은 바닥(턱 · 상자 윗면)은 예전처럼 바로 착지
            if (_hopY <= 0f && (_phase == HopPhase.Rise1 || _phase == HopPhase.Rise2) && _hopY > -GhostX.Shared.Data.WalkArea.KeepoutTopMargin)
            {
                _hopFrom -= _hopY;
                SetHopHeight(0f);
                return;
            }
            if (_hopY <= 0f) { LandNow(); return; }
            SetHopHeight(_hopY);
        }

        /// <summary>
        /// 땅에서 걸어 높은 곳 끝을 벗어남(아래 바닥까지 height m) → 원작 낙하 상태(0x4223b0 CA_FALL1, 6.8·t²). 루트는 이미 아래 바닥에 있고 모델만 height 위에서 떨어짐.
        /// 사다리 아래 끝에서 놓을 때도 (원작 0x415f20 → 0x4223b0). 2단 점프는 안 됨(점프로 뜬 게 아님)
        /// </summary>
        public void StartDrop(float height)
        {
            if (_dead || height <= 0.01f) return;
            if (IsJumping) { ShiftHop(-height); return; }
            BeginHopState();
            EndAttack(); EndAirHold();
            _oneShotLeft = 0f;
            _dropFall = true;   // 걸어 떨어짐 — 2단 점프 없음 (DidSecondJump 는 그대로 false → 서버 · 남에게 1단 점프 상태)
            _phase = HopPhase.Fall;
            _hopFrom = height; _fallT = 0f; _fallT0 = 0f;
            SetHopHeight(height);
            _state = MoveState.Jump;
            PlayK(AnimKind.Fall);
        }

        // ---- 사다리 동작 (QA-T 2026-11-29, 원작 중국판 exe 0x422be0 · 0x422030): 캐릭터 CA_CLIMBUP · CA_CLIMBDOWN (탑승 합체 _4),
        //      옆 요괴병기 XA_CLIMBUP · XA_CLIMBDOWN, 위 끝 CA_HANG2JUMP / XA_HANG2JUMP. 동작 세트 = 장착 계열 c1000N/c2000N (없으면 세검 1 — 합체 전 2단 점프와 같은 규칙)
        /// <summary>사다리에 매달려 있는 동안 (발 맞춤 · 대기/달리기 바꾸기 안 함)</summary>
        public bool Climbing { get; private set; }
        string _climbClip;
        static readonly HashSet<string> s_climbErr = new HashSet<string>();

        string PickCharClip(string action)
        {
            if (_anim == null) return null;
            int fam = WeaponFamily > 0 ? WeaponFamily : UnarmedJumpFamily;
            string best = null; int bestRank = int.MaxValue;
            foreach (AnimationState s in _anim)
            {
                var head = s.name.ToUpperInvariant().Split('+')[0];
                if (!head.EndsWith("_" + action, System.StringComparison.Ordinal)) continue;
                bool charSet = s.name.Length >= 7 && s.name[0] == 'c' && s.name[6] == '_';
                int rank = !charSet ? 1 : s.name[5] - '0' == fam ? 0 : s.name[5] == '0' ? 1 : 2;
                if (rank < bestRank || (rank == bestRank && best != null && s.name.Length < best.Length)) { best = s.name; bestRank = rank; }
            }
            return best;
        }

        string ClimbClip(string action)
        {
            string clip = Mounted ? PickCharClip(action + "_4") : null;   // 탑승 합체 중 _4 판 (0x422c8c)
            clip ??= PickCharClip(action);
            if (clip == null && s_climbErr.Add(action + DisplayName))
                Debug.LogError($"[GhostX] 사다리: {DisplayName} 모델에 원작 동작 {action} 클립이 없음 (원작 sap c1000N/c2000N 에는 있음 — 캐릭터 동작 반입 확인)");
            return clip;
        }

        /// <summary>사다리 오르내리기 (원작 0x422be0(방향, 멈춤)): down = CA_CLIMBDOWN, 아니면 CA_CLIMBUP. paused = 위아래 입력이 없어 그 자세로 멈춤</summary>
        public void PlayClimb(bool down, bool paused)
        {
            if (_dead || _anim == null) return;
            if (IsJumping) { _phase = HopPhase.None; SetHopHeight(0f); }
            Climbing = true;
            _oneShotLeft = 0f;
            EndAttack();
            var clip = ClimbClip(down ? "CA_CLIMBDOWN" : "CA_CLIMBUP");
            if (clip != null)
            {
                var st = _anim[clip];
                if (_climbClip != clip || !_anim.IsPlaying(clip)) { st.wrapMode = WrapMode.Loop; _anim.CrossFade(clip, 0.1f, PlayMode.StopAll); _climbClip = clip; }
                st.speed = paused ? 0f : 1f;
            }
            if (_pet != null && _pet.activeSelf && _petAnim != null && !Armed)
            {
                _petBusyUntil = float.MaxValue;   // 따라오기의 XA_STAND · XA_RUN 이 덮지 않게
                var pa = down ? "XA_CLIMBDOWN" : "XA_CLIMBUP";
                if (!IsPlayingNamed(_petAnim, pa)) PlayNamed(_petAnim, pa, WrapMode.Loop);
                foreach (AnimationState s in _petAnim) if (s.enabled && s.name.EndsWith(pa, System.StringComparison.OrdinalIgnoreCase)) s.speed = paused ? 0f : 1f;
            }
        }

        /// <summary>사다리 위 끝에서 올라섬 (원작 0x422030 CA_HANG2JUMP · 요괴병기 XA_HANG2JUMP). 끝나면 대기로. 돌려줌 = 동작 길이(초)</summary>
        public float PlayClimbTop()
        {
            EndClimbState();
            if (_dead || _anim == null) return 0f;
            var clip = ClimbClip("CA_HANG2JUMP");
            float len = 0f;
            if (clip != null)
            {
                var st = _anim[clip];
                st.wrapMode = WrapMode.ClampForever; st.speed = 1f; st.time = 0f;
                _anim.CrossFade(clip, 0.1f, PlayMode.StopAll);
                len = st.length;
                _oneShotLeft = len;   // Update 가 끝나면 대기로 (ReturnToLoop)
                _loopKind = AnimKind.Idle; _state = MoveState.Idle;
            }
            if (_pet != null && _pet.activeSelf && _petAnim != null && !Armed)
                _petBusyUntil = Time.time + PlayNamed(_petAnim, "XA_HANG2JUMP", WrapMode.Once);
            return len;
        }

        /// <summary>사다리를 놓음 (아래 끝 낙하 · 장면 · 맵 이동) — 동작은 부르는 쪽이 (StartDrop · SetState)</summary>
        public void EndClimb()
        {
            if (!Climbing) return;
            EndClimbState();
            _loopKind = AnimKind.Idle; _state = MoveState.Idle;
            ReturnToLoop();
        }

        void EndClimbState()
        {
            Climbing = false;
            if (_climbClip != null && _anim != null && _anim[_climbClip] != null) _anim[_climbClip].speed = 1f;
            _climbClip = null;
            if (_petBusyUntil == float.MaxValue) _petBusyUntil = 0f;
        }

        void LandNow()
        {
            // 착지 (0x422760)
            float fallTime = _fallT;
            _phase = HopPhase.None;
            EndAirHold();
            EndAttack();
            _airStep = 0; _airLastAt = -10f;   // 착지하면 남은 공중 연타 취소
            SetHopHeight(0f);
            if (_dead) return;
            JumpFx.PlayLand(this);
            var land = PlayK(fallTime >= Land2FallTime ? AnimKind.Land2 : AnimKind.Land);
            _oneShotLeft = land > 0f ? Mathf.Min(land, 0.35f) : 0f;   // 착지 후 바로 다시 움직일 수 있게 짧게
            if (land <= 0f) ReturnToLoop();
        }

        // ---- 띄우기 (원작 넉백 패킷 — 중국판 exe 0x524d50·0x523900·0x522ed0). 값(어느 스킬·높이·시간)은 서버 skill_knock.csv
        //   T = 시간, H = 높이(정수), r = 남은 시간 (처음 T).
        //   매 프레임 r −= dt, u = r < 0.75T ? r/T/1.5 : (T−r)/T×2, 몸 높이 = 5·H·(u − u²)  → 앞 1/4 동안 1.25H 까지 오르고 뒤 3/4 동안 내려옴
        //   체공 중 또 맞으면: 내려오는 중(r < 0.75T)이면 r = T − r/3, 오르는 중이면 그대로 (0x524e44~0x524eaa)
        //   동작 = MA_KB (없으면 피격 동작). 착지(r = 0) 하면 높이 0, 다음 동작은 평소대로
        float _kbT, _kbLeft, _kbH;

        /// <summary>띄우기 남은 시간(초) — 처치된 몬스터가 내려온 뒤 사라지게 (TownController.OnDie)</summary>
        public float KnockLeft => _kbLeft;

        public void KnockUp(float height, float seconds)
        {
            if (Kind != EntityKind.Monster || height <= 0f || seconds <= 0f) return;
            _kbT = seconds; _kbH = height;
            if (_kbLeft <= 0f) _kbLeft = seconds;
            else if (0.75f * seconds > _kbLeft) _kbLeft = seconds - _kbLeft / 3f;
            if (!_dead) PlayOnce(AnimKind.MonKb);
        }

        void KnockTick()
        {
            if (_kbLeft <= 0f) return;
            _kbLeft -= Time.deltaTime;
            if (_kbLeft <= 0f) { _kbLeft = 0f; SetHopHeight(0f); return; }
            float u = _kbLeft < 0.75f * _kbT ? _kbLeft / _kbT / 1.5f : (_kbT - _kbLeft) / _kbT * 2f;
            SetHopHeight(5f * _kbH * (u - u * u));
        }

        void SetHopHeight(float y)
        {
            _hopY = y;
            var model = ModelT;   // QA-51 캐시
            float baseY = _modelBaseY;
            if (model == null) { model = transform.Find("Model (캡슐)"); baseY = model != null ? model.localScale.y : 0f; }
            if (model == null) return;
            var lp = model.localPosition;
            model.localPosition = new Vector3(lp.x, baseY + y, lp.z);
        }

        void Update()
        {
            Hop();
            KnockTick();
            UpdateArmed();
            UpdateReadyTimeout();
            if (_oneShotLeft <= 0f) return;
            _oneShotLeft -= Time.deltaTime;
            if (_oneShotLeft > 0f || _dead) return;
            bool skillEnded = _skillCasting;
            EndAttack();
            // 공중 공격이 끝나면 그 자리(점프 곡선)에서 낙하 동작. 원작 0x41c7eb → 0x4223b0 은 상태 0x14(점프 공격)에서 오면 CA_FALL1 (33 §8) 이지만
            // **사용자 결정 J2 (2026-11-28)**: JATK 끝 자세와 차이가 커서 튀어 보임 → CA_FALL2 로 (탑승 합체는 Eff 가 FALL2_4). 착지 규칙(0.9초 → LANDING2)은 그대로
            if (IsJumping) { EndAirHold(); PlayK(AnimKind.Fall2); }
            else if (skillEnded && _hitQueued) PlayHitClip();   // 스킬 중 맞은 보통 피격 → 스킬이 끝난 뒤 CA_ATKD (원작 0x422ed0)
            else { _hitQueued = false; ReturnToLoop(); }
        }

        /// <summary>지금 장착한 요괴병기 아이템 ID (모델·초상 기준)</summary>
        public int WeaponItemId { get; private set; }

        /// <summary>
        /// 손에 드는 무기와 옆에 떠 있는 요괴병기 본체 — **장착한 요괴병기 ID 의 원작 모델** (WeaponLook, 2026-11-26 계열 대표 → ID 별).
        /// 원작 부착: 무기 모델을 캐릭터 뼈의 자식으로, pos·scale 만 (회전 보정 없음, 무기 루트 Dummy01 회전은 쓰지 않음).
        /// 모델이 반입되지 않았으면 다른 모델로 대신하지 않고 Console 오류.
        /// </summary>
        public void SetWeapon(int familyId, int weaponItemId, ModelCatalog weapons)
        {
            if (familyId == WeaponFamily && weaponItemId == WeaponItemId) return;
            ResetWeaponForm(restoreAttach: false);   // #23 무기가 바뀌면 형태 끝 (부품은 아래에서 새로 만듦)
            bool familyChanged = familyId != WeaponFamily;
            WeaponFamily = familyId;
            WeaponItemId = weaponItemId;
            if (familyId <= 0) Armed = false;   // 무기를 빼면 소환할 것도 없음
            if (familyChanged)
            {
                _picks.Clear();   // 동작 세트가 계열을 따라 바뀜 (c1000<계열>)
                _picksUnarmedJump.Clear();
                _picksForm.Clear();
                _comboLen = -1; _comboStep = 0;
                if (!_dead && !IsJumping && _oneShotLeft <= 0f) PlayK(_loopKind);
            }
            foreach (var w in _weaponParts) if (w != null) Destroy(w);
            _weaponParts.Clear();
            SetMountPart(null, null);
            if (_pet != null) { Destroy(_pet); _pet = null; _petAnim = null; }
            if (weapons == null || Kind != EntityKind.Player || weaponItemId <= 0) return;
            var model = transform.Find("Model");
            if (model == null) return;
            BuildPet(weaponItemId, weapons);

            foreach (var part in WeaponLook.For(weaponItemId))
            {
                var prefab = weapons.Find(part.Model);
                if (prefab == null)
                {
                    Debug.LogError($"[GhostX] 요괴병기 {weaponItemId} 손 무기 모델 {part.Model} 이 무기 카탈로그에 없음 → 메뉴 GhostX/Client/무기 모델 반입");
                    continue;
                }
                // 뼈 없음(탑승) = 원작은 탈것과 캐릭터가 같은 원점 → 캐릭터 모델 원점(Model)에 붙임 (2026-11-27 ATTACH2: 예전엔 루트라
                // 점프(SetHopHeight)·발 맞춤으로 Model 만 오르면 탈것이 땅에 남았음). part.Pos 는 Unity 축 값 (WeaponLook.Part.Pos)
                var parent = string.IsNullOrEmpty(part.Bone) ? model : FindDeep(model, part.Bone);
                if (parent == null) { Debug.LogWarning($"[GhostX] 무기 뼈 '{part.Bone}' 없음 ({DisplayName})"); continue; }

                var go = Instantiate(prefab, parent);
                go.name = "Weapon " + part.Model;
                go.transform.localPosition = part.Pos;
                go.transform.localRotation = Quaternion.identity;
                go.transform.localScale = part.Scale;
                if (go.transform.childCount == 1)
                {
                    var root = go.transform.GetChild(0);
                    if (root.name.StartsWith("Dummy")) { root.localRotation = Quaternion.identity; root.localPosition = Vector3.zero; }
                }
                if (_toon != null) ToToon(go, _toon);
                foreach (var smr in go.GetComponentsInChildren<SkinnedMeshRenderer>(true)) smr.updateWhenOffscreen = true;
                var anim = go.GetComponentInChildren<Animation>(true);
                if (anim != null) { anim.playAutomatically = false; anim.Stop(); }
                foreach (var c in go.GetComponentsInChildren<Collider>(true)) Destroy(c);
                _weaponParts.Add(go);
                if (familyId == MountFamily && string.IsNullOrEmpty(part.Bone)) SetMountPart(go, anim);   // #59 탈것 = 뼈 없는 부품 (CharacterView.Mount.cs)
            }
            PoseWeaponRest();   // 2026-12-02 용아 뒤집힘: 바인드 자세(동작 키와 Dummy01 90° 다름)로 보이지 않게 원작 쉬는 자세 XA_STAND 로
            ApplyArmedVisibility(!_dead);
        }

        static readonly HashSet<string> s_weaponRestMissing = new HashSet<string>();

        /// <summary>
        /// 손 무기를 원작 쉬는 자세 XA_STAND 로 (2026-12-02 「용아(너클) 합체 뒤집힘」).
        /// 원작 (중국판 hmzy.exe): 요괴병기 개체 상태 갱신 0x432090 — 합체 상태(+0x1e73 = 1, tran_arm 0x41d588 에서 켬)면
        /// 0x432124 에서 무기에 XA_STAND (0x509e30, 반복 인자 0). 무기 glb 의 바인드 자세는 동작 키와 다름
        /// (예 xa50001 용아 Dummy01 바인드 0° ↔ 모든 XA_* 키 90°) → 동작 없이 보이면 무기가 돌아가 보임.
        /// 동작이 하나도 없는 부품(xb·xc 대부분 — 원작도 sap 없음)은 그대로. 동작은 있는데 XA_STAND 가 없으면 모델마다 Error 한 번.
        /// </summary>
        void PoseWeaponRest()
        {
            foreach (var w in _weaponParts)
            {
                if (w == null) continue;
                var a = w.GetComponentInChildren<Animation>(true);
                if (a == null || a.GetClipCount() == 0) continue;
                if (PlayNamed(a, "XA_STAND", WrapMode.ClampForever) <= 0f && s_weaponRestMissing.Add(w.name))
                    Debug.LogError($"[GhostX] 손 무기 {w.name} 에 쉬는 자세 XA_STAND 동작이 없음 → 바인드 자세로 보임(무기가 돌아가 보일 수 있음). 무기 glb 동작 확인");
            }
        }

        // ------------------------------------------------------------------ 요괴병기 합체 전 ↔ 합체 (원작)
        // 합체 전: 요괴병기 본체(xp)가 캐릭터 옆 공중에 떠서 따라다니고 캐릭터는 맨손 자세(CA_STAND·CA_RUN). 공격 없음.
        // 합체(Tab): 캐릭터 CA_X_ARMS + 무기 XA_ARMS + 본체 XA_ARMS(끝까지 재생 후 사라짐) → 무기 든 자세(CA_X_STAND·CA_X_RUN).
        // 해제(Tab): 캐릭터 CA_X_PET + 무기 XA_PET(사라짐) + 본체 XA_PET(머리 위에서 내려옴).
        // 근거: 01.Rebuild/03.원작_동작_분석/02-요괴병기_동작.md
        /// <summary>
        /// 합체 전 요괴병기 자리 (캐릭터 기준). 원작 이벤트 씬 petpos 집계: 높이 발 +1.0m (103건),
        /// 수평 x·z 각 0.5m 대각선이 가장 흔함 (확인). 앞/뒤 쪽은 뒤쪽 옆으로 보임 (추정)
        /// </summary>
        static readonly Vector3 PetOffset = new Vector3(0.5f, 1.0f, -0.5f);
        const float WeaponVanish = 0.5f;

        public bool Armed { get; private set; }
        GameObject _pet;
        Animation _petAnim;
        float _petHideAt = -1f, _weaponHideAt = -1f, _petBusyUntil;
        Vector3 _petVel;

        void BuildPet(int weaponItemId, ModelCatalog weapons)
        {
            var name = WeaponLook.PetModel(weaponItemId);
            var prefab = name != null ? weapons.Find(name) : null;
            if (prefab == null)
            {
                if (name != null) Debug.LogError($"[GhostX] 요괴병기 본체 모델 {name} 이 무기 카탈로그에 없음 → 메뉴 GhostX/Client/무기 모델 반입");
                return;
            }
            _pet = Instantiate(prefab, transform.parent);
            _pet.name = $"Yokai {name} ({DisplayName})";
            _pet.transform.localScale = WeaponLook.PetScale(weaponItemId);   // 원작 xplist scale (예: 마사무네 1.1)
            if (_toon != null) ToToon(_pet, _toon);
            foreach (var smr in _pet.GetComponentsInChildren<SkinnedMeshRenderer>(true)) smr.updateWhenOffscreen = true;
            foreach (var c in _pet.GetComponentsInChildren<Collider>(true)) Destroy(c);
            _petAnim = _pet.GetComponentInChildren<Animation>(true);
            if (_petAnim != null) _petAnim.playAutomatically = false;
            _pet.transform.SetPositionAndRotation(PetSpot(), transform.rotation);
            PlayNamed(_petAnim, "XA_STAND", WrapMode.Loop);   // 위아래 흔들림은 XA_STAND 에 들어 있음 (원작)
        }

        /// <summary>
        /// 장면 연출용 요괴병기 자리 덮어쓰기 (월드 좌표). null 이면 평소 규칙(PetOffset).
        /// 캐릭터 선택 로비처럼 동작 클립이 몸을 루트에서 떨어뜨려 옮기는 곳에서만 씀 (LobbyStage)
        /// </summary>
        public Vector3? PetWorldOverride;

        Vector3 PetSpot() => PetWorldOverride ?? transform.position + transform.rotation * PetOffset;

        /// <summary>뼈 이름으로 모델 안 Transform 찾기 (로비 연출용)</summary>
        public Transform FindBone(string name)
        {
            var model = transform.Find("Model");
            return model != null ? FindDeep(model, name) : null;
        }

        // ---- 합체·해제 중 잠금 (사용자 규칙 2026-11-25: 합체·해제 동작 중에는 방향 입력·점프·공격·스킬·줍기·출구·Tab 재입력 모두 무시)
        // 원작 중국판 exe: 합체 0x4328a0 / 해제 0x432b40 둘 다 CA_X_ARMS·CA_X_PET 를 상태 0x1d 로 걸고(0x432a7b·0x432d20 push 0x1d → 0x4181a0),
        // 달리기 시작(0x41f618)은 상태 1·0xd·0xc 에서만 → 합체·해제 동작이 끝날 때까지 이동 불가 (확인). 잠금 길이 = 동작 클립 길이
        float _armLockUntil = -1f;

        /// <summary>합체·해제 동작 중 (입력·이동 잠금)</summary>
        public bool IsTransforming => Kind == EntityKind.Player && !_dead && Time.time < _armLockUntil;

        /// <summary>소환(true)·회수(false). animate=false 면 연출 없이 바로 (입장·다른 사람 처음 보일 때)</summary>
        public void SetArmed(bool armed, bool animate)
        {
            if (Kind != EntityKind.Player) return;
            if (armed && WeaponFamily <= 0) armed = false;
            if (Armed == armed) return;
            ResetWeaponForm(restoreAttach: true);   // #23 합체 = 보통 형태에서 시작, 해제 = 형태 끝 (원작 tran_arm → 요괴병기 상태 1, 0x41d588)
            Armed = armed;
            _combatReady = false;   // 합체·해제는 전투 대기를 끝냄
            _petHideAt = _weaponHideAt = _weaponShowAt = -1f;
            ResetWeaponGrow();
            bool show = !_dead && _anim != null;
            if (!animate || !show)
            {
                _armLockUntil = -1f;
                if (armed) PoseWeaponRest();   // 연출 없이 합체(입장 · 남이 처음 보일 때) = 원작 합체 상태 무기 XA_STAND (0x432124). 해제 동작 끝 자세가 남지 않게
                ApplyArmedVisibility(!_dead);
                if (!_dead && !IsJumping && _oneShotLeft <= 0f) PlayK(_loopKind);
                return;
            }
            if (armed)
            {
                // 원작 (중국판 exe 합체 함수 0x4328a0): 발밑에 gx_arm 이펙트 + 본체 XA_ARMS + 캐릭터 CA_X_ARMS.
                // 무기는 tran_arm 시각에 손에 생기고(0x41d3c8) 0 에서 자라남 (영상, SummonFx). 근거: 02-요괴병기_동작.md
                SummonFx.PlayArm(transform, WeaponFamily);
                // 원작 0x432aa5: c_combine_<계열> 음량 0.9 (동작 시작과 같은 때, 함수가 직접 냄 — QA-50). 탑승(4)은 원작 파일이 없어 공용 c_combine (예전 규칙 그대로)
                GhostX.Client.Audio.GxAudio.Play(GhostX.Client.Audio.GxAudio.Has($"c_combine_{WeaponFamily}") ? $"c_combine_{WeaponFamily}" : "c_combine", 0.9f, transform.position);
                SetWeaponPartsVisible(false);
                ResetWeaponGrow();
                _weaponShowAt = Time.time + SummonFx.TranArm(WeaponFamily);
                if (_pet != null)
                {
                    _pet.SetActive(true);
                    _petHideAt = Time.time + PlayNamed(_petAnim, "XA_ARMS", WrapMode.Once);   // 원작: 본체 XA_ARMS 1.0초 끝까지
                }
                if (!IsJumping) { EndAttack(); PlayOnce(AnimKind.Summon); _armLockUntil = Time.time + _oneShotLeft; }
                SummonStarted?.Invoke(this);
            }
            else
            {
                // 원작: 발밑 gx_disarm 이펙트, 무기는 CA_X_PET 의 tran_pet 시각에 사라짐 (sap 이벤트)
                SummonFx.PlayDisarm(transform, WeaponFamily);
                // 원작 해제 0x432d5c~0x432d7c: c_free 음량 0.9 (QA-50 — 예전엔 빠져 해제 때 소리가 없었음). 파일 없으면 GxAudio 가 Error 로그
                GhostX.Client.Audio.GxAudio.Play("c_free", 0.9f, transform.position);
                _weaponShowAt = -1f;
                ResetWeaponGrow();
                // ClampForever: Once 는 끝에서 Unity 가 상태를 끄고 첫 프레임으로 되돌려 tran_pet 전 한순간 다른 자세가 보일 수 있음 (2026-12-02)
                foreach (var w in _weaponParts) PlayNamed(w.GetComponentInChildren<Animation>(true), "XA_PET", WrapMode.ClampForever);
                _weaponHideAt = Time.time + SummonFx.TranPet(WeaponFamily);
                if (_pet != null)
                {
                    _pet.SetActive(true);
                    _pet.transform.SetPositionAndRotation(PetSpot(), transform.rotation);
                    _petBusyUntil = Time.time + PlayNamed(_petAnim, "XA_PET", WrapMode.Once);
                }
                if (!IsJumping) { EndAttack(); PlayOnce(AnimKind.Unsummon); _armLockUntil = Time.time + _oneShotLeft; }
            }
        }

        void ApplyArmedVisibility(bool alive)
        {
            SetWeaponPartsVisible(alive && Armed && _weaponShowAt < 0f);   // 합체 연출 중이면 tran_arm 전까지 숨김
            if (_pet != null) _pet.SetActive(alive && !Armed);
        }

        void SetWeaponPartsVisible(bool v)
        {
            foreach (var w in _weaponParts)
                if (w != null) foreach (var r in w.GetComponentsInChildren<Renderer>(true)) r.enabled = v;
        }

        // ---- 합체 연출 (FIX-C): 무기가 tran_arm 에 손에 나타나 자라남
        /// <summary>합체 연출이 시작될 때 (FollowCamera 가 본인 캐릭터면 카메라 확대 연출을 붙임)</summary>
        public event System.Action<CharacterView> SummonStarted;
        float _weaponShowAt = -1f, _growStart = -1f;
        readonly Dictionary<GameObject, Vector3> _weaponBaseScale = new Dictionary<GameObject, Vector3>();

        void ResetWeaponGrow()
        {
            _growStart = -1f;
            foreach (var w in _weaponParts)
                if (w != null && _weaponBaseScale.TryGetValue(w, out var s)) w.transform.localScale = s;
        }

        void UpdateWeaponGrow()
        {
            if (_weaponShowAt >= 0f && Time.time >= _weaponShowAt)
            {
                _weaponShowAt = -1f;
                if (Armed && !_dead)
                {
                    foreach (var w in _weaponParts)
                        if (w != null && !_weaponBaseScale.ContainsKey(w)) _weaponBaseScale[w] = w.transform.localScale;
                    SetWeaponPartsVisible(true);
                    // 2026-12-02 「용아(너클) 합체 뒤집힘」: 예전 WrapMode.Once → 클립이 끝나는 순간 Unity 가 상태를 끄고 시각을 처음으로 되돌려
                    // 무기가 XA_ARMS 첫 프레임 자세로 돌아감(용아 xa50001 Dummy02 90° · 50010/50015/50016/50018/50020 등 170~180° — 너클 XA_ARMS 2.5초라
                    // tran_arm 0.67 + 2.5 = 합체 잠금이 풀리는 3.17초에 바뀌어 "대쉬 · 공격 · 스킬 뒤 뒤집힘"으로 보였음).
                    // 원작(0x41d55f → 0x509e30 반복 인자 0) 다음 무기 동작은 합체 상태 XA_STAND(0x432124). XA_ARMS 끝 = XA_STAND 첫 프레임(xa50001 0° 확인)이라
                    // ClampForever 로 끝 자세를 유지하면 원작 쉬는 자세와 같음 (원작 엔진이 반복 0 클립 끝을 잡는지는 추정)
                    foreach (var w in _weaponParts) PlayNamed(w.GetComponentInChildren<Animation>(true), "XA_ARMS", WrapMode.ClampForever);
                    _growStart = Time.time;
                }
            }
            if (_growStart < 0f) return;
            float g = SummonFx.Grow((Time.time - _growStart) / SummonFx.GrowTime);
            foreach (var w in _weaponParts)
                if (w != null && _weaponBaseScale.TryGetValue(w, out var s)) w.transform.localScale = s * Mathf.Max(g, 0.001f);
            if (g >= 1f) _growStart = -1f;
        }

        void UpdateArmed()
        {
            UpdateWeaponGrow();
            UpdateWeaponForm();   // #23 형태 전환 comb · sepr 이벤트 (CharacterView.WeaponForm.cs)
            if (_petHideAt >= 0f && Time.time >= _petHideAt) { _petHideAt = -1f; if (_pet != null && Armed) _pet.SetActive(false); }
            if (_weaponHideAt >= 0f && Time.time >= _weaponHideAt) { _weaponHideAt = -1f; if (!Armed) SetWeaponPartsVisible(false); }
            if (_pet == null || !_pet.activeSelf || Armed) return;

            // 요괴병기 본체 따라오기: 캐릭터 옆 자리로 부드럽게, 멀어지면 달리기 동작
            var t = _pet.transform;
            var goal = PetSpot();
            var before = t.position;
            if ((goal - before).sqrMagnitude > 400f) t.position = goal;   // 순간이동·맵 이동
            else t.position = Vector3.SmoothDamp(before, goal, ref _petVel, 0.25f);
            t.rotation = Quaternion.Slerp(t.rotation, transform.rotation, 10f * Time.deltaTime);
            if (Time.time < _petBusyUntil || _petAnim == null) return;
            bool moving = _petVel.sqrMagnitude > 0.5f;
            var want = moving ? "XA_RUN" : "XA_STAND";
            if (!IsPlayingNamed(_petAnim, want)) Move360CrossFadeNamed(_petAnim, want, Move360Settings.S.PetAnimBlend);   // MOVE360: 섞어 넘김 (예전 바로 바뀜)
        }

        /// <summary>MOVE360: 이름이 suffix 로 끝나는 반복 클립으로 섞어 넘김 (요괴병기 본체 대기 ↔ 달리기). 앞 동작이 없으면 바로 재생</summary>
        static void Move360CrossFadeNamed(Animation a, string suffix, float fade)
        {
            if (a == null) return;
            foreach (AnimationState s in a)
            {
                if (!s.name.EndsWith(suffix, System.StringComparison.OrdinalIgnoreCase)) continue;
                s.wrapMode = WrapMode.Loop;
                if (!s.enabled) s.time = 0f;
                if (fade > 0f && a.isPlaying) a.CrossFade(s.name, fade, PlayMode.StopAll);
                else { a.Stop(); a.Play(s.name); }
                return;
            }
        }

        /// <summary>이름이 suffix 로 끝나는 클립 재생, 길이(초) 돌려줌 (없으면 0)</summary>
        static float PlayNamed(Animation a, string suffix, WrapMode wrap)
        {
            if (a == null) return 0f;
            foreach (AnimationState s in a)
            {
                if (!s.name.EndsWith(suffix, System.StringComparison.OrdinalIgnoreCase)) continue;
                s.wrapMode = wrap;
                a.Stop();
                s.time = 0f;
                a.Play(s.name);
                return s.length;
            }
            return 0f;
        }

        static bool IsPlayingNamed(Animation a, string suffix)
        {
            foreach (AnimationState s in a)
                if (s.enabled && s.name.EndsWith(suffix, System.StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        void OnDestroy()
        {
            if (_pet != null) Destroy(_pet);
            if (_shoeBake != null) Destroy(_shoeBake);
        }

        static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name) return t;
            for (int i = 0; i < t.childCount; i++)
            {
                var r = FindDeep(t.GetChild(i), name);
                if (r != null) return r;
            }
            return null;
        }

        /// <summary>서버 방향(0~359, 0 = +Z, 시계 방향 = Unity Y 회전)</summary>
        public static Quaternion DirToRotation(float dir) => Quaternion.Euler(0f, dir, 0f);
        public static short RotationToDir(Quaternion q) => (short)(((Mathf.RoundToInt(q.eulerAngles.y) % 360) + 360) % 360);

        static readonly string[] BaseTexProps = { "baseColorTexture", "_BaseMap", "_MainTex" };
        static readonly string[] BaseColorProps = { "baseColorFactor", "_BaseColor", "_Color" };

        /// <summary>glTFast 머티리얼 → GX_Toon (룩뎁 LookdevSampleImporter.ToToon 과 같은 규칙, 런타임판)</summary>
        internal static void ToToon(GameObject model, Shader toon)
        {
            foreach (var r in model.GetComponentsInChildren<Renderer>(true))
            {
                var src = r.sharedMaterials;
                var dst = new Material[src.Length];
                for (int i = 0; i < src.Length; i++)
                {
                    var s = src[i];
                    if (s == null) continue;
                    if (s.shader == toon) { dst[i] = s; continue; }
                    if (!s_toonCache.TryGetValue(s, out var m))
                    {
                        m = new Material(toon) { name = s.name + " (GX_Toon)" };
                        // 원작 glb 텍스처 → 03.업스케일 판 (무기·요괴병기 본체·몬스터 카탈로그의 짝, 없으면 ModelCatalog 가 Error)
                        foreach (var p in BaseTexProps)
                            if (s.HasProperty(p) && s.GetTexture(p) != null) { m.SetTexture("_BaseMap", ModelCatalog.HiRes(s.GetTexture(p))); break; }
                        foreach (var p in BaseColorProps)
                            if (s.HasProperty(p)) { m.SetColor("_BaseColor", s.GetColor(p)); break; }
                        bool clip = s.IsKeywordEnabled("_ALPHATEST_ON") || s.renderQueue >= 2450;
                        m.SetFloat("_AlphaClip", clip ? 1f : 0f);
                        m.SetFloat("_Cutoff", s.HasProperty("alphaCutoff") ? s.GetFloat("alphaCutoff") : 0.5f);
                        if (clip) m.EnableKeyword("_ALPHATEST_ON");
                        m.SetFloat("_OutlineOn", 1f);
                        s_toonCache[s] = m;
                    }
                    dst[i] = m;
                }
                r.sharedMaterials = dst;
            }
        }
    }
}
