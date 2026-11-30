using System.Linq;
using GhostX.Shared.Data;
using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

/// <summary>W10: 드롭 굴림·골드 나누기·가방 칸 계산 (고정 시드)</summary>
public class ItemRulesTests
{
    static GameData Data()
    {
        var d = TestRepo.Root();
        return GameData.LoadFromDirectory(Path.Combine(d!.FullName, "data"));
    }

    [Fact]
    public void Group_chance_and_weights_follow_drops_csv_over_many_rolls()
    {
        var data = Data();
        // QA-43 (2026-11-30): 1001 = 원작 미궁의 미글(10010008) — MVP 손 드롭표 대신 원작 한국판 서버 드롭(도감):
        //   그룹1 장비 11종 2% (0.1818% × 11) · 그룹2 시드 3종 3% (drop_plus). HP·GP 음식은 원작 확률 0 → 없음
        var a = data.Monsters[1001];
        var g1Items = a.Drops.Single(g => g.Group == 1).Entries.Select(e => e.ItemId).ToHashSet();
        var g2Items = a.Drops.Single(g => g.Group == 2).Entries.Select(e => e.ItemId).ToHashSet();
        Assert.Equal((11, 3), (g1Items.Count, g2Items.Count));
        var rng = new Random(1234);
        int n = 40000, g1 = 0, g2 = 0;
        for (int i = 0; i < n; i++)
        {
            var got = DropRoller.Roll(a, rng);
            int c1 = got.Count(x => g1Items.Contains(x.ItemId)), c2 = got.Count(x => g2Items.Contains(x.ItemId));
            Assert.True(c1 <= 1 && c2 <= 1);   // 그룹당 최대 1개
            g1 += c1; g2 += c2;
            Assert.DoesNotContain(got, x => x.ItemId is 100010001 or 100020001);
        }
        Assert.InRange(g1 / (double)n, 0.017, 0.023);
        Assert.InRange(g2 / (double)n, 0.026, 0.034);
    }

    [Fact]
    public void Boss_always_drops_guaranteed_groups_and_multiplier_and_override_apply()
    {
        var data = Data();
        var boss = data.Monsters[1004];
        // QA-43 (2026-11-30): 1004 = 원작 미궁의 모스키(10010060) 원작 드롭 — 그룹1 강화 50% (1~2개) · 그룹2 장비 20% · 그룹3 시드 15%
        Assert.Equal(new[] { 0.5f, 0.2f, 0.15f }, boss.Drops.OrderBy(g => g.Group).Select(g => g.Chance));
        // 모든 그룹 확률을 1 로 덮어쓰면 그룹마다 정확히 하나, 강화 그룹 개수는 원작 1~2
        var all = DropRoller.Roll(boss, new Random(7), 1f, g => 1f);
        Assert.Equal(boss.Drops.Count, all.Count);
        var enh = boss.Drops.Single(g => g.Group == 1).Entries.Select(e => e.ItemId).ToHashSet();
        Assert.Contains(all, x => enh.Contains(x.ItemId) && x.Count >= 1 && x.Count <= 2);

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

        // 처치 BP (2026-11-25: PvP 없음, BP = 사냥): [min, max] 균등 + 배율. monsters.csv 보스 1004 (원작 Lv12) = 10~30 (B안)
        Assert.Equal(10, boss.BpMin);
        Assert.Equal(30, boss.BpMax);
        var seen = new HashSet<int>();
        for (int i = 0; i < 400; i++) { var b = DropRoller.RollBp(3, 6, new Random(i)); Assert.InRange(b, 3, 6); seen.Add(b); }
        Assert.Equal(4, seen.Count);   // 최소·최대 둘 다 나옴 (양 끝 포함)
        Assert.InRange(DropRoller.RollBp(3, 6, new Random(1), 2f), 6, 12);
        Assert.Equal(0, DropRoller.RollBp(0, 0, new Random(1)));
        Assert.Equal(5, DropRoller.RollBp(5, 5, new Random(1)));
    }

    [Fact]
    public void Bag_planner_stacks_first_then_uses_lowest_free_slots()
    {
        var data = Data();
        var potion = data.Items[100010001];   // 원작 삼각김밥 stack 99 (2026-11-30 사용자: 겹치는 아이템 최대 99 — 원작 묶음 20)
        var armor = data.Items[2201];    // stack 1
        var bag = new List<BagPlanner.Slot>
        {
            new() { ItemUid = 10, ItemId = 100010001, SlotIndex = 0, Count = 95 },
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
    public void Genova_npc_dialog_and_shop_are_original()
    {
        // 원작 한국판 interface/10.xml + 도감 상점 (15-NPC_제노바.md)
        var data = Data();
        var n = data.Npcs[10];
        Assert.Equal(("제노바", 124, "n00004"), (n.Name, n.MapId, n.Model));
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 }, n.Dialogs.Select(d => d.Code));
        Assert.Equal("petmenu", n.Dialogs.Single(d => d.Code == 1).Kind);
        Assert.Equal(3, n.Dialogs.Single(d => d.Code == 4).Pages.Count);
        // Lv1: [요괴병기](reqlv 5) 안 보이고 "고장" 대화(dellv 5) 보임 · Lv5 는 반대
        Assert.False(n.Dialogs.Single(d => d.Code == 1).VisibleAt(1));
        Assert.True(n.Dialogs.Single(d => d.Code == 5).VisibleAt(4));
        Assert.False(n.Dialogs.Single(d => d.Code == 5).VisibleAt(5));
        Assert.Equal(new[] { (130000001, 12L), (130000100, 1200L), (130010000, 120000L) },
            n.Shops[2].Select(s => (s.ItemId, s.Price)));
        Assert.All(n.Shops[2], s => Assert.Equal(ShopCurrency.Gold, s.Currency));
        Assert.All(n.Shops[10], s => Assert.Equal(ShopCurrency.Bp, s.Currency));
    }

    [Fact]
    public void Town_is_original_120_with_portal()
    {
        var data = Data();
        // 마을 = 쇼핑타운 120 (포털 있음) + 문으로 들어가는 실내 맵 121·128·129 (포털 없음, 2026-11-25 원작 출구 이동)
        // + 기지 안 루나 연구소 124 (2026-11-26 NPC 제노바 — 15-NPC_제노바.md)
        // + 기지 안 루나의 방 122 (2026-11-28 MAPUI — 퀘스트 800 수락 NPC 루나)
        var towns = data.Maps.Values.Where(m => m.Kind == MapKind.Town).OrderBy(m => m.Id).ToList();
        // 2단계 콘텐츠로 실내 마을이 계속 늘어남(123 의료실 · 극장 · 빼마사원 …, 2026-11-29 C1) → 처음 여섯이 들어 있는지만 (전체 목록 고정은 안 함)
        Assert.Subset(towns.Select(m => m.Id).ToHashSet(), new[] { 120, 121, 122, 124, 128, 129 }.ToHashSet());
        Assert.All(towns.Skip(1), m => Assert.Equal(0f, m.PortalRadius));
        var town = towns[0];
        Assert.Equal(120, town.Id);
        Assert.Equal(-53.5f, town.SpawnX);
        Assert.Equal((-66.25f, -33.0f, 7f), (town.PortalX, town.PortalZ, town.PortalRadius));
        Assert.Equal(0f, data.Maps[10010004].PortalRadius);
    }
}
