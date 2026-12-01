using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GhostX.Client.Net;
using GhostX.Shared.Api;
using GhostX.Client.UI.Hud;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using UnityEngine.Video;

namespace GhostX.Client.UI
{
    /// <summary>
    /// Boot 씬 = 원작 시작 흐름 (근거: 01.Rebuild/03.원작_동작_분석/07-시작화면_진입흐름.md, 영상 krgsaUzze2w 0:00~0:26).
    ///   처음 실행: 회사 로고(logo.bik) → 12세 이용 안내(GX2_rating.bik) → 시작화면
    ///   시작화면 (원작 mainpage.xml): 배경 lobby.bik 반복 + 등급 표시 + 게임시작 / 게임종료 / 옵션 / 동영상(intro.bik).
    ///     원작의 'PC방 혜택' 판과 'PC방' 표시는 뺌 (사용자 지시).
    ///   게임시작 → (로그인은 게임 밖: 웹페이지·런처가 토큰을 넘김. 개발은 Automation/config.json 개발 계정 자동 로그인 — LaunchAuth)
    ///     → 돔 안으로 다가가며 골목으로 겹쳐 바뀜 → 캐릭터 선택 (원작 char_select.xml + 로비 맵 map_1, LobbyStage)
    ///   캐릭터 선택: 뒤로 / 캐릭터생성 / 캐릭터삭제 / 접속. 접속하면 캐릭터가 골목 안쪽으로 달려가고 어두워진 뒤 마을.
    /// 게임 안에는 로그인·가입 화면이 없다 (사용자 결정 2026-11-25). 캐릭터 생성 창은 프로젝트 디자인(UiKit, Pretendard).
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class BootUI : MonoBehaviour
    {
        const float W = 1024f, H = 768f;   // 원작 interface 좌표 기준 화면

        VisualElement _root, _stage, _video, _fade, _center;
        ScrollView _centerSv;
        Label _status, _message;
        bool _busy;
        string _accountName = "";

        OptionPanel _option;   // 원작 설정 창 (시작화면 [옵션], 피드백 #25)

        VideoPlayer _vp;
        RenderTexture _rt;
        Action _videoDone;

        void Start()
        {
            _root = GetComponent<UIDocument>().rootVisualElement;
            _root.Clear();
            UiKit.SetKoreanFont(_root);
            _root.style.backgroundColor = Color.black;

            // 원작 1024×768 화면을 창에 맞춰 키움 (가운데, 남는 곳은 검정)
            _stage = new VisualElement { pickingMode = PickingMode.Ignore };
            _stage.style.position = Position.Absolute;
            _stage.style.width = W; _stage.style.height = H;
            _stage.style.transformOrigin = new TransformOrigin(0, 0);
            _root.Add(_stage);
            _root.RegisterCallback<GeometryChangedEvent>(_ => FitStage());

            _fade = new VisualElement { pickingMode = PickingMode.Ignore };
            _fade.style.position = Position.Absolute;
            _fade.style.left = 0; _fade.style.right = 0; _fade.style.top = 0; _fade.style.bottom = 0;
            _fade.style.backgroundColor = Color.black;
            _fade.style.opacity = 0f;

            // 창(로그인·가입·생성)용 가운데 칸. 화면을 덮는 ScrollView 라 비어 있을 때는 숨겨야 원작 버튼이 눌림
            _center = UiKit.ScrollCenter(_root);
            _centerSv = _center.GetFirstAncestorOfType<ScrollView>();
            CloseCenter();
            _root.Add(_fade);

            SetupVideo();

            if (!string.IsNullOrEmpty(ApiClient.AccessToken)) EnterCharSelect();   // 마을에서 끊겨 돌아온 경우
            else ShowTitle();   // 로고(logo.bik)·12세 안내(GX2_rating.bik) 영상은 빼고 바로 시작화면 (사용자 지시 2026-11-25)

            if (!string.IsNullOrEmpty(NetPump.LastNotice))
            {
                SetMessage(NetPump.LastNotice, UiKit.Notice);
                NetPump.LastNotice = null;
            }
        }

        void FitStage()
        {
            float rw = _root.resolvedStyle.width, rh = _root.resolvedStyle.height;
            if (rw <= 0 || rh <= 0) return;
            float s = Mathf.Min(rw / W, rh / H);
            _stage.style.scale = new Scale(new Vector3(s, s, 1f));
            _stage.style.left = (rw - W * s) * 0.5f;
            _stage.style.top = (rh - H * s) * 0.5f;
        }

        void Update()
        {
            ApplyVideoVolume();
            // 설정 창 ESC = [취소] (게임 안 TownController.Option 과 같음)
            if (_option != null && _option.Visible && Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
            {
                _option.Cancel();
                return;
            }
            // 동영상 건너뛰기: 클릭·ESC·Enter·Space (원작 동작은 미확인 — 추정)
            if (_videoDone == null) return;
            var kb = Keyboard.current; var ms = Mouse.current;
            bool skip = (kb != null && (kb.escapeKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame))
                        || (ms != null && ms.leftButton.wasPressedThisFrame);
            if (skip) FinishVideo();
        }

        void OnDestroy()
        {
            if (_rt != null) _rt.Release();
        }

        // ------------------------------------------------------------------ 동영상 (원작 bik → mp4, tools/ui/import_title_assets.py)

        void SetupVideo()
        {
            _rt = new RenderTexture(640, 480, 0);
            _vp = gameObject.AddComponent<VideoPlayer>();
            _vp.playOnAwake = false;
            _vp.renderMode = VideoRenderMode.RenderTexture;
            _vp.targetTexture = _rt;
            _vp.audioOutputMode = VideoAudioOutputMode.Direct;
            _vp.loopPointReached += _ => { if (!_vp.isLooping) FinishVideo(); };
            _vp.errorReceived += (_, msg) => { Debug.LogWarning("[GhostX] 동영상 오류: " + msg); FinishVideo(); };
        }

        static string VideoPath(string name) => Path.Combine(Application.streamingAssetsPath, "GhostXVideo", name + ".mp4");

        /// <summary>stage 맨 아래에 동영상 화면 (원작 640×480 → 1024×768 꽉 채움)</summary>
        void ShowVideoLayer()
        {
            _video = new VisualElement { pickingMode = PickingMode.Ignore };
            OriginalArt.Place(_video, new RectInt(0, 0, (int)W, (int)H));
            _video.style.backgroundImage = Background.FromRenderTexture(_rt);
            _stage.Add(_video);
        }

        bool PlayVideo(string name, bool loop, Action done)
        {
            var path = VideoPath(name);
            if (!File.Exists(path))
            {
                Debug.LogWarning($"[GhostX] 원작 동영상 {path} 없음 → python -I tools/ui/import_title_assets.py");
                return false;
            }
            _vp.isLooping = loop;
            _vp.url = path;
            _videoDone = loop ? null : done;
            ApplyVideoVolume();
            _vp.Play();
            return true;
        }

        /// <summary>
        /// 동영상 소리 = 배경음 막대를 따름 (#23 2026-12-01). 원작 0x44e021~0x44e03b: BinkSetVolume(트랙 0, 32768 × 배경음 옵션 [0x88f3e8]) — 32768 = Bink 보통 음량(원본 그대로).
        /// 예전엔 Direct 출력 음량 1.0 고정이라 설정 창 막대를 무시했음. 막대 &lt; 1 일 때 Bink(DirectSound) 의 실제 감쇠 곡선은 미확인 → 막대 값 그대로 곱함(추정)
        /// </summary>
        void ApplyVideoVolume()
        {
            if (_vp == null) return;
            float v = GhostX.Client.Audio.GxAudio.BgmVolume;
            if (_vp.GetDirectAudioVolume(0) != v) _vp.SetDirectAudioVolume(0, v);
        }

        void FinishVideo()
        {
            var d = _videoDone;
            _videoDone = null;
            if (d == null) return;
            _vp.Stop();
            d();
        }

        // ------------------------------------------------------------------ 처음 실행: 로고 → 등급 안내

        void PlayIntro()
        {
            ClearStage();
            ShowVideoLayer();
            if (!PlayVideo("logo", false, () =>
                {
                    if (!PlayVideo("GX2_rating", false, ShowTitle)) ShowTitle();
                }))
                ShowTitle();
        }

        // ------------------------------------------------------------------ 시작화면 (원작 mainpage.xml)

        void ClearStage()
        {
            _stage.Clear();
            CloseCenter();
            _option?.Cancel();   // 화면이 바뀌면 설정 창은 저장 없이 닫음
            _message = null;
            LobbyStage.Current?.Clear();
        }

        void ShowTitle()
        {
            ClearStage();
            _root.style.backgroundColor = Color.black;
            _fade.style.opacity = 0f;
            ShowVideoLayer();
            PlayVideo("lobby", true, null);   // 배경 = lobby.bik (로고·저작권 글자 포함) 반복

            // ID_MAINPAGE_SPR_GRADE: 폭력성 · 12세이용가 (m_3.png 696 323 1024 516 → 690 5 1018 198)
            // 등급 표시(폭력성·12세이용가)는 빼라 — 사용자 지시 2026-11-25
            // OriginalArt.Sprite(_stage, "m_3", OriginalArt.R(696, 323, 1024, 516), OriginalArt.R(690, 5, 1018, 198));
            // ID_MAINPAGE_SPR_PCROOM·_PCROOM_INFO(_FRAME)·TXT_PCROOM_INFO(2): PC방 표시·혜택 판 — 사용자 지시로 뺌

            // 버튼 4개 (Main_button.png, 112×38, 상태 세로 4칸)
            OriginalArt.Button(_stage, "main_button", 0, 0, 112, OriginalArt.R(456, 442, 568, 480), OnGameStart);
            OriginalArt.Button(_stage, "main_button", 112, 0, 112, OriginalArt.R(456, 493, 568, 531), Quit);
            OriginalArt.Button(_stage, "main_button", 224, 0, 112, OriginalArt.R(456, 545, 568, 583), ShowOptions);
            OriginalArt.Button(_stage, "main_button", 336, 0, 112, OriginalArt.R(456, 597, 568, 635), PlayMovie);
        }

        /// <summary>게임시작: 런처 토큰 → (에디터·개발 빌드) 개발 계정 자동 로그인 → 캐릭터 선택. 로그인 창 없음</summary>
        void OnGameStart() => Run(async () =>
        {
            var (ok, msg) = await LaunchAuth.AcquireAsync();
            if (!ok) { ShowNotice("로그인", msg); return; }
            if (!string.IsNullOrEmpty(msg)) _accountName = msg;
            StartCoroutine(ToCharSelect());
        });

        /// <summary>안내 한 줄 + 닫기 (시작화면 위 작은 창)</summary>
        void ShowNotice(string title, string text)
        {
            var p = NewPanel(title, 420);
            p.Add(UiKit.Line(text, UiKit.Notice));
            p.Add(UiKit.Btn("닫기", CloseCenter));
        }

        void Quit() => ScreenFade.QuitFaded("시작화면 [종료]");   // QA 53: 페이드아웃 → 종료

        /// <summary>
        /// 시작화면 [옵션] = 게임 안 ESC 메뉴 [옵션] 과 같은 원작 설정 창(option.xml, OptionPanel) — 피드백 #25 (예전엔 "아직 만들지 않았습니다" 알림만 떠 옵션이 안 들어가졌음).
        /// [확인] = 저장 + 적용, [취소] · 닫기 · ESC = 저장 없이 닫기. 창 자료가 없으면 OptionPanel 이 Error 로그를 남김
        /// </summary>
        void ShowOptions()
        {
            CloseCenter();
            if (_option == null) _option = new OptionPanel(_root);
            _option.Open();
        }

        /// <summary>동영상 메뉴: intro.bik 전체 재생, 클릭·ESC 로 건너뜀, 끝나면 시작화면</summary>
        void PlayMovie()
        {
            ClearStage();
            ShowVideoLayer();
            // 원작 0x44e2b0(동영상 닫기): 닫은 동영상이 intro 면 bgm_1 0.7 을 처음부터 다시 틂 (끝까지 봄 · 건너뜀 모두) — 사용자 결정 12-01 원작대로
            if (!PlayVideo("intro", false, () => { GhostX.Client.Audio.GxAudio.PlayBgm("bgm_1", 0.7f); ShowTitle(); })) ShowTitle();
        }

        /// <summary>
        /// 게임시작 → 캐릭터 선택 전환 (영상 krgsaUzze2w 14.5~19.5초, 10fps 로 잼).
        ///   16.0초: 메뉴·로고·등급이 사라지고 로고 없는 돔(ghostx_gstar.bik)만 남음
        ///   16.8~18.3초: 돔이 조금 다가오며(약 1.15배) 그 위로 골목(로비 맵)이 겹쳐 보이다 골목이 됨 — 검은 화면 없음 (크로스페이드)
        ///   17.0~19.5초: 골목 카메라가 뒤에서 캐릭터 쪽으로 다가와 멈춤 → 19.5초에 캐릭터 선택 UI
        /// 시간은 영상 프레임 기준 (확인), 배율·카메라 거리는 추정
        /// </summary>
        IEnumerator ToCharSelect()
        {
            CloseCenter();
            _option?.Cancel();
            foreach (var c in _stage.Children().ToList()) if (c != _video) c.style.display = DisplayStyle.None;
            if (_video == null) ShowVideoLayer();
            PlayVideo("ghostx_gstar", true, null);
            yield return new WaitForSeconds(0.8f);

            var video = _video;
            EnterCharSelect(keepVideo: true);              // 골목 무대·캐릭터를 뒤에 준비 (UI 는 숨김)
            var chrome = _stage.Children().Where(c => c != video).ToList();
            foreach (var c in chrome) c.style.display = DisplayStyle.None;
            var stage = LobbyStage.Current;
            if (stage != null) { stage.PlaceCamera(0f); StartCoroutine(stage.DollyIn()); }

            const float cross = 1.5f;
            float t = 0f;
            while (t < cross)
            {
                t += Time.deltaTime;
                float k = Mathf.Clamp01(t / cross);
                if (video != null)
                {
                    video.style.transformOrigin = new TransformOrigin(Length.Percent(50), Length.Percent(55));
                    video.style.scale = new Scale(Vector3.one * Mathf.Lerp(1f, 1.15f, k));
                    video.style.opacity = 1f - k;
                }
                yield return null;
            }
            _vp.Stop();
            video?.RemoveFromHierarchy();
            if (_video == video) _video = null;
            float rest = stage != null ? stage.DollyInSeconds - cross : 0f;
            if (rest > 0f) yield return new WaitForSeconds(rest);
            foreach (var c in chrome) c.style.display = DisplayStyle.Flex;
        }

        // ------------------------------------------------------------------ 공통 창 (프로젝트 디자인)

        void CloseCenter()
        {
            _center.Clear();
            if (_centerSv != null) _centerSv.style.display = DisplayStyle.None;
        }

        VisualElement NewPanel(string title, float width = 420)
        {
            CloseCenter();
            if (_centerSv != null) _centerSv.style.display = DisplayStyle.Flex;
            var p = UiKit.Panel(width);
            p.pickingMode = PickingMode.Position;
            p.Add(UiKit.Title(title));
            _center.Add(p);
            _status = UiKit.Line("", UiKit.Dim);
            _status.style.marginTop = 10;
            _status.style.minHeight = 20;
            return p;
        }

        void SetStatus(string text, Color color)
        {
            if (_status != null && _status.panel != null) { _status.text = text; _status.style.color = color; return; }
            SetMessage(text, color);
        }

        void ShowError(ApiError e) => SetStatus(e?.Message ?? "알 수 없는 오류", UiKit.Error);

        /// <summary>요청 중 중복 클릭 막기</summary>
        async void Run(Func<Task> work)
        {
            if (_busy) return;
            _busy = true;
            try { await work(); }
            catch (Exception e)
            {
                Debug.LogException(e);
                SetStatus("오류: " + e.Message, UiKit.Error);
            }
            finally { _busy = false; }
        }

        // ------------------------------------------------------------------ 로그인 · 가입 창 — 사용 중단 (2026-11-25)
        // 로그인·가입은 게임 밖(웹페이지·런처)으로 옮김. 코드는 참고용으로 남기되 빌드에서 뺌 (GX_INGAME_LOGIN 을 정의하면 다시 켜짐)
#if GX_INGAME_LOGIN
        void ShowLogin(string email = "")
        {
            var p = NewPanel("로그인", 380);
            var emailF = UiKit.Field("이메일", maxLength: 254);
            emailF.value = email;
            var pwF = UiKit.Field("비밀번호", password: true);
            p.Add(emailF);
            p.Add(pwF);
            p.Add(UiKit.Btn("로그인", () => Run(async () =>
            {
                SetStatus("로그인 중…", UiKit.Dim);
                var r = await ApiClient.Login(emailF.value.Trim(), pwF.value);
                if (!r.Ok) { ShowError(r.Error); return; }
                ApiClient.AccessToken = r.Value.AccessToken;
                _accountName = r.Value.Name;
                StartCoroutine(ToCharSelect());
            }), primary: true));
            p.Add(UiKit.Btn("처음이면 가입하기", () => ShowRegister(emailF.value.Trim())));
            p.Add(UiKit.Btn("닫기", CloseCenter));
            p.Add(_status);
        }

        void ShowRegister(string email)
        {
            var p = NewPanel("가입");
            p.Add(UiKit.Line("이메일로 받은 6자리 코드를 넣어 주세요. 코드는 10분 동안 쓸 수 있습니다.", UiKit.Dim));
            var emailF = UiKit.Field("이메일", maxLength: 254);
            emailF.value = email;
            p.Add(emailF);
            p.Add(UiKit.Btn("인증 코드 받기", () => Run(async () =>
            {
                SetStatus("보내는 중…", UiKit.Dim);
                var r = await ApiClient.SendEmailCode(emailF.value.Trim());
                if (!r.Ok) { ShowError(r.Error); return; }
                SetStatus("메일을 보냈습니다. 받은 편지함(스팸함 포함)을 확인해 주세요.", UiKit.Notice);
            })));

            var codeF = UiKit.Field("인증 코드", maxLength: 6);
            var pwF = UiKit.Field("비밀번호", password: true);
            var pw2F = UiKit.Field("비밀번호 확인", password: true);
            var nameF = UiKit.Field("이름", maxLength: 20);
            p.Add(codeF); p.Add(pwF); p.Add(pw2F); p.Add(nameF);
            p.Add(UiKit.Line("비밀번호 8자 이상 · 이름 2~20자 (캐릭터 이름과 별개)", UiKit.Dim));

            p.Add(UiKit.Btn("가입", () => Run(async () =>
            {
                if (pwF.value != pw2F.value) { SetStatus("비밀번호 확인이 다릅니다.", UiKit.Error); return; }
                SetStatus("가입 중…", UiKit.Dim);
                var r = await ApiClient.Register(new RegisterRequest
                {
                    Email = emailF.value.Trim(), Code = codeF.value.Trim(), Password = pwF.value, Name = nameF.value.Trim(),
                });
                if (!r.Ok) { ShowError(r.Error); return; }
                ApiClient.AccessToken = r.Value.AccessToken;
                _accountName = r.Value.Name;
                StartCoroutine(ToCharSelect());
            }), primary: true));
            p.Add(UiKit.Btn("← 로그인으로", () => ShowLogin(emailF.value.Trim())));
            p.Add(_status);
        }
#endif

        // ------------------------------------------------------------------ 캐릭터 선택 (원작 char_select.xml)

        List<CharacterSummary> _chars = new List<CharacterSummary>();
        int _maxSlots = 3;
        int _sel = -1;
        readonly Label[] _names = new Label[3];
        VisualElement _selMark;
        float _deleteArmedUntil;

        /// <summary>원작 이름 자리 ID_CHARSELECT_TXT_CHAR1~3 · 고른 표시 SELECTED1~3</summary>
        static readonly RectInt[] NameRects = { OriginalArt.R(211, 255, 451, 295), OriginalArt.R(666, 258, 906, 298), OriginalArt.R(431, 284, 671, 324) };
        static readonly RectInt[] MarkRects = { OriginalArt.R(315, 283, 354, 318), OriginalArt.R(766, 282, 805, 307), OriginalArt.R(533, 307, 572, 332) };

        void EnterCharSelect(bool keepVideo = false)
        {
            var video = keepVideo ? _video : null;
            ClearStage();
            if (video != null) { _stage.Add(video); _video = video; }
            else LobbyStage.Current?.PlaceCamera(1f);
            _root.style.backgroundColor = new Color(0f, 0f, 0f, 0f);   // 뒤의 3D 로비 맵이 보이게

            // ID_CHARSELECT_SPR_BACK: '캐릭터선택' 제목 (inven_01.png 0 453 169 512 → 20 20 189 79)
            OriginalArt.Sprite(_stage, "inven_01", OriginalArt.R(0, 453, 169, 512), OriginalArt.R(20, 20, 189, 79));

            for (int i = 0; i < 3; i++)
            {
                int slot = i;
                var l = new Label("") { pickingMode = PickingMode.Position };
                OriginalArt.Place(l, NameRects[i]);
                l.style.fontSize = 20;
                l.style.color = Color.white;
                l.style.unityTextAlign = TextAnchor.MiddleCenter;
                l.style.unityTextOutlineColor = Color.black;
                l.style.unityTextOutlineWidth = 1f;
                l.RegisterCallback<PointerDownEvent>(_ => Select(slot, true));
                _stage.Add(l);
                _names[i] = l;
            }

            // ID_CHARSELECT_TXT_MESSAGE (557 636 967 676, 20pt 흰색 가운데)
            _message = new Label("") { pickingMode = PickingMode.Ignore };
            OriginalArt.Place(_message, OriginalArt.R(557, 636, 967, 676));
            _message.style.fontSize = 20;
            _message.style.color = Color.white;
            _message.style.unityTextAlign = TextAnchor.MiddleCenter;
            _message.style.unityTextOutlineColor = Color.black;
            _message.style.unityTextOutlineWidth = 1f;
            _stage.Add(_message);

            // 버튼 (m_1.png): 뒤로 · 캐릭터생성 · 캐릭터삭제 · 접속
            OriginalArt.Button(_stage, "m_1", 286, 723, 87, OriginalArt.R(565, 726, 652, 760), () => { ShowTitle(); });
            OriginalArt.Button(_stage, "m_1", 375, 723, 87, OriginalArt.R(661, 726, 748, 760), OnCreate);
            OriginalArt.Button(_stage, "m_1", 2, 25, 87, OriginalArt.R(759, 726, 846, 760), OnDelete);
            OriginalArt.Button(_stage, "m_1", 96, 349, 144, OriginalArt.R(853, 714, 997, 760), OnConnect);

            var stage = LobbyStage.Current;
            if (stage != null) { stage.CharacterClicked -= OnStageClicked; stage.CharacterClicked += OnStageClicked; }

            LoadCharacters();
        }

        /// <summary>골목에 앉은 3D 캐릭터를 눌러 고름 (원작, 영상 20.6초)</summary>
        void OnStageClicked(int slot)
        {
            if (_message == null) return;   // 캐릭터 선택 화면이 아닐 때
            if (_centerSv != null && _centerSv.style.display == DisplayStyle.Flex) return;   // 생성 창 등이 떠 있음
            Select(slot, true);
        }

        void SetMessage(string text, Color color)
        {
            if (_message == null) return;
            _message.text = text;
            _message.style.color = color;
        }

        async void LoadCharacters()
        {
            SetMessage("불러오는 중…", UiKit.Dim);
            ApiResult<CharacterListResponse> r;
            try { r = await ApiClient.ListCharacters(); }
            catch (Exception e) { Debug.LogException(e); SetMessage("오류: " + e.Message, UiKit.Error); return; }
            if (_message == null) return;
            if (!r.Ok)
            {
                if (r.Status == 401) { ApiClient.AccessToken = null; ShowTitle(); ShowNotice("로그인", "로그인이 만료됐습니다. 게임시작을 다시 눌러 주세요."); return; }
                ShowError(r.Error);
                return;
            }
            _chars = r.Value.Characters.OrderBy(c => c.Slot).ToList();
            _maxSlots = r.Value.MaxSlots;
            // 원작: 자리마다 캐릭터가 골목에 앉아 있고(CA_IDLE_n), 이름은 고르기 전에는 안 보임 (영상 19.0~20.4초)
            var stage = LobbyStage.Current;
            stage?.Clear();
            for (int i = 0; i < 3; i++)
            {
                var c = _chars.FirstOrDefault(x => x.Slot == i);
                _names[i].text = "";
                if (c != null) stage?.SeatCharacter(i, c.Name, (byte)c.Gender, c.WeaponItemId, c.Costumes);   // 입은 의상까지 (2026-12-01, 원작 캐릭터 목록 = 장비 칸 포함)
            }
            if (_message.text == "불러오는 중…") SetMessage("", UiKit.Dim);
            if (_chars.Count == 0) { SetMessage("캐릭터가 없습니다. '캐릭터생성' 을 눌러 주세요.", UiKit.Notice); _sel = -1; return; }
            if (_chars.Any(c => c.Slot == _sel)) Select(_sel, false);   // 이전에 고른 캐릭터(예: 생성 직후)는 이름표만 다시 표시
            else { _sel = -1; _selMark?.RemoveFromHierarchy(); _selMark = null; }
        }

        CharacterSummary Selected => _chars.FirstOrDefault(c => c.Slot == _sel);

        void Select(int slot, bool click)
        {
            var c = _chars.FirstOrDefault(x => x.Slot == slot);
            if (c == null) return;
            _sel = slot;
            _selMark?.RemoveFromHierarchy();
            if (slot < 3) _selMark = OriginalArt.Sprite(_stage, "inven_01", OriginalArt.R(350, 300, 389, 335), MarkRects[slot]);
            // 원작: 고르면 그 자리 이름 칸(TXT_CHARn)에 노란 "Lv. 63 이름" (영상 20.6초), 다른 자리 이름은 안 보임
            for (int i = 0; i < 3; i++)
            {
                _names[i].text = i == slot ? $"Lv. {c.Level} {c.Name}" : "";
                _names[i].style.color = new Color(1f, 0.9f, 0.2f);
            }
            LobbyStage.Current?.Select(slot, click);
            SetMessage("", Color.white);
        }

        void OnCreate()
        {
            int slot = -1;
            for (int i = 0; i < Mathf.Min(_maxSlots, 3); i++) if (_chars.All(c => c.Slot != i)) { slot = i; break; }
            if (slot < 0) { SetMessage("빈 자리가 없습니다.", UiKit.Notice); return; }
            ShowCreate(slot);
        }

        /// <summary>캐릭터삭제: 3초 안에 한 번 더 눌러야 삭제</summary>
        void OnDelete()
        {
            var c = Selected;
            if (c == null) return;
            if (Time.realtimeSinceStartup > _deleteArmedUntil)
            {
                _deleteArmedUntil = Time.realtimeSinceStartup + 3f;
                SetMessage($"{c.Name} 을(를) 지우려면 한 번 더 누르세요.", UiKit.Notice);
                return;
            }
            _deleteArmedUntil = 0f;
            Run(async () =>
            {
                var r = await ApiClient.DeleteCharacter(c.Id);
                if (!r.Ok) { ShowError(r.Error); return; }
                _sel = -1;
                LoadCharacters();
                SetMessage($"{c.Name} 을(를) 삭제했습니다. (이름은 7일 뒤에 다시 쓸 수 있습니다)", UiKit.Notice);
            });
        }

        /// <summary>
        /// 접속 (영상 22.5~25.5초): UI 가 사라지고, 캐릭터는 그 자리에 선 채 카메라가 골목 뒤쪽으로 물러남 → 마을.
        /// 원작은 마을 장면이 겹쳐 바뀜. 여기서는 씬이 바뀌므로 물러나는 끝 0.5초를 어둡게 한 뒤 마을을 불러옴 (차이)
        /// </summary>
        void OnConnect()
        {
            var c = Selected;
            if (c == null) { SetMessage("캐릭터를 골라 주세요.", UiKit.Notice); return; }
            Run(async () =>
            {
                SetMessage($"{c.Name} 입장 중…", UiKit.Dim);
                var r = await ApiClient.Enter(c.Id);
                if (!r.Ok) { ShowError(r.Error); return; }
                var done = new TaskCompletionSource<bool>();
                StartCoroutine(DollyOutAndFade(done));
                await done.Task;
                var fail = await NetPump.Instance.EnterAsync(r.Value);
                if (fail != null)
                {
                    _fade.style.opacity = 0f;
                    EnterCharSelect();
                    SetMessage(fail, UiKit.Error);
                }
                // 성공하면 NetPump 가 마을 씬을 불러옴
            });
        }

        IEnumerator DollyOutAndFade(TaskCompletionSource<bool> done)
        {
            foreach (var e in _stage.Children()) e.style.display = DisplayStyle.None;
            var stage = LobbyStage.Current;
            if (stage != null) StartCoroutine(stage.DollyOut());
            float dur = stage != null ? stage.DollyOutSeconds : 0.5f, t = 0f;
            while (t < dur)
            {
                t += Time.deltaTime;
                _fade.style.opacity = Mathf.Clamp01((t - (dur - 0.5f)) / 0.5f);
                yield return null;
            }
            _fade.style.opacity = 1f;
            done.TrySetResult(true);
        }

        void ShowCreate(int slot)
        {
            var p = NewPanel($"캐릭터생성 (자리 {slot + 1})");
            var nameF = UiKit.Field("이름", maxLength: 12);
            p.Add(nameF);
            p.Add(UiKit.Line("한글·영문·숫자 2~12자", UiKit.Dim));

            var gender = new DropdownField("성별", new List<string> { "남", "여" }, 0);
            gender.labelElement.style.minWidth = 110; gender.labelElement.style.width = 110;
            p.Add(gender);

            p.Add(UiKit.Line("직업은 없습니다. 장착한 요괴병기 계열이 전투 성격을 정합니다.", UiKit.Dim));

            p.Add(UiKit.Btn("만들기", () => Run(async () =>
            {
                SetStatus("만드는 중…", UiKit.Dim);
                var r = await ApiClient.CreateCharacter(new CreateCharacterRequest
                {
                    Slot = slot,
                    Name = nameF.value.Trim(),
                    Gender = gender.index,
                    AppearanceId = 0,
                });
                if (!r.Ok) { ShowError(r.Error); return; }
                CloseCenter();
                _sel = slot;
                LoadCharacters();
                SetMessage($"{r.Value.Name} 을(를) 만들었습니다.", UiKit.Notice);
            }), primary: true));
            p.Add(UiKit.Btn("취소", CloseCenter));
            p.Add(_status);
        }
    }
}
