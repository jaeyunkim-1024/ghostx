using System.Collections.Generic;
using System.Linq;
using GhostX.Client.Audio;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// 요괴병기 메뉴 관리 탭 (원작 petbank.xml ID_PARTITION_PETBANK 8500). 근거 01.Rebuild/03.원작_동작_분석/18-요괴병기_메뉴.md
    /// - 왼쪽 위 3칸 = 데리고 다니는 요괴병기 (EQUIPED1~3 = 장비 칸 0 활성 · 3 · 4 대기), 오른쪽 8칸 = 요괴병기 창고 (BANK1~8, 열린 칸 밖만 LOCKBANK 어둡게 + BANKSLOT 자물쇠 — 데리고 다니는 칸 자물쇠 TAKESLOT 은 늘 숨김)
    /// - 칸을 끌어 다른 칸에 놓으면 옮기기/맞바꾸기 (원작 결과 0x58fdb0·0x590100·0x5902f0, 성공 소리 ui_eft_10). 두 번 클릭 = 창고 ↔ 빈 데리고 다니는 칸 (추정)
    /// - 고른 요괴병기: 3D(PETPIC, UI 3D 무대) · 코드 · 이름 · 레벨 · 타입 · 공격력 · 방어율 · 스킬 8칸
    /// - [환원] = 창고의 요괴병기를 요계로 돌려보내고 요혼 보상 (s_00474 확인 → rebatemsg.xml "요혼 보상"), [이름변경] = pet_name.xml, [나가기]
    /// - 원작 [변환](TRANSFORMATION) 단추는 기능을 확인하지 못해 숨김 (연성 창과 같음). 요력공격·요력방어 칸은 리메이크에 그 능력치가 없어 비움.
    /// </summary>
    internal sealed class ArmBankTab : ArmTab
    {
        static readonly string[] Hidden =
        {
            "ID_PETBANK_SPR_EMPTY", "ID_PETBANK_SPR_MSOVER", "ID_PETBANK_SPR_MSCLK", "ID_PETBANK_SPR_CANBE", "ID_PETBANK_BTN_TRANSFORMATION",
            "ID_PETBANK_SPR_EQUIPSEL1", "ID_PETBANK_SPR_EQUIPSEL2", "ID_PETBANK_SPR_EQUIPSEL3",
            // 데리고 다니는 칸 자물쇠 그림(yogeBtn 331,71) — 원작은 창을 만들 때 숨기고 다시 켜지 않음 (중국판 exe 0x78ad6d~0x78ad87, 피드백 N1)
            "ID_PETBANK_SPR_TAKESLOT1", "ID_PETBANK_SPR_TAKESLOT2", "ID_PETBANK_SPR_TAKESLOT3",
        };
        static readonly int[] CarrySlot = { BagPlanner.EquipWeapon, BagPlanner.WeaponWait1, BagPlanner.WeaponWait2 };
        const byte Bank = ArmMenuRules.BankContainer;

        // 원작 문구
        const string MsgPick = "환원할 요괴병기를 선택해주세요.";                    // s_00477
        const string MsgBankOnly = "창고에 있는 요괴병기만\n환원 가능합니다.";        // s_00478
        const string MsgAskRelease = "요괴병기를 고향인 요계로 돌려보내다니\n벌써 이곳에서의 전투에 지친건가요?\n아니면, 설마 요괴병기가 필요없어졌다고 버리시려는 것은...\n어떤 결정이던, 바로 당신과 그의 인연의 마지막을 결정하시는 일입니다.\n신중하게 결정하세요. 정말로 요괴병기를 요계로 돌려보내실 건가요?";   // s_00474

        struct Card { public byte Container; public short Slot; public RectInt Hit; }
        readonly List<Card> _cards = new List<Card>();
        readonly List<VisualElement> _bankSel = new List<VisualElement>();
        (byte C, short S)? _sel;

        // 끌기
        int _downCard = -1, _pointer = -1;
        Vector2 _downPos;
        bool _dragging;
        readonly VisualElement _ghost;

        // 3D
        readonly UiStage _stage;
        GameObject _pet;
        int _petWeapon;

        // 작은 창
        readonly OriginalPanel _name, _rebate;

        public ArmBankTab(ArmMenuPanel host, VisualElement parent) : base(host, parent, "petbank.xml", Hidden)
        {
            if (!P.Loaded) return;
            for (int i = 0; i < 3; i++) _cards.Add(new Card { Container = 1, Slot = (short)CarrySlot[i], Hit = RectOf($"ID_PETBANK_SPR_EQUIPEDBACK{i + 1}") });
            for (int k = 0; k < ArmMenuRules.BankSlotsMax; k++)
            {
                _cards.Add(new Card { Container = Bank, Slot = (short)k, Hit = RectOf($"ID_PETBANK_SPR_BANKBACK{k + 1}") });
                _bankSel.Add(Frame(RectOf($"ID_PETBANK_SPR_BANKSLOT{k + 1}")));
            }
            // 칸 바탕(그림 없는 원작 BACK 칸)을 누를 수 있게 — 누름은 창 뿌리(P.Root)로 올라와 처리
            for (int i = 1; i <= 3; i++) { var b = P.Get($"ID_PETBANK_SPR_EQUIPEDBACK{i}"); if (b != null) b.pickingMode = PickingMode.Position; }
            for (int k = 1; k <= ArmMenuRules.BankSlotsMax; k++) { var b = P.Get($"ID_PETBANK_SPR_BANKBACK{k}"); if (b != null) b.pickingMode = PickingMode.Position; }
            _ghost = new VisualElement { pickingMode = PickingMode.Ignore };
            _ghost.style.position = Position.Absolute; _ghost.style.width = 56; _ghost.style.height = 56; _ghost.style.opacity = 0.85f;
            _ghost.style.display = DisplayStyle.None;
            P.Root.Add(_ghost);

            P.Root.RegisterCallback<PointerDownEvent>(OnDown);
            P.Root.RegisterCallback<PointerMoveEvent>(OnMove);
            P.Root.RegisterCallback<PointerUpEvent>(OnUp);

            P.OnClick("ID_PETBANK_BTN_BACK", () => { GxAudio.Play("ui_btn_01"); Host.Close(); });
            P.OnClick("ID_PETBANK_BTN_RETURN", () => { GxAudio.Play("ui_btn_01"); PressRelease(); });
            P.OnClick("ID_PETBANK_BTN_CHANGENAME", () => { GxAudio.Play("ui_btn_01"); OpenName(); });

            var pic = P.Get("ID_PETBANK_SPR_PETPIC");
            _stage = new UiStage("요괴병기 관리", new Vector2(169, 138), Host.Toon, 1.6f);
            if (pic != null) _stage.Bind(pic); else Debug.LogError("[GhostX] 관리 창 3D 칸(ID_PETBANK_SPR_PETPIC) 없음");
            _stage.Active = false;

            // 이름 변경 창 (pet_name.xml — 가운데, 영문14자·한글7자)
            _name = new OriginalPanel(P.Root, "pet_name.xml");
            _name.Root.style.display = DisplayStyle.None;
            if (_name.Loaded)
            {
                _name.Root.pickingMode = PickingMode.Position;
                _name.Root.style.left = 512 - 138; _name.Root.style.top = 384 - 150;   // 원작 기준점 가운데 + ptterm(−126, −168) 근처 — 창 좌표 안 가운데 (추정)
                _name.OnClick("ID_PETNAME_BTN_OK", PressNameOk);
            }
            else Debug.LogError("[GhostX] 원작 요괴병기 이름 창(pet_name.xml) 없음 → python -I tools/ui/import_hud_assets.py");
            // 요혼 보상 창 (rebatemsg.xml "요혼 보상" u_00373)
            _rebate = new OriginalPanel(P.Root, "rebatemsg.xml");
            _rebate.Root.style.display = DisplayStyle.None;
            if (_rebate.Loaded)
            {
                _rebate.Root.pickingMode = PickingMode.Position;
                _rebate.Root.style.left = 512 - 134; _rebate.Root.style.top = 384 - 80;
                _rebate.Show("ID_REBATEMSG_SPR_EMPTY", false);
                _rebate.SetText("ID_REBATEMSG_TXT_TITLE", "요혼 보상");
                foreach (var t in new[] { "ID_REBATEMSG_TXT_REBATE1", "ID_REBATEMSG_TXT_REBATE2", "ID_REBATEMSG_TXT_REBATE3" })
                { var l = _rebate.Get<Label>(t); if (l != null) { l.style.whiteSpace = WhiteSpace.Normal; l.style.unityTextAlign = TextAnchor.UpperCenter; } }
                _rebate.OnClick("ID_REBATEMSG_BTN_REBATEOK", () => { GxAudio.Play("ui_btn_01"); _rebate.Root.style.display = DisplayStyle.None; });
            }
            else Debug.LogError("[GhostX] 원작 요혼 보상 창(rebatemsg.xml) 없음 → python -I tools/ui/import_hud_assets.py");
        }

        public override void Show() { base.Show(); _stage.Active = true; }

        public override void Hide()
        {
            base.Hide();
            _stage.Active = false;
            if (_name.Loaded) _name.Root.style.display = DisplayStyle.None;
            if (_rebate.Loaded) _rebate.Root.style.display = DisplayStyle.None;
            EndDrag();
        }

        public override bool Escape()
        {
            if (_name.Loaded && _name.Root.style.display == DisplayStyle.Flex) { _name.Root.style.display = DisplayStyle.None; return true; }
            if (_rebate.Loaded && _rebate.Root.style.display == DisplayStyle.Flex) { _rebate.Root.style.display = DisplayStyle.None; return true; }
            return false;
        }

        ItemSlotInfo Of(Card c) => At(c.Container, c.Slot);
        ItemSlotInfo Selected => _sel.HasValue ? At(_sel.Value.C, _sel.Value.S) : null;

        public override void Refresh()
        {
            if (!P.Loaded || S == null) return;
            for (int i = 0; i < 3; i++)
            {
                var it = At(1, CarrySlot[i]);
                Slot($"ID_PETBANK_SPR_EQUIPEDPIC{i + 1}", $"ID_PETBANK_TXT_EQUIPEDLV{i + 1}", $"ID_PETBANK_TXT_EQUIPEDNAME{i + 1}", it);
                P.Show($"ID_PETBANK_SPR_EQUIPSEL{i + 1}", _sel.HasValue && _sel.Value.C == 1 && _sel.Value.S == CarrySlot[i] && it != null);
            }
            int open = Host.InfoReady ? Host.BankSlots : 0;
            for (int k = 0; k < ArmMenuRules.BankSlotsMax; k++)
            {
                var it = At(Bank, k);
                Slot($"ID_PETBANK_SPR_BANKPIC{k + 1}", $"ID_PETBANK_TXT_BANKLV{k + 1}", $"ID_PETBANK_TXT_BANKNAME{k + 1}", it);
                // 잠긴 칸 = 어둡게(LOCKBANK) + 자물쇠(BANKSLOT, yogeBtn 331,71). 열린 칸 · 요괴병기가 든 칸엔 둘 다 없음 (원작 열린 칸 수 비교 — 중국판 exe 0x78c826~0x78c8ca, 피드백 N1)
                // 처음 2칸, 제노바 [요괴병기창고] 로 5칸까지 · 6~8 = 원작 캐시 아이템
                bool locked = k >= open && it == null;
                P.Show($"ID_PETBANK_SPR_LOCKBANK{k + 1}", locked);
                P.Show($"ID_PETBANK_SPR_BANKSLOT{k + 1}", locked);
                _bankSel[k].style.display = _sel.HasValue && _sel.Value.C == Bank && _sel.Value.S == k && it != null ? DisplayStyle.Flex : DisplayStyle.None;
            }
            ShowDetail(Selected);
        }

        void Slot(string pic, string lv, string name, ItemSlotInfo it)
        {
            P.Show(pic, it != null);
            if (it != null) P.SetSprite(pic, HudArt.ArmPortrait(it.ItemId));   // 초상은 에셋 표(ArmAssets)를 거침
            P.SetText(lv, it != null ? $"LV.{ArmText.Level(it)}" : "");
            P.SetText(name, it != null ? ArmText.Name(it) : "");
        }

        void ShowDetail(ItemSlotInfo it)
        {
            int w = it?.ItemId ?? 0, lv = ArmText.Level(it);
            P.SetText("ID_PETBANK_TXT_CODE", w != 0 ? ArmText.Code(w) : "");
            P.SetText("ID_PETBANK_TXT_NAME", it != null ? ArmText.Name(it) : "");
            P.SetText("ID_PETBANK_TXT_LV", w != 0 ? lv.ToString() : "");
            P.SetText("ID_PETBANK_TXT_ATTR", w != 0 ? ArmText.Kind(w) : "");
            P.SetText("ID_PETBANK_TXT_ATK", w != 0 ? ArmText.Atk(w, lv).ToString() : "");
            P.SetText("ID_PETBANK_TXT_DEF", w != 0 ? ArmText.Def(w).ToString() : "");
            P.SetText("ID_PETBANK_TXT_MAGICATK", "");
            P.SetText("ID_PETBANK_TXT_MAGICDEF", "");
            if (w != 0) ArmText.Skills(P, "ID_PETBANK_SPR_SKILL", w, lv);
            else for (int i = 1; i <= 8; i++) P.Show($"ID_PETBANK_SPR_SKILL{i}", false);
            if (w != _petWeapon)
            {
                if (_pet != null) { _stage.Remove(_pet); _pet = null; }
                _petWeapon = w;
                if (w != 0)
                {
                    _pet = ArmPet.Spawn(_stage, Host.Weapons, w, 0.5f, 1.2f, 1.6f, 0.15f);
                    ArmPet.Play(_pet, Host.Weapons, w, "XA_STAND", WrapMode.Loop);
                }
            }
        }

        // ------------------------------------------------------------------ 끌어 옮기기

        int CardAt(Vector2 local)
        {
            for (int i = 0; i < _cards.Count; i++)
            {
                var r = _cards[i].Hit;
                if (local.x >= r.x && local.x < r.xMax && local.y >= r.y && local.y < r.yMax) return i;
            }
            return -1;
        }

        void OnDown(PointerDownEvent e)
        {
            if (e.button != 0 || Host.Msg.IsOpen || NameOpen || RebateOpen) return;
            var local = Local(e.position);
            int c = CardAt(local);
            if (c < 0) return;
            var it = Of(_cards[c]);
            if (e.clickCount >= 2 && it != null) { QuickMove(_cards[c], it); return; }
            _downCard = c; _downPos = local; _dragging = false; _pointer = e.pointerId;
            P.Root.CapturePointer(e.pointerId);
        }

        void OnMove(PointerMoveEvent e)
        {
            if (_downCard < 0 || e.pointerId != _pointer) return;
            var local = Local(e.position);
            var it = Of(_cards[_downCard]);
            if (!_dragging && it != null && (local - _downPos).sqrMagnitude > 36f)
            {
                _dragging = true;
                _ghost.style.backgroundImage = new StyleBackground(HudArt.ArmPortrait(it.ItemId));
                _ghost.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
                _ghost.style.display = DisplayStyle.Flex;
                _ghost.BringToFront();
            }
            if (_dragging) { _ghost.style.left = local.x - 28; _ghost.style.top = local.y - 28; }
        }

        void OnUp(PointerUpEvent e)
        {
            if (_downCard < 0 || e.pointerId != _pointer) return;
            var from = _cards[_downCard];
            bool dragged = _dragging;
            EndDrag();
            var it = Of(from);
            if (!dragged)
            {
                // 고르기 (원작 고른 칸 표시 EQUIPSEL)
                _sel = it != null ? (from.Container, from.Slot) : ((byte, short)?)null;
                if (it != null) GxAudio.Play("ui_btn_01");
                Refresh();
                return;
            }
            int to = CardAt(Local(e.position));
            if (to < 0 || it == null) return;
            var dst = _cards[to];
            if (dst.Container == from.Container && dst.Slot == from.Slot) return;
            RequestMove(it, dst.Container, dst.Slot);
        }

        void EndDrag()
        {
            if (_pointer >= 0 && P.Root.HasPointerCapture(_pointer)) P.Root.ReleasePointer(_pointer);
            _downCard = -1; _pointer = -1; _dragging = false;
            _ghost.style.display = DisplayStyle.None;
        }

        /// <summary>두 번 클릭: 창고 → 빈 데리고 다니는 칸 (원작 회수 — 다 차 있으면 s_01922), 대기 칸 → 창고 빈 칸 (추정)</summary>
        void QuickMove(Card c, ItemSlotInfo it)
        {
            if (c.Container == Bank) RequestMove(it, 1, -1);
            else RequestMove(it, Bank, -1);
        }

        void RequestMove(ItemSlotInfo it, byte toC, short toS)
        {
            // 클라에서 먼저 막는 것 (서버도 같은 검사): 활성 요괴병기 · 잠긴 칸
            if (it.Container == 1 && it.Slot == BagPlanner.EquipWeapon) { Host.Msg.Ok(ArmMenuPanel.CodeText(ArmCode.Equipped)); return; }
            if (toC == Bank && toS >= 0 && toS >= Host.BankSlots) { Host.Msg.Ok(ArmMenuPanel.CodeText(ArmCode.Locked)); return; }
            Debug.Log($"[GhostX] 요괴병기 옮기기 요청: {ArmText.Name(it)} {it.Container}:{it.Slot} → {toC}:{toS}");
            Host.Send?.Invoke(new C2S_ArmMove { NpcId = Host.NpcId, ItemUid = it.ItemUid, ToContainer = toC, ToSlot = toS });
        }

        // ------------------------------------------------------------------ 환원·이름

        void PressRelease()
        {
            var it = Selected;
            if (it == null) { Host.Msg.Ok(MsgPick); return; }
            if (it.Container != Bank) { Host.Msg.Ok(MsgBankOnly); return; }
            int total = S.Items.Values.Count(i => ClientData.Data.Items.TryGetValue(i.ItemId, out var d) && d.Type == GhostX.Shared.Data.ItemType.Weapon);
            if (total < 2) { Host.Msg.Ok(ArmMenuPanel.CodeText(ArmCode.OnlyOne)); return; }
            long uid = it.ItemUid;
            Host.Msg.YesNo(MsgAskRelease, () => Host.Send?.Invoke(new C2S_ArmRelease { NpcId = Host.NpcId, ItemUid = uid }));
        }

        bool NameOpen => _name.Loaded && _name.Root.style.display == DisplayStyle.Flex;
        bool RebateOpen => _rebate.Loaded && _rebate.Root.style.display == DisplayStyle.Flex;
        long _nameUid;

        void OpenName()
        {
            var it = Selected;
            if (it == null || !_name.Loaded) return;   // 고른 요괴병기가 없으면 아무 일 없음 (원작 미확인 — 추정)
            _nameUid = it.ItemUid;
            int lv = ArmText.Level(it);
            _name.SetText("ID_PETNAME_TXT_CODE", $"{ArmText.Code(it.ItemId)} {ClientData.WeaponName(it.ItemId)}");
            SetHistory(_name, "ID_PETNAME_HIS_INFO1", "타입\n레벨\n공격력\n방어율");
            SetHistory(_name, "ID_PETNAME_HIS_INFO2", $"{ArmText.Kind(it.ItemId)}\n{lv}\n{ArmText.Atk(it.ItemId, lv)}\n{ArmText.Def(it.ItemId)}");
            var tf = _name.Get<TextField>("ID_PETNAME_EDT_NAME");
            if (tf != null) { tf.maxLength = 14; tf.value = it.ArmName ?? ""; tf.Focus(); }
            _name.Root.style.display = DisplayStyle.Flex;
            _name.Root.BringToFront();
        }

        void PressNameOk()
        {
            GxAudio.Play("ui_btn_01");
            var name = (_name.Get<TextField>("ID_PETNAME_EDT_NAME")?.value ?? "").Trim();
            var check = ArmMenuRules.CheckName(name);
            if (check != ArmMenuRules.NameCheck.Ok) { Host.Msg.Ok(ArmMenuRules.NameText(check)); return; }
            _name.Root.style.display = DisplayStyle.None;
            Host.Send?.Invoke(new C2S_ArmRename { NpcId = Host.NpcId, ItemUid = _nameUid, Name = name });
        }

        static void SetHistory(OriginalPanel p, string id, string text)
        {
            var sv = p.Get<ScrollView>(id);
            if (sv == null) return;
            sv.Clear();
            var l = new Label(text) { pickingMode = PickingMode.Ignore };
            l.style.whiteSpace = WhiteSpace.Normal; l.style.fontSize = 13; l.style.color = Color.white;
            sv.Add(l);
        }

        public override void OnResult(S2C_ArmResult r)
        {
            switch (r.Action)
            {
                case ArmAction.Move:
                    if (r.Code == ArmCode.Ok)
                    {
                        GxAudio.Play("ui_eft_10");   // 원작 옮기기 성공 (exe 0x5902c8·0x590386·0x58fe71)
                        // 옮긴 요괴병기를 계속 고른 상태로
                        if (S.Items.TryGetValue(r.ItemUid, out var it)) _sel = (it.Container, it.Slot);
                        Refresh();
                    }
                    else if (r.Code == ArmCode.Level) Host.Msg.Ok("사용자 레벨이 낮아서 요괴병기를 사용할 수 없습니다.");   // s_01898
                    else Host.Msg.Ok(r.Code == ArmCode.BadRequest || r.Code == ArmCode.NotFound ? "요괴병기를 옮기실 수 없습니다." : ArmMenuPanel.CodeText(r.Code));   // s_01899
                    return;
                case ArmAction.Release:
                    if (r.Code == ArmCode.Ok)
                    {
                        _sel = null;
                        Refresh();
                        ShowRebate(r.Soul100, r.Soul10, r.Soul1);
                    }
                    else if (r.Code == ArmCode.NotInBank) Host.Msg.Ok(MsgBankOnly);
                    else base.OnResult(r);
                    return;
                case ArmAction.Rename:
                    if (r.Code == ArmCode.Ok) { Host.OnSystem?.Invoke("요괴병기 작명 성공", Color.white); Refresh(); }   // s_01909
                    else if (r.Code == ArmCode.BadName) Host.Msg.Ok("잘못된 이름입니다.");                             // s_00487
                    else Host.OnSystem?.Invoke($"요괴병기 작명 실패, 에러코드 : {(int)r.Code}", Color.red);            // s_01910
                    return;
            }
            base.OnResult(r);
        }

        /// <summary>원작 요혼 보상 창: 칸 순서 100% · 10% · 1%, 글 "%s%d개 획득" (s_00488~00491, exe 0x78c9ad~0x78cb72)</summary>
        void ShowRebate(int p100, int p10, int p1)
        {
            if (!_rebate.Loaded) { Host.OnSystem?.Invoke($"요혼 100% {p100}개 · 10% {p10}개 · 1% {p1}개 획득", Color.white); return; }
            _rebate.SetText("ID_REBATEMSG_TXT_REBATE1", $"요혼 100%\n{p100}개 획득");
            _rebate.SetText("ID_REBATEMSG_TXT_REBATE2", $"요혼 10%\n{p10}개 획득");
            _rebate.SetText("ID_REBATEMSG_TXT_REBATE3", $"요혼 1%\n{p1}개 획득");
            _rebate.Root.style.display = DisplayStyle.Flex;
            _rebate.Root.BringToFront();
        }
    }
}
