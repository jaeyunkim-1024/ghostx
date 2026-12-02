using System;
using System.Collections.Generic;
using System.Linq;
using GhostX.Shared.Data;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 미션 상세창 「BOSS」 단추 (2026-12-03 사용자 요청 — 원작에 없는 리메이크 개선, 01.Rebuild/03.원작_동작_분석/30-미션_진행.md · 23-원작_UI_창.md §4-1 에 기록).
    /// 이미 클리어한 미션이면 [시작] 옆 [BOSS] 로 그 미션의 보스 방에 바로 들어감 (다시 돌기 진행 — 시작 방 대신 보스 방부터).
    ///  - 보이는 때 · 서버 허용: 클리어한 미션 = 다시 돌기 판정과 같은 데이터(클리어 퀘스트 okquest 완료 — MissionFlowRules.Cleared) **(추천으로 정함)**.
    ///  - 보스 방 = 데이터로 정함(미션별 하드코딩 없음) — 보스가 여럿이면 최종 보스 **(추천으로 정함)**:
    ///    ① 클리어 퀘스트 처치 목표 보스가 조립된 미션 방에 배치돼 있으면(MissionClearRules OkQuestBoss) 그 보스가 있는 방 — 그 보스 처치 = 클리어(다시 돌기 규칙 그대로).
    ///       그런 방이 여럿이면 mission_maps seq 가 가장 뒤인 방.
    ///    ② 아니면(클리어 퀘스트 목표에 보스가 없는 미션 · 2차 미조립) 조립된 미션 방 중 보스가 배치된 seq 가 가장 뒤인 방.
    ///    ③ 보스 배치가 하나도 없으면 없음 → 단추 숨김 · 서버 거절 + Error 로그.
    ///  - 점수 · 퍼펙트 · High Score · 랭킹은 기록하지 않음(정상 진행이 아님 — 랭킹 공정성, **추천으로 정함**). 보스 드랍 · 클리어 처리 · 능력치 제한(#16)은 다시 돌기와 같음.
    /// </summary>
    public static class MissionBossEntryRules
    {
        /// <summary>정한 보스 방</summary>
        public sealed class BossRoom
        {
            public int MapId;
            /// <summary>그 방에 배치된 보스 (리메이크 몬스터 id, 배치 순)</summary>
            public List<int> Bosses = new List<int>();
            /// <summary>정한 근거 (로그 · 표용 한글)</summary>
            public string Basis = "";
        }

        /// <summary>이 캐릭터가 이 미션을 클리어했는지 — MissionFlowRules.Cleared 와 같은 판정(클리어 퀘스트 완료), 클라 QuestLog 용</summary>
        public static bool Cleared(MissionDef m, Func<int, bool> isDone) => m.OkQuest != 0 && isDone(m.OkQuest);

        /// <summary>방 하나에 배치된 보스 (spawns.csv, 배치 순 · 중복 없음)</summary>
        public static List<int> BossesIn(GameData d, int mapId)
        {
            var list = new List<int>();
            if (!d.Maps.TryGetValue(mapId, out var map)) return list;
            foreach (var s in map.Spawns)
                if (d.Monsters.TryGetValue(s.MonsterId, out var md) && md.Boss && !list.Contains(md.Id)) list.Add(md.Id);
            return list;
        }

        /// <summary>미션의 보스 방 (null = 정할 수 없음, why = 한글 사유). 규칙은 클래스 설명</summary>
        public static BossRoom? Find(GameData d, MissionDef m, out string why)
        {
            why = "";
            var rooms = m.Maps.Where(x => d.MissionMapAssembled(x.MapId)).OrderBy(x => x.Seq).ToList();
            if (rooms.Count == 0) { why = "조립된 미션 방이 없음"; return null; }
            if (MissionClearRules.ModeOf(d, m) == MissionBossClearMode.OkQuestBoss)
            {
                var ok = d.Quests[m.OkQuest];
                bool OkBoss(int id) => ok.Objectives.Any(o => (o.Type == 1 || o.Type == 11) && QuestRules.MonsterMatches(ok, o.Code, d.Monsters[id]));
                var hit = rooms.LastOrDefault(r => BossesIn(d, r.MapId).Any(OkBoss));
                if (hit != null)
                    return new BossRoom
                    {
                        MapId = hit.MapId, Bosses = BossesIn(d, hit.MapId),
                        Basis = $"클리어 퀘스트 {ok.Id} 처치 목표 보스({string.Join(", ", BossesIn(d, hit.MapId).Where(OkBoss).Select(id => d.Monsters[id].Name))})",
                    };
            }
            var last = rooms.LastOrDefault(r => BossesIn(d, r.MapId).Count > 0);
            if (last == null) { why = "조립된 미션 방에 배치된 보스가 없음 (spawns.csv · monsters.csv boss)"; return null; }
            return new BossRoom
            {
                MapId = last.MapId, Bosses = BossesIn(d, last.MapId),
                Basis = $"보스가 배치된 마지막 방 (클리어 퀘스트 처치 목표에 조립된 방의 보스 없음 — {string.Join(", ", BossesIn(d, last.MapId).Select(id => d.Monsters[id].Name))})",
            };
        }

        /// <summary>
        /// 보스 방 입장 자리: 보통 진행에서 그 방에 들어올 때 서는 문(MoveInMission 과 같은 규칙 — 그 방에서 앞 방으로 돌아가는 출구 사각형 가운데)과 같게.
        /// 앞 방 = 출구로 보스 방에 닿는 같은 미션 방. 문이 여럿이면 보스 배치에서 가장 먼 문, 문이 없으면(퀘스트 흐름 이동으로만 들어오는 막다른 방) maps.csv 입장 위치.
        /// Via = 그 문이 이어진 앞 방 (0 = maps.csv 입장 위치)
        /// </summary>
        public static (float X, float Z, int Via) Arrival(GameData d, MissionDef m, int bossMap, WalkArea? area)
        {
            var map = d.Maps[bossMap];
            var here = m.MapOf(bossMap);
            var bosses = BossesIn(d, bossMap);
            var bossSpots = map.Spawns.Where(s => bosses.Contains(s.MonsterId)).ToList();
            float best = -1f, bx = map.SpawnX, bz = map.SpawnZ;
            int via = 0;
            if (here != null && area != null)
                foreach (var kv in here.Exits.OrderBy(k => k.Key))
                {
                    var prev = m.MapOf(kv.Value);
                    if (prev == null || !prev.Exits.ContainsValue(bossMap) || !d.MissionMapAssembled(kv.Value)) continue;
                    var r = area.Rects.FirstOrDefault(q => q.Code != 0 && q.Code % 1000 == kv.Key);
                    if (r == null) continue;
                    float x = (r.X0 + r.X1) * 0.5f, z = (r.Z0 + r.Z1) * 0.5f;
                    float dist = bossSpots.Count == 0 ? 0f : bossSpots.Min(s => (x - s.X) * (x - s.X) + (z - s.Z) * (z - s.Z));
                    if (dist > best) { best = dist; bx = x; bz = z; via = kv.Value; }
                }
            return (bx, bz, via);
        }

        /// <summary>미션 상세창 [BOSS] 단추가 보이는지: 지금 콘텐츠 단계 안 · 클리어함 · 보스 방을 정할 수 있음 (서버 OnMissionStart Boss 판정과 같음)</summary>
        public static bool ButtonVisible(GameData d, MissionDef m, int phase, Func<int, bool> isDone) =>
            m.Phase <= phase && Cleared(m, isDone) && Find(d, m, out _) != null;
    }
}
