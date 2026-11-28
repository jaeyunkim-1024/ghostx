using Dapper;
using GhostX.GameServer.World;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;

namespace GhostX.GameServer.Tests;

/// <summary>
/// 플레이어끼리 기능 (2026-11-28 SOCIAL, 01.Rebuild/03.원작_동작_분석/26-거래_친구_마켓_크루.md):
/// 거래 원자성·복제 방지·끊김 · 귓속말(버스 경유) · 친구 추가/삭제/그룹 · 쪽지 오프라인 저장 · 마켓 등록/구입/정산 · 크루 창설/가입/탈퇴.
/// 시작 캐릭터 = 로렐라이 장착 + 가방 칸 0 체력 물약 2001 ×10, 쇼핑타운 포털 자리 (모두 같은 자리 → 거래 거리 0).
/// </summary>
[Collection("game")]
public class SocialTests
{
    readonly GameServerFixture _f;
    public SocialTests(GameServerFixture f) => _f = f;
    GameWorld World => _f.Host.Services.GetRequiredService<GameWorld>();

    const int Potion = 2001, Mana = 2002, Soul1 = 130000001;

    static async Task<T> Db<T>(string sql, object? args = null)
    {
        await using var c = new MySqlConnection(GameServerFixture.TestDb);
        return (await c.ExecuteScalarAsync<T>(sql, args))!;
    }

    static async Task Exec(string sql, object? args = null)
    {
        await using var c = new MySqlConnection(GameServerFixture.TestDb);
        await c.ExecuteAsync(sql, args);
    }

    /// <summary>돈·레벨·가방 아이템(칸 1~) 을 준 채 입장</summary>
    static Func<long, Task> With(long gold = 0, int level = 1, params (int ItemId, int Count)[] items) => async ch =>
    {
        await Exec("UPDATE `character` SET gold = @gold, level = @level WHERE char_id = @ch", new { ch, gold, level });
        short slot = 1;
        foreach (var (id, n) in items)
            await Exec("INSERT INTO character_item (char_id, item_id, container, slot, count) VALUES (@ch, @id, 0, @slot, @n)", new { ch, id, slot = slot++, n });
    };

    /// <summary>입장 + 친구·크루 상태 읽기 끝날 때까지 (S2C_FriendList)</summary>
    async Task<GameServerFixture.Joined> JoinSocial(Func<long, Task>? before = null)
    {
        var j = await _f.JoinAsync(beforeJoin: before);
        await j.Client.ReceiveUntilAsync<S2C_FriendList>();
        return j;
    }

    static long Uid(GameServerFixture.Joined j, int itemId) => j.Auth.Items.First(i => i.ItemId == itemId && i.Container == 0).ItemUid;

    async Task OpenTrade(GameServerFixture.Joined a, GameServerFixture.Joined b)
    {
        await a.Client.SendAsync(new C2S_TradeRequest { TargetId = b.CharId });
        Assert.Equal(TradeCode.Requesting, (await a.Client.ReceiveUntilAsync<S2C_TradeResult>()).Code);
        var req = await b.Client.ReceiveUntilAsync<S2C_TradeRequested>();
        Assert.Equal(a.Name, req.FromName);
        await b.Client.SendAsync(new C2S_TradeAnswer { FromId = a.CharId, Accept = true });
        Assert.Equal(b.CharId, (await a.Client.ReceiveUntilAsync<S2C_TradeOpen>()).PartnerId);
        Assert.Equal(a.CharId, (await b.Client.ReceiveUntilAsync<S2C_TradeOpen>()).PartnerId);
    }

    // ------------------------------------------------------------------ 거래

