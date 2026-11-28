using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace GhostX.Shared.Data
{
    /// <summary>옵션 한 줄 (종류 1~14 = Rules.EquipOpt — 28 문서 §2, 값)</summary>
    public readonly struct EquipOptValue
    {
        public readonly int Kind;
        public readonly int Value;
        public EquipOptValue(int kind, int value) { Kind = kind; Value = value; }
    }

    /// <summary>세트 효과 한 줄: 세트 장비를 Need 개 이상 끼면 (누적 — 원작 중국판 exe 0x6ee5c2)</summary>
    public readonly struct SetBonusDef
    {
        public readonly int Need;
        public readonly int Kind;
        public readonly int Value;
        public SetBonusDef(int need, int kind, int value) { Need = need; Kind = kind; Value = value; }
    }

    /// <summary>원작 세트 (data/sets.csv — master set.csv = 한국판 list_set.gml + 중국판, tools/data/gen_equip.py)</summary>
    public sealed class SetDef
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public int[] Items { get; set; } = Array.Empty<int>();
        public List<SetBonusDef> Bonus { get; } = new List<SetBonusDef>();
        public int Phase { get; set; }
    }

    /// <summary>원작 명예칭호 = 평판 reputation (data/titles.csv — master reputation.csv, tools/data/gen_equip.py). 28 문서 §6</summary>
    public sealed class TitleDef
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public int Phase { get; set; }
        /// <summary>원작 UNIQUE — 서버 전체에 한 명 (랭킹 · 추천 등). 지급 규칙은 결정 필요</summary>
        public bool Unique { get; set; }
        public List<EquipOptValue> Ability { get; } = new List<EquipOptValue>();
        /// <summary>dogam / mission / maze / pvp / etc</summary>
        public string Cond { get; set; } = "";
        public int Ref { get; set; }
        public int CondLevel { get; set; }
        public int CondCount { get; set; }
        /// <summary>원작 EXPLAIN (얻는 조건)</summary>
        public string Explain { get; set; } = "";
    }

    /// <summary>스탯 포인트 · 능력치 계수 (data/char_stats.csv — 원작 숫자 없음, 전부 결정 필요 제안값. 28 문서 §5-2)</summary>
    public sealed class CharStatsDef
    {
        public int StartStat { get; set; } = 10;
        /// <summary>첫 생성 때 주는 스탯 포인트 (사용자 결정 2026-11-28: 5)</summary>
        public int StartPoints { get; set; }
        /// <summary>레벨업마다 주는 스탯 포인트 (사용자 결정 2026-11-28: 5)</summary>
        public int PointsPerLevel { get; set; }
        public float StrAtk { get; set; }
        public float SprMatk { get; set; }
        public float VitHp { get; set; }
        public float DexCrit { get; set; }
        public float PatRate { get; set; }
        /// <summary>옵션 13 크리티컬 · 14 방어율 값 1 의 비율</summary>
        public float OptRateUnit { get; set; }
        public float DefRateMax { get; set; }
        public int ResetCountStart { get; set; }
        public int TitleMax { get; set; }
        public int TitleStandby { get; set; }
    }

    public sealed partial class GameData
    {
        /// <summary>세트 번호 → 세트 (sets.csv)</summary>
        public Dictionary<int, SetDef> Sets { get; } = new Dictionary<int, SetDef>();
        /// <summary>칭호 번호 → 명예칭호 (titles.csv)</summary>
        public Dictionary<int, TitleDef> Titles { get; } = new Dictionary<int, TitleDef>();
        /// <summary>스탯 포인트 · 계수 (char_stats.csv 한 줄)</summary>
        public CharStatsDef CharStats { get; private set; } = new CharStatsDef();
        /// <summary>원작 고유(named) 장비 고정 옵션 fixattr (items.csv grade · opts 열 — gen_items.py). 없는 아이템은 키 없음</summary>
        public Dictionary<int, EquipOptValue[]> ItemFixOpts { get; } = new Dictionary<int, EquipOptValue[]>();
        /// <summary>고유 장비 등급 1~5 (items.csv grade)</summary>
        public Dictionary<int, int> ItemGrades { get; } = new Dictionary<int, int>();

        static void LoadEquip(GameData d, Dictionary<string, string> texts)
        {
            // ---- 고정 옵션 (items.csv 의 grade · opts — 열이 없는 옛 csv 면 건너뜀)
            foreach (var r in Table(texts, "items.csv").Rows)
            {
                if (!r.HasColumn("opts")) break;
                int id = r.Int("id");
                var s = r.Str("opts");
                if (r.HasColumn("grade") && r.Str("grade").Length > 0 && r.Int("grade") > 0) d.ItemGrades[id] = r.Int("grade");
                if (s.Length == 0) continue;
                var list = ParseOpts(s, r.Where, "opts", d.LoadIssues);
                if (list.Count > 0) d.ItemFixOpts[id] = list.ToArray();
            }

            // ---- 세트
            foreach (var r in Table(texts, "sets.csv").Rows)
            {
                var st = new SetDef { Id = r.Int("id"), Name = r.Str("name"), Phase = r.Int("phase") };
                var items = new List<int>();
                foreach (var part in r.Str("items").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (!int.TryParse(part, out var it)) { d.LoadIssues.Add($"{r.Where}: items '{part}' 는 아이템 번호여야 함"); continue; }
                    items.Add(it);
                }
                st.Items = items.ToArray();
                foreach (var part in r.Str("bonus").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var t = part.Split(':');
                    if (t.Length != 3 || !int.TryParse(t[0], out var need) || !int.TryParse(t[1], out var kind) || !int.TryParse(t[2], out var val))
                    { d.LoadIssues.Add($"{r.Where}: bonus '{part}' 는 필요개수:종류:값 이어야 함"); continue; }
                    st.Bonus.Add(new SetBonusDef(need, kind, val));
                }
                if (d.Sets.ContainsKey(st.Id)) { d.LoadIssues.Add($"{r.Where}: 세트 {st.Id} 중복"); continue; }
                d.Sets[st.Id] = st;
            }

            // ---- 명예칭호
            foreach (var r in Table(texts, "titles.csv").Rows)
            {
                var t = new TitleDef
                {
                    Id = r.Int("id"), Name = r.Str("name"), Phase = r.Int("phase"), Unique = r.Int("unique") != 0,
                    Cond = r.Str("cond"), Ref = r.Int("ref"), CondLevel = r.Int("cond_level"), CondCount = r.Int("cond_count"), Explain = r.Str("explain"),
                };
                t.Ability.AddRange(ParseOpts(r.Str("ability"), r.Where, "ability", d.LoadIssues));
                if (d.Titles.ContainsKey(t.Id)) { d.LoadIssues.Add($"{r.Where}: 칭호 {t.Id} 중복"); continue; }
                d.Titles[t.Id] = t;
            }

            // ---- 스탯 포인트 · 계수 (한 줄)
            var rows = Table(texts, "char_stats.csv").Rows;
            if (rows.Count != 1) throw new GameDataException($"char_stats.csv: 데이터 줄은 정확히 1줄이어야 함 (지금 {rows.Count})");
            var c = rows[0];
            d.CharStats = new CharStatsDef
            {
                StartStat = c.Int("start_stat"), StartPoints = c.Int("start_points"), PointsPerLevel = c.Int("points_per_level"),
                StrAtk = c.Float("str_atk"), SprMatk = c.Float("spr_matk"), VitHp = c.Float("vit_hp"), DexCrit = c.Float("dex_crit"), PatRate = c.Float("pat_rate"),
                OptRateUnit = c.Float("opt_rate_unit"), DefRateMax = c.Float("def_rate_max"), ResetCountStart = c.Int("reset_count_start"),
                TitleMax = c.Int("title_max"), TitleStandby = c.Int("title_standby"),
            };
        }

        /// <summary>"종류:값;종류:값" → 목록</summary>
        static List<EquipOptValue> ParseOpts(string s, string where, string col, List<string> issues)
        {
            var list = new List<EquipOptValue>();
            foreach (var part in s.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = part.Split(':');
                if (kv.Length != 2 || !int.TryParse(kv[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var k)
                    || !int.TryParse(kv[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v))
                { issues.Add($"{where}: {col} '{part}' 는 종류:값 이어야 함"); continue; }
                list.Add(new EquipOptValue(k, v));
            }
            return list;
        }

        /// <summary>장비 · 세트 · 칭호 표 검사 (GameDataValidator 가 부름)</summary>
        internal static void ValidateEquip(GameData d, List<string> e)
        {
            if (d.Sets.Count == 0) e.Add("sets.csv: 세트가 없음 → python -I tools/data/gen_equip.py");
            if (d.Titles.Count == 0) e.Add("titles.csv: 칭호가 없음 → python -I tools/data/gen_equip.py");
            // 옵션 종류는 원작 표 1~14 (exe 0x6ee3ac · 도감 option_names). 원작 자료에 있는 그 밖 종류(한국판 고정 옵션 101 ×5 ·
            // 중국판 칭호 15 · 16)는 뜻 미확인 → 오류로 막지 않고 합산에서만 뺌 (EquipRules.Sum, 28 문서 §2 — 결정 필요)
            foreach (var kv in d.ItemFixOpts)
                foreach (var o in kv.Value)
                    if (o.Kind < 1) e.Add($"items.csv 아이템 {kv.Key}: 고정 옵션 종류 {o.Kind}");
            foreach (var s in d.Sets.Values)
            {
                string w = $"sets.csv 세트 {s.Id} {s.Name}";
                if (s.Items.Length == 0) e.Add($"{w}: 아이템 없음");
                foreach (var it in s.Items)
                    if (!d.Items.ContainsKey(it)) e.Add($"{w}: 아이템 {it} 가 items.csv 에 없음");
                foreach (var b in s.Bonus)
                {
                    if (b.Kind < 1) e.Add($"{w}: 옵션 종류 {b.Kind}");
                    if (b.Need < 1 || b.Need > s.Items.Length) e.Add($"{w}: 필요 개수 {b.Need} (1~{s.Items.Length})");
                }
            }
            foreach (var t in d.Titles.Values)
            {
                string w = $"titles.csv 칭호 {t.Id} {t.Name}";
                foreach (var o in t.Ability)
                    if (o.Kind < 1) e.Add($"{w}: 옵션 종류 {o.Kind}");
                if (t.Cond == "dogam" && (t.CondLevel < 1 || t.CondCount < 1)) e.Add($"{w}: 도감 조건 레벨 {t.CondLevel} · 개수 {t.CondCount}");
            }
            var c = d.CharStats;
            if (c.StartStat < 1) e.Add($"char_stats.csv: start_stat {c.StartStat}");
            if (c.PointsPerLevel < 0 || c.StartPoints < 0) e.Add($"char_stats.csv: start_points {c.StartPoints} · points_per_level {c.PointsPerLevel}");
            if (c.DefRateMax < 0 || c.DefRateMax >= 1) e.Add($"char_stats.csv: def_rate_max {c.DefRateMax} (0 이상 1 미만)");
            if (c.TitleMax < 1 || c.TitleStandby < 0) e.Add($"char_stats.csv: title_max {c.TitleMax} · title_standby {c.TitleStandby}");
        }
    }
}
