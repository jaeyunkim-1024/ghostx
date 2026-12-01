using System;
using System.Collections.Generic;
using GhostX.Client.View;
using GhostX.Client.View.Fx;
using GhostX.Shared.Net;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 요괴병기 진화 장면 = 원작 이벤트 장면 8888 (한국판 EventScene/es8888.xml + cam8888.xml, 21초).
    /// 진화 성공 패킷(중국판 exe 0x591c40)이 0x557580(8888, 진화 전, 진화 후) 로 이 장면을 띄움. 근거 16-요괴병기_경험치_레벨.md §진화
    ///
    /// 원작 그대로: 배우·자리·방향·요괴병기 동작·이펙트·소리·문구·카메라 키(17개, Catmull-Rom)·시간.
    /// 그래픽 개선(룩뎁): 전용 카메라를 화면 크기 × 렌더 배율 RenderTexture 로 그려 HUD 위 전체 화면에 덮음, 툰·외곽선(CharacterView·ToToon),
    /// 원작 이펙트는 OriginalFx(가산 감마 셰이더·업스케일 그림), 대사는 아래 가운데 반투명 자막 띠(도현체).
    ///
    /// 좌표: 장면 원작 좌표(x 1000 근처) → 무대 = (−(x−1000), y, −z) (게임 좌표 = 원작 −x·−z).
    /// 카메라 rot = (위아래, 좌우, 0) 단위 65536 = 360° (원작 카메라 각 단위 — 06-카메라.md 0x110007, 장면 배치로 맞춤 확인).
    /// 방향 번호 0~7 (rotate·petrot) = 45° 단위, 0 = 원작 −z(카메라 쪽) (**추정**: 배우 배치(캐릭터 7·요괴병기 1 이 서로·카메라를 봄)로 맞춤)
    /// </summary>
    public sealed class EvolveScene
    {
        public const float SceneSeconds = 21f;   // <scenetime>21.000</scenetime>
        const float StageY = -30000f;
        const float FovY = 60f;            // 원작 투영 fovy 1.047 (06-카메라.md 0x668490)

        // cam8888.xml (time, pos, rot) — 원작 그대로 (순서·같은 시각 키 포함)
        static readonly (float T, Vector3 P, Vector3 R)[] Cam =
        {
            (0f, new Vector3(999.950073f, 1.806312f, -3.240706f), new Vector3(3068, 260, 0)),
            (3f, new Vector3(999.880615f, 1.607142f, -2.546349f), new Vector3(3068, 312, 0)),
            (3.6f, new Vector3(999.815613f, 1.165812f, -1.458518f), new Vector3(2912, 4160, 0)),
            (9f, new Vector3(999.902954f, 1.539889f, -1.327749f), new Vector3(4887, 4108, 0)),
            (10f, new Vector3(999.902954f, 1.539889f, -1.327749f), new Vector3(4887, 4108, 0)),
            (12f, new Vector3(999.801880f, 1.137946f, -1.325467f), new Vector3(2911, 5356, 0)),
            (12f, new Vector3(999.801880f, 1.137946f, -1.325467f), new Vector3(2911, 5356, 0)),
            (14f, new Vector3(999.858704f, 1.104922f, -1.224980f), new Vector3(2909, 5356, 0)),
            (14f, new Vector3(999.858704f, 1.104922f, -1.224980f), new Vector3(2909, 5356, 0)),
            (14f, new Vector3(999.715576f, 1.385266f, -1.092185f), new Vector3(2234, -3173, 0)),
            (14f, new Vector3(999.715576f, 1.385266f, -1.092185f), new Vector3(2286, -3173, 0)),
            (16f, new Vector3(999.630859f, 1.412474f, -0.855238f), new Vector3(2234, -3173, 0)),
            (14f, new Vector3(999.630859f, 1.412474f, -0.855238f), new Vector3(2234, -3173, 0)),
            (16f, new Vector3(999.980774f, 1.493201f, -2.207553f), new Vector3(3068, 312, 0)),
            (16f, new Vector3(999.980774f, 1.493201f, -2.207553f), new Vector3(3068, 312, 0)),
            (18f, new Vector3(999.980774f, 1.493201f, -2.207553f), new Vector3(3068, 312, 0)),
            (20f, new Vector3(999.950012f, 1.806312f, -3.240706f), new Vector3(3068, 260, 0)),
        };

        enum Op { Txt, PetMotion, Snd, Eft, Swap }
        // es8888.xml action0~24 (0초 배치는 생성 때 처리)
        static readonly (float T, Op Op, int Actor, string Arg)[] Actions =
        {
            (3.0f, Op.Txt, 2, "요괴병기: %E|2.0"),
            (3.0f, Op.PetMotion, 1, "XA_NO"),
            (4.8f, Op.Snd, 0, "yoprod"),
            (5.2f, Op.Txt, 2, "요괴병기: 아앗!!~|1.2"),
            (5.2f, Op.Eft, 0, "eff_comp_03"),
            (5.2f, Op.Snd, 0, "ui_eft_16"),
            (5.5f, Op.PetMotion, 1, "XA_NO"),
            (5.8f, Op.Eft, 0, "eff_comp_03"),
            (5.8f, Op.Snd, 0, "ui_eft_17"),
            (8.0f, Op.Snd, 0, "ui_eft_19"),
            (8.0f, Op.Swap, 0, ""),          // actor 2 petpos at 1001 1 0 · actor 1 petpos at 1200 0 0
            (8.0f, Op.Snd, 0, "ui_gx_1"),
            (12.0f, Op.PetMotion, 2, "XA_UMM"),
            (14.0f, Op.Txt, 1, "나: 너 괘, 괜찮아?|2.0"),
            (17.0f, Op.Txt, 2, "요괴병기: %R|2.0"),
            (17.0f, Op.PetMotion, 2, "XA_FUN"),
        };

        static readonly Vector3 PetSpot = new Vector3(1001f, 1f, 0f);
        static readonly Vector3 Away = new Vector3(1200f, 0f, 0f);

        readonly Transform _root;
        readonly Camera _cam;
        readonly RenderTexture _rt;
        readonly VisualElement _screen, _caption;
        readonly Label _captionText;
        readonly CharacterView _me;
        readonly GameObject _oldPet, _newPet;
        readonly Animation _oldAnim, _newAnim;
        readonly string _say1, _say2;
        readonly List<OriginalFx> _fx = new List<OriginalFx>();
        float _t, _captionUntil;
        int _next;
        public bool Done { get; private set; }
        public Action OnFinished;
        /// <summary>진화 장면이 돌고 있는지 (원작 8888 도 이벤트 장면 — GxAudio.SceneMode: 3D 소리를 거리 없이 2D 로, 원작 0x548df8)</summary>
        public static bool Playing => s_active != null && !s_active.Done && s_active._root != null;   // 맵을 떠나 장면 개체가 지워져도 false
        static EvolveScene s_active;

        /// <summary>장면의 「나」 (의상 겉모습을 입히려고 — 2026-11-30)</summary>
        public GhostX.Client.View.CharacterView Me => _me;

        public EvolveScene(VisualElement uiRoot, byte gender, int fromWeapon, int toWeapon, string say1, string say2,
                           GameObject male, GameObject female, Shader toon, ModelCatalog weapons)
        {
            _say1 = say1; _say2 = say2;
            s_active = this;
            _root = new GameObject("EvolveScene 8888").transform;
            _root.position = new Vector3(0f, StageY, 0f);

            // 카메라 → 화면 크기 RenderTexture (고해상도: 화면 픽셀 그대로, MSAA 4)
            var camGo = new GameObject("EvolveCam");
            camGo.transform.SetParent(_root, false);
            _cam = camGo.AddComponent<Camera>();
            _cam.fieldOfView = FovY;
            _cam.nearClipPlane = 0.05f; _cam.farClipPlane = 60f;
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = new Color(0.02f, 0.03f, 0.05f, 1f);   // 원작 장면 바탕 = 빈 공간 + eff_comp_bg
            _cam.depth = -40;
            _rt = new RenderTexture(Mathf.Max(64, Screen.width), Mathf.Max(64, Screen.height), 24, RenderTextureFormat.ARGB32) { name = "EvolveScene", antiAliasing = 4 };
            _cam.targetTexture = _rt;
            _cam.aspect = _rt.width / (float)_rt.height;

            // 배우 1 = 나 (USRINFO face my character): position 999 0 0, rotate 7, 요괴병기 petpos 1001 1 0 · petrot 1
            var info = new EntityInfo { Name = "", Gender = gender, Kind = EntityKind.Player };
            _me = CharacterView.Create("EvolveScene Me", info, male, female, toon, _root);
            Place(_me.transform, new Vector3(999f, 0f, 0f), 7);
            _oldPet = Pet(fromWeapon, weapons, toon, out _oldAnim);
            if (_oldPet != null) Place(_oldPet.transform, PetSpot, 1);
            // 배우 2 = 진화 후 요괴병기 (CHAINFO … arms 88888 = 진화 결과로 바꿔 끼움): 처음엔 1200 0 0 (화면 밖), petrot 1
            _newPet = Pet(toWeapon, weapons, toon, out _newAnim);
            if (_newPet != null) Place(_newPet.transform, Away, 1);
            // 0초: actor 1 EFT show [eff_comp_bg] position at 1000 1 1
            PlayFx("eff_comp_bg", new Vector3(1000f, 1f, 1f));

            // 화면: HUD 전체 위에 덮는 판 + 자막
            _screen = new VisualElement { name = "evolve-scene", pickingMode = PickingMode.Position };
            _screen.style.position = Position.Absolute;
            _screen.style.left = 0; _screen.style.top = 0; _screen.style.right = 0; _screen.style.bottom = 0;
            _screen.style.backgroundImage = Background.FromRenderTexture(_rt);
            _screen.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
            _caption = new VisualElement { pickingMode = PickingMode.Ignore };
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
            _screen.Add(_caption);
            uiRoot.Add(_screen);
            _screen.BringToFront();
            Apply(0f);
            // QA 37 (사용자 2026-11-29 — 화면 전환은 전부 공통 페이드): 페이드아웃 → 장면 화면 보이기 → 페이드인. 덮이는 동안은 시간을 세지 않음(Tick)
            _screen.style.display = DisplayStyle.None;
            GhostX.Client.UI.ScreenFade.Transition(() =>
            {
                if (Done) return;
                _shown = true;
                _screen.style.display = DisplayStyle.Flex;
                _screen.BringToFront();
            });
        }

        bool _shown, _ending;

        GameObject Pet(int weaponId, ModelCatalog weapons, Shader toon, out Animation anim)
        {
            anim = null;
            var name = WeaponLook.PetModel(weaponId);
            var prefab = name != null && weapons != null ? weapons.Find(name) : null;
            if (prefab == null) { Debug.LogError($"[GhostX] 진화 장면: 요괴병기 {weaponId} 본체 모델({name}) 없음 → 메뉴 GhostX/Client/무기 모델 반입"); return null; }
            var go = UnityEngine.Object.Instantiate(prefab, _root);
            go.name = "EvolveScene Pet " + weaponId;
            go.transform.localScale = WeaponLook.PetScale(weaponId);
            if (toon != null) CharacterView.ToToon(go, toon);
            foreach (var c in go.GetComponentsInChildren<Collider>(true)) UnityEngine.Object.Destroy(c);
            foreach (var smr in go.GetComponentsInChildren<SkinnedMeshRenderer>(true)) smr.updateWhenOffscreen = true;
            anim = go.GetComponentInChildren<Animation>(true);
            if (anim != null) { anim.playAutomatically = false; PlayClip(anim, "XA_STAND", WrapMode.Loop); }
            return go;
        }

        /// <summary>원작 장면 좌표 → 무대 (게임 = 원작 −x·−z, 장면 중심 1000 0 0)</summary>
        Vector3 W(Vector3 orig) => _root.position + new Vector3(-(orig.x - 1000f), orig.y, -orig.z);

        /// <summary>방향 번호 i (45° 단위, 0 = 원작 −z) → 게임 방향</summary>
        static Quaternion Dir8(int i)
        {
            float a = i * 45f * Mathf.Deg2Rad;
            var orig = new Vector3(-Mathf.Sin(a), 0f, -Mathf.Cos(a));
            return Quaternion.LookRotation(new Vector3(-orig.x, 0f, -orig.z), Vector3.up);
        }

        void Place(Transform t, Vector3 orig, int dir) => t.SetPositionAndRotation(W(orig), Dir8(dir));

        void PlayFx(string pps, Vector3 orig)
        {
            var anchor = new GameObject("fx " + pps).transform;
            anchor.SetParent(_root, false);
            anchor.position = W(orig);
            var fx = OriginalFx.Play(pps, anchor);
            if (fx == null) { Debug.LogError($"[GhostX] 진화 장면: 원작 이펙트 {pps} 없음 → 메뉴 GhostX/Client/요괴병기 레벨업 이펙트 반입"); return; }
            fx.BillboardCamera = _cam;
            _fx.Add(fx);
        }

        static void PlayClip(Animation a, string suffix, WrapMode wrap)
        {
            if (a == null) return;
            foreach (AnimationState s in a)
            {
                if (!s.name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) continue;
                s.wrapMode = wrap;
                a.Stop(); s.time = 0f; a.Play(s.name);
                if (wrap != WrapMode.Loop) a.PlayQueued(StandName(a), QueueMode.CompleteOthers);   // 한 번 하고 대기 자세로
                return;
            }
            Debug.LogError($"[GhostX] 진화 장면: 요괴병기 동작 {suffix} 없음");
        }

        static string StandName(Animation a)
        {
            foreach (AnimationState s in a) if (s.name.EndsWith("XA_STAND", StringComparison.OrdinalIgnoreCase)) { s.wrapMode = WrapMode.Loop; return s.name; }
            return null;
        }

        public void Tick(float dt)
        {
            if (Done || !_shown) return;
            if (_ending) { CameraAt(SceneSeconds); return; }   // 끝 페이드아웃 동안 마지막 화면 그대로
            _t += dt;
            Apply(_t);
            if (_t >= SceneSeconds)
            {
                _ending = true;   // QA 37: 페이드아웃 → 정리 → 잠깐 뒤 페이드인 (이벤트 장면과 같은 0.1초)
                GhostX.Client.UI.ScreenFade.Transition(Finish, 0.1f);
            }
        }

        void Apply(float t)
        {
            while (_next < Actions.Length && Actions[_next].T <= t) Do(Actions[_next++]);
            if (_caption.style.display == DisplayStyle.Flex && t >= _captionUntil) _caption.style.display = DisplayStyle.None;
            CameraAt(t);
        }

        void Do((float T, Op Op, int Actor, string Arg) a)
        {
            switch (a.Op)
            {
                case Op.Txt:
                {
                    var p = a.Arg.Split('|');
                    var text = p[0].Replace("%E", _say1 ?? "").Replace("%R", _say2 ?? "");
                    int colon = text.IndexOf(':');
                    // 원작: "이름: 대사" (position at 1). 이름은 청록, 대사는 흰색
                    string speaker = colon > 0 ? text.Substring(0, colon) : "";
                    string body = colon > 0 ? text.Substring(colon + 1).Trim() : text;
                    if (body.Length == 0) break;   // 원작 문구가 없는 요괴병기 (pet_caption 결손 — 원작도 빈 대사)
                    _captionText.text = speaker.Length > 0 ? $"<color=#38E1D6>{Esc(speaker)}</color>   {Esc(body)}" : Esc(body);
                    _caption.style.display = DisplayStyle.Flex;
                    _captionUntil = a.T + float.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture);
                    break;
                }
                case Op.PetMotion: PlayClip(a.Actor == 1 ? _oldAnim : _newAnim, a.Arg, WrapMode.Once); break;
                case Op.Snd: GhostX.Client.Audio.GxAudio.Play(a.Arg); break;
                case Op.Eft: PlayFx(a.Arg, PetSpot); break;   // position at 1001 1 0
                case Op.Swap:
                    if (_newPet != null) Place(_newPet.transform, PetSpot, 1);
                    if (_oldPet != null) Place(_oldPet.transform, Away, 1);
                    break;
            }
        }

        static string Esc(string s) => $"<noparse>{s}</noparse>";

        // cam8888 키를 원작 경로 카메라 보간용 배열로 (원작 좌표 그대로 보간한 뒤 W 로 무대 좌표 — 선형 변환이라 같음)
        static readonly float[] CamT = Array.ConvertAll(Cam, k => k.T);
        static readonly Vector3[] CamP = Array.ConvertAll(Cam, k => k.P);
        static readonly Vector3[] CamR = Array.ConvertAll(Cam, k => k.R);
        int _camSeg;   // 원작 경로 카메라 +0x420: 지난번 구간 번호 (장면마다 0 부터)

        /// <summary>원작 카메라 = 경로 카메라 보간 (OriginalPathCamera — 합체 카메라와 공용: 지난 구간부터 찾기·같은 두 키 멈춤·Catmull-Rom·각 정수 자름)</summary>
        void CameraAt(float t)
        {
            OriginalPathCamera.Sample(t, CamT, CamP, CamR, ref _camSeg, out var p, out var r);
            _cam.transform.SetPositionAndRotation(W(p), OriginalPathCamera.GameRotation(r));
        }

        void Finish()
        {
            if (Done) return;
            Done = true;
            if (s_active == this) s_active = null;
            foreach (var f in _fx) if (f != null) UnityEngine.Object.Destroy(f.gameObject);
            _screen.RemoveFromHierarchy();
            if (_root != null) UnityEngine.Object.Destroy(_root.gameObject);
            if (_rt != null) { _rt.Release(); UnityEngine.Object.Destroy(_rt); }
            OnFinished?.Invoke();
        }
    }
}
