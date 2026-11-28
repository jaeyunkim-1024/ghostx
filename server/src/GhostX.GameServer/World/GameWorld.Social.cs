using Dapper;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;
using MySqlConnector;

namespace GhostX.GameServer.World;

/// <summary>
/// 플레이어끼리 기능 공통 + 귓속말 + 친구 (2026-11-28 SOCIAL). 근거 01.Rebuild/03.원작_동작_분석/26-거래_친구_마켓_크루.md
/// - 원작은 커뮤니티 서버(귓말 55014 · 친구 35002~35306 · 크루 25xxx)와 게임 서버(거래 · 쪽지 · 마켓 정산)를 나눴지만 리메이크는 게임 서버 하나.
/// - 귓속말·크루 채팅: 사용자 확정 규칙대로 Redis 채팅 버스(IChatBus) 경유 — 서버 메모리·DB 에 남기지 않고 접속 중인 사람에게만.
/// - 친구·크루·마켓 수익 상태는 접속할 때 DB 에서 읽어 로직 스레드 메모리(_social)에 둠. 바뀌면 DB 먼저, 성공하면 메모리·클라.
/// 거래 = GameWorld.Trade.cs · 쪽지 = GameWorld.Mail.cs · 마켓 = GameWorld.Market.cs · 크루 = GameWorld.Crew.cs
/// </summary>
public sealed partial class GameWorld
{
    sealed class FriendRow
    {
        public string Name = "";
        public string Group = SocialRules.DefaultGroup;
        public short Level;
        public int MapId;
    }

    /// <summary>접속 중인 캐릭터의 친구·크루·마켓 상태 (로직 스레드)</summary>
    sealed class SocialState
    {
        public bool Loaded;
        /// <summary>사용자가 만든 그룹 (기본 "친구" 는 빼고)</summary>
        public List<string> Groups = new();
        public Dictionary<long, FriendRow> Friends = new();
        public long CrewId;
        public bool MarketContract;
        public long MarketGains;
        /// <summary>마지막으로 귓말을 보낸 사람 (/[ 대답) · 보낸 대상 (/])</summary>
        public string LastWhisperFrom = "", LastWhisperTo = "";
    }

    readonly Dictionary<long, SocialState> _social = new();
    /// <summary>친구 신청 받은 사람 → (신청한 사람, 넣을 그룹, 만료). 원작: 동시에 한 사람만 (s_01316 · s_01317)</summary>
    readonly Dictionary<long, (long From, string Group, DateTime Expires)> _friendInvites = new();

    static readonly TimeSpan AnswerLifetime = TimeSpan.FromSeconds(SocialRules.AnswerSeconds);

    SocialState Social(Player p)
    {
        if (!_social.TryGetValue(p.CharId, out var s)) _social[p.CharId] = s = new SocialState();
        return s;
    }

    Player? Online(long charId) => _players.TryGetValue(charId, out var p) ? p : null;