    [DbFact]
    public async Task Trade_swaps_items_and_gold_in_one_transaction()
    {
        var a = await JoinSocial(With(gold: 5000, items: (Soul1, 30)));
        var b = await JoinSocial(With(gold: 100, items: (Mana, 7)));
        await using var ca = a.Client; await using var cb = b.Client;
        await OpenTrade(a, b);

        // A: 요혼 20 + 1500원, B: 마력 물약 7 전부 + 체력 물약 3
        await ca.SendAsync(new C2S_TradeOffer { Slot = 0, ItemUid = Uid(a, Soul1), Count = 20 });
        await ca.SendAsync(new C2S_TradeGold { Gold = 1500 });
        await cb.SendAsync(new C2S_TradeOffer { Slot = 0, ItemUid = Uid(b, Mana), Count = 7 });
        await cb.SendAsync(new C2S_TradeOffer { Slot = 3, ItemUid = Uid(b, Potion), Count = 3 });
        var st = await ca.ReceiveUntilAsync<S2C_TradeState>(s => s.Other.Items.Count == 2 && s.Mine.Gold == 1500);
        Assert.Contains(st.Other.Items, x => x.ItemId == Mana && x.Count == 7);

        // [확인] 은 양쪽 대기 뒤에만
        await ca.SendAsync(new C2S_TradeConfirm());
        await ca.SendAsync(new C2S_TradeReady { Ready = true });
        await cb.SendAsync(new C2S_TradeReady { Ready = true });
        await ca.ReceiveUntilAsync<S2C_TradeState>(s => s.Mine.Ready && s.Other.Ready && !s.Mine.Confirmed);
        // 대기 뒤 내용 바꾸기 → 거절 (s_00151)
        await cb.SendAsync(new C2S_TradeGold { Gold = 1 });
        Assert.Equal(TradeCode.Locked, (await cb.ReceiveUntilAsync<S2C_TradeResult>()).Code);

        await ca.SendAsync(new C2S_TradeConfirm());
        await cb.SendAsync(new C2S_TradeConfirm());
        // 서버 순서: 가방 변경 → 돈 → 완료
        var dB = await cb.ReceiveUntilAsync<S2C_InventoryDelta>(d => d.Reason == InventoryReason.Trade);
        Assert.Contains(dB.Changed, x => x.ItemId == Soul1 && x.Count == 20);
        Assert.Contains(dB.Changed, x => x.ItemId == Potion && x.Count == 7);
        Assert.Contains(Uid(b, Mana), dB.Removed);
        Assert.Equal((1500L, 1600L), (await cb.ReceiveUntilAsync<S2C_GoldDelta>()) is var g ? (g.Delta, g.Gold) : default);
        var ra = await ca.ReceiveUntilAsync<S2C_TradeResult>(r => r.Closed);
        var rb = await cb.ReceiveUntilAsync<S2C_TradeResult>(r => r.Closed);
        Assert.Equal((TradeCode.Done, TradeCode.Done), (ra.Code, rb.Code));

        Assert.Equal(5000 - 1500L, await Db<long>("SELECT gold FROM `character` WHERE char_id = @c", new { c = a.CharId }));
        Assert.Equal(100 + 1500L, await Db<long>("SELECT gold FROM `character` WHERE char_id = @c", new { c = b.CharId }));
        Assert.Equal(10, await Db<int>("SELECT SUM(count) FROM character_item WHERE char_id = @c AND item_id = @i", new { c = a.CharId, i = Soul1 }));
        Assert.Equal(20, await Db<int>("SELECT SUM(count) FROM character_item WHERE char_id = @c AND item_id = @i", new { c = b.CharId, i = Soul1 }));
        Assert.Equal(7, await Db<int>("SELECT SUM(count) FROM character_item WHERE char_id = @c AND item_id = @i", new { c = a.CharId, i = Mana }));
        Assert.Equal(0, await Db<int>("SELECT COUNT(*) FROM character_item WHERE char_id = @c AND item_id = @i", new { c = b.CharId, i = Mana }));
        Assert.Equal(13, await Db<int>("SELECT SUM(count) FROM character_item WHERE char_id = @c AND item_id = @i", new { c = a.CharId, i = Potion }));   // 10 + 3 같은 칸에 겹침
        Assert.Equal(7, await Db<int>("SELECT SUM(count) FROM character_item WHERE char_id = @c AND item_id = @i", new { c = b.CharId, i = Potion }));
        // item_log 6 = 거래, ref = 상대
        Assert.Equal(1, await Db<int>("SELECT COUNT(*) FROM item_log WHERE char_id = @c AND reason = 6 AND delta = -20 AND ref = @o", new { c = a.CharId, o = b.CharId }));
        Assert.Equal(1, await Db<int>("SELECT COUNT(*) FROM item_log WHERE char_id = @c AND reason = 6 AND delta = 20 AND ref = @o", new { c = b.CharId, o = a.CharId }));

        Assert.Equal(0, await World.InvokeAsync(() => World.TradeCount));
        // 메모리도 맞음 + 잠금 풀림: 받은 요혼을 바로 다시 거래에 올릴 수 있음
        var gotSoul = dB.Changed.First(x => x.ItemId == Soul1).ItemUid;
        await OpenTrade(b, a);
        await cb.SendAsync(new C2S_TradeOffer { Slot = 0, ItemUid = gotSoul, Count = 20 });
        await cb.ReceiveUntilAsync<S2C_TradeState>(s => s.Mine.Items.Count == 1 && s.Mine.Items[0].Count == 20);
        await cb.SendAsync(new C2S_TradeCancel());
        await ca.ReceiveUntilAsync<S2C_TradeResult>(r => r.Closed);
    }

