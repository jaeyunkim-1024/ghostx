using GhostX.Shared.Data;

namespace GhostX.Shared.Tests;

/// <summary>
/// FIN-B 2026-11-29: 1차 퀘스트 조사 성공 이벤트 장면 연결 (원작 Quest/trigger_cfg.xml &lt;escene&gt; — 27-이벤트장면_트리거_연출.md §1-3 · §2-3).
/// 원작 1차 퀘스트에 걸린 장면은 70 → 12 (미션 4 「뮈르: 감히 나의 계획을…」) · 248 → 50 (미션 12 「나: 별로 좋지 못했던 기억이…」) 두 개뿐.
/// 클라 재생(QuestFxRunner.RunSuccess → EventScenePlayer)이 쓰는 표가 다 있고, 조사 지점 맵이 조립돼 있어야 재생된다.
/// </summary>
public class FinbQuestSceneTests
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
    public void Phase1_trigger_escenes_70_12_and_248_50_are_linked_and_playable()
    {
        var dir = DataDir();
        var d = GameData.LoadFromDirectory(dir);
        var esc = Csv("quest_fx_triggers.csv").Rows
            .Where(r => r.Str("phase") == "success" && r.Str("kind") == "escene")
            .Select(r => (q: r.Int("quest"), s: r.Int("index")))
            .Where(x => d.Quests.TryGetValue(x.q, out var q) && q.Phase == 1)
            .OrderBy(x => x.q).ToArray();
        Assert.Equal(new[] { (70, 12), (248, 50) }, esc);

        var links = Csv("quest_fx_scenes.csv").Rows.Select(r => (w: r.Str("when"), k: r.Int("key"), s: r.Int("scene"))).ToHashSet();
        var scenes = Csv("event_scenes.csv").Rows.ToDictionary(r => r.Int("scene"), r => r.Int("camera_keys"));
        var acts = Csv("event_scene_actions.csv").Rows.Select(r => r.Int("scene")).ToHashSet();
        foreach (var (q, s) in esc)
        {
            Assert.Contains(("trigger", q, s), links);
            Assert.True(scenes.TryGetValue(s, out var keys) && keys > 0, $"장면 {s} cam 키 없음");
            Assert.Contains(s, acts);
            var tp = d.Quests[q].TriggerPoints.Where(t => t.HasPos).ToList();
            Assert.NotEmpty(tp);
            Assert.All(tp, t => Assert.True(d.Maps.ContainsKey(t.MapId), $"퀘스트 {q} 조사 지점 맵 {t.MapId} 미조립"));
        }
    }
}
