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
        /// <summary>능력치 초기화 처음 횟수 (사용자 결정 2026-11-28: 1)</summary>
        public int ResetFirst { get; set; }
        /// <summary>능력치 초기화가 1회 늘어나는 레벨 구간 (사용자 결정: 레벨 구간마다 1회 — 기본 10, 0 = 늘지 않음)</summary>
        public int ResetEveryLevels { get; set; }
        /// <summary>PTREE: 캐릭터 정보 창 [스킬트리초기화] 처음 횟수 · +1 레벨 구간 (사용자 요청 2026-11-29 — 능력치 초기화와 같은 규칙, 운영값 키는 따로)</summary>
        public int PassiveResetFirst { get; set; }
        public int PassiveResetEveryLevels { get; set; }
        public int TitleMax { get; set; }
        public int TitleStandby { get; set; }
        /// <summary>#12 (12-02 사용자 확정): 스킬 물리 몫에 들어가는 힘 몫 % (0 = 힘은 기본 공격에만)</summary>
        public float StrSkillPct { get; set; }
        /// <summary>#12: 속 1 = 치명 배율 + 이 값 (player.csv crit_mul 에 더함)</summary>
        public float DexCritMul { get; set; }
        /// <summary>#12: 속 치명 배율 상한 (패시브 치명적 손상은 이 위에 더함)</summary>
        public float CritMulMax { get; set; }

        /// <summary>
        /// 운영값 키 (관리자 대시보드 live_override "stat.{키}" — char_stats.csv 열 이름과 같음) · 허용 범위 · 정수 여부 · 설명.
        /// 관리자 서버(admin-server CharStatsController)의 범위 표와 같아야 함 (사용자 결정 2026-11-28 S1: DB 에서 대시보드로 조작)
        /// </summary>
        public static readonly (string Key, double Min, double Max, bool Int, string Desc)[] Spec =
        {
            ("start_stat", 1, 1000, true, "다섯 스탯 시작 · 초기화 값 (원작 10)"),
            ("start_points", 0, 10000, true, "첫 생성 스탯 포인트"),
            ("points_per_level", 0, 100, true, "레벨업마다 스탯 포인트"),
            ("str_atk", 0, 100, false, "힘 1 = 물리공격"),
            ("spr_matk", 0, 100, false, "기 1 = 요력공격 (스킬 요력 몫)"),
            ("vit_hp", 0, 1000, false, "체 1 = 최대 HP"),
            ("dex_crit", 0, 0.1, false, "속 1 = 크리티컬 비율 (0.001 = 0.1%)"),
            ("str_skill_pct", 0, 100, false, "스킬 물리 몫에 들어가는 힘 몫 % (0 = 기본 공격에만)"),   // #12
            ("dex_critmul", 0, 0.1, false, "속 1 = 치명 배율 증가"),                                  // #12
            ("crit_mul_max", 1, 10, false, "속 치명 배율 상한 (패시브 치명적 손상은 위에 더함)"),        // #12
            ("pat_rate", 0, 0.1, false, "인 1 = 방어율 비율"),
            ("opt_rate_unit", 0, 0.1, false, "옵션 13 · 14 값 1 의 비율"),
            ("def_rate_max", 0, 0.95, false, "방어율 상한"),
            ("reset_first", 0, 100, true, "능력치 초기화 처음 횟수"),
            ("reset_every_levels", 0, 100, true, "능력치 초기화 +1 레벨 구간 (0 = 늘지 않음)"),
            ("passive_reset_first", 0, 100, true, "스킬트리 초기화 처음 횟수"),                          // PTREE
            ("passive_reset_every_levels", 0, 100, true, "스킬트리 초기화 +1 레벨 구간 (0 = 늘지 않음)"),   // PTREE
            ("title_max", 1, 100, true, "명예칭호 목록 최대"),
            ("title_standby", 0, 10, true, "대기 명예칭호 칸"),
        };

        public CharStatsDef Clone() => (CharStatsDef)MemberwiseClone();

        /// <summary>키 하나 바꾸기 (운영값). 모르는 키 · 범위 밖 · 정수 키에 소수면 false (값은 그대로)</summary>
        public bool TrySet(string key, double v)
        {
            int idx = Array.FindIndex(Spec, s => s.Key == key);
            if (idx < 0 || double.IsNaN(v) || double.IsInfinity(v)) return false;
            var s = Spec[idx];
            if (v < s.Min || v > s.Max || (s.Int && Math.Floor(v) != v)) return false;
            int i = (int)v; float f = (float)v;
            switch (key)
            {
                case "start_stat": StartStat = i; break;
                case "start_points": StartPoints = i; break;
                case "points_per_level": PointsPerLevel = i; break;
                case "str_atk": StrAtk = f; break;
                case "spr_matk": SprMatk = f; break;
                case "vit_hp": VitHp = f; break;
                case "dex_crit": DexCrit = f; break;
                case "pat_rate": PatRate = f; break;
                case "opt_rate_unit": OptRateUnit = f; break;
                case "def_rate_max": DefRateMax = f; break;
                case "reset_first": ResetFirst = i; break;
                case "reset_every_levels": ResetEveryLevels = i; break;
                case "passive_reset_first": PassiveResetFirst = i; break;              // PTREE
                case "passive_reset_every_levels": PassiveResetEveryLevels = i; break;  // PTREE
                case "title_max": TitleMax = i; break;
                case "title_standby": TitleStandby = i; break;
                case "str_skill_pct": StrSkillPct = f; break;   // #12
                case "dex_critmul": DexCritMul = f; break;
                case "crit_mul_max": CritMulMax = f; break;
                default: return false;
            }
            return true;
        }

        public static bool IsKey(string key) => Array.FindIndex(Spec, s => s.Key == key) >= 0;

        public double Get(string key) => key switch
        {
            "start_stat" => StartStat, "start_points" => StartPoints, "points_per_level" => PointsPerLevel,
            "str_atk" => StrAtk, "spr_matk" => SprMatk, "vit_hp" => VitHp, "dex_crit" => DexCrit, "pat_rate" => PatRate,
            "opt_rate_unit" => OptRateUnit, "def_rate_max" => DefRateMax, "reset_first" => ResetFirst, "reset_every_levels" => ResetEveryLevels,
            "passive_reset_first" => PassiveResetFirst, "passive_reset_every_levels" => PassiveResetEveryLevels,   // PTREE
            "title_max" => TitleMax, "title_standby" => TitleStandby,
            "str_skill_pct" => StrSkillPct, "dex_critmul" => DexCritMul, "crit_mul_max" => CritMulMax,   // #12
            _ => double.NaN,
        };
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
                OptRateUnit = c.Float("opt_rate_unit"), DefRateMax = c.Float("def_rate_max"),
                ResetFirst = c.Int("reset_first"), ResetEveryLevels = c.Int("reset_every_levels"),
                PassiveResetFirst = c.Int("passive_reset_first"), PassiveResetEveryLevels = c.Int("passive_reset_every_levels"),   // PTREE 스킬트리 초기화
                TitleMax = c.Int("title_max"), TitleStandby = c.Int("title_standby"),
                StrSkillPct = c.Float("str_skill_pct"), DexCritMul = c.Float("dex_critmul"), CritMulMax = c.Float("crit_mul_max"),   // #12 데미지 밸런스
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

        /// <summary>
        /// 사용자 결정 2026-11-28 (S4): 중국판 전용 칭호는 전부 제거 → 중국판(2차) 미션의 퍼펙트 보상칭호(rewardTitle)는 주지 않음.
        /// 한국판(1차) 미션의 보상칭호는 titles.csv 에 반드시 있어야 함 (ValidateEquip)
        /// </summary>
        public static bool MissionTitleExcluded(MissionDef m) => m.Phase == 2;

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
            // 미션 퍼펙트 보상칭호 (원작 list_mission rewardTitle): 1차는 titles.csv 에 있어야 함, 2차(중국판)는 사용자 결정으로 칭호 없음
            var titleNames = new HashSet<string>(d.Titles.Values.Select(t => t.Name));
            foreach (var m in d.Missions.Values)
            {
                var rt = (m.RewardTitle ?? "").Trim();
                if (rt.Length == 0 || MissionTitleExcluded(m)) continue;
                if (!titleNames.Contains(rt)) e.Add($"missions.csv 미션 {m.Id}: 퍼펙트 보상칭호 '{rt}' 가 titles.csv 에 없음");
            }
            if (d.Titles.Values.Any(t => t.Phase == 2)) e.Add("titles.csv: 중국판 전용 칭호가 있음 — 사용자 결정(S4)으로 제외해야 함 → python -I tools/data/gen_equip.py");
            var c = d.CharStats;
            foreach (var s in CharStatsDef.Spec)
            {
                double v = c.Get(s.Key);
                if (!c.Clone().TrySet(s.Key, Math.Round(v, 6))) e.Add($"char_stats.csv: {s.Key} = {v} (허용 {s.Min}~{s.Max}{(s.Int ? " 정수" : "")})");
            }
            if (c.StartStat < 1) e.Add($"char_stats.csv: start_stat {c.StartStat}");
            if (c.PointsPerLevel < 0 || c.StartPoints < 0) e.Add($"char_stats.csv: start_points {c.StartPoints} · points_per_level {c.PointsPerLevel}");
            if (c.DefRateMax < 0 || c.DefRateMax >= 1) e.Add($"char_stats.csv: def_rate_max {c.DefRateMax} (0 이상 1 미만)");
            if (c.TitleMax < 1 || c.TitleStandby < 0) e.Add($"char_stats.csv: title_max {c.TitleMax} · title_standby {c.TitleStandby}");
        }
    }
}