    Player? OnlineByName(string name) =>
        string.IsNullOrWhiteSpace(name) ? null : _players.Values.FirstOrDefault(x => string.Equals(x.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

    static long UnixMs(DateTime utc) => new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeMilliseconds();

    // ------------------------------------------------------------------ 입구 (GameWorld.cs 에서 한 줄씩 부름)

    /// <summary>OnMessage 앞단: 이 파일들이 맡는 메시지면 처리하고 true</summary>
    bool OnSocialMessage(Player p, object msg)
    {
        switch (msg)
        {
            // 거래 (GameWorld.Trade.cs)
            case C2S_TradeRequest m: OnTradeRequest(p, m.TargetId); return true;
            case C2S_TradeAnswer m: OnTradeAnswer(p, m.FromId, m.Accept); return true;
            case C2S_TradeOffer m: OnTradeOffer(p, m); return true;
            case C2S_TradeGold m: OnTradeGold(p, m.Gold); return true;
            case C2S_TradeReady m: OnTradeReady(p, m.Ready); return true;
            case C2S_TradeConfirm: OnTradeConfirm(p); return true;
            case C2S_TradeCancel: CancelTrade(p, TradeCode.Cancelled); return true;
            // 친구
            case C2S_FriendAdd m: OnFriendAdd(p, m.Name, m.Group); return true;
            case C2S_FriendAnswer m: OnFriendAnswer(p, m.FromId, m.Accept); return true;
            case C2S_FriendDelete m: OnFriendDelete(p, m.CharId); return true;
            case C2S_FriendGroupAdd m: OnFriendGroupAdd(p, m.Name); return true;
            case C2S_FriendGroupDelete m: OnFriendGroupDelete(p, m.Name); return true;
            case C2S_FriendMove m: OnFriendMove(p, m.CharId, m.Group); return true;
            // 쪽지 (GameWorld.Mail.cs)
            case C2S_MailSend m: OnMailSend(p, m); return true;
            case C2S_MailList: OnMailList(p); return true;
            case C2S_MailTake m: OnMailTake(p, m.MailId); return true;
            case C2S_MailDelete m: OnMailDelete(p, m.MailId); return true;
            case C2S_MailRead m: OnMailRead(p, m.MailId); return true;
            // 마켓 (GameWorld.Market.cs)
            case C2S_MarketContract: OnMarketContract(p); return true;
            case C2S_MarketSearch m: OnMarketSearch(p, m); return true;
            case C2S_MarketMine: OnMarketMine(p); return true;
            case C2S_MarketPush m: OnMarketPush(p, m.ItemUid, m.Count); return true;
            case C2S_MarketSell m: OnMarketSell(p, m.ListingId, m.Price); return true;
            case C2S_MarketPop m: OnMarketPop(p, m.ListingId); return true;
            case C2S_MarketBuy m: OnMarketBuy(p, m); return true;
            case C2S_MarketWithdraw: OnMarketWithdraw(p); return true;
            // 크루 (GameWorld.Crew.cs)
            case C2S_CrewCreate m: OnCrewCreate(p, m.Name); return true;
            case C2S_CrewCreateAnswer m: OnCrewCreateAnswer(p, m.LeaderId, m.Accept); return true;
            case C2S_CrewInvite m: OnCrewInvite(p, m.TargetId); return true;
            case C2S_CrewInviteAnswer m: OnCrewInviteAnswer(p, m.FromId, m.Accept); return true;
            case C2S_CrewLeave: OnCrewLeave(p); return true;
            case C2S_CrewKick m: OnCrewKick(p, m.CharId); return true;
            case C2S_CrewGrade m: OnCrewGrade(p, m.CharId, m.Up); return true;
            case C2S_CrewDelegate m: OnCrewDelegate(p, m.CharId); return true;
            case C2S_CrewNotice m: OnCrewNotice(p, m.Text); return true;
            case C2S_CrewList: OnCrewList(p); return true;
        }
        return false;
    }

    sealed class SocialLoad
    {
        public List<string> Groups = new();
        public List<(long Id, string Name, string Group, short Level, int MapId)> Friends = new();
        public long CrewId;
        public bool Contract;
        public long Gains;
        public int Unread;
    }

    /// <summary>입장 끝 (OnJoin): 같은 캐릭터의 거래가 남아 있으면 정리 → 친구·크루·마켓·쪽지 상태 읽기</summary>
    void OnSocialJoin(Player p)
    {
        CancelTrade(p, TradeCode.Cancelled);   // 중복 접속으로 밀려난 세션의 거래 창은 새 세션에 없음
        var s = Social(p);
        s.Loaded = false;
        var charId = p.CharId;
        RunDb(p, "social_load", async (c, tx) =>
        {
            var r = new SocialLoad();
            r.Groups = (await c.QueryAsync<string>("SELECT name FROM friend_group WHERE char_id = @charId ORDER BY created_at, name", new { charId }, tx)).ToList();
            foreach (var f in await c.QueryAsync<(long, string, string, short, int)>(
                         "SELECT f.friend_id, ch.name, f.group_name, ch.level, ch.map_id FROM friend f JOIN `character` ch ON ch.char_id = f.friend_id WHERE f.char_id = @charId AND ch.deleted_at IS NULL",
                         new { charId }, tx))
                r.Friends.Add(f);
            r.CrewId = await c.ExecuteScalarAsync<long?>("SELECT crew_id FROM crew_member WHERE char_id = @charId", new { charId }, tx) ?? 0;
            var m = await c.QuerySingleAsync<(sbyte, long)>("SELECT market_contract, market_gains FROM `character` WHERE char_id = @charId", new { charId }, tx);
            r.Contract = m.Item1 != 0; r.Gains = m.Item2;
            await c.ExecuteAsync("DELETE FROM character_mail WHERE to_char_id = @charId AND expires_at < UTC_TIMESTAMP()", new { charId }, tx);
            r.Unread = await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM character_mail WHERE to_char_id = @charId AND is_read = 0", new { charId }, tx);
            return r;
        },
        (ok, result) =>
        {
            if (Online(charId) != p) return;   // 그 사이 나감
            if (!ok) { _log.LogError("친구·크루 상태 읽기 실패: 캐릭터 {Char}", charId); return; }
            var r = (SocialLoad)result!;
            s.Groups = r.Groups;
            s.Friends = r.Friends.ToDictionary(f => f.Id, f => new FriendRow { Name = f.Name, Group = f.Group, Level = f.Level, MapId = f.MapId });
            s.CrewId = r.CrewId;
            s.MarketContract = r.Contract;
            s.MarketGains = r.Gains;
            s.Loaded = true;
            SendFriendList(p);
            // 접속 알림: 나를 친구로 둔 접속 중인 사람의 목록만 갱신 (원작 알림 문장 없음 — 26 문서 §4)
            foreach (var fid in s.Friends.Keys) if (Online(fid) is { } f) NotifyFriendStatus(f, p, online: true);
            if (r.CrewId != 0) LoadCrewThenSend(p, r.CrewId);
            else p.Session.Send(new S2C_CrewState());
            if (r.Unread > 0) p.Session.Send(new S2C_MailArrived { Unread = r.Unread });
        });
    }

    /// <summary>나감 (RemovePlayer): 거래 취소 · 받은·보낸 초대 정리 · 친구·크루원에게 종료 상태</summary>
    void OnSocialLeave(Player p)
    {
        CancelTrade(p, TradeCode.Cancelled);
        _tradeRequests.Remove(p.CharId);
        foreach (var k in _tradeRequests.Where(kv => kv.Value.From == p.CharId).Select(kv => kv.Key).ToList()) _tradeRequests.Remove(k);
        _friendInvites.Remove(p.CharId);
        foreach (var k in _friendInvites.Where(kv => kv.Value.From == p.CharId).Select(kv => kv.Key).ToList()) _friendInvites.Remove(k);
        CrewLeaveCleanup(p);
        if (_social.Remove(p.CharId, out var s) && s.Loaded)
        {
            foreach (var fid in s.Friends.Keys)
                if (Online(fid) is { } f && f != p) NotifyFriendStatus(f, p, online: false);
            if (s.CrewId != 0) BroadcastCrewState(s.CrewId, except: p.CharId);
        }
    }

    /// <summary>1초마다: 응답 시간 지난 초대 · 거래 거리</summary>
    void SocialTick(DateTime now)
    {
        foreach (var (target, inv) in _friendInvites.Where(kv => kv.Value.Expires < now).ToList())
        {
            _friendInvites.Remove(target);
            if (Online(inv.From) is { } from) from.Session.Send(new S2C_FriendResult { Code = FriendCode.Timeout, Name = Online(target)?.Name ?? "" });
        }
        TradeTick(now);
        CrewTick(now);
    }

    // ------------------------------------------------------------------ 귓속말 · 크루 채팅 (Redis 버스)

    /// <summary>OnChat 앞단: 귓속말·크루 채널 (원작 55014 · 25xxx) → 버스에 싣기만 하고 전달은 DeliverSocialChat</summary>
    void OnSocialChat(Player p, C2S_Chat c, string text)
    {
        var s = Social(p);
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (c.Channel == ChatChannel.Whisper)
        {
            var target = OnlineByName(c.Target ?? "");
            if (target == null) { p.Session.Send(new S2C_WhisperFail { Code = WhisperFailCode.NotOnline, TargetName = (c.Target ?? "").Trim() }); return; }
            if (target == p) { p.Session.Send(new S2C_WhisperFail { Code = WhisperFailCode.Self, TargetName = target.Name }); return; }
            byte kind = s.Friends.ContainsKey(target.CharId) ? (byte)1
                : s.CrewId != 0 && _social.TryGetValue(target.CharId, out var ts) && ts.CrewId == s.CrewId ? (byte)2 : (byte)0;
            s.LastWhisperTo = target.Name;
            _chat.Publish(new S2C_ChatBroadcast
            {
                Channel = ChatChannel.Whisper, SenderId = p.CharId, SenderName = p.Name, Text = text, Time = now,
                TargetId = target.CharId, TargetName = target.Name, WhisperKind = kind,
            });
            return;
        }
        // 크루 채팅 (/g)
        if (s.CrewId == 0) { p.Session.Send(new S2C_SystemNotice { Text = "크루에 소속되어 있지 않습니다." }); return; }   // s_01285
        _chat.Publish(new S2C_ChatBroadcast { Channel = ChatChannel.Crew, SenderId = p.CharId, SenderName = p.Name, Text = text, Time = now, CrewId = s.CrewId });
    }

    /// <summary>버스를 돌아온 귓속말 → 보낸 사람·받는 사람만 / 크루 채팅 → 이 서버의 그 크루원만. 처리했으면 true</summary>
    bool DeliverSocialChat(S2C_ChatBroadcast c)
    {
        if (c.Channel == ChatChannel.Whisper)
        {
            if (Online(c.SenderId) is { } from) from.Session.Send(c);
            if (Online(c.TargetId) is { } to && to.CharId != c.SenderId)
            {
                to.Session.Send(c);
                if (_social.TryGetValue(to.CharId, out var ts)) ts.LastWhisperFrom = c.SenderName;
            }
            return true;
        }
        if (c.Channel == ChatChannel.Crew)
        {
            foreach (var (id, s) in _social)
                if (s.CrewId == c.CrewId && Online(id) is { } m) m.Session.Send(c);
            return true;
        }
        return false;
    }

    // ------------------------------------------------------------------ 친구 (원작 35002 ~ 35306)

    FriendInfo FriendInfoOf(long id, FriendRow r)
    {
        var on = Online(id);
        return new FriendInfo
        {
            CharId = id, Name = on?.Name ?? r.Name, Group = r.Group,
            Level = on?.Level ?? r.Level, MapId = on?.Room.MapId ?? r.MapId, Online = on != null,
        };
    }

    void SendFriendList(Player p)
    {
        var s = Social(p);
        var msg = new S2C_FriendList();
        msg.Groups.Add(SocialRules.DefaultGroup);
        msg.Groups.AddRange(s.Groups);
        foreach (var (id, r) in s.Friends.OrderBy(kv => kv.Value.Name)) msg.Friends.Add(FriendInfoOf(id, r));
        p.Session.Send(msg);
    }

    /// <summary>to 의 친구 목록에서 who 의 상태 갱신</summary>
    void NotifyFriendStatus(Player to, Player who, bool online)
    {
        if (!_social.TryGetValue(to.CharId, out var ts) || !ts.Friends.TryGetValue(who.CharId, out var row)) return;
        row.Name = who.Name; row.Level = who.Level; row.MapId = who.Room.MapId;
        var info = FriendInfoOf(who.CharId, row);
        info.Online = online;
        to.Session.Send(new S2C_FriendStatus { Friend = info });
    }

    static void FriendResult(Player p, FriendCode code, string name) => p.Session.Send(new S2C_FriendResult { Code = code, Name = name });
    static void FriendOpResult(Player p, FriendOp op, FriendOpCode code, string name = "") => p.Session.Send(new S2C_FriendOpResult { Op = op, Code = code, Name = name });

    bool HasGroup(SocialState s, string g) => g == SocialRules.DefaultGroup || s.Groups.Contains(g);

    void OnFriendAdd(Player p, string name, string group)
    {
        var s = Social(p);
        if (!s.Loaded) { FriendResult(p, FriendCode.NotFound, name); return; }
        var target = OnlineByName(name);
        // 원작 상자 "%s님이 친구초대를 하였습니다. 수락하시겠습니까?" 는 접속 중인 사람에게만 뜸 → 접속 중이 아니면 s_01312 (찾을 수 없음)
        if (target == null) { FriendResult(p, FriendCode.NotFound, (name ?? "").Trim()); return; }
        if (target == p) { FriendResult(p, FriendCode.Self, p.Name); return; }
        if (s.Friends.ContainsKey(target.CharId)) { FriendResult(p, FriendCode.AlreadyFriend, target.Name); return; }
        if (s.Friends.Count >= SocialRules.FriendMax) { FriendResult(p, FriendCode.MyListFull, target.Name); return; }
        var ts = Social(target);
        if (ts.Loaded && ts.Friends.Count >= SocialRules.FriendMax) { FriendResult(p, FriendCode.TheirListFull, target.Name); return; }
        if (_friendInvites.Values.Any(v => v.From == p.CharId)) { FriendResult(p, FriendCode.Twice, target.Name); return; }
        if (_friendInvites.ContainsKey(target.CharId) || _friendInvites.ContainsKey(p.CharId)) { FriendResult(p, FriendCode.PartnerBusy, target.Name); return; }
        var g = string.IsNullOrWhiteSpace(group) || !HasGroup(s, group.Trim()) ? SocialRules.DefaultGroup : group.Trim();
        _friendInvites[target.CharId] = (p.CharId, g, DateTime.UtcNow + AnswerLifetime);
        target.Session.Send(new S2C_FriendInvited { FromId = p.CharId, FromName = p.Name });
        FriendResult(p, FriendCode.Requested, target.Name);
    }

    void OnFriendAnswer(Player p, long fromId, bool accept)
    {
        if (!_friendInvites.TryGetValue(p.CharId, out var inv) || inv.From != fromId) { FriendResult(p, FriendCode.Timeout, ""); return; }
        _friendInvites.Remove(p.CharId);
        var from = Online(fromId);
        if (from == null) { FriendResult(p, FriendCode.NotFound, ""); return; }
        if (!accept) { FriendResult(from, FriendCode.Declined, p.Name); return; }
        var sa = Social(from); var sb = Social(p);
        if (sa.Friends.ContainsKey(p.CharId)) { FriendResult(from, FriendCode.AlreadyFriend, p.Name); return; }
        if (sa.Friends.Count >= SocialRules.FriendMax) { FriendResult(from, FriendCode.MyListFull, p.Name); return; }
        if (sb.Friends.Count >= SocialRules.FriendMax) { FriendResult(from, FriendCode.TheirListFull, p.Name); return; }
        long a = from.CharId, b = p.CharId; var g = HasGroup(sa, inv.Group) ? inv.Group : SocialRules.DefaultGroup;
        RunDb(p, "friend_add", async (c, tx) =>
        {
            await c.ExecuteAsync("INSERT INTO friend (char_id, friend_id, group_name) VALUES (@a, @b, @g), (@b, @a, @d)",
                new { a, b, g, d = SocialRules.DefaultGroup }, tx);
            return null;
        },
        (ok, _) =>
        {
            if (!ok) { _log.LogError("친구 추가 DB 실패: {A} ↔ {B}", a, b); if (Online(a) is { } x) FriendResult(x, FriendCode.NotFound, p.Name); return; }
            if (Online(a) is { } pa && _social.TryGetValue(a, out var s1))
            {
                s1.Friends[b] = new FriendRow { Name = p.Name, Group = g, Level = p.Level, MapId = p.Room.MapId };
                SendFriendList(pa);
                FriendResult(pa, FriendCode.Added, p.Name);
            }
            if (Online(b) is { } pb && _social.TryGetValue(b, out var s2))
            {
                s2.Friends[a] = new FriendRow { Name = from.Name, Group = SocialRules.DefaultGroup, Level = from.Level, MapId = from.Room.MapId };
                SendFriendList(pb);
                FriendResult(pb, FriendCode.Added, from.Name);
            }
            _log.LogInformation("친구 맺음: {A} ↔ {B}", a, b);
        });
    }

    void OnFriendDelete(Player p, long friendId)
    {
        var s = Social(p);
        if (!s.Friends.TryGetValue(friendId, out var row)) { FriendOpResult(p, FriendOp.Delete, FriendOpCode.NotFriend); return; }
        long a = p.CharId, b = friendId;
        RunDb(p, "friend_delete", async (c, tx) =>
        {
            await c.ExecuteAsync("DELETE FROM friend WHERE (char_id = @a AND friend_id = @b) OR (char_id = @b AND friend_id = @a)", new { a, b }, tx);
            return null;
        },
        (ok, _) =>
        {
            if (Online(a) is not { } pa) return;
            if (!ok) { FriendOpResult(pa, FriendOp.Delete, FriendOpCode.DbError, row.Name); return; }
            s.Friends.Remove(b);
            SendFriendList(pa);
            FriendOpResult(pa, FriendOp.Delete, FriendOpCode.Ok, row.Name);   // s_00355 %s님이 친구목록에서 삭제되었습니다.
            if (Online(b) is { } pb && _social.TryGetValue(b, out var s2) && s2.Friends.Remove(a)) SendFriendList(pb);
        });
    }

    void OnFriendGroupAdd(Player p, string name)
    {
        var s = Social(p);
        var g = (name ?? "").Trim();
        if (!SocialRules.GroupNameOk(g)) { FriendOpResult(p, FriendOp.GroupAdd, FriendOpCode.BadName, g); return; }
        if (HasGroup(s, g)) { FriendOpResult(p, FriendOp.GroupAdd, FriendOpCode.GroupExists, g); return; }
        if (1 + s.Groups.Count >= SocialRules.FriendGroupMax) { FriendOpResult(p, FriendOp.GroupAdd, FriendOpCode.GroupLimit, g); return; }
        var charId = p.CharId;
        RunDb(p, "friend_group_add", async (c, tx) =>
        {
            await c.ExecuteAsync("INSERT INTO friend_group (char_id, name) VALUES (@charId, @g)", new { charId, g }, tx);
            return null;
        },
        (ok, _) =>
        {
            if (Online(charId) != p) return;
            if (!ok) { FriendOpResult(p, FriendOp.GroupAdd, FriendOpCode.DbError, g); return; }
            if (!s.Groups.Contains(g)) s.Groups.Add(g);
            SendFriendList(p);
            FriendOpResult(p, FriendOp.GroupAdd, FriendOpCode.Ok, g);
        });
    }

    void OnFriendGroupDelete(Player p, string name)
    {
        var s = Social(p);
        var g = (name ?? "").Trim();
        if (g == SocialRules.DefaultGroup) { FriendOpResult(p, FriendOp.GroupDelete, FriendOpCode.DefaultGroup, g); return; }
        if (!s.Groups.Contains(g)) { FriendOpResult(p, FriendOp.GroupDelete, FriendOpCode.NoGroup, g); return; }
        if (s.Friends.Values.Any(f => f.Group == g)) { FriendOpResult(p, FriendOp.GroupDelete, FriendOpCode.GroupNotEmpty, g); return; }
        var charId = p.CharId;
        RunDb(p, "friend_group_delete", async (c, tx) =>
        {
            await c.ExecuteAsync("DELETE FROM friend_group WHERE char_id = @charId AND name = @g", new { charId, g }, tx);
            return null;
        },
        (ok, _) =>
        {
            if (Online(charId) != p) return;
            if (!ok) { FriendOpResult(p, FriendOp.GroupDelete, FriendOpCode.DbError, g); return; }
            s.Groups.Remove(g);
            SendFriendList(p);
            FriendOpResult(p, FriendOp.GroupDelete, FriendOpCode.Ok, g);   // s_00356
        });
    }

    void OnFriendMove(Player p, long friendId, string group)
    {
        var s = Social(p);
        var g = (group ?? "").Trim();
        if (!s.Friends.TryGetValue(friendId, out var row)) { FriendOpResult(p, FriendOp.Move, FriendOpCode.NotFriend); return; }
        if (!HasGroup(s, g)) { FriendOpResult(p, FriendOp.Move, FriendOpCode.NoGroup, g); return; }
        if (row.Group == g) { FriendOpResult(p, FriendOp.Move, FriendOpCode.SameGroup, g); return; }
        long a = p.CharId, b = friendId;
        RunDb(p, "friend_move", async (c, tx) =>
        {
            await c.ExecuteAsync("UPDATE friend SET group_name = @g WHERE char_id = @a AND friend_id = @b", new { a, b, g }, tx);
            return null;
        },
        (ok, _) =>
        {
            if (Online(a) != p) return;
            if (!ok) { FriendOpResult(p, FriendOp.Move, FriendOpCode.DbError, g); return; }
            row.Group = g;
            SendFriendList(p);
            FriendOpResult(p, FriendOp.Move, FriendOpCode.Ok, row.Name);   // s_00353 %s님이 %s그룹에 추가되었습니다.
        });
    }

    // ------------------------------------------------------------------ 공용: 가방 칸 넣기 계획 (쪽지·마켓에서 받기)

    /// <summary>
    /// 아이템 한 묶음을 가방에 넣는 계획 (겹침 먼저 — 강화·충전된 것은 새 칸). 다 못 넣으면 null.
    /// 반환 = (기존 uid 또는 0, 칸, 새 개수, 더한 양)
    /// </summary>
    List<(long Uid, int Slot, int NewCount, int Added)>? PlanReceive(List<InvItem> bag, int itemId, int count, byte enhance, int soul)
    {
        if (!_data.Items.TryGetValue(itemId, out var def)) return null;
        if (enhance == 0 && soul == 0)
        {
            var slots = bag.Where(i => !(i.ItemId == itemId && (i.Enhance != 0 || i.Soul != 0)))
                .Select(i => new BagPlanner.Slot { ItemUid = i.Uid, ItemId = i.ItemId, SlotIndex = i.Slot, Count = i.Count }).ToList();
            // 강화·충전된 같은 아이템 칸도 자리는 차지함
            foreach (var i in bag.Where(i => i.ItemId == itemId && (i.Enhance != 0 || i.Soul != 0)))
                slots.Add(new BagPlanner.Slot { ItemUid = i.Uid, ItemId = -1, SlotIndex = i.Slot, Count = int.MaxValue });
            var plan = BagPlanner.PlanAdd(slots, def, count);
            return plan?.Select(o => (o.ItemUid, o.SlotIndex, o.NewCount, o.Added)).ToList();
        }
        var used = new HashSet<int>(bag.Select(i => (int)i.Slot));
        var list = new List<(long, int, int, int)>();
        int stack = Math.Max(1, def.Stack), left = count;
        for (int i = 0; i < BagPlanner.BagSlots && left > 0; i++)
        {
            if (used.Contains(i)) continue;
            int add = Math.Min(stack, left);
            list.Add((0, i, add, add)); used.Add(i); left -= add;
        }
        return left == 0 ? list : null;
    }

    /// <summary>계획대로 가방에 넣고 item_log (쪽지 41 · 마켓 43·44). 반환 = 바뀐 칸</summary>
    static async Task<List<ItemSlotInfo>> ApplyReceive(MySqlConnection c, MySqlTransaction tx, long charId, int itemId, byte enhance, int soul,
        List<(long Uid, int Slot, int NewCount, int Added)> plan, int reason, long reference)
    {
        var changed = new List<ItemSlotInfo>();
        foreach (var op in plan)
        {
            long uid = op.Uid;
            if (uid == 0)
                uid = await c.ExecuteScalarAsync<long>(
                    "INSERT INTO character_item (char_id, item_id, container, slot, count, enhance, soul) VALUES (@charId, @itemId, 0, @slot, @count, @enhance, @soul); SELECT LAST_INSERT_ID();",
                    new { charId, itemId, slot = op.Slot, count = op.NewCount, enhance, soul }, tx);
            else
            {
                int n = await c.ExecuteAsync("UPDATE character_item SET count = @count WHERE item_uid = @uid AND char_id = @charId AND container = 0 AND count = @old",
                    new { count = op.NewCount, uid, charId, old = op.NewCount - op.Added }, tx);
                if (n != 1) throw new InvalidOperationException($"가방 칸 {uid} 개수가 예상과 다름 (받기 중단)");
            }
            await InsertLog(c, tx, charId, uid, itemId, op.Added, reason, reference);
            changed.Add(new ItemSlotInfo { ItemUid = uid, ItemId = itemId, Container = 0, Slot = (short)op.Slot, Count = op.NewCount, Enhance = enhance, Soul = soul });
        }
        return changed;
    }

    /// <summary>가방에서 count 만큼 빼기 (개수 조건으로 복제 방지 — 예상과 다르면 예외 → 롤백). 반환 = 남은 개수</summary>
    static async Task<int> TakeFromBag(MySqlConnection c, MySqlTransaction tx, long charId, long uid, int itemId, int have, int count, int reason, long reference)
    {
        int left = have - count;
        int n = left <= 0
            ? await c.ExecuteAsync("DELETE FROM character_item WHERE item_uid = @uid AND char_id = @charId AND container = 0 AND count = @have", new { uid, charId, have }, tx)
            : await c.ExecuteAsync("UPDATE character_item SET count = @left WHERE item_uid = @uid AND char_id = @charId AND container = 0 AND count = @have", new { left, uid, charId, have }, tx);
        if (n != 1) throw new InvalidOperationException($"가방 칸 {uid} 이 없거나 개수가 다름 (빼기 중단 — 복제 방지)");
        await InsertLog(c, tx, charId, uid, itemId, -count, reason, reference);
        return Math.Max(0, left);
    }

    /// <summary>메모리 가방에서 빼기 반영 + 바뀐 칸 정보</summary>
    static void ApplyTakeMemory(Player p, long uid, int left, S2C_InventoryDelta delta)
    {
        if (!p.Items.TryGetValue(uid, out var it)) return;
        if (left <= 0) { p.Items.Remove(uid); delta.Removed.Add(uid); }
        else { it.Count = left; delta.Changed.Add(it.ToInfo()); }
    }
}
