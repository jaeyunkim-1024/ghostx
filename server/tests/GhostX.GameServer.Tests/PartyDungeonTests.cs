using GhostX.Shared.Net;

namespace GhostX.GameServer.Tests;

/// <summary>W8: 파티(초대·수락·거절·4명·위임·추방·끊김·파티 채팅) + 던전 인스턴스(입장·포털 거리·파괴·솔로)</summary>
[Collection("game")]
public class PartyDungeonTests
{
    readonly GameServerFixture _f;
    public PartyDungeonTests(GameServerFixture f) => _f = f;

    /// <summary>leader 가 members 를 초대하고 모두 수락 → 모두 같은 파티 상태를 받을 때까지</summary>
    static async Task FormPartyAsync(GameServerFixture.Joined leader, params GameServerFixture.Joined[] members)
    {
        foreach (var m in members)
        {
            await leader.Client.SendAsync(new C2S_PartyInvite { TargetId = m.CharId });
            var inv = await m.Client.ReceiveUntilAsync<S2C_PartyInvited>();
            Assert.Equal(leader.CharId, inv.InviterId);
            await m.Client.SendAsync(new C2S_PartyAnswer { InviterId = leader.CharId, Accept = true });
            await m.Client.ReceiveUntilAsync<S2C_PartyState>(s => s.Members.Any(x => x.CharId == m.CharId));
        }
    }

