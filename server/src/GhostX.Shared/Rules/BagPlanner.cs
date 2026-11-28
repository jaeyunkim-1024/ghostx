using System;
using System.Collections.Generic;
using System.Linq;
using GhostX.Shared.Data;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 가방 칸 계산 (설계 06 §2-2: 가방 0~89(2026-11-28 결정, 처음 0~29), 장비 0무기 1방어구 2장신구). 같은 아이템은 stack 까지 기존 칸에 먼저 쌓고, 남으면 빈 칸(번호 작은 순).
    /// 서버가 줍기 전에 계획하고(DB 반영), 클라도 같은 규칙으로 미리 보여 줄 수 있다.
    /// </summary>
    public static class BagPlanner
    {
        /// <summary>
        /// 가방 칸 0~89 = 한 쪽 30칸(6줄 × 5열) × 탭 Ⅰ·Ⅱ·Ⅲ (사용자 결정 2026-11-28 N2 · B1 — 모든 캐릭터 처음부터 90칸, 가방 확장 없음).
        /// 원작 한국판은 한 쪽 25칸 + 탭 Ⅱ(캐시) — 31-가방_창.md §2 · 25-NPC_기능.md §4-2
        /// </summary>
        public const int BagSlots = 90;
        /// <summary>가방 창 한 쪽(탭 하나) 칸 수</summary>
        public const int BagPageSlots = 30;
        /// <summary>장비 칸: 0 활성 요괴병기 · 리메이크 방어구 = 상의 칸 12 · 장신구 = 악세서리 칸 16 (2026-11-28 EQUIP — 원작 10칸은 EquipRules, migration 010 이 옛 1·2 를 옮김)</summary>
        public const int EquipWeapon = 0, EquipArmor = EquipRules.SlotJacket, EquipAccessory = EquipRules.SlotAccessory;
        /// <summary>데리고 다니는 대기 요괴병기 칸 (장비 container 1 안의 칸 번호). 스탯·스킬에는 안 들어감 — 활성(EquipWeapon) 하나만</summary>
        public const int WeaponWait1 = 3, WeaponWait2 = 4;
        public static bool IsWaitSlot(int slot) => slot == WeaponWait1 || slot == WeaponWait2;

        public sealed class Slot
        {
            public long ItemUid { get; set; }
            public int ItemId { get; set; }
            public int SlotIndex { get; set; }
            public int Count { get; set; }
        }

        /// <summary>한 칸에 대한 변경: 기존 칸 개수 증가(ItemUid != 0) 또는 새 칸(ItemUid == 0)</summary>
        public sealed class Op
        {
            public long ItemUid { get; set; }
            public int SlotIndex { get; set; }
            public int ItemId { get; set; }
            public int NewCount { get; set; }
            public int Added { get; set; }
        }

        /// <summary>itemId × count 를 가방에 넣는 계획. 다 못 넣으면 null (일부만 넣지 않음)</summary>
        public static List<Op>? PlanAdd(IEnumerable<Slot> bag, ItemDef item, int count)
        {
            if (count <= 0) return new List<Op>();
            var stack = Math.Max(1, item.Stack);
            var slots = bag.ToList();
            var ops = new List<Op>();
            var left = count;

            if (stack > 1)
            {
                foreach (var s in slots.Where(s => s.ItemId == item.Id && s.Count < stack).OrderBy(s => s.SlotIndex))
                {
                    var add = Math.Min(stack - s.Count, left);
                    ops.Add(new Op { ItemUid = s.ItemUid, SlotIndex = s.SlotIndex, ItemId = item.Id, NewCount = s.Count + add, Added = add });
                    left -= add;
                    if (left == 0) return ops;
                }
            }

            var used = new HashSet<int>(slots.Select(s => s.SlotIndex));
            for (int i = 0; i < BagSlots && left > 0; i++)
            {
                if (used.Contains(i)) continue;
                var add = Math.Min(stack, left);
                ops.Add(new Op { ItemUid = 0, SlotIndex = i, ItemId = item.Id, NewCount = add, Added = add });
                used.Add(i);
                left -= add;
            }
            return left == 0 ? ops : null;
        }

        public static int? FirstFreeSlot(IEnumerable<Slot> bag)
        {
            var used = new HashSet<int>(bag.Select(s => s.SlotIndex));
            for (int i = 0; i < BagSlots; i++) if (!used.Contains(i)) return i;
            return null;
        }

        /// <summary>장비 아이템 → 장비 칸 (장비가 아니면 -1)</summary>
        public static int EquipSlotOf(ItemDef item) => item.Type switch
        {
            ItemType.Weapon => EquipWeapon,
            ItemType.Armor => EquipArmor,
            ItemType.Accessory => EquipAccessory,
            _ => -1,
        };
    }
}
