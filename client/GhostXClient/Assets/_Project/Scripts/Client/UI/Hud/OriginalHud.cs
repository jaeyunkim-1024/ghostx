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
        readonly VisualElement _dot;
        bool _minimapOn = true, _questOn = true;
        int _mapId = -1, _weaponId = -1;
        Rect _mapBounds;
        float _s = 1f;

        public Action<string> OnNotice;
        public Action OnChatChannelToggle;
        public Action<bool> OnChatFilter;   // true = 파티만 보기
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
            "ID_CHAT_SPR_REVISION", "ID_CHAT_BTN_SHOWGUILD", "ID_CHAT_BTN_SHOWWISP", "ID_CHAT_SPR_OPTIONBOTTOM",
            "ID_CHAT_SPR_OPTIONTOP", "ID_CHAT_BTN_OPTIONWHISPER", "ID_CHAT_BTN_OPTIONALL", "ID_CHAT_BTN_OPTIONPARTY",
            "ID_CHAT_BTN_OPTIONGUILD", "ID_CHAT_SPR_CHARTOGGLE", "ID_CHAT_BTN_MODE", "ID_CHAT_BTN_MIN", "ID_CHAT_BTN_MAX",
        };
        static readonly string[] QuickHide = { "ID_QUICK_SPR_COUNT1", "ID_QUICK_SPR_COUNT2", "ID_QUICK_SPR_COUNT3", "ID_QUICK_SPR_COUNT4" };
        static readonly string[] QuestHide =
        {
            "ID_PROGRESSQUEST_SPR_BG2", "ID_PROGRESSQUEST_BTN_SIZE2", "ID_PROGRESSQUEST_BTN_PARTYMATCHING",
            "ID_PROGRESSQUEST_BTN_CANCELPM", "ID_PROGRESSQUEST_SPR_MSGBACK", "ID_PROGRESSQUEST_TXT_MSG",
        };
        // 이 게임에 없는 기능: PvP·캐시 상점 (사용자 결정: PvP 없음, 캐시 폐기)
        static readonly string[] MenuHide = { "ID_PHONEMENU_BTN_PVP", "ID_PHONEMENU_BTN_CASH" };
        static readonly string[] MinimapHide =
        {
            "ID_PHONEMINIMAP_SPR_MINE", "ID_PHONEMINIMAP_SPR_NPC", "ID_PHONEMINIMAP_SPR_PARTY", "ID_PHONEMINIMAP_SPR_RANGE",
            "ID_PHONEMINIMAP_SPR_EVENT", "ID_PHONEMINIMAP_TXT_NAME", "ID_PHONEMINIMAP_SPR_BOSS", "ID_PHONEMINIMAP_SPR_QST",
            "ID_PHONEMINIMAP_SPR_TRIGGER", "ID_PHONEMINIMAP_SPR_NOMAP", "ID_PHONEMINIMAP_SPR_PVP",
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
            Guide = new OriginalPanel(layer, "guide.xml");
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

            // ---- 채팅: 원작 탭 = 전체보기 / 파티 (길드·귓속말은 이 게임에 없음)
            Chat.SetText("ID_CHAT_TXT_SHOWMODE", "전체보기");
            Chat.SetText("ID_CHAT_TXT_OPTION", "[전체채팅]");
            Chat.OnClick("ID_CHAT_BTN_SHOWALL", () => { Chat.SetText("ID_CHAT_TXT_SHOWMODE", "전체보기"); OnChatFilter?.Invoke(false); });
            Chat.OnClick("ID_CHAT_BTN_SHOWPARTY", () => { Chat.SetText("ID_CHAT_TXT_SHOWMODE", "파티보기"); OnChatFilter?.Invoke(true); });
            Chat.OnClick("ID_CHAT_BTN_OPTION", () => OnChatChannelToggle?.Invoke());
            var log = ChatLog;
            if (log != null) { log.style.fontSize = 12; log.pickingMode = PickingMode.Position; }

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
            var map = Minimap.Get("ID_PHONEMINIMAP_SPR_MAP");
            if (map != null)
            {
                map.style.overflow = Overflow.Hidden;
                _dot = new VisualElement { pickingMode = PickingMode.Ignore };
                _dot.style.position = Position.Absolute;
                _dot.style.width = 7; _dot.style.height = 7;
                _dot.style.backgroundColor = new Color(1f, 0.85f, 0.1f);
                _dot.style.borderTopLeftRadius = 4; _dot.style.borderTopRightRadius = 4; _dot.style.borderBottomLeftRadius = 4; _dot.style.borderBottomRightRadius = 4;
                map.Add(_dot);
            }

            // ---- 메뉴 단추 줄: 원작 순서 정보·퀘스트·미니맵·휴대폰·요괴병기 정보·옵션
            Menu.OnClick("ID_PHONEMENU_BTN_QUEST", () => SetQuestVisible(!_questOn));
            Menu.OnClick("ID_PHONEMENU_BTN_MINIMAP", () => SetMinimapVisible(!_minimapOn));
            Menu.OnClick("ID_PHONEMENU_BTN_INFO", () => { if (OnInfo != null) OnInfo(); else Debug.LogError("[GhostX] 메뉴 정보 단추: 캐릭터 정보 창 연결 없음 (TownController.Bag)"); });
            Menu.OnClick("ID_PHONEMENU_BTN_PHONE", () => { if (OnPhone != null) OnPhone(); else Debug.LogError("[GhostX] 메뉴 휴대폰 단추: 휴대폰 창 연결 없음 (TownController.Social)"); });
            Menu.OnClick("ID_PHONEMENU_BTN_PETINFO", () => { if (OnPetInfo != null) OnPetInfo(); else Debug.LogError("[GhostX] 메뉴 요괴병기 단추: 속성 창 연결 없음 (TownController.WeaponExp)"); });
            // 원작 ID 이름은 OPTION 이지만 단추 그림(Ghost-x_ic2.png 191,115~226,255)은 가방 — 옵션은 ESC 시스템 메뉴(23 문서). 그림대로 가방을 엶
            Menu.OnClick("ID_PHONEMENU_BTN_OPTION", () => { if (OnBag != null) OnBag(); else Debug.LogError("[GhostX] 메뉴 가방 단추: 가방 창 연결 없음 (TownController.Items)"); });

            root.RegisterCallback<GeometryChangedEvent>(_ => Relayout());
            Relayout();
        }

        void Relayout()
        {
            float w = _root.layout.width, h = _root.layout.height;
            if (float.IsNaN(w) || w <= 0 || h <= 0) return;
            // 원작은 화면 해상도와 무관하게 픽셀 고정. 사용자에게 받은 영상(1080p)과 같은 크기가 되게 높이 1080 기준 (추정)
            _s = Mathf.Clamp(h / 1080f, 0.6f, 2f);
            Quest.OverridePt(_minimapOn ? QuestPtWithMinimap : (Vector2?)null);
            foreach (var p in new[] { Minimap, Quest, Menu, Quick, Chat, Skill, Userbar, Guide }) p.Layout(w, h, _s);
        }

        void SetQuestVisible(bool on)
        {
            _questOn = on;
            Quest.Root.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
        }

        /// <summary>
        /// 원작 안내 칸 (info.png 200×85 칸, 왼쪽 열). 행: 0 나간다 · 1 들어간다 · 2 조사한다 · 3 맵선택 · 4 대화한다 (확인: 그림 글자).
        /// 위치 = guide.xml 화면 가운데 + (−99,−42) — 카메라가 캐릭터를 가운데 두므로 캐릭터 머리 왼쪽에 옴 (영상 krgsaUzze2w 0:57 과 일치)
        /// </summary>
        public static int GuideRow(string verb) =>
            verb == "나간다" ? 0 : verb == "들어간다" ? 1 : verb == "조사한다" ? 2 : verb == "맵선택" ? 3 : verb == "대화한다" ? 4 : -1;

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
            Minimap.Root.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            Relayout();
        }

        void ShowSkillTip(int slot, bool on)
        {
            if (_skillTip == null) return;
            var name = _skillNames[slot];
            if (!on || string.IsNullOrEmpty(name)) { _skillTip.style.display = DisplayStyle.None; return; }
            _skillTip.text = name;
            _skillTip.style.left = (slot % 4) * 34;
            _skillTip.style.top = slot < 4 ? -22 : 88;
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

        void RefreshSkillIcons(int[] learned)
        {
            int[] arr = _weaponId != 0 ? GhostX.Shared.Rules.SkillTreeRules.Effective(ClientData.Data, _weaponId, learned) : null;
            for (int i = 0; i < 8; i++)
            {
                int id = arr != null ? arr[i] : 0;
                Skill.SetSprite($"ID_PETSKILL_SPR_SLOT{i + 1}", id != 0 ? HudArt.SkillIcon(id, false) : null);
                if (_skillDark[i] != null && _skillDark[i].childCount > 0)
                {
                    var dark = id != 0 ? HudArt.SkillIcon(id, true) : null;
                    _skillDark[i][0].style.backgroundImage = dark != null ? new StyleBackground(dark) : new StyleBackground(StyleKeyword.None);
                }
                _skillNames[i] = id != 0 && ClientData.Data.Skills.TryGetValue(id, out var sk) ? sk.Name : null;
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

        /// <summary>매 프레임: 맵이 바뀌면 미니맵 그림·이름, 내 위치 점</summary>
        public void Tick(Vector3? selfPos)
        {
            if (!Loaded) return;
            var area = MapWalkArea.Current;
            int mapId = area != null ? area.MapId : 0;
            if (mapId != _mapId)
            {
                _mapId = mapId;
                var pic = HudArt.MinimapPic(mapId, out var name);
                Minimap.SetSprite("ID_PHONEMINIMAP_SPR_MAP", pic);
                if (name == null && ClientData.Data.Maps.TryGetValue(mapId, out var md)) name = md.Name;
                Minimap.SetText("ID_PHONEMINIMAP_TXT_TITLE", name ?? "");
                _mapBounds = Bounds(area);
            }
            if (_dot == null) return;
            if (selfPos == null || _mapBounds.width <= 0 || _mapBounds.height <= 0) { _dot.style.display = DisplayStyle.None; return; }
            _dot.style.display = DisplayStyle.Flex;
            // 원작 그림 = 원작 좌표(x 오른쪽, z 위)로 본 평면도 (추정). 게임 좌표 = 원작 (−x, −z) → u = (−gx − minX)/w, v = 1 − (−gz − minZ)/h
            var p = selfPos.Value;
            float ox = -p.x, oz = -p.z;
            float u = Mathf.Clamp01((ox - _mapBounds.xMin) / _mapBounds.width);
            float v = 1f - Mathf.Clamp01((oz - _mapBounds.yMin) / _mapBounds.height);
            const float W = 250f, H = 120f, M = 6f;
            _dot.style.left = M + u * (W - 2 * M) - 3.5f;
            _dot.style.top = M + v * (H - 2 * M) - 3.5f;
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
