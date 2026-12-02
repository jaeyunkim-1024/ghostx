using System.Linq;
using GhostX.Shared.Data;
using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

/// <summary>
/// GitHub #29 (2026-12-02) 관리자 「몬스터 드롭」: 운영값 drop.{몬스터}.g{그룹}.w{아이템} = 그룹 안 아이템 weight (0 = 드롭 안 함).
/// 덮어쓴 아이템이 없는 그룹은 예전 정수 굴림 그대로(같은 시드 = 같은 결과).
/// </summary>
public class DropItemWeight29Tests
{
    static readonly GameData D = GameData.LoadFromDirectory(Path.Combine(TestRepo.Root()!.FullName, "data"));

    [Fact]
    public void No_weight_override_keeps_old_roll_sequence()
    {
        var m = D.Monsters[50026];   // 징벌의 앨리오 — 그룹 1(5종) · 2(11종) · 3(나무조각 1종)
        for (int seed = 0; seed < 300; seed++)
        {
            var a = DropRoller.Roll(m, new Random(seed), 1f, g => 1f);
            var b = DropRoller.Roll(m, new Random(seed), 1f, g => 1f, null, (g, item) => null);
            Assert.Equal(a.Select(x => (x.ItemId, x.Count)), b.Select(x => (x.ItemId, x.Count)));
        }
    }

    [Fact]
    public void Zero_weight_item_never_drops_and_others_share_the_group()
    {
        var m = D.Monsters[50026];
        var g1 = m.Drops.Single(g => g.Group == 1);
        var off = g1.Entries[0].ItemId;
        var others = g1.Entries.Skip(1).Select(e => e.ItemId).ToHashSet();
        var rng = new Random(29);
        var seen = new Dictionary<int, int>();
        int n = 20000;
        for (int i = 0; i < n; i++)
        {
            foreach (var s in DropRoller.Roll(m, rng, 1f, g => g == 1 ? 1f : 0f, null, (g, item) => g == 1 && item == off ? 0 : null))
            {
                Assert.NotEqual(off, s.ItemId);
                Assert.Contains(s.ItemId, others);
                seen[s.ItemId] = seen.GetValueOrDefault(s.ItemId) + 1;
            }
        }
        Assert.Equal(n, seen.Values.Sum());   // 그룹 확률 1 → 매번 남은 4종 중 하나
        foreach (var id in others) Assert.InRange(seen[id] / (double)n, 0.23, 0.27);   // 4종 같은 weight → 25%
    }

    [Fact]
    public void All_zero_group_never_drops()
    {
        var m = D.Monsters[50026];
        var rng = new Random(3);
        for (int i = 0; i < 2000; i++)
            Assert.Empty(DropRoller.Roll(m, rng, 1f, g => g == 3 ? 1f : 0f, null, (g, item) => g == 3 ? 0 : null));
    }

    [Fact]
    public void Fractional_weights_follow_ratio_and_group_chance_times_mult()
    {
        // 그룹 1 (5종, CSV weight 1) 중 첫 아이템만 weight 3 → 3/7, 나머지 1/7. 그룹 확률 0.5 × drop.mult 0.6 = 0.3
        var m = D.Monsters[50026];
        var g1 = m.Drops.Single(g => g.Group == 1);
        var first = g1.Entries[0].ItemId;
        var rng = new Random(1234);
        int n = 60000, got = 0, firstN = 0;
        for (int i = 0; i < n; i++)
        {
            foreach (var s in DropRoller.Roll(m, rng, 0.6f, g => g == 1 ? 0.5f : 0f, null, (g, item) => g == 1 && item == first ? 3.0 : null))
            {
                got++;
                if (s.ItemId == first) firstN++;
            }
        }
        Assert.InRange(got / (double)n, 0.29, 0.31);
        Assert.InRange(firstN / (double)got, 3.0 / 7 - 0.02, 3.0 / 7 + 0.02);
    }

    [Fact]
    public void Weight_override_respects_content_phase_filter()
    {
        // allowItem 으로 빠진 아이템은 weight 운영값이 있어도 안 나옴
        var m = D.Monsters[50026];
        var g1 = m.Drops.Single(g => g.Group == 1);
        var first = g1.Entries[0].ItemId;
        var rng = new Random(5);
        for (int i = 0; i < 3000; i++)
            Assert.DoesNotContain(DropRoller.Roll(m, rng, 1f, g => g == 1 ? 1f : 0f, id => id != first, (g, item) => item == first ? 100.0 : null), s => s.ItemId == first);
    }
}
