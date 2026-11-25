using GhostX.Shared.Data;
using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

/// <summary>W10: 드롭 굴림·골드 나누기·가방 칸 계산 (고정 시드)</summary>
public class ItemRulesTests
{
    static GameData Data()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "data", "player.csv"))) d = d.Parent;
        return GameData.LoadFromDirectory(Path.Combine(d!.FullName, "data"));
    }

    [Fact]
    public void Group_chance_and_weights_follow_drops_csv_over_many_rolls()
    {
        var data = Data();
        var a = data.Monsters[1001];   // 그룹1 40% (물약 70/30), 그룹2 4%, 그룹3 10%
        var rng = new Random(1234);
        int n = 20000, g1 = 0, hp = 0, mat = 0;
        for (int i = 0; i < n; i++)
        {
            var got = DropRoller.Roll(a, rng);
            var potions = got.Where(x => x.ItemId is 2001 or 2002).ToList();
            if (potions.Count > 0) { g1++; if (potions[0].ItemId == 2001) hp++; }
            mat += got.Count(x => x.ItemId == 2901);
            Assert.True(got.Count(x => x.ItemId is 2001 or 2002) <= 1);   // 그룹당 최대 1개
        }
        Assert.InRange(g1 / (double)n, 0.38, 0.42);
        Assert.InRange(hp / (double)g1, 0.67, 0.73);
        Assert.InRange(mat / (double)n, 0.09, 0.11);
    }

    [Fact]
    public void Boss_always_drops_guaranteed_groups_and_multiplier_and_override_apply()
    {
        var data = Data();
        var boss = data.Monsters[1004];
        var got = DropRoller.Roll(boss, new Random(7));
        Assert.Contains(got, x => x.ItemId == 2001 && x.Count == 5);   // 그룹1 100% 체력×5
        Assert.Contains(got, x => x.ItemId == 2901 && x.Count == 5);   // 그룹4 100% 재료×5

        // drop.mult = 0 → 100% 그룹도 0 (배율이 곱해짐)
        Assert.Empty(DropRoller.Roll(boss, new Random(7), chanceMul: 0f));
        // 설계 06 §4-8 순서: CSV → 몬스터별 덮어쓰기 → 전체 배율. 그룹 3(30%)만 1로, 나머지는 0 으로 덮어씀 → 그룹 3 만
        var only3 = DropRoller.Roll(boss, new Random(7), 1f, g => g == 3 ? 1f : 0f);
        Assert.Single(only3);
        // 덮어쓴 값에도 전체 배율이 곱해짐 → 0 배율이면 덮어쓴 그룹도 안 나옴
        Assert.Empty(DropRoller.Roll(boss, new Random(7), 0f, g => g == 3 ? 1f : (float?)null));

        // 골드 범위·배율
        for (int i = 0; i < 200; i++) Assert.InRange(DropRoller.RollGold(boss, new Random(i)), 150, 200);
        Assert.InRange(DropRoller.RollGold(boss, new Random(1), 2f), 300, 400);
        Assert.Equal(new[] { 4, 3, 3 }, DropRoller.Split(10, 3));
    }

    [Fact]
    public void Bag_planner_stacks_first_then_uses_lowest_free_slots()
    {
        var data = Data();
        var potion = data.Items[2001];   // stack 99
        var armor = data.Items[2201];    // stack 1
        var bag = new List<BagPlanner.Slot>
        {
            new() { ItemUid = 10, ItemId = 2001, SlotIndex = 0, Count = 95 },
            new() { ItemUid = 11, ItemId = 2201, SlotIndex = 1, Count = 1 },
        };

        var plan = BagPlanner.PlanAdd(bag, potion, 10)!;
        Assert.Equal(2, plan.Count);
        Assert.Equal((10L, 99, 4), (plan[0].ItemUid, plan[0].NewCount, plan[0].Added));
        Assert.Equal((0L, 2, 6), (plan[1].ItemUid, plan[1].SlotIndex, plan[1].Added));

        var armorPlan = BagPlanner.PlanAdd(bag, armor, 2)!;
        Assert.Equal(new[] { 2, 3 }, armorPlan.Select(o => o.SlotIndex));

        // 가득 찬 가방 → null (일부만 넣지 않음)
        var full = Enumerable.Range(0, BagPlanner.BagSlots).Select(i => new BagPlanner.Slot { ItemUid = i + 1, ItemId = 2201, SlotIndex = i, Count = 1 }).ToList();
        Assert.Null(BagPlanner.PlanAdd(full, armor, 1));
        Assert.Null(BagPlanner.FirstFreeSlot(full));
        Assert.Equal(BagPlanner.EquipWeapon, BagPlanner.EquipSlotOf(data.Items[30001]));
        Assert.Equal(-1, BagPlanner.EquipSlotOf(potion));
    }

    [Fact]
    public void Town_is_original_120_with_portal()
    {
        var data = Data();
        var town = data.Maps.Values.Single(m => m.Kind == MapKind.Town);
        Assert.Equal(120, town.Id);
        Assert.Equal(-53.5f, town.SpawnX);
        Assert.Equal((-66.25f, -33.0f, 7f), (town.PortalX, town.PortalZ, town.PortalRadius));
        Assert.Equal(0f, data.Maps[101].PortalRadius);
    }
}
