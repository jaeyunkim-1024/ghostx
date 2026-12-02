using System.Collections.Generic;
using System.Linq;
using GhostX.Client.UI.Hud;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GhostX.Client.Town
{
    /// <summary>
    /// MAPUI: 시티맵(원작 지역 선택 화면) · 미션 정보 창 · (월드맵) 연결 (2026-11-28, 하위 작업자 G).
    /// 원작 흐름 (05-던전_입장_흐름.md §1, 영상 k7JwK2qLNXw 0:00~0:06): 시티맵 출구에서 D → 서울 지도 레이더 →
    /// 미션 단추 → 가운데 미션 정보 창 → [시작] → 던전. 출구 D 로 곧바로 던전에 들어가던 예전 대체 동작은 없앰.
    /// 오른쪽 위 '던전 바로가기'(원작엔 없는 테스트용)는 QA 12(2026-11-29 사용자 결정)로 없앰 — 던전 입장은 이 흐름만.
    /// - 지역 단추 → C2S_CityMapMove (서버 GameWorld.MapUi — 마을↔마을이라 페이드)
    /// - [시작] → C2S_MissionStart (서버 GameWorld.Mission — 결과는 S2C_DungeonEnterResult, 던전 입장은 바로 전환)
    /// - 열린 목록 = 원작 서버 값 → 리메이크: 지역 = 조립된 마을 맵, 미션 = 1차 미션 중 시작 맵이 조립된 것 (서버 MissionEntryMap 과 같은 판정)
    /// </summary>
    public sealed partial class TownController
    {
        CityMapWindow _cityMap;
        MapUiMissionInfo _missionInfo;
        ConfirmBox _mapConfirm;
        readonly Dictionary<int, MissionRecordInfo> _missionRecords = new Dictionary<int, MissionRecordInfo>();

        /// <summary>시티맵 · 미션 정보 창 · 그 위 메시지 상자 중 하나라도 열려 있음 (이동 · 단축키 막음)</summary>
        bool MapUiOpen => (_cityMap != null && _cityMap.Visible) || (_missionInfo != null && _missionInfo.Visible)
                          || (_worldMap != null && (_worldMap.Visible || _worldMap.ConfirmOpen))
                          || (_mapConfirm != null && _mapConfirm.Visible);

        WorldMapWindow _worldMap;

        /// <summary>월드맵으로 그 지역에 갈 수 있는지 = 서버와 같은 도착 맵(CityZones.WorldArrival)이 조립된 마을</summary>
        static bool CanFlyTo(int region) =>
            ClientData.Data.Maps.TryGetValue(CityZones.WorldArrival(region), out var m) && m.Kind != MapKind.Dungeon;   // 마을 · 필드 (C7)

        MapUiBossInfo _bossInfo;
        MapUiHpWarn _hpWarn;

        /// <summary>마을 · 던전 공통: 보스 정보 · HP 경고 · 미니맵 연결 (23 문서 §1-1 · §1-2 · §3-1)</summary>
        void InitMapUiCommon()
        {
            if (Hud == null) return;
            var root = Hud.UiRoot;
            _hpWarn = new MapUiHpWarn(root);
            _bossInfo = new MapUiBossInfo(root);
            var mm = Hud.Original?.MinimapView;
            if (mm != null)
            {
                mm.Self = () => _meView != null ? _meView.transform : null;
                mm.FillMarks = FillMinimapMarks;
            }
        }

        /// <summary>
        /// 미니맵 움직이는 표시 (나 빼고, 같은 맵 = 이 맵에 스폰된 개체): 파티원(원작 SPR_PARTY) · 다른 캐릭터 · 살아 있는 몬스터 · 보스
        /// (사용자 요청 12-02 — 보스 = 클라 data monsters.csv boss 열). 죽은 몬스터(Dead)는 바로 빠짐
        /// </summary>
        void FillMinimapMarks(List<MapUiMinimap.Mark> list)
        {
            if (S == null) return;
            foreach (var kv in _others)
            {
                var r = kv.Value;
                if (r == null || r.View == null || !r.gameObject.activeInHierarchy) continue;
                MapUiMinimap.MarkKind kind;
                if (r.Kind == EntityKind.Monster)
                {
                    if (r.Dead) continue;
                    kind = ClientData.Data.Monsters.TryGetValue(r.MonsterId, out var def) && def.Boss ? MapUiMinimap.MarkKind.Boss : MapUiMinimap.MarkKind.Monster;
                }
                else if (r.Kind == EntityKind.Player)
                {
                    if (r.Id == S.CharId) continue;
                    kind = IsPartyMember(r.Id) ? MapUiMinimap.MarkKind.Party : MapUiMinimap.MarkKind.Player;
                }
                else continue;
                list.Add(new MapUiMinimap.Mark { Kind = kind, Pos = r.transform.position, Id = r.Id });
            }
        }

        /// <summary>DamageBatch: 내가 때린 몬스터가 보스면 원작 보스 정보 갱신 (exe 0x485710 — 표시 여부 = 때린 사람이 나)</summary>
        void MapUiBossHit(long targetId)
        {
            if (_bossInfo == null || !_others.TryGetValue(targetId, out var r) || r.Kind != EntityKind.Monster) return;
            if (!ClientData.Data.Monsters.TryGetValue(r.MonsterId, out var def) || !def.Boss) return;
            _bossInfo.OnMyHit(r.MonsterId, r.Name, r.Level, r.Hp, r.MaxHp);
        }

        void InitMapUi()
        {
            InitMapUiCommon();
            if (Hud == null || InDungeon) return;
            var root = Hud.UiRoot;
            _cityMap = new CityMapWindow(root)
            {
                // 조립된 마을 · 필드 (C7) + 지역 대표 레벨 − 5 이상 (피드백 12 — 서버 OnCityMapMove 와 같은 규칙 CityZones.RegionOpen)
                CanGo = id => ClientData.Data.Maps.TryGetValue(id, out var m) && m.Kind != MapKind.Dungeon
                              && (CityZones.FieldOfMap(id) is not { } f || CityZones.RegionOpen(ClientData.Data, f, S != null ? S.Level : 1)),
                // 비행장: 지금 지역이 아닌 곳 중 도착 맵이 조립된 지역이 있을 때만 보임 (지금은 빼마 210 · 섬 700 미조립 → 숨김)
                CanFly = () => { for (int r = 1; r <= 3; r++) if (r != CityZones.WorldOf(_mapId) && CanFlyTo(r)) return true; return false; },
                Cleared = id => _missionRecords.TryGetValue(id, out var r) && r.Cleared,
                OnMove = MoveByCityMap,
                OnAirport = () => _worldMap?.Open(_mapId),
                OnMissionPick = m => _missionInfo?.Open(m, _missionRecords.TryGetValue(m.Id, out var r) ? r : null),
                IsLocked = m => !GhostX.Shared.Rules.MissionRules.Open(m, S != null ? S.Level : 1, q => GhostX.Client.Quest.QuestLog.Of(S).IsDone(q)),
                LockGuide = MissionLockGuide,
                OpenGuide = MissionOpenGuide,   // #22 열린 미션 권장 레벨
                FieldGuide = FieldLevelGuide,   // #41 지역 단추 몬스터 레벨 범위
            };
            _missionInfo = new MapUiMissionInfo(root)
            {
                Viewer = () => S,   // 아이템 칸 설명창 (피드백 18 후속)
                OnStart = StartMission,
                CanBoss = MissionBossVisible, OnBoss = StartMissionBoss,   // [BOSS] 클리어한 미션 보스 방 바로 (TownController.MissionBoss.cs, 12-03)
                OnRanking = id =>
                {
                    Debug.LogWarning($"[GhostX] 미션 {id} 랭킹보기: 랭킹 창(mission_ranking.xml)은 MISSION 작업 몫이라 아직 없음");
                    _mapConfirm?.Ask("미션 랭킹 창은 아직 없습니다.", null, null, okOnly: true);
                },
            };
            _worldMap = new WorldMapWindow(root)
            {
                CanFlyTo = CanFlyTo,
                OnFly = region =>
                {
                    Debug.Log($"[GhostX] 월드맵 이동 요청 → {CityZones.WorldName(region)} (항공 요금 {CityZones.FlightFare}원)");
                    _pump.Send(new C2S_WorldMapMove { Region = region });
                },
            };
            _mapConfirm = new ConfirmBox(root);   // 시티맵 · 미션 창 · 월드맵보다 위 (나중에 만든 층이 위)
            if (_me != null)
            {
                var prev = _me.InputBlocked;   // 전체 화면 창이 열려 있는 동안 이동 · 점프 막기
                _me.InputBlocked = () => MapUiOpen || (prev != null && prev());
            }
        }

        /// <summary>시티맵 출구(코드 4000+)에서 D</summary>
        void OpenCityMap()
        {
            if (_cityMap == null) { Debug.LogError("[GhostX] 시티맵 창이 없음 (InitMapUi 안 됨) → 열지 못함"); return; }
            var d = ClientData.Data;
            int phase = GhostX.Client.Quest.QuestLog.Of(S).ContentPhase;   // 서버 운영값 content.phase (S2C_QuestList — QUEST, 기본 1)
            // 2026-11-30 사용자 결정: 잠긴 미션(MissionRules.Open 아님 — limit 퀘스트 · 레벨)도 막힘으로 보이고 열림 조건 안내 (원작은 열린 것만 보임 → 사용자 지정 개선).
            // 지금 콘텐츠 단계 밖(2차) · 조립 안 된 미션은 그대로 안 보임. [시작] 거절은 서버 OnMissionStart 가 그대로
            var open = d.Missions.Values.Where(m => m.Phase <= phase && MissionEnterable(d, m)).ToList();
            var story = open.Where(m => !m.IsDungeon).OrderBy(m => m.Id).ToList();
            // 영상 순서: 최종훈련코스(Lv 3) 위, 악마의 발톱(Lv 10) 아래 → 권장 레벨 순 (추정 — 원작은 서버가 준 순서)
            var extra = open.Where(m => m.IsDungeon).OrderBy(m => m.Level).ThenBy(m => m.Id).ToList();
            _cityMap.SetMissions(story, extra);
            _cityMap.Open(_mapId);
            _pump.Send(new C2S_MissionRecordsReq());   // 도장 · 미션 창 기록 (서버 GameWorld.Mission → S2C_MissionRecords)
        }

        const string LockRed = "#FF6B6B", LockQuest = "#FADA59", LockPlace = "#6FC8FF";   // 진행창 안내와 같은 장소 색(#6FC8FF)

        static string Esc(string s) => $"<noparse>{s}</noparse>";

        /// <summary>
        /// 잠긴 미션 · 던전 열림 조건 안내 (사용자 결정 2026-11-30, 원작 문구 없음 — 리메이크 문구). 이름은 전부 데이터에서:
        /// 퀘스트 = quests.csv title (히든퀘도 원작 제목 그대로), NPC = npc_names.csv, 맵 = maps.csv · mission_maps.csv(미션 방은 「미션 N 〈미션〉 안 〈방〉」), 미션 = missions.csv title.
        /// 못 찾으면 Error 로그 (QuestNames 도 Error). 전화로 받는 퀘스트(accept_phone)는 「맵에 들어가 delay초 기다리면 NPC 의 전화로 받음」
        /// </summary>
        (string Title, string Body) MissionLockGuide(MissionDef m)
        {
            var d = ClientData.Data;
            var log = GhostX.Client.Quest.QuestLog.Of(S);
            int lv = S != null ? S.Level : 1;
            var lk = GhostX.Shared.Rules.MissionRules.LockOf(d, m, lv, q => log.IsDone(q));
            if (string.IsNullOrEmpty(m.Title)) Debug.LogError($"[GhostX] 시티맵 잠김 안내: 미션 {m.Id} 제목이 missions.csv 에 없음");
            if (lk.MissingQuest > 0) Debug.LogError($"[GhostX] 시티맵 잠김 안내: 미션 {m.Id} 의 열림 퀘스트 사슬에서 퀘스트 {lk.MissingQuest} 이(가) quests.csv 에 없음");
            var sb = new System.Text.StringBuilder();
            sb.Append($"<color={LockRed}>아직 열리지 않았습니다. 열림 조건</color>");
            if (lk.LimitQuest > 0)
            {
                sb.Append($"\n· 퀘스트 완료: <color={LockQuest}>「{Esc(QuestTitle(lk.LimitQuest))}」</color>");
                sb.Append($"\n   {QuestSource(lk.LimitQuest, lv)}");
                if (lk.FirstQuest > 0)
                {
                    int before = lk.QuestsLeft - 1;   // limit 앞에 남은 선행 퀘스트 수
                    sb.Append($"\n· 먼저 할 선행 퀘스트{(before > 1 ? $" (남은 선행 {before}개 중 첫 단계)" : "")}: <color={LockQuest}>「{Esc(QuestTitle(lk.FirstQuest))}」</color>");
                    sb.Append($"\n   {QuestSource(lk.FirstQuest, lv)}");
                }
            }
            if (lk.NeedLevel > 0) sb.Append($"\n· <color={LockRed}>레벨 {lk.NeedLevel} 필요</color> (지금 Lv. {lv})");
            if (!lk.Locked) Debug.LogError($"[GhostX] 시티맵 잠김 안내: 미션 {m.Id} 은(는) 잠기지 않았는데 안내를 요청함 (IsLocked · LockOf 불일치)");
            return (m.IsDungeon ? m.Title : $"MISSION {m.Id}  {m.Title}", sb.ToString());
        }

        /// <summary>
        /// 열린 미션 · 던전 권장 레벨 안내 (이슈 #22 사용자 요청 2026-12-02, 원작에 없음 — 리메이크 문구): 잠김 안내와 같은 창(원작 설명창 틀) · 같은 제목 · 같은 색 체계.
        /// 범위 = missions.csv rec_min ~ rec_max (미션별_적정_레벨.md §1 적정 레벨, 없으면 진입 ~ 진입 + 2). 원작 미션 정보창 「Lv. %d」(진입 레벨)는 그대로
        /// </summary>
        (string Title, string Body) MissionOpenGuide(MissionDef m)
        {
            int lv = S != null ? S.Level : 1;
            if (string.IsNullOrEmpty(m.Title)) Debug.LogError($"[GhostX] 시티맵 권장 레벨 안내: 미션 {m.Id} 제목이 missions.csv 에 없음");
            if (m.RecMin <= 0) Debug.LogError($"[GhostX] 시티맵 권장 레벨 안내: 미션 {m.Id} 의 rec_min 이 없음 (missions.csv — gen_missions.py 다시)");
            return (m.IsDungeon ? m.Title : $"MISSION {m.Id}  {m.Title}", $"권장 레벨 <color={LockQuest}>{m.RecLevelText}</color> (지금 Lv. {lv})");
        }

        /// <summary>
        /// #41 지역 단추 몬스터 레벨 범위 (사용자 요청 2026-12-03, 원작에 없음): 제목 = 지역 이름, 본문 「몬스터 레벨 Lv. 12~14 (지금 Lv. N)」 (같으면 「Lv. 3」).
        /// 범위 = CityZones.RegionLevelRange (spawns × monsters level, 보스 뺌 — 열림 규칙의 대표 레벨과 같은 맵 묶음). 배치가 없으면 Error 로그 · 안내 없음
        /// </summary>
        (string Title, string Body)? FieldLevelGuide(CityZones.Field f)
        {
            var r = CityZones.RegionLevelRange(ClientData.Data, f);
            if (r == null)
            {
                Debug.LogError($"[GhostX] 시티맵 몬스터 레벨 안내: 지역 {f.Name}(맵 {f.MapId}) 맵 묶음에 배치된 일반 몬스터가 없음 (spawns.csv · monsters.csv) → 안내 못 띄움");
                return null;
            }
            int lv = S != null ? S.Level : 1;
            return (f.Name, $"몬스터 레벨 <color={LockQuest}>{CityZones.LevelRangeText(r.Value.Min, r.Value.Max)}</color> (지금 Lv. {lv})");
        }

        static string QuestTitle(int id)
        {
            if (ClientData.Data.Quests.TryGetValue(id, out var q) && !string.IsNullOrEmpty(q.Title)) return q.Title;
            Debug.LogError($"[GhostX] 시티맵 잠김 안내: 퀘스트 {id} 제목이 quests.csv 에 없음 → '퀘스트 {id}' 로 표시");
            return $"퀘스트 {id}";
        }

        /// <summary>받는 곳: NPC = 「〈맵〉의 NPC 에게 받음」, 전화 = 「〈맵〉에 들어가 N초 기다리면 NPC 의 전화로 받음」 (+ 받을 수 있는 레벨이 모자라면 표시)</summary>
        static string QuestSource(int id, int lv)
        {
            if (!ClientData.Data.Quests.TryGetValue(id, out var q)) return "";
            string place = q.ActivateMap > 0 ? $"<color={LockPlace}>{Esc(PlaceName(q.ActivateMap))}</color>" : null;
            if (place == null) Debug.LogError($"[GhostX] 시티맵 잠김 안내: 퀘스트 {id} 의 받는 맵(activate_map)이 없음");
            string npc = q.AcceptNpc > 0 ? $"<color={LockPlace}>{Esc(GhostX.Client.Quest.QuestNames.Npc(q.AcceptNpc))}</color>" : null;
            string s;
            if (q.AcceptPhone)
                s = $"받는 곳: {place ?? "?"}{(q.Delay > 0 ? $"에 들어가 {q.Delay}초 기다리면" : "에 들어가면")} {(npc != null ? npc + "의 " : "")}전화로 받음";
            else
            {
                if (npc == null) Debug.LogError($"[GhostX] 시티맵 잠김 안내: 퀘스트 {id} 는 전화 퀘스트가 아닌데 받는 NPC(accept_npc)가 없음");
                s = $"받는 곳: {place ?? "?"}의 {npc ?? "?"}에게 받음";
            }
            if (q.ReqLevel > lv) s += $" (Lv. {q.ReqLevel} 부터)";
            return s;
        }

        /// <summary>맵 이름: 미션 방이면 「미션 N 〈미션 이름〉 안 〈방 이름〉」(미궁 1000+ 는 「〈던전 이름〉 안 〈방〉」), 아니면 「〈맵 이름〉」</summary>
        static string PlaceName(int mapId)
        {
            var d = ClientData.Data;
            var mi = d.MissionOfMap(mapId);
            if (mi == null) return $"〈{GhostX.Client.Quest.QuestNames.Map(mapId)}〉";
            var room = mi.MapOf(mapId)?.Name;
            if (string.IsNullOrEmpty(room)) room = GhostX.Client.Quest.QuestNames.Map(mapId);   // 없으면 QuestNames 가 Error
            if (string.IsNullOrEmpty(mi.Title)) Debug.LogError($"[GhostX] 시티맵 잠김 안내: 맵 {mapId} 의 미션 {mi.Id} 제목이 missions.csv 에 없음");
            return mi.IsDungeon ? $"〈{mi.Title}〉 안 〈{room}〉" : $"미션 {mi.Id} 〈{mi.Title}〉 안 〈{room}〉";
        }

        /// <summary>서버 MissionEntryMap 과 같은 판정: 시작 맵이 조립됐거나, 미궁이면 안 맵 하나라도 조립됨</summary>
        static bool MissionEnterable(GameData d, MissionDef m) =>
            d.MissionMapAssembled(m.StartMap) || (m.IsDungeon && m.Maps.Any(x => d.MissionMapAssembled(x.MapId)));

        void MoveByCityMap(int mapId)
        {
            Debug.Log($"[GhostX] 시티맵 이동 요청 → 맵 {mapId}");
            _pump.Send(new C2S_CityMapMove { MapId = mapId });
        }

        void StartMission(int missionId)
        {
            if (S.InParty && !S.IsLeader) { _mapConfirm?.Ask("던전 입장은 파티장이 합니다.", null, null, okOnly: true); return; }
            _cityMap?.Close();
            Debug.Log($"[GhostX] 미션 시작 요청 → 미션 {missionId}");
            _pump.Send(new C2S_MissionStart { MissionId = missionId });
        }

        /// <summary>매 프레임 (UpdateItems): ESC 로 위 창부터 닫기</summary>
        void UpdateMapUi()
        {
            float dt = Time.deltaTime;
            _bossInfo?.Tick(dt);
            if (Hud != null) Hud.TopCenterReserve = _bossInfo != null ? _bossInfo.BottomPx : 0f;   // 위 가운데 보스 창 아래로 알림 비킴 (사용자 지정 2026-12-02)
            // HP 경고: 쓰러짐 · 사망 창 · 진화 장면 중엔 안 띄움 (원작 상태 플래그 — 추정)
            _hpWarn?.Tick(S.Hp, S.MaxHp, S.Dead || (Hud != null && Hud.DeathPopupOpen) || _evolveScene != null, dt);
            var mk = Keyboard.current;
            // M = 미니맵 켜고 끄기 (원작 keyinfo M, exe 0x474b32). 입력칸 · 전체 화면 창 중엔 안 받음
            // + Page Down (한국판 도움말 1-2 「미니맵 : M / Page Down」, QA-25)
            if (mk != null && (mk.mKey.wasPressedThisFrame || mk.pageDownKey.wasPressedThisFrame) && !MapUiOpen && (Hud == null || !Hud.IsTyping) && (_inv == null || !_inv.Typing))
                Hud?.Original?.ToggleMinimap();
            if (!MapUiOpen) return;
            if (MissionRankingOpen) return;   // 미션 정보 창에서 연 랭킹 창이 위 — ESC 는 그 창이 받음 (TownController.Mission.cs)
            var kb = Keyboard.current;
            if (kb == null || !kb.escapeKey.wasPressedThisFrame) return;
            if (_mapConfirm != null && _mapConfirm.Visible) _mapConfirm.Close(false);
            else if (_worldMap != null && (_worldMap.Visible || _worldMap.ConfirmOpen)) _worldMap.Escape();
            else if (_missionInfo != null && _missionInfo.Visible) _missionInfo.Close();
            else _cityMap?.Close();
        }

        /// <summary>원작 sysmsg 색 ARGB (S2C_SystemNotice.Color, 예 0xffff0000 빨강 = 「항공 요금이 부족합니다.」 s_01825)</summary>
        static Color MapUiArgb(uint argb) =>
            new Color(((argb >> 16) & 0xff) / 255f, ((argb >> 8) & 0xff) / 255f, (argb & 0xff) / 255f, 1f);

        /// <summary>메시지 보기 — 미션 기록은 다른 창(MISSION)도 쓸 수 있게 소비하지 않음 (false)</summary>
        bool HandleMapUi(object msg)
        {
            if (msg is S2C_MissionRecords recs)
            {
                _missionRecords.Clear();
                foreach (var r in recs.Records) _missionRecords[r.MissionId] = r;
                _cityMap?.RefreshStamps();
                if (_missionInfo != null && _missionInfo.Visible)
                    _missionInfo.Refresh(_missionRecords.TryGetValue(_missionInfo.MissionId, out var cur) ? cur : null);
            }
            return false;
        }
    }
}
