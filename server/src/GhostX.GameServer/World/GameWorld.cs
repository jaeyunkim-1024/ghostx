using System.Diagnostics;
using System.Threading.Channels;
using GhostX.GameServer.Net;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// 월드 틱 루프 (설계 06 §4-1·4-2): 로직 스레드 1개, 20Hz. 게임 상태(룸·플레이어)는 이 스레드만 만진다 → 락 없음.
/// 다른 스레드(세션 수신, 채팅 버스)는 Post() 로 입력 큐에 넣기만 한다.
/// 틱 순서: 1 입력 큐 비우기 → (2~6 이동 검증은 입력 처리 때, 전투·AI 는 W9) → 7 룸별 변경분 송신.
/// </summary>
public sealed class GameWorld : IHostedService
{
    public const int TickHz = 20;
    public static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(1000.0 / TickHz);
    /// <summary>이동 검증 여유 (설계 §3-5 (B): 거리 ≤ 이동속도 × 경과시간 × 1.2)</summary>
    public const float MoveTolerance = 1.2f;
    /// <summary>패킷 지연 묶임 대비 고정 여유(m)와 경과시간 상한(초)</summary>
    public const float MoveSlack = 0.3f;
    public const double MaxMoveElapsed = 1.0;
    /// <summary>맵 경계 (충돌 rangelist 는 L2 맵 조립 때) — 임시로 원점 기준 ±이 값</summary>
    public const float MapHalfSize = 1000f;
    public const int ChatMaxLength = 100;

    // ---- 입력 ----
    abstract record Input;
    sealed record JoinInput(GameSession Session, S2C_AuthResult Auth) : Input;
    sealed record LeaveInput(GameSession Session) : Input;
    sealed record MessageInput(GameSession Session, object Message) : Input;
    sealed record ChatInput(S2C_ChatBroadcast Chat) : Input;

    readonly Channel<Input> _inputs = Channel.CreateUnbounded<Input>(new UnboundedChannelOptions { SingleReader = true });
    readonly GameData _data;
    readonly IChatBus _chat;
    readonly SaveWorker _save;
    readonly ILogger<GameWorld> _log;

    readonly Dictionary<int, Room> _rooms = new();
    /// <summary>charId → 플레이어</summary>
    readonly Dictionary<long, Player> _players = new();
    Thread? _thread;
    volatile bool _stopping;
    uint _tick;

    public GameWorld(GameData data, IChatBus chat, SaveWorker save, ILogger<GameWorld> log)
    {
        _data = data; _chat = chat; _save = save; _log = log;
        foreach (var m in data.Maps.Values.Where(m => m.Kind == MapKind.Town)) _rooms[m.Id] = new Room(m);
    }

    public uint Tick => _tick;
    /// <summary>테스트·상태 확인용 (로직 스레드 밖에서 읽으면 근사값)</summary>
    public int PlayerCount => _players.Count;

    // ---- 다른 스레드에서 부르는 입구 ----
    public void Join(GameSession s, S2C_AuthResult auth) => _inputs.Writer.TryWrite(new JoinInput(s, auth));
    public void Leave(GameSession s) => _inputs.Writer.TryWrite(new LeaveInput(s));
    public void Post(GameSession s, object message) => _inputs.Writer.TryWrite(new MessageInput(s, message));

    public async Task StartAsync(CancellationToken ct)
    {
        _save.Start();
        await _chat.StartAsync(c => _inputs.Writer.TryWrite(new ChatInput(c)));
        _log.LogInformation("월드 시작 · {Hz}Hz · 마을 룸 {Rooms} · 채팅 {Bus}", TickHz, _rooms.Count, _chat.Name);
        _thread = new Thread(Loop) { Name = "GhostX.World", IsBackground = true };
        _thread.Start();
    }

    public async Task StopAsync(CancellationToken ct)
    {
        _stopping = true;
        _thread?.Join(TimeSpan.FromSeconds(5));
        // 남은 플레이어 위치 저장
        foreach (var p in _players.Values) SavePosition(p);
        _players.Clear();
        await _save.DrainAsync();
        await _chat.DisposeAsync();
    }

