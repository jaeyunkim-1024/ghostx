using System.Collections.Generic;
using System.Globalization;
using GhostX.Rendering;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 게임 카메라. 기본 = **원작 시점**, ` 키로 원작 카메라 모드 0→1→2 순환 (원작 그대로), F9 로 룩뎁 게임 시점과 전환 (사용자 기능).
    /// 근거: 01.Rebuild/03.원작_동작_분석/06-카메라.md §8·§9 (중국판 hmzy.exe — 같은 엔진. 한국판 exe 는 보호되어 못 읽음)
    ///
    /// 원작 카메라는 **마을·던전 구분 없이 하나**다 (확인: exe).
    /// - **방향 고정**: 맵 설정 0x559d60 이 캐릭터 방향을 (0,0,0) 으로 잠깐 바꾼 뒤 카메라를 만들고 그 방향을 한 번 복사(0x61380b),
    ///   캐릭터 방향은 되돌림(0x55a585). 그래서 카메라는 늘 원작 +z(게임 −z) 를 본다. 절대 돌지 않는다.
    /// - **방향키도 월드 고정** (0x420740, 카메라를 읽지 않음).
    /// - **맵 설정 값 (0x559d60)**: 맵별 특수값 → 아니면 카메라 모드(장면 +0xd08) 0·1·2 별 거리·조준 높이·거리 범위·위아래 각. 세로 화각 π/3.1 (0x55a5f3).
    /// - **모드 0 매 프레임 거리 (0x415f40, 캐릭터 갱신에서 호출)**: 평소 6.5m, 전투 상태 3.8m(스킬 따라 5·7, 카메라 쪽을 보면 +1.8),
    ///   따라가는 비율은 전투 중 무기 계열별 3.8/3.2/2.6/3.6, 평소 4.8, 점프 중 2.8.
    /// - 카메라 자리 = 조준점 + 고정 회전·(0,0,−거리) (0x613d50~). 자리는 (목표−현재)×비율×dt (dt≤0.05) 로 다가감, 남은 거리 ≤ 비율·dt 면 바로 붙음.
    /// - **caminfo = 카메라 벽**: 키 = rangelist 1부터(0x554ec7). caminfo 사각형에 들어서면 c → 카메라 원작 z ≥ c, s=−1/1 → x 막이, s=64 해제 (0x55a60c~).
    /// - 사각형 찾기 (0x558e60): 지금 사각형 안이면 유지 → 순서대로 x·z 안 + 바닥 높이 조건 → 없으면 z ±1.2m 여유 안의 마지막 사각형.
    /// - Config.ini Sight 는 35 이상인지만 보는 켜고 끄기 값 (0x49ce81) → 화각 아님
    /// 맵 판정 자료(MapWalkArea)가 없는 맵은 룩뎁 시점.
    /// </summary>
    public sealed class FollowCamera : MonoBehaviour
    {
        public Transform Target;
        public Camera Cam;

        [Header("원작 시점")]
        /// <summary>세로 화각 = π/3.1 rad (확인: 중국판 exe 0x55a5f3)</summary>
        public float FieldVerticalFov = 58.06f;
        /// <summary>모드 0 조준 높이 = 캐릭터 머리 (확인: 영상 화면 중앙). exe 는 캐릭터 값(+0x3dc)×2 + 높이 보정(모드 0 = 1.4) →
        /// 다른 모드·맵은 이 값 − 1.4 + 그 높이 보정 (캐릭터 값의 뜻은 미확인)</summary>
        public float LookHeight = 1.5f;
        /// <summary>카메라를 만들 때의 따라가는 비율 (확인: exe 생성자 [0x204]=4.8, 0x613abc)</summary>
        public float FollowRate = 4.8f;
        /// <summary>카메라가 보는 게임 좌우 각. 원작은 늘 원작 +z = 게임 −z (확인: exe 0x559dfa·0x61380b) → 180°</summary>
        public const float OriginalYaw = 180f;

        public bool UseOriginal = true;

        /// <summary>NPC 대화 카메라 (TownController.NpcCam.cs 가 켜고 끔). 켜져 있으면 따라가는 카메라는 멈춰 있다가 끝나면 대화 전 자리에서 이어짐</summary>
        public readonly NpcTalkCamera NpcTalk = new NpcTalkCamera();

        /// <summary>ESC 메뉴 멈춤 중 (TownController.EscPause.cs 가 켜고 끔) — 카메라 모드 키(`) · F9 무시</summary>
        public static bool KeysLocked;

        /// <summary>원작 카메라 모드 (장면 +0xd08). 장면은 프로그램 시작 때 한 번 만들어져 0 (0x551aaa) → 맵이 바뀌어도 유지</summary>
        public static int OriginalMode { get; private set; }

        /// <summary>
        /// 방향키가 기준으로 삼을 좌우 각. 원작 시점에서는 늘 고정(180°)이라 카메라가 흔들리거나 합체 연출로 돌아도 이동 방향이 바뀌지 않음
        /// (원작 0x420740 은 카메라를 읽지 않는 월드 고정 방향). 룩뎁 시점에서는 렌더 프로파일의 고정 각.
        /// </summary>
        public float InputYaw
        {
            get
            {
                if (UseOriginal && _hasOriginal) return OriginalYaw;
                var d = RenderProfileApplier.Instance != null ? RenderProfileApplier.Instance.Current : null;
                return d != null ? d.camera.yaw : new CameraSettings().yaw;
            }
        }

        // ------------------------------------------------------------------ 원작 표 (중국판 exe)
        const float TwoPi = Mathf.PI * 2f;
        /// <summary>모드 0·2 위아래 각: +6.2 rad(0x11000a) − 0.1 rad(0x110009) = 6.1 rad ≡ 10.5° 내려다봄</summary>
        static readonly float PitchMode0 = (TwoPi - 6.1f) * Mathf.Rad2Deg;
        /// <summary>모드 1: 6.2 − 0.32 = 5.88 rad ≡ 23.1° 내려다봄 (0x55a3b5)</summary>
        static readonly float PitchMode1 = (TwoPi - 5.88f) * Mathf.Rad2Deg;

        /// <summary>거리 1.2·보정 2.0·0.1 rad 올려다봄 맵 (0x559ea5~0x559fbf: 1004·170236·260243)</summary>
        static readonly HashSet<int> CloseMaps = new HashSet<int> { 1004, 170236, 260243 };
        const int MapForceMode0 = 1017;        // 0x559e8c: 모드 0 강제, 모드 키 막힘 (0x55a70c)
        const int MapFixed1021 = 1021;         // 0x559fc4: 거리 4.6·보정 2.3·0.12 rad 올려다봄, 모드 키·매 프레임 거리 없음
        static readonly HashSet<int> FarMaps = new HashSet<int> { 1016, 1020 };   // 0x41605c: 매 프레임 거리 6.5 고정

        /// <summary>
        /// 원작 미니맵 목록 list_minimap.xml 의 lock="1" 맵 (한국판 64개, 중국판 62개는 그 부분집합). 모드 1 에서 이 맵이면 거리 4.8·최대 5.2,
        /// 아니면 6.36·최대 12 (0x55a2be: UI +0x1b4 미니맵 창 +0xa8e = 지금 맵 항목의 lock, 0x6cf3d0·0x6cf66a, 항목 +0x5c = lock 0x6d100c)
        /// </summary>
        static readonly HashSet<int> MinimapLockMaps = new HashSet<int>
        {
            100901, 100902, 100903, 100906, 101902, 102902, 110904, 110905, 110906, 111904,
            10010001, 10010002, 10010003, 10010004, 10020001, 10020002, 10020003, 10020004, 10030002, 10030003,
            10040904, 10040909, 10040910, 10050904, 10050909, 10050911, 10060904, 10060909, 10060912, 10070904,
            10070909, 10070913, 10070914, 10070915, 10080904, 10080909, 10080915, 10080916, 10080917, 10081915,
            10090904, 10090918, 10090919, 10100904, 10100918, 10100920, 10110904, 10110921, 10110923, 10120904,
            10120922, 10120923, 10130904, 10130923, 10130924, 10140915, 10140918, 10140925, 10150915, 10150918,
            10150926, 10160240, 10160927, 10160928,
        };

        /// <summary>모드 0 전투 거리 5.0 스킬 (+0x1f20, 0x416103~0x416131)</summary>
        static readonly HashSet<int> SkillDist5 = new HashSet<int> { 210050002, 210050102, 210050202, 210050302 };
        /// <summary>모드 0 전투 거리 7.0 스킬 (0x41613c~0x4161c4 범위 비교)</summary>
        static readonly HashSet<int> SkillDist7 = new HashSet<int>
        {
            960011002, 960011003, 960012002, 960012003, 960013002, 960013003, 960016002, 960016003,
            960023001, 960023002, 960023003, 960024001, 960024002, 960024003,
            960027001, 960027002, 960027003, 960031001, 960031002, 960031003,
        };
        /// <summary>모드 0 전투 중 따라가는 비율, 무기 계열 1~6 (0x416292 점프 표 0x416417)</summary>
        static readonly float[] CombatRateByFamily = { 3.8f, 3.2f, 2.6f, 3.6f, 3.6f, 3.6f };

        // ------------------------------------------------------------------ 상태
        /// <summary>caminfo 한 줄 중 카메라에 쓰이는 값 (원작 좌표)</summary>
        struct CamWall { public float C; public int S; }

        // 원작 장면 전역 caminfo 복사본(0xd7c)의 c. 장면은 프로그램 시작 때 한 번 만들어지고 0 으로 채워짐(0x551a4c) → 맵이 바뀌어도 유지
        static float s_minZOrig;
        /// <summary>모드 1·2 에서 맵을 떠날 때 저장한 거리 (0x559be3 → 0x88ea34). 모드 키를 누르면 0 (0x55a7c2)</summary>
        static float s_savedZoom;

        MapWalkArea _parsedFor;
        /// <summary>키 = rangelist 1부터 세는 번호 (확인: exe 0x554ec7)</summary>
        readonly Dictionary<int, CamWall> _walls = new Dictionary<int, CamWall>();
        bool _hasOriginal;
        int _mapId;
        // 카메라 객체 값 (맵·모드가 바뀔 때마다 새로 만듦: x 막이 ±1000, 비율 4.8 — 0x613a6c·0x613abc)
        float _minXOrig = -1000f, _maxXOrig = 1000f;
        float _dist, _minDist, _maxDist, _lookH, _pitch, _rate;
        int _rect = -1;
        Vector3 _eye;
        bool _snap = true, _newCamera;

        void LateUpdate()
        {
            var kb = Keyboard.current;
            if (kb != null && !KeysLocked)   // ESC 메뉴 멈춤 중엔 카메라 키도 막음 (원작 0x472b5f: ESC 메뉴가 열려 있으면 ESC 말고 키를 버림, QA 47)
            {
                // ` = 원작 key_camera(192) 카메라 모드 0→1→2 순환 (사용자 결정 2026-11-26: "원작처럼")
                if (kb.backquoteKey.wasPressedThisFrame) CycleOriginalMode();
                // 룩뎁 게임 시점 전환(사용자 기능)은 F9 로 옮김
                if (kb.f9Key.wasPressedThisFrame) { UseOriginal = !UseOriginal; _snap = true; }
            }
            if (s_modeRequest >= 0) { int m = s_modeRequest; s_modeRequest = -1; SetOriginalMode(m); }   // 설정 창 카메라 줄 (OPTHELP)
            if (Target == null) return;
            HookSummon();

            var area = MapWalkArea.Current;
            if (area != _parsedFor) Parse(area);

            // 이벤트 장면(cam*.xml) · 퀘스트 조사 성공 카메라 (원작 경로 카메라, 27-이벤트장면_트리거_연출.md) — 도는 동안 따라가는 카메라 멈춤
            if (GhostX.Client.QuestFx.DriveCamera(transform)) { _pathStart = -10f; NpcTalk.CancelReturn(); return; }

            // NPC 대화 카메라 (원작 경로 카메라, 32-NPC_대화_카메라.md): 시작 때 원작은 도는 경로 카메라를 모두 뺌(0x41e310) → 합체 카메라도 끊음
            if (NpcTalk.Apply(transform)) { _pathStart = -10f; return; }

            // 합체 경로 카메라가 도는 동안은 따라가는 카메라를 멈춰 둠 (원작: 카메라 얻기 0x43d930 → 0x43f0b0 이 경로 카메라를 먼저 돌려줌 →
            // 따라가는 카메라는 갱신되지 않고, 경로 마지막 키 = 시작 때 카메라 자리라 끝나면 그 자리에서 그대로 이어서 따라감)
            if (SummonPath()) { NpcTalk.CancelReturn(); return; }

            if (UseOriginal && _hasOriginal) Original(area);
            else Lookdev();
            // NPC 대화가 끝난 직후: 대화 카메라 마지막 자리 → 방금 정한 평소 카메라 자리로 부드럽게 (QA #42 사용자 지정, 원작은 즉시)
            NpcTalk.ApplyReturn(transform);
        }

        // ------------------------------------------------------------------ 합체 카메라 연출 (본인만) — 원작 경로 카메라
        // 근거 (확인: 중국판 hmzy.exe, 같은 엔진): 합체 함수 0x4328a0 끝에서 본인 캐릭터(0x43e6b0)면 0x4335c0(0) 호출(0x432aff).
        // 0x4335c0 은 번호별 카메라 연출 함수 — 0 = 합체(0x433d81~0x434182). 경로 카메라(0x40afa0, 장면 8888 과 같은 종류)를 만들어
        // 키 8개를 넣고(0x43a640) 시작(0x40bd10). 계열·성별 구분 없음 (탑승 gx_ride_arm 분기도 같은 곳으로 합류 0x432a37). 해제(0x432b40)는 카메라 없음.
        //  - 키 = (자리, 각, 시각). 자리 = 시작 순간 캐릭터 발 위치(+8, 0x40aa50) + 원작 좌표 오프셋(0x40a8c0 = 단순 더하기 — 캐릭터 방향과 무관, 월드 고정).
        //  - 첫 키·끝 키 = 시작 순간의 카메라 자리·각(0x4335e8~0x433661: 각은 &0xffff 후 0x8000 보다 크면 0x10000−값).
        //  - 각 = (위아래, 좌우, 0), 65536 = 360°, 위아래 + = 내려다봄. 보간 = Catmull-Rom(0x40b684 → 0x7fda2a), 이웃 키 번호는 [0, n−1] 로 자름,
        //    u ≤ 1, 두 키의 자리·각이 같으면 보간 없이 그 키 그대로(0x40b5c3 — 멈춤 구간). 각은 보간 뒤 정수로 자름(0x80039c).
        // 영상 xcsyicgiPtw 0:46.6~0:49.2 (30fps) 와 컷 시각·구도 일치 — 06-카메라.md §10.
        struct PathKey
        {
            public float T; public Vector3 Off; public float Pitch, Yaw;
            public PathKey(float t, float x, float y, float z, int pitch, int yaw) { T = t; Off = new Vector3(x, y, z); Pitch = pitch; Yaw = yaw; }
        }
        /// <summary>합체 경로 카메라 가운데 키 6개 (원작 0x433e69~0x43410c). Off = 캐릭터 발 기준 원작 좌표(x, y, z), 각 = 원작 단위.
        /// 앞뒤로 시작 순간 카메라 키(0초, 2.7초)가 붙음</summary>
        static readonly PathKey[] SummonKeys =
        {
            new PathKey(0.40f,  0.0f, 2.6f, -2.3f, 0x1838, 0),       // 높이 2.6·뒤 2.3 에서 34.1° 내려다봄
            new PathKey(1.40f, -0.8f, 0.8f, -2.3f, -500,   0xc80),   // 낮게(0.8) 옆으로 0.8 비켜 2.7° 올려다봄, 17.6° 돌아 캐릭터를 봄
            new PathKey(1.90f, -0.8f, 0.8f, -2.3f, -500,   0xc80),   // 멈춤
            new PathKey(1.91f,  0.0f, 1.2f, -2.5f, -500,   0),       // 컷: 정면 뒤 2.5·높이 1.2
            new PathKey(2.40f,  0.0f, 1.0f, -1.6f, 0x4b0,  0),       // 1.6 까지 다가가며 6.6° 내려다봄
            new PathKey(2.66f,  0.0f, 1.0f, -1.6f, 0x4b0,  0),       // 멈춤
        };
        /// <summary>합체 경로 카메라 길이 = 마지막 키(시작 카메라로 돌아옴) 시각 (0x434145 2.7)</summary>
        public const float SummonPathTime = 2.7f;
        public bool SummonShotEnabled = true;

        GhostX.Client.View.CharacterView _hooked;
        float _pathStart = -10f;
        // 경로 키 (게임 좌표 자리, 원작 단위 각 x=위아래 y=좌우). 시작 때 만들어 둠
        readonly Vector3[] _pathPos = new Vector3[SummonKeys.Length + 2];
        readonly Vector3[] _pathRot = new Vector3[SummonKeys.Length + 2];
        readonly float[] _pathT = new float[SummonKeys.Length + 2];
        int _pathSeg;

        void HookSummon()
        {
            var v = Target.GetComponentInParent<GhostX.Client.View.CharacterView>();
            if (v == null) v = Target.GetComponentInChildren<GhostX.Client.View.CharacterView>();
            if (v == _hooked) return;
            if (_hooked != null) _hooked.SummonStarted -= OnSummon;
            _hooked = v;
            if (_hooked != null) _hooked.SummonStarted += OnSummon;
        }

        void OnDestroy() { if (_hooked != null) _hooked.SummonStarted -= OnSummon; }

        const float AngleUnit = OriginalPathCamera.AngleUnit;   // 원작 각 단위 (65536 = 360°)

        /// <summary>
        /// 합체 시작 (원작 0x4335c0(0)): 지금 카메라 자리·각을 첫·끝 키로, 캐릭터 발 위치 + 원작 오프셋을 가운데 키로 경로를 만듦.
        /// 원작 좌표 → 게임 좌표는 x·z 부호 반대(카메라 원작 +z = 게임 −z), 각은 좌우 + 180°.
        /// </summary>
        void OnSummon(GhostX.Client.View.CharacterView v)
        {
            if (!SummonShotEnabled) return;
            // 원작 건너뜀 조건(0x433d81): 미니게임 방 창(UI 관리자 +0x108 = CUICtrlMGRoom, mgroom.xml)이 떠 있으면 연출 없음.
            // 리메이크에는 미니게임 방이 없어 늘 연출함 (06-카메라.md §10-4)
            // 원작: 진행 중인 다른 경로 카메라가 있으면 그 위에 새로 쌓임(0x43c200). 리메이크는 합체 경로 하나뿐이라 새로 시작
            var e = transform.eulerAngles;
            // 시작 카메라 각: 원작은 (각 & 0xffff) > 0x8000 이면 0x10000 − 각. 모드 0 의 10.5° 내려다봄은 그대로 +10.5°.
            // 올려다보는 맵(1004 등)·룩뎁 시점 각은 원작 카메라 내부 부호를 확인 못 해 부호 있는 값으로 씀 (06-카메라.md §10, 추정)
            var startRot = new Vector3((int)(Mathf.DeltaAngle(0f, e.x) * AngleUnit), (int)(Mathf.DeltaAngle(OriginalYaw, e.y) * AngleUnit), 0f);
            var feet = Target.position;   // 시작 순간 캐릭터 발 위치 (원작 0x433d9b, 연출 동안 다시 읽지 않음)
            int n = _pathT.Length;
            _pathT[0] = 0f; _pathPos[0] = transform.position; _pathRot[0] = startRot;
            for (int i = 0; i < SummonKeys.Length; i++)
            {
                var k = SummonKeys[i];
                _pathT[i + 1] = k.T;
                _pathPos[i + 1] = feet + new Vector3(-k.Off.x, k.Off.y, -k.Off.z);
                _pathRot[i + 1] = new Vector3(k.Pitch, k.Yaw, 0f);
            }
            _pathT[n - 1] = SummonPathTime; _pathPos[n - 1] = transform.position; _pathRot[n - 1] = startRot;
            _pathSeg = 0;
            _pathStart = Time.time;
        }

        /// <summary>합체 경로 카메라를 그림. 도는 중이면 true (따라가는 카메라는 그동안 멈춤)</summary>
        bool SummonPath()
        {
            float t = Time.time - _pathStart;
            if (t < 0f || t >= SummonPathTime) return false;
            // 원작 보간 규칙(구간 찾기·같은 두 키 멈춤·Catmull-Rom·각 정수 자름)은 OriginalPathCamera 한 곳에 (장면 8888 과 공용)
            OriginalPathCamera.Sample(t, _pathT, _pathPos, _pathRot, ref _pathSeg, out var pos, out var rot);
            transform.SetPositionAndRotation(pos, OriginalPathCamera.GameRotation(rot));
            return true;
        }

        // ------------------------------------------------------------------ 모드·맵 설정 (0x559d60)

        /// <summary>
        /// 원작 카메라 키(key_camera): 모드 0→1→2→0 (0x55a7cf~0x55a80d), 저장 거리 0 으로(0x55a7c2), 카메라를 새로 만듦.
        /// 맵 1017·1021 에서는 막힘 (0x55a70c·0x55a71d). 다른 막힘 조건(이벤트 장면 등)은 06 문서 §9 참고 — 리메이크에 대응 상태가 없어 넣지 않음.
        /// </summary>
        void CycleOriginalMode()
        {
            if (_mapId == MapForceMode0 || _mapId == MapFixed1021)
            {
                Debug.Log($"[GhostX] 카메라 모드: 맵 {_mapId} 에서는 원작처럼 모드를 바꿀 수 없음");
                return;
            }
            s_savedZoom = 0f;
            OriginalMode = (OriginalMode + 1) % 3;
            SetupCamera();
            Debug.Log($"[GhostX] 카메라 모드 {OriginalMode} (원작 모드 키) · 거리 {_dist:0.##}m · 내려다보는 각 {_pitch:0.#}°");
        }

        static int s_modeRequest = -1;

        /// <summary>설정 창(OPTHELP)의 카메라 줄: 모드를 바로 고름 — 다음 LateUpdate 에 ` 키와 같은 규칙(저장 거리 0 · 1017/1021 막힘 · 새 카메라)으로 바꿈</summary>
        public static void RequestOriginalMode(int mode) => s_modeRequest = Mathf.Clamp(mode, 0, 2);

        /// <summary>아직 적용 안 된 요청이 있으면 그 모드, 없으면 지금 모드 (피드백 #25: 시작화면 설정 창 — 카메라가 없는 씬에선 요청이 마을 들어갈 때까지 남음)</summary>
        public static int PendingOrCurrentMode => s_modeRequest >= 0 ? s_modeRequest : OriginalMode;

        void SetOriginalMode(int mode)
        {
            if (mode == OriginalMode) return;
            if (_mapId == MapForceMode0 || _mapId == MapFixed1021)
            {
                Debug.Log($"[GhostX] 카메라 모드: 맵 {_mapId} 에서는 원작처럼 모드를 바꿀 수 없음 (설정 창)");
                return;
            }
            s_savedZoom = 0f;
            OriginalMode = mode;
            SetupCamera();
            Debug.Log($"[GhostX] 카메라 모드 {OriginalMode} (설정 창) · 거리 {_dist:0.##}m · 내려다보는 각 {_pitch:0.#}°");
        }

        /// <summary>맵 설정 함수 0x559d60 의 처음 호출과 같음: 카메라를 새로 만들고 맵·모드 값을 넣음</summary>
        void SetupCamera()
        {
            _minXOrig = -1000f; _maxXOrig = 1000f;   // 새 카메라 (0x613a6c)
            _rate = FollowRate;                        // 0x613abc
            float lookOffset = LookHeight - 1.4f;      // 캐릭터 값 ×2 (모드 0 보정 1.4 + 이 값 = 머리)
            if (_mapId == MapForceMode0) OriginalMode = 0;

            if (CloseMaps.Contains(_mapId))
            {   // 0x559ecd~0x559fbf: 거리 1.2, 보정 2.0, 0~16, 0x11000a +0.1 rad (올려다봄). 저장 거리 안 씀
                Set(1.2f, 0f, 16f, 2.0f + lookOffset, -0.1f * Mathf.Rad2Deg);
            }
            else if (_mapId == MapFixed1021)
            {   // 0x559fd4~0x55a0c6: 거리 4.6, 보정 2.3, 0~16, +0.12 rad
                Set(4.6f, 0f, 16f, 2.3f + lookOffset, -0.12f * Mathf.Rad2Deg);
            }
            else
            {
                switch (OriginalMode)
                {
                    case 1:   // 0x55a221~0x55a3d0
                        bool locked = MinimapLockMaps.Contains(_mapId);
                        Set(locked ? 4.8f : 6.36f, 0f, locked ? 5.2f : 12f, 1.4f + lookOffset, PitchMode1);
                        break;
                    case 2:   // 0x55a3d5~0x55a514: 4.9 를 넣었다가 마지막에 1.2 로 덮음
                        Set(1.2f, 0f, 12f, 1.1f + lookOffset, PitchMode0);
                        break;
                    default:  // 0x55a102~0x55a21c
                        Set(4.9f, 0f, 16f, 1.4f + lookOffset, PitchMode0);
                        break;
                }
                // 모드 1·2 이고 저장 거리가 있으면 그 거리 (0x55a517~0x55a55e)
                if (OriginalMode != 0 && s_savedZoom != 0f) _dist = s_savedZoom;
            }
            _newCamera = true;
        }

        void Set(float dist, float min, float max, float lookH, float pitchDown)
        {
            _dist = dist; _minDist = min; _maxDist = max; _lookH = lookH; _pitch = pitchDown;
        }

        // ------------------------------------------------------------------ 매 프레임

        void Original(MapWalkArea area)
        {
            var p = Target.position;
            // 점프 높이 포함 (JUMP2): 원작은 점프 때 캐릭터 위치 자체가 오르고(0x415460 → 0x68bdb0) 카메라는 그 위치를 따라감(점프 중 비율 2.8).
            // 리메이크 점프는 모델만 띄우므로 그 높이를 더함 — 33-2단_점프.md §10
            if (_hooked != null) p.y += _hooked.HopHeight;
            UpdateRect(area, p);
            if (OriginalMode != 0) WheelZoom();
            else Mode0Distance();

            // 목표 거리는 [최소, 최대] 로 자르고, 정수로 자른 차이가 104 이하면 바로 바뀜 (0x613cb1~0x613d34 — 사실상 즉시)
            float dist = Mathf.Clamp(_dist, _minDist, _maxDist);

            // 고정 방향: 게임 −z 를 보고 _pitch 만큼 내려다봄
            var rot = Quaternion.Euler(_pitch, OriginalYaw, 0f);
            var look = p + Vector3.up * _lookH;
            var want = look + rot * new Vector3(0f, 0f, -dist);

            // caminfo 막이 (원작 좌표 → 게임 좌표는 x·z 부호 반대). 순서도 원작과 같음: z → x 최소 → x 최대 (0x613f27~0x613f74)
            //  원작 카메라 z ≥ c  ⇔ 게임 z ≤ −c  (카메라가 앞쪽 벽 너머로 물러나지 않음)
            //  원작 카메라 x ≥ 최소 ⇔ 게임 x ≤ −최소, 원작 x ≤ 최대 ⇔ 게임 x ≥ −최대
            if (want.z > -s_minZOrig) want.z = -s_minZOrig;
            if (want.x > -_minXOrig) want.x = -_minXOrig;
            if (want.x < -_maxXOrig) want.x = -_maxXOrig;

            // 카메라를 새로 만든 직후 첫 자리 = 캐릭터 + 원작 (0, 2.3, −4.8) = 게임 (0, 2.3, +4.8) (0x55a58b~0x55a5ee → 0x43dd10), 그 뒤 따라감
            if (_newCamera) { _eye = p + new Vector3(0f, 2.3f, 4.8f); _newCamera = false; _snap = false; }
            // 자리는 (목표 − 현재) × 비율 × dt 만큼 다가감. dt 는 0.05 이하로 자름, 남은 거리가 그 이하면 바로 붙음 (0x613f78~0x61405b)
            if (_snap) { _eye = want; _snap = false; }
            else
            {
                float step = _rate * Mathf.Min(Time.deltaTime, 0.05f);
                var d = want - _eye;
                _eye = d.magnitude <= step ? want : _eye + d * step;
            }
            // 회전은 고정값 그대로 — 막이에 걸려 카메라가 멈춰도 캐릭터를 다시 겨누지 않음 (원작: 캐릭터가 화면 아래로 내려옴)
            transform.SetPositionAndRotation(_eye, rot);
            if (Cam != null) Cam.fieldOfView = FieldVerticalFov;
        }

        /// <summary>
        /// 모드 0 매 프레임 거리·비율 (0x415f40 — 캐릭터 갱신 0x413af0 에서 매 프레임). 모드가 0 이 아니면 안 함(0x416015), 맵 1021 은 안 함(0x41604b).
        /// </summary>
        void Mode0Distance()
        {
            if (_mapId == MapFixed1021) return;
            if (FarMaps.Contains(_mapId)) { _dist = 6.5f; return; }   // 0x416074
            var v = _hooked;
            if (v == null) return;

            float combat = 3.8f, normal = 6.5f;   // 0x416098·0x41609f
            // 계열 3 + 특정 대상 종류(0xb, 0x4160a9~0x4160d1) → 전투 거리 6.5: 리메이크에 대응 값이 없어 넣지 않음 (06 문서 §9)
            // 스킬 ID(+0x1f20) 는 대기 복귀(0x423358)에서 0 이 됨 → 스킬 시전 중에만 봄
            if (v.IsSkillAnimating)   // QA-54: 입력 잠금(IsSkillCasting)은 0.5초에 풀려도 동작이 남아 있는 동안은 스킬 거리
            {
                if (SkillDist5.Contains(v.CurrentSkillId)) combat = 5f;
                else if (SkillDist7.Contains(v.CurrentSkillId)) combat = 7f;
            }
            if (v.InCombatStance)   // 상태 ≥ 0xd, ≠ 0x14 (0x4161dd~0x4161f4)
            {
                // 캐릭터 방향(+0x4f0, 회전으로 만든 이동 방향 벡터 0x686d23) 원작 z < −0.1 = 카메라 쪽을 봄 → +1.8 (0x416206~0x41621f)
                var fwd = v.transform.forward;
                if (-fwd.z < -0.1f) combat += 1.8f;
                _dist = combat;
                int fam = v.WeaponFamily;
                if (fam >= 1 && fam <= CombatRateByFamily.Length) _rate = CombatRateByFamily[fam - 1];   // 0x416270~0x416363
            }
            else
            {
                _dist = normal;   // 0x416368~0x416383
                // 점프·낙하(6·7·8)·점프 공격(0x14) → 2.8, 아니면 4.8 (0x416386~0x41640b). 상태 0x18·+0x1f08 은 대응 없음
                _rate = v.IsJumping ? 2.8f : 4.8f;
            }
        }

        /// <summary>
        /// 모드 1·2 마우스 휠 줌 (0x56a5de~0x56a6e4, WM_MOUSEWHEEL, 장면 모드 ≠ 0 일 때만): 거리 −= 휠 값 × 0.001 (한 칸 120 → 0.12m),
        /// 당기면 0.5 이상, 밀면 12 이하로 자름. 그 뒤 카메라가 모드의 [최소, 최대] 로 다시 자름.
        /// </summary>
        void WheelZoom()
        {
            var mouse = Mouse.current;
            if (mouse == null) return;
            float y = mouse.scroll.ReadValue().y;
            if (Mathf.Approximately(y, 0f)) return;
            // Input System 의 휠 값이 Windows 원값(한 칸 120)인지 칸 수(±1)인지 버전마다 달라 둘 다 받음
            float delta = Mathf.Abs(y) >= 60f ? y : y * 120f;
            float d = Mathf.Clamp(_dist, _minDist, _maxDist) - delta * 0.001f;
            if (delta > 0f) d = Mathf.Max(d, 0.5f);
            else d = Mathf.Min(d, 12f);
            _dist = d;
        }

        /// <summary>
        /// 캐릭터가 있는 사각형 찾기 (원작 0x558e60 중 카메라에 쓰이는 부분) → 다른 사각형에 들어서면 그 caminfo 를 카메라에 (0x5592ff·0x559561).
        /// </summary>
        void UpdateRect(MapWalkArea area, Vector3 p)
        {
            if (_mapId == 1) return;   // 0x558e6f: 맵 1 은 사각형 판정을 하지 않음
            // 0x558fcf~0x55902f: 지금 사각형 x·z 안에 그대로 있으면 바꾸지 않음
            if (_rect >= 0 && _rect < area.Rects.Count && area.Rects[_rect].Contains(p.x, p.z)) return;

            bool mounted = _hooked != null && _hooked.WeaponFamily == 4 && _hooked.Armed;
            int found = -1, near = -1;
            for (int i = 0; i < area.Rects.Count; i++)
            {
                var r = area.Rects[i];   // r.Slope = rangelist 5번째 값 = 사각형 바닥 높이 (원작 사각형 +0x4, 0x557380)
                if (r.Contains(p.x, p.z))
                {
                    // 0x55913f~0x559261: 캐릭터 높이가 바닥보다 낮으면 그 사각형이 아님.
                    // 탑승(계열 4) 합체 중: 반올림(y×100+50) ≥ 반올림(바닥×100), 그 밖: 정수(y×100) ≥ 정수(바닥×100) − 32
                    bool ok = mounted
                        ? Mathf.RoundToInt(p.y * 100f + 50f) >= Mathf.RoundToInt(r.Slope * 100f)
                        : (int)(p.y * 100f) >= (int)(r.Slope * 100f) - 32;
                    if (ok) { found = i; break; }
                }
                else if (p.x >= r.X0 && p.x <= r.X1 && p.z >= r.Z0 - 1.2f && p.z <= r.Z1 + 1.2f
                         && Mathf.RoundToInt(p.y * 100f) >= Mathf.RoundToInt(r.Slope * 100f))
                {
                    near = i;   // 0x5593a3~0x55943c: z 로 ±1.2m 여유 안의 사각형 (마지막 것)
                }
            }
            // 0x559444~0x559587: 맞는 사각형이 없고 여유 사각형이 지금 것과 다르면 그것으로
            int rect = found >= 0 ? found : (near >= 0 && near != _rect ? near : _rect);
            if (rect == _rect) return;
            _rect = rect;
            if (rect >= 0 && _walls.TryGetValue(rect + 1, out var w)) ApplyWall(w, area.Rects[rect]);
        }

        /// <summary>caminfo 사각형에 들어섰을 때 카메라 막이 갱신 (원작 0x55a60c~0x55a6ea). r = 게임 좌표 사각형</summary>
        void ApplyWall(CamWall w, MapWalkArea.Rect2 r)
        {
            // 게임 사각형은 원작 x 부호를 뒤집은 것: 원작 x 끝(큰 값) = −r.X0, 원작 x 시작(작은 값) = −r.X1
            if (w.S == -1) _minXOrig = -r.X0;                       // 0x110012 ← 사각형 [+0xc] (x 끝)
            if (w.S == 1) _maxXOrig = -r.X1;                        // 0x110013 ← 사각형 [+0x0] (x 시작)
            if (w.S == 64) { _minXOrig = -1000f; _maxXOrig = 1000f; } // 0x110015
            s_minZOrig = w.C;                                        // 0x110011 ← c
        }

        void Lookdev()
        {
            // 룩뎁 LookdevCameraRig.ApplyPose 와 같은 식 (렌더 프로파일의 게임 시점)
            var d = RenderProfileApplier.Instance != null ? RenderProfileApplier.Instance.Current : null;
            var c = d != null ? d.camera : new CameraSettings();
            var rot = Quaternion.Euler(c.pitch, c.yaw, 0f);
            var pivot = Target.position + Vector3.up * c.targetHeight;
            transform.SetPositionAndRotation(pivot + rot * new Vector3(0f, 0f, -c.distance), rot);
            if (Cam != null) Cam.fieldOfView = c.fov;
            _snap = true;
        }

        void Parse(MapWalkArea area)
        {
            // 모드 1·2 에서 맵을 떠나면 그 거리를 저장 (0x559ba0~0x559be3)
            if (_hasOriginal && OriginalMode != 0) s_savedZoom = Mathf.Clamp(_dist, _minDist, _maxDist);

            _parsedFor = area;
            _walls.Clear();
            _hasOriginal = false;
            _rect = -1;
            if (area == null || area.Rects.Count == 0) return;
            _mapId = area.MapId;

            // "%d : %f %f %f %f %f %f %f %d" = 키 : a b c m x y z s (0x555137)
            foreach (var raw in area.CamInfo)
            {
                var colon = raw.IndexOf(':');
                var v = colon < 0 ? null : raw.Substring(colon + 1).Split((char[])null, System.StringSplitOptions.RemoveEmptyEntries);
                if (colon < 0 || !int.TryParse(raw.Substring(0, colon).Trim(), out var key) || v.Length < 8
                    || !float.TryParse(v[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var c)
                    || !float.TryParse(v[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var m)
                    || !int.TryParse(v[7], NumberStyles.Integer, CultureInfo.InvariantCulture, out var s))
                {
                    Debug.LogError($"[GhostX] 카메라: 맵 {area.MapId} caminfo 한 줄을 읽지 못함 → 이 줄은 카메라 막이에 안 씀: \"{raw}\"");
                    continue;
                }
                if (key < 1 || key > area.Rects.Count)
                {
                    Debug.LogError($"[GhostX] 카메라: 맵 {area.MapId} caminfo 키 {key} 에 해당하는 사각형이 없음 (사각형 {area.Rects.Count}개, 키는 1부터)");
                    continue;
                }
                if (m == 0f && c == 0f) continue;   // 원작도 m·c 가 모두 0 이면 카메라에 보내지 않음 (0x5574ad)
                _walls[key] = new CamWall { C = c, S = (sbyte)s };
            }
            SetupCamera();
            _hasOriginal = true;
        }
    }

    /// <summary>
    /// 원작 경로 카메라(중국판 hmzy.exe 0x40afa0 — 이벤트 장면 cam*.xml·합체·레벨업 연출이 모두 이 종류) 보간. 합체 카메라(FollowCamera)·장면 8888(EvolveScene) 공용.
    /// 근거 06-카메라.md §10-2 (0x40b3cb~0x40b761, 구간 찾기 0x411640):
    /// - 구간 = 지난번 구간 번호부터 앞으로 T_i ≤ t &lt; T_i+1 인 첫 i, 없으면 n−2 (원작 +0x420 에 저장해 다음 프레임에 이어 찾음).
    /// - u = (t − T_i)/(T_i+1 − T_i), 1 보다 크면 1. 이웃 키 번호는 [0, n−1] 로 자름.
    /// - 두 키(i, i+1)의 자리·각이 똑같으면 보간 없이 키 i 그대로 (0x40b5c3 — 멈춤 구간이 이웃 키 쪽으로 출렁이지 않음).
    /// - 아니면 자리·각 각각 Catmull-Rom (0x7fda2a), 각은 보간 뒤 정수로 자름 (0x80039c).
    /// - 각 = (위아래, 좌우, 0) 원작 단위 65536 = 360°, 위아래 + = 내려다봄. 게임 회전 = Euler(위아래, 180° + 좌우) (게임 = 원작 −x·−z).
    /// </summary>
    public static class OriginalPathCamera
    {
        public const float AngleUnit = 65536f / 360f;

        /// <param name="t">경로 시각 (원작: 0 보다 작으면 0)</param>
        /// <param name="cur">지난번 구간 번호 — 경로를 새로 시작할 때 0</param>
        public static void Sample(float t, IReadOnlyList<float> times, IReadOnlyList<Vector3> pos, IReadOnlyList<Vector3> rot,
                                  ref int cur, out Vector3 p, out Vector3 r)
        {
            int n = times.Count;
            if (n < 2) { p = n == 1 ? pos[0] : Vector3.zero; r = n == 1 ? rot[0] : Vector3.zero; return; }
            if (t < 0f) t = 0f;
            int seg = n - 2;
            for (int i = Mathf.Max(0, cur); i < n - 1; i++)
                if (times[i] <= t && t < times[i + 1]) { seg = i; break; }
            cur = seg;
            float den = times[seg + 1] - times[seg];
            float u = den != 0f ? (t - times[seg]) / den : 1f;
            if (u > 1f) u = 1f;
            if (Same(pos[seg], pos[seg + 1]) && Same(rot[seg], rot[seg + 1]))
            {
                p = pos[seg]; r = rot[seg];
                return;
            }
            int a = Mathf.Max(0, seg - 1), d = Mathf.Min(n - 1, seg + 2);
            p = CatmullRom(pos[a], pos[seg], pos[seg + 1], pos[d], u);
            var rr = CatmullRom(rot[a], rot[seg], rot[seg + 1], rot[d], u);
            r = new Vector3((int)rr.x, (int)rr.y, (int)rr.z);
        }

        /// <summary>원작 각 (위아래, 좌우, 0) → 게임 회전</summary>
        public static Quaternion GameRotation(Vector3 rot) => Quaternion.Euler(rot.x / AngleUnit, FollowCamera.OriginalYaw + rot.y / AngleUnit, 0f);

        static bool Same(Vector3 a, Vector3 b) => a.x == b.x && a.y == b.y && a.z == b.z;   // 원작 0x411450 = 그대로 비교

        public static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float u)
        {
            float u2 = u * u, u3 = u2 * u;
            return 0.5f * (2f * p1 + (-p0 + p2) * u + (2f * p0 - 5f * p1 + 4f * p2 - p3) * u2 + (-p0 + 3f * p1 - 3f * p2 + p3) * u3);
        }
    }
}
