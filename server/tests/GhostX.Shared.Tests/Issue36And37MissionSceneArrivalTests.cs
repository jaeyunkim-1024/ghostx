using System.Text.Json;
using GhostX.Shared.Data;

namespace GhostX.Shared.Tests;

/// <summary>
/// 이슈 #36 · #37 (2026-12-02 사용자 「추천대로 수정」 확정, 01.Rebuild/00.설계/미션9-14_검수.md) 회귀:
/// #36 미션 9~13 이벤트 장면을 대사 · 배우 자리에 맞는 방 · 때로 (es42 → 100906 · es46 → 110904 · es48 → 111904 · es49 → 110011 · es51 → 228 수락 · es53 → 미션 11 클리어 장면 다음 · es58 → 130321).
/// #37 미션 14 기관실 1016 입장 자리가 보스 플리전드 자리와 겹치지 않고 보스에서 먼 걷는 칸.
/// </summary>
public class Issue36And37MissionSceneArrivalTests
{
    static string DataDir() => Path.Combine((TestRepo.Root() ?? throw new DirectoryNotFoundException("리포 data/ 폴더를 찾지 못함")).FullName, "data");

    static CsvTable Csv(string name) => CsvTable.Parse(name, File.ReadAllText(Path.Combine(DataDir(), name)));

    [Fact]
    public void Issue36_scenes_follow_dialog_rooms()
    {
        var links = Csv("quest_fx_scenes.csv").Rows.Select(r => (w: r.Str("when"), k: r.Int("key"), s: r.Int("scene"))).ToList();
        (string, int)[] Where(int scene) => links.Where(l => l.s == scene).Select(l => (l.w, l.k)).ToArray();
        Assert.Equal(new[] { ("enter", 100906) }, Where(42));   // 미션 10 비샤포 (배우 자리 = 100906 비샤포 자리)
        Assert.Equal(new[] { ("enter", 110904) }, Where(46));   // 첫 뮈르 전투 (224)
        Assert.Equal(new[] { ("enter", 111904) }, Where(48));   // 두 번째 뮈르 전투 · 모야군 (226)
        Assert.Equal(new[] { ("enter", 110011) }, Where(49));   // 깨어남
        Assert.Equal(new[] { ("accept", 228) }, Where(51));     // 228 조사 직전
        Assert.Equal(new[] { ("mission", 11) }, Where(53));     // 미션 11 클리어 뒤 양호실
        Assert.Equal(new[] { ("enter", 130321) }, Where(58));   // 미션 13 첫 방

        // 같은 방 여러 장면이 남아 재입장 때만 나오는 일이 이 방들에선 없음 (111904 · 110011 · 100906 · 110904 은 장면 하나)
        foreach (var map in new[] { 100906, 110904, 111904, 110011 })
            Assert.Single(links, l => l.w == "enter" && l.k == map);

        // 미션 11: 클리어 장면 es52 가 먼저(첫 줄 = 클라 SceneFor), es53 이 다음 줄(클라 MissionFollowScenes)
        var m11 = links.Where(l => l.w == "mission" && l.k == 11).Select(l => l.s).ToArray();
        Assert.Equal(new[] { 52, 53 }, m11);
        // es53 무대 = 110323 의무실 (클리어는 110013 에서 나므로 장면 동안 불러옴)
        var stage = Csv("scene_stage_maps.csv").Rows.ToDictionary(r => r.Int("scene"), r => r.Int("stage_map"));
        Assert.Equal(110323, stage[53]);
        // 수락 장면은 퀘스트마다 하나
        Assert.Single(links, l => l.w == "accept" && l.k == 228);
    }

    [Fact]
    public void Issue37_engine_room_arrival_is_away_from_boss()
    {
        var d = GameData.LoadFromDirectory(DataDir());
        var m = d.Maps[1016];
        var boss = Assert.Single(d.Spawns, s => s.MapId == 1016);
        float dist = MathF.Sqrt((m.SpawnX - boss.X) * (m.SpawnX - boss.X) + (m.SpawnZ - boss.Z) * (m.SpawnZ - boss.Z));
        Assert.True(dist >= 10f, $"1016 입장 자리 ({m.SpawnX}, {m.SpawnZ}) 가 보스 ({boss.X}, {boss.Z}) 와 {dist:F2}m — 10m 이상 떨어져야 함");
        Assert.Equal(270f, m.Dir);   // 보스(−x) 쪽을 봄

        using var j = JsonDocument.Parse(File.ReadAllText(Path.Combine(DataDir(), "maps", "map_1016_walk.json")));
        bool inside = j.RootElement.GetProperty("rects").EnumerateArray().Any(r =>
            m.SpawnX >= r.GetProperty("x0").GetSingle() + 0.5f && m.SpawnX <= r.GetProperty("x1").GetSingle() - 0.5f &&
            m.SpawnZ >= r.GetProperty("z0").GetSingle() + 0.5f && m.SpawnZ <= r.GetProperty("z1").GetSingle() - 0.5f);
        Assert.True(inside, $"1016 입장 자리 ({m.SpawnX}, {m.SpawnZ}) 가 걷는 칸 0.5m 안쪽이 아님");
    }
}
