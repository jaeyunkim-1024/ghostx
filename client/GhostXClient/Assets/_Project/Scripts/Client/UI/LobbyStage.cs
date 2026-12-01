using System;
using System.Collections;
using System.Collections.Generic;
using GhostX.Client.View;
using GhostX.Shared.Net;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GhostX.Client.UI
{
    /// <summary>
    /// 캐릭터 선택 3D 무대 = 원작 로비 맵 map_1 (Map\lobby\p_Ghostx_*: 낙서 골목과 붉은 해 하늘. 확인: map_1.xml, 영상 krgsaUzze2w 0:17~0:26).
    /// 근거: 01.Rebuild/03.원작_동작_분석/07-시작화면_진입흐름.md §6.
    ///
    /// 캐릭터 자리 3곳 (확인: 중국판 exe 0x581b5c~0x581bc2, 자리 번호 0/1/2 → D3DXVECTOR3, 원작 좌표):
    ///   0 = (−1.4, 0, −2.2)  골목 왼쪽 청록 상자(g_box_01 두 개, 윗면 높이 0.85~0.93) 위
    ///   1 = ( 2.0, 0, −1.6)  골목 오른쪽 상자 근처
    ///   2 = ( 0.3, 0,  0.5)  골목 안쪽 가운데
    ///   게임 좌표 = (−x, y, −z) (data/maps/README.md). 이전 구현은 상자 '원점'(0.694, …)을 써서 좌우가 뒤바뀌고 허공에 앉았음.
    /// 자리마다 로비 동작 n = 자리+1 (확인: exe 0x41c81e "CA_POSE_%d", 0x41c871·0x581c3d "CA_IDLE_%d", glb c11000/c21000 세트):
    ///   CA_IDLE_n 앉아 대기(루트 Bip01 높이 1.0 = 상자 위에 앉는 높이) · CA_CLICK_n 고르면 상자에서 내려와 앞으로 나옴
    ///   (Bip01 이 0.7m 옆·0.4m 앞으로 이동하는 루트 이동이 클립 안에 들어 있음, 확인: glb) · CA_POSE_n 선 자세 · CA_NOCHOICE_n 다른 캐릭터를 골랐을 때.
    /// 앉은 몸은 루트 방향에서 옆(로컬 −x)을 보고, 선 자세(POSE)는 루트 앞(+z)을 봄 (확인: glb Bip01 회전, glTFast 가 x 를 뒤집음).
    ///   → 루트 앞을 카메라 쪽으로 두면 0번 자리는 골목 가운데(화면 오른쪽)를 보고 앉았다가, 내려와 카메라를 보고 섬 (영상과 같음).
    /// 카메라 자리는 원작 자료를 못 찾아 영상 프레임(20.6초·22.0초)으로 맞춘 추정값.
    /// </summary>
    public sealed class LobbyStage : MonoBehaviour
    {
        public Camera Cam;
        public Transform MapRoot;
        public Shader ToonShader;
        public GameObject MalePrefab, FemalePrefab;
        /// <summary>요괴병기 본체(xp) 모델 — 합체 전 요괴병기를 옆에 띄움 (CharacterView.SetWeapon)</summary>
        public ModelCatalog WeaponCatalog;
        /// <summary>
        /// 의상 부위 모델 — 캐릭터마다 입은 의상을 그대로 입힘 (CharacterView.SetCostumes, 인게임과 같은 방식. 2026-12-01).
        /// 원작 캐릭터 목록 패킷이 캐릭터마다 장비 11칸을 보내 같은 부위 모델 함수로 입힘 (중국판 hmzy.exe 0x581a87 → 0x412540 · 0x4129d0, 38-의상_외형.md)
        /// </summary>
        public ModelCatalog CostumeCatalog;

        /// <summary>원작 자리 3곳 (게임 좌표). 확인: 중국판 exe 0x581b5c~0x581bc2</summary>
        public static readonly Vector3[] SlotPositions =
        {
            new Vector3(1.4f, 0f, 2.2f),
            new Vector3(-2.0f, 0f, 1.6f),
            new Vector3(-0.3f, 0f, -0.5f),
        };

        [Header("카메라 (추정 — 영상 20.6초·22.0초 프레임에 맞춤)")]
        // 앉은 캐릭터(머리 1.7m~발 0) 가 화면 높이의 약 30% → 거리 약 5m, 화면 왼쪽 1/4 → 카메라는 자리 0 에서 1.9m 오른쪽(게임 −x).
        // 소실점이 화면 가운데라 거의 수평. 원작 엔진 기본 화각 60° (06-카메라.md)
        public Vector3 LobbyCamPos = new Vector3(-0.5f, 1.25f, 7.2f);
        public Vector3 LobbyCamLookAt = new Vector3(-0.5f, 1.25f, 2.2f);
        public float CamFov = 60f;
        /// <summary>카메라가 물러난 위치까지 거리 (영상 17.0초·25.5초)</summary>
        public float DollyBack = 5f;
        public float DollyInSeconds = 2.5f;
        public float DollyOutSeconds = 3.0f;

        [Header("요괴병기 자리 (추정 — 영상 19.0~22.6초)")]
        /// <summary>앉아 있을 때: 무릎 앞 (골반 기준, 화면 오른쪽 0.75m·앞 0.1m)</summary>
        public Vector3 YokaiSitFromHips = new Vector3(0.75f, 0.0f, 0.1f);
        /// <summary>선 뒤: 어깨 옆 (골반 기준, 화면 오른쪽 0.45m·위 0.55m)</summary>
        public Vector3 YokaiStandFromHips = new Vector3(0.45f, 0.55f, 0f);

        /// <summary>3D 캐릭터를 눌렀을 때 (자리 번호)</summary>
        public event Action<int> CharacterClicked;

        sealed class Seat
        {
            public int Slot;
            public CharacterView View;
            public Animation Anim;
            public Transform Hips;
            public bool Female, Standing;
            public Coroutine Routine;
        }

        readonly List<Seat> _seats = new List<Seat>();

        public static LobbyStage Current { get; private set; }
        public bool HasMap => MapRoot != null;

        void Awake()
        {
            Current = this;
            PlaceCamera(1f);
        }

        void OnDestroy() { if (Current == this) Current = null; }

        /// <summary>k = 0 이면 물러난 자리, 1 이면 캐릭터 선택 자리. 골목 축(바라보는 방향)을 따라 움직임</summary>
        public void PlaceCamera(float k)
        {
            if (Cam == null) return;
            var fwd = (LobbyCamLookAt - LobbyCamPos).normalized;
            var pos = LobbyCamPos - fwd * (DollyBack * (1f - k));
            Cam.transform.position = pos;
            Cam.transform.rotation = Quaternion.LookRotation(fwd, Vector3.up);
            Cam.fieldOfView = CamFov;
        }

        /// <summary>들어올 때: 물러난 자리에서 다가옴 (감속)</summary>
        public IEnumerator DollyIn()
        {
            float t = 0f;
            while (t < DollyInSeconds)
            {
                t += Time.deltaTime;
                float k = Mathf.Clamp01(t / DollyInSeconds);
                PlaceCamera(1f - (1f - k) * (1f - k));
                yield return null;
            }
            PlaceCamera(1f);
        }

        /// <summary>접속: 캐릭터는 서 있고 카메라가 뒤로 물러남 (가속)</summary>
        public IEnumerator DollyOut()
        {
            float t = 0f;
            while (t < DollyOutSeconds)
            {
                t += Time.deltaTime;
                float k = Mathf.Clamp01(t / DollyOutSeconds);
                PlaceCamera(1f - k * k);
                yield return null;
            }
        }

        /// <summary>
        /// 캐릭터 하나를 자리에 앉힘 (CA_IDLE_n). 옆에 합체 전 요괴병기를 띄움.
        /// 루트 앞(+z)을 카메라 쪽으로 둠 → 선 자세(POSE)가 카메라를 봄.
        /// </summary>
        public void SeatCharacter(int slot, string name, byte gender, int weaponItemId, IReadOnlyList<int> costumes = null)
        {
            if (!HasMap || slot < 0 || slot >= SlotPositions.Length) return;
            Remove(slot);
            var info = new EntityInfo { Name = name, Gender = gender, Kind = EntityKind.Player };
            var view = CharacterView.Create($"Lobby {slot} {name}", info, MalePrefab, FemalePrefab, ToonShader, transform);
            // 입은 의상 (머리 · 상의 · 하의 · 장갑 · 신발) — 인게임과 같은 CharacterView.SetCostumes. 빈 칸 = 기본 부위
            bool anyCostume = false;
            if (costumes != null) foreach (var id in costumes) if (id > 0) { anyCostume = true; break; }
            if (anyCostume)
            {
                if (CostumeCatalog == null)
                    Debug.LogError($"[GhostX] 로비: 의상 카탈로그가 연결되지 않아 {name} 의 입은 의상을 못 입힘 → 기본 옷으로 보임 (메뉴 GhostX/Client/씬 만들기 다시 실행)");
                else view.SetCostumes(costumes, CostumeCatalog);
            }
            var pos = SlotPositions[slot];
            var toCam = LobbyCamPos - pos; toCam.y = 0f;
            var rot = toCam.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(toCam.normalized, Vector3.up) : Quaternion.identity;
            view.transform.SetPositionAndRotation(pos, rot);
            int family = weaponItemId != 0 && ClientData.Data.Items.TryGetValue(weaponItemId, out var it) ? it.Family : 0;
            if (family > 0 && WeaponCatalog != null)
            {
                view.SetWeapon(family, weaponItemId, WeaponCatalog);
                view.SetArmed(false, animate: false);   // 로비는 합체 전 (영상)
            }
            var s = new Seat
            {
                Slot = slot, View = view, Female = gender == 1,
                Anim = view.GetComponentInChildren<Animation>(true),
                Hips = view.FindBone("Bip01"),
            };
            _seats.Add(s);
            Play(s, "CA_IDLE", WrapMode.Loop);
        }

        /// <summary>자리 선택: 고른 캐릭터는 CA_CLICK_n(상자에서 내려와 앞으로) → CA_POSE_n, 나머지는 CA_NOCHOICE_n → 다시 앉음</summary>
        public void Select(int slot, bool animateClick)
        {
            foreach (var s in _seats)
            {
                if (s.Slot == slot && (s.Standing || s.Routine != null)) continue;   // 이미 고른 캐릭터를 다시 누름
                StopCoroutineFor(s);
                if (s.Slot == slot)
                {
                    if (animateClick && Play(s, "CA_CLICK", WrapMode.Once) > 0f) s.Routine = StartCoroutine(AfterClick(s));
                    else if (animateClick) { s.Standing = true; Play(s, "CA_POSE", WrapMode.Loop); }
                }
                else if (s.Standing)
                {
                    s.Standing = false;
                    if (Play(s, "CA_NOCHOICE", WrapMode.Once) > 0f) s.Routine = StartCoroutine(BackToIdle(s));
                    else Play(s, "CA_IDLE", WrapMode.Loop);
                }
            }
        }

        IEnumerator AfterClick(Seat s)
        {
            var st = State(s, "CA_CLICK");
            float len = st != null ? st.length : 0f;
            // 내려오는 도중부터 요괴병기도 선 자리로 따라감 (영상 21.4~22.0초)
            yield return new WaitForSeconds(len * 0.5f);
            s.Standing = true;
            yield return new WaitForSeconds(len * 0.5f);
            if (Play(s, "CA_POSE", WrapMode.Loop) <= 0f) Play(s, "CA_IDLE", WrapMode.Loop);
        }

        IEnumerator BackToIdle(Seat s)
        {
            var st = State(s, "CA_NOCHOICE");
            yield return new WaitForSeconds(st != null ? st.length : 0f);
            Play(s, "CA_IDLE", WrapMode.Loop);
        }

        /// <summary>예전 호출 호환: 캐릭터 하나만 앉히고 고름</summary>
        public void Show(string name, byte gender, int weaponItemId, bool animateClick)
        {
            Clear();
            SeatCharacter(0, name, gender, weaponItemId);
            if (animateClick) Select(0, true);
        }

        public void Remove(int slot)
        {
            for (int i = _seats.Count - 1; i >= 0; i--)
            {
                if (_seats[i].Slot != slot) continue;
                StopCoroutineFor(_seats[i]);
                if (_seats[i].View != null) Destroy(_seats[i].View.gameObject);   // 요괴병기 본체도 CharacterView.OnDestroy 에서 함께 지움
                _seats.RemoveAt(i);
            }
        }

        public void Clear()
        {
            StopAllCoroutines();
            foreach (var s in _seats) if (s.View != null) Destroy(s.View.gameObject);
            _seats.Clear();
        }

        void Update()
        {
            // 3D 캐릭터 누르기 → 선택 (원작: 골목에 앉은 캐릭터를 눌러 고름, 영상 20.6초)
            var mouse = Mouse.current;
            if (mouse == null || Cam == null || !mouse.leftButton.wasPressedThisFrame) return;
            var p = mouse.position.ReadValue();
            int hit = -1; float best = float.MaxValue;
            foreach (var s in _seats)
            {
                if (s.View == null) continue;
                var center = s.Hips != null ? s.Hips.position : s.View.transform.position + Vector3.up;
                var sp = Cam.WorldToScreenPoint(center);
                if (sp.z <= 0f) continue;
                // 몸 크기만큼의 화면 반경 (골반 기준 위아래 약 0.9m)
                var top = Cam.WorldToScreenPoint(center + Vector3.up * 0.9f);
                float r = Mathf.Max(24f, Mathf.Abs(top.y - sp.y));
                float d = Vector2.Distance(p, new Vector2(sp.x, sp.y));
                if (d < r && d < best) { best = d; hit = s.Slot; }
            }
            if (hit >= 0) CharacterClicked?.Invoke(hit);
        }

        void LateUpdate()
        {
            if (Cam == null) return;
            var right = Cam.transform.right; right.y = 0f; right.Normalize();
            var toCam = -Cam.transform.forward; toCam.y = 0f; toCam.Normalize();
            foreach (var s in _seats)
            {
                if (s.View == null || s.Hips == null) continue;
                var o = s.Standing ? YokaiStandFromHips : YokaiSitFromHips;
                s.View.PetWorldOverride = s.Hips.position + right * o.x + Vector3.up * o.y + toCam * o.z;
            }
        }

        // ---- 로비 동작 (c11000·c21000 세트 우선, 자리 n = slot+1)

        void StopCoroutineFor(Seat s)
        {
            if (s.Routine != null) { StopCoroutine(s.Routine); s.Routine = null; }
        }

        static AnimationState State(Seat s, string clipBase)
        {
            if (s.Anim == null) return null;
            string clip = $"{clipBase}_{s.Slot + 1}";
            string prefix = s.Female ? "c21000_" : "c11000_";
            AnimationState any = null;
            foreach (AnimationState st in s.Anim)
            {
                if (!st.name.EndsWith(clip, StringComparison.OrdinalIgnoreCase)) continue;
                if (st.name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return st;
                any ??= st;
            }
            return any;
        }

        static float Play(Seat s, string clipBase, WrapMode wrap)
        {
            var st = State(s, clipBase);
            if (st == null || s.Anim == null) return 0f;
            st.wrapMode = wrap;
            s.Anim.CrossFade(st.name, 0.2f);
            return st.length;
        }
    }
}