    void Loop()
    {
        var sw = Stopwatch.StartNew();
        var next = TimeSpan.Zero;
        while (!_stopping)
        {
            next += TickInterval;
            var start = sw.Elapsed;
            try { RunTick(); }
            catch (Exception ex) { _log.LogError(ex, "틱 {Tick} 처리 중 오류", _tick); }

            var took = sw.Elapsed - start;
            if (took > TickInterval) _log.LogWarning("틱 {Tick} 이 {Ms:F1}ms 걸림 (50ms 초과)", _tick, took.TotalMilliseconds);

            var wait = next - sw.Elapsed;
            if (wait > TimeSpan.Zero) Thread.Sleep(wait);
            else if (-wait > TickInterval * 4) next = sw.Elapsed;   // 크게 밀리면 따라잡지 말고 다시 맞춤
        }
    }

    void RunTick()
    {
        _tick++;
        // 1. 입력 큐 비우기
        while (_inputs.Reader.TryRead(out var input))
        {
            switch (input)
            {
                case JoinInput j: OnJoin(j.Session, j.Auth); break;
                case LeaveInput l: OnLeave(l.Session); break;
                case MessageInput m: OnMessage(m.Session, m.Message); break;
                case ChatInput c: DeliverChat(c.Chat); break;
            }
        }
        // 7. 룸별 변경분 송신
        foreach (var r in _rooms.Values) r.FlushMoves(_tick);
    }

    // ------------------------------------------------------------------ 입장·퇴장

    void OnJoin(GameSession s, S2C_AuthResult auth)
    {
        if (s.IsClosed) return;
        var c = auth.Character;

        // 같은 캐릭터가 아직 월드에 있으면(중복 접속으로 밀려난 세션) 그 위치를 이어받고 빼낸다
        if (_players.TryGetValue(c.CharId, out var old))
        {
            c.PosX = old.X; c.PosZ = old.Z; c.Dir = old.Dir; c.MapId = old.Room.MapId;
            RemovePlayer(old, save: false);
        }

        var room = _rooms.TryGetValue(c.MapId, out var r) ? r : DefaultTown();
        if (room.MapId != c.MapId)
        {
            // 던전 안에서 끊겼거나 맵이 없어짐 → 마을 입장 위치로 (설계 §2-2: 던전 안에서 끊기면 마을로)
            c.MapId = room.MapId; c.PosX = room.Map.SpawnX; c.PosZ = room.Map.SpawnZ; c.Dir = (short)room.Map.Dir;
        }

        var p = new Player(s, c);
        var weapon = auth.Items.FirstOrDefault(i => i.Container == 1 && i.Slot == 0);
        p.WeaponItemId = weapon?.ItemId ?? 0;
        var fam = _data.Families.TryGetValue(p.FamilyId, out var f) ? f : null;
        p.MaxHp = (int)Math.Round(_data.Player.Hp(p.Level) * (fam?.HpMul ?? 1f));
        p.MoveSpeed = _data.Player.MoveSpeed * (fam?.MoveMul ?? 1f);
        p.X = Math.Clamp(p.X, -MapHalfSize, MapHalfSize);
        p.Z = Math.Clamp(p.Z, -MapHalfSize, MapHalfSize);

        _players[p.CharId] = p;
        room.Add(p);
        s.Send(new S2C_EnterMap
        {
            MapId = room.MapId,
            ServerTick = _tick,
            Self = p.ToInfo(),
            Entities = room.Players.Where(o => o != p && o.Ready).Select(o => o.ToInfo()).ToList(),
        });
    }

    Room DefaultTown() => _rooms.Values.OrderBy(r => r.MapId).First();

    void OnLeave(GameSession s)
    {
        if (s.CharId == 0) return;
        // 이 세션의 플레이어일 때만 (중복 접속으로 새 세션이 이미 대신했으면 무시)
        if (_players.TryGetValue(s.CharId, out var p) && p.Session == s)
            RemovePlayer(p, save: true);
    }

