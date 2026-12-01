using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

/// <summary>
/// 피드백 #39 (2026-12-01): 「몹이 있는 맵에서 전화 받고 대화창이 켜져 있을 때 아직 몬스터 상호작용이 있음」 —
/// 전화 대화창 보호(SafeKind.Phone, 프로토콜 35) 인정 규칙 · 상한. 서버 동작(GameWorld.SafeState)은 게임 서버 테스트를 두지 않음(11-29 규칙).
/// </summary>
public class Feedback39PhoneSafeTests
{
    [Fact]
    public void Phone_kind_is_new_value_and_protocol_bumped()
    {
        Assert.Equal((byte)3, (byte)SafeKind.Phone);
        Assert.NotEqual(SafeKind.Talk, SafeKind.Phone);
        Assert.NotEqual(SafeKind.Scene, SafeKind.Phone);
        Assert.True(GxVersion.Protocol >= 35);
    }

    [Fact]
    public void Phone_talk_only_for_server_rang_call()
    {
        // 서버가 건 전화(수락 제안 · 보고 전화)로 연 대화만
        Assert.True(SafeStateRules.PhoneTalkAllowed(serverRang: true, questKnown: true, dead: false));
        // 휴대폰 퀘스트 창(L)에서 직접 다시 연 대화 · 이미 쓴 전화 = 인정 안 함 (전투 중 피하기 단추 방지)
        Assert.False(SafeStateRules.PhoneTalkAllowed(serverRang: false, questKnown: true, dead: false));
        // 모르는 퀘스트 · 쓰러짐
        Assert.False(SafeStateRules.PhoneTalkAllowed(serverRang: true, questKnown: false, dead: false));
        Assert.False(SafeStateRules.PhoneTalkAllowed(serverRang: true, questKnown: true, dead: true));
    }

    [Fact]
    public void Phone_caps_match_talk_session()
    {
        Assert.Equal(SafeStateRules.TalkMaxSeconds, SafeStateRules.PhoneMaxSeconds);
        Assert.True(SafeStateRules.PhoneRingSeconds > 0 && SafeStateRules.PhoneRingSeconds < SafeStateRules.PhoneMaxSeconds);
    }

    [Fact]
    public void Report_ring_only_for_phone_finish_without_auto()
    {
        Assert.True(SafeStateRules.PhoneReportRings(finishPhone: true, finishAuto: false));
        Assert.False(SafeStateRules.PhoneReportRings(finishPhone: true, finishAuto: true));    // 자동 완료 = 대화 없음
        Assert.False(SafeStateRules.PhoneReportRings(finishPhone: false, finishAuto: false));  // NPC 에게 보고

        // 실제 데이터에 보고 전화 퀘스트가 있음 (없으면 이 규칙이 쓰이지 않는 것 — 데이터가 바뀌면 확인)
        var root = TestRepo.Root();
        Assert.True(root != null, "리포 data/ 폴더를 찾지 못함");
        var d = GameData.LoadAndValidate(n => { var p = Path.Combine(root!.FullName, "data", n); return File.Exists(p) ? File.ReadAllText(p) : null; });
        Assert.Contains(d.Quests.Values, q => SafeStateRules.PhoneReportRings(q.FinishPhone, q.FinishAuto));
        Assert.Contains(d.Quests.Values, q => q.AcceptPhone);   // 수락 제안 전화 퀘스트
    }
}
