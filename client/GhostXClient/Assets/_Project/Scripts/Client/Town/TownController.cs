using System.Collections.Generic;
using GhostX.Client.Net;
using GhostX.Client.View;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using UnityEngine;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 필드 씬(마을·던전 공용) 진행 (설계 §3-5 (A)(B)(C)): NetPump 가 받아 둔 S2C_EnterMap 으로 나와 주변 개체(플레이어·몬스터)를
    /// 만들고 C2S_MapReady. 이후 이동·채팅·파티·던전·전투 메시지를 처리하고 화면(TownHud)에 반영.
    /// 전투 입력(대상 선택·스킬 키·자동 기본 공격)은 TownController.Combat.cs.
    /// 맵: 마을은 원작 쇼핑타운 프리팹(있으면), 던전은 임시 바닥 (씬 만들기 메뉴가 배치).
    /// </summary>
    public sealed partial class TownController : MonoBehaviour
    {
        [Header("씬 만들기 메뉴가 채움")]
        public Shader ToonShader;
        public GameObject MalePrefab;
        public GameObject FemalePrefab;
        /// <summary>몬스터 모델 (메뉴 GhostX/Client/몹 모델 반입, 없으면 캡슐)</summary>
        public ModelCatalog MobCatalog;
        /// <summary>손에 드는 요괴병기 모델 (메뉴 GhostX/Client/무기 모델 반입, 없으면 무기 안 그림)</summary>
        public ModelCatalog WeaponCatalog;
        /// <summary>의상 부위 모델 (메뉴 GhostX/Client/의상 모델 반입 — 2026-11-30). 없으면 의상을 입어도 기본 부위</summary>
        public ModelCatalog CostumeCatalog;
        public FollowCamera FollowCam;
        public TownHud Hud;

        LocalPlayer _me;
        CharacterView _meView;
        readonly Dictionary<long, RemoteEntity> _others = new Dictionary<long, RemoteEntity>();
        Transform _entityRoot;
        NetPump _pump;
        SessionState S => _pump.State;
        int _mapId;
        bool InDungeon => S != null && S.MapKind == MapKind.Dungeon;

        /// <summary>Console 용 한글 사유 (로그는 한글로)</summary>
        static string DungeonCodeText(DungeonResultCode c) => c switch
        {
            DungeonResultCode.Ok => "승인",
            DungeonResultCode.BadMap => "던전 맵이 아님",
            DungeonResultCode.NotLeader => "파티장만 요청 가능",
            DungeonResultCode.FarFromPortal => "포털에서 멂",
            DungeonResultCode.MemberNotReady => "파티원 조건 안 맞음",
            DungeonResultCode.AlreadyInDungeon => "이미 던전 안",
            _ => "알 수 없는 사유",
        };

        void Start()
        {
            _pump = NetPump.Instance;
            var enter = _pump.PendingEnter;
            if (enter == null || _pump.State == null)
            {
                // 에디터에서 필드 씬을 바로 Play 한 경우
                NetPump.LastNotice = "로그인부터 해 주세요 (Boot 씬에서 시작).";
                UnityEngine.SceneManagement.SceneManager.LoadScene(NetPump.BootScene);
                return;
            }
            _entityRoot = new GameObject("Entities").transform;
            _mapId = enter.MapId;

            // 나
            var self = enter.Self;
            _selfGender = self.Gender;   // 진화 장면의 내 캐릭터 (TownController.WeaponExp.cs)
            S.Gender = self.Gender;      // 아이템 설명창 성별 줄 (피드백 8)
            S.Level = self.Level > 0 ? self.Level : S.Level;
            S.FamilyId = self.FamilyId;
            _meView = CharacterView.Create($"Me {self.Name}", self, MalePrefab, FemalePrefab, ToonShader, _entityRoot);
            _selfArmedAtEnter = self.Armed;
            var start = new Vector3(self.X, 0f, self.Z);
            var area = MapWalkArea.Current;
            bool moved = false;
            // 입장 자리가 원작 keepout 상자 안이면 그 윗면에 섬 (12 시작 단 1.7 · 14 → 11 위층 7.65 — 원작 시작 자리가 상자 위, 높이 규칙 QA-T 2026-11-29)
            // #28 (12-02): 기준 높이 = 도착 칸의 원작 바닥(MapWalkArea.ArrivalFloor, 0 보다 높을 때만) — 예전 0 기준은 빌딩 지붕(149 · 90149 44m)에 도착하면 건물 사이 아래로 떨어졌음
            float ArrivalBase(Vector3 p) { float f = area != null ? area.ArrivalFloor(p.x, p.z) : float.NegativeInfinity; return f > 0f ? f : 0f; }
            float stand = area != null ? area.StandHeight(start.x, start.z, ArrivalBase(start)) : 0f;
            if (area != null && !area.IsWalkable(start.x, start.z, stand))
            {
                // 서버(W10)도 같은 판정이라 보통은 걷는 곳 안이다. 그래도 밖이면(맵 자료·좌표가 어긋난 경우) 가장 가까운 걷는 곳으로 옮기고 한 번 알림
                Debug.LogWarning($"[GhostX] 입장 위치 ({start.x:F1}, {start.z:F1}) 가 맵 {_mapId} 걷는 영역 밖 — 가까운 곳으로 보정");
                start = area.NearestWalkable(start);
                moved = true;
                stand = area.StandHeight(start.x, start.z, ArrivalBase(start));
            }
            start.y = GroundHeight.SampleArrival(start.x, start.z);   // 상자 윗면 · 칸 바닥(0 보다 높을 때) 바로 위 콜라이더, 아니면 예전처럼 0 기준 (#28)
            _meView.transform.SetPositionAndRotation(start, CharacterView.DirToRotation(self.Dir));
            _me = _meView.gameObject.AddComponent<LocalPlayer>();
            if (moved) _me.QueueSync(0.6f);
            _me.View = _meView;
            _me.CameraTransform = FollowCam != null ? FollowCam.transform : null;
            _me.MoveSpeed = ClientData.MoveSpeed(self.FamilyId);
            _me.InputBlocked = () => (Hud != null && Hud.IsTyping) || S.Dead;
            HookJumpSay(_me);   // 점프 남발 요괴병기 말풍선 (TownController.JumpSay.cs — JUMP2)
            if (FollowCam != null) FollowCam.Target = _meView.transform;

            if (Hud != null)
            {
                Hud.Cam = FollowCam != null ? FollowCam.Cam : Camera.main;
                Hud.OnSendChat = (ch, text) => _pump.Send(new C2S_Chat { Channel = ch, Text = text });
                Hud.OnInviteTarget = InviteTarget;
                Hud.OnInviteAnswer = (id, ok) => _pump.Send(new C2S_PartyAnswer { InviterId = id, Accept = ok });
                Hud.OnPartyLeave = () => _pump.Send(new C2S_PartyLeave());
                Hud.OnPartyKick = id => _pump.Send(new C2S_PartyKick { TargetId = id });
                // 던전 입장 = 시티맵 출구 D → 미션 정보 창 [시작] 만 (QA 12, 2026-11-29: 원작에 없는 '던전 바로가기' 버튼 없앰 — TownController.MapUi)
                Hud.OnDungeonLeave = () => _pump.Send(new C2S_DungeonLeave());
                Hud.OnRevive = useItem => _pump.Send(new C2S_Revive { UseItem = useItem });   // 원작 0xc85: 부활 아이템 / 후송
                Hud.AddTag(_meView, TagStyle.Self);
                Hud.SetTagTitle(_meView, self.TitleId);   // 머리 위 이름표 칭호 (피드백 5 후속)
                _meView.SetCostumes(self.Costumes, CostumeCatalog);   // 의상 겉모습 (2026-11-30)
                Hud.SetDungeonMode(InDungeon && !GhostX.Shared.Rules.TutorialRules.IsTutorialMap(_mapId));   // 튜토리얼엔 던전 나가기 없음 (C1, 원작에 건너뛰기 없음)
                var mapName = ClientData.Data.Maps.TryGetValue(_mapId, out var md) ? md.Name : $"맵 {_mapId}";
                Hud.SetInfo($"{self.Name} · {mapName}");
                Hud.SetSelf(S);
                Hud.SetParty(S, PartyHp);
                Hud.AddNoticeOnce(InDungeon ? "help-dungeon" : "help-town", InDungeon   // 채팅 기록이 맵 이동에도 남아서 캐릭터 접속당 한 번만 (2026-11-30)
                    ? "던전에 들어왔습니다. 몬스터 클릭 = 대상 선택 · A 공격 · Q·W 스킬 · Tab 요괴병기 소환·회수 · S 점프 · 합체 중 Shift(또는 방향키 두 번) 대쉬 · D 줍기 · 1~4 물약 · B 가방"
                    : "방향키 이동 · S 점프 · Tab 요괴병기 소환·회수 · 합체 중 Shift 대쉬 · Enter 채팅(/p 파티) · 캐릭터 클릭 → 파티 초대 · B 가방 · 시티맵 출구에서 D = 지역 선택 · 미션");
            }
            InitCombat();
            InitItems();
            InitExits();
            InitMapUi();       // 시티맵(원작 지역 선택) · 미션 정보 창 (TownController.MapUi.cs)
            InitWeaponExp();   // 요괴병기 경험치·레벨 (TownController.WeaponExp.cs)
            InitSocial();      // 거래 · 친구 · 쪽지 · 마켓 · 크루 · 귓속말 (TownController.Social.cs)
            InitPassiveTree();   // 캐릭터 패시브 트리 (TownController.PassiveTree.cs) — 가방·정보 창 뒤
            InitQuestFx();     // 퀘스트 트리거 연출 · 이벤트 장면 · 미션 안내 화살표 (TownController.QuestFx.cs)
            InitQuest();       // 퀘스트 대화 · 진행창 · 휴대폰 퀘스트 · NPC 머리 위 표시 (TownController.Quest.cs) — NPC 대화창(InitNpcs) 뒤
            InitMission();     // 미션 제목 · 결과 연출 · 결과 창 · 랭킹 · 파티원 부활 (TownController.Mission.cs) — 가방 · 미션 정보 창 뒤
            InitPartyQ();      // 파티 찾기(파티매칭) · 휴대폰 퀘스트 [진행창]·[다시듣기] · 상세 창 (TownController.PartyQ.cs) — InitQuest 뒤
            InitOption();      // ESC 시스템 메뉴 · 설정 창 · 도움말 F1 (TownController.Option.cs) — 다른 창보다 위
            ApplyMapBackground();   // 원작 맵 바탕색 (모든 맵 — 피드백 6 후속, TownController.Tutorial.cs)
            InitTutorial();    // 튜토리얼 X파크 11~14 (TownController.Tutorial.cs — C1)
            if (_tut) gameObject.AddComponent<TutorialHost>().Tick = UpdateTutorial;
            InitLadder();      // 원작 사다리 전 맵 (TownController.Ladder.cs — QA-26)
            InitReport();      // 왼쪽 아래 [리포트] — 스크린샷 + 본문 → 피드백 게시판 QA (TownController.Report.cs, 사용자 요청 12-04) — 다른 창보다 위

            foreach (var e in enter.Entities) Spawn(e);

            _pump.Handler = Handle;
            _pump.PendingEnter = null;
            _pump.Send(new C2S_MapReady { MapId = enter.MapId });
            GhostX.Client.UI.ScreenFade.MapReady();   // 맵 이동 페이드였으면 여기서 걷힘 (첫 입장 · 미션 입장은 페이드 없음 — NetPump.FadeOnEnter, QA 37)
        }

        bool _selfArmedAtEnter;

        /// <summary>Tab: 소환 ↔ 회수. 화면은 바로 바꾸고(예측) 서버가 룩에 알림</summary>
        void ToggleArmed()
        {
            if (S.WeaponItemId == 0) { Hud?.AddNotice("장착한 요괴병기가 없습니다."); return; }
            if (TutorialArmBlocked()) return;   // 튜토리얼: 통제구역에서 요괴병기를 고르기 전엔 합체할 것이 없음 (C1)
            // 점프·공격 중에는 합체 동작을 걸 수 없어 연출이 건너뛰어지므로 받지 않음 (추정: 원작은 합체를 대기 계열 상태에서 거는 것으로 봄)
            if (_meView.IsJumping || _meView.IsAttacking || _meView.IsTransforming) return;
            bool next = !_meView.Armed;
            _meView.SetArmed(next, animate: true);
            _pump.Send(new C2S_SetArmed { Armed = next });
        }

        void OnDestroy()
        {
            var pump = NetPump.Existing;
            if (pump != null && pump.Handler == (System.Action<object>)Handle) pump.Handler = null;
        }

        void Handle(object msg)
        {
            switch (msg)
            {
                // ---- 필드 ----
                case S2C_EntitySpawn s:
                    Spawn(s.Entity);
                    break;
                case S2C_EntityTitle et:   // 같은 방 캐릭터 칭호 바뀜 (피드백 5 후속, 0x010D)
                    if (S != null && et.EntityId == S.CharId) Hud?.SetTagTitle(_meView, et.TitleId);
                    else if (_others.TryGetValue(et.EntityId, out var tr)) Hud?.SetTagTitle(tr.View, et.TitleId);
                    break;
                case S2C_EntityCostume ec:   // 같은 방 캐릭터 의상 바뀜 (0x010E, 2026-11-30)
                    if (S != null && ec.EntityId == S.CharId) _meView?.SetCostumes(ec.Costumes, CostumeCatalog);
                    else if (_others.TryGetValue(ec.EntityId, out var cr)) cr.View?.SetCostumes(ec.Costumes, CostumeCatalog);
                    break;
                case S2C_EntityDespawn d:
                    Despawn(d.EntityId);
                    break;
                case S2C_EntityMoveBatch b:
                    foreach (var m in b.Moves)
                        if (_others.TryGetValue(m.EntityId, out var o)) o.Push(m.X, m.Z, m.Dir, m.State);
                    break;
                case S2C_MoveCorrect c:
                    OnMoveCorrect(c);   // 복귀 칸 도착 높이 포함 (TownController.Exits.cs — #40)
                    break;

                // ---- 채팅 ----
                case S2C_ChatBroadcast chat:
                    Hud?.AddChat(chat);
                    ShowChatBubble(chat);
                    break;
                case S2C_SystemNotice n:
                    if (MissionOverLevelNotice(n)) break;   // #16 권장 레벨 초과 안내 = 노란 일시 알림 (TownController.Mission.cs)
                    if (MissionReplayNoticeToast(n)) break;   // #38 다시 돌기 다음 방 조건 = 화면 가운데 위 알림 (TownController.Mission.cs)
                    if (n.Text == NewMapOpenedText)   // 원작 s_01601 미션 첫 클리어 진행 안내 — 채팅 대신 맵 이동 알림 자리 (사용자 지정 2026-12-02, 원작도 화면 위)
                    { Hud?.Toast(n.Text, MapMoveToastColor, TownHud.ToastMapSeconds, TownHud.ToastMapFont); break; }
                    if (n.Color != 0 && _loot != null) _loot.System(n.Text, MapUiArgb(n.Color));   // 원작 색 sysmsg 칸 (위 가운데, TownController.MapUi.cs)
                    else Hud?.AddNotice(n.Text);
                    break;

                // ---- 파티 ----
                case S2C_PartyInvited inv:
                    Hud?.ShowInvite(inv.InviterId, inv.InviterName, 30f);
                    Hud?.AddNotice($"{inv.InviterName} 님이 파티에 초대했습니다.");
                    break;
                case S2C_PartyState ps:
                    S.Party = ps;
                    RefreshPartyTags();
                    Hud?.SetParty(S, PartyHp);
                    break;
                case S2C_PartyResult pr:
                    if (!string.IsNullOrEmpty(pr.Message)) Hud?.AddNotice(pr.Message);
                    else if (pr.Code != PartyResultCode.Ok) Hud?.AddNotice(PartyText(pr.Code));
                    break;

                // ---- 던전 ----
                case S2C_DungeonEnterResult dr:
                    if (dr.Code != DungeonResultCode.Ok) Debug.LogWarning($"[GhostX] 던전 입장 거절 ({DungeonCodeText(dr.Code)}): {dr.Message}");
                    else Debug.Log($"[GhostX] 던전 입장 승인 → 맵 {dr.MapId}");
                    if (dr.Code != DungeonResultCode.Ok) Hud?.AddNotice(string.IsNullOrEmpty(dr.Message) ? DungeonText(dr.Code) : dr.Message);
                    else Hud?.Toast("던전으로 이동합니다…", MapMoveToastColor, TownHud.ToastMapSeconds, TownHud.ToastMapFont);   // 진행 안내 = 채팅 대신 맵 이동 알림 자리 (사용자 지정 2026-12-02)
                    break;
                case S2C_DungeonClear clear:
                    // 미션 맵이면 원작 흐름(「새로운 맵이 열렸습니다.」 → 결과 연출 → 결과 창, S2C_MissionResult)이 대신함 (TownController.Mission.cs)
                    if (ClientData.Data.MissionOfMap(clear.MapId) != null)
                    {
                        Debug.Log($"[GhostX] 미션 맵 {clear.MapId} 보스 처치 ({clear.ElapsedSeconds}초) — 결과는 S2C_MissionResult");
                        OnMissionBossCleared(clear.MapId);   // 원작 0x5735b0 보스 처치 장면 (결과는 장면 뒤 — TownController.Mission, QA-40) · 이미 클리어한 미션이면 생략 (12-03)
                        break;
                    }
                    Hud?.Banner("던전 클리어!", new Color(1f, 0.85f, 0.3f), 4f);
                    Hud?.Toast($"던전 클리어 ({clear.ElapsedSeconds / 60}분 {clear.ElapsedSeconds % 60}초). ESC → [미션포기] 로 귀환", MapMoveToastColor, TownHud.ToastMapSeconds, TownHud.ToastQuestFont);   // 노랑 진행 안내 = 채팅 대신 화면 위 (사용자 지정 2026-12-02)
                    break;

                // ---- 운영 (W14: 관리자 명령) ----
                case S2C_ServerNotice sn:
                    OnServerNotice(sn);
                    break;
                case S2C_EntityRenamed rn:
                    OnRenamed(rn);
                    break;

                // ---- 아이템 (TownController.Items.cs) · 전투 (TownController.Combat.cs) ----
                default:
                    if (HandleTutorial(msg)) break;   // 튜토리얼 고르기 결과 (TownController.Tutorial.cs — C1)
                    if (HandleSceneSeen(msg)) break;  // 본 이벤트 장면 목록 S2C_SceneSeenList (TownController.QuestFx.cs — QA-40)
                    if (HandleKeys(msg)) break;       // 감정 표현 S2C_Emote (TownController.Keys.cs — QA-25)
                    if (HandleChatTyping(msg)) break; // 채팅 입력 중 「...」 S2C_ChatTyping (TownController.ChatTyping.cs — #43)
                    if (HandleMapUi(msg)) break;   // 시티맵 · 미션 기록 보기 (TownController.MapUi.cs, 소비 안 함)
                    if (HandleMission(msg)) break;     // 미션 입장 · 결과 · 랭킹 · 파티원 부활 (TownController.Mission.cs)
                    if (HandleSocial(msg)) break;      // 거래 · 친구 · 쪽지 · 마켓 · 크루 · 귓속말 실패 (TownController.Social.cs)
                    if (HandleWeaponExp(msg)) break;   // 요괴병기 경험치 (TownController.WeaponExp.cs)
                    if (HandlePassiveTree(msg)) break;   // 캐릭터 패시브 트리 (TownController.PassiveTree.cs)
                    if (HandleQuest(msg)) break;         // 퀘스트 0x0900~ (TownController.Quest.cs)
                    if (HandlePartyQ(msg)) break;        // 파티 찾기 0x0A00~ (TownController.PartyQ.cs)
                    if (!HandleItems(msg)) HandleCombat(msg);
                    break;
            }
        }

        // ------------------------------------------------------------------ 개체

        void Spawn(EntityInfo e)
        {
            if (e.EntityId == S.CharId) return;
            // 같은 번호로 다시 온 개체 = 몬스터 리스폰 (서버 RespawnMonster 는 S2C_Respawn 이 아니라 S2C_EntitySpawn 을 같은 id 로 보냄).
            // 예전엔 여기서 그냥 무시해서, 사망 동작 뒤 숨긴(렌더러 꺼진) 옛 모델이 Dead 인 채 남아 리스폰 몬스터가 안 보이고
            // 데미지 숫자만 떴음 (2026-11-26 사용자 보고). 옛 모델·이름표를 지우고 받은 정보로 새로 만든다
            if (_others.ContainsKey(e.EntityId)) Despawn(e.EntityId);
            CharacterView view;
            if (e.Kind == EntityKind.Monster) view = CharacterView.CreateMonster(e, MobCatalog, ToonShader, _entityRoot);
            else if (e.Kind == EntityKind.Player) view = CharacterView.Create($"Player {e.Name}", e, MalePrefab, FemalePrefab, ToonShader, _entityRoot);
            else return;   // NPC 는 아직 없음

            if (e.Kind == EntityKind.Player) { view.SetWeapon(e.FamilyId, e.WeaponItemId, WeaponCatalog); view.SetArmed(e.Armed, animate: false); view.SetCostumes(e.Costumes, CostumeCatalog); }   // 의상 겉모습 (2026-11-30)
            var r = view.gameObject.AddComponent<RemoteEntity>();
            r.View = view;
            r.Init(e);
            _others[e.EntityId] = r;
            if (Hud != null)
            {
                Hud.AddTag(view, StyleOf(r));
                Hud.SetTagText(view, TagText(r));
                Hud.SetTagHp(view, r.Hp, r.MaxHp);
                if (e.Kind == EntityKind.Player) Hud.SetTagTitle(view, e.TitleId);   // 머리 위 이름표 칭호 (피드백 5 후속)
            }
        }

        void Despawn(long id)
        {
            if (!_others.TryGetValue(id, out var r)) return;
            if (_targetId == id) ClearTarget();
            Hud?.RemoveTag(r.View);
            Destroy(r.gameObject);
            _others.Remove(id);
        }

        /// <summary>내가 입은 의상 아이템 번호 (EquipRules.CostumeSlots 순서) — 장면 · 진화 장면의 「나」 겉모습 (2026-11-30)</summary>
        int[] SelfCostumes()
        {
            var slots = GhostX.Shared.Rules.EquipRules.CostumeSlots;
            var r = new int[slots.Length];
            if (S != null) for (int i = 0; i < slots.Length; i++) r[i] = S.EquippedItemId(slots[i]);
            return r;
        }

        TagStyle StyleOf(RemoteEntity r) =>
            r.Kind == EntityKind.Monster ? (IsBoss(r) ? TagStyle.Boss : TagStyle.Monster)
            : IsPartyMember(r.Id) ? TagStyle.Party : TagStyle.Player;

        static bool IsBoss(RemoteEntity r) =>
            ClientData.Data != null && ClientData.Data.Monsters.TryGetValue(r.MonsterId, out var m) && m.Boss;

        /// <summary>원작 이름표 (확인: 영상) — 몬스터 "Lv 10. 이름", 플레이어 "이름 (12)"</summary>
        static string TagText(RemoteEntity r) =>
            r.Kind == EntityKind.Monster ? TownHud.MonsterTagText(r.Name, r.Level) : TownHud.PlayerTagText(r.Name, r.Level);

        bool IsPartyMember(long id)
        {
            if (S == null || !S.InParty) return false;
            foreach (var m in S.Party.Members) if (m.CharId == id) return true;
            return false;
        }

        void RefreshPartyTags()
        {
            if (Hud == null) return;
            foreach (var r in _others.Values)
                if (r.Kind == EntityKind.Player) { Hud.SetTagStyle(r.View, StyleOf(r)); Hud.SetTagHp(r.View, r.Hp, r.MaxHp); }
        }

        /// <summary>파티창: 같은 맵에 보이는 파티원은 실시간 HP</summary>
        (int, int)? PartyHp(long id)
        {
            if (id == S.CharId) return (S.Hp, S.MaxHp);
            if (_others.TryGetValue(id, out var r) && r.MaxHp > 0) return (r.Hp, r.MaxHp);
            return null;
        }

        // ------------------------------------------------------------------ 파티·던전 요청

        void InviteTarget()
        {
            if (_targetId == 0) return;
            _pump.Send(new C2S_PartyInvite { TargetId = _targetId });
            Hud?.AddNotice("파티 초대를 보냈습니다.");
        }

        // (QA 12, 2026-11-29) 예전 '던전 바로가기' 요청 RequestDungeon(C2S_DungeonEnterReq) 은 없앰 — 던전 입장은 시티맵 미션 [시작](C2S_MissionStart)만

        static string PartyText(PartyResultCode c)
        {
            switch (c)
            {
                case PartyResultCode.NotFound: return "대상이 접속해 있지 않습니다.";
                case PartyResultCode.AlreadyInParty: return "이미 다른 파티에 있습니다.";
                case PartyResultCode.Full: return "파티 인원이 가득 찼습니다 (4명).";
                case PartyResultCode.NotLeader: return "파티장만 할 수 있습니다.";
                case PartyResultCode.Declined: return "초대를 거절했습니다.";
                case PartyResultCode.NoInvite: return "초대가 없거나 만료됐습니다.";
                case PartyResultCode.Self: return "자기 자신은 초대할 수 없습니다.";
                case PartyResultCode.NotInParty: return "파티에 들어가 있지 않습니다.";
                case PartyResultCode.Kicked: return "파티에서 추방됐습니다.";
                default: return $"파티 요청 실패 ({c})";
            }
        }

        static string DungeonText(DungeonResultCode c)
        {
            switch (c)
            {
                case DungeonResultCode.NotLeader: return "던전 입장은 파티장이 합니다.";
                case DungeonResultCode.FarFromPortal: return "던전 포털 가까이에서 입장할 수 있습니다.";
                case DungeonResultCode.MemberNotReady: return "파티원 모두 같은 마을 포털 근처에 살아 있어야 합니다.";
                case DungeonResultCode.AlreadyInDungeon: return "이미 던전 안입니다.";
                default: return $"던전 입장 실패 ({c})";
            }
        }
    }
}
