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
    /// 요괴병기 메뉴 합성 탭 (원작 petcombine.xml ID_PARTITION_PETCOMBINE 11100). 근거 01.Rebuild/03.원작_동작_분석/18-요괴병기_메뉴.md
    /// - 위 왼쪽 재료 칸 2개(SOURCE1·2), 위 오른쪽 데리고 다니는 3칸(TAKE — 재료로 못 씀 s_01510), 아래 오른쪽 창고 8칸(BANK — 1~5 / 6~8 두 쪽, PAGEUP·PAGEDOWN)
    /// - 창고 요괴병기를 누르면 빈 재료 칸으로, 재료 칸을 누르면 뺌. 두 칸이 차면 서버에 결과를 물음 (exe 0x590c90 — 안 되면 s_01908)
    /// - 결과 칸: 코드·이름·레벨·타입·공격력·방어율·스킬 8칸 + 3D (PETPIC)
    /// - [합성]: 재료가 없으면 s_00492, 확인 s_00493 → 서버. 결과 = 원작 (exe 0x590720·0x496d10): 0 "요괴병기 합성 성공"(노랑),
    ///   −16 s_01904 (캐릭터 레벨이 결과보다 3 이상 낮음) · −7 s_01905 · 그 밖 "요괴병기 합성 실패, 에러코드 : %d"(빨강) + 상자 "요괴병기 합성 실패!!"
    /// - 조합표 = data/arm_combine.csv (확정 자료, 같은 재료 결과가 여럿이면 무기 90 : 탑승 10 — 사용자 결정)
    /// </summary>
    internal sealed class ArmCombineTab : ArmTab
    {
        static readonly string[] Hidden =
        {
            "ID_PETCOMBINE_SPR_NAMEBLACK", "ID_PETCOMBINE_SPR_BLACK", "ID_PETCOMBINE_SPR_WHITE", "ID_PETCOMBINE_SPR_EMPTY", "ID_PETCOMBINE_SPR_MSOVER",
            "ID_PETCOMBINE_SPR_SPARK1", "ID_PETCOMBINE_SPR_SPARK2", "ID_PETCOMBINE_SPR_LOADING", "ID_PETCOMBINE_BTN_TRANSFORMATION",
            "ID_PETCOMBINE_SPR_EQUIPSEL1", "ID_PETCOMBINE_SPR_EQUIPSEL2", "ID_PETCOMBINE_SPR_EQUIPSEL3",
            // 재료 칸 · 데리고 다니는 칸 자물쇠 그림(yogeBtn 330,71) — 원작은 창을 만들 때 · 칸을 비울 때 숨기고 다시 켜지 않음
            // (중국판 exe 0x794021~0x794032 TAKEBACK · 0x794114~0x794122 SOURCEBACK · 0x793aec 칸 비움, 피드백 N1)
            "ID_PETCOMBINE_SPR_TAKEBACK1", "ID_PETCOMBINE_SPR_TAKEBACK2", "ID_PETCOMBINE_SPR_TAKEBACK3",
            "ID_PETCOMBINE_SPR_SOURCEBACK1", "ID_PETCOMBINE_SPR_SOURCEBACK2",
        };
        static readonly int[] CarrySlot = { BagPlanner.EquipWeapon, BagPlanner.WeaponWait1, BagPlanner.WeaponWait2 };
        const byte Bank = ArmMenuRules.BankContainer;
        /// <summary>창고 쪽: 0 = 칸 1~5, 1 = 칸 6~8 (원작 BANKSLOT6~8 이 1~3 자리에 겹쳐 있음)</summary>
        int _page;
        readonly long[] _src = new long[2];
        int _preview;
        bool _waiting;
        float _waitT;

        readonly UiStage _stage;
        GameObject _pet;
        int _petWeapon;
        float _yesUntil = -1f;

        public override bool Busy => _waiting;

        public ArmCombineTab(ArmMenuPanel host, VisualElement parent) : base(host, parent, "petcombine.xml", Hidden)
        {
            if (!P.Loaded) return;
            for (int i = 1; i <= 2; i++) { int k = i - 1; Pickable($"ID_PETCOMBINE_SPR_EPTSRC{i}", () => ClickSource(k)); }
            for (int i = 1; i <= 3; i++) Pickable($"ID_PETCOMBINE_SPR_EPTTAKE{i}", ClickCarried);
            for (int i = 1; i <= 8; i++) { int k = i - 1; Pickable($"ID_PETCOMBINE_SPR_EPTBANK{i}", () => ClickBank(k)); }
            P.OnClick("ID_PETCOMBINE_BTN_PAGEUP", () => { GxAudio.Play("ui_btn_01"); _page = 0; Refresh(); });
            P.OnClick("ID_PETCOMBINE_BTN_PAGEDOWN", () => { GxAudio.Play("ui_btn_01"); _page = 1; Refresh(); });
            P.OnClick("ID_PETCOMBINE_BTN_COMBINE", () => { GxAudio.Play("ui_btn_01"); PressCombine(); });
            P.OnClick("ID_PETCOMBINE_BTN_BACK", () => { GxAudio.Play("ui_btn_01"); Host.Close(); });

            var pic = P.Get("ID_PETCOMBINE_SPR_PETPIC");
            _stage = new UiStage("요괴병기 합성", new Vector2(169, 138), Host.Toon, 1.6f);
            if (pic != null) _stage.Bind(pic); else Debug.LogError("[GhostX] 합성 창 3D 칸(ID_PETCOMBINE_SPR_PETPIC) 없음");
            _stage.Active = false;
        }

        void Pickable(string id, System.Action a)
        {
            var e = P.Get(id);
            if (e == null) { Debug.LogError($"[GhostX] 합성 창 요소 없음: {id}"); return; }
            e.pickingMode = PickingMode.Position;
            e.RegisterCallback<PointerDownEvent>(ev => { if (ev.button != 0 || _waiting) return; ev.StopPropagation(); a(); });
        }

        public override void Show() { _src[0] = _src[1] = 0; _preview = 0; _page = 0; base.Show(); _stage.Active = true; }
        public override void Hide() { base.Hide(); _stage.Active = false; }

        ItemSlotInfo Item(long uid) => uid != 0 && S != null && S.Items.TryGetValue(uid, out var it) ? it : null;

        public override void Refresh()
        {
            if (!P.Loaded || S == null) return;
            // 재료 칸이 사라졌으면(합성됨 등) 비움
            for (int i = 0; i < 2; i++) if (_src[i] != 0 && (Item(_src[i]) == null || Item(_src[i]).Container != Bank)) { _src[i] = 0; _preview = 0; }
            for (int i = 0; i < 2; i++)
                Card($"ID_PETCOMBINE_SPR_SOURCESLOT{i + 1}", $"ID_PETCOMBINE_TXT_SOURCELV{i + 1}", $"ID_PETCOMBINE_TXT_SOURCENAME{i + 1}", Item(_src[i]));
            for (int i = 0; i < 3; i++)
                Card($"ID_PETCOMBINE_SPR_TAKESLOT{i + 1}", $"ID_PETCOMBINE_TXT_TAKELV{i + 1}", $"ID_PETCOMBINE_TXT_TAKENAME{i + 1}", At(1, CarrySlot[i]));
            int open = Host.InfoReady ? Host.BankSlots : 0;
            for (int k = 0; k < 8; k++)
            {
                bool onPage = _page == 0 ? k < 5 : k >= 5;
                var it = At(Bank, k);
                bool used = it != null && _src.Contains(it.ItemUid);
                P.Show($"ID_PETCOMBINE_SPR_EPTBANK{k + 1}", onPage);
                Card($"ID_PETCOMBINE_SPR_BANKSLOT{k + 1}", $"ID_PETCOMBINE_TXT_BANKLV{k + 1}", $"ID_PETCOMBINE_TXT_BANKNAME{k + 1}", onPage && !used ? it : null);
                // 잠긴 칸 = 어둡게(LOCKBANK) + 자물쇠(BANKBACK, yogeBtn 330,71). 열린 칸 · 요괴병기가 든 칸엔 둘 다 없음 (관리 창과 같은 규칙, 피드백 N1)
                bool locked = onPage && k >= open && it == null;
                P.Show($"ID_PETCOMBINE_SPR_BANKBACK{k + 1}", locked);
                P.Show($"ID_PETCOMBINE_SPR_LOCKBANK{k + 1}", locked);
            }
            // 1쪽 = 카드 5장 (TRYOCHA06~08 + PAGESLOT1·2), 2쪽 = 3장
            P.Show("ID_PETCOMBINE_SPR_PAGESLOT1", _page == 0);
            P.Show("ID_PETCOMBINE_SPR_PAGESLOT2", _page == 0);
            ShowResult(_preview);
        }

        void Card(string pic, string lv, string name, ItemSlotInfo it)
        {
            P.Show(pic, it != null);
            if (it != null) P.SetSprite(pic, HudArt.ArmPortrait(it.ItemId));
            P.SetText(lv, it != null ? $"LV.{ArmText.Level(it)}" : "");
            P.SetText(name, it != null ? ArmText.Name(it) : "");
        }

        /// <summary>결과 칸 (결과 요괴병기는 원작 기본 레벨 = list_arm level 로 시작)</summary>
        void ShowResult(int w)
        {
            int lv = w != 0 && ClientData.Data.WeaponLevels.TryGetValue(w, out var wl) ? wl.BaseLevel : 1;
            P.SetText("ID_PETCOMBINE_TXT_RSLTCODE", w != 0 ? ArmText.Code(w) : "");
            P.SetText("ID_PETCOMBINE_TXT_RSLTNAME", w != 0 ? ClientData.WeaponName(w) : "");
            P.SetText("ID_PETCOMBINE_TXT_RSLTLEVEL", w != 0 ? lv.ToString() : "");
            P.SetText("ID_PETCOMBINE_TXT_RSLTATTR", w != 0 ? ArmText.Kind(w) : "");
            P.SetText("ID_PETCOMBINE_TXT_RSLTATK", w != 0 ? ArmText.Atk(w, lv).ToString() : "");
            P.SetText("ID_PETCOMBINE_TXT_RSLTDEF", w != 0 ? ArmText.Def(w).ToString() : "");
            P.SetText("ID_PETCOMBINE_TXT_RSLTMAGICATK", "");
            P.SetText("ID_PETCOMBINE_TXT_RSLTMAGICDEF", "");
            if (w != 0) ArmText.Skills(P, "ID_PETCOMBINE_SPR_SKILL", w, lv);
            else for (int i = 1; i <= 8; i++) P.Show($"ID_PETCOMBINE_SPR_SKILL{i}", false);
            if (w != _petWeapon)
            {
                if (_pet != null) { _stage.Remove(_pet); _pet = null; }
                _petWeapon = w;
                if (w != 0) { _pet = ArmPet.Spawn(_stage, Host.Weapons, w, 0.5f, 1.2f, 1.6f, 0.15f); ArmPet.Play(_pet, Host.Weapons, w, "XA_STAND", WrapMode.Loop); }
            }
        }

        // ------------------------------------------------------------------ 칸 누르기

        void ClickSource(int i)
        {
            if (_src[i] == 0) return;
            GxAudio.Play("ui_btn_01");
            _src[i] = 0; _preview = 0;
            Refresh();
        }

        void ClickCarried() => Host.Msg.Ok("창고에 있는 요괴병기끼리만\n합성이 가능합니다.\n먼저 창고로 옮겨주세요.");   // s_01510

        void ClickBank(int k)
        {
            var it = At(Bank, k);   // 칸 번호 그대로 (쪽은 보이는 칸만 다름)
            if (it == null) return;
            if (_src.Contains(it.ItemUid)) { Host.Msg.Ok("합성슬롯에 올라가있는\n요괴병기는 옮길 수 없습니다."); return; }   // s_01508
            int free = _src[0] == 0 ? 0 : _src[1] == 0 ? 1 : -1;
            if (free < 0) { Host.Msg.Ok("합성슬롯에 올라가있는\n요괴병기와 바꿀 수 없습니다."); return; }                    // s_01509
            GxAudio.Play("ui_btn_01");
            _src[free] = it.ItemUid;
            _preview = 0;
            Refresh();
            if (_src[0] != 0 && _src[1] != 0)
                Host.Send?.Invoke(new C2S_ArmCombinePreview { NpcId = Host.NpcId, UidA = _src[0], UidB = _src[1] });
        }

        public void OnPreview(S2C_ArmCombinePreview pv)
        {
            if (!Shown || pv.UidA != _src[0] || pv.UidB != _src[1]) return;
            _preview = pv.ResultItemId;
            if (_preview == 0) Host.Msg.Ok("합성이 불가능한 요괴병기를\n선택하셨습니다.");   // s_01908
            Refresh();
        }

        void PressCombine()
        {
            if (_waiting) return;
            if (_src[0] == 0 || _src[1] == 0) { Host.Msg.Ok("합성할 요괴병기를 슬롯에 올려주세요."); return; }   // s_00492
            if (_preview == 0) { Host.Msg.Ok("합성이 불가능한 요괴병기를\n선택하셨습니다."); return; }          // s_01908
            int lv = ClientData.Data.WeaponLevels.TryGetValue(_preview, out var wl) ? wl.BaseLevel : 1;
            if (!ArmMenuRules.CanCombine(S.Level, lv)) { Host.Msg.Ok("케릭터의 레벨이 요괴병기 보다\n3레벨 이상 낮으면 합성이 불가능합니다."); return; }   // s_01904
            long a = _src[0], b = _src[1];
            Host.Msg.YesNo("요괴병기를 합성하실 경우,\n기존의 두 요괴병기는 완전히 소멸되고,\n다시 번복할 수 없습니다.\n합성을 계속하시겠습니까?", () =>   // s_00493
            {
                Debug.Log($"[GhostX] 요괴병기 합성 요청: {a} + {b}");
                _waiting = true; _waitT = 0f;
                P.Show("ID_PETCOMBINE_SPR_LOADING", true);
                Host.Send?.Invoke(new C2S_ArmCombine { NpcId = Host.NpcId, UidA = a, UidB = b });
            });
        }

        public override void OnResult(S2C_ArmResult r)
        {
            if (r.Action != ArmAction.Combine) { base.OnResult(r); return; }
            _waiting = false;
            P.Show("ID_PETCOMBINE_SPR_LOADING", false);
            P.Show("ID_PETCOMBINE_SPR_SPARK1", false); P.Show("ID_PETCOMBINE_SPR_SPARK2", false);
            if (r.Code == ArmCode.Ok)
            {
                Host.OnSystem?.Invoke("요괴병기 합성 성공", new Color(1f, 1f, 0f));   // s_01608 노랑 0xffffff00 (exe 0x496efe)
                GxAudio.Play("ui_gx_1");   // 결과 소리 = 연성 결과와 같음 (추정)
                _src[0] = _src[1] = 0;
                _preview = r.WeaponItemId;
                Refresh();
                if (_pet != null)
                {
                    _yesUntil = Time.time + ArmPet.Play(_pet, Host.Weapons, _petWeapon, "XA_YES", WrapMode.Once);
                    _stage.PlayFx("eff_comp_02", _pet, new Vector3(0f, 0.6f, 0f));   // 연성 결과와 같은 원작 이펙트 (합성 이펙트 이름 미확인 — 추정)
                }
                return;
            }
            if (r.Code == ArmCode.Level) { Host.Msg.Ok("케릭터의 레벨이 요괴병기 보다\n3레벨 이상 낮으면 합성이 불가능합니다."); return; }   // −16 s_01904
            if (r.Code == ArmCode.Equipped) { Host.OnSystem?.Invoke("현재착용하고 있는 요괴병기 입니다.", Color.red); return; }               // −7 s_01905 빨강
            if (r.Code == ArmCode.BadPair || r.Code == ArmCode.NotInBank || r.Code == ArmCode.BankFull) { Host.Msg.Ok(ArmMenuPanel.CodeText(r.Code)); return; }
            Host.OnSystem?.Invoke($"요괴병기 합성 실패, 에러코드 : {(int)r.Code}", Color.red);   // s_01606
            Host.Msg.Ok("요괴병기 합성 실패!!");                                                 // s_01607
        }

        public override void Tick(float dt)
        {
            if (_waiting)
            {
                // 기다리는 동안 원작 SPARK 그림 깜빡임 (SPARK1·2 · LOADING — 시간 규칙은 미확인, 0.15초 번갈아 — 추정)
                _waitT += dt;
                bool on = ((int)(_waitT / 0.15f) & 1) == 0;
                P.Show("ID_PETCOMBINE_SPR_SPARK1", on);
                P.Show("ID_PETCOMBINE_SPR_SPARK2", !on);
            }
            if (_pet != null && _yesUntil > 0f && Time.time >= _yesUntil)
            {
                _yesUntil = -1f;
                ArmPet.Play(_pet, Host.Weapons, _petWeapon, "XA_STAND", WrapMode.Loop);
            }
        }
    }
}