    [DbFact]
    public async Task Trade_rejects_duplicate_offer_and_cancel_unlocks_both()
    {
        var a = await JoinSocial();
        var b = await JoinSocial();
        await using var ca = a.Client; await using var cb = b.Client;
        await OpenTrade(a, b);
        var potion = Uid(a, Potion);
        await ca.SendAsync(new C2S_TradeOffer { Slot = 0, ItemUid = potion, Count = 6 });
        await ca.ReceiveUntilAsync<S2C_TradeState>(s => s.Mine.Items.Count == 1);
        // 같은 칸을 다른 칸에 또 올리기 (6 + 6 > 10 — 복제 시도) · 가진 것보다 많이 · 요괴병기(장착 칸) → 모두 거절
        await ca.SendAsync(new C2S_TradeOffer { Slot = 1, ItemUid = potion, Count = 6 });
        Assert.Equal(TradeCode.Untradeable, (await ca.ReceiveUntilAsync<S2C_TradeResult>()).Code);
        await ca.SendAsync(new C2S_TradeOffer { Slot = 1, ItemUid = Uid(b, Potion), Count = 1 });
        Assert.Equal(TradeCode.Untradeable, (await ca.ReceiveUntilAsync<S2C_TradeResult>()).Code);
        var weapon = a.Auth.Items.First(i => i.Container == 1).ItemUid;
        await ca.SendAsync(new C2S_TradeOffer { Slot = 1, ItemUid = weapon, Count = 1 });
        Assert.Equal(TradeCode.Untradeable, (await ca.ReceiveUntilAsync<S2C_TradeResult>()).Code);
        // 100억 넘는 돈 · 가진 것보다 많은 돈
        await ca.SendAsync(new C2S_TradeGold { Gold = SocialRules.TradeGoldMax + 1 });
        Assert.Equal(TradeCode.GoldLimit, (await ca.ReceiveUntilAsync<S2C_TradeResult>()).Code);
        await ca.SendAsync(new C2S_TradeGold { Gold = 1 });
        Assert.Equal(TradeCode.NoGold, (await ca.ReceiveUntilAsync<S2C_TradeResult>()).Code);

        // 거래 중엔 인벤토리 잠금 (원작: 버리기 s_01986)
        await ca.SendAsync(new C2S_DiscardItem { ItemUid = potion, Count = 1 });
        Assert.Equal(ItemResultCode.Busy, (await ca.ReceiveUntilAsync<S2C_ItemResult>()).Code);

        // 창 닫기 → 나 s_01563 / 상대 s_01562 (이름)
        await cb.SendAsync(new C2S_TradeCancel());
        Assert.Equal((TradeCode.Cancelled, ""), ((await cb.ReceiveUntilAsync<S2C_TradeResult>(r => r.Closed)) is var x ? (x.Code, x.Name) : default));
        var ra = await ca.ReceiveUntilAsync<S2C_TradeResult>(r => r.Closed);
        Assert.Equal((TradeCode.Cancelled, b.Name), (ra.Code, ra.Name));
        Assert.Equal(0, await World.InvokeAsync(() => World.TradeCount));
        // 잠금 풀림 → 버리기 됨, 아무것도 안 옮겨짐
        await ca.SendAsync(new C2S_DiscardItem { ItemUid = potion, Count = 1 });
        await ca.ReceiveUntilAsync<S2C_InventoryDelta>(d => d.Reason == InventoryReason.Discard);
        Assert.Equal(9, await Db<int>("SELECT count FROM character_item WHERE item_uid = @potion", new { potion }));
        Assert.Equal(10, await Db<int>("SELECT SUM(count) FROM character_item WHERE char_id = @c AND item_id = @i", new { c = b.CharId, i = Potion }));
    }

    [DbFact]
    public async Task Trade_partner_disconnect_cancels_and_moves_nothing()
    {
        var a = await JoinSocial(With(gold: 1000));
        var b = await JoinSocial(With(gold: 1000));
        await using var ca = a.Client;
        await OpenTrade(a, b);
        await ca.SendAsync(new C2S_TradeOffer { Slot = 0, ItemUid = Uid(a, Potion), Count = 10 });
        await ca.SendAsync(new C2S_TradeGold { Gold = 1000 });
        await ca.ReceiveUntilAsync<S2C_TradeState>(s => s.Mine.Gold == 1000);
        await b.Client.DisposeAsync();   // 끊김
        var r = await ca.ReceiveUntilAsync<S2C_TradeResult>(x => x.Closed, 8000);
        Assert.Equal((TradeCode.Cancelled, b.Name), (r.Code, r.Name));
        Assert.Equal(0, await World.InvokeAsync(() => World.TradeCount));
        Assert.Equal(10, await Db<int>("SELECT SUM(count) FROM character_item WHERE char_id = @c AND item_id = @i", new { c = a.CharId, i = Potion }));
        Assert.Equal(1000L, await Db<long>("SELECT gold FROM `character` WHERE char_id = @c", new { c = b.CharId }));
    }

    [DbFact]
    public async Task Trade_request_too_far_or_decline()
    {
        var a = await JoinSocial();
        var b = await JoinSocial();
        var far = await _f.JoinAsync(posX: GameServerFixture.SpawnX, posZ: GameServerFixture.SpawnZ);   // 포털에서 약 25 m
        await using var ca = a.Client; await using var cb = b.Client; await using var cf = far.Client;
        await ca.SendAsync(new C2S_TradeRequest { TargetId = far.CharId });
        Assert.Equal(TradeCode.TooFar, (await ca.ReceiveUntilAsync<S2C_TradeResult>()).Code);   // s_00652 (원작 20)

        await ca.SendAsync(new C2S_TradeRequest { TargetId = b.CharId });
        await cb.ReceiveUntilAsync<S2C_TradeRequested>();
        await ca.SendAsync(new C2S_TradeRequest { TargetId = b.CharId });
        Assert.Equal(TradeCode.AlreadyRequesting, (await ca.ReceiveUntilAsync<S2C_TradeResult>(r => r.Code != TradeCode.Requesting)).Code);   // s_00653
        await cb.SendAsync(new C2S_TradeAnswer { FromId = a.CharId, Accept = false });
        var r = await ca.ReceiveUntilAsync<S2C_TradeResult>(x => x.Closed);
        Assert.Equal((TradeCode.Cancelled, b.Name), (r.Code, r.Name));   // s_01562
    }

    // ------------------------------------------------------------------ 귓속말

