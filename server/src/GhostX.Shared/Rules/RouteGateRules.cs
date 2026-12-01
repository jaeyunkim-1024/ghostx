using System.Collections.Generic;
using GhostX.Shared.Data;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 원작 「닫힌 문」 출구 (피드백 #27 2026-12-01 — 「지하수로 → 지하주차장 가면 탈출이 안 돼요」, 같은 날 사용자 결정: 나머지 flag 0 출구에도 같은 규칙).
    /// 근거 01.Rebuild/03.원작_동작_분석/04-포털_맵_표지.md §7.
    /// 원작(확인 — 중국판 hmzy.exe):
    ///   · list_minimap_cfg route 를 읽을 때(0x6d1c80) flag ≠ 0 이면 route 의 「열림」 바이트(+0x68) = 1 + 출구 표지 map_mark · 이름 글자를 만듦(0x6d217c~0x6d2490 → 0x6cccd0).
    ///     flag 0 이면 닫힌 채로 표지도 없음.
    ///   · 출구 사각형에 들어설 때 안내 「D 들어간다 / 나간다」는 그 event 의 route 가 열려 있을 때만 뜸(0x5592dc → 0x4857b0 → 0x6ced10: event 같고 +0x68 ≠ 0).
    ///     D 는 안내가 뜬 때만 출구 이동 패킷(0x3e9)을 보냄(0x475107~0x475147) → 닫힌 문에서는 안내도 이동도 없음.
    ///   · 닫힌 문을 여는 것은 서버 패킷(0x585110: 도착 맵 · 상태, 상태 1 = 열림 → 0x492030 → 0x6d1280 표지 켬/끔)과 튜토리얼 스크립트(11~14 X파크, 0x573caa 등).
    ///     서버가 언제 여는지는 서버 자료라 클라에 없음.
    /// 리메이크 여는 조건(**추정** — 원작 서버 값 없음. 133 → 157 퀘스트 125 대사 · 목표 근거, 04 문서 §7-2 · §7-4):
    ///   ① 진행 중(달성 전) 퀘스트 중 「문 너머 구역」(도착 맵 + 그 문을 지나야만 갈 수 있는 맵) 의 맵이 목표인 것이 있음 (QuestTargetsMap).
    ///      도착 맵만 보면 그 너머 맵 목표 퀘스트(165 · 149 · 222 · 228 · 231 · 238 등 40여 개)가 막혀서 구역으로 봄 (원작 퀘스트가 그 맵을 요구하니 원작 서버도 열었을 것).
    ///   ② 휴대폰 퀘스트 중 받는 맵(activate_map)이 문 너머 구역이고 지금 받을 수 있는데(CanAccept · 콘텐츠 단계) 아직 전화가 안 온 것이 있음
    ///      — 원작 퀘스트 645 · 694 · 1103 · 1163 등은 그 맵에 들어가야 전화가 옴(22 §4-3).
    ///      NPC 퀘스트도 같음(12-01 비밀사당): 수락 NPC 자리가 문 너머 구역이고 지금 받을 수 있는 것 (메라 31 @236 — 782 · 1126 · 1157 · 1210 · 1215 는 메라가 236 안에서 줌).
    ///   ③ (12-01 사용자 결정 비밀사당) 진행 중 · 달성(보고 전) 퀘스트 중 대화 목표 NPC(type 3 code) 또는 보고 NPC 자리가 문 너머 구역인 것
    ///      — 773 「데이즈를 조사하라!」 · 1115 「잠 못 드는 밤」 = 「비밀 사당의 메라에게 간다」(QuestMeetsNpcIn). 휴대폰 · 자동 보고는 NPC 자리 안 봄.
    /// 입장권 문(TicketGates, 2026-12-01 사용자 결정 「요천교 = 유료 입장이니까 BP 를 써서 들어갈 수 있게」): 700 요계섬입구 → 701 요천교 —
    ///   원작은 퀘스트가 아니라 NPC 비샤포(16) [입장] 「차원의 문을 여는 데는 많은 자원이 들지」로 엶(유료, 쓰러지면 섬 밖 700 으로 튕겨 다시 열어야 함 — 비샤포 [대화] 대사).
    ///   리메이크 = [입장] → BP(운영값 yocheon.entry.bp) 를 내면 서버가 그 캐릭터에게 이 문을 열어 줌(tickets). 섬 안에서 쓰러져 후송되면 다시 닫힘. 04 문서 §7-5.
    /// 표에 없는 flag 0 출구 = 예전처럼 열림 —
    /// 181 → 189 · 703 → 705/706 · 704 → 705 (도착 맵 미조립 · 목표 퀘스트 없음) — 04 문서 §7-4 「근거 없음 — 사용자 확인 필요」.
    /// 서버(GameWorld.OnUseExit) · 클라(TownController.Exits 안내 · PortalMarkers 표지)가 같은 이 규칙을 씀.
    /// </summary>
    public static class RouteGateRules
    {
        /// <summary>퀘스트로 여는 원작 닫힌 문 하나 (원작 route flag 0)</summary>
        public sealed class Gate
        {
            public readonly int From, To;
            /// <summary>문 너머 구역 = 도착 맵 + 이 문을 지나야만 갈 수 있는 조립된 마을 · 필드 (출구 · 시티맵 · 월드맵 그래프로 확인 — Shared 테스트 Feedback27RouteGateTests 가 지킴)</summary>
            public readonly int[] Region;
            public Gate(int from, int to, params int[] beyond)
            {
                From = from; To = to;
                Region = new int[beyond.Length + 1];
                Region[0] = to;
                for (int i = 0; i < beyond.Length; i++) Region[i + 1] = beyond[i];
            }
        }

        /// <summary>퀘스트로 여는 원작 닫힌 문 (한국판 · 중국판 list_minimap_cfg 같음 — 121 → 1001 만 중국판 event 2, 한국판 event 1 우선)</summary>
        public static readonly IReadOnlyList<Gate> QuestGates = new[]
        {
            new Gate(120, 1008),                         // 쇼핑타운 → 창고 (퀘스트 82, 출구 없는 맵 FIN-A 와 같이)
            new Gate(121, 119),                          // 기지 → 코어칩 저장고 (퀘스트 169)
            new Gate(121, 1001),                         // 기지 → 코어칩 저장고 다른 판 (퀘스트 108, 같은 출구 route 둘 — FIN-A)
            new Gate(133, 157),                          // 지하수로3 → 주차장 B3 (퀘스트 125 · 126 · 129 · 130 · 151, 피드백 #27)
            new Gate(145, 148, 149),                 // 마천루 거리2 → 빌딩1 (+ 빌딩2)
            new Gate(160, 164, 165),                     // 알섬 → 알섬공원1 (+ 공원2)
            new Gate(181, 182), new Gate(181, 183), new Gate(181, 184), new Gate(181, 185),   // 수련의 방 Lv32~50 (퀘스트 1001~1007 방마다 하나)
            new Gate(181, 186), new Gate(181, 187), new Gate(181, 188),
            new Gate(212, 236),                          // 내부 회랑 → 비밀사당 (12-01 사용자 결정 — 773 · 1115 메라에게 간다, 메라 31 퀘스트 수락 · 보고 ②③)
            new Gate(220, 223, 222, 224, 238, 239, 241), // 빼마 거리2 → 회관 위1 (+ 회관 위2 · 빼마 거리3 · 비밀통로1~3)
            new Gate(224, 241, 238, 239),                // 회관 위2 → 비밀통로1 (+ 2 · 3)
            new Gate(226, 227, 228, 231, 1018),          // 남겔고성1 → 성벽 동측1 (+ 동측2 · 남겔고성2 · 3)
            new Gate(231, 1018),                         // 남겔고성2 → 남겔고성3 (퀘스트 1131, 출구 없는 맵 FIN-A 와 같이)
        };

        /// <summary>
        /// NPC [입장](원작 머리말 [입장] → npc_dialogs kind enter) 에서 값을 내고 여는 원작 닫힌 문 (2026-12-01 사용자 결정 — 요천교 BP 입장).
        /// 비용 = 서버 운영값(RuntimeSettings — 요천교 yocheon.entry.bp), 클라는 서버에 물어 확인 창에 보여 줌
        /// </summary>
        public sealed class TicketGate
        {
            public readonly int From, To, Npc;
            /// <summary>문 너머 구역 = 도착 맵 + 이 문을 지나야만 갈 수 있는 조립된 맵 (이 안에서 쓰러져 후송되면 From 맵으로 튕기고 문이 다시 닫힘)</summary>
            public readonly int[] Region;
            public TicketGate(int from, int to, int npc, params int[] beyond)
            {
                From = from; To = to; Npc = npc;
                Region = new int[beyond.Length + 1];
                Region[0] = to;
                for (int i = 0; i < beyond.Length; i++) Region[i + 1] = beyond[i];
            }
        }

        /// <summary>
        /// 입장권 문. 700 요계섬입구 → 701 요천교 (+ 702 침식동굴 · 703 푸른낫의동굴 · 704 초열의동굴) — NPC 16 비샤포 [입장] (한국판 interface/16.xml dlg_1 「차원의 문을 여는 데는 많은 자원이 들지」,
        /// 한국판 list_minimap_cfg route map 700 tomap 701 flag 0 — 한국판에만 있음, 중국판 cfg · 문자열표에 [입장] 없음)
        /// </summary>
        public static readonly IReadOnlyList<TicketGate> TicketGates = new[]
        {
            new TicketGate(700, 701, 16, 702, 703, 704),
        };

        static Gate? Find(int fromMap, int toMap)
        {
            foreach (var g in QuestGates) if (g.From == fromMap && g.To == toMap) return g;
            return null;
        }

        /// <summary>출발 맵 → 도착 맵 출구가 입장권 문인지 (아니면 null)</summary>
        public static TicketGate? FindTicket(int fromMap, int toMap)
        {
            foreach (var g in TicketGates) if (g.From == fromMap && g.To == toMap) return g;
            return null;
        }

        /// <summary>그 NPC 의 [입장] 이 여는 입장권 문 (없으면 null)</summary>
        public static TicketGate? TicketOfNpc(int npcId)
        {
            foreach (var g in TicketGates) if (g.Npc == npcId) return g;
            return null;
        }

        /// <summary>그 맵이 입장권 문 너머 구역이면 그 문 (요계섬 701~704 — 쓰러져 후송되면 문 앞 맵으로, 문 다시 닫힘)</summary>
        public static TicketGate? TicketRegionOf(int mapId)
        {
            foreach (var g in TicketGates)
                foreach (var m in g.Region) if (m == mapId) return g;
            return null;
        }

        /// <summary>출발 맵 → 도착 맵 출구가 퀘스트로 여는 닫힌 문인지</summary>
        public static bool IsQuestGate(int fromMap, int toMap) => Find(fromMap, toMap) != null;

        /// <summary>출발 맵 → 도착 맵 출구가 입장권 문인지</summary>
        public static bool IsTicketGate(int fromMap, int toMap) => FindTicket(fromMap, toMap) != null;

        /// <summary>원작 닫힌 문(퀘스트 문 · 입장권 문) 인지 — 표지 · 안내를 열림 판정에 맡길 출구</summary>
        public static bool IsClosedGate(int fromMap, int toMap) => IsQuestGate(fromMap, toMap) || IsTicketGate(fromMap, toMap);

        /// <summary>문 너머 구역 (닫힌 문이 아니면 빈 배열)</summary>
        public static int[] Region(int fromMap, int toMap) => Find(fromMap, toMap)?.Region ?? FindTicket(fromMap, toMap)?.Region ?? new int[0];

        /// <summary>
        /// 그 출구가 지금 열려 있는지: 닫힌 문이 아니면 늘 열림.
        /// 입장권 문이면 tickets(그 캐릭터가 값을 내고 연 문의 도착 맵 — 서버 GameWorld.GateTicket · 클라 SessionState.GateTickets)에 도착 맵이 있을 때만 (퀘스트로는 안 열림 — 원작 유료 입장).
        /// 퀘스트 문이면 ① 진행 중(상태 Progress, 달성 전) 퀘스트 중 문 너머 구역 맵이 목표인 것,
        /// 또는 ② (book 을 넘기면) 받는 자리(휴대폰 = activate_map, NPC = 수락 NPC 자리)가 문 너머 구역인 퀘스트 중 지금 받을 수 있는 것(휴대폰은 아직 전화가 안 온 것)이 있을 때,
        /// 또는 ③ 진행 중 · 달성(보고 전, readyQuests) 퀘스트 중 대화 목표 NPC · 보고 NPC 자리가 문 너머 구역인 것이 있을 때.
        /// progressQuests = 진행 중 퀘스트 번호들 (서버 p.Quests · 클라 QuestLog 의 State == Progress), readyQuests = State == Ready (달성 · 보고 전),
        /// offered = 전화가 이미 온 퀘스트 (서버 QuestBook.Offered · 클라 QuestLog.Offered)
        /// </summary>
        public static bool Open(GameData d, int fromMap, int toMap, IEnumerable<int> progressQuests,
                                QuestRules.IQuestBook? book = null, int level = 0, ICollection<int>? offered = null, int contentPhase = 1,
                                IEnumerable<int>? readyQuests = null, ICollection<int>? tickets = null)
        {
            if (IsTicketGate(fromMap, toMap)) return tickets != null && tickets.Contains(toMap);
            var g = Find(fromMap, toMap);
            if (g == null) return true;
            foreach (var id in progressQuests)
                if (d.Quests.TryGetValue(id, out var q) && (TargetsRegion(d, q, g) || MeetsNpcInRegion(d, q, g, true))) return true;
            if (readyQuests != null)
                foreach (var id in readyQuests)
                    if (d.Quests.TryGetValue(id, out var q) && MeetsNpcInRegion(d, q, g, false)) return true;
            if (book == null) return false;
            foreach (var q in d.Quests.Values)
            {
                if (q.Phase > contentPhase || !InRegion(g, AcceptPlace(d, q))) continue;
                if (q.AcceptPhone && offered != null && offered.Contains(q.Id)) continue;
                if (QuestRules.CanAccept(d, q, level, book) == QuestAcceptResult.Ok) return true;
            }
            return false;
        }

        /// <summary>퀘스트를 받는 맵: 휴대폰 = activate_map(그 맵에 들어가야 전화가 옴), NPC = 수락 NPC 자리 (npcs.csv — 원작 list_mapnpclist). 모르면 0</summary>
        public static int AcceptPlace(GameData d, QuestDef q) =>
            q.AcceptPhone ? q.ActivateMap : q.AcceptNpc > 0 && d.Npcs.TryGetValue(q.AcceptNpc, out var n) ? n.MapId : 0;

        static bool InRegion(Gate g, int mapId)
        {
            foreach (var m in g.Region) if (m == mapId) return true;
            return false;
        }

        static bool TargetsRegion(GameData d, QuestDef q, Gate g)
        {
            foreach (var m in g.Region) if (QuestTargetsMap(d, q, m)) return true;
            return false;
        }

        static bool MeetsNpcInRegion(GameData d, QuestDef q, Gate g, bool talkObjectives)
        {
            foreach (var m in g.Region) if (QuestMeetsNpcIn(d, q, m, talkObjectives)) return true;
            return false;
        }

        /// <summary>
        /// 그 맵에서 만나야 하는 NPC 가 있는 퀘스트인지 (12-01 비밀사당): 대화 목표(type 3, code = NPC — talkObjectives 일 때) · 보고 NPC(휴대폰 · 자동 보고 제외)의 자리(npcs.csv)가 그 맵
        /// </summary>
        public static bool QuestMeetsNpcIn(GameData d, QuestDef q, int mapId, bool talkObjectives = true)
        {
            if (talkObjectives)
                foreach (var o in q.Objectives)
                    if (o.Type == 3 && NpcMap(d, o.Code) == mapId) return true;
            return !q.FinishPhone && !q.FinishAuto && q.FinishNpc > 0 && NpcMap(d, q.FinishNpc) == mapId;
        }

        static int NpcMap(GameData d, int npcId) => d.Npcs.TryGetValue(npcId, out var n) ? n.MapId : 0;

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
