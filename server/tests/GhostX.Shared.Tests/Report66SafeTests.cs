using GhostX.Shared.Net;
using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

/// <summary>
/// 인게임 [리포트] 창 보호 (사용자 지정 2026-12-04 — 「리포트 보낼 땐 몬스터와 상호작용, 공격 아무것도 없어야 해, NPC 와 대화할 때처럼」, #66 후속).
/// SafeKind.Report(프로토콜 44) 인정 규칙 · 상한. 서버 동작(GameWorld.SafeState)은 게임 서버 테스트를 두지 않음(11-29 규칙).
/// </summary>
public class Report66SafeTests
{
    [Fact]
    public void Report_kind_is_new_value_and_protocol_bumped()
    {
        Assert.Equal((byte)4, (byte)SafeKind.Report);
        Assert.NotEqual(SafeKind.Talk, SafeKind.Report);
        Assert.NotEqual(SafeKind.Scene, SafeKind.Report);
        Assert.NotEqual(SafeKind.Phone, SafeKind.Report);
        Assert.True(GxVersion.Protocol >= 44);
    }

    [Fact]
    public void Report_cap_matches_talk_session()
    {
        Assert.Equal(SafeStateRules.TalkMaxSeconds, SafeStateRules.ReportMaxSeconds);
        Assert.Equal(180f, SafeStateRules.ReportMaxSeconds);
    }

    [Fact]
    public void Report_not_allowed_when_dead_or_not_ready()
    {
        Assert.True(SafeStateRules.ReportAllowed(dead: false, ready: true));
        Assert.False(SafeStateRules.ReportAllowed(dead: true, ready: true));
        Assert.False(SafeStateRules.ReportAllowed(dead: false, ready: false));
    }
}
