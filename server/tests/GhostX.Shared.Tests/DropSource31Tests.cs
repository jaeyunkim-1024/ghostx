using System.Linq;
using GhostX.Shared.Data;
using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

/// <summary>
/// GitHub #31 (2026-12-02): 아이템 설명 · 요괴병기 생성 재료에 「얻는 곳」(드롭 몬스터 이름 Lv · 맵/미션 이름) — 역조회 DropSourceRules.
/// </summary>
public class DropSource31Tests
{
    static readonly GameData D = GameData.LoadFromDirectory(Path.Combine(TestRepo.Root()!.FullName, "data"));

    [Fact]
    public void Wood_piece_comes_only_from_punishment_alio_in_mission5()
    {
        var src = DropSourceRules.Of(D, 170032017, 1);   // 앨리오의 나무조각
        var s = Assert.Single(src);
        Assert.Equal("징벌의 앨리오", s.Name);
        Assert.Equal(13, s.Level);
        Assert.Equal(new[] { "미션5 '루나 구출작전'" }, s.Places);   // 50101 · 50103 = 같은 미션 → 한 번만
        Assert.DoesNotContain(src, x => x.Name == "앨리오");          // 강남 일반 앨리오(26)는 안 떨어뜨림
        Assert.Equal(new[] { "징벌의 앨리오 Lv13 · 미션5 '루나 구출작전'" }, DropSourceRules.Lines(D, 170032017, 1));
    }

    [Fact]
    public void Field_map_is_quoted_map_name()
    {
        Assert.Equal("'지하철 역사'", DropSourceRules.PlaceLabel(D, 101, 1));
        Assert.Equal("미션5 '루나 구출작전'", DropSourceRules.PlaceLabel(D, 50101, 1));
        Assert.Null(DropSourceRules.PlaceLabel(D, 987654321, 1));
    }

    [Fact]
    public void Unplaced_and_out_of_phase_monsters_are_excluded()
    {
        var placed = D.Spawns.Where(s => s.Count > 0).Select(s => s.MonsterId).ToHashSet();
        var items = D.Monsters.Values.SelectMany(m => m.Drops).SelectMany(g => g.Entries).Select(e => e.ItemId).Distinct().Take(400).ToList();
        foreach (var item in items)
            foreach (var s in DropSourceRules.Of(D, item, 1))
            {
                var mobs = D.Monsters.Values.Where(m => m.Name == s.Name && m.Level == s.Level).ToList();
                Assert.Contains(mobs, m => m.Phase <= 1 && placed.Contains(m.Id));
                Assert.NotEmpty(s.Places);
                Assert.All(s.Places, p => Assert.Matches("'.+'$", p));
            }
    }

    [Fact]
    public void Phase2_mission_places_are_hidden_in_phase1()
    {
        var p2 = D.Missions.Values.Where(m => m.Phase == 2).SelectMany(m => m.Maps).Select(x => x.MapId).Where(D.Maps.ContainsKey).ToList();
        foreach (var mapId in p2)
        {
            Assert.Null(DropSourceRules.PlaceLabel(D, mapId, 1));
            Assert.NotNull(DropSourceRules.PlaceLabel(D, mapId, 2));
        }
    }

    [Fact]
    public void Lines_cap_mobs_and_places_without_rates()
    {
        // 떨어뜨리는 몬스터가 가장 많은 아이템 — 줄 수 상한 + "외 N종", 숫자 % 없음
        var item = D.Monsters.Values.SelectMany(m => m.Drops).SelectMany(g => g.Entries).Select(e => e.ItemId).Distinct()
            .OrderByDescending(i => DropSourceRules.Of(D, i, 1).Count).First();
        int n = DropSourceRules.Of(D, item, 1).Count;
        Assert.True(n > 3);
        var lines = DropSourceRules.Lines(D, item, 1);
        Assert.Equal(4, lines.Count);
        Assert.Equal($"외 {n - 3}종", lines[3]);
        Assert.All(lines, l => Assert.DoesNotContain("%", l));
        Assert.Empty(DropSourceRules.Lines(D, 1, 1));   // 아무도 안 떨어뜨림
    }
}