    void RemovePlayer(Player p, bool save)
    {
        _players.Remove(p.CharId);
        p.Room.Remove(p);
        if (p.Ready) p.Room.Broadcast(new S2C_EntityDespawn { EntityId = p.CharId });
        if (save) SavePosition(p);
    }

    void SavePosition(Player p)
    {
        if (p.Room.Map.Kind != MapKind.Town) return;   // 던전 위치는 저장하지 않음
        _save.Enqueue(new SaveWorker.PositionSave(p.CharId, p.Room.MapId, p.X, p.Z, p.Dir,
            (int)(DateTime.UtcNow - p.JoinedAt).TotalSeconds));
    }

    // ------------------------------------------------------------------ 메시지

    void OnMessage(GameSession s, object msg)
    {
        if (!_players.TryGetValue(s.CharId, out var p) || p.Session != s) return;
        switch (msg)
        {
            case C2S_MapReady:
                if (p.Ready) return;
                p.Ready = true;
                p.Room.Broadcast(new S2C_EntitySpawn { Entity = p.ToInfo() }, except: p);
                break;
            case C2S_Move m:
                OnMove(p, m);
                break;
            case C2S_Chat c:
                OnChat(p, c);
                break;
        }
    }

    void OnMove(Player p, C2S_Move m)
    {
        if (!p.Ready) return;
        var now = DateTime.UtcNow;
        var elapsed = Math.Min((now - p.LastMoveAt).TotalSeconds, MaxMoveElapsed);
        var dx = m.X - p.X; var dz = m.Z - p.Z;
        var dist = MathF.Sqrt(dx * dx + dz * dz);
        var allowed = p.MoveSpeed * (float)elapsed * MoveTolerance + MoveSlack;

        bool valid = float.IsFinite(m.X) && float.IsFinite(m.Z)
                     && Math.Abs(m.X) <= MapHalfSize && Math.Abs(m.Z) <= MapHalfSize
                     && dist <= allowed;
        if (!valid)
        {
            p.Session.Send(new S2C_MoveCorrect { Seq = m.Seq, X = p.X, Z = p.Z });
            return;
        }
        p.X = m.X; p.Z = m.Z;
        p.Dir = (short)(((m.Dir % 360) + 360) % 360);
        p.State = m.State;
        p.LastMoveAt = now;
        p.Dirty = true;
    }

    void OnChat(Player p, C2S_Chat c)
    {
        var text = new string((c.Text ?? "").Where(ch => !char.IsControl(ch)).ToArray()).Trim();
        if (text.Length == 0) return;
        if (text.Length > ChatMaxLength) { p.Session.Send(new S2C_SystemNotice { Text = $"채팅은 {ChatMaxLength}자까지 보낼 수 있습니다." }); return; }

        // 토큰 버킷: 최대 3개, 1초에 1개
        var now = DateTime.UtcNow;
        p.ChatTokens = Math.Min(3, p.ChatTokens + (now - p.ChatRefillAt).TotalSeconds);
        p.ChatRefillAt = now;
        if (p.ChatTokens < 1) { p.Session.Send(new S2C_SystemNotice { Text = "채팅을 너무 빨리 보내고 있습니다." }); return; }
        p.ChatTokens -= 1;

        switch (c.Channel)
        {
            case ChatChannel.World:
                _chat.Publish(new S2C_ChatBroadcast
                {
                    Channel = ChatChannel.World, SenderId = p.CharId, SenderName = p.Name, Text = text,
                    Time = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                });
                break;
            default:
                p.Session.Send(new S2C_SystemNotice { Text = "파티 채팅은 파티 기능과 함께 열립니다." });
                break;
        }
    }

    /// <summary>버스를 돌아온 전체 채팅 → 접속한 모두에게</summary>
    void DeliverChat(S2C_ChatBroadcast c)
    {
        foreach (var p in _players.Values) p.Session.Send(c);
    }
}
