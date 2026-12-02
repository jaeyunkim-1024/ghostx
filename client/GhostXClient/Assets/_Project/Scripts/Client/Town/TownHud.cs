using System;
using System.Collections.Generic;
using GhostX.Client.Net;
using GhostX.Client.UI;
using GhostX.Client.UI.Hud;
using GhostX.Client.View;
using GhostX.Shared.Net;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace GhostX.Client.Town
{
    /// <summary>이름표 종류. Boss = 보스 몬스터 (원작 영상: 빨간 이름)</summary>
    /// <summary>Npc = 마을 NPC (흰 이름, HP 막대 없음 — 원작 근거 없음, 추정. 15-NPC_제노바.md)</summary>
    public enum TagStyle { Self, Player, Party, Monster, Boss, Npc }

    /// <summary>
    /// 필드(마을·던전) 화면 UI.
    /// 왼쪽 위 내 정보(HP·MP), 그 아래 파티창, 위 가운데 선택 대상, 아래 가운데 스킬 바 + 경험치 바,
    /// 왼쪽 아래 채팅(전체/파티), 오른쪽 위 접속 정보·던전 버튼, 가운데 알림 배너·초대 창, 사망 창(원작 msgbox — DeathPopup),
    /// 머리 위 이름표(몬스터·파티원은 HP 바), 데미지 숫자.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed partial class TownHud : MonoBehaviour
    {
        public const int MaxLines = 50;
        static readonly Color HpColor = new Color(0.85f, 0.22f, 0.22f);
        static readonly Color MpColor = new Color(0.25f, 0.45f, 0.95f);
        static readonly Color ExpColor = new Color(0.95f, 0.8f, 0.25f);
        static readonly Color PartyColor = new Color(0.55f, 0.8f, 1f);
        static readonly Color BarBg = new Color(0f, 0f, 0f, 0.55f);
        // 이름표: 정보 구성(Lv·이름·HP)은 원작 규칙, 색·글꼴은 프로젝트 UI 디자인 (사용자 결정 2026-11-25: 그래픽·디자인은 원작 아님)
        // 2026-11-26 사용자 "영상과 똑같이": 몬스터 이름표 글자 = 원작 영상 xcsyicgiPtw 3:08 노랑(#DFC636~#EFB51E, "Lv N." 포함 한 색), 보스는 빨강(03 문서 §5)
        static readonly Color MonsterNameColor = new Color(0.92f, 0.78f, 0.22f);
        static readonly Color BossNameColor = UiKit.Error;
        // 머리 위 HP 막대는 원작 그림(infobar·infobar_01·infobar_02) — 색·폭·간격은 NamePlate.SetBarKind
        static float TagBarWidth => NamePlate.PlayerBarWidthPx;
        // 데미지 숫자: 프로젝트 글꼴(Pretendard 계열, UiKit.SetKoreanFont)로 그림. 확대·떠오름·수명 값은 추정
        const float DamageDigit = 32f, DamageDigitStep = 0.8f;
        const float DamagePopScale = 2.0f, DamagePopTime = 0.12f, DamageRise = 25f, DamageLife = 1.0f;

        public Camera Cam;

        // ---- TownController 가 연결하는 동작 ----
        public Action<ChatChannel, string> OnSendChat;
        public Action OnInviteTarget;
        public Action<long, bool> OnInviteAnswer;
        public Action OnPartyLeave;
        public Action<long> OnPartyKick;
        /// <summary>MISSION: 파티 창에서 그 파티원 칸을 누르면 바로 부활시킬 수 있는지 (원작 exe 0x6c38ce: HP 0 · 부활의 생령 (파티) ≥ 1) — TownController.Mission.cs</summary>
        public Func<long, bool> PartyRevivable;
        /// <summary>MISSION: 쓰러진 파티원 칸 누름 → 부활 요청 (원작 exe 0x6c3176 → 0xc89)</summary>
        public Action<long> OnPartyRevive;
        public Action OnDungeonLeave;
        /// <summary>사망 창 선택: true = 부활 아이템 사용, false = 후송</summary>
        public Action<bool> OnRevive;

        VisualElement _root, _tagLayer, _fxLayer;
        ScrollView _log;
        TextField _input;
        Button _channelBtn;
        // 원작 인게임 HUD (userbar·스킬·채팅·퀵·메뉴·미니맵·퀘스트). 원작 그림이 반입 안 됐으면 null 이 아니어도 Loaded=false → 옛 임시 HUD
        OriginalHud _orig;
        bool _built;
        /// <summary>채팅 보기 탭 (OriginalHud.ChatView* — 0 전체 · 1 파티 · 2 크루 · 3 귓속말, QA-27)</summary>
        int _chatView;
        /// <summary>원작 HUD (퀵슬롯 칸 등을 다른 패널이 붙일 때)</summary>
        public OriginalHud Original { get { EnsureBuilt(); return _orig != null && _orig.Loaded ? _orig : null; } }
        ChatChannel _channel = ChatChannel.World;
        Label _info, _banner;
        float _bannerLeft;
        bool _typing;

        // 내 정보
        Label _selfName;
        Bar _selfHp, _selfMp, _exp;
        // 대상
        VisualElement _targetFrame;
        Label _targetName;
        Bar _targetHp;
        Button _inviteBtn;
        // 스킬 바
        readonly List<VisualElement> _cdMasks = new List<VisualElement>();
        // 파티
        VisualElement _partyBox;
        // 팝업
        VisualElement _invitePopup;
        Label _inviteText;
        DeathPopup _death;
        long _inviterId;
        float _inviteLeft;
        // 던전

        sealed class Tag
        {
            public VisualElement Box;
            public NamePlate Plate;   // 이름 글자(한 겹 + 외곽선 + 아래 그림자) + HP 막대 — 사용자 개선 항목 2026-11-26
            public VisualElement Vital;   // 이름 옆 체력 숫자 (빨강·초록)
            public float VitalUntil;
            public bool IsMonster;   // 몬스터·보스 이름표 (몸과 겹침 보정 대상)
            public bool Shown = true;   // QA-51: 지금 display (바뀔 때만 스타일을 씀)
            public float Left, Top;     // QA-51: 놓은 자리 (패널 px — style.translate, left/top 은 0 고정)
            public bool Placed;
        }

        /// <summary>QA-51: 이름표 보임을 바뀔 때만 씀 (display 를 같은 프레임에 켰다 껐다 하면 숨은 이름표도 매 프레임 레이아웃이 다시 돎)</summary>
        static void TagShow(Tag t, bool on)
        {
            if (t.Shown == on) return;
            t.Shown = on;
            t.Box.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
        }

        /// <summary>
        /// QA-51 (몬스터 맵에서 달릴 때 끊김): 이름표 자리를 style.left/top 대신 translate 로 (정수 px).
        /// left/top 은 레이아웃 속성이라 카메라가 움직이는 동안(= 달릴 때) 모든 이름표가 매 프레임 레이아웃을 다시 계산하게 했음 —
        /// translate 는 변환만 바뀌어(UsageHints.DynamicTransform) 레이아웃 · 글자 메시를 다시 만들지 않음
        /// </summary>
        static void TagPlace(Tag t, float left, float top)
        {
            left = Mathf.Round(left); top = Mathf.Round(top);
            if (left == t.Left && top == t.Top && t.Placed) return;
            t.Left = left; t.Top = top; t.Placed = true;
            t.Box.style.translate = new Translate(left, top);
        }
        /// <summary>몬스터 이름표 아랫변(HP 막대)과 지금 몸 최고점 사이 화면 간격 (px) — 모든 몬스터 공통 한 값</summary>
        const float MonsterPlateGapPx = 8f;
        readonly Dictionary<CharacterView, Tag> _tags = new Dictionary<CharacterView, Tag>();
        // QA #43: 이름표끼리 겹치면 위/아래로 비키기 (NplateSpreader — 가까운 쪽 제자리)
        readonly NplateSpreader _nplateSpread = new NplateSpreader();
        readonly List<NplateSpreader.Item> _nplateItems = new List<NplateSpreader.Item>();
        readonly Dictionary<object, float> _nplateShift = new Dictionary<object, float>();
        /// <summary>원작 설정 창 「대상 정보바 표시」(Config Tag) — 끄면 머리 위 이름표 전부 숨김 (OPTHELP, exe 0x6d3a90 첫 조건)</summary>
        public static bool OptTagsShown = true;

        sealed class Floater
        {
            public VisualElement E;
            public Vector3 World;
            public float Age, Life, HalfW, HalfH;
            /// <summary>정적 표시: 떠오름·확대·흐려짐 없이 제자리에 있다가 그냥 사라짐 (내가 맞은 빨강·HP 회복 초록 — 사용자 결정)</summary>
            public bool Static;
            /// <summary>시안 08 'C 바꿔치기' 숫자: 대상을 따라가며 0.5초 동안 0.9em 떠오르고 0.55초에 바로 사라짐 (확대·흐려짐 없음)</summary>
            public bool Swap;
            /// <summary>이름표 오른쪽 '머리 옆' 칸에 붙은 숫자 (몬스터) — 자리는 이름표가 정하고, 여기서는 떠오름만</summary>
            public bool Side;
            // 몬스터 숫자는 12-03 쌓임 확정부터 MonStack (아래 ShowMonsterNumber) — Floater 는 몬스터 아닌 대상만
            public CharacterView Follow;
            public float Height, RisePx;
        }
        /// <summary>대상별 지금 떠 있는 바꿔치기 숫자 (다음 타가 오면 바로 지움 — 늘 하나만)</summary>
        readonly Dictionary<CharacterView, Floater> _swapByTarget = new Dictionary<CharacterView, Floater>();
        readonly List<Floater> _floaters = new List<Floater>();

        /// <summary>HP·MP·경험치 바 (배경 + 채움 + 글자)</summary>
        sealed class Bar
        {
            public VisualElement Root, Fill;
            public Label Text;

            public Bar(float width, float height, Color color, bool withText)
            {
                Root = new VisualElement { pickingMode = PickingMode.Ignore };
                Root.style.width = width; Root.style.height = height;
                Root.style.backgroundColor = BarBg;
                Root.style.marginTop = 2;
                Fill = new VisualElement { pickingMode = PickingMode.Ignore };
                Fill.style.height = Length.Percent(100);
                Fill.style.width = Length.Percent(100);
                Fill.style.backgroundColor = color;
                Root.Add(Fill);
                if (withText)
                {
                    Text = new Label { pickingMode = PickingMode.Ignore };
                    Text.style.position = Position.Absolute;
                    Text.style.left = 0; Text.style.right = 0; Text.style.top = -2;
                    Text.style.unityTextAlign = TextAnchor.MiddleCenter;
                    Text.style.fontSize = Mathf.Max(10, height - 3);
                    Text.style.color = Color.white;
                    Root.Add(Text);
                }
            }

            public void Set(float cur, float max, string text = null)
            {
                var f = max > 0 ? Mathf.Clamp01(cur / max) : 0f;
                Fill.style.width = Length.Percent(f * 100f);
                if (Text != null) Text.text = text ?? $"{Mathf.Max(0, Mathf.RoundToInt(cur))} / {Mathf.RoundToInt(max)}";
            }
        }

        public bool IsTyping => _typing || OtherTyping();
        /// <summary>채팅 칸에 포커스가 있는 동안(입력 중) — 머리 위 「...」 말풍선 (#43, TownController.ChatTyping.cs). 다른 창 입력칸은 안 셈</summary>
        public bool ChatInputTyping => _typing;

        /// <summary>다른 창의 입력칸(거래 돈 · 쪽지 · 마켓 검색 등 — TownController.Social.cs)이 입력 중인지. 입력 중이면 게임 키·이동·채팅 Enter 를 막음</summary>
        public readonly List<Func<bool>> TypingSources = new List<Func<bool>>();

        bool OtherTyping()
        {
            foreach (var f in TypingSources) if (f != null && f()) return true;
            return false;
        }

        /// <summary>다른 창(가방 등)을 붙일 UI 뿌리</summary>
        public VisualElement UiRoot { get { EnsureBuilt(); return _root; } }

        // ---- 바닥 드롭 이름표 (개체 이름표와 같은 방식, CharacterView 가 아닌 Transform 기준) ----
        sealed class WorldLabel
        {
            public Label L;
            public float Height;
            public float HalfW = 90f, HalfH = 10f;
        }
        readonly Dictionary<Transform, WorldLabel> _worldLabels = new Dictionary<Transform, WorldLabel>();

        /// <summary>fontSize·bold: 포털 이름(원작 출구 표지)은 이름표보다 큰 굵은 글자</summary>
        public void AddWorldLabel(Transform t, string text, Color color, float height, int fontSize = 12, bool bold = false)
        {
            EnsureBuilt();
            if (t == null || _worldLabels.ContainsKey(t)) return;
            var l = new Label(text) { pickingMode = PickingMode.Ignore, enableRichText = false };
            float w = Mathf.Max(180f, fontSize * 15f);
            l.style.position = Position.Absolute;
            l.style.width = w;
            l.style.unityTextAlign = TextAnchor.MiddleCenter;
            l.style.fontSize = fontSize;
            if (bold) l.style.unityFontStyleAndWeight = FontStyle.Bold;
            l.style.color = color;
            l.style.unityTextOutlineColor = Color.black;
            l.style.unityTextOutlineWidth = bold ? 1.5f : 1f;
            _tagLayer.Add(l);
            _worldLabels[t] = new WorldLabel { L = l, Height = height, HalfW = w * 0.5f, HalfH = fontSize * 0.8f };
        }

        // 포털 이름(원작 출구 3D 글자)은 화면 UI 층이 아니라 월드 공간 글자(View/WorldText)로 그림 —
        // UI 층은 깊이 판정이 없어 앞 캐릭터를 뚫고 보였음 (사용자 지적 2026-11-26). 여기 남은 AddWorldLabel 은 바닥 드롭 이름표용

        public void SetWorldLabel(Transform t, string text, Color color)
        {
            if (t == null || !_worldLabels.TryGetValue(t, out var w)) return;
            w.L.text = text;
            w.L.style.color = color;
        }

        public void RemoveWorldLabel(Transform t)
        {
            if (t == null || !_worldLabels.TryGetValue(t, out var w)) return;
            w.L.RemoveFromHierarchy();
            _worldLabels.Remove(t);
        }

        // ---- 출구 안내 (원작: 출구 사각형 안에 서면 "[D] 들어간다 / 나간다", D 로 이동 — 영상 krgsaUzze2w 0:44, 0:57)
        // 겉모습 = KeyPrompt (DKEY 2026-11-28: 원작 info.png 칸 — 흰 반투명 판 + 원작 입체 키캡 + 도현체). 자리·문구 규칙은 원작 그대로
        KeyPrompt _exitPrompt;
        Transform _exitAnchor;

        /// <summary>
        /// verb = "들어간다"(문) / "나간다"(걸어 나감) / "맵선택"(시티맵) / "조사한다" / "대화한다". null 이면 숨김.
        /// 자리: 원작 guide.xml (화면 가운데 (−99,−42), 200×85 칸 — 캐릭터 머리 왼쪽). 원작 HUD xml 이 있으면 그 칸 안에 그림.
        /// guide.xml 을 못 읽었을 때만 캐릭터 머리 옆에 붙임 (HudArt 가 xml 없음 Error 를 남김)
        /// </summary>
        public void SetExitPrompt(Transform anchor, string verb)
        {
            EnsureBuilt();
            if (_orig != null && _orig.Loaded && _orig.Guide != null && _orig.Guide.Loaded)
            {
                _orig.SetGuide(verb);
                _exitAnchor = null;
                _exitPrompt?.Set(null);
                return;
            }
            if (_exitPrompt == null)
            {
                _exitPrompt = new KeyPrompt();
                _tagLayer.Add(_exitPrompt);
            }
            _exitAnchor = verb != null ? anchor : null;
            _exitPrompt.Set(verb);
        }

        /// <summary>지금 보이는 출구 안내 (소리 훅 등). 원작 HUD 칸 안의 것이 우선</summary>
        public KeyPrompt ExitPrompt => _orig != null && _orig.Prompt != null ? _orig.Prompt : _exitPrompt;

        // 맵 이름 상자(위 12% 어두운 판 + 흰 글자, 원작 영상 krgsaUzze2w 0:58~1:02)는 이슈 #1 사용자 지정(2026-12-02)으로 제거 —
        // 맵 이동 안내는 노란 일시 알림(Toast) 하나만. 04-포털_맵_표지.md §5-4

        void Start() => EnsureBuilt();

        /// <summary>UI 만들기 — 다른 컴포넌트의 Start 가 먼저 불러도 되게 처음 쓸 때 만든다</summary>
        void EnsureBuilt()
        {
            if (_built) return;
            _built = true;
            var doc = GetComponent<UIDocument>();
            // PanelSettings 가 없으면 HUD 전체(이름표·포털 이름·채팅 등)가 안 그려짐 — 씬 만들기 결함 (2026-11-25). 바로 알 수 있게 오류로 남김
            if (doc.panelSettings == null)
                Debug.LogError("[GhostX] Town HUD 의 UIDocument 에 PanelSettings 가 없음 → HUD 가 안 그려짐. 메뉴 GhostX/Client/씬 만들기 를 다시 실행하세요");
            _root = doc.rootVisualElement;
            _root.Clear();
            _root.pickingMode = PickingMode.Ignore;
            UiKit.SetKoreanFont(_root);

            _tagLayer = Layer();
            _fxLayer = Layer();
            BlockUiNavigation();

            _orig = new OriginalHud(_root);
            if (_orig.Loaded)
            {
                // 원작 HUD: 내 정보·스킬 바·채팅·경험치는 원작 userbar·pet_skill·chat 이 맡음 (09-인게임_HUD.md)
                BuildChatOriginal();
                BuildPartyBox(250);
                _orig.OnNotice = AddNotice;
            }
            else
            {
                BuildChat();
                BuildSelfFrame();
                BuildSkillBar();
            }
            BuildTargetFrame();
            BuildTopRight();
            BuildPopups();
            BuildCombo();

            _banner = new Label { pickingMode = PickingMode.Ignore };
            _banner.style.position = Position.Absolute;
            _banner.style.left = 0; _banner.style.right = 0; _banner.style.top = Length.Percent(28);
            _banner.style.unityTextAlign = TextAnchor.MiddleCenter;
            _banner.style.fontSize = 34;
            _banner.style.unityFontStyleAndWeight = FontStyle.Bold;
            _banner.style.unityTextOutlineColor = Color.black;
            _banner.style.unityTextOutlineWidth = 1.5f;
            _banner.style.display = DisplayStyle.None;
            _root.Add(_banner);
            ReplayChatHistory();   // 맵 · 방을 옮겨 HUD 가 새로 만들어져도 채팅 기록 유지 (2026-11-30 사용자)
        }

        VisualElement Layer()
        {
            var l = new VisualElement { pickingMode = PickingMode.Ignore };
            l.style.position = Position.Absolute;
            l.style.left = 0; l.style.top = 0; l.style.right = 0; l.style.bottom = 0;
            _root.Add(l);
            return l;
        }

        static VisualElement Box(float width)
        {
            var b = new VisualElement();
            b.style.position = Position.Absolute;
            b.style.width = width;
            b.style.backgroundColor = new Color(0f, 0f, 0f, 0.5f);
            b.style.paddingLeft = 8; b.style.paddingRight = 8; b.style.paddingTop = 6; b.style.paddingBottom = 6;
            b.style.borderTopLeftRadius = 6; b.style.borderTopRightRadius = 6; b.style.borderBottomLeftRadius = 6; b.style.borderBottomRightRadius = 6;
            b.style.color = UiKit.Text;
            return b;
        }

        void BuildChat()
        {
            var chat = Box(460);
            chat.style.left = 12; chat.style.bottom = 40;
            _root.Add(chat);

            _log = new ScrollView(ScrollViewMode.Vertical);
            _log.style.height = 170;
            _log.style.fontSize = 14;
            chat.Add(_log);

            var row = UiKit.Row();
            chat.Add(row);
            _channelBtn = new Button(ToggleChannel) { text = "전체" };
            _channelBtn.style.width = 52; _channelBtn.style.height = 24; _channelBtn.style.marginRight = 4;
            row.Add(_channelBtn);
            _input = new TextField { maxLength = 100 };
            _input.style.flexGrow = 1;
            _input.textEdition.placeholder = "Enter 로 채팅 · /p 파티";
            SetupChatInput(_input);
            row.Add(_input);
        }

        /// <summary>
        /// 채팅 입력칸은 입력 모드일 때만 포커스를 받는다 (원작: Enter 로 입력 시작 → Enter 보내기 / Esc 취소).
        /// 평소에는 focusable=false — 방향키가 UI Toolkit 탐색(NavigationMoveEvent)으로 입력칸에 포커스를 주면
        /// IsTyping 이 켜져 이동이 멈추던 문제 (사용자 2026-11-26). 마우스로 입력칸을 누르면 입력 모드.
        /// </summary>
        void SetupChatInput(TextField tf)
        {
            tf.focusable = false;
            tf.RegisterCallback<FocusInEvent>(_ =>
            {
                _typing = true;
                if (_diagPending && _diagFocusAt < 0f) { _diagFocusAt = Time.realtimeSinceStartup; _diagFocusFrame = Time.frameCount; }
                ShowCaretNow(tf);   // #43 포커스 순간 바로 다시 그리기 (커서 색 = ClientTheme.tss)
            });
            tf.RegisterCallback<FocusOutEvent>(e =>
            {
                // #49 3차(12-02 Player.log: 연 그 프레임에 FocusOut 4회): TextField 는 포커스를 안쪽 글자 칸에 넘김 — 입력칸 안쪽으로 옮겨 가는 FocusOut 은 입력 끝이 아님.
                // 예전에는 이것까지 「입력 끝」으로 보고 focusable=false 로 잠가 다음 프레임 재시도(BeginTyping)도 막혀 Enter 로는 포커스가 안 남았음 (마우스는 클릭 기본 동작이 다시 포커스를 줘서 됨)
                var to = e.relatedTarget as VisualElement;
                if (to != null && (to == tf || tf.Contains(to))) return;
                if (Time.frameCount <= _chatOpenedFrame + 1 && _chatRefocusLeft > 0)
                {
                    _chatRefocusLeft--;
                    Debug.LogWarning($"[GhostX] 채팅 입력칸을 연 직후 포커스가 빠짐(프레임 {_chatOpenedFrame} → {Time.frameCount}, {ElemName(e.target as VisualElement)} → {ElemName(to)}) — 다음 프레임에 다시 포커스 (#49)");
                    tf.schedule.Execute(() =>
                    {
                        if (ChatInputFocused()) return;
                        tf.focusable = true; tf.Focus();
                        tf.schedule.Execute(() =>
                        {
                            if (ChatInputFocused()) return;
                            _typing = false; tf.focusable = false; _chatClosedFrame = Time.frameCount;
                            Debug.LogError("[GhostX] 채팅 입력칸 포커스 다시 주기 실패 — Enter 로 채팅 입력이 안 열림 (#49)");
                        }).StartingIn(100);
                    });
                    return;
                }
                _typing = false; tf.focusable = false; _chatClosedFrame = Time.frameCount;
                DiagFlush("첫 글자 없이 입력 끝");
            });
            tf.RegisterCallback<KeyDownEvent>(DiagFirstKey, TrickleDown.TrickleDown);   // #43 진단: 첫 글자 시각
            tf.RegisterCallback<KeyDownEvent>(_ => ClampChatSelection(tf), TrickleDown.TrickleDown);   // 글자 넣기(안쪽 글자 칸 BubbleUp) 전에 커서 바로잡기
            tf.RegisterCallback<KeyDownEvent>(OnInputKey, TrickleDown.TrickleDown);
            tf.RegisterCallback<NavigationSubmitEvent>(e => { if (OpeningEnter()) { e.StopImmediatePropagation(); tf.focusController?.IgnoreEvent(e); } }, TrickleDown.TrickleDown);
            tf.RegisterCallback<PointerDownEvent>(_ => { if (!_typing) BeginTyping(); }, TrickleDown.TrickleDown);
        }

        bool _chatClampWarned;

        /// <summary>
        /// 채팅 칸 커서 · 선택 끝이 글자 수보다 크면 끝으로 당김 (2026-12-02 사용자 「Enter 쳐도 채팅 안 됨」 — v1.0.12 Player.log
        /// ArgumentOutOfRangeException 「startIndex cannot be larger than length of string」 TextEditingUtilities.DeleteSelection ← Insert 54회).
        /// Unity 6000.3 UI Toolkit IME 버그(한글 조합 중 값을 코드로 바꾸면 커서 위치가 옛 길이로 남음 — Unity 이슈트래커 16696 · 12347):
        /// 보낸 뒤 SetValueWithoutNotify("") · Blur 하면 다음 글자마다 예외 → 글자가 안 들어감. 커서만 바로잡고 Unity 처리는 그대로
        /// </summary>
        void ClampChatSelection(TextField tf)
        {
            int len = tf.value?.Length ?? 0;
            if (tf.cursorIndex <= len && tf.selectIndex <= len) return;
            if (!_chatClampWarned)
            {
                _chatClampWarned = true;
                Debug.LogWarning($"[GhostX] 채팅 칸 커서({tf.cursorIndex} · {tf.selectIndex})가 글자 수 {len} 보다 큼 — 끝으로 당김 (Unity 한글 입력기 버그 우회, 첫 1회만 기록)");
            }
            tf.SelectRange(len, len);
        }

        /// <summary>채팅 칸 비우기 — 값과 커서를 같이 0 으로 (값만 비우면 커서가 옛 길이로 남아 다음 입력에서 예외, ClampChatSelection)</summary>
        void ClearChatInput()
        {
            _input.SetValueWithoutNotify("");
            _input.SelectRange(0, 0);
        }

        int _chatClosedFrame = -1;
        /// <summary>BeginTyping 한 프레임 (#49 — 입력을 연 그 Enter 가 입력칸으로 다시 들어오는 것 거르기)</summary>
        int _chatOpenedFrame = -100;

        /// <summary>
        /// 지금 들어온 Enter 가 「채팅 입력을 연 바로 그 Enter」인지 (#49, 2026-12-02).
        /// 원인: TownHud.Update(스크립트 Update 단계)가 Enter 를 보고 입력칸에 Focus() 한 뒤, 같은 프레임의 UI Toolkit 키 이벤트 처리
        /// (PlayerLoop PreLateUpdate.UIElementsUpdatePanels — Update 뒤)가 그 Enter 의 KeyDownEvent 를 막 포커스된 입력칸으로 보냄
        /// → OnInputKey 가 「빈 글 + Enter = 입력 끝」으로 보고 Blur() → 연 즉시 닫힘. 그래서 Enter 로는 절대 포커스가 안 남았고 마우스 클릭만 됐음.
        /// 열린 프레임과 다음 프레임의 Enter 는 먹고 아무것도 안 함.
        /// </summary>
        bool OpeningEnter() => Time.frameCount <= _chatOpenedFrame + 1;

        /// <summary>연 직후 포커스가 빠졌을 때 다시 주는 남은 횟수 (#49 3차)</summary>
        int _chatRefocusLeft;

        static string ElemName(VisualElement v) => v == null ? "없음" : (string.IsNullOrEmpty(v.name) ? v.GetType().Name : $"{v.GetType().Name}#{v.name}");

        // ---- #43 A 진단 (2026-12-03 사용자 「엔터 누르면 한참 뒤에 포커스 잡힘」): Enter 눌림 → 포커스 → 커서 그린 프레임 → 첫 글자 시각(ms)을 채팅을 열 때만 1줄.
        //   Player.log 에 시각이 없어 간격을 못 쟀음 — 원인 확정용. 커서 즉시 표시(ShowCaretNow)는 추정 수정 (이슈 댓글 · HANDOFF 에 명시)
        bool _diagPending;
        float _diagEnterAt = -1f, _diagFocusAt = -1f, _diagShownAt = -1f;
        int _diagEnterFrame, _diagFocusFrame, _diagShownFrame;

        static string Ms(float from, float to) => from < 0f || to < 0f ? "없음" : $"{(to - from) * 1000f:F0}ms";

        void DiagStart()
        {
            _diagPending = true;
            _diagEnterAt = Time.realtimeSinceStartup; _diagEnterFrame = Time.frameCount;
            _diagFocusAt = _diagShownAt = -1f;
        }

        /// <summary>포커스 뒤 첫 Update = 그 앞 프레임 그리기에 커서가 그려짐 (UI Toolkit 은 커서를 깜빡이지 않음 — 포커스가 있으면 늘 그림)</summary>
        void DiagTickShown()
        {
            if (!_diagPending || _diagFocusAt < 0f || _diagShownAt >= 0f || Time.frameCount <= _diagFocusFrame) return;
            if (!ChatInputFocused()) return;
            _diagShownAt = Time.realtimeSinceStartup; _diagShownFrame = Time.frameCount;
        }

        void DiagFirstKey(KeyDownEvent e)
        {
            if (!_diagPending) return;
            if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) return;   // 연 Enter · 보내기 Enter
            if (e.keyCode == KeyCode.None && e.character == '\0') return;
            if (e.keyCode is KeyCode.LeftShift or KeyCode.RightShift or KeyCode.LeftControl or KeyCode.RightControl or KeyCode.LeftAlt or KeyCode.RightAlt) return;
            DiagFlush("첫 글자");
        }

        void DiagFlush(string end)
        {
            if (!_diagPending) return;
            _diagPending = false;
            float now = Time.realtimeSinceStartup;
            Debug.Log($"[GhostX] 채팅 열기 시간 (#43 진단) — Enter→포커스 {Ms(_diagEnterAt, _diagFocusAt)} ({(_diagFocusAt < 0f ? "-" : (_diagFocusFrame - _diagEnterFrame).ToString())}프레임) · Enter→커서 그린 프레임 {Ms(_diagEnterAt, _diagShownAt)} ({(_diagShownAt < 0f ? "-" : (_diagShownFrame - _diagEnterFrame).ToString())}프레임) · Enter→{end} {Ms(_diagEnterAt, now)} ({Time.frameCount - _diagEnterFrame}프레임)");
        }

        /// <summary>
        /// #43 A 추정 수정: 채팅 칸(원작 chat.xml ID_CHAT_EDT_INPUT)은 배경 투명 · 글자색만 지정이라 커서 색이 Unity 기본 런타임 테마(--unity-cursor-color)에 맡겨져
        /// 어두운 채팅 배경 위에서 커서가 잘 안 보였을 수 있음 → 커서 색은 ClientTheme.tss 에서 밝은 글자색(--gx-text)으로 지정(코드 cursorColor 는 6000.3 에서 폐기 예정),
        /// 여기서는 포커스 순간 칸을 바로 다시 그리게만 함. (UI Toolkit 6000.3 커서는 깜빡임이 없어 「깜빡임 리셋」 할 것은 없음 — 포커스가 있으면 늘 그림)
        /// </summary>
        static void ShowCaretNow(TextField tf)
        {
            if (tf == null) return;
            tf.MarkDirtyRepaint();
            tf.Q<TextElement>()?.MarkDirtyRepaint();
        }

        void BeginTyping()
        {
            if (_input == null) return;
            _chatOpenedFrame = Time.frameCount;
            _chatRefocusLeft = 2;
            _input.focusable = true;
            ClampChatSelection(_input);   // 커서가 옛 길이에 남아 있으면 커서가 안 보이고 글자도 안 들어감 (12-02 Player.log)
            ShowCaretNow(_input);   // #43 포커스 전에도 한 번 (같은 프레임 그리기)
            _input.Focus();
            // 포커스가 같은 프레임에 안 붙는 경우(다른 창 요소가 포커스를 쥐고 있던 직후 등) 다음 프레임에 한 번 더 (2026-11-30 사용자 「Enter 로 채팅창 포커스」)
            _input.schedule.Execute(() =>
            {
                if (_input.focusable && !ChatInputFocused()) _input.Focus();
                ClampChatSelection(_input);
                var f = _input.focusController?.focusedElement as VisualElement;
                Debug.Log($"[GhostX] 채팅 입력 시작 — 포커스 {ElemName(f)} · 채팅칸 안 {ChatInputFocused()} · 글자 {(_input.value ?? "").Length} · 커서 {_input.cursorIndex}/{_input.selectIndex}");
            });
        }

        /// <summary>지금 실제 UI 포커스가 채팅 입력칸(안쪽 글자 칸 포함)에 있는지 — UiKit 공통 판정 (#48 · #49)</summary>
        bool ChatInputFocused() => UiKit.HasFocusWithin(_input);

        /// <summary>입력 중이 아닐 때 키보드 탐색(방향키·Tab·Enter 제출)이 UI 포커스를 옮기지 않게 막음 — 게임 키는 게임만 받음</summary>
        void BlockUiNavigation()
        {
            void Block(EventBase e)
            {
                if (IsTyping) return;   // 다른 창 입력칸(TypingSources)에서도 방향키 · Enter 는 글자 편집용
                e.StopImmediatePropagation();
                _root.focusController?.IgnoreEvent(e);
                var f = _root.focusController?.focusedElement as VisualElement;
                if (f != null && !ChatInputFocused()) f.Blur();
            }
            // 모든 입력칸(상점 · 도감 · 거래 · 쪽지 등): 글자 넣기 전에 커서가 글자 수 안인지 — Unity 한글 입력기 버그 우회 (ClampChatSelection, 12-02)
            _root.RegisterCallback<KeyDownEvent>(e =>
            {
                var t = e.target as VisualElement;
                var tf = t as TextField ?? t?.GetFirstAncestorOfType<TextField>();
                if (tf != null) ClampChatSelection(tf);
            }, TrickleDown.TrickleDown);
            _root.RegisterCallback<NavigationMoveEvent>(Block, TrickleDown.TrickleDown);
            _root.RegisterCallback<NavigationSubmitEvent>(Block, TrickleDown.TrickleDown);
            _root.RegisterCallback<NavigationCancelEvent>(Block, TrickleDown.TrickleDown);
        }

        void ToggleChannel()
        {
            _channel = _channel == ChatChannel.World ? ChatChannel.Party : ChatChannel.World;
            if (_channelBtn != null) _channelBtn.text = _channel == ChatChannel.World ? "전체" : "파티";
            _orig?.SetChannelLabel(_channel == ChatChannel.Party);
        }

        /// <summary>원작 chat.xml: 기록(history)·입력(edit)·[전체채팅] 단추(채널 바꾸기)·전체보기/파티 탭(보기 거르기)</summary>
        void BuildChatOriginal()
        {
            _log = _orig.ChatLog;
            _input = _orig.ChatInput;
            if (_input != null) SetupChatInput(_input);
            _orig.OnChatChannelToggle = ToggleChannel;
            _orig.OnChatFilter = view =>
            {
                _chatView = view;
                if (_log == null) return;
                foreach (var c in _log.contentContainer.Children())
                    c.style.display = ChatLineShown(c.userData) ? DisplayStyle.Flex : DisplayStyle.None;
                ChatScrollToEnd();
            };
        }

        void BuildPartyBox(float top)
        {
            _partyBox = Box(250);
            _partyBox.style.left = 12; _partyBox.style.top = top;
            _partyBox.style.display = DisplayStyle.None;
            _root.Add(_partyBox);
        }

        void BuildSelfFrame()
        {
            var f = Box(250);
            f.style.left = 12; f.style.top = 10;
            _root.Add(f);
            _selfName = new Label();
            _selfName.style.fontSize = 15;
            _selfName.style.unityFontStyleAndWeight = FontStyle.Bold;
            f.Add(_selfName);
            _selfHp = new Bar(234, 16, HpColor, true);
            _selfMp = new Bar(234, 12, MpColor, true);
            f.Add(_selfHp.Root);
            f.Add(_selfMp.Root);

            _partyBox = Box(250);
            _partyBox.style.left = 12; _partyBox.style.top = 92;
            _partyBox.style.display = DisplayStyle.None;
            _root.Add(_partyBox);

            // 경험치 바 (화면 아래 끝)
            _exp = new Bar(100, 10, ExpColor, true);
            _exp.Root.style.position = Position.Absolute;
            _exp.Root.style.left = 0; _exp.Root.style.right = 0; _exp.Root.style.bottom = 0;
            _exp.Root.style.width = StyleKeyword.Auto;
            _root.Add(_exp.Root);
        }

        void BuildTargetFrame()
        {
            _targetFrame = Box(300);
            _targetFrame.style.left = Length.Percent(50);
            _targetFrame.style.translate = new Translate(Length.Percent(-50), 0);
            _targetFrame.style.top = 10;
            _targetFrame.style.display = DisplayStyle.None;
            _root.Add(_targetFrame);
            _targetName = new Label();
            _targetName.style.unityTextAlign = TextAnchor.MiddleCenter;
            _targetFrame.Add(_targetName);
            _targetHp = new Bar(284, 14, HpColor, true);
            _targetFrame.Add(_targetHp.Root);
            _inviteBtn = new Button(() => OnInviteTarget?.Invoke()) { text = "파티 초대" };
            _inviteBtn.style.height = 24; _inviteBtn.style.marginTop = 4;
            _targetFrame.Add(_inviteBtn);
        }

        CharacterView _selfView;

        void BuildSkillBar()
        {
            var bar = new VisualElement();
            bar.style.position = Position.Absolute;
            bar.style.left = Length.Percent(50);
            bar.style.translate = new Translate(Length.Percent(-50), 0);
            bar.style.bottom = 18;
            bar.style.flexDirection = FlexDirection.Row;
            _root.Add(bar);
            _skillBar = bar;
        }

        VisualElement _skillBar;

        /// <summary>스킬 칸 (키 번호·이름·MP). 쿨타임은 SetCooldown 으로 칸 위에 어두운 막</summary>
        public void SetSkills(IList<(string Key, string Name, int Mp)> skills)
        {
            EnsureBuilt();
            _orig?.SetSkillNames(skills);
            if (_skillBar == null) return;
            _skillBar.Clear();
            _cdMasks.Clear();
            foreach (var s in skills)
            {
                var slot = new VisualElement();
                slot.style.width = 74; slot.style.height = 58;
                slot.style.marginLeft = 3; slot.style.marginRight = 3;
                slot.style.backgroundColor = new Color(0.1f, 0.11f, 0.14f, 0.85f);
                slot.style.borderTopWidth = 1; slot.style.borderBottomWidth = 1; slot.style.borderLeftWidth = 1; slot.style.borderRightWidth = 1;
                var bc = new Color(0.4f, 0.42f, 0.48f);
                slot.style.borderTopColor = bc; slot.style.borderBottomColor = bc; slot.style.borderLeftColor = bc; slot.style.borderRightColor = bc;
                var key = new Label(s.Key) { pickingMode = PickingMode.Ignore };
                key.style.fontSize = 11; key.style.color = UiKit.Notice; key.style.marginLeft = 3;
                var name = new Label(s.Name) { pickingMode = PickingMode.Ignore };
                name.style.unityTextAlign = TextAnchor.MiddleCenter; name.style.fontSize = 13; name.style.color = UiKit.Text;
                var mp = new Label(s.Mp > 0 ? $"GP {s.Mp}" : "") { pickingMode = PickingMode.Ignore };   // 원작 기력 이름 GP
                mp.style.unityTextAlign = TextAnchor.MiddleCenter; mp.style.fontSize = 10; mp.style.color = MpColor;
                slot.Add(key); slot.Add(name); slot.Add(mp);
                var mask = new VisualElement { pickingMode = PickingMode.Ignore };
                mask.style.position = Position.Absolute;
                mask.style.left = 0; mask.style.right = 0; mask.style.bottom = 0;
                mask.style.height = Length.Percent(0);
                mask.style.backgroundColor = new Color(0f, 0f, 0f, 0.65f);
                slot.Add(mask);
                _cdMasks.Add(mask);
                _skillBar.Add(slot);
            }
        }

        /// <summary>쿨타임 남은 비율 0~1 (1 = 방금 씀)</summary>
        public void SetCooldown(int index, float remainFrac)
        {
            _orig?.SetCooldown(index, remainFrac);
            if (index < 0 || index >= _cdMasks.Count) return;
            _cdMasks[index].style.height = Length.Percent(Mathf.Clamp01(remainFrac) * 100f);
        }

        void BuildTopRight()
        {
            // 사용자 지정 2026-12-03: 오른쪽 위 = KST 현재 날짜 · 시각(yy-MM-dd (요일) HH:mm:ss, 24시간제 — 12-03 날짜 · 요일 추가) 한 줄 → 그 아래 닉네임 · 맵 이름 (같은 글꼴 · 크기 · 색, 오른쪽 맞춤)
            var col = new VisualElement { pickingMode = PickingMode.Ignore, name = "TopRightInfo" };
            col.style.position = Position.Absolute;
            col.style.right = 12; col.style.top = 10;
            col.style.flexDirection = FlexDirection.Column;
            col.style.alignItems = Align.FlexEnd;
            _clock = new Label { pickingMode = PickingMode.Ignore };
            _clock.style.color = UiKit.Dim;
            _clock.style.fontSize = 13;
            _clock.style.unityTextAlign = TextAnchor.MiddleRight;
            col.Add(_clock);
            _info = new Label();
            _info.style.color = UiKit.Dim;
            _info.style.fontSize = 13;
            _info.style.unityTextAlign = TextAnchor.MiddleRight;
            col.Add(_info);
            _root.Add(col);
            TickClock();

            // QA 12 · 31 (사용자 2026-11-29): 오른쪽 위 '던전 바로가기' · '던전 나가기' 버튼 둘 다 없앰(원작에 없음).
            //   던전 입장 = 시티맵 출구 D → 미션 [시작], 귀환 = 미션 결과 창 · ESC 메뉴 [미션포기](OnDungeonLeave — 클리어 전엔 s_00420 확인).
        }

        // ---- KST 시계 (사용자 지정 2026-12-03): PC 시간대와 무관하게 UTC + 9시간. 초가 바뀔 때만 글자를 새로 만듦 (매 프레임 문자열 X)
        static readonly System.TimeSpan KstOffset = System.TimeSpan.FromHours(9);
        Label _clock;
        long _clockSec = -1;

        void TickClock()
        {
            if (_clock == null) return;
            var kst = System.DateTime.UtcNow + KstOffset;
            long sec = kst.Ticks / System.TimeSpan.TicksPerSecond;
            if (sec == _clockSec) return;
            _clockSec = sec;
            // 사용자 지정 12-03: 'yy-MM-dd (요일) HH:mm:ss' 예) 26-12-03 (목) 03:01:30 — 요일은 KST 날짜 기준, 문화권 무관 직접 표
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            _clock.text = kst.ToString("yy-MM-dd", inv) + " (" + KstWeekdays[(int)kst.DayOfWeek] + ") " + kst.ToString("HH:mm:ss", inv);
        }

        static readonly string[] KstWeekdays = { "일", "월", "화", "수", "목", "금", "토" };   // DayOfWeek.Sunday = 0

        /// <summary>예전 '던전 나가기' 버튼 표시용 — 버튼을 없앤 뒤엔 하는 일 없음(호출하는 쪽 유지용)</summary>
        public void SetDungeonMode(bool inDungeon) { }

        void BuildPopups()
        {
            var center = UiKit.Center(_root);
            center.pickingMode = PickingMode.Ignore;

            _invitePopup = UiKit.Panel(340);
            _invitePopup.style.display = DisplayStyle.None;
            _invitePopup.style.marginBottom = 260;
            _inviteText = UiKit.Line("");
            _invitePopup.Add(_inviteText);
            var row = UiKit.Row();
            var yes = UiKit.Btn("수락", () => AnswerInvite(true), primary: true);
            var no = UiKit.Btn("거절", () => AnswerInvite(false));
            yes.style.flexGrow = 1; no.style.flexGrow = 1; no.style.marginLeft = 6;
            row.Add(yes); row.Add(no);
            _invitePopup.Add(row);
            center.Add(_invitePopup);

            // 사망 창 = 원작 공용 메시지 상자 (msgbox.xml). 예전 임시 "마을에서/던전 입구에서 부활" 창은 원작에 없어 지움 (2026-11-26)
            _death = new DeathPopup(_root) { OnRevive = useItem => OnRevive?.Invoke(useItem) };
        }

        /// <summary>QA-25 「파티 수락 : P」 — 파티 초대 물음이 떠 있으면 [수락] (원작 P = 사용자 바 파티 신청 단추 4020 누름 0x47352f → 확인 창, 리메이크는 확인 창이 바로 뜸)</summary>
        public bool KeyAcceptInvite()
        {
            if (_invitePopup == null || _invitePopup.style.display != DisplayStyle.Flex || _inviterId == 0) return false;
            AnswerInvite(true);
            return true;
        }

        void AnswerInvite(bool accept)
        {
            _invitePopup.style.display = DisplayStyle.None;
            if (_inviterId != 0) OnInviteAnswer?.Invoke(_inviterId, accept);
            _inviterId = 0;
        }

        // ------------------------------------------------------------------ 입력

        void OnInputKey(KeyDownEvent e)
        {
            if (e.keyCode != KeyCode.Return && e.keyCode != KeyCode.KeypadEnter) return;
            // #49: 입력을 연 그 Enter(Ctrl+Enter 포함)가 같은/다음 프레임에 여기로 다시 들어옴 → 먹고 끝 (안 거르면 빈 글로 보고 바로 Blur = 포커스 안 감)
            if (OpeningEnter()) { e.StopImmediatePropagation(); _input.focusController?.IgnoreEvent(e); return; }
            if (e.ctrlKey) { SetChatMode(!_chatMode); if (!_chatMode) _input.Blur(); e.StopPropagation(); return; }   // QA-25 Ctrl+Enter = 채팅 전용 모드 켜기/끄기
            var text = _input.value?.Trim();
            if (!string.IsNullOrEmpty(text))
            {
                var ch = _channel;
                if (OnChatCommand != null && OnChatCommand(text)) text = "";   // /g · /[ · /] · /크루초대 (TownController.Social.cs)
                else if (text.StartsWith("/p ") || text.StartsWith("/P ")) { ch = ChatChannel.Party; text = text.Substring(3).Trim(); }
                else if (text.StartsWith("/a ") || text.StartsWith("/A ")) { ch = ChatChannel.World; text = text.Substring(3).Trim(); }
                if (text.Length > 0) OnSendChat?.Invoke(ch, text);
            }
            ClearChatInput();
            if (!_chatMode) _input.Blur();   // 채팅 전용 모드면 보낸 뒤에도 입력칸 유지 (원작 「Enter 입력 없이 지속 채팅」)
            e.StopPropagation();
        }

        // ---- QA-25 채팅 전용 모드 (도움말 1-2 「채팅 전용 모드 : Ctrl + Enter」 · 5-2 「Enter입력없이 지속 채팅 모드 활성화/해제 : Ctrl + Enter」)
        //   켜면 원작 s_01482 「현재 채팅모드입니다.」 (중국판 exe 0x471f35). Esc = 입력 끝 + 모드 끔
        bool _chatMode;
        /// <summary>true 면 Enter 로 채팅 입력을 열지 않음 — NPC · 퀘스트 대화창이 Enter 를 받는 동안 (원작 0x472dfa: 대화창이 보이면 Enter = 대화창, TownController.Keys)</summary>
        public System.Func<bool> EnterTaken;

        void SetChatMode(bool on)
        {
            if (_chatMode == on) return;
            _chatMode = on;
            if (on) AddNotice("현재 채팅모드입니다.");   // s_01482
            Debug.Log($"[GhostX] 채팅 전용 모드 {(on ? "켜짐" : "꺼짐")}");
        }

        /// <summary>화면 좌표(아래가 0)가 UI 위인지 — 그때는 월드 클릭(대상 선택)을 하지 않음</summary>
        public bool IsPointerOverUi(Vector2 screen)
        {
            if (_root == null || _root.panel == null) return false;
            var p = RuntimePanelUtils.ScreenToPanel(_root.panel, new Vector2(screen.x, Screen.height - screen.y));
            var picked = _root.panel.Pick(p);
            return picked != null && picked != _root;
        }

        void Update()
        {
            _orig?.Tick(_selfView != null ? _selfView.transform.position : (Vector3?)null);
            _death?.Tick(Time.deltaTime);
            if (_input == null) return;
            var kb = Keyboard.current;
            // 입력 중 표시만 남고 실제 포커스는 빠진 경우(창이 닫히며 FocusOut 없이 포커스가 사라짐 등) → 입력 중 해제. 이게 남으면 Enter 로 채팅창이 안 열림 (2026-11-30 사용자)
            if (_typing && !ChatInputFocused()) { _typing = false; _input.focusable = false; DiagFlush("첫 글자 없이 포커스 빠짐"); }
            DiagTickShown();   // #43 진단
            // #43: Alt+Enter = 전체 화면 바꾸기(GameSettings) — 채팅 입력을 열지 않음 (12-03 Player.log: Alt+Enter 마다 「채팅 입력 시작」)
            bool alt = kb != null && (kb.leftAltKey.isPressed || kb.rightAltKey.isPressed);
            // Enter(숫자패드 Enter 포함): 입력 시작 (방금 Enter 로 보내고 닫은 같은 프레임에는 다시 열지 않음)
            if (kb != null && !IsTyping && !alt && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame) && Time.frameCount > _chatClosedFrame + 1
                && !(EnterTaken != null && EnterTaken()) && Time.frameCount > GhostX.Client.UI.Hud.NpcDialogPanel.KeyEnterFrame + 1)   // QA-25 대화창이 Enter 를 먹음
            {
                if (kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed) SetChatMode(true);   // QA-25 Ctrl+Enter = 채팅 전용 모드로 입력 시작
                DiagStart();   // #43 진단: Enter 누른 시각
                BeginTyping();
            }
            else if (kb != null && !alt && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame) && !_typing)
            {
                // Enter 를 눌렀는데 채팅을 안 연 이유 (12-02 사용자 「Enter 만 눌러도 포커스가 안 생김」 — 다음 Player.log 로 원인 확정용)
                var f = _root?.focusController?.focusedElement as VisualElement;
                Debug.Log($"[GhostX] Enter — 채팅 안 엶: 다른 창 입력 중 {OtherTyping()} · 대화창 {(EnterTaken != null && EnterTaken())} · 방금 닫음 {Time.frameCount <= _chatClosedFrame + 1} · 대화창 Enter {Time.frameCount <= GhostX.Client.UI.Hud.NpcDialogPanel.KeyEnterFrame + 1} · 포커스 {ElemName(f)}");
            }
            if (kb != null && _typing && kb.escapeKey.wasPressedThisFrame) { SetChatMode(false); _input.Blur(); }
            // QA-25 · QA-27 채팅 보기 탭 단축키 (도움말 5-1): Ctrl+A 전체보기 · Ctrl+P 파티 · Ctrl+G 크루 · Ctrl+W 귓속말 (원작 0x47346c · 0x4733ce · 0x47341d · 0x4734bb)
            // — 입력 중엔 글 편집(전체 선택)이라 안 받음
            if (kb != null && !IsTyping && _orig != null && (kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed))
            {
                if (kb.aKey.wasPressedThisFrame) _orig.ChatShowMode(GhostX.Client.UI.Hud.OriginalHud.ChatViewAll);
                else if (kb.pKey.wasPressedThisFrame) _orig.ChatShowMode(GhostX.Client.UI.Hud.OriginalHud.ChatViewParty);
                else if (kb.gKey.wasPressedThisFrame) _orig.ChatShowMode(GhostX.Client.UI.Hud.OriginalHud.ChatViewCrew);
                else if (kb.wKey.wasPressedThisFrame) _orig.ChatShowMode(GhostX.Client.UI.Hud.OriginalHud.ChatViewWhisper);
            }

            if (_bannerLeft > 0f)
            {
                _bannerLeft -= Time.deltaTime;
                _banner.style.opacity = Mathf.Clamp01(_bannerLeft / 0.6f);
                if (_bannerLeft <= 0f) _banner.style.display = DisplayStyle.None;
            }
            TickToasts();   // 피드백 #45 맵 이동 일시 알림
            TickClock();    // 오른쪽 위 KST 시계 (12-03, 초가 바뀔 때만 갱신)
            TickItemToasts();   // 이슈 #13 아이템 획득 알림 (TownHud.ItemToast.cs)
            if (_inviteLeft > 0f)
            {
                _inviteLeft -= Time.deltaTime;
                if (_inviteLeft <= 0f) { _invitePopup.style.display = DisplayStyle.None; _inviterId = 0; }
            }
        }

        /// <summary>몬스터 이름표를 보이는 내 캐릭터 둘레 수평 거리 (m) — 피드백 11 (2026-11-30). 일반 몬스터 인식 거리(aggro 10m, 957 중 604) — 캡처(지하수로1)에서 15m 도 이름표가 많아 10m</summary>
        public const float MonsterPlateRange = 10f;

        void LateUpdate()
        {
            if (Cam == null || _root == null || _root.panel == null) return;
            foreach (var kv in _tags)
            {
                var v = kv.Key;
                if (v == null) continue;
                var world = v.transform.position + Vector3.up * v.NameHeight;
                bool show = OptTagsShown && !v.IsDead && Vector3.Dot(Cam.transform.forward, world - Cam.transform.position) > 0f;   // OptTagsShown = 설정 「대상 정보바 표시」
                // QA-51: 보임 여부는 끝에서 한 번만 바꿈 (예전엔 매 프레임 Flex 로 켰다가 화면 밖 · 벽 너머면 다시 None → 숨은 이름표마다 매 프레임 레이아웃 무효화)
                if (!show) { TagShow(kv.Value, false); continue; }
                // 피드백 11 (2026-11-30 사용자 요청): 몬스터 이름표(상태창)는 내 캐릭터 둘레 MonsterPlateRange m 안만 — 원작은 거리 조건 없음(0x6d3afb,
                // 03 문서 §5-1)이지만 원작 이름표는 3D 판이라 멀면 작아졌고, 리메이크는 화면 고정 크기라 시야 안 모든 몬스터가 같은 크기로 보였음
                if (kv.Value.IsMonster && _selfView != null)
                {
                    var d = v.transform.position - _selfView.transform.position; d.y = 0f;
                    if (d.sqrMagnitude > MonsterPlateRange * MonsterPlateRange) { TagShow(kv.Value, false); continue; }
                }
                var p = RuntimePanelUtils.CameraTransformWorldToPanel(_root.panel, world, Cam);
                // 정수 픽셀로 반올림 — 소수 좌표면 글자가 픽셀 사이에 걸려 흐리게 보임 (이름표 깨짐 원인 중 하나)
                float bw = kv.Value.Box.resolvedStyle.width;
                float boxLeft = (!float.IsNaN(bw) && bw > 0f) ? p.x - bw * 0.5f : p.x - 80;
                float h = kv.Value.Box.resolvedStyle.height;
                bool hasH = !float.IsNaN(h) && h > 0f;
                // 몬스터: 이름표 아랫변(HP 막대)이 NameHeight 지점(몸 최고점 + 여유)에 오게 — 예전 "중심 기준(p.y−14)"은 큰 이름표에서
                // 위치가 어긋났음. 플레이어는 지금처럼 중심 기준
                // 플레이어: 칭호 줄이 있으면 그 높이만큼 위로 — 이름 · HP 막대는 칭호 없을 때 자리 그대로, 칭호는 그 위 (머리와 겹침 방지 12-02)
                float boxTop = kv.Value.IsMonster && hasH ? p.y - h : p.y - 14 - kv.Value.Plate.TitleHeight;
                // 몬스터: 이름표 아랫변(HP 막대) = 지금 프레임 몸 최고점(동적) 화면 위치 − 고정 여백 MonsterPlateGapPx 하나.
                // 몬스터마다 따로 정한 높이(전 클립 최고점 BodyTop + 여유)를 쓰지 않음 — 모든 몬스터가 같은 간격 (사용자 2026-11-27)
                if (kv.Value.IsMonster && hasH)
                {
                    var bodyTop = RuntimePanelUtils.CameraTransformWorldToPanel(_root.panel, v.transform.position + Vector3.up * v.LiveBodyTop(), Cam);
                    boxTop = bodyTop.y - MonsterPlateGapPx - h;
                }
                // 화면 밖으로 나가면 화면 안쪽에 붙임 (큰 보스 이름표가 화면 위로 사라지던 문제)
                // 단, 주인 몸(발~이름표 높이)이 화면에 전혀 안 보이면 이름표도 숨김 — 화면 밖 몬스터 이름표가 가장자리에
                // 붙어 보이던 문제 (사용자 2026-11-27: "맵에서 안 보이는 요괴 이름은 안 보여도 됨")
                var panelRect = _root.panel.visualTree.layout;
                if (!float.IsNaN(panelRect.width) && panelRect.width > 0f)
                {
                    var feet = RuntimePanelUtils.CameraTransformWorldToPanel(_root.panel, v.transform.position, Cam);
                    float halfW = (!float.IsNaN(bw) && bw > 0f) ? bw * 0.5f : 80f;
                    bool offX = p.x + halfW * 0.25f < 0f || p.x - halfW * 0.25f > panelRect.width;
                    bool offY = Mathf.Min(p.y, feet.y) > panelRect.height || Mathf.Max(p.y, feet.y) < 0f;
                    if (offX || offY) { TagShow(kv.Value, false); continue; }

                    if (boxTop < 2f) boxTop = 2f;
                    if (hasH && boxTop + h > panelRect.height - 2f) boxTop = panelRect.height - 2f - h;
                    if (!float.IsNaN(bw) && bw > 0f) boxLeft = Mathf.Clamp(boxLeft, 2f, Mathf.Max(2f, panelRect.width - bw - 2f));
                }
                // NPLATE: 벽 너머(카메라에서 이름표 자리가 맵에 가려짐)면 숨김 — 원작 이름표는 깊이 판정하는 3D 판 (03 문서 §5-1, NplateSight). 내 이름표는 제외
                if (v != _selfView && !NplateSight.Visible(v, Cam)) { TagShow(kv.Value, false); continue; }
                TagShow(kv.Value, true);
                TagPlace(kv.Value, boxLeft, boxTop);
                NplateCollect(v, kv.Value, boxLeft, boxTop, bw);   // QA #43 겹침 비키기 후보
            }
            NplateApply();   // QA #43: 겹친 이름표를 위/아래로 비킴 (가까운 쪽 제자리)

            List<Transform> gone = null;
            foreach (var kv in _worldLabels)
            {
                if (kv.Key == null) { (gone ??= new List<Transform>()).Add(kv.Key); continue; }
                var world = kv.Key.position + Vector3.up * kv.Value.Height;
                float depth = Vector3.Dot(Cam.transform.forward, world - Cam.transform.position);
                bool show = kv.Key.gameObject.activeInHierarchy && depth > 0.3f;
                kv.Value.L.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
                if (!show) continue;
                var p = RuntimePanelUtils.CameraTransformWorldToPanel(_root.panel, world, Cam);
                kv.Value.L.style.left = p.x - kv.Value.HalfW;
                kv.Value.L.style.top = p.y - kv.Value.HalfH;
            }
            if (gone != null) foreach (var t in gone) { _worldLabels[t].L.RemoveFromHierarchy(); _worldLabels.Remove(t); }

            if (_exitPrompt != null && _exitAnchor != null)
            {
                // 캐릭터 머리 오른쪽 (영상)
                var world = _exitAnchor.position + Vector3.up * 1.7f;
                if (Vector3.Dot(Cam.transform.forward, world - Cam.transform.position) > 0f)
                {
                    var p = RuntimePanelUtils.CameraTransformWorldToPanel(_root.panel, world, Cam);
                    _exitPrompt.style.left = p.x + 18;
                    _exitPrompt.style.top = p.y - 16;
                }
            }

            for (int i = _floaters.Count - 1; i >= 0; i--)
            {
                var f = _floaters[i];
                f.Age += Time.deltaTime;
                if (f.Age >= f.Life) { f.E.RemoveFromHierarchy(); _floaters.RemoveAt(i); continue; }
                if (f.Swap)
                {
                    // 시안 08 C 바꿔치기: 대상 몸통 위쪽에서 시작해 0.5초 동안 0.9em 떠오름, 0.55초에 바로 사라짐 (확대·흐려짐 없음)
                    if (f.Follow == null || f.Follow.IsDead)
                    {
                        f.E.RemoveFromHierarchy(); _floaters.RemoveAt(i);
                        if (f.Follow != null && _swapByTarget.TryGetValue(f.Follow, out var cur) && cur == f) _swapByTarget.Remove(f.Follow);
                        continue;
                    }
                    if (f.Side) { f.E.style.marginTop = Mathf.Round(-Mathf.Min(f.Age, 0.5f) / 0.5f * f.RisePx); continue; }
                    var wp = f.Follow.transform.position + Vector3.up * f.Height;
                    if (Vector3.Dot(Cam.transform.forward, wp - Cam.transform.position) <= 0f) { f.E.style.display = DisplayStyle.None; continue; }
                    f.E.style.display = DisplayStyle.Flex;
                    var sp = RuntimePanelUtils.CameraTransformWorldToPanel(_root.panel, wp, Cam);
                    float top = sp.y - f.HalfH - Mathf.Min(f.Age, 0.5f) / 0.5f * f.RisePx;
                    // 이름표와 겹치지 않게: 숫자 윗변이 이름표 아랫변보다 위로 가면 그 아래로 내림 (사용자: 이름표·몸 겹침 금지)
                    if (_tags.TryGetValue(f.Follow, out var tg) && tg.Shown)
                    {
                        float tagBottom = tg.Top + tg.Box.resolvedStyle.height;   // QA-51: 자리는 translate 라 resolvedStyle.top 이 아니라 놓은 값
                        if (!float.IsNaN(tagBottom) && top < tagBottom + 2f) top = tagBottom + 2f;
                    }
                    f.E.style.left = Mathf.Round(sp.x - f.HalfW);
                    f.E.style.top = Mathf.Round(top);
                    continue;
                }
                var p = RuntimePanelUtils.CameraTransformWorldToPanel(_root.panel, f.World, Cam);
                f.E.style.left = p.x - f.HalfW;
                if (f.Static) { f.E.style.top = p.y - f.HalfH; continue; }   // 캐릭터 체력 숫자: 애니메이션 없음 (사용자 결정 2026-11-26)
                f.E.style.top = p.y - f.HalfH - f.Age * DamageRise;
                // 원작: 크게 떴다가 줄어들고(확인: 영상), 끝에서 흐려지며 사라짐 — 시간은 추정
                float k = f.Age < DamagePopTime ? 1f - f.Age / DamagePopTime : 0f;
                float sc = Mathf.Lerp(1f, DamagePopScale, k * k);
                float tail = Mathf.Clamp01((f.Age - f.Life * 0.65f) / (f.Life * 0.35f));
                sc *= 1f - 0.35f * tail;
                f.E.style.scale = new Scale(new Vector3(sc, sc, 1f));
                f.E.style.opacity = 1f - tail;
            }
            TickMonStacks();
            UpdateCombo();
            TickVitals();
            TickInfo();
        }

        // ------------------------------------------------------------------ 이름표

        /// <summary>QA #43: 이번 프레임 배치한 이름표를 겹침 비키기 후보로 (판정 = 이름 글자 + 막대 판 NamePlate.Root, 상자 160px 가운데 정렬)</summary>
        void NplateCollect(CharacterView v, Tag t, float boxLeft, float boxTop, float bw)
        {
            var r = t.Plate.Root.layout;   // 상자 안 자리 (지난 레이아웃)
            if (float.IsNaN(r.width) || r.width <= 0f || float.IsNaN(r.height) || r.height <= 0f) return;   // 아직 레이아웃 전 — 다음 프레임부터
            float left = (!float.IsNaN(bw) && bw > 0f) ? boxLeft + r.x : boxLeft + 80f - r.width * 0.5f;
            _nplateItems.Add(new NplateSpreader.Item
            {
                Key = t, Left = left, Top = boxTop + r.y, W = r.width, H = r.height,
                Depth = Vector3.Dot(Cam.transform.forward, v.transform.position - Cam.transform.position),
                Order = v.GetInstanceID(),
            });
        }

        /// <summary>QA #43: 겹친 이름표를 위/아래로 비켜 그림 (NplateSpreader — 가까운 쪽 제자리, 부드럽게 따라가 깜빡임 없음)</summary>
        void NplateApply()
        {
            _nplateSpread.Resolve(_nplateItems, Time.deltaTime, 2f, _nplateShift);   // 빈 목록이어도 불러 사라진 이름표 상태를 정리
            foreach (var it in _nplateItems)
            {
                if (!_nplateShift.TryGetValue(it.Key, out var dy) || Mathf.Abs(dy) < 0.5f) continue;
                var t = (Tag)it.Key;
                TagPlace(t, t.Left, t.Top + dy);
            }
            _nplateItems.Clear();
        }

        /// <summary>그 캐릭터 이름표(이름 · 레벨 · HP 막대)의 화면 사각형 (패널 좌표). 없거나 아직 배치 전이면 Rect.zero</summary>
        public Rect TagRect(CharacterView v)
        {
            if (v == null || !_tags.TryGetValue(v, out var t) || t.Plate == null) return Rect.zero;
            if (!t.Shown) return Rect.zero;
            var r = t.Plate.Root.worldBound;
            return float.IsNaN(r.width) || r.width <= 0f ? Rect.zero : r;
        }

        public void AddTag(CharacterView v, TagStyle style)
        {
            EnsureBuilt();
            if (_tags.ContainsKey(v)) { SetTagStyle(v, style); return; }
            var box = new VisualElement { pickingMode = PickingMode.Ignore };
            box.style.position = Position.Absolute;
            box.style.left = 0; box.style.top = 0;   // QA-51: 자리는 translate (TagPlace)
            box.usageHints = UsageHints.DynamicTransform;
            box.style.width = 160;
            box.style.alignItems = Align.Center;
            // 이름표: 전용 고품질 글꼴 + 겹글자 3D 느낌 + 둥근 HP 막대 (NamePlate — 글꼴은 NamePlate.Selected 하나로 교체)
            var plate = new NamePlate(TagBarWidth);
            plate.SetText(v.DisplayName);
            box.Add(plate.Root);
            _tagLayer.Add(box);
            _tags[v] = new Tag { Box = box, Plate = plate };
            if (style == TagStyle.Self) _selfView = v;
            SetTagStyle(v, style);
        }

        public void SetTagStyle(CharacterView v, TagStyle style)
        {
            if (v == null || !_tags.TryGetValue(v, out var t)) return;
            // 원작 (확인: 영상 0:31·2:30): 몬스터 노란 글씨 + 빨간 HP 막대, 보스 빨간 글씨,
            // 플레이어 흰 이름 + 노란 레벨 + 파란 막대 (막대가 HP 인지는 추정). 파티원 색은 원작 근거 없음 — 기존 색 유지
            t.Plate.SetNameColor(style == TagStyle.Monster ? MonsterNameColor
                : style == TagStyle.Boss ? BossNameColor
                : style == TagStyle.Party ? PartyColor : Color.white);
            bool monster = style == TagStyle.Monster || style == TagStyle.Boss;
            t.IsMonster = monster;
            t.Plate.SetBarKind(monster);   // 몬스터 빨강→주황 / 캐릭터 파랑 (원작 영상 3:08 — 예전 리메이크는 캐릭터도 빨강이었음)
            t.Plate.Bar.style.display = style == TagStyle.Npc ? DisplayStyle.None : DisplayStyle.Flex;
        }

        /// <summary>원작 이름표 글자 (확인: 영상) — 몬스터 "Lv 10. 이름", 플레이어 "이름 (12)"</summary>
        public static string MonsterTagText(string name, int level) => level > 0 ? $"Lv {level}. {name}" : name;
        public static string PlayerTagText(string name, int level) =>
            level > 0 ? $"{Escape(name)} <color=#FFD84A>({level})</color>" : Escape(name);
        static string Escape(string s) => string.IsNullOrEmpty(s) ? "" : s.Replace("<", "&lt;");

        /// <summary>머리 위 이름표 칭호 줄 (피드백 5 후속) — titleId 0 이면 숨김, titles.csv 에 없으면 Error 후 숨김</summary>
        public void SetTagTitle(CharacterView v, int titleId)
        {
            if (v == null || !_tags.TryGetValue(v, out var t)) return;
            string name = null;
            if (titleId != 0 && !(ClientData.Data != null && ClientData.Data.Titles.TryGetValue(titleId, out var def) && (name = def.Name) != null))
                Debug.LogError($"[GhostX] 이름표 칭호 표시 실패: 칭호 {titleId} 가 titles.csv 에 없음");
            t.Plate.SetTitle(name);
        }

        public void SetTagText(CharacterView v, string text)
        {
            if (v != null && _tags.TryGetValue(v, out var t)) t.Plate.SetText(text);
        }

        public void SetTagHp(CharacterView v, int hp, int max)
        {
            if (v != null && _tags.TryGetValue(v, out var t)) t.Plate.SetBar(hp, max);
        }

        public void RemoveTag(CharacterView v)
        {
            if (v != null && _tags.TryGetValue(v, out var t)) { t.Box.RemoveFromHierarchy(); _tags.Remove(v); }
            if (v != null && _monStacks.TryGetValue(v, out var ms)) ReleaseMonStack(ms);   // 몬스터 사라짐 → 쌓인 데미지 숫자 정리
            if (v == _selfView) _selfView = null;
        }

        // ------------------------------------------------------------------ 연출

        /// <summary>
        /// 머리 위 숫자 (프로젝트 글꼴 글자, 종류는 DamageFont). 원작 그림 글꼴은 쓰지 않음 (CombatArt 는 항상 null).
        /// 치명타는 숫자가 아니라 콤보 카운터 위 CRITICAL 로 표시 (원작, ShowComboHits)
        /// </summary>
        public void ShowNumber(Vector3 world, long amount, DamageFont font)
        {
            EnsureBuilt();
            var text = Math.Max(0L, amount).ToString();
            float s = UiScale;
            float size = DamageDigit * s, step = size * DamageDigitStep;
            var digits = CombatArt.Digits(font);
            VisualElement e;
            float w;
            if (digits != null)
            {
                e = new VisualElement { pickingMode = PickingMode.Ignore };
                w = step * (text.Length - 1) + size;
                e.style.width = w; e.style.height = size;
                for (int i = 0; i < text.Length; i++)
                {
                    var d = new VisualElement { pickingMode = PickingMode.Ignore };
                    d.style.position = Position.Absolute;
                    d.style.left = i * step; d.style.top = 0;
                    d.style.width = size; d.style.height = size;
                    d.style.backgroundImage = new StyleBackground(digits[text[i] - '0']);
                    e.Add(d);
                }
            }
            else
            {
                var l = new Label(text) { pickingMode = PickingMode.Ignore };
                w = 120f;
                l.style.width = w;
                l.style.unityTextAlign = TextAnchor.MiddleCenter;
                l.style.fontSize = size * 0.8f;
                l.style.unityFontStyleAndWeight = FontStyle.Bold;
                l.style.color = FontColor(font);
                l.style.unityTextOutlineColor = new Color(0f, 0f, 0f, 0.85f);
                l.style.unityTextOutlineWidth = 1.5f;
                e = l;
            }
            e.style.position = Position.Absolute;
            e.style.transformOrigin = new TransformOrigin(Length.Percent(50), Length.Percent(50));
            _fxLayer.Add(e);
            // 위치 무작위 흔들림 없음 — 같은 대상은 같은 자리 (사용자 확정 2026-11-26)
            // 내가 받은 데미지(빨강)·HP 회복(초록)은 정적 표시 — 떠오름·확대 없이 제자리 후 사라짐 (사용자 결정, 원작과 다른 개선)
            bool isStatic = font == DamageFont.Char || font == DamageFont.Hp;
            _floaters.Add(new Floater { E = e, World = world, Life = DamageLife, HalfW = w * 0.5f, HalfH = size * 0.5f, Static = isStatic });
        }

        // ---- 몬스터가 받는 숫자·GP 상승 — 사용자 확정 시안 08 (2026-11-26): 1 C 바꿔치기 · 2 기울기 보통 −12° · 3 경험치/BP 알림 켜기
        //   글꼴 ② Chakra Petch 굵은 기울임 + 추가 기울임 −12°×0.45 = −5.4° (08: .num .t skewX(var(--skew)*.45), 글꼴 자체 기울임과 겹치지 않게),
        //   그라데이션 '나 홀로그램'(08 .f: 위 = hi 55%+mid · 50% = mid · 아래 = mid 70%+lo), 검은 남색 외곽(08 .e: rgba(6,10,20,.9)),
        //   크기 '아주 작게' = 이름표 글자(16px)의 1.02/1.25 (08: 숫자 1.02cqw ÷ 이름표 1.25cqw), 숫자 천 단위 쉼표(08 toLocaleString).
        //   C 바꿔치기: 같은 대상에 다음 숫자가 오면 앞 숫자를 바로 지움(늘 하나만). 0.5초 동안 0.9em 떠오르고 0.55초에 바로 사라짐(08 frame()).
        //   치명타는 색만(크기 같음). 자리: 몬스터는 이름표 오른쪽 '머리 옆'(캐릭터 빨강·초록과 같은 규칙) — 사용자: "너무 높다" →
        //   "몸 위에 두면 몸을 가린다" (2026-11-26). 이름표는 몸 최고점(모든 클립·프레임) + 0.25m 위라 몸 실루엣 밖. 내 GP 는 머리 위
        public enum NumKind { Mob, Skill, Crit, Gp, Miss }
        const float TargetNumSizeRatio = 1.02f / 1.25f;
        const float TargetNumSkew = -12f * 0.45f;
        const float SwapLife = 0.55f, SwapRiseEm = 0.9f;
        // ---- 몬스터가 받은 숫자 — 사용자 최종 확정 시안 01.Rebuild/08-데미지_크기_시안.html (2026-12-02, GitHub #11). 몬스터만, 캐릭터 숫자는 그대로.
        //   글꼴 = 공통 도현체, 크기 = 13px × damageNumScale(기본 3.8 → 50px), 단색 + 얇은 어두운 외곽(시안 0.11em 가운데 선 → 바깥 0.055em),
        //   아래 진하고 위로 갈수록 투명(시안 mask: 아래 40% 불투명 → 맨 위 40%, 외곽선도 함께), 글자마다 번갈아 ±3~6° · 높이 살짝 다름 · 글자 간격 −0.07em,
        //   색 = 데미지 크기: 5,000 미만 흰 · 20,000 미만 노랑(몬스터 이름색) · 이상 빨강, MISS 흰. 천 단위 컴마.
        //   자리 = 이름 글자 줄 왼쪽 위 모서리(NamePlate.NumberAnchor, 이름 글자보다 뒤), 숫자 아랫단만 이름 윗부분에 살짝 겹침, 숫자마다 −20°(왼쪽) 기울임.
        //   보스(12-03) = 이름표 대신 캐릭터 쪽 몸 표면 히트 지점(TownController.BossHitPoint).
        // ---- 연타 쌓임 — 사용자 확정 시안 01.Rebuild/08-2-데미지_쌓임_시안.html (2026-12-03 "데미지 시안 굿. 적용하샘"). 예전 C 바꿔치기 대체.
        //   대상(몬스터)마다 따로 스택. 새 숫자 = 맨 아래 기본 자리 · 100% · 겹쳐 그리는 순서 맨 위(기준점의 마지막 자식).
        //   이전 숫자 = 한 칸(0.45em)씩 위로 밀림 — 지수 감쇠 τ 0.045초(≈0.12초 도착), 칸별 불투명도 100 · 85 · 70 · 55 · 40 · 27%.
        //   최대 6개: 7번째 타격 때 가장 오래된 것이 한 칸 더 올라가며 0.15초에 사라짐.
        //   숫자 하나 수명 1.2초: 처음 0.4초 그대로, 남은 0.8초 동안 0.9em 더 떠오르며(감속 1−(1−t)³) 투명(선형) — 연타를 멈추면 오래된 것부터 차례로.
        //   수명이 끝난 숫자가 빠져도 남은 칸은 그대로(시안 frame()). 쌓임 · 떠오름은 화면 위쪽으로 똑바로(marginTop), 기울임은 숫자 각자.
        //   원작 아님(그래픽 · UI = 사용자 룩뎁 결정 영역).
        public const string MonNumFont = "GhostXFonts/DoHyeon-Regular";
        const float MonNumTiltDeg = -20f;
        const int MonStackMax = 6;
        const float MonStackStepEm = 0.45f, MonNumLife = 1.2f, MonNumHold = 0.4f, MonNumDriftEm = 0.9f;
        const float MonStackMoveTau = 0.045f, MonStackPushOut = 0.15f;
        static readonly float[] MonStackAlpha = { 1f, 0.85f, 0.70f, 0.55f, 0.40f, 0.27f };

        /// <summary>쌓인 몬스터 숫자 하나 (풀 재사용 — GradientText 도 같이)</summary>
        sealed class MonNum
        {
            public GradientText G;
            public float Age, Y, DieAge, SizePx, BaseTop;   // Y = 칸 이동 (em, 부드럽게 따라감)
            public int Slot;                                // 0 = 맨 아래 새 숫자
            public bool Dying;                              // 7번째 타격으로 밀려 사라지는 중
        }

        /// <summary>대상 하나의 숫자 스택 (최대 6)</summary>
        sealed class MonStack
        {
            public CharacterView Target;
            public VisualElement Anchor;   // 숫자들의 부모 (이름표 NumberAnchor 또는 OwnEl)
            public VisualElement OwnEl;    // 화면 레이어에 내가 만든 크기 0 기준점 (보스 · 이름표 없음) — 풀에서 같이 재사용
            public bool OwnAnchor;         // true 면 OwnEl 을 매 프레임 대상 위치 + Offset 의 화면 좌표로
            public Vector3 Offset;         // 보스 = 최신 타격 지점 − 보스 위치, 이름표 없음 = 머리 위 NameHeight
            public readonly List<MonNum> Items = new List<MonNum>(MonStackMax + 2);
        }
        readonly Dictionary<CharacterView, MonStack> _monStacks = new Dictionary<CharacterView, MonStack>();
        readonly List<MonStack> _monStackList = new List<MonStack>();
        readonly Stack<MonNum> _monNumPool = new Stack<MonNum>();
        readonly Stack<MonStack> _monStackPool = new Stack<MonStack>();
        const float MonNumSpacingEm = -0.07f, MonNumOutlineEm = 0.055f;
        const long MonNumTierYellow = 5000, MonNumTierRed = 20000;
        static readonly Color MonNumWhite = GradientText.Hex("#f2f4f7"), MonNumWhiteOl = GradientText.Hex("#1a1e26");
        static readonly Color MonNumYellow = GradientText.Hex("#ebc738"), MonNumYellowOl = GradientText.Hex("#2e1f00");   // = MonsterNameColor
        static readonly Color MonNumRed = GradientText.Hex("#ee2424"), MonNumRedOl = GradientText.Hex("#300303");

        static void MonNumColors(long amount, bool miss, out Color fill, out Color outline)
        {
            if (miss || amount < MonNumTierYellow) { fill = MonNumWhite; outline = MonNumWhiteOl; }
            else if (amount < MonNumTierRed) { fill = MonNumYellow; outline = MonNumYellowOl; }
            else { fill = MonNumRed; outline = MonNumRedOl; }
        }

        static Color WithA(Color c, float a) { c.a = a; return c; }

        /// <summary>
        /// 몬스터 숫자 (확정 시안 #11 모양 + 12-03 쌓임) — 이름표가 있으면 이름 왼쪽 위 · 이름 뒤, 없으면 머리 위(NameHeight) 화면 기준점.
        /// hitPoint(보스만, 사용자 12-03 "보스는 커서 숫자가 잘 안 보임 → 타격 위치에, 위치만"): 기준점만 타격 지점으로 —
        /// 숫자 가운데 x = 타격 지점, 기준선 = 타격 지점 + 0.04em (이름 글자 윗부분에 살짝 겹치던 것과 같은 관계).
        /// 보스 스택 기준점 = 최신 타격 지점: 시안은 한 스택 = 한 기준점(세로 한 줄)이라, 새 숫자가 자기 타격 지점에 나오고 이전 숫자들은 그 위 칸으로 함께 옮겨 쌓임
        /// </summary>
        void ShowMonsterNumber(CharacterView target, long amount, NumKind kind, Vector3? hitPoint)
        {
            bool miss = kind == NumKind.Miss;
            float size = Mathf.Round(16f * TargetNumSizeRatio * NumScale(false));
            VisualElement plateAnchor = null;
            if (!hitPoint.HasValue && _tags.TryGetValue(target, out var tag) && tag.Plate != null) plateAnchor = tag.Plate.NumberAnchor;
            bool own = plateAnchor == null;
            // 기준점 종류가 바뀌면(이름표가 새로 생김 등) 그 대상 스택을 비우고 새로
            if (_monStacks.TryGetValue(target, out var st) && (st.OwnAnchor != own || (!own && st.Anchor != plateAnchor)))
            {
                ReleaseMonStack(st);
                st = null;
            }
            var n = RentMonNum();
            if (n == null) return;   // 글꼴 Error 는 GradientText 가 남김
            if (st == null)
            {
                st = _monStackPool.Count > 0 ? _monStackPool.Pop() : new MonStack();
                st.Target = target;
                st.OwnAnchor = own;
                if (own)
                {
                    if (st.OwnEl == null)
                    {
                        st.OwnEl = new VisualElement { pickingMode = PickingMode.Ignore };
                        st.OwnEl.style.position = Position.Absolute;
                        st.OwnEl.style.width = 0; st.OwnEl.style.height = 0;
                    }
                    _fxLayer.Add(st.OwnEl);
                    st.Anchor = st.OwnEl;
                }
                else st.Anchor = plateAnchor;
                _monStacks[target] = st;
                _monStackList.Add(st);
            }
            if (own) st.Offset = hitPoint.HasValue ? hitPoint.Value - target.transform.position : Vector3.up * target.NameHeight;

            var g = n.G;
            MonNumColors(amount, miss, out var fill, out var ol);
            // 위(capTop) 40% → 가운데 90% → 아래(기준선) 100% 불투명 (시안: 아래 40% 불투명, 맨 위 40%)
            g.Style(size, WithA(fill, 0.4f), WithA(fill, 0.9f), fill, 0.5f,
                    ol, Mathf.Max(1, Mathf.RoundToInt(size * MonNumOutlineEm)), 0f, MonNumSpacingEm);
            g.Sticker(wobble: true, outlineFollowsAlpha: true);
            g.Text = miss ? "MISS" : Math.Max(0L, amount).ToString("N0");
            // 이름표: 요소 아랫변 = 글자 줄 윗변 → 숫자 기준선을 이름 글자 윗부분(글자 줄 위 여백 ≈ 이름 크기 × 0.2) + 0.04em 아래로 = 살짝 겹침
            // 보스 · 이름표 없음: 기준선 = 기준점 + 0.04em
            n.SizePx = size;
            n.BaseTop = (g.TextHeight - g.BaselineY) + (own ? 0f : NamePlate.TextSize * 0.2f) + size * 0.04f;

            // 시안 hit(): 기존 숫자는 한 칸씩 위로, 6칸을 넘은 가장 오래된 것은 밀려 사라짐
            for (int i = 0; i < st.Items.Count; i++)
            {
                var it = st.Items[i];
                if (it.Dying) continue;
                it.Slot++;
                if (it.Slot >= MonStackMax) { it.Dying = true; it.DieAge = 0f; }
            }
            n.Age = 0f; n.Y = 0f; n.Slot = 0; n.Dying = false; n.DieAge = 0f;
            st.Items.Add(n);
            st.Anchor.Add(g);   // 마지막 자식 = 맨 앞(새 숫자가 위에 그려짐)
            g.style.marginTop = Mathf.Round(n.BaseTop);
            g.style.opacity = 1f;
            if (own && Cam != null && _root.panel != null) PlaceMonStackAnchor(st);
        }

        MonNum RentMonNum()
        {
            if (_monNumPool.Count > 0) return _monNumPool.Pop();
            var g = new GradientText(MonNumFont);
            if (!g.Ready) return null;
            // 기준점(크기 0) 기준: 숫자 가운데 x = 기준점, 아랫변 = 기준점 (translate −50% · −100%), 숫자 각자 −20°
            g.style.position = Position.Absolute;
            g.style.left = 0; g.style.top = 0;
            g.style.translate = new Translate(Length.Percent(-50), Length.Percent(-100));
            g.style.transformOrigin = new TransformOrigin(Length.Percent(50), Length.Percent(50));
            g.style.rotate = new Rotate(new Angle(MonNumTiltDeg, AngleUnit.Degree));
            return new MonNum { G = g };
        }

        void RecycleMonNum(MonNum n)
        {
            n.G.RemoveFromHierarchy();
            _monNumPool.Push(n);
        }

        /// <summary>대상 스택 정리 (죽음 · 사라짐 · 이름표 제거 · 기준점 바뀜) — 숫자 · 기준점은 풀로</summary>
        void ReleaseMonStack(MonStack st)
        {
            for (int i = 0; i < st.Items.Count; i++) RecycleMonNum(st.Items[i]);
            st.Items.Clear();
            if (st.OwnEl != null) st.OwnEl.RemoveFromHierarchy();
            if (_monStacks.TryGetValue(st.Target, out var cur) && cur == st) _monStacks.Remove(st.Target);
            _monStackList.Remove(st);
            st.Target = null; st.Anchor = null; st.OwnAnchor = false;
            _monStackPool.Push(st);
        }

        /// <summary>보스 · 이름표 없음 기준점을 대상 위치 + Offset 의 화면 좌표로. 카메라 뒤면 숨김</summary>
        void PlaceMonStackAnchor(MonStack st)
        {
            var wp = st.Target.transform.position + st.Offset;
            if (Vector3.Dot(Cam.transform.forward, wp - Cam.transform.position) <= 0f) { st.OwnEl.style.display = DisplayStyle.None; return; }
            st.OwnEl.style.display = DisplayStyle.Flex;
            var sp = RuntimePanelUtils.CameraTransformWorldToPanel(_root.panel, wp, Cam);
            st.OwnEl.style.left = Mathf.Round(sp.x);
            st.OwnEl.style.top = Mathf.Round(sp.y);
        }

        /// <summary>시안 frame() 그대로 — 칸 이동(지수 감쇠) · 수명(0.4초 유지 → 0.8초 0.9em 떠오르며 투명) · 7번째 밀려남(0.15초)</summary>
        void TickMonStacks()
        {
            if (_monStackList.Count == 0) return;
            float dt = Time.deltaTime;
            float move = 1f - Mathf.Exp(-Mathf.Min(0.05f, dt) / MonStackMoveTau);   // 시안: 부드러움 계산의 dt 만 0.05초로 자름
            for (int s = _monStackList.Count - 1; s >= 0; s--)
            {
                var st = _monStackList[s];
                // 몬스터 죽음 · 사라짐 · 이름표 제거 → 스택 정리
                if (st.Target == null || st.Target.IsDead || st.Anchor.panel == null) { ReleaseMonStack(st); continue; }
                if (st.OwnAnchor) PlaceMonStackAnchor(st);
                for (int i = st.Items.Count - 1; i >= 0; i--)
                {
                    var n = st.Items[i];
                    n.Age += dt;
                    n.Y += (n.Slot * MonStackStepEm - n.Y) * move;
                    float lifeT = Mathf.Clamp01((n.Age - MonNumHold) / (MonNumLife - MonNumHold));
                    float e = 1f - lifeT;
                    float drift = MonNumDriftEm * (1f - e * e * e);
                    float a = MonStackAlpha[Mathf.Min(n.Slot, MonStackMax - 1)] * (1f - lifeT);
                    bool gone = n.Age >= MonNumLife;
                    if (n.Dying)
                    {
                        n.DieAge += dt;
                        float k = n.DieAge / MonStackPushOut;
                        a *= Mathf.Max(0f, 1f - k);
                        if (k >= 1f) gone = true;
                    }
                    if (gone) { st.Items.RemoveAt(i); RecycleMonNum(n); continue; }
                    n.G.style.marginTop = Mathf.Round(n.BaseTop - (n.Y + drift) * n.SizePx);
                    n.G.style.opacity = a;
                }
                if (st.Items.Count == 0) ReleaseMonStack(st);
            }
        }

        /// <summary>숫자 크기 배율 (render_profile.json effects.damageNumScale · vitalNumScale, 사용자 결정 12-02 #11 — 1 = 13px · 20px)</summary>
        static float NumScale(bool vital)
        {
            var ap = GhostX.Rendering.RenderProfileApplier.Instance;
            var e = ap != null && ap.Current != null ? ap.Current.effects : null;
            e ??= s_defaultNumEffects ??= new GhostX.Rendering.EffectSizeSettings();
            return vital ? e.vitalNumScale : e.damageNumScale;
        }
        static GhostX.Rendering.EffectSizeSettings s_defaultNumEffects;

        static void KindColors(NumKind k, out Color hi, out Color mid, out Color lo)
        {
            switch (k)
            {
                case NumKind.Skill: hi = GradientText.Hex("#ffe2ff"); mid = GradientText.Hex("#ff2bd6"); lo = GradientText.Hex("#6d0a78"); break;
                case NumKind.Crit: hi = GradientText.Hex("#fffbe0"); mid = GradientText.Hex("#ff6a00"); lo = GradientText.Hex("#7a0000"); break;
                case NumKind.Gp: hi = GradientText.Hex("#fff6c4"); mid = GradientText.Hex("#ffb31a"); lo = GradientText.Hex("#8a3b00"); break;
                case NumKind.Miss: hi = GradientText.Hex("#f0f4fa"); mid = GradientText.Hex("#aab6c8"); lo = GradientText.Hex("#5a6575"); break;
                default: hi = GradientText.Hex("#ffffff"); mid = GradientText.Hex("#e4ecf6"); lo = GradientText.Hex("#8b98ab"); break;
            }
        }

        /// <summary>대상(몬스터·내 캐릭터) 머리 위 숫자 — 시안 08 확정 방식. MISS 는 amount 무시하고 "MISS"</summary>
        public void ShowTargetNumber(CharacterView target, long amount, NumKind kind, Vector3? hitPoint = null)
        {
            EnsureBuilt();
            if (target == null) return;
            // C 바꿔치기: 앞 숫자 바로 지움 (몬스터 아닌 대상만 해당 — 몬스터는 12-03 부터 ShowMonsterNumber 쌓임)
            if (_swapByTarget.TryGetValue(target, out var old))
            {
                if (_floaters.Remove(old)) old.E.RemoveFromHierarchy();
                _swapByTarget.Remove(target);
            }
            // 몬스터 = 확정 시안 #11 (12-02) 새 모양. 그 밖(내 GP 상승)은 아래 예전 그대로 — "캐릭터 수치는 원래대로" (사용자)
            if (target.Kind == EntityKind.Monster) { ShowMonsterNumber(target, amount, kind, hitPoint); return; }
            KindColors(kind, out var hi, out var mid, out var lo);
            float size = Mathf.Round(16f * TargetNumSizeRatio);
            var g = new GradientText(VitalFont);
            if (!g.Ready) return;   // 글꼴 Error 는 GradientText 가 남김
            g.Style(size, GradientText.Mix(hi, 0.55f, mid), mid, GradientText.Mix(mid, 0.7f, lo), 0.5f,
                    new Color(6f / 255f, 10f / 255f, 20f / 255f, 0.9f), Mathf.Max(1, Mathf.RoundToInt(size * 0.065f)), TargetNumSkew, 0f);
            g.Text = kind == NumKind.Miss ? "MISS" : Math.Max(0L, amount).ToString("N0");
            // 몬스터: 숫자를 몸 위에 두면 몬스터 몸을 가림 (사용자 2026-11-26) → 캐릭터 빨강·초록과 같은 '머리 옆' 규칙으로 통일:
            //   이름 글자 줄 오른쪽 +6px · 세로 가운데 (NamePlate.ShowSide). 이름표는 몸 최고점 위라 몸 실루엣 밖, 이름표와도 안 겹침.
            //   떠오름(0.9em)은 그 자리에서 위로만.
            Tag tag = null;
            bool side = target.Kind == EntityKind.Monster && _tags.TryGetValue(target, out tag) && tag.Plate != null;
            // 몬스터: 레벨·이름 글자 줄 오른쪽 +6px, 세로 = 그 줄 가운데 (사용자 확정 2026-11-26:
            //   "캐릭터 체력 숫자·몬스터 데미지 둘 다 레벨과 이름 있는 라인에 맞춰서") — 캐릭터 빨강·초록과 같은 ShowSide
            //   (12-02 #11 부터 몬스터는 ShowMonsterNumber — 여기는 몬스터 아닌 대상만)
            if (side) tag.Plate.ShowSide(g);
            else { g.style.position = Position.Absolute; _fxLayer.Add(g); }
            var f = new Floater
            {
                E = g, Life = SwapLife, HalfW = g.TextWidth * 0.5f, HalfH = g.TextHeight * 0.5f,
                Swap = true, Side = side, Follow = target, Height = target.NameHeight,
                RisePx = SwapRiseEm * size,
            };
            _floaters.Add(f);
            _swapByTarget[target] = f;
        }

        // ---- 경험치 +N · BP +N 알림: 콤보 밑 (사용자 결정 2026-11-26 "콤보 밑에, 지금 UI 그대로")
        //   모양 = 지금 알림 줄과 같음(글자색 UiKit.Notice, 기본 글꼴 도현체). 자리 = 콤보 숫자 왼쪽 끝 아래.
        //   한 줄당 2.5초 표시 후 0.4초 동안 흐려지며 사라짐, 최대 4줄 (값은 추정 — 콤보 2.5초 리셋에 맞춤)
        const float InfoLife = 2.5f, InfoFade = 0.4f;
        const int InfoMax = 4;
        VisualElement _infoCol;
        readonly List<(Label l, float until)> _infoLines = new List<(Label, float)>();

        /// <param name="color">없으면 알림 색(노랑). 아이템 획득 "○○ 획득!!" 은 초록 (사용자 지정 2026-11-28 — 머리 위 말풍선 대신 여기)</param>
        public void AddCombatInfo(string text, Color? color = null)
        {
            EnsureBuilt();
            if (_infoCol == null)
            {
                _infoCol = new VisualElement { pickingMode = PickingMode.Ignore };
                _infoCol.style.position = Position.Absolute;
                _infoCol.style.flexDirection = FlexDirection.Column;
                _root.Add(_infoCol);
            }
            var l = new Label(text) { pickingMode = PickingMode.Ignore, enableRichText = false };
            l.style.color = color ?? UiKit.Notice;
            l.style.unityTextOutlineColor = new Color(0f, 0f, 0f, 0.85f);
            l.style.unityTextOutlineWidth = 1f;
            // 줄 사이를 붙임 (사용자: "줄 간격 거의 없이" — Label 기본 여백·안쪽 여백 0, 줄 사이 1px). 글자 크기는 그대로
            l.style.marginTop = 0; l.style.marginBottom = 1; l.style.marginLeft = 0; l.style.marginRight = 0;
            l.style.paddingTop = 0; l.style.paddingBottom = 0; l.style.paddingLeft = 0; l.style.paddingRight = 0;
            _infoCol.Add(l);
            _infoLines.Add((l, Time.time + InfoLife));
            while (_infoLines.Count > InfoMax) { _infoLines[0].l.RemoveFromHierarchy(); _infoLines.RemoveAt(0); }
            PlaceInfo();
        }

        void PlaceInfo()
        {
            if (_infoCol == null) return;
            float s = UiScale;
            // 콤보 숫자 칸 아래 끝(원작 combo.xml y 305, 768 기준) + 여유 6px, 왼쪽 15 — 콤보와 같은 왼쪽 줄
            _infoCol.style.left = Mathf.Round(15 * s);
            _infoCol.style.top = Mathf.Round(305 * s + 6 * s);
        }

        void TickInfo()
        {
            if (_infoCol == null) return;
            PlaceInfo();
            for (int i = _infoLines.Count - 1; i >= 0; i--)
            {
                var (l, until) = _infoLines[i];
                float left = until - Time.time;
                if (left <= -InfoFade) { l.RemoveFromHierarchy(); _infoLines.RemoveAt(i); continue; }
                l.style.opacity = left >= 0f ? 1f : 1f + left / InfoFade;
            }
        }

        // ---- 캐릭터 체력 숫자 (내가·다른 플레이어가 받은 데미지 빨강, HP 회복 초록) — 사용자 확정 시안 07 (2026-11-26)
        //   글꼴 ② Chakra Petch 굵은 기울임 + 추가 기울임 −6° (07: f2 의 --skew −6deg), 그라데이션 '나 홀로그램'
        //   (위 = color-mix(색 70%, #bff) · 50% = 색 · 아래 = color-mix(색 80%, #f0c)), 검은 외곽 0.09em(85%),
        //   빛 번짐 없음(07: k-me·k-heal 은 filter none). 크기 = 이름표 글자의 1.24배 (07: 숫자 1.55cqw ÷ 이름표 1.25cqw).
        //   자리 = '머리 옆 · x +0 · y +0' (이름 글자 줄 오른쪽 +6px, 세로 가운데 — NamePlate.ShowSide).
        //   애니메이션 없음: 제자리 0.9초 후 그냥 사라짐. 합산 없음: 새 숫자가 오면 이전 숫자를 바로 지움 (07 JS show() 의 static 경로).
        //   위치 무작위 흔들림 없음. 몬스터 데미지·스킬·치명타·GP·MISS 숫자는 미확정이라 ShowNumber 그대로.
        public const string VitalFont = "GhostXFonts/ChakraPetch-BoldItalic";
        const float VitalLife = 0.9f;
        const float VitalSizeRatio = 1.55f / 1.25f;
        static readonly Color VitalHurt = GradientText.Hex("#ff4a4a");
        static readonly Color VitalHeal = GradientText.Hex("#5dff8a");
        static readonly Color HoloTop = GradientText.Hex("#bbffff");
        static readonly Color HoloBottom = GradientText.Hex("#ff00cc");

        /// <summary>캐릭터 이름 옆 체력 숫자. heal = true 면 초록(HP 회복), 아니면 빨강(받은 데미지)</summary>
        public void ShowVitalNumber(CharacterView v, long amount, bool heal)
        {
            EnsureBuilt();
            if (v == null || !_tags.TryGetValue(v, out var t)) return;
            var c = heal ? VitalHeal : VitalHurt;
            float size = Mathf.Round(16f * VitalSizeRatio * NumScale(true));   // 12-02 #11: 배율 기본 1 (캐릭터 수치 그대로 — 사용자)
            var g = new GradientText(VitalFont);
            if (!g.Ready) return;   // 글꼴 Error 는 GradientText 가 남김
            g.Style(size, GradientText.Mix(c, 0.7f, HoloTop), c, GradientText.Mix(c, 0.8f, HoloBottom), 0.5f,
                    new Color(0f, 0f, 0f, 0.85f), Mathf.Max(1, Mathf.RoundToInt(size * 0.045f)), -6f, 0f);
            g.Text = Math.Max(0L, amount).ToString();
            t.Plate.ShowSide(g);
            t.Vital = g;
            t.VitalUntil = Time.time + VitalLife;
        }

        void TickVitals()
        {
            foreach (var kv in _tags)
            {
                var t = kv.Value;
                if (t.Vital == null || Time.time < t.VitalUntil) continue;
                if (t.Plate.HasSide(t.Vital)) t.Plate.ClearSide();
                t.Vital = null;
            }
        }

        // 종류 구분(몹 피격·스킬·내 피격·HP 회복·GP 상승)은 원작 규칙, 색은 프로젝트 HUD 팔레트
        static readonly Color HealColor = new Color(0.6f, 0.95f, 0.6f);   // 파티 창 내 이름 색과 같음
        static Color FontColor(DamageFont f) =>
            f == DamageFont.Char ? UiKit.Error
            : f == DamageFont.Skill ? PartyColor
            : f == DamageFont.Hp ? HealColor
            : f == DamageFont.Gp ? ExpColor
            : UiKit.Text;

        // ------------------------------------------------------------------ 콤보 카운터 (원작 interface/combo.xml)
        // 1024×768 기준 좌표 (확인: combo.xml): 숫자 64×64 칸 3개 x 15·55·95, y 241 / "COMBO" 130×30 y 265 / CRITICAL·MISS 128×35 y 224.
        // 영상(확인): 숫자는 왼쪽부터 채우고 "COMBO" 는 마지막 숫자 바로 뒤에 붙음 (7 COMBO, 19 COMBO).
        //   한 자리일 때 COMBO x = 15 + 64 + 3 = 82, 세 자리면 162 (= combo.xml 값). CRITICAL 은 COMBO 보다 13 오른쪽.
        // 세는 것 = 내가 맞힌 타수 (여러 마리면 한꺼번에), 오를 때 숫자 확대 후 복귀,
        // 마지막 타 뒤 2~3초 못 맞히면 사라지고 1부터 (확인: 영상 0:57~1:00, 2:15~2:18)
        //
        // 겉모습 = 사용자 확정 시안 07 의 COMBO (2026-11-26, 스크린샷 "4 COMBO" 컨펌 — 원작과 다른 개선):
        //   숫자: Orbitron 900, 위→아래 그라데이션 #fff → #bff6f2(60%) → #7fd9d2, 검은 외곽 0.07em(85%), 기울임 없음
        //   "COMBO": Orbitron 900, 크기 = 숫자의 1.4/3.6, 단색 #38e1d6, 자간 0.12em, 숫자와 간격 0.4/3.6
        //   오를 때: 숫자 1.12배 → 1배, 0.18초 (원작 1.8배 팝 대신 — 07 .n.bump)
        //   CRITICAL: Orbitron 900, 숫자의 1.5/3.6, 자간 0.14em, #ffd23f, 크기 변화 없음(사용자 결정), 0.9초 나타났다 사라짐, COMBO 위
        // 자리(원작 combo.xml)·세는 규칙·2.5초 리셋은 원작 그대로. 글자는 GradientText(메시 직접 그림, 겹 레이어 없음).
        const float ComboRefH = 768f;
        const float ComboHide = 2.5f;          // 확인 범위 2~3초의 가운데
        const float ComboPopTime = 0.18f;      // 시안 07
        const float ComboPopScale = 1.12f;     // 시안 07
        const float CriticalShow = 0.9f;       // 시안 07
        const float ComboNumSize = 58f;        // 원작 기준(768) px — 시안 07 숫자 3.6cqw ÷ 화면 높이 635 ≈ 7.6%
        public const string ComboFont = "GhostXFonts/Orbitron-Black";
        static readonly Color ComboTop = GradientText.Hex("#ffffff"), ComboMid = GradientText.Hex("#bff6f2"), ComboBot = GradientText.Hex("#7fd9d2");
        static readonly Color ComboWordColor = GradientText.Hex("#38e1d6");
        static readonly Color CritColor = GradientText.Hex("#ffd23f"), MissColor = GradientText.Hex("#aab6c8");
        VisualElement _combo;
        GradientText _comboNumText, _comboWordText, _comboCritText;
        int _comboCount;
        float _comboLastHit = -100f, _comboPopAt = -100f, _critUntil = -100f, _comboScaleBuilt = -1f;
        bool _comboMiss;

        /// <summary>내 공격이 맞음 (hits = 이번에 맞힌 수). crit = 그중 치명타가 있었는지</summary>
        public void ShowComboHits(int hits, bool crit)
        {
            EnsureBuilt();
            if (hits <= 0) return;
            if (Time.time - _comboLastHit > ComboHide) _comboCount = 0;
            _comboCount = Math.Min(999, _comboCount + hits);
            _comboLastHit = Time.time;
            _comboPopAt = Time.time;
            if (crit) { _critUntil = Time.time + CriticalShow; _comboMiss = false; }
            DrawCombo();
        }

        /// <summary>원작 MISS!! (콤보 위 같은 자리). 서버에 빗나감이 아직 없어 부르는 곳 없음</summary>
        public void ShowComboMiss()
        {
            EnsureBuilt();
            _critUntil = Time.time + CriticalShow;
            _comboMiss = true;
            DrawCombo();
        }

        public int ComboCount => Time.time - _comboLastHit > ComboHide ? 0 : _comboCount;

        void BuildCombo()
        {
            _combo = new VisualElement { pickingMode = PickingMode.Ignore };
            _combo.style.position = Position.Absolute;
            _combo.style.left = 0; _combo.style.top = 0;
            _combo.style.display = DisplayStyle.None;
            _root.Add(_combo);

            _comboNumText = new GradientText(ComboFont);
            _comboWordText = new GradientText(ComboFont);
            _comboCritText = new GradientText(ComboFont);
            foreach (var g in new[] { _comboNumText, _comboWordText, _comboCritText })
            {
                g.style.position = Position.Absolute;
                _combo.Add(g);
            }
            _comboNumText.style.transformOrigin = new TransformOrigin(0, Length.Percent(100));   // 왼쪽 아래 기준으로 커짐
            _comboWordText.Text = "COMBO";
        }

        /// <summary>화면 배율에 맞춰 글자 크기를 다시 정함 (확대해서 흐려지지 않게 실제 px 로 그림)</summary>
        void StyleCombo(float s)
        {
            _comboScaleBuilt = s;
            float n = Mathf.Round(ComboNumSize * s);
            var ol = new Color(0f, 0f, 0f, 0.85f);
            _comboNumText.Style(n, ComboTop, ComboMid, ComboBot, 0.6f, ol, Mathf.Max(1, Mathf.RoundToInt(n * 0.035f)), 0f, 0f);
            float w = Mathf.Round(n * 1.4f / 3.6f);
            _comboWordText.Style(w, ComboWordColor, ComboWordColor, ComboWordColor, 0.5f, ol, Mathf.Max(1, Mathf.RoundToInt(w * 0.04f)), 0f, 0.12f);
            float c = Mathf.Round(n * 1.5f / 3.6f);
            var cc = _comboMiss ? MissColor : CritColor;
            _comboCritText.Style(c, cc, cc, cc, 0.5f, ol, Mathf.Max(1, Mathf.RoundToInt(c * 0.04f)), 0f, 0.14f);
        }

        void DrawCombo()
        {
            float s = UiScale;
            StyleCombo(s);
            _comboNumText.Text = _comboCount.ToString();
            _comboCritText.Text = _comboMiss ? "MISS" : "CRITICAL";
            if (!_comboNumText.Ready)
            {
                Debug.LogError("[GhostX] 콤보 글꼴(Orbitron)을 못 불러와 콤보 카운터가 안 보임");
                return;
            }
            // 자리: 원작 combo.xml — 숫자 왼쪽 15, 숫자 칸 아래 끝 y 305 (768 기준). "COMBO" 는 숫자 바로 뒤, 아래 맞춤
            float left = Mathf.Round(15 * s), bottom = Mathf.Round(305 * s);
            float n = Mathf.Round(ComboNumSize * s);
            _comboNumText.style.left = left;
            _comboNumText.style.top = bottom - _comboNumText.TextHeight;
            _comboWordText.style.left = Mathf.Round(left + _comboNumText.TextWidth + n * 0.4f / 3.6f);
            _comboWordText.style.top = Mathf.Round(bottom - _comboWordText.TextHeight - n * 0.08f);
            // CRITICAL/MISS: COMBO 위 (시안 07: 콤보보다 숫자 크기의 0.94배 위)
            _comboCritText.style.left = left;
            _comboCritText.style.top = Mathf.Round(bottom - _comboNumText.TextHeight - n * 0.94f + (n - _comboCritText.TextHeight) * 0.5f);
        }

        static Label FallbackText(string t, int size, Color c)
        {
            var l = new Label(t) { pickingMode = PickingMode.Ignore };
            l.style.fontSize = size;
            l.style.unityFontStyleAndWeight = FontStyle.Bold;
            l.style.color = c;
            l.style.unityTextOutlineColor = new Color(0f, 0f, 0f, 0.85f);
            l.style.unityTextOutlineWidth = 1f;
            return l;
        }

        void UpdateCombo()
        {
            if (_combo == null) return;
            bool show = _comboCount > 0 && Time.time - _comboLastHit <= ComboHide;
            _combo.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            if (!show) { _comboCount = 0; return; }
            if (!Mathf.Approximately(UiScale, _comboScaleBuilt)) DrawCombo();   // 화면 크기가 바뀌면 다시 그림
            float k = Mathf.Clamp01((Time.time - _comboPopAt) / ComboPopTime);
            float ps = Mathf.Lerp(ComboPopScale, 1f, 1f - (1f - k) * (1f - k));   // ease-out
            _comboNumText.style.scale = new Scale(new Vector3(ps, ps, 1f));
            // CRITICAL/MISS: 0.9초 동안 15% 까지 나타나고 75% 부터 사라짐, 크기 변화 없음 (시안 07)
            float left = _critUntil - Time.time;
            if (left <= 0f) { _comboCritText.style.display = DisplayStyle.None; return; }
            _comboCritText.style.display = DisplayStyle.Flex;
            float tt = 1f - left / CriticalShow;
            _comboCritText.style.opacity = tt < 0.15f ? tt / 0.15f : tt > 0.75f ? (1f - tt) / 0.25f : 1f;
        }

        /// <summary>원작 화면 기준(1024×768)에 맞춘 배율</summary>
        float UiScale
        {
            get
            {
                var h = _root != null ? _root.resolvedStyle.height : float.NaN;
                return float.IsNaN(h) || h <= 1f ? 1f : h / ComboRefH;
            }
        }

        /// <summary>가운데 큰 글자 (레벨 업, 던전 클리어)</summary>
        public void Banner(string text, Color color, float seconds = 2.5f)
        {
            EnsureBuilt();
            _banner.text = text;
            _banner.style.color = color;
            _banner.style.opacity = 1f;
            _banner.style.display = DisplayStyle.Flex;
            _bannerLeft = seconds;
        }

        // ---- 일시 알림 (피드백 #45, 사용자 지정 2026-12-01): 맵 이동 「○○(으)로 이동하였습니다.」
        //   관리자 알림(S2C_ServerNotice → Banner)과 같은 표시 방식 — 화면 가운데 위 28% · 굵게 · 검은 외곽선 1.5 · 가운데 정렬.
        //   채팅창에는 남기지 않음. 관리자 배너 자체(_banner)는 그대로 두고 따로 쌓음: 배너가 떠 있으면 그 바로 아래부터.
        //   여러 개가 연달아 오면 아래로 쌓이고(최대 ToastMax 줄, 넘치면 가장 오래된 줄부터 지움) 각 줄이 제 시간에 흐려지며 사라짐.
        //   드롭 줍기 알림은 이슈 #13(2026-12-02)부터 아이콘 줄 — ItemToast (TownHud.ItemToast.cs, 위 17%).
        //   2026-12-02 사용자 지정: 채팅에 뜨던 색 있는 진행 안내(퀘스트 달성 · accept_sys/finish_sys 하늘 · 포기 빨강 · 던전 이동 · 「새로운 맵이 열렸습니다.」 노랑)도 여기 — 흰 줄은 채팅 유지, 원작 문구 · 색 그대로
        public const float ToastMapSeconds = 2.5f, ToastPickupSeconds = 1.5f;
        /// <summary>맵 이동 = 관리자 배너와 같은 34</summary>
        public const int ToastMapFont = 34;
        /// <summary>
        /// 색 있는 퀘스트 안내(달성 · accept_sys/finish_sys · 포기, 사용자 지정 2026-12-02 — 채팅 대신 여기):
        /// 맵 이동과 같은 자리 · 모양, 제목이 길어 글자는 조금 작게 · 조금 오래
        /// </summary>
        public const float ToastQuestSeconds = 3f;
        public const int ToastQuestFont = 28;
        const int ToastMax = 5;
        const float ToastFadeIn = 0.15f, ToastFadeOut = 0.5f;
        /// <summary>로딩 뒤 첫 프레임처럼 한 프레임이 길어도 알림이 바로 사라지지 않게 한 프레임에 줄이는 시간 상한</summary>
        const float ToastMaxStep = 0.1f;
        VisualElement _toastCol;
        readonly List<(Label l, float total, float age)> _toasts = new List<(Label, float, float)>();

        /// <summary>관리자 알림과 같은 모양의 일시 알림 한 줄. seconds 뒤 사라짐(끝 0.5초 흐려짐), fontSize = 글자 크기</summary>
        public void Toast(string text, Color color, float seconds, int fontSize)
        {
            EnsureBuilt();
            if (string.IsNullOrEmpty(text)) return;
            if (_toastCol == null)
            {
                _toastCol = new VisualElement { pickingMode = PickingMode.Ignore, name = "Toasts" };
                _toastCol.style.position = Position.Absolute;
                _toastCol.style.left = 0; _toastCol.style.right = 0;
                _toastCol.style.flexDirection = FlexDirection.Column;
                _toastCol.style.alignItems = Align.Center;
                _root.Add(_toastCol);
            }
            var l = new Label(text) { pickingMode = PickingMode.Ignore, enableRichText = false };
            l.style.unityTextAlign = TextAnchor.MiddleCenter;
            l.style.fontSize = fontSize;
            l.style.unityFontStyleAndWeight = FontStyle.Bold;
            l.style.color = color;
            l.style.unityTextOutlineColor = Color.black;
            l.style.unityTextOutlineWidth = 1.5f;
            l.style.marginTop = 0; l.style.marginBottom = 2; l.style.marginLeft = 0; l.style.marginRight = 0;
            l.style.paddingTop = 0; l.style.paddingBottom = 0;
            l.style.opacity = 0f;
            _toastCol.Add(l);
            _toasts.Add((l, Mathf.Max(seconds, ToastFadeIn + 0.05f), 0f));
            while (_toasts.Count > ToastMax) { _toasts[0].l.RemoveFromHierarchy(); _toasts.RemoveAt(0); }
            PlaceToasts();
        }

        void PlaceToasts()
        {
            if (_toastCol == null) return;
            // 관리자 · 레벨 업 배너가 떠 있으면 겹치지 않게 그 아래, 아니면 배너와 같은 자리(위 28%)
            float top;
            if (_banner != null && _banner.style.display.value == DisplayStyle.Flex && !float.IsNaN(_banner.layout.yMax) && _banner.layout.height > 0f)
                top = _banner.layout.yMax + 4f;
            else
                top = _root.resolvedStyle.height * 0.28f;
            // 위 가운데 보스 정보 창(사용자 지정 2026-12-02)이 떠 있으면 그 아래로 비켜남 (작은 화면 — 1080 이상에선 28% 가 이미 아래)
            if (TopCenterReserve > 0f) top = Mathf.Max(top, TopCenterReserve + TopCenterGap);
            _toastCol.style.top = float.IsNaN(top) ? Length.Percent(28) : top;
        }

        /// <summary>
        /// 위 가운데에 떠 있는 원작 창의 아래 끝(화면 px) — 보스 정보 창(MapUiBossInfo.BottomPx, 사용자 지정 2026-12-02 위 가운데로 옮김).
        /// 0 = 없음. TownController.MapUi 가 매 프레임 넣음. 일시 알림(Toast · ItemToast)은 겹치지 않게 이 아래로 (알림 쪽을 옮김 — 코디네이터 지시 12-02)
        /// </summary>
        public float TopCenterReserve { get; set; }
        const float TopCenterGap = 6f;

        void TickToasts()
        {
            if (_toastCol == null || _toasts.Count == 0) return;
            PlaceToasts();
            float dt = Mathf.Min(Time.unscaledDeltaTime, ToastMaxStep);
            for (int i = _toasts.Count - 1; i >= 0; i--)
            {
                var (l, total, age) = _toasts[i];
                age += dt;
                if (age >= total) { l.RemoveFromHierarchy(); _toasts.RemoveAt(i); continue; }
                float left = total - age;
                l.style.opacity = Mathf.Min(Mathf.Clamp01(age / ToastFadeIn), Mathf.Clamp01(left / ToastFadeOut));
                _toasts[i] = (l, total, age);
            }
        }

        // ------------------------------------------------------------------ 내 정보·대상

        public void SetSelf(SessionState s)
        {
            EnsureBuilt();
            if (s == null) return;
            if (s_chatOwner != s.CharId)
            {
                // 다른 캐릭터로 접속 → 이전 캐릭터 채팅 기록 · 한 번 안내 비움
                if (s_chatOwner != 0) { s_chatHistory.Clear(); s_onceNotices.Clear(); _log?.contentContainer.Clear(); }
                s_chatOwner = s.CharId;
            }
            _orig?.SetSelf(s);
            if (_selfView != null) { SetTagText(_selfView, PlayerTagText(s.Name, s.Level)); SetTagHp(_selfView, s.Hp, s.MaxHp); }
            if (_selfName == null) return;   // 원작 HUD 를 쓰는 중
            _selfName.text = $"{s.Name}  Lv.{s.Level}";
            _selfHp.Set(s.Hp, s.MaxHp);
            _selfMp.Set(s.Mp, s.MaxMp);
            if (s.Need > 0) _exp.Set(s.Exp, s.Need, $"EXP {s.Exp} / {s.Need} ({(s.Exp * 100f / s.Need):F1}%)");
            else _exp.Set(1, 1, "EXP 최대 레벨");
        }

        public void SetTarget(string name, int level, int hp, int max, bool canInvite)
        {
            EnsureBuilt();
            _targetFrame.style.display = DisplayStyle.Flex;
            // QA-51: 대상이 있으면 매 프레임 불림 → 값이 바뀔 때만 글자를 만듦 (예전엔 프레임마다 문자열 2개 할당)
            if (!ReferenceEquals(name, _tgtName) || level != _tgtLevel || hp != _tgtHp || max != _tgtMax)
            {
                _tgtName = name; _tgtLevel = level; _tgtHp = hp; _tgtMax = max;
                _targetName.text = level > 0 ? $"{name}  Lv.{level}" : name;
                _targetHp.Set(hp, max);
            }
            _inviteBtn.style.display = canInvite ? DisplayStyle.Flex : DisplayStyle.None;
        }

        string _tgtName; int _tgtLevel = -1, _tgtHp = -1, _tgtMax = -1;   // QA-51 SetTarget 캐시

        public void ClearTarget()
        {
            EnsureBuilt();
            _tgtName = null;
            _targetFrame.style.display = DisplayStyle.None;
        }

        // ------------------------------------------------------------------ 파티

        /// <summary>파티창 다시 그리기 (hpOf = 화면에 보이는 파티원 HP 덮어쓰기)</summary>
        public void SetParty(SessionState s, Func<long, (int Hp, int Max)?> hpOf)
        {
            EnsureBuilt();
            _partyBox.Clear();
            if (s == null || !s.InParty) { _partyBox.style.display = DisplayStyle.None; return; }
            _partyBox.style.display = DisplayStyle.Flex;
            var title = new Label($"파티 ({s.Party.Members.Count}/4)");
            title.style.color = PartyColor;
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            _partyBox.Add(title);
            foreach (var m in s.Party.Members)
            {
                var row = UiKit.Row();
                row.style.marginTop = 3;
                var crown = m.CharId == s.Party.LeaderId ? "★ " : "";
                var name = new Label($"{crown}{m.Name} Lv.{m.Level}");
                name.style.width = 140;
                name.style.color = m.CharId == s.CharId ? new Color(0.6f, 0.95f, 0.6f) : UiKit.Text;
                row.Add(name);
                var live = hpOf?.Invoke(m.CharId);
                var bar = new Bar(60, 8, HpColor, false);
                bar.Set(live?.Hp ?? m.Hp, live?.Max ?? m.MaxHp);
                row.Add(bar.Root);
                if (s.IsLeader && m.CharId != s.CharId)
                {
                    var id = m.CharId;
                    var kick = new Button(() => OnPartyKick?.Invoke(id)) { text = "추방" };
                    kick.style.height = 20; kick.style.fontSize = 11; kick.style.marginLeft = 4;
                    row.Add(kick);
                }
                if (m.CharId != s.CharId && PartyRevivable != null && PartyRevivable(m.CharId))
                {
                    // MISSION: 쓰러진 파티원 칸 누름 = 바로 부활 요청 (원작 exe 0x6c30a4~0x6c31b4, 창 없이 0xc89)
                    var rid = m.CharId;
                    row.pickingMode = PickingMode.Position;
                    row.RegisterCallback<ClickEvent>(_ => OnPartyRevive?.Invoke(rid));
                }
                _partyBox.Add(row);
            }
            var leave = new Button(() => OnPartyLeave?.Invoke()) { text = "파티 탈퇴" };
            leave.style.height = 24; leave.style.marginTop = 6;
            _partyBox.Add(leave);
        }

        public void ShowInvite(long inviterId, string name, float seconds)
        {
            EnsureBuilt();
            _inviterId = inviterId;
            _inviteText.text = $"{name} 님이 파티에 초대했습니다.";
            _invitePopup.style.display = DisplayStyle.Flex;
            _inviteLeft = seconds;
        }

        /// <summary>내가 쓰러짐 → 원작 사망 창 (부활 아이템 물음 / 구원 대기 / 후송 안내)</summary>
        public void ShowDeath(int reviveItems, bool partyOthers)
        {
            EnsureBuilt();
            _death.ShowDeath(reviveItems, partyOthers);
        }

        /// <summary>부활 아이템 사용이 거절됨 → 후송 안내</summary>
        public void DeathItemRefused()
        {
            EnsureBuilt();
            _death.ItemRefused();
        }

        public void HideRevive()
        {
            EnsureBuilt();
            _death.Hide();
        }

        public bool DeathPopupOpen => _death != null && _death.Visible;

        // ------------------------------------------------------------------ 채팅·정보

        public void SetInfo(string text) { EnsureBuilt(); _info.text = text; }

        /// <summary>채팅 입력 명령 가로채기 (true = 처리함, 입력칸만 비움) — 원작 s_01450 /g · /[ · /] (TownController.Social.cs)</summary>
        public Func<string, bool> OnChatCommand;
        /// <summary>귓속말 · 크루 채팅 줄 글·색 (원작 s_01250 · s_01324 · s_01277 …, TownController.Social.cs). null 이면 기본 줄</summary>
        public Func<S2C_ChatBroadcast, (string text, Color color)?> ChatFormat;

        /// <summary>채팅 입력을 열고 앞 글을 채움 (대상 메뉴 [귓말보내기] → "/] ")</summary>
        public void BeginChat(string prefill)
        {
            EnsureBuilt();
            if (_input == null) return;
            BeginTyping();
            _input.SetValueWithoutNotify(prefill ?? "");
            _input.schedule.Execute(() => _input.SelectRange(_input.value.Length, _input.value.Length));
        }

        /// <summary>채팅 창에 색 있는 시스템 줄 (귓속말 실패 · 친구 접속 등)</summary>
        public void AddChatLine(string text, Color color) => AddLine(text, color);
        /// <summary>채널 줄 (보기 탭 거르기용 — 예: 귓속말 실패는 귓속말 탭에도, QA-27)</summary>
        public void AddChatLine(string text, Color color, ChatChannel channel) => AddLine(text, color, view: ChatViewOf(channel));

        public void AddChat(S2C_ChatBroadcast c)
        {
            int view = ChatViewOf(c.Channel);
            var f = ChatFormat?.Invoke(c);
            if (f != null) { AddLine(f.Value.text, f.Value.color, view: view); return; }
            if (c.Channel == ChatChannel.Party) AddLine($"[파티] {c.SenderName}: {c.Text}", PartyColor, view: view);
            else AddLine($"{c.SenderName}: {c.Text}", UiKit.Text, view: view);
        }

        /// <summary>채널 → 보기 탭 (원작은 탭마다 기록 목록을 따로 모음 — 중국판 exe 0x7356c0 +0x174 전체 · 0x180 파티 · 0x18c 크루 · 0x198 귓속말)</summary>
        static int ChatViewOf(ChatChannel ch) =>
            ch == ChatChannel.Party ? GhostX.Client.UI.Hud.OriginalHud.ChatViewParty
            : ch == ChatChannel.Crew ? GhostX.Client.UI.Hud.OriginalHud.ChatViewCrew
            : ch == ChatChannel.Whisper ? GhostX.Client.UI.Hud.OriginalHud.ChatViewWhisper
            : GhostX.Client.UI.Hud.OriginalHud.ChatViewAll;

        /// <summary>그 줄이 지금 보기 탭에 보이는지 (전체보기 = 모든 줄, 다른 탭 = 그 채널 줄만)</summary>
        bool ChatLineShown(object tag) =>
            _chatView == GhostX.Client.UI.Hud.OriginalHud.ChatViewAll || (tag is int v && v == _chatView);

        public void AddNotice(string text) => AddLine(text, UiKit.Notice);
        /// <summary>퀘스트 채팅 문장 (QUEST, 22 §7-7 — 원작 색: 흰색 · 하늘색 0xff00ffff · 포기 빨강)</summary>
        public void AddQuestChat(string text, Color color) => AddLine(text, color);
        /// <summary>퀘스트 채팅 문장 — 서식 글(우리가 만든 글만: [메인스토리] 태그 색, STORY · StoryQuestLabel). 남이 보낸 글은 넣지 말 것</summary>
        public void AddQuestChatRich(string richText, Color color) => AddLine(richText, color, rich: true);

        /// <summary>남이 보낸 &lt;태그&gt; 가 서식으로 먹히지 않게 서식 해석 끔 (rich = 우리 글만)</summary>
        void AddLine(string text, Color color, bool rich = false, int view = 0)
        {
            EnsureBuilt();
            s_chatHistory.Add((text, color, rich, view));
            while (s_chatHistory.Count > MaxLines) s_chatHistory.RemoveAt(0);
            AddLineUi(text, color, rich, view);
        }

        // ---- 채팅 기록 유지 (2026-11-30 사용자 「방 · 맵 옮길 때마다 채팅창이 초기화됨 — 사라지지 않게」)
        //   맵마다 씬 · TownHud 가 새로 만들어져 기록 ScrollView 도 새것 → 줄을 정적 목록에 두고 새 HUD 가 만들어질 때 다시 그림.
        //   다른 캐릭터로 들어오면(SetSelf 캐릭터가 바뀜) 비움. 보기 탭 · 채널도 이어감.
        static readonly List<(string text, Color color, bool rich, int view)> s_chatHistory = new List<(string, Color, bool, int)>();
        static long s_chatOwner;
        static readonly HashSet<string> s_onceNotices = new HashSet<string>();

        /// <summary>캐릭터 접속 동안 한 번만 보이는 안내 줄 (맵마다 나오던 조작 안내가 기록 유지로 쌓이지 않게)</summary>
        public void AddNoticeOnce(string key, string text)
        {
            if (!s_onceNotices.Add(key)) return;
            AddNotice(text);
        }

        void ReplayChatHistory()
        {
            if (_log == null) return;
            foreach (var h in s_chatHistory) AddLineUi(h.text, h.color, h.rich, h.view);
        }

        void AddLineUi(string text, Color color, bool rich, int view)
        {
            if (_log == null) return;
            var l = new Label(text) { enableRichText = rich };
            l.style.whiteSpace = WhiteSpace.Normal;
            l.style.color = color;
            l.userData = view;   // 원작 보기 탭 거르기 (QA-27 — 0 전체 · 1 파티 · 2 크루 · 3 귓속말)
            if (!ChatLineShown(view)) l.style.display = DisplayStyle.None;
            _log.Add(l);
            while (_log.contentContainer.childCount > MaxLines) _log.contentContainer.RemoveAt(0);
            ChatScrollToEnd();
        }

        /// <summary>새 줄이 오면 맨 아래로 붙음 (사용자가 위로 올려 보는 중이면 그대로)</summary>
        bool _chatStick = true;
        bool _chatScrollHooked;

        /// <summary>
        /// 채팅 기록 맨 아래로 (2026-11-30 사용자 「채팅치면 최신 메시지로 자동 스크롤 안 됨」).
        /// 예전: schedule.Execute 로 scrollOffset = MaxValue — 새 줄 배치(줄바꿈 높이) 전에 돌면 스크롤 끝값이 옛 값이라 한두 줄 위에 멈춤.
        /// 지금: 내용 크기가 바뀐 뒤(GeometryChangedEvent — ScrollView 가 끝값을 갱신한 다음) 끝값으로.
        /// </summary>
        void ChatScrollToEnd()
        {
            if (_log == null) return;
            if (!_chatScrollHooked)
            {
                _chatScrollHooked = true;
                _log.contentContainer.RegisterCallback<GeometryChangedEvent>(_ => { if (_chatStick) ChatSnapEnd(); });
                _log.contentViewport.RegisterCallback<GeometryChangedEvent>(_ => { if (_chatStick) ChatSnapEnd(); });
                _log.verticalScroller.valueChanged += v => _chatStick = v >= _log.verticalScroller.highValue - 2f;
            }
            _chatStick = true;
            ChatSnapEnd();
            _log.schedule.Execute(ChatSnapEnd);   // 배치가 다음 프레임으로 밀린 경우
        }

        void ChatSnapEnd()
        {
            if (_log == null) return;
            float max = _log.contentContainer.layout.height - _log.contentViewport.layout.height;
            if (float.IsNaN(max)) return;
            var sc = _log.verticalScroller;
            if (sc.highValue < max) sc.highValue = max;   // ScrollView 가 끝값을 아직 안 고친 경우
            sc.value = Mathf.Max(0f, max);
            _chatStick = true;
        }

        /// <summary>채팅창 한 줄 색 (말풍선도 같은 색 — 사용자 2026-11-30 「말풍선 = 채팅창과 같은 배경 · 같은 글씨」)</summary>
        public Color ChatColorOf(S2C_ChatBroadcast c)
        {
            var f = ChatFormat?.Invoke(c);
            if (f != null) return f.Value.color;
            return c.Channel == ChatChannel.Party ? PartyColor : UiKit.Text;
        }
    }
}
