using System;
using System.Threading.Tasks;
using GhostX.Shared;
using GhostX.Shared.Api;
using GhostX.Shared.Net;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace GhostX.Client.Net
{
    /// <summary>
    /// 접속 흐름과 메시지 배달 (씬을 넘어 유지, DontDestroyOnLoad).
    /// Hello → HelloAck → Auth(티켓) → AuthResult → EnterMap → 마을 씬 로드 → (TownController 가 MapReady)
    /// 씬을 불러오는 동안은 배달을 멈춰 두고, TownController 가 Handler 를 걸면 이어서 배달한다.
    /// Kick·연결 끊김 → Boot 씬(로그인 화면)으로, 이유는 LastNotice 로 전달.
    /// </summary>
    public sealed class NetPump : MonoBehaviour
    {
        public const string BootScene = "Boot";
        public const string TownScene = "Town";
        public const string DungeonScene = "Dungeon";

        /// <summary>마을 맵 → 씬. 쇼핑타운 120 = "Town", 그 밖(기지 121·보석상점 128·의류점 129) = "Town_&lt;id&gt;" (메뉴 GhostX/Client/씬 만들기)</summary>
        /// <summary>
        /// 던전 맵 → 씬. 악마의 발톱 보스 방 10010004 = "Dungeon", 그 밖 미션 방(입구 10010001 · 미궁 10010002·0003 등) = "Dungeon_&lt;id&gt;" (MAPUI 2026-11-28, 메뉴 GhostX/Client/씬 만들기)
        /// </summary>
        public static string DungeonSceneFor(int mapId)
        {
            if (mapId == 10010004) return DungeonScene;
            var name = $"Dungeon_{mapId}";
            if (Application.CanStreamedLevelBeLoaded(name)) return name;
            Debug.LogError($"[GhostX] 던전 맵 {mapId} 씬({name})이 없음 → 메뉴 GhostX/Map/맵 일괄 조립 (game) → GhostX/Client/씬 만들기. 지금은 Dungeon 씬(보스 방 지형)으로 대신 — 지형이 다를 수 있음");
            return DungeonScene;
        }

        /// <summary>
        /// 필드 맵(maps.csv kind = field, 원작 지역 필드 · 몬스터 상시 공유 룸 — C7 2026-11-29) → 씬 "Field_&lt;id&gt;" (메뉴 GhostX/Client/씬 만들기가 maps.csv field 행으로 만듦).
        /// 씬이 없으면 Error 로그 + Town 씬(지형 다름) — 몰래 바꾸지 않고 Console 에 남김
        /// </summary>
        public static string FieldSceneFor(int mapId)
        {
            var name = $"Field_{mapId}";
            if (Application.CanStreamedLevelBeLoaded(name)) return name;
            Debug.LogError($"[GhostX] 필드 맵 {mapId} 씬({name})이 없음 → 메뉴 GhostX/Map/맵 일괄 조립 (game) → GhostX/Client/씬 만들기. 지금은 Town 씬으로 대신 — 지형이 다름");
            return TownScene;
        }

        public static string TownSceneFor(int mapId)
        {
            if (mapId == 120) return TownScene;
            var name = $"Town_{mapId}";
            if (Application.CanStreamedLevelBeLoaded(name)) return name;
            Debug.LogWarning($"[GhostX] 맵 {mapId} 씬({name})이 없음 → 메뉴 GhostX/Map/실내 마을 조립 → GhostX/Client/씬 만들기. 지금은 Town 씬으로 대신");
            return TownScene;
        }

        static NetPump _instance;

        /// <summary>Console 용 한글 사유 (로그는 한글로)</summary>
        static string KickText(KickReason r) => r switch
        {
            KickReason.VersionMismatch => "버전이 서버와 다름",
            KickReason.BadTicket => "입장권이 틀림",
            KickReason.DuplicateLogin => "다른 곳에서 접속",
            KickReason.AccountDisabled => "계정 정지",
            KickReason.Timeout => "응답 없음",
            KickReason.Protocol => "통신 규약 오류",
            KickReason.TooManyMessages => "메시지를 너무 많이 보냄",
            KickReason.ServerShutdown => "서버 종료",
            KickReason.Admin => "관리자 조치",
            _ => "사유 없음",
        };
        public static NetPump Instance
        {
            get
            {
                if (_instance == null)
                {
                    var go = new GameObject("GhostX NetPump");
                    DontDestroyOnLoad(go);
                    _instance = go.AddComponent<NetPump>();
                }
                return _instance;
            }
        }

        /// <summary>만들지 않고 있으면 돌려줌 (종료·파괴 중에 새로 만들지 않게)</summary>
        public static NetPump Existing => _instance;

        public GameConnection Connection { get; private set; }
        public S2C_AuthResult Auth { get; private set; }
        /// <summary>씬을 넘어 유지되는 내 상태 (스탯·경험치·파티)</summary>
        public SessionState State { get; private set; }
        /// <summary>마을 씬이 시작할 때 읽을 입장 정보</summary>
        public S2C_EnterMap PendingEnter { get; set; }
        /// <summary>게임 중 메시지 처리기 (TownController). null 이면 배달 대기</summary>
        public Action<object> Handler { get; set; }
        /// <summary>로그인 화면에 띄울 마지막 알림 (Kick 이유 등)</summary>
        public static string LastNotice { get; set; }

        bool _loadingTown;
        TaskCompletionSource<string> _entering;

        /// <summary>입장 티켓으로 접속해 AuthResult 까지. 실패하면 이유 문자열, 성공하면 null (이후 마을 씬으로 넘어감)</summary>
        public async Task<string> EnterAsync(EnterResponse enter)
        {
            Disconnect(null);
            Auth = null; State = null; PendingEnter = null; Handler = null;
            var c = new GameConnection();
            try { await c.ConnectAsync(enter.Host, enter.Port); }
            catch (Exception e) { return e.Message; }

            Connection = c;
            _entering = new TaskCompletionSource<string>();
            _ticket = enter.Ticket;
            c.Send(new C2S_Hello { ProtocolVersion = GxVersion.Protocol, DataVersion = ClientData.Data.Version, ClientVersion = ClientConfig.ClientVersion });
            var done = await Task.WhenAny(_entering.Task, Task.Delay(10000));
            if (done != _entering.Task) { Disconnect("입장 응답이 없습니다."); return "입장 응답이 없습니다."; }
            return _entering.Task.Result;
        }

        string _ticket;

        public void Send(object msg) { SentCount++; Connection?.Send(msg); }

        /// <summary>보낸 메시지 수 (QA #42 NPC 대화 세션: 선택지가 서버 요청을 보냈는지 — 답장에서 창을 여는 기능 동안 대화 카메라 유지)</summary>
        public int SentCount { get; private set; }

        /// <summary>연결 끊고 (reason 이 있으면) 로그인 화면으로</summary>
        public void Disconnect(string reason)
        {
            var c = Connection;
            Connection = null;
            Handler = null;
            c?.Close("로그아웃");
            if (reason != null) GoToBoot(reason);
        }

        void GoToBoot(string reason)
        {
            LastNotice = reason;
            // 맵 이동 화면 전환 중에 끊겨도 로그인 화면이 검게 남지 않게 — 캐릭터 변경처럼 일부러 덮고 온 경우는 Boot 를 불러온 뒤 페이드인 (QA 53)
            GhostX.Client.UI.ScreenFade.RevealSoon(0.2f);
            _entering?.TrySetResult(reason);
            if (SceneManager.GetActiveScene().name != BootScene) SceneManager.LoadScene(BootScene);
        }

        void Update()
        {
            var c = Connection;
            if (c == null) return;

            if (c.IsClosed)
            {
                Connection = null;
                Handler = null;
                GoToBoot(c.CloseReason ?? "연결이 끊어졌습니다.");
                return;
            }

            // 하트비트(C2S_Ping)는 GameConnection 의 백그라운드 타이머가 보냄 — 프레임이 멈춰도(Alt+Tab · 창 끌기) 끊기지 않게 (QA 3-2 #4)

            // 한 프레임에 최대 500개 (몰려와도 프레임이 멈추지 않게)
            for (int i = 0; i < 500; i++)
            {
                if (_loadingTown && Handler == null) break;   // 씬 로드 중: 배달 보류
                if (!c.Inbox.TryPeek(out var msg)) break;
                if (Handler == null && !IsFlowMessage(msg)) break;
                c.Inbox.TryDequeue(out msg);
                Dispatch(msg);
                if (Connection != c) return;
            }
        }

        /// <summary>
        /// 두 맵이 같은 미션의 방인지 (QA-FLOW #34, 2026-11-29). 미션 방은 원작 마을 맵을 복제한 인스턴스(미션×10000 + 원래 맵)라
        /// 화면은 마을 이동과 같음 → 페이드 (FadeOnEnter — QA 37 부터 기본이 페이드라 여기서는 "미션 입장 예외가 아님" 판정에만 씀)
        /// </summary>
        static bool SameMissionRooms(int fromMap, int toMap)
        {
            var d = ClientData.Data;
            if (d == null) return false;
            var a = d.MissionOfMap(fromMap);
            return a != null && ReferenceEquals(a, d.MissionOfMap(toMap));
        }

        /// <summary>
        /// 맵 이동 화면 페이드 규칙 — 한 곳 (QA 37, 사용자 2026-11-29 "콕 집은 곳만이 아니라 비슷한 곳 전부 공통"). <b>기본 = 페이드</b>, 예외는 딱 둘:
        ///   ① 첫 입장 (로그인 직후 첫 맵 — 이전 맵 없음)
        ///   ② 던전(미션) 입장 = 미션 밖(마을 · 필드)에서 미션 방으로 — 원작처럼 바로 (사용자 지정 2026-11-28 "던전은 원래처럼")
        /// 페이드가 걸리는 것(서버 S2C_EnterMap 으로 오는 모든 맵 바뀜): 마을↔마을 · 마을↔필드 · 시티맵 지역 이동 · 같은 미션 안 방↔방(QA 34) ·
        ///   미션 귀환(클리어 · 포기 · 던전 나가기 → 마을 — 판단: 결과 창 뒤 화면 전환이라 페이드가 자연스러움) · 부활 후송 이동 · 같은 맵 다시 들어감 ·
        ///   튜토리얼 11↔14 · 11→12 · 12→13 · 튜토리얼 끝 13 → 미션 1(흐름 이동이라 예외 ② 아님) · 퀘스트 흐름 이동(C2) · 클리어 장면 무대 맵 이동 · 다른 미션으로 바로.
        /// 이벤트 장면 시작 · 끝은 QuestFxRunner 가 ScreenFade.Transition 으로 (맵이 안 바뀜). 페이드가 연달아 오면 ScreenFade 가 한 번으로 이음.
        /// </summary>
        public static bool FadeOnEnter(int fromMap, int toMap)
        {
            if (fromMap == 0) return false;                                       // ① 첫 입장
            var d = ClientData.Data;
            var toMission = d != null ? d.MissionOfMap(toMap) : null;
            if (toMission != null && !SameMissionRooms(fromMap, toMap)
                && !GhostX.Shared.Rules.TutorialRules.IsTutorialMap(fromMap)
                && (d.MissionOfMap(fromMap) == null))                             // ② 마을 · 필드 → 미션 입장
                return false;
            return true;
        }

        static bool IsFlowMessage(object m) =>
            m is S2C_HelloAck || m is S2C_AuthResult || m is S2C_EnterMap || m is S2C_Kick || m is S2C_Pong || m is S2C_ApiToken;

        // ---- 인게임 리포트 (사용자 요청 2026-12-04): 지금 게임 세션으로 API 액세스 토큰 새로 받기 (런처 토큰은 1시간 — 오래 플레이하면 만료) ----
        TaskCompletionSource<S2C_ApiToken> _apiToken;

        /// <summary>
        /// 게임 서버에 API 토큰 요청 (C2S_ApiTokenReq → S2C_ApiToken). 성공 = (토큰, null), 실패 = (null, 한글 사유) — 실패를 몰래 넘기지 않게 호출한 쪽이 알림 · Error 로그.
        /// 연결이 없거나 timeoutMs 안에 답이 없으면 실패
        /// </summary>
        public async Task<(string token, string error)> RequestApiTokenAsync(int timeoutMs = 10000)
        {
            if (Connection == null || Connection.IsClosed) return (null, "게임 서버와 연결이 끊겨 있습니다.");
            _apiToken?.TrySetResult(null);   // 앞 요청이 남아 있으면 끝냄 (한 번에 하나)
            var tcs = new TaskCompletionSource<S2C_ApiToken>();
            _apiToken = tcs;
            Send(new C2S_ApiTokenReq());
            var done = await Task.WhenAny(tcs.Task, Task.Delay(timeoutMs));
            if (_apiToken == tcs) _apiToken = null;
            if (done != tcs.Task) return (null, "게임 서버 응답이 없습니다 (인증 확인 시간 초과).");
            var r = tcs.Task.Result;
            if (r == null) return (null, "다른 요청 때문에 취소됐습니다. 다시 시도해 주세요.");
            if (string.IsNullOrEmpty(r.Token)) return (null, string.IsNullOrEmpty(r.Error) ? "게임 서버가 인증을 내주지 않았습니다." : r.Error);
            return (r.Token, null);
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        /// <summary>자동 테스트(AutoPlay)용: 받은 모든 메시지를 먼저 보여 줌 (게임 처리에는 영향 없음)</summary>
        public static Action<object> DevTap;
#endif

        void Dispatch(object msg)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            try { DevTap?.Invoke(msg); } catch (Exception e) { Debug.LogException(e); }
#endif
            switch (msg)
            {
                case S2C_HelloAck _:
                    Connection.Send(new C2S_Auth { Ticket = _ticket });
                    _ticket = null;
                    return;
                case S2C_AuthResult a:
                    Auth = a;
                    State = SessionState.FromAuth(a, ClientData.Data);
                    return;
                case S2C_Pong _:
                    return;
                case S2C_ApiToken at:   // 인게임 리포트 토큰 (RequestApiTokenAsync)
                    if (_apiToken != null) _apiToken.TrySetResult(at);
                    else Debug.LogWarning("[GhostX] 기다리는 요청이 없는 API 토큰 응답을 받음 (시간 초과 뒤 도착) — 버림");
                    _apiToken = null;
                    return;
                case S2C_Kick k:
                    Debug.Log($"[GhostX] 서버가 연결을 끊음 ({KickText(k.Reason)}): {k.Message}");
                    // 관리자 킥(W14 ACCOUNT_KICK): 서버 문구가 비어 있어도 로그인 화면에 이유가 남게
                    Disconnect(k.Reason == KickReason.Admin && string.IsNullOrEmpty(k.Message)
                        ? "관리자에 의해 연결이 종료됐습니다."
                        : k.Message);
                    return;
                case S2C_EnterMap e:
                    // 맵이 바뀜 (첫 입장, 던전 입장·퇴장, 마을 부활) → 맵 종류에 맞는 씬을 새로 불러오고, 그동안 배달 보류
                    PendingEnter = e;
                    Handler = null;
                    _loadingTown = true;
                    _entering?.TrySetResult(null);
                    var kind = ClientData.Data.Maps.TryGetValue(e.MapId, out var map) ? map.Kind : GhostX.Shared.Data.MapKind.Town;
                    bool fade = FadeOnEnter(State != null ? State.MapId : 0, e.MapId);
                    if (State != null)
                    {
                        State.MapId = e.MapId;
                        State.MapKind = kind;
                        State.Dead = false;
                        if (e.Self.MaxHp > 0) { State.MaxHp = e.Self.MaxHp; State.Hp = e.Self.Hp; }
                    }
                    var scene = kind == GhostX.Shared.Data.MapKind.Dungeon ? DungeonSceneFor(e.MapId)
                              : kind == GhostX.Shared.Data.MapKind.Field ? FieldSceneFor(e.MapId) : TownSceneFor(e.MapId);
                    Debug.Log($"[GhostX] 맵 {e.MapId} ({kind}) 입장 → {(fade ? "화면 페이드아웃 뒤 " : "")}씬 {scene} 불러오기");
                    void Load()
                    {
                        var op = SceneManager.LoadSceneAsync(scene);
                        if (op == null) { Disconnect($"{scene} 씬을 불러올 수 없습니다 (메뉴 GhostX/Client/씬 만들기 → Build Settings 확인)."); return; }
                        op.completed += _ => _loadingTown = false;
                    }
                    // 페이드아웃 → 씬 로드 → TownController 진입 완료 때 ScreenFade.MapReady() → 페이드인 (장면 끝 등으로 이미 덮여 있으면 바로 로드 — 페이드 한 번)
                    if (fade) GhostX.Client.UI.ScreenFade.FadeOut(Load);
                    else { GhostX.Client.UI.ScreenFade.Clear(); Load(); }
                    return;
            }
            Handler?.Invoke(msg);
        }

        void OnApplicationQuit() => Connection?.Close("종료");
    }
}
