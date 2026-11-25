using System.Collections.Generic;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 아이템 (설계 §3-5 (C) 드롭 흐름, W10): 바닥 드롭 표시·줍기, 가방·장비·골드, 물약 사용, 퀵슬롯, 장비 교체 → 계열·외형.
    /// 가방은 서버가 DB 에 반영한 뒤 보내는 S2C_InventoryDelta 로만 바뀐다 (클라는 요청만).
    /// 키: I 가방 · Z 가까운 드롭 줍기(클릭도 됨) · 4~7 아이템 퀵바. 원작 단축키 정의를 찾지 못해 이 배치는 임시.
    /// 마을에서는 던전 포털(maps.csv portal) 근처일 때만 '던전 입장' 버튼을 켠다.
    /// </summary>
    public sealed partial class TownController
    {
        /// <summary>줍기 거리 — 서버 2.5m + 여유 0.5m (서버가 최종 판정)</summary>
        const float PickupRange = 3.0f;

        InventoryPanel _inv;
        readonly Dictionary<long, DropView> _drops = new Dictionary<long, DropView>();
        /// <summary>아이템 id → 다시 쓸 수 있는 시각 (서버 쿨타임을 클라가 미리 표시)</summary>
        readonly Dictionary<int, float> _itemReadyAt = new Dictionary<int, float>();
        MapDef _townMap;
        bool _nearPortal = true;

        void InitItems()
        {
            ClientData.Data.Maps.TryGetValue(_mapId, out _townMap);
            if (Hud == null) return;
            _inv = new InventoryPanel(Hud.UiRoot)
            {
                OnUse = uid => _pump.Send(new C2S_UseItem { ItemUid = uid }),
                OnEquip = uid => _pump.Send(new C2S_Equip { ItemUid = uid }),
                OnUnequip = slot => _pump.Send(new C2S_Unequip { EquipSlot = slot }),
                OnDiscard = (uid, count) => _pump.Send(new C2S_DiscardItem { ItemUid = uid, Count = count }),
                OnSetQuick = SetQuick,
                OnQuickUse = UseQuick,
            };
            _inv.Refresh(S);
            _meView.SetWeapon(S.FamilyId, WeaponCatalog);
            _meView.SetArmed(_selfArmedAtEnter, animate: false);
        }

        void UpdateItems()
        {
            var kb = Keyboard.current;
            bool typing = Hud != null && Hud.IsTyping;
            if (kb != null && !typing)
            {
                // 원작 keyinfo: B 가방, D 실행(줍기), 1~4 아이템 퀵
                if (kb.bKey.wasPressedThisFrame) _inv?.Toggle();
                if (kb.tabKey.wasPressedThisFrame && !S.Dead) ToggleArmed();   // 원작 keyinfo key_fettle = Tab "Switch state"
                if (kb.escapeKey.wasPressedThisFrame && _inv != null && _inv.Visible) _inv.SetVisible(false);
                if (kb.dKey.wasPressedThisFrame && !S.Dead) PickupNearest();
                if (kb.digit1Key.wasPressedThisFrame) UseQuick(0);
                if (kb.digit2Key.wasPressedThisFrame) UseQuick(1);
                if (kb.digit3Key.wasPressedThisFrame) UseQuick(2);
                if (kb.digit4Key.wasPressedThisFrame) UseQuick(3);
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

            // 드롭 소유 시간이 풀리면 이름표 색 바꿈
            if (Hud != null)
                foreach (var d in _drops.Values)
                    if (d != null && d.LockChanged(S.CharId, out var locked))
                        Hud.SetWorldLabel(d.transform, d.Label, locked ? new Color(0.6f, 0.6f, 0.6f) : Color.white);

            // 던전 포털 (마을만)
            if (Hud != null && !InDungeon)
            {
                bool near = true;
                if (_townMap != null && _townMap.PortalRadius > 0f)
                {
                    var p = _meView.transform.position;
                    var dx = p.x - _townMap.PortalX; var dz = p.z - _townMap.PortalZ;
                    near = dx * dx + dz * dz <= _townMap.PortalRadius * _townMap.PortalRadius;
                }
                if (near != _nearPortal)
                {
                    _nearPortal = near;
                    Hud.SetDungeonEnabled(near, "던전 포털 가까이에서 입장할 수 있습니다.");
                    if (near) Hud.AddNotice("던전 포털입니다. 오른쪽 위 '던전 입장' 으로 들어갈 수 있습니다.");
                }
            }
        }

        // ------------------------------------------------------------------ 요청

        void PickupNearest()
        {
            DropView best = null;
            float bestD = float.MaxValue;
            var me = _meView.transform.position;
            foreach (var d in _drops.Values)
            {
                if (d == null) continue;
                var p = d.transform.position;
                var dist = (p.x - me.x) * (p.x - me.x) + (p.z - me.z) * (p.z - me.z);
                if (dist < bestD) { bestD = dist; best = d; }
            }
            if (best == null) { Hud?.AddNotice("주울 아이템이 없습니다."); return; }
            Pickup(best);
        }

        void Pickup(DropView d)
        {
            var me = _meView.transform.position;
            var p = d.transform.position;
            if (new Vector2(p.x - me.x, p.z - me.z).magnitude > PickupRange) { Hud?.AddNotice("너무 멉니다. 가까이 가서 주워 주세요."); return; }
            if (!d.CanTake(S.CharId)) { Hud?.AddNotice("아직 다른 파티의 아이템입니다."); return; }
            _pump.Send(new C2S_Pickup { DropId = d.DropId });
        }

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
            _pump.Send(new C2S_UseItem { ItemUid = item.ItemUid });
            if (ClientData.Data.Items.TryGetValue(itemId, out var def) && def.Cooldown > 0f) _itemReadyAt[itemId] = Time.time + def.Cooldown;
        }

        // ------------------------------------------------------------------ 서버 메시지

        /// <summary>아이템 메시지면 처리하고 true</summary>
        bool HandleItems(object msg)
        {
            switch (msg)
            {
                case S2C_DropSpawn ds:
                    foreach (var d in ds.Drops) SpawnDrop(d);
                    return true;

                case S2C_DropDespawn dd:
                    if (_drops.TryGetValue(dd.DropId, out var v))
                    {
                        if (v != null) { Hud?.RemoveWorldLabel(v.transform); Destroy(v.gameObject); }
                        _drops.Remove(dd.DropId);
                    }
                    return true;

                case S2C_InventoryDelta delta:
                    OnInventoryDelta(delta);
                    return true;

                case S2C_GoldDelta g:
                    S.Gold = g.Gold;
                    if (g.Delta > 0) Hud?.AddNotice($"골드 +{g.Delta:N0}");
                    _inv?.Refresh(S);
                    return true;

                case S2C_ItemResult r:
                    if (r.Code == ItemResultCode.Cooldown) { /* 퀵바 연타 — 쿨타임은 칸 위 막으로 보이므로 조용히 */ }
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

        void SpawnDrop(DropInfo d)
        {
            if (_drops.ContainsKey(d.DropId)) return;
            var v = DropView.Create(d, ToonShader, _entityRoot);
            _drops[d.DropId] = v;
            if (Hud != null)
            {
                bool locked = !v.CanTake(S.CharId);
                Hud.AddWorldLabel(v.transform, v.Label, locked ? new Color(0.6f, 0.6f, 0.6f) : Color.white, 0.9f);
                v.LockChanged(S.CharId, out _);
            }
        }

        void OnInventoryDelta(S2C_InventoryDelta d)
        {
            if (d.Reason == InventoryReason.Pickup || d.Reason == InventoryReason.Admin)
            {
                // 늘어난 것만 알림 (겹친 칸은 개수 차이). 관리자 지급(W14 ITEM_GRANT)은 따로 표시
                bool admin = d.Reason == InventoryReason.Admin;
                foreach (var c in d.Changed)
                {
                    S.Items.TryGetValue(c.ItemUid, out var before);
                    var gained = c.Count - (before?.Count ?? 0);
                    if (gained <= 0 || !ClientData.Data.Items.TryGetValue(c.ItemId, out var def)) continue;
                    if (admin) Hud?.AddNotice($"[관리자 지급] {def.Name} {gained}개");
                    else Hud?.AddNotice(gained > 1 ? $"{def.Name} {gained}개를 주웠습니다." : $"{def.Name} 을(를) 주웠습니다.");
                }
                // 배너는 서버가 같이 보내는 S2C_ServerNotice("관리자가 … 지급했습니다") 가 띄움 — 여기서 또 띄우지 않음
            }
            S.ApplyDelta(d);
            _inv?.Refresh(S);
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
                _meView.SetWeapon(ec.FamilyId, WeaponCatalog);
                Hud?.SetSelf(S);
                if (weaponChanged) Hud?.AddNotice(ec.WeaponItemId == 0 ? "요괴병기를 내려놓았습니다." : $"{ClientData.WeaponName(ec.WeaponItemId)} 장착");
                return;
            }
            if (_others.TryGetValue(ec.EntityId, out var r)) r.View.SetWeapon(ec.FamilyId, WeaponCatalog);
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
