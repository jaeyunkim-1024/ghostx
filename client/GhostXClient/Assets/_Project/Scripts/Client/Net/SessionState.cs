using System.Collections.Generic;
using GhostX.Shared.Data;
using GhostX.Shared.Net;

namespace GhostX.Client.Net
{
    /// <summary>
    /// 씬이 바뀌어도 유지되는 내 상태 (마을 ↔ 던전): 스탯·경험치·파티·가방·장비·골드·퀵슬롯.
    /// NetPump 가 들고 있고 필드 씬이 읽고 고친다. 가방은 서버가 DB 에 반영한 뒤 보내는 S2C_InventoryDelta 로만 바뀐다.
    /// </summary>
    public sealed class SessionState
    {
        public const int BagSlots = GhostX.Shared.Rules.BagPlanner.BagSlots;   // 90 = 한 쪽 30 × 탭 3 (2026-11-28 결정 N2 · B1)
        public const int EquipSlots = 3;   // 0 무기 1 방어구 2 장신구
        public const int QuickSlots = 10;

        public long CharId;
        public string Name = "";
        public int FamilyId;
        public int WeaponItemId;
        public short Level = 1;
        /// <summary>내 캐릭터 성별 (0 남 · 1 여, -1 = 맵 입장 전 모름) — 아이템 설명창 성별 줄 (피드백 8)</summary>
        public int Gender = -1;
        public long Exp;
        public long Need;
        public int Hp, MaxHp, Mp, MaxMp;
        public long Gold;
        /// <summary>BP — 몬스터 사냥으로 얻음 (2026-11-25 결정, PvP 없음)</summary>
        public long Bp;
        public bool Dead;
        public int MapId;
        public MapKind MapKind = MapKind.Town;
        public S2C_PartyState Party = new S2C_PartyState();
        /// <summary>캐릭터 정보 창 숫자 · 명예칭호 목록 (서버 S2C_CharSheet · S2C_TitleList — TownController.Equip.cs, 28 문서). 받기 전엔 null</summary>
        public S2C_CharSheet Sheet;
        public S2C_TitleList Titles;

        /// <summary>
        /// 열린 입장권 문의 도착 맵 (서버 S2C_GateTickets — 비샤포 [입장] 으로 BP 를 내고 연 700 → 701 요천교, 섬 안에서 쓰러지면 닫힘).
        /// 닫힌 문 판정 RouteGateRules.Open tickets. GateTicketsVersion = 바뀔 때마다 +1 (표지 다시 — PortalMarkers.GateVersion)
        /// </summary>
        public readonly HashSet<int> GateTickets = new HashSet<int>();
        public int GateTicketsVersion;

        /// <summary>
        /// 미션 방 원작 닫힌 문 (서버 S2C_MissionGates — GitHub #50 · #51): MissionGatesMap 방에서 아직 못 가는 같은 미션 방(도착 맵).
        /// 출구 안내 · D(TownController.Usable) · 표지(PortalMarkers)가 봄. MissionGatesVersion = 받을 때마다 +1 (표지 다시)
        /// </summary>
        public int MissionGatesMap = -1;
        public readonly HashSet<int> MissionGatesClosed = new HashSet<int>();
        public int MissionGatesVersion;

        /// <summary>item_uid → 칸 (container 0 가방 / 1 장비)</summary>
        public readonly Dictionary<long, ItemSlotInfo> Items = new Dictionary<long, ItemSlotInfo>();
        /// <summary>칸마다 등급 · 노란 옵션 · 박힌 소마 (아이템 설명창 — 피드백 16, 서버에 물어 받아 둠)</summary>
        public readonly ItemExtraCache Extras = new ItemExtraCache();
        /// <summary>퀵슬롯 0~9 (null = 빔). 0~2 는 스킬 바, 3~6 은 아이템 칸(키 4~7)</summary>
        public readonly QuickslotInfo[] Quick = new QuickslotInfo[QuickSlots];

        public bool InParty => Party != null && Party.PartyId != 0 && Party.Members.Count > 0;
        public bool IsLeader => InParty && Party.LeaderId == CharId;

        public static SessionState FromAuth(S2C_AuthResult a, GameData data)
        {
            var c = a.Character;
            var s = new SessionState
            {
                CharId = c.CharId, Name = c.Name, FamilyId = c.FamilyId, Level = c.Level, Exp = c.Exp,
                Hp = c.Hp, Mp = c.Mp, MapId = c.MapId, Gold = c.Gold, Bp = c.Bp,
            };
            s.MaxMp = (int)System.Math.Round(data.Player.Mp(c.Level));
            s.MaxHp = c.Hp;
            s.Need = System.Math.Max(0, data.ExpToNext(c.Level));
            foreach (var i in a.Items) s.Items[i.ItemUid] = i;
            if (a.Quickslots != null)
                foreach (var q in a.Quickslots)
                    if (q.Slot < QuickSlots && q.Kind != QuickslotKind.Empty) s.Quick[q.Slot] = q;
            s.WeaponItemId = s.EquippedItemId(0);
            return s;
        }

        /// <summary>장비 칸의 아이템 (없으면 null)</summary>
        public ItemSlotInfo Equipped(int slot)
        {
            foreach (var i in Items.Values) if (i.Container == 1 && i.Slot == slot) return i;
            return null;
        }

        public int EquippedItemId(int slot) => Equipped(slot)?.ItemId ?? 0;

        /// <summary>가방 칸 (없으면 null)</summary>
        public ItemSlotInfo BagAt(int slot)
        {
            foreach (var i in Items.Values) if (i.Container == 0 && i.Slot == slot) return i;
            return null;
        }

        /// <summary>가방에 있는 그 아이템 개수 합 (퀵슬롯 표시)</summary>
        public int CountInBag(int itemId)
        {
            int n = 0;
            foreach (var i in Items.Values) if (i.Container == 0 && i.ItemId == itemId) n += i.Count;
            return n;
        }

        /// <summary>그 아이템의 가방 칸 하나 (사용할 때) — 개수가 적은 칸부터 써서 칸을 빨리 비움</summary>
        public ItemSlotInfo FirstInBag(int itemId)
        {
            ItemSlotInfo best = null;
            foreach (var i in Items.Values)
                if (i.Container == 0 && i.ItemId == itemId && (best == null || i.Count < best.Count)) best = i;
            return best;
        }

        public void ApplyDelta(S2C_InventoryDelta d)
        {
            foreach (var uid in d.Removed) { Items.Remove(uid); Extras.Forget(uid); }
            foreach (var c in d.Changed)
            {
                // 설명창 캐시: 없어진 칸 · 새 칸 · 다른 아이템이 된 칸은 다시 물음 (자리만 옮긴 칸은 그대로)
                if (!Items.TryGetValue(c.ItemUid, out var was) || was.ItemId != c.ItemId || c.Count <= 0) Extras.Forget(c.ItemUid);
                if (c.Count <= 0) Items.Remove(c.ItemUid);
                else Items[c.ItemUid] = c;
            }
            WeaponItemId = EquippedItemId(0);
        }
    }
}
