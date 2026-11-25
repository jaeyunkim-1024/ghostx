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
            k = Eff(k);
            if (!_picks.TryGetValue(k, out var l)) { l = AnimClipPicker.PickFor(_anim, k, Mathf.Max(0, WeaponFamily)); _picks[k] = l; }
            return l;
        }

        /// <summary>요괴병기를 든 상태면 대기·달리기를 무기 든 자세로</summary>
        AnimKind Eff(AnimKind k)
        {
            if (Kind != EntityKind.Player || !Armed) return k;
            return k == AnimKind.Idle ? AnimKind.ArmedIdle : k == AnimKind.Run ? AnimKind.ArmedRun : k;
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
            if (IsJumping) { _state = s; _loopKind = k; return; }   // 공중에서는 착지 뒤에 반영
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
            if (IsJumping && (k == AnimKind.Attack || k == AnimKind.Attack2 || k == AnimKind.Attack3)) k = AnimKind.JumpAttack;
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
            ApplyArmedVisibility(v);
        }

        // ---- 점프 (원작 키 S): 원작 클립 CA_JUMP1(도약) → CA_FALL1(낙하) → CA_LANDING1(착지).
        // 공중에서 공격하면 CA_X_JATK_1 (원작 점프 공격). 높이는 모델만 띄우는 연출 — 위치·판정은 평면 그대로
        public const float JumpHeight = 1.2f;
        const float MinHalf = 0.28f, MaxHalf = 0.55f;
        float _hopT = -1f, _half = 0.4f;
        bool _falling;
        public bool IsJumping => _hopT >= 0f;

        void StartHop()
        {
            if (_dead) return;
            _hopT = 0f;
            _falling = false;
            _oneShotLeft = 0f;
            var up = AnimClipPicker.Play(_anim, Picks(AnimKind.JumpUp), AnimKind.JumpUp);
            _half = Mathf.Clamp(up > 0f ? up : 0.4f, MinHalf, MaxHalf);   // 오르는 시간 = 도약 클립 길이
        }

        void Hop()
        {
            if (_hopT < 0f) return;
            _hopT += Time.deltaTime;
            float total = _half * 2f;
            float t = Mathf.Clamp01(_hopT / total);
            SetHopHeight(4f * JumpHeight * t * (1f - t));

            if (!_falling && _hopT >= _half)
            {
                _falling = true;
                if (_oneShotLeft <= 0f) AnimClipPicker.Play(_anim, Picks(AnimKind.Fall), AnimKind.Fall);
            }
            if (t >= 1f)
            {
                _hopT = -1f;
                SetHopHeight(0f);
                if (_dead) return;
                var land = AnimClipPicker.Play(_anim, Picks(AnimKind.Land), AnimKind.Land);
                _oneShotLeft = land > 0f ? Mathf.Min(land, 0.35f) : 0f;   // 착지 후 바로 다시 움직일 수 있게 짧게
                if (land <= 0f) AnimClipPicker.Play(_anim, Picks(_loopKind), _loopKind);
            }
        }

        void SetHopHeight(float y)
        {
            var model = transform.Find("Model");
            float baseY = 0f;
            if (model == null) { model = transform.Find("Model (캡슐)"); baseY = model != null ? model.localScale.y : 0f; }
            if (model == null) return;
            var lp = model.localPosition;
            model.localPosition = new Vector3(lp.x, baseY + y, lp.z);
        }

        void Update()
        {
            Hop();
            UpdateArmed();
            if (_oneShotLeft <= 0f) return;
            _oneShotLeft -= Time.deltaTime;
            if (_oneShotLeft > 0f || _dead) return;
            if (IsJumping) AnimClipPicker.Play(_anim, Picks(AnimKind.Fall), AnimKind.Fall);   // 공중 공격이 끝나면 낙하 자세
            else AnimClipPicker.Play(_anim, Picks(_loopKind), _loopKind);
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
            if (familyId <= 0) Armed = false;   // 무기를 빼면 소환할 것도 없음
            _picks.Clear();   // 동작 세트가 계열을 따라 바뀜 (c1000<계열>)
            if (!_dead && !IsJumping && _oneShotLeft <= 0f) AnimClipPicker.Play(_anim, Picks(_loopKind), _loopKind);
            foreach (var w in _weaponParts) if (w != null) Destroy(w);
            _weaponParts.Clear();
            if (_pet != null) { Destroy(_pet); _pet = null; _petAnim = null; }
            if (weapons == null || Kind != EntityKind.Player) return;
            var model = transform.Find("Model");
            if (model == null) return;
            BuildPet(familyId, weapons);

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
                _weaponParts.Add(go);
            }
            ApplyArmedVisibility(!_dead);
        }

        // ------------------------------------------------------------------ 요괴병기 펫 ↔ 무기 (원작 소환·회수)
        // 평소: 본체(xp)가 펫으로 옆에서 따라다니고 캐릭터는 맨손 자세(CA_STAND·CA_RUN).
        // 소환(Tab·공격): 캐릭터 CA_X_ARMS + 무기 XA_ARMS(손에 나타나 펼침) + 펫 XA_ARMS(뛰어올라 사라짐) → 무기 든 자세(CA_X_STAND·CA_X_RUN).
        // 회수(Tab): 캐릭터 CA_X_PET + 무기 XA_PET(사라짐) + 펫 XA_PET(내려와 착지). 근거: 02-무기_부착_분석.md
        /// <summary>펫이 서는 자리 (캐릭터 기준, 뒤쪽 옆) — 원작 값 못 찾음, 임시</summary>
        static readonly Vector3 PetOffset = new Vector3(0.9f, 0f, -0.7f);
        const float PetVanish = 0.45f, WeaponVanish = 0.5f;

        public bool Armed { get; private set; }
        GameObject _pet;
        Animation _petAnim;
        float _petHideAt = -1f, _weaponHideAt = -1f, _petBusyUntil;
        Vector3 _petVel;

        void BuildPet(int familyId, ModelCatalog weapons)
        {
            var name = WeaponLook.PetModel(familyId);
            var prefab = name != null ? weapons.Find(name) : null;
            if (prefab == null)
            {
                if (name != null) Debug.LogWarning($"[GhostX] 펫 모델 {name} 이 무기 카탈로그에 없음 → 메뉴 GhostX/Client/무기 모델 반입");
                return;
            }
            _pet = Instantiate(prefab, transform.parent);
            _pet.name = $"Pet {name} ({DisplayName})";
            if (_toon != null) ToToon(_pet, _toon);
            foreach (var smr in _pet.GetComponentsInChildren<SkinnedMeshRenderer>(true)) smr.updateWhenOffscreen = true;
            foreach (var c in _pet.GetComponentsInChildren<Collider>(true)) Destroy(c);
            _petAnim = _pet.GetComponentInChildren<Animation>(true);
            if (_petAnim != null) _petAnim.playAutomatically = false;
            _pet.transform.SetPositionAndRotation(PetSpot(), transform.rotation);
            PlayNamed(_petAnim, "XA_STAND", WrapMode.Loop);
        }

        Vector3 PetSpot() => transform.position + transform.rotation * PetOffset;

        /// <summary>소환(true)·회수(false). animate=false 면 연출 없이 바로 (입장·다른 사람 처음 보일 때)</summary>
        public void SetArmed(bool armed, bool animate)
        {
            if (Kind != EntityKind.Player) return;
            if (armed && WeaponFamily <= 0) armed = false;
            if (Armed == armed) return;
            Armed = armed;
            _petHideAt = _weaponHideAt = -1f;
            bool show = !_dead && _anim != null;
            if (!animate || !show)
            {
                ApplyArmedVisibility(!_dead);
                if (!_dead && !IsJumping && _oneShotLeft <= 0f) AnimClipPicker.Play(_anim, Picks(_loopKind), _loopKind);
                return;
            }
            if (armed)
            {
                SetWeaponPartsVisible(true);
                foreach (var w in _weaponParts) PlayNamed(w.GetComponentInChildren<Animation>(true), "XA_ARMS", WrapMode.Once);
                if (_pet != null)
                {
                    _pet.SetActive(true);
                    _petHideAt = Time.time + Mathf.Min(PetVanish, PlayNamed(_petAnim, "XA_ARMS", WrapMode.Once));
                }
                if (!IsJumping) PlayOnce(AnimKind.Summon);
            }
            else
            {
                float len = 0f;
                foreach (var w in _weaponParts) len = Mathf.Max(len, PlayNamed(w.GetComponentInChildren<Animation>(true), "XA_PET", WrapMode.Once));
                _weaponHideAt = Time.time + Mathf.Min(WeaponVanish, len > 0f ? len : WeaponVanish);
                if (_pet != null)
                {
                    _pet.SetActive(true);
                    _pet.transform.SetPositionAndRotation(PetSpot(), transform.rotation);
                    _petBusyUntil = Time.time + PlayNamed(_petAnim, "XA_PET", WrapMode.Once);
                }
                if (!IsJumping) PlayOnce(AnimKind.Unsummon);
            }
        }

        void ApplyArmedVisibility(bool alive)
        {
            SetWeaponPartsVisible(alive && Armed);
            if (_pet != null) _pet.SetActive(alive && !Armed);
        }

        void SetWeaponPartsVisible(bool v)
        {
            foreach (var w in _weaponParts)
                if (w != null) foreach (var r in w.GetComponentsInChildren<Renderer>(true)) r.enabled = v;
        }

        void UpdateArmed()
        {
            if (_petHideAt >= 0f && Time.time >= _petHideAt) { _petHideAt = -1f; if (_pet != null && Armed) _pet.SetActive(false); }
            if (_weaponHideAt >= 0f && Time.time >= _weaponHideAt) { _weaponHideAt = -1f; if (!Armed) SetWeaponPartsVisible(false); }
            if (_pet == null || !_pet.activeSelf || Armed) return;

            // 펫 따라오기: 캐릭터 옆 자리로 부드럽게, 멀어지면 달리기 동작
            var t = _pet.transform;
            var goal = PetSpot();
            var before = t.position;
            if ((goal - before).sqrMagnitude > 400f) t.position = goal;   // 순간이동·맵 이동
            else t.position = Vector3.SmoothDamp(before, goal, ref _petVel, 0.25f);
            t.rotation = Quaternion.Slerp(t.rotation, transform.rotation, 10f * Time.deltaTime);
            if (Time.time < _petBusyUntil || _petAnim == null) return;
            bool moving = _petVel.sqrMagnitude > 0.5f;
            var want = moving ? "XA_RUN" : "XA_STAND";
            if (!IsPlayingNamed(_petAnim, want)) PlayNamed(_petAnim, want, WrapMode.Loop);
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
