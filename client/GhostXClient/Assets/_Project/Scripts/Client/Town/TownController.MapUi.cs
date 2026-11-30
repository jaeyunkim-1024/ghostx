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
                mm.Party = PartyMinimapPositions;
            }
        }

        /// <summary>같은 맵에 보이는 파티원 위치 (나 빼고) — 미니맵 SPR_PARTY</summary>
        IEnumerable<Vector3> PartyMinimapPositions()
        {
            if (S == null || !S.InParty) yield break;
            foreach (var m in S.Party.Members)
                if (m.CharId != S.CharId && _others.TryGetValue(m.CharId, out var r) && r != null && r.View != null)
                    yield return r.View.transform.position;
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
            };
            _missionInfo = new MapUiMissionInfo(root)
            {
                Viewer = () => S,   // 아이템 칸 설명창 (피드백 18 후속)
                OnStart = StartMission,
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
            // 2026-11-30: 선행 퀘스트 완료 + 레벨 조건이 맞는 것만 (MissionRules.Open — 서버 OnMissionStart 와 같은 규칙, 원작도 열린 것만 보임)
            var log = GhostX.Client.Quest.QuestLog.Of(S);
            int lv = S != null ? S.Level : 1;
            var open = d.Missions.Values.Where(m => m.Phase <= phase && MissionEnterable(d, m) && GhostX.Shared.Rules.MissionRules.Open(m, lv, q => log.IsDone(q))).ToList();
            var story = open.Where(m => !m.IsDungeon).OrderBy(m => m.Id).ToList();
            // 영상 순서: 최종훈련코스(Lv 3) 위, 악마의 발톱(Lv 10) 아래 → 권장 레벨 순 (추정 — 원작은 서버가 준 순서)
            var extra = open.Where(m => m.IsDungeon).OrderBy(m => m.Level).ThenBy(m => m.Id).ToList();
            _cityMap.SetMissions(story, extra);
            _cityMap.Open(_mapId);
            _pump.Send(new C2S_MissionRecordsReq());   // 도장 · 미션 창 기록 (서버 GameWorld.Mission → S2C_MissionRecords)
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