    [DbFact]
    public async Task Whisper_goes_through_bus_to_sender_and_target_only()
    {
        var a = await JoinSocial();
        var b = await JoinSocial();
        var other = await JoinSocial();
        await using var ca = a.Client; await using var cb = b.Client; await using var co = other.Client;
        await ca.SendAsync(new C2S_Chat { Channel = ChatChannel.Whisper, Target = b.Name, Text = "안녕" });
        var got = await cb.ReceiveUntilAsync<S2C_ChatBroadcast>(c => c.Channel == ChatChannel.Whisper);
        Assert.Equal((a.Name, b.CharId, "안녕", (byte)0), (got.SenderName, got.TargetId, got.Text, got.WhisperKind));
        var echo = await ca.ReceiveUntilAsync<S2C_ChatBroadcast>(c => c.Channel == ChatChannel.Whisper);
        Assert.Equal(b.Name, echo.TargetName);
        await co.ExpectNoneAsync<S2C_ChatBroadcast>(c => c.Channel == ChatChannel.Whisper);

        await ca.SendAsync(new C2S_Chat { Channel = ChatChannel.Whisper, Target = "없는캐릭터", Text = "?" });
        Assert.Equal(WhisperFailCode.NotOnline, (await ca.ReceiveUntilAsync<S2C_WhisperFail>()).Code);   // s_01249
        await ca.SendAsync(new C2S_Chat { Channel = ChatChannel.Crew, Text = "크루?" });
        await ca.ReceiveUntilAsync<S2C_SystemNotice>(n => n.Text.Contains("크루에 소속"));               // s_01285
    }

    // ------------------------------------------------------------------ 친구

    [DbFact]
    public async Task Friend_request_accept_group_move_and_delete()
    {
        var a = await JoinSocial();
        var b = await JoinSocial();
        await using var ca = a.Client; await using var cb = b.Client;

        await ca.SendAsync(new C2S_FriendAdd { Name = a.Name });
        Assert.Equal(FriendCode.Self, (await ca.ReceiveUntilAsync<S2C_FriendResult>()).Code);   // s_01321
        await ca.SendAsync(new C2S_FriendAdd { Name = "없는캐릭터" });
        Assert.Equal(FriendCode.NotFound, (await ca.ReceiveUntilAsync<S2C_FriendResult>()).Code);

        await ca.SendAsync(new C2S_FriendAdd { Name = b.Name });
        Assert.Equal(FriendCode.Requested, (await ca.ReceiveUntilAsync<S2C_FriendResult>()).Code);   // s_01313
        var inv = await cb.ReceiveUntilAsync<S2C_FriendInvited>();
        Assert.Equal(a.Name, inv.FromName);
        await cb.SendAsync(new C2S_FriendAnswer { FromId = a.CharId, Accept = true });
        var la = await ca.ReceiveUntilAsync<S2C_FriendList>(l => l.Friends.Count == 1);
        Assert.Equal((b.CharId, SocialRules.DefaultGroup, true), (la.Friends[0].CharId, la.Friends[0].Group, la.Friends[0].Online));
        await cb.ReceiveUntilAsync<S2C_FriendList>(l => l.Friends.Any(f => f.CharId == a.CharId));
        Assert.Equal(2, await Db<int>("SELECT COUNT(*) FROM friend WHERE (char_id = @a AND friend_id = @b) OR (char_id = @b AND friend_id = @a)", new { a = a.CharId, b = b.CharId }));

        // 이미 친구 (s_01318)
        await ca.SendAsync(new C2S_FriendAdd { Name = b.Name });
        Assert.Equal(FriendCode.AlreadyFriend, (await ca.ReceiveUntilAsync<S2C_FriendResult>(r => r.Code != FriendCode.Added)).Code);

        // 그룹: 추가 · 같은 이름 (s_01303) · 기본 그룹 삭제 불가 (s_01306) · 이동 · 같은 그룹 (s_01309) · 친구 남은 그룹 삭제 불가 (s_01307)
        await ca.SendAsync(new C2S_FriendGroupAdd { Name = "동료" });
        Assert.Equal(FriendOpCode.Ok, (await ca.ReceiveUntilAsync<S2C_FriendOpResult>()).Code);
        await ca.SendAsync(new C2S_FriendGroupAdd { Name = "동료" });
        Assert.Equal(FriendOpCode.GroupExists, (await ca.ReceiveUntilAsync<S2C_FriendOpResult>()).Code);
        await ca.SendAsync(new C2S_FriendGroupDelete { Name = SocialRules.DefaultGroup });
        Assert.Equal(FriendOpCode.DefaultGroup, (await ca.ReceiveUntilAsync<S2C_FriendOpResult>()).Code);
        await ca.SendAsync(new C2S_FriendMove { CharId = b.CharId, Group = "동료" });
        Assert.Equal(FriendOpCode.Ok, (await ca.ReceiveUntilAsync<S2C_FriendOpResult>()).Code);
        await ca.SendAsync(new C2S_FriendMove { CharId = b.CharId, Group = "동료" });
        Assert.Equal(FriendOpCode.SameGroup, (await ca.ReceiveUntilAsync<S2C_FriendOpResult>()).Code);
        await ca.SendAsync(new C2S_FriendGroupDelete { Name = "동료" });
        Assert.Equal(FriendOpCode.GroupNotEmpty, (await ca.ReceiveUntilAsync<S2C_FriendOpResult>()).Code);
        Assert.Equal("동료", await Db<string>("SELECT group_name FROM friend WHERE char_id = @a AND friend_id = @b", new { a = a.CharId, b = b.CharId }));

        // 친구 귓말 머리말 = [친구] (s_01324)
        await ca.SendAsync(new C2S_Chat { Channel = ChatChannel.Whisper, Target = b.Name, Text = "친구야" });
        Assert.Equal((byte)1, (await cb.ReceiveUntilAsync<S2C_ChatBroadcast>(c => c.Channel == ChatChannel.Whisper)).WhisperKind);

        // 상대가 나가면 목록 상태만 바뀜 (알림 문장 없음)
        await cb.DisposeAsync();
        var off = await ca.ReceiveUntilAsync<S2C_FriendStatus>(s => s.Friend.CharId == b.CharId, 8000);
        Assert.False(off.Friend.Online);

        // 삭제 → 양쪽 행 모두 지움 (s_00355)
        await ca.SendAsync(new C2S_FriendDelete { CharId = b.CharId });
        var del = await ca.ReceiveUntilAsync<S2C_FriendOpResult>(r => r.Op == FriendOp.Delete);
        Assert.Equal((FriendOpCode.Ok, b.Name), (del.Code, del.Name));
        Assert.Equal(0, await Db<int>("SELECT COUNT(*) FROM friend WHERE char_id IN (@a, @b) AND friend_id IN (@a, @b)", new { a = a.CharId, b = b.CharId }));
    }

