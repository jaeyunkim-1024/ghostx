using System;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// 요괴병기 속성 창 (원작 phone_petinfo.xml — keyinfo G "Nanobot Attribute", 휴대폰 메뉴 PETINFO).
    /// 근거 01.Rebuild/03.원작_동작_분석/16-요괴병기_경험치_레벨.md §화면
    ///  - 탭 Slot1·Slot2·Slot3 = 데리고 있는 3칸 (활성·대기1·대기2)
    ///  - 코드 · 이름 · 타입 · LV · NEXT(다음 레벨까지 남은 경험치, 52 이상 "-" — exe 0x6fc2f2, 최고 레벨은 59) · 공격력 · 방어율
    ///  - 스킬 8칸: 아이콘 · 이름 · 개방 레벨 "LV n" (스킬 습득 레벨 ≤ 요괴병기 레벨이면 쓸 수 있음 — exe 0x5aba43)
    ///  - 힘 기 체 속 인 = stat + (LV − 1) × statplus (exe 0x6fc12b, 중국판 list_arm — 리메이크엔 이 능력치가 전투에 없음, 표시만)
    ///  - 공격력 = 요괴병기 공격 × (14·LV + 86) / 100 (exe 0x6fbeb5, 반올림)
    /// 스킬트리 단추 = 그 탭 요괴병기의 스킬 트리 창 (원작 pet_skill_tree.xml — 21-요괴병기_스킬트리.md, OnSkillTree).
    /// 스킬 칸은 기본 스킬 + 트리로 배운 2Lv·3Lv (SkillTreeRules.Effective).
    /// 리메이크에 없는 기능(도감 단추, 요괴병기 장비 3칸)은 숨김.
    /// </summary>
    public sealed class WeaponInfoPanel
    {
        // QA-27: [도감] 단추 PETVIEW 는 보임 → J 요괴병기 도감 창 (OnPetView). 중국판 exe 0x47fa38 → 0x4956e0 은 중국판 전용 HandBook.xml 을 엶 —
        //        한국판엔 handbook.xml 이 없고 도감 창은 pet_view.xml → 한국판 단추 = 도감 창 (추정, 37 문서 §8)
        public Action OnPetView;
        static readonly string[] Hide =
        {
            "ID_PHONEPETINFO_SPR_PETEQUIP1", "ID_PHONEPETINFO_SPR_PETEQUIP2", "ID_PHONEPETINFO_SPR_PETEQUIP3",
        };
        /// <summary>스킬트리 단추 → 지금 탭의 요괴병기 (없으면 null)</summary>
        public Action<ItemSlotInfo> OnSkillTree;
        /// <summary>지금 탭의 요괴병기 (트리 창이 같은 요괴병기를 따라가게)</summary>
        public ItemSlotInfo Current => _equipped(SlotOf[_tab]);
        static readonly int[] SlotOf = { BagPlanner.EquipWeapon, BagPlanner.WeaponWait1, BagPlanner.WeaponWait2 };

        readonly OriginalPanel _p;
        readonly Func<int, ItemSlotInfo> _equipped;
        int _tab;
        public bool Visible { get; private set; }

        /// <param name="equipped">장비 칸 번호 → 아이템 (없으면 null)</param>
        public WeaponInfoPanel(VisualElement parent, Func<int, ItemSlotInfo> equipped)
        {
            _equipped = equipped;
            _p = new OriginalPanel(parent, "phone_petinfo.xml", Hide);
            _p.Root.style.display = DisplayStyle.None;
            if (!_p.Loaded) { Debug.LogError("[GhostX] 요괴병기 속성 창(phone_petinfo.xml)을 못 읽음 → python -I tools/ui/import_hud_assets.py"); return; }
            _p.Root.pickingMode = PickingMode.Position;
            _p.OnClick("ID_PHONEPETINFO_BTN_CLOSE", () => SetVisible(false));
            _p.OnClick("ID_PHONEPETINFO_BTN_TAB1", () => { _tab = 0; Refresh(); });
            _p.OnClick("ID_PHONEPETINFO_BTN_TAB2", () => { _tab = 1; Refresh(); });
            _p.OnClick("ID_PHONEPETINFO_BTN_TAB3", () => { _tab = 2; Refresh(); });
            _p.OnClick("ID_PHONEPETINFO_BTN_PETSKILLTREE", () => OnSkillTree?.Invoke(Current));
            _p.OnClick("ID_PHONEPETINFO_BTN_PETVIEW", () => { if (OnPetView != null) OnPetView(); else Debug.LogError("[GhostX] 속성 창 [도감] 단추: 도감 창 연결 없음 (TownController.Dogam)"); });
            _p.SetText("ID_PHONEPETINFO_TXT_EXTRATYPE", "타입:");
        }

        public void Layout(float w, float h, float s) => _p.Layout(w, h, s);

        public void Toggle() => SetVisible(!Visible);

        public void SetVisible(bool on)
        {
            if (!_p.Loaded) return;
            Visible = on;
            _p.Root.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            if (on) { GhostX.Client.Audio.GxAudio.Play("ui_btn_01"); Refresh(); }
        }

        /// <summary>값 다시 채우기 (창이 열려 있을 때 — 경험치를 받으면 TownController 가 부름)</summary>
        public void Refresh()
        {
            if (!Visible || !_p.Loaded) return;
            var data = ClientData.Data;
            var it = _equipped(SlotOf[_tab]);
            bool has = it != null && data.Items.TryGetValue(it.ItemId, out _);
            _p.Show("ID_PHONEPETINFO_SPR_PIC", has);
            if (!has)
            {
                foreach (var id in new[] { "CODE", "NAME", "EXTRATYPE2", "NUM1", "NUM2", "NUM3", "NUM4", "NUM5", "NUM6", "NUM7", "NUM8", "NUM9" })
                    _p.SetText("ID_PHONEPETINFO_TXT_" + id, "");
                for (int i = 1; i <= 8; i++) SkillRow(i, 0, 0);
                return;
            }
            var def = data.Items[it.ItemId];
            data.WeaponLevels.TryGetValue(it.ItemId, out var wl);
            if (wl == null) Debug.LogError($"[GhostX] 요괴병기 {it.ItemId} 가 weapon_levels.csv 에 없음 (속성 창)");
            int lv = WeaponExpRules.LevelOf(data, it.ItemId, it.ArmLevel);
            long exp = it.ArmLevel > 0 ? it.ArmExp : 0;
            long need = data.WeaponExpToNext(lv);
            _p.SetSprite("ID_PHONEPETINFO_SPR_PIC", HudArt.ArmPortrait(it.ItemId));
            _p.SetText("ID_PHONEPETINFO_TXT_CODE", wl?.Code ?? "");
            _p.SetText("ID_PHONEPETINFO_TXT_NAME", def.Name);
            _p.SetText("ID_PHONEPETINFO_TXT_EXTRATYPE2", wl?.Kind ?? "");
            _p.SetText("ID_PHONEPETINFO_TXT_NUM1", lv.ToString());
            // 원작 NEXT: 52 이상이면 "-" (표시만 — 경험치는 최고 59 까지 쌓임, exe 0x6fc2f2)
            _p.SetText("ID_PHONEPETINFO_TXT_NUM2", lv >= GameData.WeaponNextHiddenLevel || need <= 0 ? "-" : Math.Max(0, need - exp).ToString());
            _p.SetText("ID_PHONEPETINFO_TXT_NUM3", Mathf.RoundToInt(def.Atk * WeaponExpRules.AtkMul(lv)).ToString());
            _p.SetText("ID_PHONEPETINFO_TXT_NUM4", def.Def.ToString());
            for (int i = 0; i < 5; i++)
            {
                int v = WeaponExpRules.Stat(wl, i, lv);
                _p.SetText($"ID_PHONEPETINFO_TXT_NUM{5 + i}", v >= 0 ? v.ToString() : "-");
            }
            var slots = SkillTreeRules.Effective(data, it.ItemId, it.ArmSkills);   // 기본 + 스킬 트리로 배운 스킬
            for (int i = 1; i <= 8; i++)
            {
                int sid = slots[i - 1];
                SkillRow(i, sid, lv);
            }
        }

        void SkillRow(int i, int skillId, int weaponLevel)
        {
            var data = ClientData.Data;
            bool has = skillId != 0 && data.Skills.TryGetValue(skillId, out _);
            _p.Show($"ID_PHONEPETINFO_SPR_SKILL{i}_PIC", has);
            if (!has)
            {
                _p.SetText($"ID_PHONEPETINFO_TXT_SKILL{i}", "");
                _p.SetText($"ID_PHONEPETINFO_TXT_LVSKILL{i}", "");
                return;
            }
            var sk = data.Skills[skillId];
            bool open = sk.Level <= weaponLevel;
            _p.SetSprite($"ID_PHONEPETINFO_SPR_SKILL{i}_PIC", HudArt.SkillIcon(skillId, !open));   // 아직 못 쓰면 어두운 아이콘 (추정)
            _p.SetText($"ID_PHONEPETINFO_TXT_SKILL{i}", sk.Name);
            _p.SetText($"ID_PHONEPETINFO_TXT_LVSKILL{i}", $"LV {sk.Level}");
        }
    }
}
