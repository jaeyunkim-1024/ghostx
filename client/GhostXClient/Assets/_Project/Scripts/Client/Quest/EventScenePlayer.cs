using System;
using System.Collections.Generic;
using GhostX.Client.Town;
using GhostX.Client.View;
using GhostX.Client.View.Fx;
using GhostX.Shared.Net;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.Quest
{
    /// <summary>
    /// 원작 이벤트 장면 재생기 (EventScene/es&lt;번호&gt;.xml + cam&lt;번호&gt;.xml — data/event_scene*.csv). 근거 27-이벤트장면_트리거_연출.md §2
    ///
    /// 원작 그대로 (중국판 hmzy.exe — 같은 엔진):
    /// - 장면은 **지금 맵 위에서** 돈다 (0x557580 → es 객체 0x4f10d0). 좌표 = 그 맵의 원작 절대 좌표 → 게임 좌표. 필드는 그대로 그림.
    /// - 장면 동안 입력 잠금·정지(0x4316e0(1)), 끝(vtable+0x14)에 0x557720 이 풀어 줌. 길이 = scenetime.
    /// - 카메라 = cam*.xml 경로 카메라 (OriginalPathCamera — 합체·장면 8888 과 같은 보간·각 단위 65536 = 360°).
    /// - 배우는 처음엔 x 1000 (화면 밖) → 첫 position 때 나타남. USRINFO = 내 캐릭터 **복사본**(외형 + 무장 상태 · 요괴병기).
    /// - 동작 줄은 BeginTime 순서대로. 문법 표 = 27 문서 §2-2.
    /// - walk: USR·CHA 는 줄의 speed 를 안 쓰고 **3.6 m/s 고정**(0x4f386e·0x4f38f8), MOB 는 speed × 10 m/s (0x517f60 → 0x522730 fmul 10).
    ///   run: USR·CHA speed 그대로 + direct 방향(0x4f399d). dodge 는 MOB 만 speed × 10 (0x4f3fed).
    /// - 원작은 건너뛰기 키 없음 (장면 코드에 키 검사 없음 — 추정). 리메이크는 **Esc 로 항상 건너뜀** (사용자 결정 U3 2026-11-28, QuestFxRunner) + 오른쪽 아래 "ESC 건너뛰기" 안내.
    /// 그래픽 개선: 원작 이펙트 = OriginalFx(가산 감마·업스케일), 대사 = 진화 장면과 같은 반투명 자막 띠(도현체, 이름 청록), 모델 = GX_Toon·외곽선·업스케일.
    /// 추정(원작 숫자 없음/미확인 — 27 문서 §5): 방향 0~7 기준(EvolveScene 과 같음), TXT 자리 0(위)·2(가운데), petrun 속도(요괴병기 따라오기와 같은 0.25초 감쇠),
    /// 한 번 동작의 반복 여부(이름에 STAND·WAIT·READY·WARMODE·GROGGY·CONFUSION 이 있으면 반복).
    /// QA-SCENE 2026-11-29 (3-1 QA #28 · 29 · 30 — 대조표 01.Rebuild/00.설계/QA_3-1/이벤트장면_원작대조.md):
    /// - 좌표 = 원작 절대 좌표 **높이 포함** (position 0x4f36ff · petpos 0x4f4523 = x y z 그대로). 예전엔 높이를 버리고 바닥 콜라이더에 붙여
    ///   es3 「나」(원작 y 1.7 = 맵 12 시작 단, 단엔 콜라이더 없음 → 0)가 단 속에 묻혀 요괴병기만 보였음(#28).
    /// - CHAINFO 몸 = 원작 첫 칸(0x412800 · 0x412ec0): NPC 모습 nx%05d(메시 n + 전용 동작) · 옷 i%d + 성별 기본 동작(c10001/c20001) · 0 = 몸 없음.
    ///   예전엔 해석 못 해 플레이어 남자 모델로 대체 → 옥상 es5 주인공 셋(#29). 모델이 없으면 Error + 캡슐(몰래 플레이어로 대체하지 않음).
    /// </summary>
    public sealed class EventScenePlayer
    {
        public const float FixedWalkSpeed = 3.6f;       // 0x4f386e push 0x40666666 (USR·CHA walk)
        public const float MobSpeedScale = 10f;         // 0x52273f fmul [0x838d3c] = 10
        static readonly Vector3 PetOffset = new Vector3(0.5f, 1.0f, -0.5f);   // CharacterView 와 같은 요괴병기 자리 (원작 장면 petpos 집계)

        sealed class ActorView
        {
            public QuestFxData.Actor Def;
            public Transform Root;
            public CharacterView View;
            public Animation Anim;
            public int Family;
            public bool Armed;
            public bool NoBody;
            public string Idle = "";
            public float OneShotUntil = -1f;
            // 이동
            public bool Moving;
            public Vector3 MoveTo;
            public float Speed;
            // 요괴병기 (CHAINFO arms · 내 캐릭터 요괴병기)
            public GameObject Pet;
            public Animation PetAnim;
            public bool PetPlaced;          // petpos 를 받은 뒤 (아니면 주인 옆을 따라감)
            public bool PetRunning;
            public Vector3 PetGoal, PetVel;
            public float PetOneShotUntil = -1f;
        }

        readonly QuestFxContext _ctx;
        readonly QuestFxData.Scene _s;
        readonly Transform _root;
        readonly Dictionary<int, ActorView> _actors = new Dictionary<int, ActorView>();
        readonly List<OriginalFx> _fx = new List<OriginalFx>();
        readonly VisualElement _caption;
        readonly Label _captionText, _skipHint;
        readonly HashSet<string> _warned = new HashSet<string>();
        float _t, _captionUntil;
        int _next, _camSeg;
        bool _meHidden;
        GameObject _mePetHidden;
        public bool Done { get; private set; }
        public int SceneId => _s.Id;

        static ModelCatalog s_sceneModels;
        static bool s_modelsWarned;

        public EventScenePlayer(QuestFxContext ctx, QuestFxData.Scene scene)
        {
            _ctx = ctx;
            _s = scene;
            _root = new GameObject($"EventScene es{scene.Id}").transform;
            if (s_sceneModels == null) s_sceneModels = Resources.Load<ModelCatalog>("GhostXEventScene/SceneModelCatalog");
            if (s_sceneModels == null && !s_modelsWarned)
            {
                s_modelsWarned = true;
                Debug.LogError("[GhostX] 이벤트 장면 몹·NPC 모델 카탈로그 없음 → 메뉴 GhostX/Client/퀘스트 연출 반입 (이펙트·장면 모델). 장면 몹·NPC 가 캡슐로 보임");
            }

            foreach (var a in scene.Actors) CreateActor(a);

            // 진짜 내 캐릭터는 장면 동안 숨김 (원작: 장면 배우는 복사본 — 서버 위치는 그대로)
            if (ctx.MeView != null)
            {
                ctx.MeView.SetModelVisible(false);
                _meHidden = true;
                _mePetHidden = FindYokaiOf(ctx.MeView);
                if (_mePetHidden != null && _mePetHidden.activeSelf) _mePetHidden.SetActive(false); else _mePetHidden = null;
                HideFieldEntities(ctx.MeView.transform.parent);
            }

            HideHud();

            // 자막 띠 (EvolveScene 과 같은 모양)
            _caption = new VisualElement { name = "event-scene-caption", pickingMode = PickingMode.Ignore };
            _caption.style.position = Position.Absolute;
            _caption.style.left = new Length(18, LengthUnit.Percent); _caption.style.right = new Length(18, LengthUnit.Percent);
            _caption.style.bottom = new Length(8, LengthUnit.Percent);
            _caption.style.paddingTop = 10; _caption.style.paddingBottom = 10; _caption.style.paddingLeft = 22; _caption.style.paddingRight = 22;
            _caption.style.backgroundColor = new Color(0.02f, 0.05f, 0.09f, 0.72f);
            _caption.style.borderTopWidth = 1; _caption.style.borderBottomWidth = 1;
            _caption.style.borderTopColor = new Color(0.22f, 0.88f, 0.84f, 0.8f);
            _caption.style.borderBottomColor = new Color(0.22f, 0.88f, 0.84f, 0.35f);
            _caption.style.display = DisplayStyle.None;
            _captionText = new Label { pickingMode = PickingMode.Ignore, enableRichText = true };
            _captionText.style.fontSize = 24;
            _captionText.style.color = Color.white;
            _captionText.style.unityTextAlign = TextAnchor.MiddleCenter;
            _captionText.style.whiteSpace = WhiteSpace.Normal;
            _captionText.style.unityTextOutlineColor = new Color(0f, 0f, 0f, 0.8f);
            _captionText.style.unityTextOutlineWidth = 1f;
            _caption.Add(_captionText);
            // 건너뛰기 안내 (사용자 결정 U3: 장면은 Esc 로 항상 건너뜀) — 오른쪽 아래 구석 작은 글자, 자막 띠와 같은 색
            _skipHint = new Label("ESC 건너뛰기") { name = "event-scene-skip", pickingMode = PickingMode.Ignore };
            _skipHint.style.position = Position.Absolute;
            _skipHint.style.right = 24; _skipHint.style.bottom = 18;
            _skipHint.style.fontSize = 15;
            _skipHint.style.color = new Color(0.85f, 0.95f, 0.95f, 0.75f);
            _skipHint.style.paddingLeft = 10; _skipHint.style.paddingRight = 10; _skipHint.style.paddingTop = 3; _skipHint.style.paddingBottom = 3;
            _skipHint.style.backgroundColor = new Color(0.02f, 0.05f, 0.09f, 0.45f);
            _skipHint.style.borderLeftWidth = 2; _skipHint.style.borderLeftColor = new Color(0.22f, 0.88f, 0.84f, 0.7f);
            _skipHint.style.unityTextOutlineColor = new Color(0f, 0f, 0f, 0.7f);
            _skipHint.style.unityTextOutlineWidth = 0.5f;
            if (ctx.UiRoot != null) { ctx.UiRoot.Add(_caption); _caption.BringToFront(); ctx.UiRoot.Add(_skipHint); _skipHint.BringToFront(); }
            else Debug.LogError($"[GhostX] 이벤트 장면 {scene.Id}: HUD 가 없어 대사를 못 띄움");

            if (scene.CamT.Count == 0) Debug.LogError($"[GhostX] 이벤트 장면 {scene.Id}: 카메라 키 없음 (cam{scene.Id}.xml) → 필드 카메라 그대로");
            FindPictures();
            Debug.Log($"[GhostX] 이벤트 장면 es{scene.Id} 시작 ({scene.Origin}, {scene.SceneTime:0.#}초, 배우 {scene.Actors.Count} · 동작 {scene.Acts.Count} · 카메라 키 {scene.CamT.Count}) · 맵 {ctx.MapId}");
            Apply(0f);
        }

        // ------------------------------------------------------------------ HUD (QA-T2 2026-11-29, 3-1 QA #10)
        // 원작 그대로 장면 동안 HUD 를 안 그림: 중국판 hmzy.exe 프레임 0x55242f — 장면(+0xd74)이 있으면 장면 갱신 0x552850 · 월드 그리기만 하고 0x5525c2 로 건너뜀,
        // UI 관리자 그리기(0x552529~0x552537 [0x88f3a0]+8) · UI 갱신 0x49ba00 은 장면이 없을 때만. → 모든 이벤트 장면 공통으로 HUD 숨김(자막 · ESC 안내 · 장면 화면 전환만 보임).
        // 숨김 = 장면을 시작할 때 HUD 맨 위 칸들의 visibility 만 Hidden(다른 코드가 바꾸는 display 는 안 건드림), 끝나면 원래 값으로.
        readonly List<(VisualElement e, StyleEnum<Visibility> prev)> _hudHidden = new List<(VisualElement, StyleEnum<Visibility>)>();

        void HideHud()
        {
            if (_ctx.UiRoot == null) return;
            foreach (var c in _ctx.UiRoot.Children())
            {
                _hudHidden.Add((c, c.style.visibility));
                c.style.visibility = Visibility.Hidden;
            }
        }

        void RestoreHud()
        {
            foreach (var (e, prev) in _hudHidden) if (e != null) e.style.visibility = prev;
            _hudHidden.Clear();
        }

        // 필드 개체(다른 캐릭터 · NPC · 몬스터 · 튜토리얼 요괴병기 셋 등 Entities 아래)도 장면 동안 안 그림 (QA-T2 #13):
        // 원작 프레임 0x55242f 장면 갈래엔 캐릭터 관리자 갱신 0x4419a0 · 그리기 0x407260 호출이 없음(장면이 없을 때만 0x55249c · 0x5524f1) — 장면은 자기 배우(복사본)만 보임.
        // 통제구역 es2 배우(요괴병기 셋, petpos (11,1,15)…)와 고르기용 셋(같은 자리, 원작 상태 0x1a 가 맵 들어올 때 만듦)이 겹쳐 두 겹으로 보였음.
        // QA-SCENE: 숨기는 것은 Entities(필드 개체)뿐 — 장면 배우 · 배우 요괴병기 · 장면 이펙트는 _root 아래라 그대로 보임(원작 장면 갈래는 자기 배우만 그림).
        //   장면 중에 새로 생긴 필드 개체(리스폰 · 들어온 다른 캐릭터 · 떨어진 상자)도 0.5초마다 다시 숨김.
        readonly List<Renderer> _entityHidden = new List<Renderer>();
        Transform _entityRoot;
        float _entityRescan;

        void HideFieldEntities(Transform entityRoot)
        {
            if (entityRoot == null) return;
            _entityRoot = entityRoot;
            foreach (var r in entityRoot.GetComponentsInChildren<Renderer>(true))
            {
                if (r.forceRenderingOff) continue;
                r.forceRenderingOff = true;
                _entityHidden.Add(r);
            }
        }

        void RestoreFieldEntities()
        {
            foreach (var r in _entityHidden) if (r != null) r.forceRenderingOff = false;
            _entityHidden.Clear();
        }

        // ------------------------------------------------------------------ 배우

        static GameObject FindYokaiOf(CharacterView v)
        {
            // CharacterView.BuildPet: 이름 "Yokai {모델} ({DisplayName})", 부모 = 캐릭터의 부모
            if (v == null || v.transform.parent == null) return null;
            var tail = $"({v.DisplayName})";
            foreach (Transform c in v.transform.parent)
                if (c.name.StartsWith("Yokai ", StringComparison.Ordinal) && c.name.EndsWith(tail, StringComparison.Ordinal)) return c.gameObject;
            return null;
        }

        void CreateActor(QuestFxData.Actor def)
        {
            var av = new ActorView { Def = def };
            var go = new GameObject($"es{_s.Id} 배우 {def.Id} {def.Kind}");
            go.transform.SetParent(_root, false);
            av.Root = go.transform;
            switch (def.Kind)
            {
                case "USRINFO":
                {
                    var self = _ctx.Self != null ? _ctx.Self() : default;
                    var info = new EntityInfo { Name = "", Gender = self.Gender, Kind = EntityKind.Player, State = MoveState.Idle };
                    av.View = CharacterView.Create("장면 나", info, _ctx.Male, _ctx.Female, _ctx.Toon, av.Root);
                    av.Family = self.Family;
                    av.Armed = self.Armed && self.Weapon > 0;
                    if (av.Armed) { av.View.SetWeapon(self.Family, self.Weapon, _ctx.Weapons); av.View.SetArmed(true, animate: false); }
                    if (self.Weapon > 0) av.Pet = MakePet(self.Weapon, out av.PetAnim);
                    if (av.Pet != null && av.Armed) av.Pet.SetActive(false);   // 무장 중이면 요괴병기는 손에 (장면이 pet 동작을 주면 나타남)
                    break;
                }
                case "CHAINFO":
                {
                    // 원작 첫 칸 = 몸 모습 (중국판 exe 0x412800 · 0x413420 · 0x412ec0 — data/event_scene_actors.csv model · flag, tools/data/gen_quest_fx.py):
                    //   % 100000 > 30000 → NPC 모습 nx%05d (n 메시 + nx 전용 동작 — 30003 트위너 · 30011) / 그 밖 → 옷 한 벌 i%d (29001 = 루나 옷, n00001 과 같은 메시)
                    //   + 성별 기본 동작 c10001/c20001 (+0x35 = 첫 칸 < 20000 → 남자) / 0 → i0.smd 없음 = 몸 없이 요괴병기만 (es2 요괴병기 셋)
                    var parts = def.Parts.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    av.NoBody = parts.Length > 0 && parts[0] == "0";
                    if (!av.NoBody)
                    {
                        var key = def.ModelSrc.Length > 0 ? $"{def.ModelSrc}/{def.Model}" : def.Model;
                        if (def.Model.Length == 0 || s_sceneModels == null || s_sceneModels.Find(key) == null)
                            Debug.LogError($"[GhostX] 이벤트 장면 {_s.Id} 배우 {def.Id}: CHAINFO 몸 모습 \"{def.Parts}\" 의 원작 모델 {(key.Length > 0 ? key : "(없음)")} 이 장면 모델 카탈로그에 없음 → 캡슐 (플레이어 모델로 대체하지 않음). 메뉴 GhostX/Client/퀘스트 연출 반입 · python -I tools/data/gen_scene_cha_models.py");
                        var info = new EntityInfo { Name = "", Model = key, Kind = EntityKind.Npc, State = MoveState.Idle, MaxHp = 1 };
                        av.View = CharacterView.CreateMonster(info, s_sceneModels, _ctx.Toon, av.Root);
                        av.View.name = $"장면 인물 {def.Id} {def.Model}";
                        if (def.Model.StartsWith("i", StringComparison.Ordinal))
                        {
                            av.Family = 1;   // 원작 동작 묶음 c10001 / c20001 (0x412f5a: 0x4e21 − 남자 10000) → 리메이크 기본 모델의 c?0001 → c?0000 순
                            AddBaseClips(av.View, def.Flag == 1 ? _ctx.Male : _ctx.Female, def.Flag == 1 ? "남자" : "여자");
                        }
                    }
                    if (def.ArmsRemake > 0) av.Pet = MakePet(def.ArmsRemake, out av.PetAnim);
                    else if (def.Arms != 0 && def.Arms != 88888) Debug.LogError($"[GhostX] 이벤트 장면 {_s.Id} 배우 {def.Id}: 요괴병기 {def.Arms} 의 리메이크 ID 없음 (event_scene_actors.csv arms_remake)");
                    break;
                }
                case "MOBINFO":
                case "NPCINFO":
                {
                    var key = def.ModelSrc.Length > 0 ? $"{def.ModelSrc}/{def.Model}" : def.Model;
                    var prefab = s_sceneModels != null ? s_sceneModels.Find(key) : null;
                    if (prefab == null) Debug.LogError($"[GhostX] 이벤트 장면 {_s.Id} 배우 {def.Id}: 모델 {key} 이 장면 모델 카탈로그에 없음 → 캡슐. 메뉴 GhostX/Client/퀘스트 연출 반입");
                    var info = new EntityInfo { Name = "", Model = key, Kind = def.Kind == "MOBINFO" ? EntityKind.Monster : EntityKind.Npc, State = MoveState.Idle, MaxHp = 1 };
                    av.View = CharacterView.CreateMonster(info, s_sceneModels, _ctx.Toon, av.Root);
                    break;
                }
                default:   // OBJINFO (한국판 장면엔 없음 — 중국판 전용 장면에 있으면)
                    Debug.LogError($"[GhostX] 이벤트 장면 {_s.Id} 배우 {def.Id}: 배우 종류 {def.Kind} (face {def.Face}) 는 아직 못 그림");
                    break;
            }
            if (av.View != null)
            {
                av.View.transform.localPosition = Vector3.zero;
                av.Anim = av.View.GetComponentInChildren<Animation>(true);
                foreach (var c in av.View.GetComponentsInChildren<Collider>(true)) c.enabled = false;   // 대상 클릭에 안 걸리게
                av.Idle = DefaultIdle(av);
                PlayLoop(av, av.Idle);
            }
            go.SetActive(false);   // 원작: 처음엔 x 1000 (화면 밖) → 첫 position 에서 나타남
            if (av.Pet != null) av.Pet.SetActive(false);
            _actors[def.Id] = av;
        }

        GameObject MakePet(int weaponId, out Animation anim)
        {
            anim = null;
            var name = WeaponLook.PetModel(weaponId);
            var prefab = name != null && _ctx.Weapons != null ? _ctx.Weapons.Find(name) : null;
            if (prefab == null) { Debug.LogError($"[GhostX] 이벤트 장면 {_s.Id}: 요괴병기 {weaponId} 본체 모델({name}) 없음 → 메뉴 GhostX/Client/무기 모델 반입"); return null; }
            var go = UnityEngine.Object.Instantiate(prefab, _root);
            go.name = $"es{_s.Id} 요괴병기 {weaponId}";
            go.transform.localScale = WeaponLook.PetScale(weaponId);
            if (_ctx.Toon != null) CharacterView.ToToon(go, _ctx.Toon);
            foreach (var c in go.GetComponentsInChildren<Collider>(true)) UnityEngine.Object.Destroy(c);
            foreach (var smr in go.GetComponentsInChildren<SkinnedMeshRenderer>(true)) smr.updateWhenOffscreen = true;
            anim = go.GetComponentInChildren<Animation>(true);
            if (anim != null) { anim.playAutomatically = false; PlayClips(anim, "XA_STAND", 0, true); }
            return go;
        }

        // 옷 한 벌(i%d) 모습의 CHAINFO: 변환 모델엔 동작이 없음(원작도 캐릭터 동작 묶음 c10001/c20001 을 따로 씀) → 리메이크 성별 기본 모델(male_base · female_base,
        // 원작 c1*/c2* 동작 전부)의 클립을 같은 뼈 이름(Armature/Bip01 …)으로 붙임. 기본 모델 클립은 한 번만 모음.
        static readonly Dictionary<GameObject, List<AnimationClip>> s_baseClips = new Dictionary<GameObject, List<AnimationClip>>();

        void AddBaseClips(CharacterView view, GameObject basePrefab, string sex)
        {
            var model = view.transform.Find("Model");
            if (model == null) return;   // 캡슐 (모델 없음 — 이미 Error)
            if (basePrefab == null) { Debug.LogError($"[GhostX] 이벤트 장면 {_s.Id}: {sex} 기본 모델이 없어 CHAINFO 옷 모습에 원작 캐릭터 동작을 못 붙임 (씬 만들기 다시)"); return; }
            if (!s_baseClips.TryGetValue(basePrefab, out var clips))
            {
                clips = new List<AnimationClip>();
                var tmp = UnityEngine.Object.Instantiate(basePrefab, new Vector3(0f, -10000f, 0f), Quaternion.identity);
                var a = tmp.GetComponentInChildren<Animation>(true);
                if (a != null) foreach (AnimationState s in a) if (s.clip != null) clips.Add(s.clip);
                UnityEngine.Object.DestroyImmediate(tmp);
                s_baseClips[basePrefab] = clips;
            }
            if (clips.Count == 0) { Debug.LogError($"[GhostX] 이벤트 장면 {_s.Id}: {sex} 기본 모델에 동작 클립이 없음 → CHAINFO 옷 모습이 기본 자세로 보임"); return; }
            var anim = model.GetComponent<Animation>();
            if (anim == null) anim = model.gameObject.AddComponent<Animation>();
            anim.playAutomatically = false;
            anim.cullingType = AnimationCullingType.AlwaysAnimate;
            foreach (var c in clips) if (anim.GetClip(c.name) == null) anim.AddClip(c, c.name);
        }

        static string DefaultIdle(ActorView av)
        {
            switch (av.Def.Kind)
            {
                case "MOBINFO": return "MA_STAND";
                case "NPCINFO": return "NA_WAIT";
                default: return av.Armed ? "CA_X_STAND" : "CA_STAND";
            }
        }

        // ------------------------------------------------------------------ 동작 클립 (이름 = 원작 동작 이름, 모델 클립은 "<세트>_<이름>")

        /// <summary>이름으로 클립 고르기: 머리("+" 앞)가 "_이름" 으로 끝나거나 이름과 같은 것. 캐릭터 세트(c1000N_)가 여럿이면 계열 세트 → 공통 → 다른 계열 순 (AnimClipPicker 규칙)</summary>
        static List<string> Pick(Animation a, string name, int family)
        {
            var r = new List<string>();
            if (a == null || string.IsNullOrEmpty(name)) return r;
            var want = name.ToUpperInvariant();
            var groups = new Dictionary<string, (string n, int rank)>();
            foreach (AnimationState s in a)
            {
                var head = s.name.ToUpperInvariant().Split('+')[0];
                if (!(head.EndsWith("_" + want, StringComparison.Ordinal) || head == want)) continue;
                bool charSet = s.name.Length >= 7 && s.name[0] == 'c' && s.name[6] == '_' && char.IsDigit(s.name[1]);
                string group = charSet ? "c" : head.Substring(0, Math.Max(0, head.Length - want.Length));
                int rank = !charSet ? 1 : (s.name[5] - '0' == family ? 0 : s.name[5] == '0' ? 1 : 2);
                if (!groups.TryGetValue(group, out var had) || rank < had.rank || (rank == had.rank && s.name.Length < had.n.Length)) groups[group] = (s.name, rank);
            }
            foreach (var g in groups.Values) r.Add(g.n);
            return r;
        }

        /// <summary>클립 재생. 돌려줌 = 길이(초), 없으면 0</summary>
        static float PlayClips(Animation a, string name, int family, bool loop)
        {
            var picks = Pick(a, name, family);
            if (picks.Count == 0) return 0f;
            a.Stop();
            float len = 0f;
            foreach (var n in picks)
            {
                var st = a[n];
                st.wrapMode = loop ? WrapMode.Loop : WrapMode.ClampForever;
                st.time = 0f; st.speed = 1f; st.weight = 1f; st.enabled = true;
                len = Mathf.Max(len, st.length);
            }
            return len;
        }

        static bool IsLoopName(string n)
        {
            var u = n.ToUpperInvariant();
            return u.Contains("STAND") || u.Contains("WAIT") || u.Contains("READY") || u.Contains("WARMODE") || u.Contains("WORMODE")
                   || u.Contains("GROGGY") || u.Contains("CONFUSION") || u.EndsWith("_RUN") || u.EndsWith("_WALK");
        }

        static bool IsMoveName(string n)
        {
            var u = n.ToUpperInvariant();
            return u.EndsWith("_RUN") || u.EndsWith("_WALK") || u.EndsWith("_DODGE");
        }

        void PlayLoop(ActorView av, string name)
        {
            if (av.Anim == null) return;
            if (PlayClips(av.Anim, name, av.Family, true) <= 0f)
                Warn($"{av.Def.Id}|{name}", $"[GhostX] 이벤트 장면 {_s.Id} 배우 {av.Def.Id}({av.Def.Kind}): 동작 {name} 클립이 모델에 없음", false);
        }

        /// <summary>한 번 동작 (끝나면 기본 대기로). 반복 이름이면 그 동작이 새 기본 대기</summary>
        void PlayMotion(ActorView av, string name, params string[] alternatives)
        {
            if (av.Anim == null) { if (av.NoBody) return; Warn("noanim" + av.Def.Id, $"[GhostX] 이벤트 장면 {_s.Id} 배우 {av.Def.Id}: 모델에 동작이 없음 (캡슐)", false); return; }
            foreach (var n in Prepend(name, alternatives))
            {
                bool loop = IsLoopName(n);
                float len = PlayClips(av.Anim, n, av.Family, loop);
                if (len <= 0f) continue;
                if (loop) { if (!IsMoveName(n)) av.Idle = n; av.OneShotUntil = -1f; }   // 달리기·걷기는 대기 자세로 삼지 않음
                else av.OneShotUntil = _t + len;
                return;
            }
            Warn($"{av.Def.Id}|{name}", $"[GhostX] 이벤트 장면 {_s.Id} 배우 {av.Def.Id}({av.Def.Kind}): 동작 {name} 클립이 모델에 없음 → 그 동작은 안 보임", false);
        }

        static IEnumerable<string> Prepend(string first, string[] rest)
        {
            yield return first;
            foreach (var r in rest) yield return r;
        }

        void PetMotion(ActorView av, string name)
        {
            if (av.Pet == null) { Warn("nopet" + av.Def.Id, $"[GhostX] 이벤트 장면 {_s.Id} 배우 {av.Def.Id}: 요괴병기 동작 {name} 인데 요괴병기 모델 없음", false); return; }
            ShowPet(av);
            float len = PlayClips(av.PetAnim, name, 0, false);
            if (len <= 0f) { Warn($"pet{av.Def.Id}|{name}", $"[GhostX] 이벤트 장면 {_s.Id}: 요괴병기 동작 {name} 클립 없음", false); return; }
            av.PetOneShotUntil = _t + len;
        }

        void ShowPet(ActorView av)
        {
            if (av.Pet == null || av.Pet.activeSelf) return;
            av.Pet.SetActive(true);
            if (!av.PetPlaced) av.Pet.transform.SetPositionAndRotation(PetFollowSpot(av), av.Root.rotation);
        }

        static Vector3 PetFollowSpot(ActorView av) => av.Root.position + av.Root.rotation * PetOffset;

        // ------------------------------------------------------------------ 좌표

        /// <summary>
        /// 장면 좌표 높이 (QA-SCENE #28): 원작은 장면 좌표를 맵 절대 좌표로 그대로 씀(position 0x4f36ff → 배우 vtable+0x40 에 x y z) — 높이도 원작 값.
        /// 리메이크 바닥 콜라이더가 그 높이 ±<see cref="FloorSnap"/> 안에 있으면 그 면에 붙이고(조립 바닥 2mm 같은 차이), 없으면 원작 높이 그대로.
        /// 예전엔 원작 높이를 버리고 콜라이더를 찾아(없으면 판정 사각형 바닥 0) es3 「나」가 맵 12 시작 단(원작 y 1.7 · 숨은 상자 — 콜라이더 없음) 속에 묻혔음.
        /// 걷기 · 달리기 중엔 지금 높이 기준으로 같은 규칙 (바닥을 따라가고, 바닥이 없으면 높이 유지).
        /// </summary>
        const float FloorSnap = 0.5f;
        static Vector3 Ground(Vector3 p) => GroundHeight.TrySample(p.x, p.z, p.y + FloorSnap, FloorSnap * 2f, out var y) ? new Vector3(p.x, y, p.z) : p;

        /// <summary>방향 번호 0~7 (45° 단위, 0 = 원작 −z — EvolveScene 과 같은 추정)</summary>
        static Quaternion Dir8(int i)
        {
            float a = i * 45f * Mathf.Deg2Rad;
            var orig = new Vector3(-Mathf.Sin(a), 0f, -Mathf.Cos(a));
            return Quaternion.LookRotation(new Vector3(-orig.x, 0f, -orig.z), Vector3.up);
        }

        // ------------------------------------------------------------------ 진행

        public void Tick(float dt)
        {
            if (Done) return;
            _t += dt;
            if (_entityRoot != null && (_entityRescan -= dt) <= 0f) { _entityRescan = 0.5f; HideFieldEntities(_entityRoot); }
            Apply(_t);
            foreach (var av in _actors.Values) TickActor(av, dt);
            if (_t >= _s.SceneTime) Finish();
        }

        void Apply(float t)
        {
            var acts = _s.Acts;
            while (_next < acts.Count && acts[_next].T <= t) Do(acts[_next++]);
            if (_caption.style.display == DisplayStyle.Flex && t >= _captionUntil) _caption.style.display = DisplayStyle.None;
        }

        void TickActor(ActorView av, float dt)
        {
            if (av.Moving)
            {
                var p = av.Root.position;
                var to = av.MoveTo;
                var d = new Vector3(to.x - p.x, 0f, to.z - p.z);
                float step = av.Speed * dt;
                if (d.magnitude <= step || av.Speed <= 0f)
                {
                    av.Root.position = Ground(new Vector3(to.x, p.y, to.z));
                    av.Moving = false;
                    if (av.OneShotUntil < 0f) PlayLoop(av, av.Idle);
                }
                else av.Root.position = Ground(p + d.normalized * step);
            }
            if (av.OneShotUntil >= 0f && _t >= av.OneShotUntil)
            {
                av.OneShotUntil = -1f;
                PlayLoop(av, av.Moving ? RunName(av) : av.Idle);
            }
            if (av.Pet != null && av.Pet.activeSelf)
            {
                var t = av.Pet.transform;
                if (!av.PetPlaced) { t.position = Vector3.SmoothDamp(t.position, PetFollowSpot(av), ref av.PetVel, 0.25f); t.rotation = Quaternion.Slerp(t.rotation, av.Root.rotation, 10f * dt); }
                else if (av.PetRunning)
                {
                    t.position = Vector3.SmoothDamp(t.position, av.PetGoal, ref av.PetVel, 0.25f);
                    if ((t.position - av.PetGoal).sqrMagnitude < 0.0004f) { av.PetRunning = false; t.position = av.PetGoal; }
                }
                if (av.PetOneShotUntil >= 0f && _t >= av.PetOneShotUntil) { av.PetOneShotUntil = -1f; PlayClips(av.PetAnim, av.PetRunning ? "XA_RUN" : "XA_STAND", 0, true); }
            }
        }

        string RunName(ActorView av) => av.Def.Kind == "MOBINFO" ? "MA_WALK" : av.Armed ? "CA_X_RUN" : "CA_RUN";

        void Place(ActorView av, Vector3 p)
        {
            bool first = !av.Root.gameObject.activeSelf;
            if (first) av.Root.gameObject.SetActive(true);
            av.Root.position = Ground(p);
            av.Moving = false;
            if (first && av.OneShotUntil < 0f) PlayLoop(av, av.Idle);   // 꺼진 채 걸어 둔 대기 동작을 켠 뒤 다시
            if (av.Pet != null && !av.Armed && !av.Pet.activeSelf) ShowPet(av);
            if (av.Pet != null && !av.PetPlaced) av.Pet.transform.SetPositionAndRotation(PetFollowSpot(av), av.Root.rotation);
        }

        void MoveTo(ActorView av, Vector3 p, float speed, string clip, int? faceDir)
        {
            if (!av.Root.gameObject.activeSelf) av.Root.gameObject.SetActive(true);
            av.MoveTo = p;
            av.Speed = speed;
            av.Moving = true;
            var d = new Vector3(p.x - av.Root.position.x, 0f, p.z - av.Root.position.z);
            if (faceDir.HasValue) av.Root.rotation = Dir8(faceDir.Value);
            else if (d.sqrMagnitude > 1e-6f) av.Root.rotation = Quaternion.LookRotation(d.normalized, Vector3.up);
            av.OneShotUntil = -1f;
            PlayMotion(av, clip, av.Def.Kind == "MOBINFO" ? "MA_RUN" : av.Armed ? "CA_X_RUN" : "CA_RUN");
        }

        void Do(QuestFxData.Act a)
        {
            switch (a.Kind)
            {
                case "TXT": ShowText(a); return;
                case "EFT":
                    // 원작 0x4f5025: 이펙트 이름 "playtrans" = 화면 전환 0x5ef200(그 줄의 actor 번호) — es49 는 actor 4
                    if (a.Text == "playtrans") QuestFxTransition.Play(a.Actor, _ctx.Cam, _ctx.UiRoot, $"이벤트 장면 {_s.Id}");
                    else PlayFx(a.Text, a.P);
                    return;
                case "SND":
                    if (a.HasF1 && a.F1 == 0f) { Warn("snd0" + a.Text, $"[GhostX] 이벤트 장면 {_s.Id}: 소리 {a.Text} 끄기(vol 0) — 리메이크 효과음은 한 번 재생이라 끌 소리가 없음", false); return; }
                    GhostX.Client.Audio.GxAudio.Play(a.Text, a.HasF1 ? Mathf.Clamp01(a.F1) : 1f);   // 원작 0x548d70 = 2D
                    return;
                case "SKC":
                    // 원작 화면 흔들기 t 초, 크기 x y z (흔들기 함수의 각속도는 trigger shake 와 같은 120 으로 봄 — 추정)
                    QuestFxShake.Begin(_ctx.Cam, a.F1, new Vector3(a.P.x, a.P.y, a.P.z), 120f);
                    return;
                case "MMOT":
                    QuestFxMap.Motion(a.Actor, a.Text, $"이벤트 장면 {_s.Id}");
                    return;
            }
            if (!_actors.TryGetValue(a.Actor, out var av)) { Warn("noactor" + a.Actor, $"[GhostX] 이벤트 장면 {_s.Id}: 동작 {a.Seq} 의 배우 {a.Actor} 가 배우 목록에 없음", true); return; }
            bool mob = av.Def.Kind == "MOBINFO";
            switch (a.Verb)
            {
                case "position": Place(av, a.P); break;
                case "rotate": av.Root.rotation = Dir8(a.N1); break;
                case "walk":
                    // USR·CHA 는 speed 를 안 쓰고 3.6 고정, MOB 는 speed × 10 (확인: 0x4f386e · 0x522730)
                    MoveTo(av, a.P, mob ? a.F1 * MobSpeedScale : FixedWalkSpeed, mob ? "MA_WALK" : av.Armed ? "CA_X_RUN" : "CA_WALK", null);
                    break;
                case "run": MoveTo(av, a.P, mob ? a.F1 * MobSpeedScale : a.F1, mob ? "MA_RUN" : av.Armed ? "CA_X_RUN" : "CA_RUN", a.HasN1 ? a.N1 : (int?)null); break;
                case "dodge": MoveTo(av, a.P, a.F1 * MobSpeedScale, mob ? "MA_DODGE" : "CA_X_DEFENSE", null); break;
                case "land": Place(av, a.P); PlayMotion(av, "CA_LANDING1", "CA_LANDING"); break;
                case "fall": PlayMotion(av, mob ? "MA_KB" : "CA_FALL1", "CA_FALL2"); break;
                case "jump": PlayMotion(av, "CA_JUMP1", "CA_JUMP"); break;
                case "ready": PlayMotion(av, mob ? "MA_WARMODE" : av.Def.Kind == "NPCINFO" ? "NA_WAIT" : "CA_X_READY", "CA_X_STAND"); break;
                case "attacked": PlayMotion(av, mob ? "MA_ATKD" : "CA_ATKD_1", "MA_KB"); break;
                case "ko": PlayMotion(av, mob ? "MA_KO" : "CA_KO_1", "MA_DIE"); break;
                case "attack":
                    if (mob) PlayMotion(av, "MA_ATK_" + Math.Max(1, a.N2));
                    else if (ClientData.Data.Skills.TryGetValue(a.N2, out var sk) && av.View != null && !string.IsNullOrEmpty(sk.Anim)) PlayMotion(av, "CA_X_" + sk.Anim);
                    else PlayMotion(av, "CA_X_ATK_" + Math.Max(1, a.N2));   // USR attack 0 use skill 1 = 1타 (추정)
                    break;
                case "motion":
                    if (av.Def.Kind == "NPCINFO" && a.Text.Length == 0)
                    {
                        // NPC motion 번호 (0x53793c): 0 WAIT 1 TALK 2 CLEAR 3 FAIL 4 MAGIC 5 COMMAND. 6 이상은 뜻 미확인
                        string[] names = { "NA_WAIT", "NA_TALK", "NA_CLEAR", "NA_FAIL", "NA_MAGIC", "NA_COMMAND" };
                        if (a.N1 >= 0 && a.N1 < names.Length) PlayMotion(av, names[a.N1]);
                        else Warn($"npcmot{a.N1}", $"[GhostX] 이벤트 장면 {_s.Id}: NPC 동작 번호 {a.N1} 의 뜻 미확인 (원작 0x53793c 표는 0~5) → 그 동작 안 함", false);
                    }
                    else PlayMotion(av, a.Text);
                    break;
                case "petpos":
                    if (av.Pet == null)
                    {
                        // CHAINFO arms 0 = 원작도 요괴병기 없음 → 0x4f44fc 에서 아무것도 안 함 (es5 루나 petpos 300 0 0) — 알릴 것 없음
                        if (!(av.Def.Kind == "CHAINFO" && av.Def.Arms == 0)) Warn("nopet" + av.Def.Id, $"[GhostX] 이벤트 장면 {_s.Id} 배우 {av.Def.Id}: petpos 인데 요괴병기 모델 없음", false);
                        break;
                    }
                    av.PetPlaced = true; av.PetRunning = false;
                    ShowPet(av);
                    av.Pet.transform.position = PetSpot(a.P);
                    break;
                case "petrun":
                    if (av.Pet == null) break;
                    ShowPet(av);
                    av.PetPlaced = true; av.PetRunning = true; av.PetGoal = PetSpot(a.P);
                    PlayClips(av.PetAnim, "XA_RUN", 0, true);
                    break;
                case "petrot": if (av.Pet != null) av.Pet.transform.rotation = Dir8(a.N1); break;
                case "petmotion": PetMotion(av, a.Text); break;
                case "action":
                    Warn("action" + a.Text, $"[GhostX] 이벤트 장면 {_s.Id}: action {a.Text} 의 뜻 미확인 → 안 함", false);
                    break;
                default:
                    Warn("verb" + a.Verb, $"[GhostX] 이벤트 장면 {_s.Id}: 모르는 동작 {a.Kind} {a.Verb}", true);
                    break;
            }
        }

        /// <summary>요괴병기 자리 = 원작 절대 좌표 그대로 (petpos 0x4f4505~0x4f4523 → 0x4f5c50(x y z) — es3 petpos y 2.7 = 시작 단 1.7 + 1, es5 y 1 = 바닥 0 + 1 로 확인).
        /// 진화 장면 8888 의 종류 2 +0.5 는 EvolveScene 몫</summary>
        static Vector3 PetSpot(Vector3 p) => p;

        void ShowText(QuestFxData.Act a)
        {
            var me = _ctx.Self != null ? _ctx.Self().Name : "";
            var text = (a.Text ?? "").Replace("%s", me ?? "");
            int colon = text.IndexOf(':');
            string speaker = colon > 0 ? text.Substring(0, colon).Trim() : "";
            string body = colon > 0 ? text.Substring(colon + 1).Trim() : text.Trim();
            if (body.Length == 0) return;
            _captionText.text = speaker.Length > 0 ? $"<color=#38E1D6>{Esc(speaker)}</color>   {Esc(body)}" : Esc(body);
            // 자리: 1 = 아래 (749/756 — 확인), 0 = 위 · 2 = 가운데 (추정)
            _caption.style.top = StyleKeyword.Auto; _caption.style.bottom = StyleKeyword.Auto;
            if (a.N1 == 0) _caption.style.top = new Length(8, LengthUnit.Percent);
            else if (a.N1 == 2) _caption.style.top = new Length(45, LengthUnit.Percent);
            else _caption.style.bottom = new Length(8, LengthUnit.Percent);
            _caption.style.display = DisplayStyle.Flex;
            _captionUntil = a.T + (a.HasF1 ? a.F1 : 2f);
        }

        static string Esc(string s) => $"<noparse>{s}</noparse>";

        void PlayFx(string pps, Vector3 p)
        {
            var fx = OriginalFx.Play(pps, null, p);   // 원작 좌표 그대로 (EFT position at x y z — 맵 좌표)
            if (fx == null) { Warn("fx" + pps, $"[GhostX] 이벤트 장면 {_s.Id}: 원작 이펙트 {pps} 없음 → 메뉴 GhostX/Client/퀘스트 연출 반입", false); return; }
            _fx.Add(fx);
        }

        void Warn(string key, string msg, bool error)
        {
            if (!_warned.Add(key)) return;
            if (error) Debug.LogError(msg); else Debug.LogWarning(msg);
        }

        // ------------------------------------------------------------------ 카메라 (FollowCamera 가 QuestFx.DriveCamera 로 부름)

        public bool CameraAt(Transform cam)
        {
            if (Done || _s.CamT.Count == 0) return false;
            OriginalPathCamera.Sample(_t, _s.CamT, _s.CamP, _s.CamR, ref _camSeg, out var p, out var r);
            cam.SetPositionAndRotation(p, OriginalPathCamera.GameRotation(r));
            FitPictures(cam);
            return true;
        }

        // ------------------------------------------------------------------ 장면 그림 꽉 채우기 (QA-T 2026-11-29, QA #9)
        // 원작 es1(폭발 사고 — 제노바 · Dr.X 대화)의 cam1 0~13초는 맵 11 의 판 개체 132 t_intro_01(25.6 × 21.9, 원작 (200, 0, 0))을 정면으로 보며 뒤로 물러남.
        // 원작 화면(4:3)에서도 끝 무렵엔 판 위쪽이 화면보다 작고(카메라 높이 16.9 · 거리 11.5 · 세로 화각 58.06° → 위 23.3 > 판 21.9),
        // 16:9 · 21:9 에선 좌우까지 판 밖이 보여 리메이크 카메라 바탕(회색)이 드러났음.
        // → 카메라 경로가 그 판을 보는 동안의 모든 화면이 판 안에 들도록, 화면 가운데가 닿는 점을 중심으로 판을 한 번에 키움 (cover — 그림 비율 유지, 넘친 쪽만 잘림).
        //   카메라 · 경로 · 화각은 원작 그대로, 화면 비율이 바뀌면 다시 계산. 장면이 끝나면 원래 크기로.
        // QA-T2 2026-11-29 (3-1 QA #10 — #9 뒤에도 위쪽 띠 · 흐림): 위 계산을 화면 비율이 바뀔 때만 했는데, 첫 카메라 프레임의 화각이 아직 장면 화각이 아니면
        //   (따라가는 카메라 · 룩뎁 시점 화각 → 다음 프레임에 바뀜) 그 작은 값으로 굳어 위쪽이 비었음 → 화각이 바뀌어도 다시 계산 + 매 프레임 지금 화면 네 모서리도 검사해
        //   모자라면 더 키움(줄이지는 않음 — 장면 중 그림이 출렁이지 않게). 키우는 중심 = 처음 정한 점 그대로(원작 판 좌표로 계산).
        //   판을 보는 동안엔 판 말고 다른 렌더러를 끄고(forceRenderingOff — 그림 판만 보이게) 카메라 바탕을 검정으로(혹시 남는 틈도 회색 대신 그림 가장자리 색).
        //   그림 = 업스케일 ×2 (02.Content 03.업스케일/한국판/Map/t_intro_01.png 2048×1752 — 맵 조립이 Art/Maps/Upscale 로 반입).
        sealed class ScenePicture
        {
            public Transform T; public Vector3 Pos0, Scale0;
            public Vector3 O, Ax, Ay, N;            // 원래 판 (로컬 (−0.5,0) 모서리 · 가로 · 세로 · 법선, 월드)
            public float Aspect = -1f, Fov = -1f, K = 1f;
            public bool HasPivot; public float U0, V0;
        }
        readonly List<ScenePicture> _pics = new List<ScenePicture>();
        readonly List<Renderer> _picHidden = new List<Renderer>();
        bool _picViewing, _camBgSaved;
        Camera _picCam;
        CameraClearFlags _camClear0;
        Color _camBg0;

        void FindPictures()
        {
            foreach (var mr in UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (mr.name.IndexOf("_t_intro", StringComparison.OrdinalIgnoreCase) < 0 || mr.GetComponent<MeshFilter>() == null) continue;   // 원작 장면 그림 판 (맵 11 t_intro_01)
                var t = mr.transform;
                var pic = new ScenePicture { T = t, Pos0 = t.position, Scale0 = t.localScale };
                pic.O = t.TransformPoint(new Vector3(-0.5f, 0f, 0f));
                pic.Ax = t.TransformPoint(new Vector3(0.5f, 0f, 0f)) - pic.O;
                pic.Ay = t.TransformPoint(new Vector3(-0.5f, 1f, 0f)) - pic.O;
                pic.N = Vector3.Cross(pic.Ax, pic.Ay).normalized;
                if (pic.Ax.sqrMagnitude < 1e-6f || pic.Ay.sqrMagnitude < 1e-6f) { Debug.LogError($"[GhostX] 이벤트 장면 es{_s.Id}: 장면 그림 {t.name} 크기가 0 — 꽉 채우기 안 함"); continue; }
                _pics.Add(pic);
            }
        }

        void FitPictures(Transform cam)
        {
            if (_pics.Count == 0) return;
            var c = cam.GetComponent<Camera>();
            if (c == null) return;
            bool viewing = false;
            foreach (var pic in _pics)
            {
                if (pic.T == null) continue;
                float k0 = pic.K;
                if (Mathf.Abs(c.aspect - pic.Aspect) > 1e-3f || Mathf.Abs(c.fieldOfView - pic.Fov) > 0.01f)
                {
                    pic.Aspect = c.aspect; pic.Fov = c.fieldOfView;
                    pic.K = CoverScale(pic, c.fieldOfView, c.aspect);
                    k0 = -1f;   // 다시 놓기
                }
                // 지금 화면 (경로 계산과 같은 판정 — 원래 판 좌표)
                if (FrameUv(pic, cam.position, cam.rotation, c.fieldOfView, c.aspect, out float cu, out float cv, out float umin, out float umax, out float vmin, out float vmax))
                {
                    if (!pic.HasPivot) { pic.HasPivot = true; pic.U0 = cu; pic.V0 = cv; }
                    float kNow = NeedK(pic.U0, pic.V0, umin, umax, vmin, vmax);
                    if (kNow > pic.K) pic.K = kNow * 1.01f;
                    // 키운 판 안을 보고 있으면 "판을 보는 중"
                    float uLo = pic.U0 - pic.U0 * pic.K, uHi = pic.U0 + (1f - pic.U0) * pic.K, vLo = pic.V0 - pic.V0 * pic.K, vHi = pic.V0 + (1f - pic.V0) * pic.K;
                    if (cu >= uLo && cu <= uHi && cv >= vLo && cv <= vHi) viewing = true;
                }
                if (Mathf.Abs(pic.K - k0) > 1e-4f && pic.HasPivot)
                {
                    var pivot = pic.O + pic.Ax * pic.U0 + pic.Ay * pic.V0;
                    pic.T.position = pivot + (pic.Pos0 - pivot) * pic.K;
                    pic.T.localScale = new Vector3(pic.Scale0.x * pic.K, pic.Scale0.y * pic.K, pic.Scale0.z);
                    Debug.Log($"[GhostX] 이벤트 장면 es{_s.Id}: 장면 그림 {pic.T.name} 을 화면 비율 {c.aspect:0.00} · 화각 {c.fieldOfView:0.#}° 에 꽉 차게 ×{pic.K:0.00} (원작 카메라 경로 그대로)");
                }
            }
            SetPictureOnly(c, viewing);
        }

        /// <summary>판을 보는 동안 판 말고 다른 렌더러 끄기 + 카메라 바탕 검정 (보는 동안만 — 판을 벗어나면 되돌림)</summary>
        void SetPictureOnly(Camera c, bool on)
        {
            if (on == _picViewing) return;
            _picViewing = on;
            if (on)
            {
                foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                {
                    if (r.forceRenderingOff || IsPicture(r.transform)) continue;
                    if (_root != null && r.transform.IsChildOf(_root)) continue;   // 장면 배우 · 배우 요괴병기는 그림 앞에서도 보임 (QA-SCENE — 끌 것은 맵 개체뿐)
                    r.forceRenderingOff = true;
                    _picHidden.Add(r);
                }
                if (c != null) { _picCam = c; _camClear0 = c.clearFlags; _camBg0 = c.backgroundColor; _camBgSaved = true; c.clearFlags = CameraClearFlags.SolidColor; c.backgroundColor = Color.black; }
                Debug.Log($"[GhostX] 이벤트 장면 es{_s.Id}: 장면 그림만 보이게 (다른 렌더러 {_picHidden.Count}개 잠시 끔)");
            }
            else RestorePictureOnly(c);
        }

        void RestorePictureOnly(Camera c)
        {
            foreach (var r in _picHidden) if (r != null) r.forceRenderingOff = false;
            _picHidden.Clear();
            if (_camBgSaved && c != null) { c.clearFlags = _camClear0; c.backgroundColor = _camBg0; }
            _camBgSaved = false;
            _picViewing = false;
        }

        bool IsPicture(Transform t)
        {
            foreach (var p in _pics) if (p.T == t) return true;
            return false;
        }

        static float NeedK(float u0, float v0, float umin, float umax, float vmin, float vmax)
        {
            float k = 1f;
            if (u0 > 1e-3f) k = Mathf.Max(k, (u0 - umin) / u0);
            if (u0 < 1f - 1e-3f) k = Mathf.Max(k, (umax - u0) / (1f - u0));
            if (v0 > 1e-3f) k = Mathf.Max(k, (v0 - vmin) / v0);
            if (v0 < 1f - 1e-3f) k = Mathf.Max(k, (vmax - v0) / (1f - v0));
            return k;
        }

        /// <summary>카메라 한 자세에서: 화면 가운데가 원래 판 안을 정면(|cos| ≥ 0.5)으로 보면 true + 가운데 · 네 모서리 광선의 판 좌표 범위</summary>
        static bool FrameUv(ScenePicture pic, Vector3 p, Quaternion rot, float fovY, float aspect, out float cu, out float cv, out float umin, out float umax, out float vmin, out float vmax)
        {
            umin = vmin = float.MaxValue; umax = vmax = float.MinValue;
            var f = rot * Vector3.forward;
            if (!PlaneHit(pic, p, f, out cu, out cv) || cu < 0f || cu > 1f || cv < 0f || cv > 1f || Mathf.Abs(Vector3.Dot(f, pic.N)) < 0.5f) return false;
            float ty = Mathf.Tan(fovY * 0.5f * Mathf.Deg2Rad), tx = ty * aspect;
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sy = -1; sy <= 1; sy += 2)
                {
                    if (!PlaneHit(pic, p, rot * new Vector3(sx * tx, sy * ty, 1f), out float u, out float v)) return false;
                    umin = Mathf.Min(umin, u); umax = Mathf.Max(umax, u); vmin = Mathf.Min(vmin, v); vmax = Mathf.Max(vmax, v);
                }
            return true;
        }

        static bool PlaneHit(ScenePicture pic, Vector3 from, Vector3 dir, out float u, out float v)
        {
            u = v = 0f;
            float den = Vector3.Dot(dir, pic.N);
            if (Mathf.Abs(den) < 1e-5f) return false;
            float s = Vector3.Dot(pic.O - from, pic.N) / den;
            if (s <= 0f) return false;
            var h = from + dir * s - pic.O;
            u = Vector3.Dot(h, pic.Ax) / pic.Ax.sqrMagnitude; v = Vector3.Dot(h, pic.Ay) / pic.Ay.sqrMagnitude;
            return true;
        }

        /// <summary>
        /// 판(원작 판 = 로컬 (±0.5, 0~1) 사각형)을 카메라 경로가 정면으로 보는 시각마다 화면 네 모서리 광선이 판 평면에 닿는 사각형을 구해,
        /// 첫 시각의 화면 가운데 점(pivot)을 중심으로 몇 배 키워야 모두 판 안에 드는지. 판을 보지 않으면 1
        /// </summary>
        float CoverScale(ScenePicture pic, float fovY, float aspect)
        {
            float k = 1f;
            bool have = false;
            int seg = 0;
            for (float tm = 0f; tm <= _s.SceneTime; tm += 0.05f)
            {
                OriginalPathCamera.Sample(tm, _s.CamT, _s.CamP, _s.CamR, ref seg, out var p, out var r);
                if (!FrameUv(pic, p, OriginalPathCamera.GameRotation(r), fovY, aspect, out float cu, out float cv, out float umin, out float umax, out float vmin, out float vmax)) continue;
                if (!pic.HasPivot) { pic.HasPivot = true; pic.U0 = cu; pic.V0 = cv; }   // 처음 판을 보는 시각의 화면 가운데
                have = true;
                k = Mathf.Max(k, NeedK(pic.U0, pic.V0, umin, umax, vmin, vmax));
            }
            return have && k > 1f ? k * 1.01f : 1f;   // 1% 여유 (가장자리 한 줄 비침 방지)
        }

        /// <summary>장면 끝 (시간이 다 됨 · Esc 건너뛰기 · 맵을 떠남) — 어느 경우든 같은 정리</summary>
        public void Finish()
        {
            if (Done) return;
            Done = true;
            foreach (var f in _fx) if (f != null) UnityEngine.Object.Destroy(f.gameObject);
            _fx.Clear();
            _caption.RemoveFromHierarchy();
            _skipHint.RemoveFromHierarchy();
            if (_root != null) UnityEngine.Object.Destroy(_root.gameObject);
            foreach (var pic in _pics) if (pic.T != null) { pic.T.position = pic.Pos0; pic.T.localScale = pic.Scale0; }   // 장면 그림 원래 크기로
            _pics.Clear();
            RestorePictureOnly(_picCam);   // 끈 렌더러 · 카메라 바탕 되돌림
            RestoreHud();
            RestoreFieldEntities();
            if (_meHidden && _ctx.MeView != null) _ctx.MeView.SetModelVisible(true);
            if (_mePetHidden != null) _mePetHidden.SetActive(true);
            Debug.Log($"[GhostX] 이벤트 장면 es{_s.Id} 끝 ({_t:0.#}초)");
        }
    }
}
