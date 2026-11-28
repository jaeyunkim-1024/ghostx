using System;
using System.Collections.Generic;
using System.Linq;

namespace GhostX.Shared.Data
{
    /// <summary>NPC 아이템 교환 한 줄 (data/npc_exchanges.csv — 원작 한국판 list_exchange.xml)</summary>
    public sealed class NpcExchangeDef
    {
        public int Key { get; set; }
        public int Npc { get; set; }
        public int LvMin { get; set; }
        public int LvMax { get; set; }
        public string Title { get; set; } = "";
        public string Dlg { get; set; } = "";
        public List<(int ItemId, int Count)> Req { get; } = new List<(int, int)>();
        public int Reward { get; set; }
        public int RewardCount { get; set; }
        /// <summary>원작 level "최소 최대" — 양쪽 포함 (중국판 exe 0x6ef4a3 jb / 0x6ef4bb ja)</summary>
        public bool LevelOk(int level) => level >= LvMin && level <= LvMax;
    }

    /// <summary>소마 (data/somas.csv — 원작 list_item.gml 분류 19 진 · 20 인)</summary>
    public sealed class SomaDef
    {
        public int ItemId { get; set; }
        /// <summary>19 = 소마의 진, 20 = 소마의 인</summary>
        public int Kind { get; set; }
        public int Level { get; set; }
        public int PDef { get; set; }
        public int MDef { get; set; }
        public int Price { get; set; }
        public string Name { get; set; } = "";
    }

    /// <summary>증폭옥 생성 한 줄 (data/jewels.csv — 원작 list_jewel.xml)</summary>
    public sealed class JewelRecipeDef
    {
        /// <summary>만들어지는 증폭옥 하급 번호 (끝자리 1 — 등급 n 은 +n−1)</summary>
        public int Id { get; set; }
        public string Title { get; set; } = "";
        public List<(int ItemId, int Count)> Req { get; } = new List<(int, int)>();
    }

    /// <summary>NPC 기능 표 (교환·소마·증폭옥). 근거 01.Rebuild/03.원작_동작_분석/25-NPC_기능.md — 생성기 tools/data/gen_npc_functions.py</summary>
    public sealed partial class GameData
    {
        /// <summary>교환 key → 줄</summary>
        public Dictionary<int, NpcExchangeDef> NpcExchanges { get; } = new Dictionary<int, NpcExchangeDef>();
        /// <summary>소마 아이템 → 정의</summary>
        public Dictionary<int, SomaDef> Somas { get; } = new Dictionary<int, SomaDef>();
        /// <summary>증폭옥 하급 번호 → 생성 재료</summary>
        public Dictionary<int, JewelRecipeDef> JewelRecipes { get; } = new Dictionary<int, JewelRecipeDef>();

        /// <summary>그 NPC 의 교환 줄 (key 순)</summary>
        public List<NpcExchangeDef> ExchangesOf(int npc) => NpcExchanges.Values.Where(x => x.Npc == npc).OrderBy(x => x.Key).ToList();

        static List<(int, int)> ParseReq(CsvRow r, string col)
        {
            var list = new List<(int, int)>();
            foreach (var part in r.Str(col).Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = part.Split(':');
                if (kv.Length != 2 || !int.TryParse(kv[0], out var id) || !int.TryParse(kv[1], out var n))
                    throw new GameDataException($"{r.Where}: '{col}' 의 '{part}' 는 아이템:개수 여야 함");
                list.Add((id, n));
            }
            return list;
        }

        /// <summary>GameData.Load 가 부름 (LoadArmMenu 뒤)</summary>
        static void LoadNpcFunctions(GameData d, Dictionary<string, string> texts)
        {
            foreach (var r in Table(texts, "npc_exchanges.csv").Rows)
            {
                var x = new NpcExchangeDef
                {
                    Key = r.Int("key"), Npc = r.Int("npc"), LvMin = r.Int("lv_min"), LvMax = r.Int("lv_max"),
                    Title = r.Str("title"), Dlg = r.Str("dlg"), Reward = r.Int("reward"), RewardCount = r.Int("reward_count"),
                };
                x.Req.AddRange(ParseReq(r, "req"));
                d.Put(d.NpcExchanges, x.Key, x, r);
            }
            foreach (var r in Table(texts, "somas.csv").Rows)
            {
                var s = new SomaDef { ItemId = r.Int("item_id"), Kind = r.Int("kind"), Level = r.Int("level"), PDef = r.Int("pdef"), MDef = r.Int("mdef"), Price = r.Int("price"), Name = r.Str("name") };
                d.Put(d.Somas, s.ItemId, s, r);
            }
            foreach (var r in Table(texts, "jewels.csv").Rows)
            {
                var j = new JewelRecipeDef { Id = r.Int("id"), Title = r.Str("title") };
                j.Req.AddRange(ParseReq(r, "req"));
                d.Put(d.JewelRecipes, j.Id, j, r);
            }
        }

        /// <summary>ValidateNpcs 가 부름. 재료·보상이 아이템 표에 아직 없는 것은 오류가 아님 (아이템 변환기 대기 — 서버가 그 요청을 거절)</summary>
        internal static void ValidateNpcFunctions(GameData d, List<string> e)
        {
            foreach (var x in d.NpcExchanges.Values)
            {
                string w = $"npc_exchanges.csv 교환 {x.Key}";
                if (!d.Npcs.ContainsKey(x.Npc)) e.Add($"{w}: NPC {x.Npc} 가 npcs.csv 에 없음");
                if (x.LvMin < 1 || x.LvMax < x.LvMin) e.Add($"{w}: 레벨 {x.LvMin}~{x.LvMax}");
                if (x.Req.Count == 0 || x.Req.Count > 4) e.Add($"{w}: 재료 {x.Req.Count}개 (원작 1~4)");
                if (x.Req.Any(q => q.Count < 1 || q.Count > 255)) e.Add($"{w}: 재료 개수는 1~255 (원작 byte)");
                if (x.RewardCount < 1) e.Add($"{w}: 보상 개수 {x.RewardCount}");
            }
            foreach (var s in d.Somas.Values)
            {
                if (s.Kind != 19 && s.Kind != 20) e.Add($"somas.csv {s.ItemId}: kind 는 19/20");
                if (s.ItemId / 10000000 != s.Kind) e.Add($"somas.csv {s.ItemId}: 번호 분류 {s.ItemId / 10000000} ≠ kind {s.Kind}");
                if (s.Level < 1) e.Add($"somas.csv {s.ItemId}: level < 1");
            }
            foreach (var j in d.JewelRecipes.Values)
            {
                if (j.Id / 10000000 != 18 || j.Id % 10 != 1) e.Add($"jewels.csv {j.Id}: 증폭옥 하급 번호(18…1)가 아님");
                if (j.Req.Count == 0 || j.Req.Any(q => q.Count < 1)) e.Add($"jewels.csv {j.Id}: 재료가 비었거나 개수 < 1");
            }
        }
    }
}
