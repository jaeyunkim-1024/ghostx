using GhostX.Shared.Net;
using GhostX.Shared.Rules;

namespace GhostX.GameServer.Tests;

/// <summary>파티 찾기 (원작 파티매칭, 36-파티_찾기.md) — 기본 동작 하나: 같은 미션을 4명이 신청하면 한 파티로 묶임</summary>
[Collection("game")]
public class PartyMatchTests
{
    readonly GameServerFixture _f;
    public PartyMatchTests(GameServerFixture f) => _f = f;

    [DbFact]
    public async Task Four_applicants_for_same_mission_become_one_party()
    {
        var js = new[] { await _f.JoinAsync(), await _f.JoinAsync(), await _f.JoinAsync(), await _f.JoinAsync() };
        try
        {
            // 악마의 발톱(미궁 1001) — 보스 방 10010004 가 조립돼 있어 열린 미션
            for (int i = 0; i < 3; i++)
            {
                await js[i].Client.SendAsync(new C2S_PartyMatchApply { MissionId = 1001 });
                var r = await js[i].Client.ReceiveUntilAsync<S2C_PartyMatchResult>();
                Assert.Equal((sbyte)PartyMatchCode.Ok, r.Code);
                Assert.Equal(1001, r.MissionId);
            }
            await js[3].Client.SendAsync(new C2S_PartyMatchApply { MissionId = 1001 });
            foreach (var j in js)
            {
                var done = await j.Client.ReceiveUntilAsync<S2C_PartyMatchResult>(x => x.Code == (sbyte)PartyMatchCode.Complete);
                Assert.Equal(1001, done.MissionId);
            }
            var st = await js[0].Client.ReceiveUntilAsync<S2C_PartyState>(s => s.Members.Count == 4);
            Assert.Equal(js[0].CharId, st.LeaderId);   // 먼저 신청한 사람이 파티장
        }
        finally
        {
            foreach (var j in js) await j.Client.DisposeAsync();
        }
    }
}