    // ------------------------------------------------------------------ 쪽지

    [DbFact]
    public async Task Mail_with_item_is_stored_for_offline_target_and_taken_later()
    {
        var a = await JoinSocial(With(items: (Soul1, 50)));
        await using var ca = a.Client;
        var (accB, chB) = await _f.SeedAsync();   // 접속 안 한 캐릭터
        var nameB = await Db<string>("SELECT name FROM `character` WHERE char_id = @chB", new { chB });

        await ca.SendAsync(new C2S_MailSend { To = nameB, Text = "" });
        Assert.Equal(MailCode.NoText, (await ca.ReceiveUntilAsync<S2C_MailResult>()).Code);           // s_01996
        await ca.SendAsync(new C2S_MailSend { To = a.Name, Text = "나에게" });
        Assert.Equal(MailCode.Self, (await ca.ReceiveUntilAsync<S2C_MailResult>()).Code);             // s_01997
        await ca.SendAsync(new C2S_MailSend { To = "없는캐릭터", Text = "?" });
        Assert.Equal(MailCode.NoTarget, (await ca.ReceiveUntilAsync<S2C_MailResult>()).Code);         // s_02000
        var weapon = a.Auth.Items.First(i => i.Container == 1).ItemUid;
        await ca.SendAsync(new C2S_MailSend { To = nameB, Text = "무기", ItemUid = weapon, Count = 1 });
        Assert.Equal(MailCode.BadItem, (await ca.ReceiveUntilAsync<S2C_MailResult>()).Code);          // 가방 아이템만

        await ca.SendAsync(new C2S_MailSend { To = nameB, Text = "요혼 선물", ItemUid = Uid(a, Soul1), Count = 30 });
        var d = await ca.ReceiveUntilAsync<S2C_InventoryDelta>(x => x.Reason == InventoryReason.Mail);
        Assert.Contains(d.Changed, x => x.ItemId == Soul1 && x.Count == 20);
        var sent = await ca.ReceiveUntilAsync<S2C_MailResult>(r => r.Code == MailCode.Ok);
        await ca.SendAsync(new C2S_MailSend { To = nameB, Text = "글만" });
        await ca.ReceiveUntilAsync<S2C_MailResult>(r => r.Code == MailCode.Ok);
        // 자동 삭제: 아이템 31일 · 글만 3일
        Assert.Equal(31, await Db<int>("SELECT DATEDIFF(expires_at, created_at) FROM character_mail WHERE mail_id = @m", new { m = sent.MailId }));
        Assert.Equal(3, await Db<int>("SELECT DATEDIFF(expires_at, created_at) FROM character_mail WHERE to_char_id = @chB AND item_id IS NULL", new { chB }));
        Assert.Equal(1, await Db<int>("SELECT COUNT(*) FROM item_log WHERE char_id = @c AND reason = 40 AND delta = -30 AND ref = @m", new { c = a.CharId, m = sent.MailId }));

        // B 접속 → 새 메시지 2 개 (s_00393) → 목록 → 아이템 받기
        var c = await _f.ConnectAsync();
        await c.SendAsync(new C2S_Hello { ProtocolVersion = GhostX.Shared.GxVersion.Protocol, DataVersion = _f.DataVersion });
        await c.ReceiveAsync<S2C_HelloAck>();
        await c.SendAsync(new C2S_Auth { Ticket = _f.Tokens.IssueTicket(accB, chB) });
        var enter = await c.ReceiveUntilAsync<S2C_EnterMap>();
        await c.SendAsync(new C2S_MapReady { MapId = enter.MapId });
        await using var cb = c;
        Assert.Equal(2, (await cb.ReceiveUntilAsync<S2C_MailArrived>()).Unread);
        await cb.SendAsync(new C2S_MailList());
        var list = await cb.ReceiveUntilAsync<S2C_MailList>();
        var gift = list.Mails.First(m => m.ItemId == Soul1);
        Assert.Equal((a.Name, 30, "요혼 선물"), (gift.FromName, gift.Count, gift.Text));
        await cb.SendAsync(new C2S_MailTake { MailId = gift.MailId });
        var got = await cb.ReceiveUntilAsync<S2C_InventoryDelta>(x => x.Reason == InventoryReason.Mail);
        Assert.Contains(got.Changed, x => x.ItemId == Soul1 && x.Count == 30);
        Assert.Equal(MailCode.Ok, (await cb.ReceiveUntilAsync<S2C_MailResult>(r => r.Op == MailOp.Take)).Code);   // s_02006
        // 두 번 받기 → 없음 (복제 방지, s_02004)
        await cb.SendAsync(new C2S_MailTake { MailId = gift.MailId });
        Assert.Equal(MailCode.NoItem, (await cb.ReceiveUntilAsync<S2C_MailResult>(r => r.Op == MailOp.Take)).Code);
        Assert.Equal(30, await Db<int>("SELECT SUM(count) FROM character_item WHERE char_id = @chB AND item_id = @i", new { chB, i = Soul1 }));
        Assert.Equal(1, await Db<int>("SELECT COUNT(*) FROM item_log WHERE char_id = @chB AND reason = 41 AND delta = 30", new { chB }));
        await cb.SendAsync(new C2S_MailDelete { MailId = gift.MailId });
        Assert.Equal(MailCode.Ok, (await cb.ReceiveUntilAsync<S2C_MailResult>(r => r.Op == MailOp.Delete)).Code);
    }

