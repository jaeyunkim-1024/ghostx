using System.Collections.Generic;
using GhostX.Shared.Net;
using UnityEngine;

namespace GhostX.Client.View
{
    /// <summary>
    /// 개체 겉모습: 플레이어 = 성별 모델(룩뎁 샘플 glb), 몬스터 = monsters.csv model 의 원작 glb(ModelCatalog),
    /// 없으면 캡슐. GX_Toon 머티리얼, 반복 동작(대기·달리기) + 한 번 동작(공격·피격·사망).
    /// 위치·회전은 LocalPlayer / RemoteEntity 가 이 오브젝트(루트)에 준다. 클릭 선택용 트리거 콜라이더를 단다.
    /// </summary>
    public sealed class CharacterView : MonoBehaviour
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

        /// <summary>몬스터: 원작 모델 (없으면 초록 캡슐, 보스는 크게)</summary>
        public static CharacterView CreateMonster(EntityInfo info, ModelCatalog catalog, Shader toon, Transform parent)
        {
            var prefab = catalog != null ? catalog.Find(info.Model) : null;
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
            float top = 1.8f, radius = 0.5f;
            if (rs.Length > 0)
            {
                var b = rs[0].bounds;
                for (int i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);
                top = Mathf.Clamp(b.max.y - transform.position.y, 0.8f, 12f);
                radius = Mathf.Clamp(Mathf.Max(b.extents.x, b.extents.z), 0.35f, 4f);
            }
            NameHeight = top + 0.3f;
            Radius = radius;
            var col = gameObject.AddComponent<CapsuleCollider>();
            col.isTrigger = true;
            col.center = new Vector3(0f, top * 0.5f, 0f);
            col.height = top;
            col.radius = Mathf.Min(radius, top * 0.5f);
        }

        List<string> Picks(AnimKind k)
        {
            if (!_picks.TryGetValue(k, out var l)) { l = AnimClipPicker.PickFor(_anim, k); _picks[k] = l; }
            return l;
        }

        /// <summary>대기/달리기 (한 번 동작 중이면 끝난 뒤 이 상태로 돌아감)</summary>
        public void SetState(MoveState s)
        {
            if (_dead) return;
            if (s == MoveState.Jump)
            {
                if (_state != MoveState.Jump) StartHop();
                _state = s;
                return;
            }
            var k = s == MoveState.Run ? AnimKind.Run : AnimKind.Idle;
            if (s == _state && _oneShotLeft <= 0f) return;
            _state = s;
            _loopKind = k;
            if (_oneShotLeft > 0f && k == AnimKind.Idle) return;   // 공격 모션 중 대기로 바뀌면 끝까지 보여줌
            _oneShotLeft = 0f;
            AnimClipPicker.Play(_anim, Picks(k), k);
        }

        /// <summary>공격·피격 한 번 재생 (사망 중이면 무시)</summary>
        public void PlayOnce(AnimKind k)
        {
            if (_dead || _anim == null) return;
            var len = AnimClipPicker.Play(_anim, Picks(k), k);
            _oneShotLeft = len > 0f ? len : 0f;
        }

        public void PlayDie()
        {
            if (_dead) return;
            _dead = true;
            _oneShotLeft = 0f;
            AnimClipPicker.Play(_anim, Picks(AnimKind.Die), AnimKind.Die);
        }

        /// <summary>이미 죽어 있는 개체로 생성될 때 (모델 숨김)</summary>
        public void SetDeadImmediate()
        {
            _dead = true;
            SetModelVisible(false);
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
        }

        // ---- 점프 (원작 키 S). 높이는 모델만 띄우는 연출 — 위치·판정은 평면 그대로
        public const float JumpDuration = 0.6f;
        public const float JumpHeight = 1.2f;
        float _hopT = -1f;
        public bool IsJumping => _hopT >= 0f;

        void StartHop()
        {
            if (_dead) return;
            _hopT = 0f;
            var len = AnimClipPicker.Play(_anim, Picks(AnimKind.Jump), AnimKind.Jump);
            _oneShotLeft = len > 0f ? Mathf.Min(len, JumpDuration) : 0f;
        }

        void Hop()
        {
            if (_hopT < 0f) return;
            _hopT += Time.deltaTime;
            var model = transform.Find("Model");
            float baseY = 0f;
            if (model == null) { model = transform.Find("Model (캡슐)"); baseY = model != null ? model.localScale.y : 0f; }
            float t = Mathf.Clamp01(_hopT / JumpDuration);
            float y = 4f * JumpHeight * t * (1f - t);
            if (model != null)
            {
                var lp = model.localPosition;
                model.localPosition = new Vector3(lp.x, baseY + y, lp.z);
            }
            if (t >= 1f) _hopT = -1f;
        }

        void Update()
        {
            Hop();
            if (_oneShotLeft <= 0f) return;
            _oneShotLeft -= Time.deltaTime;
            if (_oneShotLeft <= 0f && !_dead) AnimClipPicker.Play(_anim, Picks(_loopKind), _loopKind);
        }

        /// <summary>
        /// 손에 드는 무기 (요괴병기 계열별 원작 대표 무기, WeaponLook). 장비를 바꿔 계열이 달라지면 다시 부른다.
        /// 원작 부착: 무기 모델을 캐릭터 뼈의 자식으로, pos·scale 만 (회전 보정 없음, 무기 루트 Dummy01 회전은 쓰지 않음).
        /// 캡슐(모델 없음)이거나 무기 모델이 반입되지 않았으면 그리지 않는다.
        /// </summary>
        public void SetWeapon(int familyId, ModelCatalog weapons)
        {
            if (familyId == WeaponFamily) return;
            WeaponFamily = familyId;
            foreach (var w in _weaponParts) if (w != null) Destroy(w);
            _weaponParts.Clear();
            if (weapons == null || Kind != EntityKind.Player) return;
            var model = transform.Find("Model");
            if (model == null) return;

            foreach (var part in WeaponLook.For(familyId))
            {
                var prefab = weapons.Find(part.Model);
                if (prefab == null) continue;
                var parent = string.IsNullOrEmpty(part.Bone) ? transform : FindDeep(model, part.Bone);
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
                if (_dead) foreach (var r in go.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
                _weaponParts.Add(go);
            }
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
        static void ToToon(GameObject model, Shader toon)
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
                        foreach (var p in BaseTexProps)
                            if (s.HasProperty(p) && s.GetTexture(p) != null) { m.SetTexture("_BaseMap", s.GetTexture(p)); break; }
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
