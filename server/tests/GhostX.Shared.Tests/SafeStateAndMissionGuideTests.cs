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

    /// <summary>
    /// 2026-11-30 사용자 결정: 시티맵 잠긴 미션 열림 조건 안내 (MissionRules.LockOf). 미션 6 limit 11 「기다림의 미학 (히든퀘)」 ← 선행 14 ← 13 ← …
    /// </summary>
    [Fact]
    public void Mission6_lock_follows_limit_quest_chain()
    {
        var d = Repo();
        var m6 = d.Missions[6];
        Assert.Equal(11, m6.LimitQuest);
        Assert.Equal(14, d.Quests[11].ReqQuest);
        Assert.True(d.Quests[11].AcceptPhone);

        // 아무것도 안 함 · Lv1: 레벨 + limit 11 + 사슬 맨 앞 단계
        var a = MissionRules.LockOf(d, m6, 1, _ => false);
        Assert.True(a.Locked);
        Assert.Equal(m6.Level, a.NeedLevel);
        Assert.Equal(11, a.LimitQuest);
        Assert.Equal(0, a.MissingQuest);
        Assert.True(a.FirstQuest > 0 && d.Quests[a.FirstQuest].ReqQuest <= 0, "맨 앞 단계는 선행이 없는 퀘스트");

        // 13 까지 끝냄(14 남음): 먼저 할 것 = 14, 남은 퀘스트 2개 (14 · 11)
        var done = new HashSet<int>();
        for (int q = d.Quests[14].ReqQuest; q > 0; q = d.Quests[q].ReqQuest) done.Add(q);
        var b = MissionRules.LockOf(d, m6, m6.Level, done.Contains);
        Assert.Equal(0, b.NeedLevel);
        Assert.Equal(11, b.LimitQuest);
        Assert.Equal(14, b.FirstQuest);
        Assert.Equal(2, b.QuestsLeft);

        // 14 도 끝냄: 11 만 (선행 줄 없음)
        done.Add(14);
        var c = MissionRules.LockOf(d, m6, m6.Level, done.Contains);
        Assert.Equal(11, c.LimitQuest);
        Assert.Equal(0, c.FirstQuest);
        Assert.Equal(1, c.QuestsLeft);

        // 11 끝냄 + 레벨 충분 = 열림
        done.Add(11);
        Assert.False(MissionRules.LockOf(d, m6, m6.Level, done.Contains).Locked);
    }

    [Fact]
    public void Lock_matches_open_for_every_mission()
    {
        var d = Repo();
        foreach (var m in d.Missions.Values)
            foreach (int lv in new[] { 1, m.Level, 99 })
                foreach (var all in new[] { false, true })
                {
                    Func<int, bool> isDone = _ => all;
                    var lk = MissionRules.LockOf(d, m, lv, isDone);
                    Assert.Equal(!MissionRules.Open(m, lv, isDone), lk.Locked);
                    Assert.True(lk.MissingQuest == 0, $"미션 {m.Id} 열림 사슬에 quests.csv 에 없는 퀘스트 {lk.MissingQuest}");
                }
    }
}