    // ------------------------------------------------------------------ 마켓

    [DbFact]
    public async Task Market_contract_register_buy_and_withdraw()
    {
        var a = await JoinSocial(With(gold: 10000, items: (Soul1, 40)));
        var b = await JoinSocial(With(gold: 2000));
        await using var ca = a.Client; await using var cb = b.Client;

        // 계약 전엔 올리기 불가 → 계약 3000원 (s_02022) → 두 번째는 이미 (s_02023)
        await ca.SendAsync(new C2S_MarketPush { ItemUid = Uid(a, Soul1), Count = 10 });
        Assert.Equal(MarketCode.NotContracted, (await ca.ReceiveUntilAsync<S2C_MarketResult>()).Code);
        await ca.SendAsync(new C2S_MarketContract());
        Assert.Equal((MarketCode.Ok, 7000L), (await ca.ReceiveUntilAsync<S2C_MarketResult>()) is var r0 ? (r0.Code, r0.Gold) : default);
        await ca.SendAsync(new C2S_MarketContract());
        Assert.Equal(MarketCode.AlreadyContracted, (await ca.ReceiveUntilAsync<S2C_MarketResult>()).Code);

        // 올리기 (가방 → 판매 칸) → 판매 시작 개당 100원 × 10 → 수수료 5% = 50원 (s_00279)
        await ca.SendAsync(new C2S_MarketPush { ItemUid = Uid(a, Soul1), Count = 10 });
        Assert.Equal(MarketCode.Ok, (await ca.ReceiveUntilAsync<S2C_MarketResult>(r => r.Op == MarketOp.Push)).Code);
        var mine = await ca.ReceiveUntilAsync<S2C_MarketMine>(m => m.Entries.Count == 1);
        Assert.Equal((SocialRules.MarketSlots, false, 10), (mine.Slots, mine.Entries[0].Selling, mine.Entries[0].Count));
        var listing = mine.Entries[0].ListingId;
        await ca.SendAsync(new C2S_MarketSell { ListingId = listing, Price = 100 });
        var sell = await ca.ReceiveUntilAsync<S2C_MarketResult>(r => r.Op == MarketOp.Sell);
        Assert.Equal((MarketCode.Ok, 50L, 6950L), (sell.Code, sell.Amount, sell.Gold));
        // 판매 칸 3 (추정 기본) — 넷째는 거절
        for (int i = 0; i < 2; i++)
        {
            await ca.SendAsync(new C2S_MarketPush { ItemUid = Uid(a, Soul1), Count = 1 });
            Assert.Equal(MarketCode.Ok, (await ca.ReceiveUntilAsync<S2C_MarketResult>(r => r.Op == MarketOp.Push)).Code);
        }
        await ca.SendAsync(new C2S_MarketPush { ItemUid = Uid(a, Soul1), Count = 1 });
        Assert.Equal(MarketCode.SlotsFull, (await ca.ReceiveUntilAsync<S2C_MarketResult>(r => r.Op == MarketOp.Push)).Code);

        // 검색 → 판매 중인 것만 (올려만 둔 칸은 안 보임)
        await cb.SendAsync(new C2S_MarketSearch { Query = "요혼" });
        var found = await cb.ReceiveUntilAsync<S2C_MarketList>();
        Assert.Equal(1, found.Total);
        Assert.Equal((a.Name, 100L, 10), (found.Entries[0].SellerName, found.Entries[0].Price, found.Entries[0].Count));

        // 자기 물건 (s_01365) · 값 바뀜 (s_01364) · 돈 모자람 (s_01362)
        await ca.SendAsync(new C2S_MarketBuy { ListingId = listing, Count = 1, Price = 100 });
        Assert.Equal(MarketCode.OwnItem, (await ca.ReceiveUntilAsync<S2C_MarketResult>(r => r.Op == MarketOp.Buy)).Code);
        await cb.SendAsync(new C2S_MarketBuy { ListingId = listing, Count = 1, Price = 90 });
        Assert.Equal(MarketCode.PriceChanged, (await cb.ReceiveUntilAsync<S2C_MarketResult>(r => r.Op == MarketOp.Buy)).Code);
        await cb.SendAsync(new C2S_MarketBuy { ListingId = listing, Count = 30, Price = 100 });
        Assert.Equal(MarketCode.NoGold, (await cb.ReceiveUntilAsync<S2C_MarketResult>(r => r.Op == MarketOp.Buy)).Code);

        // 4개만 사기 (나눠 사기) → B −400원, A 판매수익 400 (바로 돈이 아님)
        await cb.SendAsync(new C2S_MarketBuy { ListingId = listing, Count = 4, Price = 100 });
        var bought = await cb.ReceiveUntilAsync<S2C_MarketResult>(r => r.Op == MarketOp.Buy);
        Assert.Equal((MarketCode.Ok, 1600L), (bought.Code, bought.Gold));
        var sold = await ca.ReceiveUntilAsync<S2C_MarketSold>();
        Assert.Equal((Soul1, 4, 400L, false), (sold.ItemId, sold.Count, sold.Gains, sold.AllSold));
        Assert.Equal(4, await Db<int>("SELECT SUM(count) FROM character_item WHERE char_id = @c AND item_id = @i", new { c = b.CharId, i = Soul1 }));
        Assert.Equal(6, await Db<int>("SELECT count FROM market_listing WHERE listing_id = @listing", new { listing }));
        Assert.Equal(400L, await Db<long>("SELECT market_gains FROM `character` WHERE char_id = @c", new { c = a.CharId }));
        // 나머지 6개 → 모두 팔림 (s_02028)
        await cb.SendAsync(new C2S_MarketBuy { ListingId = listing, Count = 6, Price = 100 });
        Assert.Equal(MarketCode.Ok, (await cb.ReceiveUntilAsync<S2C_MarketResult>(r => r.Op == MarketOp.Buy)).Code);
        Assert.True((await ca.ReceiveUntilAsync<S2C_MarketSold>()).AllSold);
        await cb.SendAsync(new C2S_MarketBuy { ListingId = listing, Count = 1, Price = 100 });
        Assert.Equal(MarketCode.Gone, (await cb.ReceiveUntilAsync<S2C_MarketResult>(r => r.Op == MarketOp.Buy)).Code);   // s_01358

        // 인출 (s_02020) → 돈 6950 + 1000
        await ca.SendAsync(new C2S_MarketWithdraw());
        var w = await ca.ReceiveUntilAsync<S2C_MarketResult>(r => r.Op == MarketOp.Withdraw);
        Assert.Equal((MarketCode.Ok, 1000L, 7950L), (w.Code, w.Amount, w.Gold));
        Assert.Equal((7950L, 0L), (await Db<long>("SELECT gold FROM `character` WHERE char_id = @c", new { c = a.CharId }),
                                   await Db<long>("SELECT market_gains FROM `character` WHERE char_id = @c", new { c = a.CharId })));
        // 판매취소 → 가방으로 (9716)
        var rest = (await Db<long>("SELECT MIN(listing_id) FROM market_listing WHERE seller_id = @c", new { c = a.CharId }));
        await ca.SendAsync(new C2S_MarketPop { ListingId = rest });
        Assert.Equal(MarketCode.Ok, (await ca.ReceiveUntilAsync<S2C_MarketResult>(r => r.Op == MarketOp.Pop)).Code);
        Assert.Equal(1, await Db<int>("SELECT COUNT(*) FROM item_log WHERE char_id = @c AND reason = 44 AND ref = @rest", new { c = a.CharId, rest }));
    }

