using GhostX.Shared.Data;
using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

/// <summary>
/// 인게임 리포트 제목 · 본문 규칙 (사용자 요청 2026-12-04) — Shared ReportRules. 클라 TownController.Report 가 씀.
/// 제목: 미션 안 「미션 이름 - 맵 이름(맵id)」, 미션 밖 「진행 중인 미션 - 맵 이름(맵id)」(없으면 맵만). 본문 4000자 · 비밀값 · 주소 가림.
/// </summary>
public class ReportRulesTests
{
    static GameData? s_data;
    static GameData Repo()
    {
        if (s_data != null) return s_data;
        var d = TestRepo.Root();
        Assert.True(d != null, "리포 data/ 폴더를 찾지 못함");
        return s_data = GameData.LoadFromDirectory(Path.Combine(d!.FullName, "data"));
    }

    [Fact]
    public void In_mission_title_uses_that_mission()
    {
        var d = Repo();
        var m = ReportRules.CurrentMission(d, 10122, new[] { 999999 }, _ => true, out var inMission);
        Assert.True(inMission);
        Assert.NotNull(m);
        Assert.Equal(1, m!.Id);
        Assert.Equal("미션 1 상가를 구해라 - 루나의 방(10122)", ReportRules.Title(m, "루나의 방", 10122));

        // 추가 던전(1000~) = 제목만
        var dm = ReportRules.CurrentMission(d, 10010001, Array.Empty<int>(), _ => false, out inMission);
        Assert.True(inMission);
        Assert.Equal(1001, dm!.Id);
        Assert.StartsWith("악마의 발톱 - ", ReportRules.Title(dm, "방", 10010001));
    }

    [Fact]
    public void Outside_mission_prefers_active_mission_quest_then_guide_then_map_only()
    {
        var d = Repo();
        // 퀘스트 1 = 미션 1 퀘스트 (quests.csv mission 1) — 진행 중이면 그 미션
        var m = ReportRules.CurrentMission(d, 121, new[] { 1 }, _ => false, out var inMission);
        Assert.False(inMission);
        Assert.Equal(1, m!.Id);
        Assert.Equal("미션 1 상가를 구해라 - 화이트오로라 기지(121)", ReportRules.Title(m, "화이트오로라 기지", 121));

        // 진행 중 미션 퀘스트 없음 → 강행돌파 안내 첫 미션(번호 순)
        var g = ReportRules.CurrentMission(d, 121, Array.Empty<int>(), x => x.Id == 3 || x.Id == 5, out _);
        Assert.Equal(3, g!.Id);

        // 둘 다 없음 → 맵만
        var none = ReportRules.CurrentMission(d, 121, Array.Empty<int>(), _ => false, out _);
        Assert.Null(none);
        Assert.Equal("화이트오로라 기지(121)", ReportRules.Title(none, "화이트오로라 기지", 121));
    }

    [Fact]
    public void Long_title_keeps_map_part()
    {
        var m = new MissionDef { Id = 7, Title = new string('가', 200) };
        var t = ReportRules.Title(m, "지하수로2", 20131);
        Assert.True(t.Length <= ReportRules.TitleMax);
        Assert.EndsWith(" - 지하수로2(20131)", t);
        Assert.Contains("…", t);
    }

    [Fact]
    public void Scrub_hides_tokens_addresses_and_user_folder()
    {
        var s = ReportRules.Scrub(
            "서버에 연결할 수 없습니다 (https://129-225-183-134.sslip.io/feedback) 129.225.183.134:7777 " +
            "Bearer eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxIn0.abc_def token=abc123 a@b.com C:\\Users\\kjy\\AppData\\x.log 좌표 (12.5, 3.25) v1.0.14-beta 21:20:21");
        Assert.DoesNotContain("sslip", s);
        Assert.DoesNotContain("129.225", s);
        Assert.DoesNotContain("eyJ", s);
        Assert.DoesNotContain("abc123", s);
        Assert.DoesNotContain("a@b.com", s);
        Assert.DoesNotContain("kjy", s);
        Assert.Contains("C:\\Users\\[사용자]", s);
        Assert.Contains("(12.5, 3.25)", s);   // 좌표 · 버전 · 시각은 남김
        Assert.Contains("v1.0.14-beta", s);
        Assert.Contains("21:20:21", s);
    }

    [Fact]
    public void Body_fits_limit_and_keeps_newest_logs()
    {
        var logs = new List<string>();
        for (int i = 0; i < 500; i++) logs.Add($"[{i:D3}] 로그 줄 " + new string('x', 50));
        var body = ReportRules.Body("  점프하다 벽에 끼었어요  ", new[] { "캐릭터: 테스트 Lv 10", "서버 129.225.183.134" }, logs);
        Assert.True(body.Length <= ReportRules.BodyMax);
        Assert.StartsWith("점프하다 벽에 끼었어요\n\n" + ReportRules.DiagHeader, body);
        Assert.Contains("[499]", body);            // 가장 최근 줄
        Assert.DoesNotContain("[000]", body);      // 오래된 줄은 생략
        Assert.Contains("줄 생략", body);
        Assert.DoesNotContain("129.225", body);    // 진단 줄도 가림
        Assert.Equal(ReportRules.EmptyUserText, ReportRules.Body("   ", Array.Empty<string>(), Array.Empty<string>()).Split('\n')[0]);

        // 긴 사용자 글 = UserTextMax 로 자름, 로그 한 줄도 LogLineMax 로
        var b2 = ReportRules.Body(new string('a', 5000), Array.Empty<string>(), new[] { new string('b', 1000) });
        Assert.True(b2.Length <= ReportRules.BodyMax);
        Assert.Contains(new string('a', ReportRules.UserTextMax - 1) + "…", b2);
        Assert.DoesNotContain(new string('b', ReportRules.LogLineMax + 1), b2);
    }
}
