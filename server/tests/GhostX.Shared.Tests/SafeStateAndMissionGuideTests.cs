using System.Globalization;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

/// <summary>
/// 2026-11-30 사용자 피드백:
///  (1) 「퀘스트창 · 컷신 · 진화 장면 중 몬스터에 맞아 죽음」 — 대화 · 장면 보호 상한 (SafeStateRules, 프로토콜 33 C2S_SafeState)
///  (2) 「첫 퀘스트에서 죽으니까 메인퀘가 날라갔다」 — 미션 실패 뒤 진행창 미션 안내 (MissionRules.GuideListed, 원작 0x70bad0)
/// </summary>
public class SafeStateAndMissionGuideTests
{
    static DirectoryInfo Root()
    {
        var d = TestRepo.Root();
        Assert.True(d != null, "리포 data/ 폴더를 찾지 못함");
        return d!;
    }

    static GameData Repo()
    {
        var d = Root();
        return GameData.LoadAndValidate(n => { var p = Path.Combine(d.FullName, "data", n); return File.Exists(p) ? File.ReadAllText(p) : null; });
    }

    [Fact]
    public void Scene_cap_covers_longest_original_scene()
    {
        // event_scenes.csv scenetime 최대 = SafeStateRules.LongestSceneSeconds (장면이 길어지면 상한도 올려야 함)
        double longest = 0;
        bool header = true;
        foreach (var line in File.ReadAllLines(Path.Combine(Root().FullName, "data", "event_scenes.csv")))
        {
            if (line.Length == 0 || line.StartsWith('#')) continue;
            if (header) { header = false; continue; }
            longest = Math.Max(longest, double.Parse(line.Split(',')[2], CultureInfo.InvariantCulture));
        }
        Assert.True(longest > 0);
        Assert.True(SafeStateRules.LongestSceneSeconds >= longest, $"가장 긴 장면 {longest}초 > 상한 기준 {SafeStateRules.LongestSceneSeconds}초");
        Assert.Equal(SafeStateRules.SceneMaxSeconds, SafeStateRules.SceneSeconds((float)longest + 100f));   // 상한으로 자름
        Assert.Equal(SafeStateRules.SceneMaxSeconds, SafeStateRules.SceneSeconds((float)longest));          // 가장 긴 장면도 끝까지
        Assert.True(SafeStateRules.SceneSeconds(SafeStateRules.EvolveSceneSeconds) >= SafeStateRules.EvolveSceneSeconds + SafeStateRules.SceneSlackSeconds);
    }

    [Fact]
    public void Scene_seconds_rejects_bad_values()
    {
        float min = SafeStateRules.LockMinSeconds + SafeStateRules.SceneSlackSeconds;
        Assert.Equal(min, SafeStateRules.SceneSeconds(float.NaN));
        Assert.Equal(min, SafeStateRules.SceneSeconds(float.PositiveInfinity));
        Assert.Equal(min, SafeStateRules.SceneSeconds(-5f));
        Assert.Equal(min, SafeStateRules.SceneSeconds(0.5f));
        Assert.True(SafeStateRules.TalkMaxSeconds > 0 && SafeStateRules.SceneGrantCount > 0);
    }

    [Fact]
    public void Safe_state_message_registered_at_0x010F()
    {
        Assert.Equal((ushort)0x010F, MessageRegistry.IdOf(typeof(C2S_SafeState)));
        Assert.True(GxVersion.Protocol >= 33);
    }

    [Fact]
    public void Mission1_guide_listed_after_failure_until_cleared()
    {
        var d = Repo();
        var m1 = d.Missions[1];
        // 튜토리얼 직후(Lv1, 완료 없음) 미션 1 에서 죽어 후송 — 퀘스트 1 · 2 가 남아 있어도 진행창 미션 안내에 미션 1
        Assert.True(MissionRules.GuideListed(m1, 1, _ => false));
        // 퀘스트 1 완료 · 2 진행 중(모더니아 사례)도 그대로
        Assert.True(MissionRules.GuideListed(m1, 3, q => q == 1));
        // 클리어 퀘스트(ok_quest 10)를 끝내면 안내에서 빠짐
        Assert.False(MissionRules.GuideListed(m1, 3, q => q == m1.OkQuest));
        // 들어갈 수 없는 미션(레벨 · 선행 퀘스트)은 안내 안 함 — 서버 OnMissionStart 와 같은 규칙(Open)
        var m2 = d.Missions[2];
        Assert.False(MissionRules.GuideListed(m2, 1, _ => false));
    }
}
