using System.Collections.Generic;
using GhostX.Shared.Data;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 원작 「닫힌 문」 출구 (피드백 #27 2026-12-01 — 「지하수로 → 지하주차장 가면 탈출이 안 돼요」). 근거 01.Rebuild/03.원작_동작_분석/04-포털_맵_표지.md §7.
    /// 원작(확인 — 중국판 hmzy.exe):
    ///   · list_minimap_cfg route 를 읽을 때(0x6d1c80) flag ≠ 0 이면 route 의 「열림」 바이트(+0x68) = 1 + 출구 표지 map_mark · 이름 글자를 만듦(0x6d217c~0x6d2490 → 0x6cccd0).
    ///     flag 0 이면 닫힌 채로 표지도 없음.
    ///   · 출구 사각형에 들어설 때 안내 「D 들어간다 / 나간다」는 그 event 의 route 가 열려 있을 때만 뜸(0x5592dc → 0x4857b0 → 0x6ced10: event 같고 +0x68 ≠ 0).
    ///     D 는 안내가 뜬 때만 출구 이동 패킷(0x3e9)을 보냄(0x475107~0x475147) → 닫힌 문에서는 안내도 이동도 없음.
    ///   · 닫힌 문을 여는 것은 서버 패킷(0x585110: 도착 맵 · 상태, 상태 1 = 열림 → 0x492030 → 0x6d1280 표지 켬/끔)과 튜토리얼 스크립트(11~14 X파크, 0x573caa 등).
    ///     서버가 언제 여는지는 서버 자료라 클라에 없음.
    /// 133 지하수로3 사다리 위 문 → 157 주차장 B3 = flag 0 (한국판 · 중국판 cfg 같음). 여는 조건 근거(원작 콘텐츠):
    ///   퀘스트 125 「살금살금 두근두근」(Lv16, 기지 121 NPC 12) 대사 「고스트 코퍼레이션은 지하수로를 통해서 갈 수 있습니다. 그러면 그곳의 주차장에 도착」,
    ///   목표 = 157 조사 지점 69(-62.4, 6.32, -26.9 — 주차장 B3 높은 단), 완료 대사 「복귀시킬 방법이 없어 … GC로비로 가시면 출입카드를 이용해 밖으로」.
    ///   → 「도착 맵이 목표인 퀘스트 진행 중」일 때 열림 (리메이크 FIN-A 퀘스트 맵 출입과 같은 판정 — 퀘스트 125 · 126 · 129 · 130 등).
    ///   여는 조건 자체는 원작 서버 값이 없어 **추정**(퀘스트 대사 · 목표 근거). Lv9 처럼 그 퀘스트가 없으면 원작처럼 표지 · 안내 · 이동 모두 없음.
    /// 나머지 flag 0 출구(120 → 1008 창고 · 121 → 119/1001 · 145 → 148 · 160 → 164 · 181 → 182~189 수련의 방 · 220 → 223 · 224 → 241 · 226 → 227 · 231 → 1018 ·
    /// 212 → 236 · 700 → 701 · 703/704 → 705/706)는 여는 조건 근거를 아직 확인 안 함 → 이 표에 없음 = 예전처럼 열림(04 문서 §7 결정 필요 목록).
    /// 서버(GameWorld.OnUseExit) · 클라(TownController.Exits 안내 · PortalMarkers 표지)가 같은 이 규칙을 씀.
    /// </summary>
    public static class RouteGateRules
    {
        /// <summary>여는 조건이 「도착 맵이 목표인 퀘스트 진행 중」으로 확인된 원작 닫힌 문 (출발 맵, 도착 맵) — 원작 route flag 0</summary>
        static readonly (int From, int To)[] QuestGates = { (133, 157) };

        /// <summary>출발 맵 → 도착 맵 출구가 퀘스트로 여는 닫힌 문인지</summary>
        public static bool IsQuestGate(int fromMap, int toMap)
        {
            foreach (var g in QuestGates) if (g.From == fromMap && g.To == toMap) return true;
            return false;
        }

        /// <summary>
        /// 그 출구가 지금 열려 있는지: 닫힌 문이 아니면 늘 열림, 닫힌 문이면 진행 중(상태 Progress, 달성 전) 퀘스트 중 도착 맵이 목표인 것이 있을 때만.
        /// progressQuests = 진행 중 퀘스트 번호들 (서버 p.Quests · 클라 QuestLog 의 State == Progress)
        /// </summary>
        public static bool Open(GameData d, int fromMap, int toMap, IEnumerable<int> progressQuests)
        {
            if (!IsQuestGate(fromMap, toMap)) return true;
            foreach (var id in progressQuests)
                if (d.Quests.TryGetValue(id, out var q) && QuestTargetsMap(d, q, toMap)) return true;
            return false;
        }

        /// <summary>
        /// 퀘스트 목표 맵 판정 (서버 GameWorld.QuestNeedsMap 과 공용): 처치 · 드롭(1 · 2 · 11) 목표 몬스터가 그 맵 spawns(원작 배치)에 있음 ·
        /// 지정 맵(6) = 그 맵 · 조사(4) 지점(quest_trigger_points.csv, 원작 list_maptriggerlist)이 그 맵
        /// </summary>
        public static bool QuestTargetsMap(GameData d, QuestDef q, int mapId)
        {
            foreach (var o in q.Objectives)
            {
                if (o.Type == 6 && o.Code == mapId) return true;
                if (o.Type == 4)
                {
                    foreach (var t in q.TriggerPoints)
                        if (t.Code == o.Code && t.MapId == mapId) return true;
                    continue;
                }
                if (o.Type != 1 && o.Type != 2 && o.Type != 11) continue;
                foreach (var s in d.Spawns)
                    if (s.MapId == mapId && d.Monsters.TryGetValue(s.MonsterId, out var md) && QuestRules.MonsterMatches(q, o.Code, md)) return true;
            }
            return false;
        }
    }
}
