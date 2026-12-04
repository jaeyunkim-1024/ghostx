using System;
using System.Collections.Generic;
using GhostX.Client.Net;
using GhostX.Client.Town;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// 원작 인게임 HUD (레이아웃·구성·동작 = 원작 xml·영상, 그림 = 원작 interface 그림을 업스케일, 글자 = Pretendard).
    /// 근거: 01.Rebuild/03.원작_동작_분석/09-인게임_HUD.md
    ///  - 왼쪽 위: userbar.xml (요괴병기 원형 게이지·초상, 이름·Lv, HP·MP·경험치 막대)
    ///  - 그 오른쪽 아래: pet_skill.xml (장착 요괴병기 스킬 8칸 Q W E R / Z X C V, 쿨타임)
    ///  - 왼쪽 아래: chat.xml (전체보기·파티 탭, 기록, [전체채팅] 입력)
    ///  - 아래 가운데: quick.xml (아이템 4칸 — 칸 안 그림은 InventoryPanel 이 그림)
    ///  - 오른쪽 아래: phone_menu.xml (메뉴 단추 줄), phone_minimap.xml (미니맵), progressquest.xml (퀘스트 진행창)
    /// </summary>
    public sealed class OriginalHud
    {
        public readonly OriginalPanel Userbar, Skill, Chat, Quick, Quest, Menu, Minimap, Guide;
        readonly VisualElement _root;
        readonly VisualElement[] _skillDark = new VisualElement[8];
        readonly Label _skillTip;
        readonly string[] _skillNames = new string[8];
        /// <summary>#45 (12-03): 스킬 칸 1~8 의 스킬 ID — 말풍선 설명(SkillDef.Desc)을 찾음 (RefreshSkillIcons)</summary>
        readonly int[] _skillIds = new int[8];
        readonly VisualElement _dot;
        bool _minimapOn = true, _questOn = true;
        // #44 (12-03 사용자 「퀘스트창 스크롤한 상태에서 맵 이동하면 맨 위로」): 맵을 옮기면 씬을 새로 불러와 HUD 를 새로 만듦 →
        // 진행창 스크롤 위치 · 진행창 켜짐/꺼짐 · 미니맵 켜짐/꺼짐을 게임을 켜 둔 동안(정적 필드) 기억. 게임을 다시 켜면 맨 위 · 켜짐 (WinDrag s_dragOffset 과 같은 방식)
        static float s_questScrollY;
        static bool? s_questOn, s_minimapOn;
        ScrollView _questHis;
        /// <summary>목록을 다시 채우거나 창을 다시 보이는 중 — 이때 바뀐 스크롤 값은 저장하지 않고, 배치가 끝날 때마다 저장값으로 되돌림. 사용자 휠·누름이 오면 풀림</summary>
        bool _questRestoring = true;
        int _mapId = -1, _weaponId = -1;
        Rect _mapBounds;
        float _s = 1f;

        public Action<string> OnNotice;
        public Action OnChatChannelToggle;
        public Action<int> OnChatFilter;   // 보기 탭 ChatViewAll · Party · Crew · Whisper (QA-27)
        /// <summary>메뉴 단추줄 맨 끝(원작 ID 는 BTN_OPTION 이지만 그림은 가방 — Ghost-x_ic2.png 191,115) → 가방 창 (B 키와 같음)</summary>
        public Action OnBag;
        /// <summary>메뉴 단추 PETINFO(요괴병기 그림) → 요괴병기 속성 창 (G 키와 같음, 원작 keyinfo G "Nanobot Attribute" · 휴대폰 메뉴 PETINFO)</summary>
        public Action OnPetInfo;
        /// <summary>메뉴 단추 INFO 8103 → 캐릭터 정보 창 phone_info + 장비 칸 phone_infoequip (Y 키와 같음, 23 문서 §5 · 31-가방_창.md)</summary>
        public Action OnInfo;
        /// <summary>메뉴 단추 PHONE → 휴대폰 창 친구 · 크루 · 메시지 3탭 (phone_message.xml, 26-거래_친구_마켓_크루.md — TownController.Social.cs)</summary>
        public Action OnPhone;

        public ScrollView ChatLog => Chat.Get<ScrollView>("ID_CHAT_HIS_TEXT");
        public TextField ChatInput => Chat.Get<TextField>("ID_CHAT_EDT_INPUT");
        public bool Loaded => Userbar.Loaded;
        /// <summary>퀵슬롯 4칸 (원작 ID_QUICK_SPR_SLOT1~4, 46×46 원작 px)</summary>
        public readonly List<VisualElement> QuickSlots = new List<VisualElement>();

        // 원작에 있지만 이 게임에 기능·자료가 없는 요소 (보고: 09-인게임_HUD.md)
        static readonly string[] UserbarHide =
        {
            "ID_USERBAR_PRO_MP2", "ID_USERBAR_SPR_PETMAXEFFECT", "ID_USERBAR_PRO_HP2", "ID_USERBAR_PRO_HP3",
            "ID_USERBAR_BTN_MESSAGE", "ID_USERBAR_BTN_CALL", "ID_USERBAR_BTN_PARTY", "ID_USERBAR_BTN_FRIEND",
            "ID_USERBAR_SPR_CLKARROW", "ID_USERBAR_TXT_POS1", "ID_USERBAR_TXT_MESSAGECNT", "ID_USERBAR_BTN_USERDEAL",
            "ID_USERBAR_PRO_SUPERSYNC", "ID_USERBAR_SPR_BSSYNCARROW", "ID_USERBAR_SPR_SSYNCARROW", "ID_USERBAR_SPR_SSYNCEFT",
            "ID_USERBAR_SPR_CLICK", "ID_USERBAR_SPR_EVOLEFT", "ID_USERBAR_BTN_EVOLUTION", "ID_USERBAR_BTN_CREW",
            "ID_USERBAR_BTN_PVP", "ID_USERBAR_SPR_CASHARROW", "ID_USERBAR_TXT_EXP1", "ID_USERBAR_TXT_EXP2",
            // 요괴병기 LV·대기 칸 경험치 막대(EXP1·EXP2·BACK)는 WeaponExpHud 가 씀 (2026-11-26 PETEXP). 글(TXT_EXP1·2)은 채우는 규칙 미확인 → 숨김
            // 대기 칸 뒤 초록 빛(EFTBACK·EFT2BACK, Ghost-x_main 386 359 446 419)은 평상시에 안 보임 — 원작 영상 k7JwK2qLNXw 2:42
            // 마을 HUD 에서 대기 원은 어두운 원판 위에 초상만 (확인). 어떤 때 켜지는지는 미확인이라 숨김
            "ID_USERBAR_SPR_EFTBACK", "ID_USERBAR_SPR_EFT2BACK",
        };
        static readonly string[] SkillHide =
        {
            "ID_PETSKILL_SPR_EFFECT", "ID_PETSKILL_SPR_DEFENCE", "ID_PETSKILL_SPR_DEFENCE2",
            "ID_PETSKILL_SPR_DARKDEFENCE", "ID_PETSKILL_SPR_KEYDEFENCE",
        };
        static readonly string[] ChatHide =
        {
            "ID_CHAT_SPR_REVISION", "ID_CHAT_SPR_OPTIONBOTTOM",   // QA-27: 크루 · 귓속말 보기 탭(SHOWGUILD · SHOWWISP)은 원작대로 보임
            "ID_CHAT_SPR_OPTIONTOP", "ID_CHAT_BTN_OPTIONWHISPER", "ID_CHAT_BTN_OPTIONALL", "ID_CHAT_BTN_OPTIONPARTY",
            "ID_CHAT_BTN_OPTIONGUILD", "ID_CHAT_SPR_CHARTOGGLE", "ID_CHAT_BTN_MODE", "ID_CHAT_BTN_MIN", "ID_CHAT_BTN_MAX",
        };
        static readonly string[] QuickHide = { "ID_QUICK_SPR_COUNT1", "ID_QUICK_SPR_COUNT2", "ID_QUICK_SPR_COUNT3", "ID_QUICK_SPR_COUNT4" };
        static readonly string[] QuestHide =
        {
            "ID_PROGRESSQUEST_SPR_BG2", "ID_PROGRESSQUEST_BTN_SIZE2",
            // 파티매칭 단추 · 알림 줄(BTN_PARTYMATCHING · BTN_CANCELPM · SPR_MSGBACK · TXT_MSG)은 숨기지 않음 — 그림을 읽어야 함. 보임은 TownController.PartyQ 가 신청 상태로 정함
        };
        // 이 게임에 없는 기능: PvP·캐시 상점 (사용자 결정: PvP 없음, 캐시 폐기)
        static readonly string[] MenuHide = { "ID_PHONEMENU_BTN_PVP", "ID_PHONEMENU_BTN_CASH" };
        static readonly string[] MinimapHide =
        {
            "ID_PHONEMINIMAP_SPR_MINE", "ID_PHONEMINIMAP_SPR_NPC", "ID_PHONEMINIMAP_SPR_PARTY", "ID_PHONEMINIMAP_SPR_RANGE",
            "ID_PHONEMINIMAP_SPR_EVENT", "ID_PHONEMINIMAP_TXT_NAME", "ID_PHONEMINIMAP_SPR_BOSS", "ID_PHONEMINIMAP_SPR_QST",
            "ID_PHONEMINIMAP_SPR_TRIGGER", "ID_PHONEMINIMAP_SPR_PVP",   // NOMAP 은 MapUiMinimap 이 씀 (lock=1 맵, MAPUI)
        };

        /// <summary>
        /// 원작 실행 중 위치 (영상 k7JwK2qLNXw 2:42, 1080p 녹화 → 원작 px). xml ptterm 은 다른 창이 없을 때의 값이라
        /// 미니맵이 열려 있으면 퀘스트 창이 그만큼 위로 올라감 (추정: 영상 측정)
        /// </summary>
        static readonly Vector2 MinimapPt = new Vector2(-307, -252);
        static readonly Vector2 QuestPtWithMinimap = new Vector2(-306, -425);

        public OriginalHud(VisualElement root)
        {
            _root = root;
            var layer = new VisualElement { name = "orig-hud", pickingMode = PickingMode.Ignore };
            layer.style.position = Position.Absolute;
            layer.style.left = 0; layer.style.top = 0; layer.style.right = 0; layer.style.bottom = 0;
            root.Insert(0, layer);   // 이름표·숫자 층보다 아래

            Minimap = new OriginalPanel(layer, "phone_minimap.xml", MinimapHide);
            Quest = new OriginalPanel(layer, "progressquest.xml", QuestHide);
            Menu = new OriginalPanel(layer, "phone_menu.xml", MenuHide);
            Quick = new OriginalPanel(layer, "quick.xml", QuickHide);
            Chat = new OriginalPanel(layer, "chat.xml", ChatHide);
            Skill = new OriginalPanel(layer, "pet_skill.xml", SkillHide);
            Userbar = new OriginalPanel(layer, "userbar.xml", UserbarHide);
            // 출구·조사·대화 안내 (원작 guide.xml + info.png, 화면 가운데 (−99,−42), 200×85). 다른 창보다 위
            // 사용자 피드백 2026-11-29: 안내 판이 머리 위 이름표 · HP 막대보다 뒤에 그려짐 (orig-hud 층이 이름표 층 아래라서) →
            // 안내 판만 맨 위 별도 층(root 끝에 추가)에 둠. 다른 원작 HUD 는 지금처럼 이름표 아래
            var guideLayer = new VisualElement { name = "orig-guide", pickingMode = PickingMode.Ignore };
            guideLayer.style.position = Position.Absolute;
            guideLayer.style.left = 0; guideLayer.style.top = 0; guideLayer.style.right = 0; guideLayer.style.bottom = 0;
            root.Add(guideLayer);
            Guide = new OriginalPanel(guideLayer, "guide.xml");
            Guide.Root.style.display = DisplayStyle.None;
            if (!Loaded) return;

            // ---- 스킬: 칸 그림은 장착 요괴병기에서, DARK 는 쿨타임 막 (어두운 아이콘을 남은 비율만큼)
            for (int i = 0; i < 8; i++)
            {
                int slot = i;
                var dark = Skill.Get($"ID_PETSKILL_SPR_DARK{i + 1}");
                if (dark != null)
                {
                    dark.style.overflow = Overflow.Hidden;
                    var img = new VisualElement { pickingMode = PickingMode.Ignore };
                    img.style.position = Position.Absolute;
                    img.style.left = 0; img.style.bottom = 0; img.style.width = 30; img.style.height = 30;
                    img.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
                    dark.Add(img);
                    // 원작 DARK 칸 좌표가 SLOT 과 1~2px 어긋나 있어 아이콘(SLOT) 자리에 맞춤
                    dark.style.left = 3 + 34 * (i % 4);
                    dark.style.width = 30;
                    dark.style.height = 0;
                    dark.style.top = (i < 4 ? 3 : 46) + 30;   // 아래에서 위로 자라게: top 을 높이에 맞춰 옮김 (SetCooldown)
                    _skillDark[i] = dark;
                }
                var cell = Skill.Get($"ID_PETSKILL_SPR_SLOT{i + 1}");
                if (cell != null)
                {
                    cell.pickingMode = PickingMode.Position;
                    cell.RegisterCallback<PointerEnterEvent>(_ => ShowSkillTip(slot, true));
                    cell.RegisterCallback<PointerLeaveEvent>(_ => ShowSkillTip(slot, false));
                }
            }
            // 그리는 순서 = xml 순서 (뒤가 위 — userbar BACK 이 맨 앞인 것으로 확인). 아이콘(SLOT) 위에 쿨타임 막(DARK),
            // 그 위에 유리 칸·키 글자(KEY) 가 오도록 DARK 를 SLOT 바로 위로 옮김 (xml 에서는 DARK 가 SLOT 보다 앞)
            for (int i = 0; i < 8; i++)
            {
                var slotEl = Skill.Get($"ID_PETSKILL_SPR_SLOT{i + 1}");
                if (slotEl != null && _skillDark[i] != null) _skillDark[i].PlaceInFront(slotEl);
            }
            _skillTip = new Label { pickingMode = PickingMode.Ignore };
            _skillTip.style.position = Position.Absolute;
            _skillTip.style.top = -22; _skillTip.style.left = 0;
            _skillTip.style.fontSize = 12; _skillTip.style.color = UiKit.Text;
            _skillTip.style.backgroundColor = new Color(0f, 0f, 0f, 0.75f);
            _skillTip.style.paddingLeft = 4; _skillTip.style.paddingRight = 4;
            _skillTip.style.display = DisplayStyle.None;
            Skill.Root.Add(_skillTip);

            // ---- 채팅: 원작 보기 탭 4개 = 전체 · 파티 · 크루 · 귓속말 (QA-27 — 중국판 exe 0x7356c0 단추 0x7e4~0x7e7)
            Chat.SetText("ID_CHAT_TXT_OPTION", "[전체채팅]");
            for (int i = 0; i < ChatTabIds.Length; i++) { int mode = i; Chat.OnClick(ChatTabIds[i], () => ChatShowMode(mode)); }
            ChatShowMode(ChatViewAll);
            Chat.OnClick("ID_CHAT_BTN_OPTION", () => OnChatChannelToggle?.Invoke());
            var log = ChatLog;
            if (log != null) { log.style.fontSize = ChatFontPx; log.pickingMode = PickingMode.Position; }
            if (ChatInput != null) ChatInput.style.fontSize = ChatFontPx;   // 2026-11-30 사용자: 채팅 글씨가 너무 작음

            // ---- 퀵슬롯 칸
            // 원작 xml 의 SLOT 그림은 아이콘 시트 전체(icon_item_01 0 0 512 512) — 실행 중 아이템 칸으로 바꿔 끼우는 자리표시.
            // 그대로 그리면 시트 전체가 46px 칸에 눌려 노이즈처럼 보임(사용자: "깨진다") → 빈 칸은 그림 없음, 칸 안은 InventoryPanel 이 그림
            for (int i = 1; i <= 4; i++)
            {
                var c = Quick.Get($"ID_QUICK_SPR_SLOT{i}");
                if (c == null) continue;
                Quick.SetSprite($"ID_QUICK_SPR_SLOT{i}", null);
                c.pickingMode = PickingMode.Position;
                QuickSlots.Add(c);
            }

            // ---- 퀘스트 진행창 (이 게임에 퀘스트 자료가 아직 없음 → 틀만)
            Quest.SetText("ID_PROGRESSQUEST_TXT_TITLE", "퀘스트 진행창 (0/10)");
            Quest.OnClick("ID_PROGRESSQUEST_BTN_EXIT", () => SetQuestVisible(false));
            Quest.OnClick("ID_PROGRESSQUEST_BTN_SIZE1", () => SetQuestVisible(false));

            // ---- 미니맵: 원작 위치(영상)로, 닫기 단추
            Minimap.OverridePt(MinimapPt);
            Minimap.OnClick("ID_PHONEMINIMAP_BTN_CLOSE", () => SetMinimapVisible(false));
            Minimap.Get("ID_PHONEMINIMAP_TXT_TITLE")?.style.Apply(st => st.unityTextAlign = TextAnchor.MiddleCenter);
            // 미니맵 내용(원작 그림 · 좌표식 · 내 위치 화살표 · NPC · 파티원 · 출구 · NOMAP) = MapUiMinimap (MAPUI 2026-11-28, 23 문서 §3-1·§3-4)
            MinimapView = new MapUiMinimap(Minimap);

            // ---- 메뉴 단추 줄: 원작 순서 정보·퀘스트·미니맵·휴대폰·요괴병기 정보·옵션
            Menu.OnClick("ID_PHONEMENU_BTN_QUEST", () => SetQuestVisible(!_questOn));
            Menu.OnClick("ID_PHONEMENU_BTN_MINIMAP", () => SetMinimapVisible(!_minimapOn));
            Menu.OnClick("ID_PHONEMENU_BTN_INFO", () => { if (OnInfo != null) OnInfo(); else Debug.LogError("[GhostX] 메뉴 정보 단추: 캐릭터 정보 창 연결 없음 (TownController.Bag)"); });
            Menu.OnClick("ID_PHONEMENU_BTN_PHONE", () => { if (OnPhone != null) OnPhone(); else Debug.LogError("[GhostX] 메뉴 휴대폰 단추: 휴대폰 창 연결 없음 (TownController.Social)"); });
            Menu.OnClick("ID_PHONEMENU_BTN_PETINFO", () => { if (OnPetInfo != null) OnPetInfo(); else Debug.LogError("[GhostX] 메뉴 요괴병기 단추: 속성 창 연결 없음 (TownController.WeaponExp)"); });
            // 원작 ID 이름은 OPTION 이지만 단추 그림(Ghost-x_ic2.png 191,115~226,255)은 가방 — 옵션은 ESC 시스템 메뉴(23 문서). 그림대로 가방을 엶
            Menu.OnClick("ID_PHONEMENU_BTN_OPTION", () => { if (OnBag != null) OnBag(); else Debug.LogError("[GhostX] 메뉴 가방 단추: 가방 창 연결 없음 (TownController.Items)"); });

            // #44: 앞 맵에서 끈 진행창 · 미니맵은 꺼진 채로 (기억 없으면 지금처럼 켜짐), 진행창 스크롤 저장 · 복원 연결
            HookQuestScroll();
            if (s_questOn == false) SetQuestVisible(false);
            if (s_minimapOn == false) SetMinimapVisible(false);

            root.RegisterCallback<GeometryChangedEvent>(_ => Relayout());
            Relayout();
        }

        // ------------------------------------------------------------------ 진행창 스크롤 기억 (#44)

        void HookQuestScroll()
        {
            _questHis = Quest.Get<ScrollView>("ID_PROGRESSQUEST_HIS_QUEST");
            if (_questHis == null) { Debug.LogError("[GhostX] 진행창 ID_PROGRESSQUEST_HIS_QUEST 가 없어 스크롤 위치를 기억하지 못함 (#44)"); return; }
            // 사용자가 직접 스크롤할 때만 저장: 휠 · 누름(끌기)이 오면 복원 상태를 풀고, 그 뒤 값 바뀜을 저장.
            // 창이 숨겨지는 순간 등 배치가 0 인 때 ScrollView 가 0 으로 맞추는 값은 저장하지 않음
            _questHis.RegisterCallback<WheelEvent>(_ => _questRestoring = false, TrickleDown.TrickleDown);
            _questHis.RegisterCallback<PointerDownEvent>(_ => _questRestoring = false, TrickleDown.TrickleDown);
            _questHis.verticalScroller.valueChanged += v =>
            {
                if (_questRestoring) return;
                float content = _questHis.contentContainer.layout.height, view = _questHis.contentViewport.layout.height;
                if (float.IsNaN(content) || float.IsNaN(view) || content <= 0 || view <= 0) return;
                s_questScrollY = v;
            };
            // 복원 = 새 줄 배치가 끝나 높이가 확정된 뒤(GeometryChangedEvent). schedule.Execute 로 바로 넣으면 줄바꿈 높이 전이라 끝값이 틀림 (TownHud.ChatScrollToEnd 와 같은 이유)
            _questHis.contentContainer.RegisterCallback<GeometryChangedEvent>(_ => { if (_questRestoring) ApplyQuestScroll(); });
            _questHis.contentViewport.RegisterCallback<GeometryChangedEvent>(_ => { if (_questRestoring) ApplyQuestScroll(); });
        }

        /// <summary>진행창 목록을 비우고 다시 채우기 전 (TownController.DrawQuestProgress) — 그동안 바뀌는 스크롤 값은 저장하지 않음</summary>
        public void BeginQuestRefill() => _questRestoring = true;

        /// <summary>진행창 목록을 다 채운 뒤 — 기억한 위치로 (배치가 끝나면 GeometryChangedEvent 에서 다시 맞춤). 새 퀘스트가 생겨도 자동으로 옮기지 않음</summary>
        public void EndQuestRefill()
        {
            _questRestoring = true;
            ApplyQuestScroll();
        }

        /// <summary>기억한 위치 적용. 내용이 짧아져 그만큼 못 내려가면 끝까지 내린 위치 (맨 위로 돌리지 않음). 저장값은 사용자 값 그대로 둠</summary>
        void ApplyQuestScroll()
        {
            if (_questHis == null) return;
            float max = _questHis.contentContainer.layout.height - _questHis.contentViewport.layout.height;
            if (float.IsNaN(max)) return;
            max = Mathf.Max(0f, max);
            var sc = _questHis.verticalScroller;
            if (sc.highValue < max) sc.highValue = max;   // ScrollView 가 끝값을 아직 안 고친 경우
            sc.value = Mathf.Min(s_questScrollY, max);
        }

        /// <summary>왼쪽 아래 채팅창 배율 · 글자 크기 (2026-11-30 사용자 「채팅 UI 너무 작아서 불편, 글씨도 작음」 — 원작 chat.xml 크기 × 1.35, 글자 12 → 14)</summary>
        const float ChatScale = 1.35f;
        const int ChatFontPx = 14;

        /// <summary>채팅 기록 글자가 화면에 그려지는 크기 (px, 창 배율 포함) — 말풍선이 같은 글씨로 (사용자 2026-11-30)</summary>
        public float ChatTextScreenPx => ChatFontPx * _s * ChatScale;
        /// <summary>채팅 기록 배경 그림 = 원작 chat.xml ID_CHAT_SPR_HISBACK (petbank_02.png 745,193~928,275) — 말풍선 배경도 이것</summary>
        public static UnityEngine.Sprite ChatHistoryBack() => HudArt.Crop("petbank_02", 745, 193, 928, 275);

        void Relayout()
        {
            float w = _root.layout.width, h = _root.layout.height;
            if (float.IsNaN(w) || w <= 0 || h <= 0) return;
            // 원작은 화면 해상도와 무관하게 픽셀 고정. 사용자에게 받은 영상(1080p)과 같은 크기가 되게 높이 1080 기준 (추정)
            _s = Mathf.Clamp(h / 1080f, 0.6f, 2f);
            Quest.OverridePt(_minimapOn ? QuestPtWithMinimap : (Vector2?)null);
            foreach (var p in new[] { Minimap, Quest, Menu, Quick, Skill, Userbar, Guide }) p.Layout(w, h, _s);
            Chat.Layout(w, h, _s * ChatScale);   // 채팅창만 크게 (원작 자리 기준점 = 왼쪽 아래에서 커짐)
        }

        void SetQuestVisible(bool on)
        {
            _questOn = on;
            s_questOn = on;   // #44 맵을 옮겨도 유지
            if (on) _questRestoring = true;   // #44 다시 보일 때 배치가 끝나면 기억한 스크롤 위치로
            Quest.Root.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
        }

        /// <summary>채팅 보기 탭 (단추 0x7e4~0x7e7 순서 = 원작 chat.xml SHOWALL · SHOWPARTY · SHOWGUILD · SHOWWISP)</summary>
        public const int ChatViewAll = 0, ChatViewParty = 1, ChatViewCrew = 2, ChatViewWhisper = 3;
        static readonly string[] ChatTabIds = { "ID_CHAT_BTN_SHOWALL", "ID_CHAT_BTN_SHOWPARTY", "ID_CHAT_BTN_SHOWGUILD", "ID_CHAT_BTN_SHOWWISP" };
        /// <summary>보기 탭 글 · 색 (중국판 exe 0x735793~0x7359d8: s_00080 「전체보기」 흰색 · s_00083 「파티채팅」 0xff00ff00 · s_00081 「크루채팅」 0xfffdba1b · s_00082 「귓속말」 0xffff68b4)</summary>
        static readonly string[] ChatTabText = { "전체보기", "파티채팅", "크루채팅", "귓속말" };
        static readonly Color[] ChatTabColor = { Color.white, new Color(0f, 1f, 0f), new Color(0xfd / 255f, 0xba / 255f, 0x1b / 255f), new Color(1f, 0x68 / 255f, 0xb4 / 255f) };

        /// <summary>
        /// 채팅 보기 탭 — 전체 · 파티 · 크루 · 귓속말 (탭 단추 · 도움말 5-1 Ctrl+A / Ctrl+P / Ctrl+G / Ctrl+W — 원작 0x47346c · 0x4733ce · 0x47341d · 0x4734bb → 0x7356c0).
        /// 원작: 지금 탭 단추는 눌린 그림으로 남고 나머지는 풀림(+0x9c = 0), 탭마다 따로 모은 기록 목록을 보임 (+0x174 · 0x180 · 0x18c · 0x198)
        /// </summary>
        public void ChatShowMode(int mode)
        {
            mode = Mathf.Clamp(mode, ChatViewAll, ChatViewWhisper);
            Chat.SetText("ID_CHAT_TXT_SHOWMODE", ChatTabText[mode]);
            var l = Chat.Get<Label>("ID_CHAT_TXT_SHOWMODE");
            if (l != null) l.style.color = ChatTabColor[mode];
            for (int i = 0; i < ChatTabIds.Length; i++) Chat.SetHeld(ChatTabIds[i], i == mode);
            OnChatFilter?.Invoke(mode);
        }

        /// <summary>퀘스트 진행창 켜고 끄기 — 휴대폰 퀘스트 창 [진행창] 단추 (원작 STAGEMAP 0x480d2e, PARTYQ 22 문서 §13)</summary>
        public void ToggleQuest() => SetQuestVisible(!_questOn);

        /// <summary>
        /// 원작 안내 칸 (info.png 200×85 칸, 왼쪽 열). 행: 0 나간다 · 1 들어간다 · 2 조사한다 · 3 맵선택 · 4 대화한다 (확인: 그림 글자).
        /// 위치 = guide.xml 화면 가운데 + (−99,−42) — 카메라가 캐릭터를 가운데 두므로 캐릭터 머리 왼쪽에 옴 (영상 krgsaUzze2w 0:57 과 일치)
        /// </summary>
        public static int GuideRow(string verb) =>
            verb == "나간다" ? 0 : verb == "들어간다" ? 1 : verb == "조사한다" ? 2 : verb == "맵선택" ? 3 : verb == "대화한다" ? 4
            : verb == KeyPrompt.ChooseVerb ? 2   // QA-T2 #16 튜토리얼 요괴병기 고르기 — 원작 칸 없음(리메이크 문구), 원작 그림 모드에서만 조사 칸
            : verb == KeyPrompt.HopVerb ? 0      // #40 같은 맵 안 복귀 칸 — 원작 칸 없음(리메이크 문구), 원작 그림 모드에서만 나간다 칸
            : -1;

        /// <summary>안내 칸 (DKEY 2026-11-28: 원작 info.png 칸 모양 — 흰 반투명 판 + 원작 입체 키캡 + 도현체 글자). 원작 guide.xml 칸(200×85, 원작 px — Root 가 화면 배율로 키움)을 꽉 채움</summary>
        public KeyPrompt Prompt { get; private set; }

        public void SetGuide(string verb)
        {
            if (Guide == null || !Guide.Loaded) return;
            if (Prompt == null)
            {
                // 원작 info.png 칸 그림은 쓰지 않음 (사용 중단 — 아래 UseOriginalGuideArt). 원작 칸 자리 안에 새 안내를 둠
                Guide.Show("ID_GUIDE_SPR_GUIDE", UseOriginalGuideArt);
                Prompt = new KeyPrompt();
                // KeyPrompt = 원작 칸 200×85 그대로 → 칸 (0,0) 에 꽉 맞춤 (DKEY). translate 는 등장 애니메이션이 씀
                Prompt.style.left = 0; Prompt.style.top = 0;
                Guide.Root.Add(Prompt);
                Guide.Root.style.display = DisplayStyle.Flex;
            }
            if (UseOriginalGuideArt)
            {
                int row = GuideRow(verb);
                if (row >= 0) Guide.SetSprite("ID_GUIDE_SPR_GUIDE", HudArt.Crop("info", 0, row * 85, 200, row * 85 + 85));
                Guide.Show("ID_GUIDE_SPR_GUIDE", row >= 0);
                return;
            }
            Prompt.Set(GuideRow(verb) >= 0 ? verb : null);
        }

        /// <summary>원작 info.png 칸 그림 통째로 그리기 — 사용 중단 (DKEY: KeyPrompt 가 같은 칸을 판·키캡·글자로 나눠 선명하게 그림). 코드는 기록용으로 남김</summary>
        static readonly bool UseOriginalGuideArt = false;

        void SetMinimapVisible(bool on)
        {
            _minimapOn = on;
            s_minimapOn = on;   // #44 맵을 옮겨도 유지 (진행창 자리도 미니맵 상태를 따름 — Relayout QuestPtWithMinimap)
            Minimap.Root.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            Relayout();
        }

        void ShowSkillTip(int slot, bool on)
        {
            if (_skillTip == null) return;
            var name = _skillNames[slot];
            if (!on || string.IsNullOrEmpty(name)) { _skillTip.style.display = DisplayStyle.None; return; }
            // #45 (12-03 게시판 68 「스킬 설명 없음」): 이름 아래 원작 설명(skills.csv desc — 한국판 list_skill.gml comment 그대로).
            // 원작 HUD 스킬 칸 말풍선에 설명이 나왔는지는 미확인 — 신고 자리라서 추천안으로 넣음 (스킬 트리 말풍선은 원작 확인 0x6b15a7)
            string desc = _skillIds[slot] != 0 && ClientData.Data.Skills.TryGetValue(_skillIds[slot], out var sk) ? sk.Desc : "";
            bool hasDesc = !string.IsNullOrEmpty(desc);
            _skillTip.text = hasDesc ? name + "\n" + desc : name;
            // 절대 위치 Label 은 스킬 칸 패널 폭 안에서 줄바꿈되므로 설명이 있으면 폭을 230 으로 고정, 이름만이면 예전처럼 한 줄
            _skillTip.style.whiteSpace = hasDesc ? WhiteSpace.Normal : WhiteSpace.NoWrap;
            _skillTip.style.width = hasDesc ? new StyleLength(230f) : new StyleLength(StyleKeyword.Auto);
            _skillTip.style.left = (slot % 4) * 34;
            // 윗줄(Q W E R)은 칸 위에 말풍선 아래 끝을 맞춤 — 설명으로 두 줄 이상이 돼도 칸을 가리지 않게 (예전 한 줄 top −22 = 아래 끝 −4)
            _skillTip.style.top = slot < 4 ? -4 : 88;
            _skillTip.style.translate = new Translate(0, slot < 4 ? Length.Percent(-100) : Length.Percent(0));
            _skillTip.style.display = DisplayStyle.Flex;
        }

        // ------------------------------------------------------------------ 값

        int _wait1 = -1, _wait2 = -1;
        bool _waitWired;
        /// <summary>대기 요괴병기 초상 클릭 → 그 칸(1·2)과 교체 요청</summary>
        public Action<byte> OnSwapWeapon;

        public void SetSelf(SessionState s)
        {
            if (!Loaded || s == null) return;
            Userbar.SetText("ID_USERBAR_TXT_NAME", s.Name);
            Userbar.SetText("ID_USERBAR_TXT_USERLEVEL", $"LV {s.Level}");
            Userbar.SetBar("ID_USERBAR_PRO_HP", s.MaxHp > 0 ? s.Hp / (float)s.MaxHp : 0f);
            Userbar.SetText("ID_USERBAR_TXT_HP", $"{Mathf.Max(0, s.Hp)} / {s.MaxHp}");
            Userbar.SetBar("ID_USERBAR_PRO_MP", s.MaxMp > 0 ? s.Mp / (float)s.MaxMp : 0f);
            Userbar.SetText("ID_USERBAR_TXT_MP", $"{Mathf.Max(0, s.Mp)} / {s.MaxMp}");
            Userbar.SetBar("ID_USERBAR_PRO_USEREXP", s.Need > 0 ? s.Exp / (float)s.Need : 1f);
            // 대기 요괴병기 2칸 (원작 userbar PETWAIT1·PETWAIT2 + 뒤 원판 EFT2BACK·EFTBACK — 확인). 클릭하면 그 칸과 교체
            int w1 = s.EquippedItemId(GhostX.Shared.Rules.BagPlanner.WeaponWait1), w2 = s.EquippedItemId(GhostX.Shared.Rules.BagPlanner.WeaponWait2);
            if (w1 != _wait1 || w2 != _wait2 || !_waitWired)
            {
                _wait1 = w1; _wait2 = w2;
                Userbar.SetSprite("ID_USERBAR_SPR_PETWAIT1", w1 != 0 ? HudArt.ArmPortrait(w1) : null);
                Userbar.SetSprite("ID_USERBAR_SPR_PETWAIT2", w2 != 0 ? HudArt.ArmPortrait(w2) : null);
                Userbar.Show("ID_USERBAR_SPR_PETWAIT1", w1 != 0);
                Userbar.Show("ID_USERBAR_SPR_PETWAIT2", w2 != 0);
                if (!_waitWired)
                {
                    _waitWired = true;
                    Userbar.OnClick("ID_USERBAR_SPR_PETWAIT1", () => OnSwapWeapon?.Invoke(1));
                    Userbar.OnClick("ID_USERBAR_SPR_PETWAIT2", () => OnSwapWeapon?.Invoke(2));
                }
            }
            // 스킬 칸 = 기본 + 스킬 트리로 배운 2Lv·3Lv (21-요괴병기_스킬트리.md). 배우면 그 칸 아이콘이 새 스킬로 바뀜
            var act = s.Equipped(GhostX.Shared.Rules.BagPlanner.EquipWeapon);
            var learned = act != null && act.ItemId == s.WeaponItemId ? act.ArmSkills : null;
            int sig = learned != null ? string.Join(",", learned).GetHashCode() : 0;
            if (s.WeaponItemId != _weaponId || sig != _skillSig)
            {
                _weaponId = s.WeaponItemId;
                _skillSig = sig;
                // 원형 게이지 가운데 = 장착 요괴병기 초상 (원작 ID_USERBAR_SPR_PETSELECT, list_arm.xml png)
                Userbar.SetSprite("ID_USERBAR_SPR_PETSELECT", _weaponId != 0 ? HudArt.ArmPortrait(_weaponId) : null);
                Userbar.Show("ID_USERBAR_SPR_PETSELECT", _weaponId != 0);
                RefreshSkillIcons(learned);
            }
        }

        int _skillSig;
        /// <summary>QA-32: 이 레벨보다 습득 레벨이 높은 칸은 빈 칸 (TownController.SkillOpenLevel 이 넣음, 넣기 전엔 전부 빈 칸)</summary>
        int _skillOpenLevel;
        int[] _skillLearned;

        /// <summary>
        /// 스킬 칸 열림 레벨 (QA-32). 원작 중국판 exe 0x5aba3e~0x5aba87: 스킬 습득 레벨 > 요괴병기 레벨이면 그 칸을 0 으로 —
        /// 아이콘 없는 빈 칸(어둡게 · 자물쇠 표시 없음). 레벨이 닿으면 바로 아이콘을 채움
        /// </summary>
        public int SkillOpenLevel => _skillOpenLevel;

        public void SetSkillOpenLevel(int level)
        {
            if (level == _skillOpenLevel) return;
            _skillOpenLevel = level;
            if (Loaded) RefreshSkillIcons(_skillLearned);
        }

        void RefreshSkillIcons(int[] learned)
        {
            _skillLearned = learned;
            int[] arr = _weaponId != 0 ? GhostX.Shared.Rules.SkillTreeRules.Effective(ClientData.Data, _weaponId, learned) : null;
            for (int i = 0; i < 8; i++)
            {
                int id = arr != null ? arr[i] : 0;
                if (id != 0 && ClientData.Data.Skills.TryGetValue(id, out var lk) && lk.Level > _skillOpenLevel) id = 0;   // 습득 전 = 빈 칸 (원작)
                Skill.SetSprite($"ID_PETSKILL_SPR_SLOT{i + 1}", id != 0 ? HudArt.SkillIcon(id, false) : null);
                if (_skillDark[i] != null && _skillDark[i].childCount > 0)
                {
                    var dark = id != 0 ? HudArt.SkillIcon(id, true) : null;
                    _skillDark[i][0].style.backgroundImage = dark != null ? new StyleBackground(dark) : new StyleBackground(StyleKeyword.None);
                }
                _skillNames[i] = id != 0 && ClientData.Data.Skills.TryGetValue(id, out var sk) ? sk.Name : null;
                _skillIds[i] = id;   // #45 말풍선 설명
            }
        }

        /// <summary>TownHud.SetSkills 에서 받은 칸 이름 (index 0 = A 기본 공격, 1~8 = Q~V)</summary>
        public void SetSkillNames(IList<(string Key, string Name, int Mp)> skills)
        {
            for (int i = 1; i < skills.Count && i <= 8; i++)
                if (!string.IsNullOrEmpty(skills[i].Name)) _skillNames[i - 1] = skills[i].Name;
        }

        /// <summary>쿨타임 (index 1~8 = Q~V). 어두운 아이콘이 남은 비율만큼 아래에서 위로 덮음 (추정: 원작 coolskill 방식 미확인)</summary>
        public void SetCooldown(int index, float remainFrac)
        {
            int i = index - 1;
            if (i < 0 || i >= 8 || _skillDark[i] == null) return;
            float h = 30f * Mathf.Clamp01(remainFrac);
            int top = i < 4 ? 3 : 46;
            _skillDark[i].style.height = h;
            _skillDark[i].style.top = top + 30f - h;
        }

        public void SetChannelLabel(bool party) => Chat.SetText("ID_CHAT_TXT_OPTION", party ? "[파티채팅]" : "[전체채팅]");

        /// <summary>미니맵 내용 (MAPUI — TownController.MapUi 가 Self · FillMarks 를 연결)</summary>
        public MapUiMinimap MinimapView { get; private set; }

        /// <summary>M 키 = 미니맵 켜고 끄기 (원작 keyinfo M · exe 0x474b32 슬롯 6 토글)</summary>
        public void ToggleMinimap() => SetMinimapVisible(!_minimapOn);

        /// <summary>매 프레임: 미니맵 (맵이 바뀌면 원작 그림 · bbox 다시, 내 위치 · 파티원)</summary>
        public void Tick(Vector3? selfPos)
        {
            if (!Loaded) return;
            MinimapView?.Tick(MapWalkArea.Current, selfPos);
        }

        /// <summary>원작 좌표로 걷는 곳 전체 범위 (게임 좌표 −x·−z)</summary>
        static Rect Bounds(MapWalkArea a)
        {
            if (a == null || a.Rects == null || a.Rects.Count == 0) return new Rect();
            float x0 = float.MaxValue, x1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue;
            foreach (var r in a.Rects)
            {
                x0 = Mathf.Min(x0, -r.X1); x1 = Mathf.Max(x1, -r.X0);
                z0 = Mathf.Min(z0, -r.Z1); z1 = Mathf.Max(z1, -r.Z0);
            }
            return Rect.MinMaxRect(x0, z0, x1, z1);
        }
    }

    static class StyleExt
    {
        public static void Apply(this IStyle s, Action<IStyle> a) => a(s);
    }
}
