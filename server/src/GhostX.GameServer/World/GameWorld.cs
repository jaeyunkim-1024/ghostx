using System.Diagnostics;
using System.Threading.Channels;
using Dapper;
using GhostX.GameServer.Net;
using GhostX.Server.Core.Db;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GhostX.GameServer.World;

/// <summary>
/// 월드 틱 루프 (설계 06 §4-1·4-2): 로직 스레드 1개, 20Hz. 게임 상태(룸·플레이어)는 이 스레드만 만진다 → 락 없음.
/// 다른 스레드(세션 수신, 채팅 버스)는 Post() 로 입력 큐에 넣기만 한다.
/// 틱 순서: 1 입력 큐 비우기 → (2~6 이동 검증은 입력 처리 때, 전투·AI 는 W9) → 7 룸별 변경분 송신.
/// </summary>
public sealed partial class GameWorld : IHostedService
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
    /// <summary>테스트·운영 도구용: 로직 스레드에서 실행</summary>
    sealed record InvokeInput(Action Action) : Input;

    readonly Channel<Input> _inputs = Channel.CreateUnbounded<Input>(new UnboundedChannelOptions { SingleReader = true });
    readonly GameData _data;
    readonly IChatBus _chat;
    readonly SaveWorker _save;
    readonly GxDb _db;
    readonly GameServerOptions _opt;
    readonly ILogger<GameWorld> _log;
    /// <summary>예약 실행 (관리자 이동 카운트다운 등) — 로직 스레드</summary>
    readonly List<(DateTime At, Action Act)> _scheduled = new();

    /// <summary>마을 상시 룸 (mapId → 룸, InstanceId 0)</summary>
    readonly Dictionary<int, Room> _rooms = new();
    /// <summary>던전 인스턴스 (instanceId → 룸). 마지막 인원이 나가면 파괴</summary>
    readonly Dictionary<long, Room> _instances = new();
    long _nextInstanceId;
    /// <summary>charId → 플레이어</summary>
    readonly Dictionary<long, Player> _players = new();
    /// <summary>초대받은 사람 charId → (초대한 사람 charId, 만료). 한 사람당 마지막 초대 하나</summary>
    readonly Dictionary<long, (long InviterId, DateTime Expires)> _invites = new();
    Thread? _thread;
    volatile bool _stopping;
    uint _tick;

    /// <summary>파티 초대 유효 시간 (임시: 원작 값 미확인)</summary>
    public static readonly TimeSpan InviteLifetime = TimeSpan.FromSeconds(30);
    /// <summary>maps.csv 에 포털이 없는 마을이면 입장 위치 이 반경(m) 을 포털로 봄 (임시 대체 규칙)</summary>
    public const float FallbackPortalRadius = 6f;

    /// <summary>맵 id → 원작 이동 판정 (data/maps/map_&lt;id&gt;_walk.json, L2). 없는 맵은 ±MapHalfSize 만</summary>
    readonly IReadOnlyDictionary<int, WalkArea> _walk;

    /// <summary>운영값 (live_override → W14). 로직 스레드에서만</summary>
    public RuntimeSettings Settings { get; } = new();

    public GameWorld(GameData data, IChatBus chat, SaveWorker save, IReadOnlyDictionary<int, WalkArea> walk, GxDb db,
                     IOptions<GameServerOptions> opt, ILogger<GameWorld> log)
    {
        _data = data; _chat = chat; _save = save; _walk = walk; _db = db; _opt = opt.Value; _log = log;
        foreach (var m in data.Maps.Values.Where(m => m.Kind == MapKind.Town)) _rooms[m.Id] = new Room(m);
        InitFieldRooms();   // 필드 맵 상시 룸 + 몬스터 (GameWorld.Field.cs, C7)
        AddQuestReturnExits();   // 출구 없는 퀘스트 맵 들어온 자리 「D 나간다」 (GameWorld.QuestExit.cs, QA 52)
        FixMissionArrivals();    // 미션 방 입장 위치가 내용 없는 칸 묶음이면 고쳐 씀 + Error (GameWorld.MissionArrival.cs, 피드백 22)
        CheckMissionBossRooms(); // 미션 상세창 [BOSS] 보스 방을 못 정하는 미션 Error (GameWorld.MissionBossEntry.cs, 12-03)
    }

    /// <summary>이 맵에서 걸을 수 있는 곳인지 (판정 자료가 없으면 넓은 경계만)</summary>
    bool Walkable(int mapId, float x, float z) =>
        float.IsFinite(x) && float.IsFinite(z) && Math.Abs(x) <= MapHalfSize && Math.Abs(z) <= MapHalfSize
        && (!_walk.TryGetValue(mapId, out var a) || a.IsWalkable(x, z));

    /// <summary>
    /// 내 캐릭터 이동 검증 (지난 자리 → 새 자리) = 원작 keepout 높이 규칙 (0x68adc0 — 발 높이가 상자 MinY − 0.8 ~ MaxY − 0.3 일 때만 벽, QA-T 2026-11-29 · QA #7 · #8:
    /// 튜토리얼 keepout 예외 없음 — 턱은 점프로만 오르고 위층 건물은 막힘) + 칸 높이 조건 (QA-21, 원작 사각형 찾기 0x558e60 — 발 ≥ 그 칸 바닥 − 0.32, 탑승 0.82).
    /// 클라 MapWalkArea.Slide 와 같은 Shared 규칙 (WalkArea.PathWalkable — 10Hz 사이 칸 경계마다). 탑승 한도는 계열 4 면 합체 여부와 상관없이 (클라 합체 상태가 서버보다 먼저 바뀌어도 서버가 더 막지 않게)
    /// </summary>
    bool Walkable(Player p, float x, float z, float feetY) =>
        float.IsFinite(x) && float.IsFinite(z) && float.IsFinite(feetY) && Math.Abs(x) <= MapHalfSize && Math.Abs(z) <= MapHalfSize
        && (!_walk.TryGetValue(p.Room.MapId, out var a) || a.PathWalkable(p.X, p.Z, x, z, feetY, p.FamilyId == 4));

    public uint Tick => _tick;
    /// <summary>테스트·상태 확인용 (로직 스레드 밖에서 읽으면 근사값)</summary>
    public int PlayerCount => _players.Count;
    public int DungeonInstanceCount => _instances.Count;

    // ---- 다른 스레드에서 부르는 입구 ----
    public void Join(GameSession s, S2C_AuthResult auth) => _inputs.Writer.TryWrite(new JoinInput(s, auth));
    public void Leave(GameSession s) => _inputs.Writer.TryWrite(new LeaveInput(s));
    public void Post(GameSession s, object message) => _inputs.Writer.TryWrite(new MessageInput(s, message));

    public async Task StartAsync(CancellationToken ct)
    {
        _save.Start();
        await LoadOverridesAtStartAsync();
        await LoadResumeStatesAsync();   // 접속 이어하기: 저장된 미션 진행 다시 세움 · 접속 때 붙일 상태 (GameWorld.Resume.cs, 운영값 뒤 — 콘텐츠 단계)
        await _chat.StartAsync(c => _inputs.Writer.TryWrite(new ChatInput(c)));
        _log.LogInformation("월드 시작 · {Hz}Hz · 마을 룸 {Rooms} · 채팅 {Bus}", TickHz, _rooms.Count, _chat.Name);
        LogFieldRooms();   // GameWorld.Field.cs (C7)
        _thread = new Thread(Loop) { Name = "GhostX.World", IsBackground = true };
        _thread.Start();
    }

    public async Task StopAsync(CancellationToken ct)
    {
        _stopping = true;
        _thread?.Join(TimeSpan.FromSeconds(5));
        // 남은 플레이어 위치 저장
        foreach (var p in _players.Values) SaveCharacter(p);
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
                case InvokeInput i: i.Action(); break;
            }
        }
        // 예약된 일 (관리자 이동 카운트다운 등)
        RunScheduled(DateTime.UtcNow);
        // 6. 드롭 만료·독점 해제 (던전 인스턴스만 드롭이 생김)
        if (_tick % 5 == 0) foreach (var r in _instances.Values) UpdateDrops(r, DateTime.UtcNow);
        // 처치 자동 획득 중 다른 인벤 작업 때문에 밀린 것 이어서 (원작: 바닥 드롭 없음)
        foreach (var r in _instances.Values) UpdateAutoPickup(r, DateTime.UtcNow);   // 원작 근접 자동 줍기 (상자는 던전 인스턴스만)
        // 3~6. 몬스터 AI·보스 패턴·리스폰, 자연 회복
        var now = DateTime.UtcNow;
        if (_tick % TickHz == 0) MissionGateTick();   // #50 · #51 미션 방 원작 닫힌 문 다시 판정 · 바뀐 사람에게 전송 (GameWorld.MissionGate.cs)
        if (_tick % TickHz == 0) SafeTick(now);   // 퀘스트 대화 · 이벤트 장면 보호 상한 · 거리 (GameWorld.SafeState.cs)
        PauseTick(now);   // ESC 메뉴 멈춤: 나만 있는 인스턴스 방은 몬스터 AI 건너뜀 · 시각 미룸 (GameWorld.Pause.cs, QA 47)
        MissionHoldTick(now);   // 접속 끊김 유예만 남은 미션 진행 = 멈춤 · 시각 미룸 (GameWorld.MissionRejoin.cs)
        if (!_resumeFrozen)   // 이어하기를 찍은 뒤 끊기 전까지 몬스터 멈춤 (GameWorld.Resume.cs)
        {
            foreach (var r in _instances.Values.ToList()) if (!RoomPaused(r) && !MissionHoldFrozen(r)) UpdateMonsters(r, now);
            UpdateFieldRooms(now);   // 필드 맵 몬스터 · 리스폰 · 드롭 (GameWorld.Field.cs, C7)
        }
        UpdateSkillHits(now);   // 원작 스킬 다단 타격 (마을에서도 휘두를 수 있게 룸 구분 없이)
        UpdateArmPassives(now);   // 요괴병기 패시브 중독 · 초열 지속 피해 (GameWorld.ArmPassive.cs)
        if (_tick % TickHz == 0) Regen(now);
        if (_tick % TickHz == 0) SocialTick(now);   // 거래·친구·크루 초대 응답 시간 · 거래 거리 (GameWorld.Social.cs)
        // 7. 룸별 변경분 송신
        foreach (var r in _rooms.Values) r.FlushMoves(_tick);
        foreach (var r in _instances.Values) r.FlushMoves(_tick);
        // 8. 주기 저장 체크 (1초마다, 설계 §4-2)
        if (_tick % TickHz == 0) PeriodicSave(now);
        if (_tick % TickHz == 0) QuestTick(now);   // 퀘스트 시간 제한·휴대폰 전화 (GameWorld.Quest.cs)
        // 만료된 파티 초대 정리 (1초마다)
        if (_tick % TickHz == 0 && _invites.Count > 0)
        {
            foreach (var k in _invites.Where(kv => kv.Value.Expires < now).Select(kv => kv.Key).ToList()) _invites.Remove(k);
        }
    }

    // ------------------------------------------------------------------ 입장·퇴장

    void OnJoin(GameSession s, S2C_AuthResult auth)
    {
        if (s.IsClosed) return;
        var c = auth.Character;

        // 같은 캐릭터가 아직 월드에 있으면(중복 접속으로 밀려난 세션) 그 위치·파티를 이어받고 빼낸다
        Player? old = null;
        if (_players.TryGetValue(c.CharId, out old))
        {
            // W11: 새 세션의 DB 로드보다 메모리 상태가 최신 → 위치뿐 아니라 레벨·경험치·골드·HP·MP 도 이어받고,
            // 밀려난 세션 몫의 플레이 시간·상태는 지금 저장 (그 뒤 저장은 새 플레이어 것이라 순서가 꼬이지 않음)
            SaveCharacter(old);
            c.PosX = old.X; c.PosZ = old.Z; c.Dir = old.Dir; c.MapId = old.Room.MapId;
            c.Level = old.Level; c.Exp = old.Exp; c.Gold = old.Gold; c.Bp = old.Bp; c.Hp = old.Dead ? 0 : old.Hp; c.Mp = old.Mp;
            if (MissionOf(old.Room) is { Over: true } over)   // 클리어 · 실패가 정해진 미션 방 = 나갈 맵으로 (클리어 = 귀환 맵, 실패 = 후송 마을 — GameWorld.MissionRejoin.cs)
            {
                var t = over.Cleared ? MissionLeaveTarget(old) : DefaultTown();
                c.MapId = t.MapId; c.PosX = t.Map.SpawnX; c.PosZ = t.Map.SpawnZ; c.Dir = (short)t.Map.Dir;
            }
            MissionHoldOnDisconnect(old);   // 미션 방이면 유예 등록 → 아래 MissionJoinRoom 이 같은 진행 · 방으로 (포기 처리 안 함)
            _players.Remove(old.CharId);
            RemoveFromRoom(old);
        }

        var room = _rooms.TryGetValue(c.MapId, out var r) ? r : DefaultTown();
        room = TutorialJoinRoom(c) ?? room;   // 새 캐릭터 = 튜토리얼 방 (저장 맵 11~14, GameWorld.Tutorial.cs — C1)
        room = QuestRouteJoinRoom(room);   // 출구 없는 퀘스트 맵(1008 창고)에서 끊겼으면 그 맵으로 오는 맵으로 (GameWorld.QuestRoute.cs — FIN-A)
        if (c.Hp <= 0 && room.Map.Kind == MapKind.Field)   // 필드에서 쓰러진 채 끝났으면 후송과 같게 마을로 (C7) — 요계섬 안이면 섬 밖 700 · 차원의 문 닫힘 (GameWorld.GateTicket.cs)
        {
            if (RouteGateRules.TicketRegionOf(room.MapId) is { } tg && _gateTickets.TryGetValue(c.CharId, out var tset) && tset.Remove(tg.To))
                _log.LogInformation("[입장] 차원의 문 닫힘: 캐릭터 {Char} 맵 {Map} 에서 쓰러진 채 접속 종료 — 섬 밖 {From} 으로", c.CharId, room.MapId, tg.From);
            room = EvacuationRoom(null, room.MapId, closeTicket: false);
        }
        var missionJoin = MissionJoinRoom(c);   // 미션 중 끊겼으면 유예 안 = 같은 진행 · 방, 지났으면 그 미션 시작 맵부터 (GameWorld.MissionRejoin.cs)
        if (missionJoin != null) room = missionJoin.Room;
        if (room.MapId != c.MapId)
        {
            // 던전 안에서 끊겼거나 맵이 없어짐 → 마을 입장 위치로 (설계 §2-2: 던전 안에서 끊기면 마을로)
            c.MapId = room.MapId; c.PosX = room.Map.SpawnX; c.PosZ = room.Map.SpawnZ; c.Dir = (short)room.Map.Dir;
        }

        var p = new Player(s, c);
        foreach (var it in auth.Items) p.Items[it.ItemUid] = InvItem.From(it);
        foreach (var sk in auth.Skills) p.Skills.Add(sk.SkillId);
        InitPassives(p, auth, old);   // 캐릭터 패시브 · 스킬트리 초기화 횟수 (GameWorld.PassiveTree.cs) — 스탯 계산 전
        InitEquip(p, auth, old);   // 스탯 분배 · 명예칭호 (GameWorld.Equip.cs) — 스탯 계산 전
        RefreshEquipment(p);
        // 저장된 위치가 이 맵의 걷는 곳이 아니면(예전 임시 마을 좌표 등) 입장 위치로
        if (!Walkable(room.MapId, p.X, p.Z)) { p.X = room.Map.SpawnX; p.Z = room.Map.SpawnZ; p.Dir = (short)room.Map.Dir; }
        if (p.Hp <= 0)
        {
            // 죽은 채로 끝났으면 마을에서 HP 50% 로 (설계 §6-4 부활 규칙)
            p.Hp = Math.Max(1, p.MaxHp / 2);
            if (room.Map.Kind == MapKind.Town) { p.X = room.Map.SpawnX; p.Z = room.Map.SpawnZ; }
        }
        p.Hp = Math.Min(p.Hp, p.MaxHp);
        p.Mp = Math.Clamp(p.Mp, 0, p.MaxMp);
        p.X = Math.Clamp(p.X, -MapHalfSize, MapHalfSize);
        p.Z = Math.Clamp(p.Z, -MapHalfSize, MapHalfSize);

        _players[p.CharId] = p;
        room.Add(p);
        p.LastSaved = p.Snapshot(SavesPosition(room));   // 마을 · 필드 · 끝나지 않은 미션 방 = 위치 저장 (C7 · GameWorld.MissionRejoin.cs)
        SendEnterMap(p);
        if (missionJoin != null) MissionAfterJoin(p, missionJoin);   // S2C_MissionEnter (유예 복귀 First false · 새로 시작 First true)
        ResumeOnJoin(p);       // 접속 이어하기: 시간 제한 퀘스트 남은 시간 · 입장권 문 · 요괴병기 버프 — 퀘스트 읽기 전에 (GameWorld.Resume.cs)
        QuestOnJoin(p, old);   // 퀘스트 기록 → S2C_QuestList 는 EnterMap 뒤 (GameWorld.Quest.cs)
        SceneOnJoin(p);        // 본 이벤트 장면 목록 → S2C_SceneSeenList (GameWorld.Scene.cs, QA-40)
        SendGateTickets(p);    // 열린 입장권 문 (요천교 [입장] — GameWorld.GateTicket.cs, 프로토콜 34)

        if (old?.Party is { } party)
        {
            party.Replace(old, p);
            party.Send(party.ToState());
        }
        OnSocialJoin(p);   // 친구·크루·마켓·쪽지 상태 (GameWorld.Social.cs)
        SendPassiveInfo(p, PassiveInfoReason.Load);   // 캐릭터 패시브 (GameWorld.PassiveTree.cs, 원작 0xd48)
        OnEquipJoined(p);   // 정보창 숫자 · 명예칭호 목록 · 도감 칭호 (GameWorld.Equip.cs)
    }

    void SendEnterMap(Player p) => p.Session.Send(new S2C_EnterMap
    {
        MapId = p.Room.MapId,
        ServerTick = _tick,
        Self = p.ToInfo(),
        Entities = p.Room.VisibleFor(p),
    });

    Room DefaultTown() => _rooms.Values.Where(r => r.Map.Kind == MapKind.Town).OrderBy(r => r.MapId).First();   // 필드 룸(번호가 더 작을 수 있음)은 빼고 (C7)

    void OnLeave(GameSession s)
    {
        if (s.CharId == 0) return;
        // 이 세션의 플레이어일 때만 (중복 접속으로 새 세션이 이미 대신했으면 무시)
        if (_players.TryGetValue(s.CharId, out var p) && p.Session == s)
            RemovePlayer(p, save: true);
    }

    /// <summary>접속 종료: 위치 저장 → 룸에서 빼기 → 파티 탈퇴(설계: 끊기면 파티에서 빠짐) → 초대 정리</summary>
    void RemovePlayer(Player p, bool save)
    {
        if (save) SaveCharacter(p);
        MissionHoldOnDisconnect(p);   // 미션 방에서 살아 있는 채 끊김 = 유예 (포기 아님, GameWorld.MissionRejoin.cs)
        OnSocialLeave(p);   // 거래 취소 · 초대 정리 · 친구·크루원에게 종료 (GameWorld.Social.cs)
        _players.Remove(p.CharId);
        RemoveFromRoom(p);
        if (p.Party != null) LeaveParty(p);
        PartyMatchOnLeave(p);   // 혼자 신청한 파티매칭 취소 (GameWorld.PartyMatch.cs)
        _invites.Remove(p.CharId);
        foreach (var k in _invites.Where(kv => kv.Value.InviterId == p.CharId).Select(kv => kv.Key).ToList()) _invites.Remove(k);
    }

    /// <summary>룸에서 빼고 남에게 Despawn. 던전 인스턴스가 비면 파괴</summary>
    void RemoveFromRoom(Player p)
    {
        var room = p.Room;
        if (!room.Remove(p)) return;
        SafeOnLeaveRoom(p);   // 대화 · 장면 보호 풂 (GameWorld.SafeState.cs)
        p.ChatTyping = false;   // 채팅 입력 중 「...」 (#43) — 새 맵에서는 클라가 상태를 다시 보냄
        MissionOnLeave(p, room);   // 클리어 · 실패 전에 미션을 떠나면 포기 = 실패 결과 (GameWorld.Mission.cs, 방 이동은 제외)
        if (p.Ready) room.Broadcast(new S2C_EntityDespawn { EntityId = p.CharId });
        if (room.IsInstance && room.Count == 0)
        {
            if (MissionKeepsRoom(room)) return;   // 같은 미션 진행의 다른 방에 사람이 있으면 남김 (GameWorld.Mission.cs)
            _instances.Remove(room.InstanceId);
            _log.LogInformation("던전 인스턴스 {Id} (맵 {Map}) 파괴 · {Sec:F0}초 유지", room.InstanceId, room.MapId, (DateTime.UtcNow - room.CreatedAt).TotalSeconds);
            OnMissionRoomDestroyed(room);   // 미션 진행 정리 (GameWorld.Mission.cs)
        }
    }

    /// <summary>다른 룸으로 옮김 → 새 룸 기준 EnterMap. 클라가 다시 MapReady 를 보내야 남에게 보임</summary>
    void MovePlayerTo(Player p, Room target, float x, float z, short dir)
    {
        RemoveFromRoom(p);
        p.X = x; p.Z = z; p.Dir = dir;
        p.FeetY = float.NaN;   // 새 맵 발 높이는 첫 이동 때 (#40)
        p.State = MoveState.Idle;
        p.Ready = false;
        p.Dirty = false;
        p.LastMoveAt = DateTime.UtcNow;
        target.Add(p);
        SendEnterMap(p);
        SaveCharacter(p);   // W11 이벤트 저장: 맵 이동 (던전으로 들어가면 위치는 빼고 스탯만)
    }

    // ------------------------------------------------------------------ 맵 출구 (원작 D 키)

    /// <summary>출구 판정 여유 (m) — 클라 위치 지연 대비. 클라는 출구 사각형 안일 때만 "[D]" 안내를 띄움</summary>
    const float ExitSlack = 1.5f;

    /// <summary>
    /// 원작: 마을 출구 사각형 안에서 D → 확인 창 없이 바로 그 맵으로, 도착 맵에서는 돌아가는 출구 자리에 섬
    /// (영상 krgsaUzze2w 0:44 기지 E02 → 쇼핑타운, 0:57 쇼핑타운 → 보석상점). 근거 01.Rebuild/03.원작_동작_분석/04-포털_맵_표지.md
    /// 시티맵(4000) 은 원작 지역 선택 화면 → 아직 없어서 클라가 던전 입장 요청으로 대신함
    /// </summary>
    void OnUseExit(Player p, int code)
    {
        void Notice(string text) => p.Session.Send(new S2C_SystemNotice { Text = text });
        if (OnInMapHop(p, code)) return;   // 같은 맵 안 복귀 칸 (GameWorld.InMapHop.cs — #40, 원작에 없는 추가)
        if (OnTutorialExit(p, code)) return;   // 튜토리얼 방 출구 (GameWorld.Tutorial.cs — C1)
        if (p.Room.IsInstance) { OnMissionExit(p, code); return; }   // 미션 안 방 이동 (GameWorld.Mission.cs)
        if (p.Dead || !p.Ready || !IsSharedMap(p.Room.Map.Kind)) return;   // 마을 · 필드 출구 (C7)
        if (!_walk.TryGetValue(p.Room.MapId, out var area)) return;
        var exit = area.ExitNear(p.X, p.Z, ExitSlack);
        if (exit == null || exit.Code != code) { Notice("출구에서 너무 멀리 있습니다."); return; }
        // 목적지 = 원작 표지 route tomap (없으면 코드) — 원작 우선 (MAPUI 2026-11-28, 04-포털_맵_표지.md). 시티맵(4000)은 클라가 시티맵 창을 띄움 (C2S_CityMapMove)
        int to = QuestRouteDestination(p, exit);   // route 가 둘이면 진행 중 퀘스트 목표가 있는 판 (121 → 119 / 1001, GameWorld.QuestRoute.cs — FIN-A)
        if (code >= 4000 || !_rooms.TryGetValue(to, out var target) || !IsSharedMap(target.Map.Kind))   // 마을 ↔ 필드 · 필드 ↔ 필드 (C7)
        {
            Notice("아직 갈 수 없는 곳입니다.");
            return;
        }
        // 피드백 #27 (12-01 사용자 결정: flag 0 출구 전체): 원작 닫힌 문(route flag 0 — 133 → 157 주차장 B3 · 145 → 148 · 181 → 수련의 방 등)은 문 너머 구역이 목표인 퀘스트 진행 중
        // · 그 구역에서 받을 휴대폰 퀘스트가 있을 때만 열림 — 원작 클라는 닫힌 문에서 안내 · 이동 패킷이 없음(Shared RouteGateRules). 우리 클라도 안내를 안 띄워 보통은 오지 않음 → 와도 막음
        // 12-01: 비밀사당(212 → 236) 추가 · 대화 목표 / 보고 NPC 자리(③) · 수락 NPC 자리(②) · 요천교 입장권 문(비샤포 [입장] BP — GameWorld.GateTicket.cs)
        if (!RouteGateRules.Open(_data, p.Room.MapId, to, ProgressQuests(p), p.Quests, p.Level, p.Quests.Offered, Settings.ContentPhase,
                                 readyQuests: ReadyQuests(p), tickets: GateTicketsOf(p)))
        {
            if (RouteGateRules.IsTicketGate(p.Room.MapId, to))
                _log.LogInformation("입장권 문 출구 거절: {Name} (캐릭터 {Char}) 맵 {From} 출구 {Code} → {To} (차원의 문 안 열림 — NPC [입장] 에서 BP 를 내야 함)",
                    p.Name, p.CharId, p.Room.MapId, code, to);
            else
                _log.LogInformation("닫힌 문 출구 거절: {Name} (캐릭터 {Char}) Lv{Lv} 맵 {From} 출구 {Code} → {To} (문 너머 구역 목표 · 만날 NPC 퀘스트 진행 중 아님 · 받을 퀘스트 없음 — 원작 route flag 0)",
                    p.Name, p.CharId, p.Level, p.Room.MapId, code, to);
            Notice("아직 갈 수 없는 곳입니다.");
            return;
        }
        if (!QuestOpensExitlessMap(p, to) && SharedMapTraps(to))   // 출구 없는 마을 · 필드(240 회관 내부 등)로는 안 보냄 — 갇힘 방지 (C2). 그 맵 목표 퀘스트 진행 중이면 들어감(1008 창고, FIN-A)
        {
            Notice("아직 갈 수 없는 곳입니다.");
            return;
        }
        // 도착 자리: 도착 맵에서 지금 맵으로 돌아가는 출구의 가운데 (없으면 그 맵 입장 위치) — GameWorld.MapUi.cs
        var (x, z, dir) = ArrivalBackTo(target, p.Room.MapId);
        MovePlayerTo(p, target, x, z, dir);
    }

    /// <summary>테스트용: 플레이어를 (x,z) 로 바로 옮김</summary>
    internal void DebugMovePlayer(long charId, float x, float z)
    {
        var p = _players[charId];
        p.X = x; p.Z = z;
    }

    // ------------------------------------------------------------------ 메시지

    void OnMessage(GameSession s, object msg)
    {
        if (!_players.TryGetValue(s.CharId, out var p) || p.Session != s) return;
        if (_resumeFrozen) return;   // 이어하기를 찍은 뒤 끊기 전 — 입력 무시 (GameWorld.Resume.cs)
        if (OnSocialMessage(p, msg)) return;   // 거래·친구·쪽지·마켓·크루 (GameWorld.Social.cs)
        if (OnPassiveMessage(p, msg)) return;   // 캐릭터 패시브 트리 (GameWorld.PassiveTree.cs)
        if (OnBagMessage(p, msg)) return;   // 가방 칸 끌어 옮기기·나누기·합치기 (GameWorld.Bag.cs)
        if (OnEquipMessage(p, msg)) return;   // 장비 10칸 · 스탯 포인트 · 명예칭호 (GameWorld.Equip.cs)
        if (OnTutorialMessage(p, msg)) return;   // 튜토리얼 요괴병기 고르기 · 끝 (GameWorld.Tutorial.cs — C1)
        switch (msg)
        {
            case C2S_MapReady:
                if (p.Ready) return;
                p.Ready = true;
                if (p.MissionLeaving && MissionOf(p.Room) == null)   // 미션 밖 맵 도착 = 자동 나가기 끝 (GameWorld.Mission.cs)
                {
                    p.MissionLeaving = false;
                    _log.LogInformation("미션 자동 나가기 끝: {Name} 맵 {Map} 도착 — 몬스터 · 입력 잠금 풂", p.Name, p.Room.MapId);
                }
                SceneGrant(p, $"맵 {p.Room.MapId} 도착");   // 맵 입장 · 첫 입장 · 무대 맵 장면 (GameWorld.SafeState.cs)
                p.Room.Broadcast(new S2C_EntitySpawn { Entity = p.ToInfo() }, except: p);
                WeaponFormOnMapReady(p);   // #23 요괴병기 형태(활 · 총)를 나 · 방 사람들 화면에 맞춤 (GameWorld.WeaponForm.cs)
                SendRoomDrops(p);   // 바닥 상자는 다른 사람에게도 보임 (원작 통보 모드 1 = 남이 주움)
                MissionFlowOnArrive(p);   // 피드백 #31: 이어 하는 미션 퀘스트가 출구로 닿지 않는 방에 있으면 옮김 (GameWorld.MissionFlow.cs)
                break;
            case C2S_Move m:
                if (p.MissionLeaving) break;   // 미션 클리어 뒤 자동 나가기 중 이동 무시 (사용자 결정 2026-11-30)
                if (m.State != MoveState.Idle) CancelSkillHitsOnAction(p);   // QA-54: 0.5초 뒤 달리기 · 점프 · 대쉬로 스킬을 끊으면 남은 타격 취소 (GameWorld.SkillCancel.cs)
                OnMove(p, m);
                break;
            case C2S_Chat c:
                OnChat(p, c);
                break;
            case C2S_Emote em: OnEmote(p, em); break;   // 감정 표현 F5~F8 (GameWorld.Emote.cs, QA-25)
            case C2S_ChatTyping ct: OnChatTyping(p, ct); break;   // 채팅 입력 중 「...」 (GameWorld.Emote.cs, #43)
            case C2S_GamePause gp: OnGamePause(p, gp.On); break;   // ESC 메뉴 멈춤 (GameWorld.Pause.cs, QA 47)
            case C2S_SafeState sst: OnSafeState(p, sst); break;   // 퀘스트 대화 · 이벤트 장면 보호 (GameWorld.SafeState.cs, 사용자 지정 2026-11-30)
            case C2S_PartyInvite pi: OnPartyInvite(p, pi.TargetId); break;
            case C2S_PartyAnswer pa: OnPartyAnswer(p, pa.InviterId, pa.Accept); break;
            case C2S_PartyLeave:
                if (p.Party == null) PartyResult(p, PartyResultCode.NotInParty, "파티에 들어가 있지 않습니다.");
                else LeaveParty(p);
                break;
            case C2S_PartyKick pk: OnPartyKick(p, pk.TargetId); break;
            case C2S_PartyMatchApply pma: OnPartyMatchApply(p, pma.MissionId); break;   // 파티 찾기 (GameWorld.PartyMatch.cs)
            case C2S_PartyMatchCancel: OnPartyMatchCancel(p); break;
            case C2S_DungeonEnterReq de: OnDungeonShortcut(p, de.MapId); break;   // 예전 '던전 바로가기' — 기본 거절 (QA 12)
            case C2S_DungeonLeave: OnDungeonLeave(p); break;
            case C2S_MissionStart mst: OnMissionStart(p, mst.MissionId, mst.Boss); break;   // 미션 (GameWorld.Mission.cs · [BOSS] = GameWorld.MissionBossEntry.cs)
            case C2S_MissionRecordsReq: OnMissionRecords(p); break;
            case C2S_MissionRankingReq mrk: OnMissionRanking(p, mrk.MissionId); break;
            case C2S_PartyRevive prv: OnPartyRevive(p, prv.TargetId); break;
            case C2S_UseExit ue2: OnUseExit(p, ue2.Code); break;
            case C2S_CityMapMove cmm: OnCityMapMove(p, cmm.MapId); break;      // 시티맵·월드맵 (GameWorld.MapUi.cs)
            case C2S_WorldMapMove wmm: OnWorldMapMove(p, wmm.Region); break;
            case C2S_TownReturn: OnTownReturn(p); break;                         // ESC 메뉴 [쇼핑타운] (GameWorld.TownReturn.cs, 12-03)
            case C2S_UseSkill us: OnUseSkill(p, us); break;
            case C2S_SetArmed sa: SetArmed(p, sa.Armed); break;
            case C2S_Revive rv: OnRevive(p, rv.UseItem); break;
            case C2S_Equip eq: OnEquip(p, eq.ItemUid); break;
            case C2S_Unequip ue: OnUnequip(p, ue.EquipSlot); break;
            case C2S_SwapWeapon sw: OnSwapWeapon(p, sw.WaitSlot); break;
            case C2S_SetWaitWeapon swt: OnSetWaitWeapon(p, swt.ItemUid, swt.WaitSlot); break;
            case C2S_UseItem ui: OnUseItem(p, ui.ItemUid); break;
            case C2S_DiscardItem di: OnDiscard(p, di.ItemUid, di.Count); break;
            case C2S_SetQuickslot qs: OnSetQuickslot(p, qs); break;
            case C2S_CubeCharge cc: OnCubeCharge(p, cc.CubeUid, cc.SoulUid); break;   // 큐브·요혼 연성 (GameWorld.Cube.cs)
            case C2S_CubeMake cm: OnCubeMake(p, cm.CubeUid); break;
            case C2S_SoulConvert sc: OnSoulConvert(p, sc.SoulUid); break;
            case C2S_ShopBuy sb: OnShopBuy(p, sb); break;   // NPC 상점 (GameWorld.Npc.cs)
            case C2S_ShopSell ss: OnShopSell(p, ss); break;  // 상점에 팔기 (GameWorld.Npc.cs — 피드백 14)
            case C2S_EvolveWeapon: OnEvolveWeapon(p); break;   // 요괴병기 진화 (GameWorld.WeaponExp.cs)
            // 요괴병기 메뉴 생성·합성·관리·창고·도감 (GameWorld.ArmMenu.cs)
            case C2S_ArmMenuOpen amo: OnArmMenuOpen(p, amo); break;
            case C2S_ArmMove amv: OnArmMove(p, amv); break;
            case C2S_ArmCreate acr: OnArmCreate(p, acr); break;
            case C2S_ArmCombinePreview acp: OnArmCombinePreview(p, acp); break;
            case C2S_ArmCombine acb: OnArmCombine(p, acb); break;
            case C2S_ArmRelease arl: OnArmRelease(p, arl); break;
            case C2S_ArmRename arn: OnArmRename(p, arn); break;
            case C2S_ArmBankExpand abe: OnArmBankExpand(p, abe); break;
            case C2S_SeedRegister srg: OnSeedRegister(p, srg); break;
            case C2S_ArmSkillLearn asl: OnArmSkillLearn(p, asl); break;   // 요괴병기 스킬 트리 (GameWorld.SkillTree.cs)
            case C2S_ArmSkillReset asr: OnArmSkillReset(p, asr); break;
            case C2S_SceneSeen ss: OnSceneSeen(p, ss); break;   // 이벤트 장면 본 기록 (GameWorld.Scene.cs, QA-40)
            case C2S_QuestAccept qa: OnQuestAccept(p, qa); break;   // 퀘스트 (GameWorld.Quest.cs)
            case C2S_QuestComplete qc: OnQuestComplete(p, qc); break;
            case C2S_QuestGiveUp qg: OnQuestGiveUp(p, qg); break;
            case C2S_QuestInvestigate qi: OnQuestInvestigate(p, qi); break;
            case C2S_QuestPhoneDecline qd: OnQuestPhoneDecline(p, qd); break;   // 전화 거절 → 10분 뒤 다시 전화 (12-03)
            case object nf when OnNpcFnMessage(p, nf): break;   // NPC 기능 교환·소마·증폭옥·강화·치유·창고 (GameWorld.NpcFn.cs · GameWorld.Storage.cs)
        }
    }

    // ------------------------------------------------------------------ 파티

    static void PartyResult(Player p, PartyResultCode code, string message) =>
        p.Session.Send(new S2C_PartyResult { Code = code, Message = message });

    void OnPartyInvite(Player p, long targetId)
    {
        if (targetId == p.CharId) { PartyResult(p, PartyResultCode.Self, "자기 자신은 초대할 수 없습니다."); return; }
        if (!_players.TryGetValue(targetId, out var target)) { PartyResult(p, PartyResultCode.NotFound, "접속해 있지 않은 캐릭터입니다."); return; }
        if (p.Party != null && p.Party.Leader != p) { PartyResult(p, PartyResultCode.NotLeader, "파티장만 초대할 수 있습니다."); return; }
        if (p.Party is { IsFull: true }) { PartyResult(p, PartyResultCode.Full, $"파티는 {Party.MaxMembers}명까지입니다."); return; }
        if (target.Party != null) { PartyResult(p, PartyResultCode.AlreadyInParty, $"{target.Name}님은 이미 파티에 들어가 있습니다."); return; }
        if (PartyMatching(p) || PartyMatching(target)) { PartyResult(p, PartyResultCode.Matching, PartyMatchRules.NoInviteWhileMatching); return; }   // 원작 s_01333 (GameWorld.PartyMatch.cs)

        _invites[target.CharId] = (p.CharId, DateTime.UtcNow + InviteLifetime);
        target.Session.Send(new S2C_PartyInvited { InviterId = p.CharId, InviterName = p.Name });
        PartyResult(p, PartyResultCode.Ok, $"{target.Name}님을 파티에 초대했습니다.");
    }

    void OnPartyAnswer(Player p, long inviterId, bool accept)
    {
        if (!_invites.TryGetValue(p.CharId, out var inv) || inv.InviterId != inviterId || inv.Expires < DateTime.UtcNow)
        {
            PartyResult(p, PartyResultCode.NoInvite, "초대가 없거나 시간이 지났습니다.");
            return;
        }
        _invites.Remove(p.CharId);
        if (!_players.TryGetValue(inviterId, out var inviter)) { PartyResult(p, PartyResultCode.NotFound, "초대한 사람이 접속을 종료했습니다."); return; }
        if (!accept)
        {
            PartyResult(inviter, PartyResultCode.Declined, $"{p.Name}님이 파티 초대를 거절했습니다.");
            return;
        }
        if (p.Party != null) { PartyResult(p, PartyResultCode.AlreadyInParty, "이미 파티에 들어가 있습니다."); return; }
        if (inviter.Party != null && inviter.Party.Leader != inviter) { PartyResult(p, PartyResultCode.NotLeader, "초대한 사람이 더 이상 파티장이 아닙니다."); return; }
        if (inviter.Party is { IsFull: true }) { PartyResult(p, PartyResultCode.Full, $"파티가 가득 찼습니다 ({Party.MaxMembers}명)."); return; }
        if (PartyMatching(p) || PartyMatching(inviter)) { PartyResult(p, PartyResultCode.Matching, PartyMatchRules.NoInviteWhileMatching); return; }   // 원작 s_01333 (GameWorld.PartyMatch.cs)

        var party = inviter.Party ?? new Party(inviter);
        party.Add(p);
        party.Send(party.ToState());
    }

    /// <summary>탈퇴 (끊김 포함). 파티장이면 다음 사람에게 위임, 1명만 남으면 해산</summary>
    void LeaveParty(Player p)
    {
        var party = p.Party;
        if (party == null) return;
        PartyMatchOnLeave(p);   // 신청 중 파티 탈퇴 = 그 신청 취소 (GameWorld.PartyMatch.cs)
        party.Remove(p);
        p.Session.Send(Party.None);
        AfterMemberRemoved(party);
    }

    void AfterMemberRemoved(Party party)
    {
        if (party.Members.Count <= 1)
        {
            foreach (var m in party.Members.ToList())
            {
                party.Remove(m);
                m.Session.Send(Party.None);
                PartyResult(m, PartyResultCode.Ok, "파티가 해산됐습니다.");
            }
            return;
        }
        party.Send(party.ToState());
    }

    void OnPartyKick(Player p, long targetId)
    {
        var party = p.Party;
        if (party == null) { PartyResult(p, PartyResultCode.NotInParty, "파티에 들어가 있지 않습니다."); return; }
        if (party.Leader != p) { PartyResult(p, PartyResultCode.NotLeader, "파티장만 추방할 수 있습니다."); return; }
        if (targetId == p.CharId) { PartyResult(p, PartyResultCode.Self, "자기 자신은 추방할 수 없습니다. 탈퇴를 이용하세요."); return; }
        var target = party.Members.FirstOrDefault(m => m.CharId == targetId);
        if (target == null) { PartyResult(p, PartyResultCode.NotFound, "파티원이 아닙니다."); return; }

        PartyMatchOnLeave(target);   // 신청 중 추방 = 그 신청 취소 (GameWorld.PartyMatch.cs)
        party.Remove(target);
        target.Session.Send(Party.None);
        PartyResult(target, PartyResultCode.Kicked, "파티에서 추방됐습니다.");
        AfterMemberRemoved(party);
    }

    // ------------------------------------------------------------------ 던전

    void DungeonResult(Player p, DungeonResultCode code, string message, int mapId = 0, long instanceId = 0)
    {
        // 던전 입장이 왜 안 되는지 서버 로그로 바로 보이게 (2026-11-26 "던전 입장 안 됨" — 이전엔 아무 기록이 없었음)
        _log.LogInformation("던전 입장 {Code} · {Name} (캐릭터 {Char}) 맵 {Map} 위치 ({X:0.0}, {Z:0.0}) · {Msg}",
            code, p.Name, p.CharId, p.Room?.MapId, p.X, p.Z, message);
        p.Session.Send(new S2C_DungeonEnterResult { Code = code, Message = message, MapId = mapId, InstanceId = instanceId });
    }

    /// <summary>
    /// 예전 '던전 바로가기' 단축 입장 C2S_DungeonEnterReq (원작엔 없는 테스트용, 2026-11-28 MAPUI). QA 12(2026-11-29 사용자 결정)로 클라 버튼을 없애고
    /// 서버도 기본 거절 — 입장 조건(limit 퀘스트) · 콘텐츠 단계 검사를 건너뛰는 길이라 배포 서버에서 막음. 던전 입장은 원작처럼 시티맵 미션 [시작] C2S_MissionStart 만.
    /// 운영값 GameServer:DevDungeonShortcut = true 일 때만 받음 (서버 소켓 테스트 GameServerFixture 가 던전에 바로 들어가는 준비 단계로 씀)
    /// </summary>
    void OnDungeonShortcut(Player p, int mapId)
    {
        if (!_opt.DevDungeonShortcut)
        {
            _log.LogWarning("던전 바로가기(C2S_DungeonEnterReq) 거절 — 없앤 기능, 시티맵 미션 [시작]으로만 입장: {Name} (캐릭터 {Char}) 맵 {Map}", p.Name, p.CharId, mapId);
            DungeonResult(p, DungeonResultCode.NotOpen, "던전은 시티맵에서 미션을 골라 들어갑니다.");
            return;
        }
        OnDungeonEnter(p, mapId);
    }

    /// <summary>던전 입장 때 파티원이 모일 곳 — 마을이면 어디서든 (시티맵 미션 [시작]은 마을 어디서 열든 받음)</summary>
    bool NearPortal(Player p)
    {
        // 2026-11-28 MAPUI 부터 마을이면 어디서든 받음 (그때는 '던전 바로가기' 때문 — QA 12 로 버튼은 없앴지만 미션 [시작] · 파티원 모임 판정은 그대로 둠).
        // 예전엔 시티맵 출구(4000) 사각형 + 1.5m 또는 maps.csv portal 반경 7m 안에서만 받았음. 원작 입장은 시티맵 출구 → 시티맵 → 미션 창 (23-원작_UI_창.md §3-2·4-1)
        // 피드백 #1 (12-01): 필드에도 원작 시티맵 출구(4000+ — 101 · 131 · 135 · 220 등 21맵)가 있고 클라는 거기서도 시티맵 → 미션 창 [시작]을 염(C7 문서) →
        // 마을만 받으면 필드에서 연 [시작]이 「던전 포털 가까이에서 입장할 수 있습니다」로 늘 거절됐음. 원작은 같은 시티맵 창이라 필드에서도 [시작]을 보냄(0x7677) → 필드도 받음
        return !p.Room.IsInstance && (p.Room.Map.Kind == MapKind.Town || p.Room.Map.Kind == MapKind.Field);
    }

    /// <summary>
    /// 던전 입장 (설계 §3-5 line ~311): 파티장(혼자면 본인)이 마을 포털 근처에서 요청 →
    /// 파티원 전원 같은 마을·포털 근처·생존 확인 → 인스턴스 룸 생성 → 전원 마을에서 빼고 던전 EnterMap
    /// </summary>
    /// <param name="at">입장 자리 (null = maps.csv 입장 위치) · bossRush = 미션 상세창 [BOSS] 진행 (GameWorld.MissionBossEntry.cs)</param>
    void OnDungeonEnter(Player p, int mapId, (float X, float Z)? at = null, bool bossRush = false)
    {
        if (p.Room.IsInstance) { DungeonResult(p, DungeonResultCode.AlreadyInDungeon, "이미 던전 안에 있습니다."); return; }
        if (!_data.Maps.TryGetValue(mapId, out var map) || map.Kind != MapKind.Dungeon) { DungeonResult(p, DungeonResultCode.BadMap, "들어갈 수 없는 던전입니다."); return; }
        if (TutorialRules.IsTutorialMap(mapId)) { DungeonResult(p, DungeonResultCode.BadMap, "들어갈 수 없는 던전입니다."); return; }   // 튜토리얼 맵은 새 캐릭터 첫 접속만 (C1)
        if (p.Party != null && p.Party.Leader != p) { DungeonResult(p, DungeonResultCode.NotLeader, "던전 입장은 파티장만 할 수 있습니다."); return; }
        if (!NearPortal(p)) { DungeonResult(p, DungeonResultCode.FarFromPortal, "던전 입구 가까이에서 입장해 주세요."); return; }

        var members = p.Party?.Members.ToList() ?? new List<Player> { p };
        var notReady = members.FirstOrDefault(m => m.Room != p.Room || !NearPortal(m) || m.Hp <= 0);
        if (notReady != null)
        {
            DungeonResult(p, DungeonResultCode.MemberNotReady, $"{notReady.Name}님이 던전 입구에 없습니다. 파티원 모두 입구 근처에 모여 주세요.");
            return;
        }

        var room = new Room(map, ++_nextInstanceId);
        _instances[room.InstanceId] = room;
        SpawnMonsters(room, members.Count);
        _log.LogInformation("던전 인스턴스 {Id} (맵 {Map}) 생성 · {Count}명 · 파티장 {Leader} · 몬스터 {Mobs} · 시드 {Seed}",
            room.InstanceId, map.Id, members.Count, p.Name, room.Monsters.Count, room.Seed);

        foreach (var m in members)
        {
            DungeonResult(m, DungeonResultCode.Ok, "던전에 입장합니다.", map.Id, room.InstanceId);
            MovePlayerTo(m, room, at?.X ?? map.SpawnX, at?.Z ?? map.SpawnZ, (short)map.Dir);
        }
        OnMissionInstanceCreated(room, members, bossRush);   // 미션 진행 시작 (GameWorld.Mission.cs)
        p.Party?.Send(p.Party.ToState());   // 파티원 맵 표시 갱신
    }

    void OnDungeonLeave(Player p)
    {
        if (!p.Room.IsInstance) return;
        if (IsTutorialRoom(p.Room)) { _log.LogInformation("튜토리얼 중 던전 나가기 무시: {Name} (원작에 건너뛰기 없음)", p.Name); return; }   // C1
        if (DungeonLeaveDenied(p)) return;   // 추가 던전(미궁)은 미션포기 불가 — [쇼핑타운]으로 나감 (GameWorld.TownReturn.cs, 12-03)
        var town = MissionLeaveTarget(p);   // 클리어한 미션이면 원작 ok_map (GameWorld.Mission.cs)
        MovePlayerTo(p, town, town.Map.SpawnX, town.Map.SpawnZ, (short)town.Map.Dir);
        p.Party?.Send(p.Party.ToState());
    }

    /// <summary>W9: 보스가 죽으면 부른다 → 인스턴스 안 모두에게 클리어 알림 (한 번만). 귀환은 각자 C2S_DungeonLeave</summary>
    internal void OnDungeonCleared(Room room)
    {
        if (!room.IsInstance || room.Cleared) return;
        room.Cleared = true;
        SceneGrantRoom(room, "미션 · 던전 클리어");   // 보스 처치 · 클리어 장면 보호 (GameWorld.SafeState.cs)
        if (!RoomBossNoticed(room))   // 미션 방 보스 처치 알림을 이미 보냈으면 다시 안 보냄 (GameWorld.Scene.cs, QA-40)
            room.Broadcast(new S2C_DungeonClear
            {
                MapId = room.MapId, InstanceId = room.InstanceId,
                ElapsedSeconds = (int)(DateTime.UtcNow - room.CreatedAt).TotalSeconds,
            });
        if (!MissionWaitsOkQuest(room)) OnMissionCleared(room);   // 미션 결과 (GameWorld.Mission.cs). 클리어 퀘스트(okquest) 진행자가 있으면 그 완료가 클리어 (GameWorld.Quest.cs)
    }

    void OnMove(Player p, C2S_Move m)
    {
        if (!p.Ready || p.Dead) return;
        // 피드백 #37: 사다리 잡음 = 상태만 (자리는 안 옮김 — 사다리를 놓을 때 클라가 실제 자리를 보냄). Climb 동안 공격 · 스킬 거절 (GameWorld.Combat OnUseSkill)
        if (m.State == MoveState.Climb) { p.State = MoveState.Climb; p.Dirty = true; return; }
        var now = DateTime.UtcNow;
        var elapsed = Math.Min((now - p.LastMoveAt).TotalSeconds, MaxMoveElapsed);
        var dx = m.X - p.X; var dz = m.Z - p.Z;
        var dist = MathF.Sqrt(dx * dx + dz * dz);
        // #59 탑승(계열 4) 합체 중 = 기본 땅 속도 × 1.6 (원작 0x421dad, MountRules) — 클라 ClientData.MoveSpeed 와 같은 값
        var speed = MountRules.RunSpeed(p.MoveSpeed, _data.Player.MoveSpeed, p.FamilyId, p.Armed);
        var allowed = speed * (float)elapsed * MoveTolerance + MoveSlack;
        // 대쉬 이동(원작 0x421e70: 땅 속도 +0x1f44 × 2) — 대쉬 중이거나 대쉬가 막 끝난 묶음은 2배까지 (QA-25).
        // 탑승 합체 중엔 1.6 배 없이 기본 × 2 (12-05 사용자 결정 원작처럼, MountRules.DashSpeed — 클라 StartDash 와 같은 값)
        if (m.State == MoveState.Dash || p.State == MoveState.Dash)
            allowed = MountRules.DashSpeed(p.MoveSpeed, _data.Player.MoveSpeed, p.FamilyId, p.Armed) * (float)elapsed * MoveTolerance + MoveSlack;
        // 원작 칸 사이 z 틈 넘기(클라 MapWalkArea.Slide → Shared WalkArea.GapStep, 피드백 22)는 틈만큼 순간 이동 → 틈을 지난 묶음은 그만큼 여유
        if (dist > allowed && _walk.TryGetValue(p.Room.MapId, out var gapArea) && gapArea.CrossesGap(p.X, p.Z, m.X, m.Z)) allowed += WalkArea.GapZ;

        // 속도 검사 + 원작 맵 판정(rangelist 안, 발 높이에서 벽인 keepout 밖 — L2 · 원작 0x68adc0, QA-T · 높은 칸은 발 ≥ 바닥 − 0.32 — 원작 0x558e60, QA-21)
        bool valid = dist <= allowed && Walkable(p, m.X, m.Z, m.Y);
        if (!valid)
        {
            p.Session.Send(new S2C_MoveCorrect { Seq = m.Seq, X = p.X, Z = p.Z });
            return;
        }
        p.X = m.X; p.Z = m.Z;
        p.FeetY = m.Y;   // #40 복귀 칸 판정 (GameWorld.InMapHop)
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

        if (c.Channel == ChatChannel.Whisper || c.Channel == ChatChannel.Crew) { OnSocialChat(p, c, text); return; }   // 귓속말·크루 = 버스 경유 (GameWorld.Social.cs)
        switch (c.Channel)
        {
            case ChatChannel.World:
                _chat.Publish(new S2C_ChatBroadcast
                {
                    Channel = ChatChannel.World, SenderId = p.CharId, SenderName = p.Name, Text = text,
                    Time = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                });
                break;
            case ChatChannel.Party:
                // 파티원은 모두 이 서버에 있으므로 버스(Redis)를 거치지 않고 바로 전달
                if (p.Party == null) { p.Session.Send(new S2C_SystemNotice { Text = "파티에 들어가 있지 않습니다." }); return; }
                p.Party.Send(new S2C_ChatBroadcast
                {
                    Channel = ChatChannel.Party, SenderId = p.CharId, SenderName = p.Name, Text = text,
                    Time = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                });
                break;
            default:
                p.Session.Send(new S2C_SystemNotice { Text = "알 수 없는 채팅 채널입니다." });
                break;
        }
    }

    /// <summary>버스를 돌아온 전체 채팅 → 접속한 모두에게</summary>
    void DeliverChat(S2C_ChatBroadcast c)
    {
        if (DeliverSocialChat(c)) return;   // 귓속말 → 두 사람만, 크루 → 그 크루원만
        foreach (var p in _players.Values) p.Session.Send(c);
    }
}
