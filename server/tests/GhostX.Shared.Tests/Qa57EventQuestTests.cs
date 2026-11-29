using GhostX.Shared.Data;

namespace GhostX.Shared.Tests;

/// <summary>
/// QA-57 (2026-11-30): 원작 기간 한정 시즌 이벤트 퀘스트(크리스마스 사슬 839~843 · 사본 1986~1990)는 1차에서 새로 받을 수 없음 (quests.csv event · QuestRules.CanAccept).
/// 다른 퀘스트의 선행 · 진행 · 다음으로 쓰이지 않아 본 이야기 사슬이 끊기지 않음.
/// </summary>
public class Qa57EventQuestTests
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

    sealed class EmptyBook : GhostX.Shared.Rules.QuestRules.IQuestBook
    {
        public bool IsDone(int quest) => false;
        public GhostX.Shared.Net.QuestState StateOf(int quest) => GhostX.Shared.Net.QuestState.None;
        public int ActiveCount => 0;
        public bool HasTimed(GameData d) => false;
    }

    [Fact]
    public void Christmas_event_quests_cannot_be_accepted_and_break_no_chain()
    {
        var d = GameData.LoadFromDirectory(DataDir());
        var ev = d.Quests.Values.Where(q => q.Event).Select(q => q.Id).OrderBy(x => x).ToArray();
        Assert.Equal(new[] { 839, 840, 841, 842, 843, 1986, 1987, 1988, 1989, 1990 }, ev);
        var set = ev.ToHashSet();
        Assert.DoesNotContain(d.Quests.Values, q => !q.Event && (set.Contains(q.ReqQuest) || set.Contains(q.ProQuest) || set.Contains(q.LinkQuest)));
        var book = new EmptyBook();
        Assert.All(ev, id => Assert.Equal(GhostX.Shared.Rules.QuestAcceptResult.Condition, GhostX.Shared.Rules.QuestRules.CanAccept(d, d.Quests[id], 99, book)));
    }
}
