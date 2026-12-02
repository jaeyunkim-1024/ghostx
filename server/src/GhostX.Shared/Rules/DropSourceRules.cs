using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using GhostX.Shared.Data;

namespace GhostX.Shared.Rules
{
    /// <summary>아이템을 떨어뜨리는 몬스터 하나 (같은 이름 · 레벨 번호들은 한 줄로 묶음)</summary>
    public sealed class DropSource
    {
        /// <summary>묶음 안 가장 작은 몬스터 번호</summary>
        public int MonsterId { get; set; }
        public string Name { get; set; } = "";
        public int Level { get; set; }
        /// <summary>나오는 곳 표기 (맵 = '맵 이름', 본편 미션 맵 = 미션N '미션 이름', 미궁 = '미궁 이름') — 중복 없이 맵 번호 순</summary>
        public List<string> Places { get; } = new List<string>();
    }

    /// <summary>
    /// GitHub #31 (12-02 사용자): 아이템 → 떨어뜨리는 몬스터 → 나오는 맵 역조회. 아이템 설명창 · 요괴병기 생성 재료 설명에 「얻는 곳」으로 보임.
    /// 근거 = data/drops.csv(그룹 chance &gt; 0 · weight &gt; 0) + spawns.csv(배치 있는 몬스터만). 드롭률 숫자는 운영값으로 바뀌므로 돌려주지 않음.
    /// 콘텐츠 단계(content.phase) 밖 = 아이템 phase · 몬스터 phase · 미션 phase 가 단계보다 크면 뺌 (서버 드롭 굴림 GameWorld.Items.cs · 미션 입장 GameWorld.Mission.cs 와 같은 규칙).
    /// 예: 앨리오의 나무조각(170032017) = 징벌의 앨리오 Lv13 · 미션5 '루나 구출작전' (강남 일반 '앨리오'(26)는 안 떨어뜨림).
    /// </summary>
    public static class DropSourceRules
    {
        /// <summary>아이템 → (몬스터 번호들). GameData 마다 한 번 만듦</summary>
        static readonly ConditionalWeakTable<GameData, Dictionary<int, List<int>>> s_byItem = new ConditionalWeakTable<GameData, Dictionary<int, List<int>>>();

        static Dictionary<int, List<int>> Index(GameData d) => s_byItem.GetValue(d, data =>
        {
            var idx = new Dictionary<int, List<int>>();
            foreach (var m in data.Monsters.Values.OrderBy(x => x.Id))
                foreach (var g in m.Drops)
                {
                    if (g.Chance <= 0f) continue;
                    foreach (var e in g.Entries)
                    {
                        if (e.Weight <= 0) continue;
                        if (!idx.TryGetValue(e.ItemId, out var list)) idx[e.ItemId] = list = new List<int>();
                        if (!list.Contains(m.Id)) list.Add(m.Id);
                    }
                }
            return idx;
        });

        /// <summary>맵 번호 → 표기. 미션 단계 밖 미션 맵 · maps.csv 에 없는 맵 = null (뺌)</summary>
        public static string? PlaceLabel(GameData d, int mapId, int contentPhase)
        {
            if (!d.Maps.TryGetValue(mapId, out var map)) return null;
            var mi = d.MissionOfMap(mapId);
            if (mi == null) return $"'{map.Name}'";
            if (mi.Phase > contentPhase) return null;
            return mi.IsDungeon ? $"'{mi.Title}'" : $"미션{mi.Id} '{mi.Title}'";
        }

        /// <summary>
        /// 아이템을 떨어뜨리는 몬스터 (배치된 곳이 하나라도 있는 것만). 레벨 · 번호 순.
        /// 같은 이름 + 같은 레벨 몬스터 번호는 한 줄로 묶음 — 이름이 다르면(앨리오 / 징벌의 앨리오) 절대 섞지 않음.
        /// </summary>
        public static List<DropSource> Of(GameData d, int itemId, int contentPhase)
        {
            var result = new List<DropSource>();
            if (d.Items.TryGetValue(itemId, out var it) && it.Phase > contentPhase) return result;   // 서버가 굴리지 않는 단계 밖 아이템
            if (!Index(d).TryGetValue(itemId, out var mobs)) return result;
            var byKey = new Dictionary<(string, int), (DropSource Src, List<(int Key1, int MapId, string Label)> Places)>();
            var order = new List<(string, int)>();
            foreach (var mid in mobs)
            {
                var m = d.Monsters[mid];
                if (m.Phase > contentPhase) continue;
                var places = new List<(int, int, string)>();
                foreach (var mapId in d.Spawns.Where(s => s.MonsterId == mid && s.Count > 0).Select(s => s.MapId).Distinct())
                {
                    var label = PlaceLabel(d, mapId, contentPhase);
                    if (label == null) continue;
                    var mi = d.MissionOfMap(mapId);
                    places.Add((mi?.Id ?? 0, mapId, label));
                }
                if (places.Count == 0) continue;   // 배치 없음(출현 안 함) · 단계 밖 미션에만 있음
                var key = (m.Name, m.Level);
                if (!byKey.TryGetValue(key, out var entry))
                {
                    entry = (new DropSource { MonsterId = m.Id, Name = m.Name, Level = m.Level }, new List<(int, int, string)>());
                    byKey[key] = entry;
                    order.Add(key);
                }
                entry.Places.AddRange(places);
            }
            foreach (var key in order)
            {
                var (src, places) = byKey[key];
                foreach (var p in places.OrderBy(p => p.Key1).ThenBy(p => p.MapId))
                    if (!src.Places.Contains(p.Label)) src.Places.Add(p.Label);
                result.Add(src);
            }
            return result.OrderBy(s => s.Level).ThenBy(s => s.MonsterId).ToList();
        }

        /// <summary>
        /// 설명창 줄: "징벌의 앨리오 Lv13 · 미션5 '루나 구출작전'" — 몬스터 maxMobs 줄까지(넘으면 마지막 줄 "외 N종"), 한 줄의 곳은 maxPlaces 개까지(넘으면 "외 N곳").
        /// 떨어뜨리는 몬스터가 없으면 빈 목록.
        /// </summary>
        public static List<string> Lines(GameData d, int itemId, int contentPhase, int maxMobs = 3, int maxPlaces = 2)
        {
            var src = Of(d, itemId, contentPhase);
            var lines = new List<string>();
            foreach (var s in src.Take(maxMobs))
            {
                var shown = s.Places.Take(maxPlaces).ToList();
                var line = $"{s.Name} Lv{s.Level} · {string.Join(" · ", shown)}";
                if (s.Places.Count > shown.Count) line += $" 외 {s.Places.Count - shown.Count}곳";
                lines.Add(line);
            }
            if (src.Count > maxMobs) lines.Add($"외 {src.Count - maxMobs}종");
            return lines;
        }
    }
}