    // ------------------------------------------------------------------ 크루

    async Task MakeParty(GameServerFixture.Joined leader, params GameServerFixture.Joined[] members)
    {
        foreach (var m in members)
        {
            await leader.Client.SendAsync(new C2S_PartyInvite { TargetId = m.CharId });
            await m.Client.ReceiveUntilAsync<S2C_PartyInvited>();
            await m.Client.SendAsync(new C2S_PartyAnswer { InviterId = leader.CharId, Accept = true });
            await leader.Client.ReceiveUntilAsync<S2C_PartyState>(s => s.Members.Any(x => x.CharId == m.CharId));
        }
    }

    [DbFact]
    public async Task Crew_create_with_party_agreement_then_invite_grade_kick_leave()
    {
        var a = await JoinSocial(With(gold: 150000, level: 12));
        var b = await JoinSocial(With(level: 10));
        var c = await JoinSocial(With(level: 15));
        var d = await JoinSocial(With(level: 3));
        await using var ca = a.Client; await using var cb = b.Client; await using var cc = c.Client; await using var cd = d.Client;
        var crewName = "하늘" + (a.CharId % 100000);   // "크루" 자체가 원작 금지어

        // 파티 없음 → 파티원 부족 (s_01258)
        await ca.SendAsync(new C2S_CrewCreate { Name = crewName });
        Assert.Equal(CrewCode.PartyTooSmall, (await ca.ReceiveUntilAsync<S2C_CrewResult>()).Code);
        await MakeParty(a, b);
        await ca.SendAsync(new C2S_CrewCreate { Name = crewName });
        Assert.Equal(CrewCode.PartyTooSmall, (await ca.ReceiveUntilAsync<S2C_CrewResult>()).Code);   // 2명 < 3명 (트위너 대사)
        await MakeParty(a, c);
        // 금지어 (s_00144) — 원작 list_rejection
        await ca.SendAsync(new C2S_CrewCreate { Name = "개새끼들" });
        Assert.Equal(CrewCode.BadName, (await ca.ReceiveUntilAsync<S2C_CrewResult>()).Code);

        await ca.SendAsync(new C2S_CrewCreate { Name = crewName });
        Assert.Equal(CrewCode.Asked, (await ca.ReceiveUntilAsync<S2C_CrewResult>()).Code);
        var askB = await cb.ReceiveUntilAsync<S2C_CrewCreateAsk>();
        Assert.Equal((a.Name, crewName), (askB.LeaderName, askB.CrewName));
        await cc.ReceiveUntilAsync<S2C_CrewCreateAsk>();
        await cb.SendAsync(new C2S_CrewCreateAnswer { LeaderId = a.CharId, Accept = true });
        await cc.SendAsync(new C2S_CrewCreateAnswer { LeaderId = a.CharId, Accept = true });
        var st = await ca.ReceiveUntilAsync<S2C_CrewState>(s => s.Members.Count == 3);
        Assert.Equal(crewName, st.Name);
        Assert.Equal(CrewGrade.Master, st.Members.First(m => m.CharId == a.CharId).Grade);
        Assert.Equal(CrewCode.Ok, (await cb.ReceiveUntilAsync<S2C_CrewResult>(r => r.Op == CrewOp.Create && r.Code == CrewCode.Ok)).Code);
        Assert.Equal(150000 - SocialRules.CrewCreateFee, await Db<long>("SELECT gold FROM `character` WHERE char_id = @c", new { c = a.CharId }));
        Assert.Equal(3, await Db<int>("SELECT COUNT(*) FROM crew_member m JOIN crew c ON c.crew_id = m.crew_id WHERE c.name = @crewName", new { crewName }));

        // 크루 채팅 (/g) → 크루원만
        await cb.SendAsync(new C2S_Chat { Channel = ChatChannel.Crew, Text = "크루 안녕" });
        Assert.Equal("크루 안녕", (await cc.ReceiveUntilAsync<S2C_ChatBroadcast>(x => x.Channel == ChatChannel.Crew)).Text);
        await cd.ExpectNoneAsync<S2C_ChatBroadcast>(x => x.Channel == ChatChannel.Crew);

        // 초대: 크루원은 권한 없음 (s_01273) → 크루장이 D 초대 → 가입 (s_01291)
        await cb.SendAsync(new C2S_CrewInvite { TargetId = d.CharId });
        Assert.Equal(CrewCode.NoPermission, (await cb.ReceiveUntilAsync<S2C_CrewResult>(r => r.Op == CrewOp.Invite)).Code);
        await ca.SendAsync(new C2S_CrewInvite { TargetId = d.CharId });
        Assert.Equal(CrewCode.Invited, (await ca.ReceiveUntilAsync<S2C_CrewResult>(r => r.Op == CrewOp.Invite)).Code);
        Assert.Equal(crewName, (await cd.ReceiveUntilAsync<S2C_CrewInvited>()).CrewName);
        await cd.SendAsync(new C2S_CrewInviteAnswer { FromId = a.CharId, Accept = true });
        await cd.ReceiveUntilAsync<S2C_CrewState>(s => s.Members.Count == 4);

        // 등급: 진급 (부크루장) · 다시 진급 불가 (s_01288) · 크루원은 등급 못 바꿈 (s_01284)
        await ca.SendAsync(new C2S_CrewGrade { CharId = b.CharId, Up = true });
        await ca.ReceiveUntilAsync<S2C_CrewState>(s => s.Members.Any(m => m.CharId == b.CharId && m.Grade == CrewGrade.SubMaster));
        await ca.SendAsync(new C2S_CrewGrade { CharId = b.CharId, Up = true });
        Assert.Equal(CrewCode.CannotPromote, (await ca.ReceiveUntilAsync<S2C_CrewResult>(r => r.Op == CrewOp.Grade && r.Code != CrewCode.Ok)).Code);
        await cc.SendAsync(new C2S_CrewGrade { CharId = d.CharId, Up = true });
        Assert.Equal(CrewCode.NoPermission, (await cc.ReceiveUntilAsync<S2C_CrewResult>(r => r.Op == CrewOp.Grade && r.Code != CrewCode.Ok)).Code);

        // 추방 (s_00359) · 탈퇴 (s_00360) · 크루장은 크루원이 남으면 탈퇴 불가
        await ca.SendAsync(new C2S_CrewKick { CharId = c.CharId });
        Assert.Equal(0L, (await cc.ReceiveUntilAsync<S2C_CrewState>(s => s.CrewId == 0)).CrewId);
        await cd.SendAsync(new C2S_CrewLeave());
        await cd.ReceiveUntilAsync<S2C_CrewState>(s => s.CrewId == 0);
        await ca.SendAsync(new C2S_CrewLeave());
        Assert.Equal(CrewCode.MasterLeave, (await ca.ReceiveUntilAsync<S2C_CrewResult>(r => r.Op == CrewOp.Leave && r.Code != CrewCode.Ok)).Code);
        Assert.Equal(2, await Db<int>("SELECT COUNT(*) FROM crew_member m JOIN crew c ON c.crew_id = m.crew_id WHERE c.name = @crewName", new { crewName }));

        // 위임 → B 크루장 (s_00383)
        await ca.SendAsync(new C2S_CrewDelegate { CharId = b.CharId });
        await cb.ReceiveUntilAsync<S2C_CrewState>(s => s.Members.Any(m => m.CharId == b.CharId && m.Grade == CrewGrade.Master));

        // 크루 목록 ([크루정보])
        await cd.SendAsync(new C2S_CrewList());
        var list = await cd.ReceiveUntilAsync<S2C_CrewList>();
        Assert.Contains(list.Crews, x => x.Name == crewName && x.Members == 2 && x.MasterName == b.Name);
    }
}
