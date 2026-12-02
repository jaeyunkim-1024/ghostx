using GhostX.Shared.Data;

namespace GhostX.Shared.Tests;

/// <summary>
/// QA-40 (2026-11-30): 원작 클라 하드코딩 장면 트리거 — 맵 입장 줄(중국판 exe 0x5709c3: 맵 10122 → es7, 퀘스트 1 앞 대화) ·
/// 보스 처치 장면 표(0x5735b0, 23줄). 연결 줄이 있고, 장면 · 카메라 · 동작이 있고, 그 맵이 조립돼 있어야 재생된다.
/// </summary>
public class Qa40StorySceneTests
{
    static string DataDir()
    {
        var env = Environment.GetEnvironmentVariable("Data__Dir");
        if (!string.IsNullOrEmpty(env) && File.Exists(Path.Combine(env, "player.csv"))) return env;
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null)
        {
            var p = Path.Combine(d.FullName, "data");
            if (File.Exists(Path.Combine(p, "player.csv"))) return p;
            d = d.Parent;
        }
        throw new DirectoryNotFoundException("리포 data/ 폴더를 찾지 못함 (Data__Dir 환경 변수로 줄 수 있음)");
    }

    static CsvTable Csv(string name) => CsvTable.Parse(name, File.ReadAllText(Path.Combine(DataDir(), name)));

    [Fact]
    public void Map_enter_es7_and_boss_clear_scenes_are_linked_and_playable()
    {
        var d = GameData.LoadFromDirectory(DataDir());
        var links = Csv("quest_fx_scenes.csv").Rows
            .Select(r => (w: r.Str("when"), k: r.Int("key"), s: r.Int("scene"), c: r.Int("cond_quest"))).ToList();
        Assert.Contains(("map", 10122, 7, 1), links);
        var boss = links.Where(l => l.w == "bossclear").ToList();
        Assert.Equal(23, boss.Count);

        var sceneRows = Csv("event_scenes.csv").Rows.ToList();
        var scenes = sceneRows.ToDictionary(r => r.Int("scene"), r => r.Int("camera_keys"));
        var acts = Csv("event_scene_actions.csv").Rows.Select(r => r.Int("scene")).ToHashSet();
        // 원작 서버가 보내던 장면(0x591dd5) 86개 = when enter, 1차(한국판) 장면만 · 한국판 152장면 모두 어딘가에 연결 (튜토리얼 1~5 · 진화 8888 은 클라 코드)
        var enter = links.Where(l => l.w == "enter").ToList();
        // 86 − es902(캡슐 구출 이벤트, 조건 없음) − es79(배우 모델 원작에 없음) — QA-58 · − es51(228 수락) − es53(미션 11 클리어 다음) — #36 12-02
        Assert.Equal(82, enter.Select(l => l.s).Distinct().Count());
        Assert.DoesNotContain(enter, l => l.s == 902 || l.s == 79);
        var kr = sceneRows.Where(r => r.Str("origin") == "KR").Select(r => r.Int("scene")).ToHashSet();
        Assert.All(enter, l => Assert.Contains(l.s, kr));
        var linked = links.Select(l => l.s).ToHashSet();
        linked.UnionWith(new[] { 1, 2, 3, 4, 5, 8888, 79, 902 });   // 79 · 902 = 일부러 안 틈 (QA-58)
        Assert.Empty(kr.Where(s => !linked.Contains(s)).OrderBy(s => s));
        // 장면 전용 무대 맵 (es26 → 1953 · 미션 10/29 클리어 es43 → 906 · es150 → 26 · es39 → 90155 · es141 → 290229): 장면이 있고 무대 맵 걷는 칸 json 이 있음(조립 가능)
        var stages = Csv("scene_stage_maps.csv").Rows.Select(r => (s: r.Int("scene"), m: r.Int("stage_map"))).ToList();
        Assert.Equal(new[] { (26, 1953), (39, 90155), (43, 906), (53, 110323), (141, 290229), (150, 26) }, stages.OrderBy(x => x.s).ToArray());   // es53 = #36
        Assert.All(stages, st =>
        {
            Assert.True(scenes.ContainsKey(st.s), $"무대 맵 장면 {st.s} 없음");
            Assert.True(File.Exists(Path.Combine(DataDir(), "maps", $"map_{st.m}_walk.json")), $"무대 맵 {st.m} 걷는 칸 json 없음");
        });
        foreach (var l in links.Where(l => l.w == "map" || l.w == "bossclear" || l.w == "enter"))
        {
            Assert.True(scenes.TryGetValue(l.s, out var keys) && keys > 0, $"장면 {l.s} cam 키 없음");
            Assert.Contains(l.s, acts);
            Assert.True(d.Maps.ContainsKey(l.k), $"장면 {l.s} 의 맵 {l.k} 미조립");
            if (l.c != 0) Assert.True(d.Quests.ContainsKey(l.c), $"조건 퀘스트 {l.c} 없음");
        }
    }
}