    async Task WaitAsync(Func<bool> cond, int ms = 3000)
    {
        var end = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < end) { if (cond()) return; await Task.Delay(30); }
        Assert.Fail("조건이 시간 안에 맞지 않음");
    }

    [DbFact]
    public async Task Invite_accept_and_party_chat_only_to_members()
    {
        var a = await _f.JoinAsync();
        var b = await _f.JoinAsync();
        var outsider = await _f.JoinAsync();
        await using var _a = a.Client; await using var _b = b.Client; await using var _o = outsider.Client;

        await FormPartyAsync(a, b);
        var state = await a.Client.ReceiveUntilAsync<S2C_PartyState>(s => s.Members.Count == 2);
        Assert.Equal(a.CharId, state.LeaderId);
        Assert.Equal(new[] { a.CharId, b.CharId }, state.Members.Select(m => m.CharId));
        Assert.All(state.Members, m => Assert.Equal(GameServerFixture.TownId, m.MapId));

        await b.Client.SendAsync(new C2S_Chat { Channel = ChatChannel.Party, Text = "파티 안녕" });
        await a.Client.ReceiveUntilAsync<S2C_ChatBroadcast>(c => c.Channel == ChatChannel.Party && c.Text == "파티 안녕");
        await b.Client.ReceiveUntilAsync<S2C_ChatBroadcast>(c => c.Channel == ChatChannel.Party && c.Text == "파티 안녕");
        await outsider.Client.ExpectNoneAsync<S2C_ChatBroadcast>(c => c.Text == "파티 안녕");
    }

    [DbFact]
    public async Task Decline_and_invite_errors_and_four_member_limit()
    {
        var a = await _f.JoinAsync();
        var b = await _f.JoinAsync();
        await using var _a = a.Client; await using var _b = b.Client;

        // 거절 → 초대한 사람에게 알림
        await a.Client.SendAsync(new C2S_PartyInvite { TargetId = b.CharId });
        await b.Client.ReceiveUntilAsync<S2C_PartyInvited>();
        await b.Client.SendAsync(new C2S_PartyAnswer { InviterId = a.CharId, Accept = false });
        await a.Client.ReceiveUntilAsync<S2C_PartyResult>(r => r.Code == PartyResultCode.Declined);

        // 같은 초대에 다시 답하면 초대 없음
        await b.Client.SendAsync(new C2S_PartyAnswer { InviterId = a.CharId, Accept = true });
        await b.Client.ReceiveUntilAsync<S2C_PartyResult>(r => r.Code == PartyResultCode.NoInvite);

        await a.Client.SendAsync(new C2S_PartyInvite { TargetId = a.CharId });
        await a.Client.ReceiveUntilAsync<S2C_PartyResult>(r => r.Code == PartyResultCode.Self);
        await a.Client.SendAsync(new C2S_PartyInvite { TargetId = 987654321 });
        await a.Client.ReceiveUntilAsync<S2C_PartyResult>(r => r.Code == PartyResultCode.NotFound);

        // 4명까지
        var c = await _f.JoinAsync(); var d = await _f.JoinAsync(); var e = await _f.JoinAsync();
        await using var _c = c.Client; await using var _d = d.Client; await using var _e = e.Client;
        await FormPartyAsync(a, b, c, d);
        await a.Client.SendAsync(new C2S_PartyInvite { TargetId = e.CharId });
        await a.Client.ReceiveUntilAsync<S2C_PartyResult>(r => r.Code == PartyResultCode.Full);

        // 파티원(파티장 아님)은 초대 불가, 다른 파티 사람은 초대 대상이 안 됨
        await b.Client.SendAsync(new C2S_PartyInvite { TargetId = e.CharId });
        await b.Client.ReceiveUntilAsync<S2C_PartyResult>(r => r.Code == PartyResultCode.NotLeader);
        await e.Client.SendAsync(new C2S_PartyInvite { TargetId = b.CharId });
        await e.Client.ReceiveUntilAsync<S2C_PartyResult>(r => r.Code == PartyResultCode.AlreadyInParty);
    }

    [DbFact]
    public async Task Leader_leave_delegates_kick_and_disband()
    {
        var a = await _f.JoinAsync();
        var b = await _f.JoinAsync();
        var c = await _f.JoinAsync();
        await using var _a = a.Client; await using var _b = b.Client; await using var _c = c.Client;
        await FormPartyAsync(a, b, c);

        // 파티장 탈퇴 → 다음(먼저 들어온 b)이 파티장
        await a.Client.SendAsync(new C2S_PartyLeave());
        await a.Client.ReceiveUntilAsync<S2C_PartyState>(s => s.PartyId == 0);
        var st = await b.Client.ReceiveUntilAsync<S2C_PartyState>(s => s.Members.Count == 2);
        Assert.Equal(b.CharId, st.LeaderId);

        // 파티장 아닌 c 는 추방 못 함
        await c.Client.SendAsync(new C2S_PartyKick { TargetId = b.CharId });
        await c.Client.ReceiveUntilAsync<S2C_PartyResult>(r => r.Code == PartyResultCode.NotLeader);

        // b 가 c 추방 → 1명 남아 해산
        await b.Client.SendAsync(new C2S_PartyKick { TargetId = c.CharId });
        await c.Client.ReceiveUntilAsync<S2C_PartyResult>(r => r.Code == PartyResultCode.Kicked);
        await b.Client.ReceiveUntilAsync<S2C_PartyState>(s => s.PartyId == 0);

        await b.Client.SendAsync(new C2S_PartyLeave());
        await b.Client.ReceiveUntilAsync<S2C_PartyResult>(r => r.Code == PartyResultCode.NotInParty);
    }

    [DbFact]
    public async Task Disconnect_leaves_party()
    {
        var a = await _f.JoinAsync();
        var b = await _f.JoinAsync();
        var c = await _f.JoinAsync();
        await using var _a = a.Client; await using var _c = c.Client;
        await FormPartyAsync(a, b, c);

        await b.Client.DisposeAsync();
        var st = await a.Client.ReceiveUntilAsync<S2C_PartyState>(s => s.Members.Count == 2 && s.Members.All(m => m.CharId != b.CharId));
        Assert.Equal(a.CharId, st.LeaderId);
    }

    [DbFact]
    public async Task Party_enters_dungeon_instance_together_and_it_is_destroyed_when_empty()
    {
        var a = await _f.JoinAsync();
        var b = await _f.JoinAsync();
        var townie = await _f.JoinAsync();
        await using var _a = a.Client; await using var _b = b.Client; await using var _t = townie.Client;
        await FormPartyAsync(a, b);
        Assert.Contains(townie.Enter.Entities, e => e.EntityId == a.CharId);   // 먼저 들어와 준비된 a·b 는 EnterMap 목록에
        Assert.Contains(townie.Enter.Entities, e => e.EntityId == b.CharId);
        var before = _f.DungeonInstances;

        // 파티원은 입장 요청 못 함
        await b.Client.SendAsync(new C2S_DungeonEnterReq { MapId = 10010004 });
        await b.Client.ReceiveUntilAsync<S2C_DungeonEnterResult>(r => r.Code == DungeonResultCode.NotLeader);
        // 마을은 던전이 아님
        await a.Client.SendAsync(new C2S_DungeonEnterReq { MapId = GameServerFixture.TownId });
        await a.Client.ReceiveUntilAsync<S2C_DungeonEnterResult>(r => r.Code == DungeonResultCode.BadMap);

        await a.Client.SendAsync(new C2S_DungeonEnterReq { MapId = 10010004 });
        var ra = await a.Client.ReceiveUntilAsync<S2C_DungeonEnterResult>();
        var rb = await b.Client.ReceiveUntilAsync<S2C_DungeonEnterResult>();
        Assert.Equal(DungeonResultCode.Ok, ra.Code);
        Assert.Equal(ra.InstanceId, rb.InstanceId);
        Assert.Equal(10010004, (await a.Client.ReceiveUntilAsync<S2C_EnterMap>()).MapId);
        Assert.Equal(10010004, (await b.Client.ReceiveUntilAsync<S2C_EnterMap>()).MapId);
        Assert.Equal(before + 1, _f.DungeonInstances);

        // 마을에 남은 사람에게 둘 다 사라짐
        await townie.Client.ReceiveUntilAsync<S2C_EntityDespawn>(d => d.EntityId == a.CharId);
        await townie.Client.ReceiveUntilAsync<S2C_EntityDespawn>(d => d.EntityId == b.CharId);

        // 던전 안에서 서로 보임 (MapReady 후)
        await a.Client.SendAsync(new C2S_MapReady { MapId = 10010004 });
        await b.Client.SendAsync(new C2S_MapReady { MapId = 10010004 });
        await b.Client.ReceiveUntilAsync<S2C_EntitySpawn>(s => s.Entity.EntityId == a.CharId);
        await a.Client.ReceiveUntilAsync<S2C_PartyState>(s => s.Members.All(m => m.MapId == 10010004));

        // 나가기 → 마을, 마지막 사람이 나가면 인스턴스 파괴
        await a.Client.SendAsync(new C2S_DungeonLeave());
        Assert.Equal(GameServerFixture.TownId, (await a.Client.ReceiveUntilAsync<S2C_EnterMap>()).MapId);
        await b.Client.ReceiveUntilAsync<S2C_EntityDespawn>(d => d.EntityId == a.CharId);
        Assert.Equal(before + 1, _f.DungeonInstances);
        await b.Client.SendAsync(new C2S_DungeonLeave());
        Assert.Equal(GameServerFixture.TownId, (await b.Client.ReceiveUntilAsync<S2C_EnterMap>()).MapId);
        await WaitAsync(() => _f.DungeonInstances == before);
    }

    [DbFact]
    public async Task Dungeon_shortcut_is_accepted_anywhere_in_town()
    {
        // 원작엔 없는 테스트용 '던전 바로가기' (사용자 지정 2026-11-28, MAPUI): 시티맵 출구에서 멀어도 마을이면 입장.
        // QA 12(2026-11-29)로 클라 버튼은 없앴고 서버는 GameServer:DevDungeonShortcut(테스트 픽스처만 true)일 때만 받음 — 아래 Dungeon_shortcut_is_refused_by_default.
        // 예전 테스트(Far_from_portal_is_refused_for_leader_and_members)는 출구 반경 밖을 거절했음
        var before = _f.DungeonInstances;
        var far = await _f.JoinAsync(posX: GameServerFixture.SpawnX, posZ: GameServerFixture.SpawnZ);
        await using var _f1 = far.Client;
        await far.Client.SendAsync(new C2S_DungeonEnterReq { MapId = 10010004 });
        await far.Client.ReceiveUntilAsync<S2C_DungeonEnterResult>(r => r.Code == DungeonResultCode.Ok);
        Assert.Equal(10010004, (await far.Client.ReceiveUntilAsync<S2C_EnterMap>()).MapId);
        await far.Client.SendAsync(new C2S_DungeonLeave());
        await far.Client.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == GameServerFixture.TownId);

        // 파티원도 같은 마을이면 위치와 상관없이 함께 들어감
        var leader = await _f.JoinAsync();
        var farMember = await _f.JoinAsync(posX: GameServerFixture.SpawnX, posZ: GameServerFixture.SpawnZ);
        await using var _l = leader.Client; await using var _m = farMember.Client;
        await FormPartyAsync(leader, farMember);
        await leader.Client.SendAsync(new C2S_DungeonEnterReq { MapId = 10010004 });
        await leader.Client.ReceiveUntilAsync<S2C_DungeonEnterResult>(r => r.Code == DungeonResultCode.Ok);
        Assert.Equal(10010004, (await farMember.Client.ReceiveUntilAsync<S2C_EnterMap>()).MapId);
        await leader.Client.SendAsync(new C2S_DungeonLeave());
        await farMember.Client.SendAsync(new C2S_DungeonLeave());
        await leader.Client.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == GameServerFixture.TownId);
        await farMember.Client.ReceiveUntilAsync<S2C_EnterMap>(e => e.MapId == GameServerFixture.TownId);
        await WaitAsync(() => _f.DungeonInstances == before);
    }

    [DbFact]
    public async Task Solo_dungeon_and_disconnect_inside_destroys_instance()
    {
        var before = _f.DungeonInstances;
        var solo = await _f.JoinAsync();
        await solo.Client.SendAsync(new C2S_DungeonEnterReq { MapId = 10010004 });
        Assert.Equal(DungeonResultCode.Ok, (await solo.Client.ReceiveUntilAsync<S2C_DungeonEnterResult>()).Code);
        Assert.Equal(10010004, (await solo.Client.ReceiveUntilAsync<S2C_EnterMap>()).MapId);
        Assert.Equal(before + 1, _f.DungeonInstances);

        await solo.Client.SendAsync(new C2S_DungeonEnterReq { MapId = 10010004 });
        await solo.Client.ReceiveUntilAsync<S2C_DungeonEnterResult>(r => r.Code == DungeonResultCode.AlreadyInDungeon);

        await solo.Client.DisposeAsync();   // 던전 안에서 끊김 → 인스턴스 파괴 (재접속은 마을, W6 에서 확인)
        await WaitAsync(() => _f.DungeonInstances == before);
    }

    [DbFact]
    public async Task Dungeon_shortcut_is_refused_by_default()
    {
        // QA 12: 배포 서버(기본값 DevDungeonShortcut = false)는 '던전 바로가기' 를 거절 — 던전 입장은 시티맵 미션 [시작]만
        var opt = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions
            .GetRequiredService<Microsoft.Extensions.Options.IOptions<GhostX.GameServer.Net.GameServerOptions>>(_f.Host.Services).Value;
        var j = await _f.JoinAsync();
        await using var _c = j.Client;
        opt.DevDungeonShortcut = false;
        try
        {
            var before = _f.DungeonInstances;
            await j.Client.SendAsync(new C2S_DungeonEnterReq { MapId = 10010004 });
            await j.Client.ReceiveUntilAsync<S2C_DungeonEnterResult>(r => r.Code == DungeonResultCode.NotOpen);
            Assert.Equal(before, _f.DungeonInstances);
        }
        finally { opt.DevDungeonShortcut = true; }
    }
}
