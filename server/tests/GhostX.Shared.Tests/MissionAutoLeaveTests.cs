using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

/// <summary>
/// 미션 클리어 뒤 자동 나가기 (사용자 결정 2026-11-30, 30-미션_진행.md §5): 서버 보증 시간(MissionRules.AutoLeaveFallbackSeconds)이
/// 미션 방에서 트는 어떤 장면 흐름도 끊지 않는지 — 보스 처치 장면 + 클리어 장면(scenetime, event_scenes.csv) + 결과 연출 + 결과 창 + 랭킹2 + 페이드 + 여유 10초
/// </summary>
public class MissionAutoLeaveTests
{
    static IEnumerable<string[]> Rows(string file)
    {
        var dir = Path.Combine(TestRepo.Root()!.FullName, "data");
        bool header = true;
        foreach (var line in File.ReadAllLines(Path.Combine(dir, file)))
        {
            if (line.StartsWith('#') || line.Length == 0) continue;
            if (header) { header = false; continue; }
            yield return line.Split(',');
        }
    }

    [Fact]
    public void Fallback_outlasts_longest_scene_flow()
    {
        var sceneTime = Rows("event_scenes.csv").ToDictionary(r => r[0], r => double.Parse(r[2], System.Globalization.CultureInfo.InvariantCulture));
        var missionOfMap = new Dictionary<string, string>();
        foreach (var r in Rows("mission_maps.csv")) missionOfMap.TryAdd(r[2], r[0]);
        var boss = new Dictionary<string, double>();
        var clear = new Dictionary<string, double>();
        foreach (var r in Rows("quest_fx_scenes.csv"))
        {
            Assert.True(sceneTime.ContainsKey(r[2]), $"장면 {r[2]} 이 event_scenes.csv 에 없음");
            if (r[0] == "mission") clear[r[1]] = clear.GetValueOrDefault(r[1]) + sceneTime[r[2]];   // #36: 같은 미션 둘째 줄부터 = 클리어 장면 다음에 이어 틂 (미션 11 = es52 + es53)
            else if (r[0] == "bossclear")
            {
                var m = missionOfMap.TryGetValue(r[1], out var mm) ? mm : r[1];   // 키가 미션 번호인 줄(1001)도 있음
                boss[m] = Math.Max(boss.GetValueOrDefault(m), sceneTime[r[2]]);
            }
        }
        double longest = boss.Keys.Union(clear.Keys).Max(m => boss.GetValueOrDefault(m) + clear.GetValueOrDefault(m));
        const double fades = (0.35 + 0.45) * 2;   // QuestFxRunner FadeOutSeconds + FadeInSeconds, 장면 둘
        double need = longest + MissionRules.ResultSceneSeconds + MissionRules.ResultAutoOkSeconds + MissionRules.Ranking2AutoCloseSeconds + fades + 10;
        Assert.True(MissionRules.AutoLeaveFallbackSeconds >= need, $"서버 보증 {MissionRules.AutoLeaveFallbackSeconds}초 < 필요 {need:F1}초 (가장 긴 장면 합 {longest}초)");
    }
}
