using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace GhostX.Shared.Data
{
    /// <summary>
    /// 정적 데이터 전체 (설계 06 §2-1). 서버는 시작 시 한 번, 클라는 StreamingAssets 에서 같은 코드로 읽는다.
    /// 읽기: <see cref="Load(Func{string, string})"/> — 파일 이름을 받아 내용을 돌려주는 함수만 넘기면 됨(서버 = 파일, Unity = StreamingAssets).
    /// </summary>
    public sealed class GameData
    {
        /// <summary>읽는 파일 (이 순서로 dataVersion 해시)</summary>
        public static readonly string[] Files =
        {
            "player.csv", "families.csv", "exp.csv", "skills.csv", "items.csv", "monsters.csv", "drops.csv", "maps.csv", "spawns.csv",
        };

        /// <summary>플레이어 공통 기본 스탯 (직업 없음)</summary>
        public PlayerBaseDef Player { get; private set; } = new PlayerBaseDef();
        /// <summary>요괴병기 계열 (1 세검 · 2 이도 · 3 대검 · 4 탑승 · 5 너클)</summary>
        public Dictionary<int, FamilyDef> Families { get; } = new Dictionary<int, FamilyDef>();
        /// <summary>인덱스 = 레벨 (0 은 비움). Exp[L] = L → L+1 필요량</summary>
        public List<ExpRow> ExpRows { get; } = new List<ExpRow>();
        public Dictionary<int, SkillDef> Skills { get; } = new Dictionary<int, SkillDef>();
        public Dictionary<int, ItemDef> Items { get; } = new Dictionary<int, ItemDef>();
        public Dictionary<int, MonsterDef> Monsters { get; } = new Dictionary<int, MonsterDef>();
        public Dictionary<int, MapDef> Maps { get; } = new Dictionary<int, MapDef>();
        public List<SpawnDef> Spawns { get; } = new List<SpawnDef>();

        /// <summary>파일 내용 해시 (줄바꿈 LF 로 맞춘 뒤 SHA-256, 16진 소문자). 서버·클라가 다르면 접속 거부.</summary>
        public string Version { get; private set; } = "";
        public string ShortVersion => Version.Length >= 12 ? Version.Substring(0, 12) : Version;

        /// <summary>읽는 중 발견한 문제(중복 ID 등). 형식 오류는 바로 예외, 이건 검증기가 함께 보고.</summary>
        internal List<string> LoadIssues { get; } = new List<string>();

        /// <summary>필요 경험치 (level → level+1). 표에 없으면 -1 (만렙)</summary>
        public long ExpToNext(int level)
        {
            foreach (var r in ExpRows) if (r.Level == level) return r.Need;
            return -1;
        }

        // ------------------------------------------------------------------

        public static GameData LoadFromDirectory(string dir) =>
            Load(name =>
            {
                var p = Path.Combine(dir, name);
                return File.Exists(p) ? File.ReadAllText(p, Encoding.UTF8) : null;
            });

        /// <summary>파일 읽기 + 연결(드롭 → 몬스터, 스폰 → 맵). 의미 검사는 <see cref="GameDataValidator"/>.</summary>
        public static GameData Load(Func<string, string?> readText)
        {
            var texts = new Dictionary<string, string>();
            foreach (var f in Files)
            {
                var t = readText(f);
                if (t == null) throw new GameDataException($"{f}: 파일 없음");
                texts[f] = t;
            }

            var d = new GameData();
            d.Version = ComputeVersion(texts);

            var playerRows = Table(texts, "player.csv").Rows;
            if (playerRows.Count != 1) throw new GameDataException($"player.csv: 데이터 줄은 정확히 1줄이어야 함 (지금 {playerRows.Count})");
            {
                var r = playerRows[0];
                d.Player = new PlayerBaseDef
                {
                    MaxLevel = r.Int("max_level"),
                    HpBase = r.Float("hp_base"), HpPerLv = r.Float("hp_per_lv"),
                    MpBase = r.Float("mp_base"), MpPerLv = r.Float("mp_per_lv"),
                    AtkBase = r.Float("atk_base"), AtkPerLv = r.Float("atk_per_lv"),
                    DefBase = r.Float("def_base"), DefPerLv = r.Float("def_per_lv"),
                    CritRate = r.Float("crit_rate"), CritMul = r.Float("crit_mul"),
                    MoveSpeed = r.Float("move_speed"),
                    RegenDelay = r.Float("regen_delay"), RegenRate = r.Float("regen_rate"),
                    StartItems = ParseStacks(r, "start_items"),
                    StartWeapon = r.Int("start_weapon"),
                };
            }

            foreach (var r in Table(texts, "families.csv").Rows)
            {
                var f = new FamilyDef
                {
                    Id = r.Int("id"), Name = r.Str("name"),
                    AtkMul = r.Float("atk_mul"), HpMul = r.Float("hp_mul"), DefAdd = r.Float("def_add"), CritAdd = r.Float("crit_add"),
                    AttackInterval = r.Float("attack_interval"), AttackRange = r.Float("attack_range"),
                    MoveMul = r.Float("move_mul"),
                };
                d.Put(d.Families, f.Id, f, r);
            }

            foreach (var r in Table(texts, "exp.csv").Rows)
                d.ExpRows.Add(new ExpRow { Level = r.Int("level"), Need = r.Int("need") });
            d.ExpRows.Sort((a, b) => a.Level.CompareTo(b.Level));

            foreach (var r in Table(texts, "skills.csv").Rows)
            {
                var s = new SkillDef
                {
                    Id = r.Int("id"), Name = r.Str("name"), User = r.Enum<SkillUser>("user"),
                    Coef = r.Float("coef"), Flat = r.Float("flat"), Mp = r.Int("mp"),
                    Cooldown = r.Float("cooldown"), Cast = r.Float("cast"),
                    Shape = r.Enum<SkillShape>("shape"), Range = r.Float("range"), Radius = r.Float("radius"),
                };
                d.Put(d.Skills, s.Id, s, r);
            }

            foreach (var r in Table(texts, "items.csv").Rows)
            {
                var i = new ItemDef
                {
                    Id = r.Int("id"), Name = r.Str("name"), Type = r.Enum<ItemType>("type"), Family = r.Int("family"), Stack = r.Int("stack"),
                    Hp = r.Int("hp"), Mp = r.Int("mp"), Atk = r.Int("atk"), Def = r.Int("def"),
                    Crit = r.Float("crit"), Cooldown = r.Float("cooldown"),
                };
                d.Put(d.Items, i.Id, i, r);
            }

            foreach (var r in Table(texts, "monsters.csv").Rows)
            {
                var m = new MonsterDef
                {
                    Id = r.Int("id"), Name = r.Str("name"), Level = r.Int("level"),
                    Hp = r.Int("hp"), Atk = r.Int("atk"), Def = r.Int("def"),
                    AttackInterval = r.Float("attack_interval"), AttackRange = r.Float("attack_range"),
                    AggroRange = r.Float("aggro_range"), MoveSpeed = r.Float("move_speed"),
                    Exp = r.Int("exp"), GoldMin = r.Int("gold_min"), GoldMax = r.Int("gold_max"),
                    Respawn = r.Float("respawn"), Boss = r.Bool("boss"), SkillId = r.Int("skill"),
                    Model = r.StrOr("model", ""),
                };
                d.Put(d.Monsters, m.Id, m, r);
            }

            foreach (var r in Table(texts, "drops.csv").Rows)
            {
                int mid = r.Int("monster_id");
                if (!d.Monsters.TryGetValue(mid, out var mon)) { d.LoadIssues.Add($"{r.Where}: 몬스터 {mid} 가 monsters.csv 에 없음"); continue; }
                int g = r.Int("group");
                float chance = r.Float("chance");
                var grp = mon.Drops.FirstOrDefault(x => x.Group == g);
                if (grp == null) { grp = new DropGroup { Group = g, Chance = chance }; mon.Drops.Add(grp); }
                else if (Math.Abs(grp.Chance - chance) > 1e-6f)
                    d.LoadIssues.Add($"{r.Where}: 몬스터 {mid} 그룹 {g} 의 chance {chance} 가 앞 줄({grp.Chance})과 다름");
                var e = new DropEntry { ItemId = r.Int("item_id"), Weight = r.Int("weight"), Count = r.Int("count"), Line = r.Line };
                grp.Entries.Add(e);
                grp.TotalWeight += e.Weight;
            }
            foreach (var m in d.Monsters.Values) m.Drops.Sort((a, b) => a.Group.CompareTo(b.Group));

            foreach (var r in Table(texts, "maps.csv").Rows)
            {
                var m = new MapDef
                {
                    Id = r.Int("id"), Name = r.Str("name"), Kind = r.Enum<MapKind>("kind"), MaxPlayers = r.Int("max_players"),
                    SpawnX = r.Float("spawn_x"), SpawnZ = r.Float("spawn_z"), Dir = r.Float("dir"),
                };
                if (r.StrOr("portal_radius", "").Length > 0)
                {
                    m.PortalX = r.Float("portal_x"); m.PortalZ = r.Float("portal_z"); m.PortalRadius = r.Float("portal_radius");
                }
                d.Put(d.Maps, m.Id, m, r);
            }

            var spawnIds = new HashSet<int>();
            foreach (var r in Table(texts, "spawns.csv").Rows)
            {
                var s = new SpawnDef
                {
                    Id = r.Int("id"), MapId = r.Int("map_id"), MonsterId = r.Int("monster_id"), Count = r.Int("count"),
                    X = r.Float("x"), Z = r.Float("z"), Radius = r.Float("radius"),
                };
                if (!spawnIds.Add(s.Id)) { d.LoadIssues.Add($"{r.Where}: 스폰 id {s.Id} 중복"); continue; }
                d.Spawns.Add(s);
                if (d.Maps.TryGetValue(s.MapId, out var map)) map.Spawns.Add(s);
                else d.LoadIssues.Add($"{r.Where}: 맵 {s.MapId} 가 maps.csv 에 없음");
            }

            return d;
        }

        /// <summary>읽고 검사까지. 문제가 하나라도 있으면 전부 묶어 예외 (서버 시작용).</summary>
        public static GameData LoadAndValidate(Func<string, string?> readText)
        {
            var d = Load(readText);
            var errors = GameDataValidator.Validate(d);
            if (errors.Count > 0)
                throw new GameDataException($"데이터 오류 {errors.Count}건:\n  " + string.Join("\n  ", errors));
            return d;
        }

        // ------------------------------------------------------------------

        private void Put<T>(Dictionary<int, T> map, int id, T value, CsvRow r)
        {
            if (map.ContainsKey(id)) { LoadIssues.Add($"{r.Where}: id {id} 중복"); return; }
            map[id] = value;
        }

        private static CsvTable Table(Dictionary<string, string> texts, string name) => CsvTable.Parse(name, texts[name]);

        /// <summary>"2101:1;2001:10" → 목록</summary>
        private static List<ItemStack> ParseStacks(CsvRow r, string col)
        {
            var list = new List<ItemStack>();
            var s = r.Str(col);
            if (s.Length == 0) return list;
            foreach (var part in s.Split(';'))
            {
                var kv = part.Split(':');
                if (kv.Length != 2 || !int.TryParse(kv[0].Trim(), out var id) || !int.TryParse(kv[1].Trim(), out var n))
                    throw new GameDataException($"{r.Where}: '{col}' 의 '{part}' 은(는) 아이템ID:개수 형식이어야 함");
                list.Add(new ItemStack { ItemId = id, Count = n });
            }
            return list;
        }

        /// <summary>파일 이름 순서(Files) + 내용(BOM 제거, CRLF→LF). Git 의 줄바꿈 변환과 상관없이 같은 값.</summary>
        public static string ComputeVersion(IReadOnlyDictionary<string, string> texts)
        {
            using (var sha = SHA256.Create())
            {
                var sb = new StringBuilder();
                foreach (var f in Files)
                {
                    texts.TryGetValue(f, out var t);
                    t ??= "";
                    if (t.Length > 0 && t[0] == '﻿') t = t.Substring(1);
                    sb.Append(f).Append('\n').Append(t.Replace("\r\n", "\n")).Append('\0');
                }
                var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()));
                var hex = new StringBuilder(hash.Length * 2);
                foreach (var b in hash) hex.Append(b.ToString("x2"));
                return hex.ToString();
            }
        }
    }
}
