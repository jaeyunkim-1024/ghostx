using System.Collections.Generic;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 아이템 (설계 §3-5 (C) 드롭 흐름, W10): 바닥 드롭 상자 표시, 가방·장비·골드, 물약 사용, 퀵슬롯, 장비 교체 → 계열·외형.
    /// 가방은 서버가 DB 에 반영한 뒤 보내는 S2C_InventoryDelta 로만 바뀐다 (클라는 요청만).
    /// 드롭 줍기는 원작대로 키가 없음 — 상자 0.8 안으로 걸어가면 서버가 저절로 주움 (03-몬스터_전투_UI.md §6-1).
    /// 마을에서는 던전 포털(maps.csv portal) 근처일 때만 '던전 입장' 버튼을 켠다.
    /// </summary>
    public sealed partial class TownController
    {
        /// <summary>서버 줍기 실패 문구 (원작 s_01983) — GameWorld.Items.cs LootFailText 와 같아야 함</summary>
        const string LootFailText = "아이템 획득 실패!";

        InventoryPanel _inv;
        LootFx _loot;
        /// <summary>아이템 id → 다시 쓸 수 있는 시각 (서버 쿨타임을 클라가 미리 표시)</summary>
        readonly Dictionary<int, float> _itemReadyAt = new Dictionary<int, float>();
        MapDef _townMap;

        /// <summary>
        /// 데리고 다니는 요괴병기 교체 (원작 중국판 exe 0x431360: 합체 중(0x432460)이면 아무것도 안 함 — 소리·문구도 없음,
        /// 아니면 서버에 칸 번호를 보내고 효과음 c_pet_change — 확인). waitSlot 0 = 돌려 바꾸기(Space), 1·2 = 그 대기 칸과.
        /// 원작 교체 패킷(0xfa5)을 보내는 곳은 이 함수 하나뿐(호출 0x41f448 = Space 키) → 대기 초상 클릭도 같은 규칙.
        /// 근거 01.Rebuild/03.원작_동작_분석/11-요괴병기_교체.md §3
        /// </summary>
        void SwapWeapon(byte waitSlot)
        {
            if (S == null || S.Dead || _meView == null) return;
            // 원작: 합체(전투모드) 중이면 교체 안 됨 — 해제(Tab) 뒤 교체. 합체 예측(Tab 직후)도 Armed 에 들어 있음
            if (_meView.Armed) return;
            if (_meView.IsJumping || _meView.IsAttacking || _meView.IsTransforming) return;
            int w1 = S.EquippedItemId(GhostX.Shared.Rules.BagPlanner.WeaponWait1), w2 = S.EquippedItemId(GhostX.Shared.Rules.BagPlanner.WeaponWait2);
            if (w1 == 0 && w2 == 0) { Hud?.AddNotice("데리고 다니는 다른 요괴병기가 없습니다. 가방에서 요괴병기를 대기 칸에 넣으세요."); return; }
            if (waitSlot == 1 && w1 == 0 || waitSlot == 2 && w2 == 0) return;
            _pump.Send(new C2S_SwapWeapon { WaitSlot = waitSlot });
            GhostX.Client.Audio.GxAudio.Play("c_pet_change");
        }

        void InitItems()
        {
            ClientData.Data.Maps.TryGetValue(_mapId, out _townMap);
            if (Hud == null) return;
            _loot = new LootFx(Hud.UiRoot, _entityRoot, ToonShader);
            _inv = new InventoryPanel(Hud.UiRoot)
            {
                OnUse = uid => _pump.Send(new C2S_UseItem { ItemUid = uid }),
                OnEquip = uid => _pump.Send(new C2S_Equip { ItemUid = uid }),
                OnUnequip = slot => _pump.Send(new C2S_Unequip { EquipSlot = slot }),
                OnSetWait = (uid, w) => _pump.Send(new C2S_SetWaitWeapon { ItemUid = uid, WaitSlot = w }),
                OnDiscard = (uid, count) => _pump.Send(new C2S_DiscardItem { ItemUid = uid, Count = count }),
                OnSetQuick = SetQuick,
                OnQuickUse = UseQuick,
                OnOpenCube = OpenCube,          // 큐브 → 연성 창 (TownController.Cube.cs)
                OnSoulConvert = SoulConvert,    // 요혼 → 순도 낮추기
            };
            InitCube();
            _inv.AttachQuick(Hud.Original?.QuickSlots);   // 원작 HUD 퀵바(quick.xml) 칸으로
            if (Hud.Original != null) Hud.Original.OnSwapWeapon = SwapWeapon;   // 대기 요괴병기 초상 클릭 → 그 칸과 교체
            if (Hud.Original != null) Hud.Original.OnBag = () => _inv?.Toggle();   // 오른쪽 아래 메뉴 맨 끝 가방 단추 = B
            _inv.Refresh(S);
            InitBag();   // 가방 끌어 옮기기 · 캐릭터 정보(장비) 창 (TownController.Bag.cs)
            _meView.SetWeapon(S.FamilyId, S.WeaponItemId, WeaponCatalog);
            _meView.SetArmed(_selfArmedAtEnter, animate: false);
        }

        void UpdateItems()
        {
            // #59 탑승 합체 중 달리기 = 기본 × 1.6 (원작 0x421dad) — 합체 · 해제(Tab · 서버 알림 · 장면 강제 해제 등 어느 길이든)를 매 프레임 따라감
            if (_me != null && _meView != null) _me.MoveSpeed = ClientData.MoveSpeed(S.FamilyId, _meView.Armed);
            var kb = Keyboard.current;
            bool typing = Hud != null && Hud.IsTyping || _inv != null && _inv.Typing;   // 가방 개수 창 입력 중엔 B·1~4 등 막음
            typing = typing || MapUiOpen;     // 전체 화면 시티맵이 열려 있으면 B · Tab · D · 1~4 · ESC(가방) 막음
            UpdateMapUi();                    // 시티맵 · 미션 창 ESC (TownController.MapUi.cs)
            UpdateBag(typing);
            if (kb != null && !typing)
            {
                // 원작 keyinfo: B 가방, D 실행(출구), 1~4 아이템 퀵. 드롭 줍기 키는 원작에 없음 (근접 자동)
                if (kb.bKey.wasPressedThisFrame || kb.pageUpKey.wasPressedThisFrame) _inv?.Toggle();   // 한국판 도움말 1-2 「인벤토리 : B / Page Up」 (QA-25)
                // 합체·해제 동작 중: Tab 재입력·D(출구)·아이템 퀵 무시 (사용자 규칙 2026-11-25, 원작 상태 0x1d). 가방 창(B)은 화면 조작이라 그대로
                bool transforming = _meView != null && _meView.IsTransforming;
                if (kb.tabKey.wasPressedThisFrame && !S.Dead && !transforming) ToggleArmed();   // 원작 keyinfo key_fettle = Tab "Switch state"
                // 원작 keyinfo Key_switch = Space(32) "Switch" = 요괴병기 교체 (사용자 확인 2026-11-26). 대기1 → 활성으로 돌려 바꿈
                if (kb.spaceKey.wasPressedThisFrame && !S.Dead && !transforming) SwapWeapon(0);
                if (kb.escapeKey.wasPressedThisFrame && _inv != null && _inv.Visible) _inv.SetVisible(false);
                if (!transforming)
                {
                    // 원작 D = 입장/실행: 출구 안이면 이동 (줍기 없음)
                    if (kb.dKey.wasPressedThisFrame && !S.Dead) TryUseExit();
                    if (kb.digit1Key.wasPressedThisFrame) UseQuick(0);
                    if (kb.digit2Key.wasPressedThisFrame) UseQuick(1);
                    if (kb.digit3Key.wasPressedThisFrame) UseQuick(2);
                    if (kb.digit4Key.wasPressedThisFrame) UseQuick(3);
                }
            }

            // 퀵바 쿨타임 표시
            if (_inv != null)
                for (int q = 0; q < InventoryPanel.QuickCount; q++)
                {
                    var itemId = _inv.QuickItem(q);
                    float frac = 0f;
                    if (itemId != 0 && _itemReadyAt.TryGetValue(itemId, out var t) &&
                        ClientData.Data.Items.TryGetValue(itemId, out var def) && def.Cooldown > 0f)
                        frac = Mathf.Clamp01((t - Time.time) / def.Cooldown);
                    _inv.SetQuickCooldown(q, frac);
                }

            UpdateExits();
            UpdateCube();
            _loot?.Tick(Hud?.Cam, _meView != null ? _meView.transform : null, _meView != null ? _meView.BodyTop + 0.15f : 0f,
                        Hud != null ? Hud.TagRect(_meView) : Rect.zero);   // 요괴병기 말풍선 = 내 이름표 옆 (사용자 지정)
            // (QA 12, 2026-11-29) 오른쪽 위 '던전 바로가기' 버튼 없앰 — 던전 입장은 시티맵 출구 D → 미션 [시작] 만
        }

        // ------------------------------------------------------------------ 요청

        void SetQuick(int slot, int itemId)
        {
            if (slot < 0 || slot >= S.Quick.Length) return;
            S.Quick[slot] = itemId == 0 ? null : new QuickslotInfo { Slot = (byte)slot, Kind = QuickslotKind.Item, RefId = itemId };
            _pump.Send(new C2S_SetQuickslot
            {
                Slot = (byte)slot,
                Kind = itemId == 0 ? QuickslotKind.Empty : QuickslotKind.Item,
                RefId = itemId,
            });
            _inv?.Refresh(S);
        }

        void UseQuick(int q)
        {
            if (_inv == null || S.Dead) return;
            var itemId = _inv.QuickItem(q);
            if (itemId == 0) return;
            var item = S.FirstInBag(itemId);
            if (item == null) { Hud?.AddNotice("가방에 남은 개수가 없습니다."); return; }
            if (_itemReadyAt.TryGetValue(itemId, out var t) && Time.time < t) return;
            if (itemId == PartyReviveItem) { OpenPartyRevive(); return; }   // 부활의 생령 (파티) = 가방 [사용]과 같은 파티원 부활 창 (TownController.Mission.cs)
            _pump.Send(new C2S_UseItem { ItemUid = item.ItemUid });
            if (ClientData.Data.Items.TryGetValue(itemId, out var def) && def.Cooldown > 0f) _itemReadyAt[itemId] = Time.time + def.Cooldown;
        }

        // ------------------------------------------------------------------ 서버 메시지

        /// <summary>아이템 메시지면 처리하고 true</summary>
        bool HandleItems(object msg)
        {
            if (HandleCube(msg)) return true;   // 큐브·요혼 연성 결과
            if (HandleEquip(msg)) return true;   // 장비 10칸 · 스탯 포인트 · 명예칭호 (TownController.Equip.cs)
            switch (msg)
            {
                case S2C_DropSpawn ds:
                    // 원작 드롭 상자: 몬스터 자리에서 튀어나와 착지 (DropBoxFx). 바닥 높이 = 떨어뜨린 몬스터 발 높이, 없으면 내 발 높이
                    foreach (var d in ds.Drops)
                    {
                        float y = _meView != null ? _meView.transform.position.y : 0f;
                        if (d.SourceEntityId != 0 && _others.TryGetValue(d.SourceEntityId, out var src) && src != null) y = src.transform.position.y;
                        _loot?.DropSpawn(d, y);
                    }
                    return true;

                case S2C_DropDespawn dd:
                    // 원작 통보 모드: 내가 주움 = 나에게 빨려 들어감(모드 2), 남이 주움·시간 지남 = 제자리에서 작아짐(모드 1)
                    _loot?.DropDespawn(dd.DropId, S != null && dd.PickerId == S.CharId);
                    return true;

                case S2C_InventoryDelta delta:
                    OnInventoryDelta(delta);
                    return true;

                case S2C_GoldDelta g:
                    S.Gold = g.Gold;
                    // 돈(원)을 얻어도 알림 문장·숫자를 띄우지 않음 (사용자 결정 2026-11-26: "이런 거 띄우지 마").
                    // 소지금은 가방에서만 보임. 주황 숫자(원작 atkd_num_gp)는 GP 상승 전용
                    _inv?.Refresh(S);
                    return true;

                case S2C_BpDelta b:
                    // 몬스터 처치 BP (서버가 몬스터별 최소~최대 랜덤으로 굴림). 알림만 — 숫자 띄우기는 경험치처럼 안 함
                    S.Bp = b.Bp;
                    if (b.Delta > 0) Hud?.AddCombatInfo($"BP +{b.Delta:N0}");   // 콤보 밑 (사용자 결정 2026-11-26)
                    _inv?.Refresh(S);
                    return true;

                case S2C_GateTickets gt:
                    // 열린 입장권 문 (요천교 [입장] — 접속 · 열림 · 섬 안에서 쓰러져 닫힘). 표지 · 「D 들어간다」 안내가 다시 판정 (TownController.Exits · PortalMarkers)
                    S.GateTickets.Clear();
                    foreach (var to in gt.Open) S.GateTickets.Add(to);
                    S.GateTicketsVersion++;
                    Debug.Log($"[GhostX] 열린 입장권 문: {(gt.Open.Count == 0 ? "없음" : string.Join(", ", gt.Open))}");
                    return true;

                case S2C_ItemResult r:
                    // 쓰러진 채 부활 아이템 사용이 거절됨 (아이템 없음·실패) → 원작 [아니오] 와 같은 후송 안내로
                    if (S.Dead && r.Code != ItemResultCode.Ok && Hud != null && !Hud.DeathPopupOpen) Hud.DeathItemRefused();
                    if (r.Code == ItemResultCode.Cooldown) { /* 퀵바 연타 — 쿨타임은 칸 위 막으로 보이므로 조용히 */ }
                    else if (r.Message == LootFailText && _loot != null) _loot.ItemFailed(true, S.WeaponItemId != 0);   // 처치 획득 실패 (가방 가득)
                    else if (r.Code != ItemResultCode.Ok) Hud?.AddNotice(string.IsNullOrEmpty(r.Message) ? ItemText(r.Code) : r.Message);
                    else if (!string.IsNullOrEmpty(r.Message)) Hud?.AddNotice(r.Message);
                    return true;

                case S2C_EquipChanged ec:
                    OnEquipChanged(ec);
                    return true;

                case S2C_ArmedChanged ac:
                    if (ac.EntityId == S.CharId) _meView.SetArmed(ac.Armed, animate: true);   // 예측과 같으면 아무 일 없음
                    else if (_others.TryGetValue(ac.EntityId, out var who)) who.View.SetArmed(ac.Armed, animate: true);
                    return true;
            }
            return false;
        }

        void OnInventoryDelta(S2C_InventoryDelta d)
        {
            if (d.Reason == InventoryReason.Pickup || d.Reason == InventoryReason.Admin)
            {
                // 늘어난 것만 알림 (겹친 칸은 개수 차이). 관리자 지급(W14 ITEM_GRANT)은 따로 표시
                bool admin = d.Reason == InventoryReason.Admin;
                List<(int id, string name, int n)> picked = null;
                foreach (var c in d.Changed)
                {
                    S.Items.TryGetValue(c.ItemUid, out var before);
                    var gained = c.Count - (before?.Count ?? 0);
                    if (gained <= 0 || !ClientData.Data.Items.TryGetValue(c.ItemId, out var def)) continue;
                    if (admin) { Hud?.AddNotice($"[관리자 지급] {def.Name} {gained}개"); continue; }
                    // 줍기: 칸 단위가 아니라 아이템 id 로 모아 합계 (99 넘쳐 두 칸 · 겹치지 않는 장비 여러 개도 한 줄 — 이슈 #13)
                    picked ??= new List<(int, string, int)>();
                    int k = picked.FindIndex(p => p.id == c.ItemId);
                    if (k >= 0) picked[k] = (c.ItemId, def.Name, picked[k].n + gained);
                    else picked.Add((c.ItemId, def.Name, gained));
                }
                // 상자 자동 줍기 성공: 원작 s_01982 "[blue]%s[/blue] 아이템을 획득하였습니다." (원작은 개수 · 아이콘 없음) + ui_item_01.
                // 피드백 #45 (2026-12-01): 관리자 알림 모양 화면 글자 1.5초, 채팅창엔 남기지 않음.
                // 이슈 #13 (사용자 지정 2026-12-02): [아이콘] (이름) × N 개 획득하였습니다. — 이름만 파랑, 위 17% (TownHud.ItemToast).
                // 돈(원) · BP 자동 획득은 여기 안 옴(따로 처리 — 사냥마다 반복 알림 금지 규칙 그대로)
                if (picked != null)
                {
                    if (_loot != null)
                    {
                        _loot.ItemGained();
                        foreach (var p in picked) Hud?.ItemToast(p.id, p.name, p.n);
                    }
                    else Debug.LogError("[GhostX] 획득 표시(LootFx)가 없습니다 — HUD 가 만들어지지 않아 아이템 획득을 화면에 못 띄움");
                }
                // 배너는 서버가 같이 보내는 S2C_ServerNotice("관리자가 … 지급했습니다") 가 띄움 — 여기서 또 띄우지 않음
            }
            S.ApplyDelta(d);
            _inv?.Refresh(S);
            if (d.Reason == InventoryReason.Jewel) _weaponInfo?.Refresh();   // 증폭옥 칸 · 내구도 (GitHub #17)
            _cube?.InventoryChanged();
            ArmMenuInventoryChanged();   // 요괴병기 메뉴 (창고·데리고 다니는 칸·재료 개수)
        }

        /// <summary>무기를 바꾸면 요괴병기 계열이 바뀜 → 이동 속도·기본 공격 간격·외형 (남이면 외형만)</summary>
        void OnEquipChanged(S2C_EquipChanged ec)
        {
            if (ec.EntityId == S.CharId)
            {
                bool weaponChanged = S.WeaponItemId != ec.WeaponItemId;
                S.FamilyId = ec.FamilyId;
                S.WeaponItemId = ec.WeaponItemId;
                if (_me != null) _me.MoveSpeed = ClientData.MoveSpeed(ec.FamilyId);
                _cooldown[BasicAttack] = CooldownOf(BasicAttack);
                // 스킬은 요괴병기마다 (원작 list_arm.xml). weaponChanged 는 앞서 온 InventoryDelta 때문에 거의 늘 false →
                // 붙어 있는 슬롯의 무기와 비교 (교체·가방 장착·진화·요괴병기 메뉴 모두)
                if (weaponChanged || _skillsWeaponId != ec.WeaponItemId) RefreshSkillSlots();
                _meView.SetWeapon(ec.FamilyId, ec.WeaponItemId, WeaponCatalog);
                Hud?.SetSelf(S);
                if (weaponChanged) Hud?.AddNotice(ec.WeaponItemId == 0 ? "요괴병기를 내려놓았습니다." : $"{ClientData.WeaponName(ec.WeaponItemId)} 장착");
                return;
            }
            if (_others.TryGetValue(ec.EntityId, out var r)) r.View.SetWeapon(ec.FamilyId, ec.WeaponItemId, WeaponCatalog);
        }

        static string ItemText(ItemResultCode c)
        {
            switch (c)
            {
                case ItemResultCode.NotFound: return "아이템을 찾을 수 없습니다.";
                case ItemResultCode.TooFar: return "너무 멉니다.";
                case ItemResultCode.NotOwner: return "아직 다른 파티의 아이템입니다.";
                case ItemResultCode.BagFull: return "가방이 가득 찼습니다.";
                case ItemResultCode.Busy: return "잠시 후 다시 시도해 주세요.";
                case ItemResultCode.NotEquipment: return "장착할 수 없는 아이템입니다.";
                case ItemResultCode.NotUsable: return "사용할 수 없는 아이템입니다.";
                case ItemResultCode.Cooldown: return "아직 다시 사용할 수 없습니다.";
                case ItemResultCode.Dead: return "쓰러진 상태입니다.";
                default: return $"아이템 요청 실패 ({c})";
            }
        }
    }
}
