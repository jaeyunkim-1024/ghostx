using GhostX.Client.UI.Hud;
using GhostX.Shared.Net;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 가방 창 끌어 옮기기(C2S_BagMove) + 캐릭터 정보 창(Y · 메뉴 INFO = phone_info + phone_infoequip 장비 칸).
    /// 근거 01.Rebuild/03.원작_동작_분석/31-가방_창.md. 가방 창 자체는 InventoryPanel (TownController.Items.cs 가 만듦)
    /// </summary>
    public sealed partial class TownController
    {
        CharInfoPanel _charInfo;
        float _charInfoRefreshAt;

        /// <summary>InitItems 가 가방 창을 만든 뒤 부름</summary>
        void InitBag()
        {
            if (Hud == null || _inv == null) return;
            // 원작 0x2397 {보낸 칸, 개수, 받는 칸} — 옮기기·나누기·합치기·바꾸기 (GameWorld.Bag.cs)
            _inv.OnMove = (uid, slot, n) => _pump.Send(new C2S_BagMove { ItemUid = uid, ToSlot = slot, Count = n });
            // 가방 정렬 (게시판 #54 · GitHub #15) — 원작 중국판 [정리] 0x241f 처럼 서버가 가방 전체 재배치 → S2C_InventoryDelta(Sort)
            _inv.OnSort = mode =>
            {
                Debug.Log($"[GhostX] 가방 정렬 요청: {(mode == GhostX.Shared.Rules.BagSortMode.Kind ? "종류별" : "수량순")}");
                _pump.Send(new C2S_BagSort { Mode = (byte)mode });
            };
            _charInfo = new CharInfoPanel(Hud.UiRoot)
            {
                // 장비 10칸 서버 (EQUIP — 28 문서): 칸을 지정해 장착(반지 A/B), 스탯 + 단추 · 능력치 초기화 (TownController.Equip.cs 가 결과)
                OnEquip = (uid, slot) => _pump.Send(new C2S_EquipTo { ItemUid = uid, Slot = slot }),
                OnUnequip = slot => _pump.Send(new C2S_Unequip { EquipSlot = slot }),
                OnStatUp = stat => { Debug.Log($"[GhostX] 스탯 올리기 요청: {GhostX.Shared.Rules.EquipRules.StatNames[stat]}"); _pump.Send(new C2S_StatUp { Stat = stat }); },
                OnStatReset = () => { Debug.Log("[GhostX] 능력치 초기화 요청"); _pump.Send(new C2S_StatReset()); },
                OnNotice = t => Hud?.AddNotice(t),
                // 요괴병기 칸 3개 (B5): 대기 칸 넣기 · 활성 ↔ 대기 교체 = 원작 Space 교체 규칙(합체 중 막힘 — SwapWeapon)
                OnSetWait = (uid, w) => _pump.Send(new C2S_SetWaitWeapon { ItemUid = uid, WaitSlot = w }),
                OnSwapWeapon = w => SwapWeapon(w),
            };
            _inv.OnDropElsewhere = (item, pos) => _charInfo.TryDrop(item, pos);   // 가방 칸을 장비 창 칸에 놓기 = 장착
            _inv.OnNotice = t => Hud?.AddNotice(t);   // 받을 수 없는 창 위에 놓기 안내 (GitHub #17 ①)
            if (Hud.Original != null) Hud.Original.OnInfo = () => _charInfo?.Toggle();   // 오른쪽 아래 메뉴 INFO = Y
            InitEquipUi();   // 명예칭호 창 · NPC [명예칭호] (TownController.Equip.cs)
        }

        /// <summary>UpdateItems 가 매 프레임 부름 (typing = 채팅·개수 창 입력 중)</summary>
        void UpdateBag(bool typing)
        {
            _inv?.Tick();   // 개수 창 Enter / ESC
            UpdateEquipUi(typing);   // 명예칭호 창 N · ESC (TownController.Equip.cs)
            var kb = Keyboard.current;
            if (kb != null && !typing)
            {
                // 원작 keyinfo Y = "Attribute" 캐릭터 정보 (23-원작_UI_창.md 키 표)
                if (kb.yKey.wasPressedThisFrame || kb.deleteKey.wasPressedThisFrame) _charInfo?.Toggle();   // + Delete (한국판 도움말 1-2 「캐릭터 정보 : Y / Delete」, QA-25)
                if (kb.escapeKey.wasPressedThisFrame && _charInfo != null && _charInfo.Visible) _charInfo.SetVisible(false);
            }
            // 장비·HP·레벨이 바뀌면 다시 그림 (열려 있을 때만, 0.2초마다 — 글자·아이콘 몇 개)
            if (_charInfo != null && _charInfo.Visible && Time.unscaledTime >= _charInfoRefreshAt)
            {
                _charInfoRefreshAt = Time.unscaledTime + 0.2f;
                _charInfo.Refresh(S);
            }
        }
    }
}
