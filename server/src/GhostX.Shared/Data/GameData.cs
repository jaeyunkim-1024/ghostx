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
    public sealed partial class GameData
    {
        /// <summary>읽는 파일 (이 순서로 dataVersion 해시)</summary>
        public static readonly string[] Files =
        {
            "player.csv", "families.csv", "exp.csv", "skills.csv", "skill_knock.csv", "items.csv", "monsters.csv", "drops.csv", "maps.csv", "spawns.csv",
            "monster_attacks.csv", "weapon_skills.csv", "cubes.csv", "souls.csv",
            "npcs.csv", "npc_dialogs.csv", "npc_shops.csv",
            "weapon_levels.csv", "weapon_exp.csv",   // 요괴병기 레벨·경험치 (GameData.WeaponLevel.cs)
            "arm_items.csv", "arm_create.csv", "arm_combine.csv",   // 요괴병기 메뉴 생성·합성 (GameData.ArmMenu.cs)
            "skills_tree.csv", "skill_trees.csv", "weapon_skill_trees.csv",   // 요괴병기 스킬 트리 (GameData.SkillTree.cs)
            "rejection_words.csv",   // 원작 금지어 list_rejection (GameData.Social.cs — 크루 이름)
            "npc_exchanges.csv", "somas.csv", "jewels.csv",   // NPC 기능 교환·소마·증폭옥 (GameData.NpcFunction.cs — 25-NPC_기능.md)
            "quests.csv", "quest_objectives.csv", "quest_rewards.csv", "quest_dialogs.csv", "quest_trigger_points.csv", "npc_names.csv", "mission_npcs.csv", "mission_npc_dialogs.csv",   // 퀘스트 + 원작 NPC 이름 · 미션 맵 NPC (GameData.Quest.cs — 22-퀘스트_시스템.md)
            "missions.csv", "mission_maps.csv",   // 미션 (GameData.Mission.cs — 30-미션_진행.md)
            "passive_skills.csv", "passive_effects.csv",   // 캐릭터 패시브 트리 (GameData.PassiveTree.cs — 29-캐릭터_패시브_트리.md)
            "sets.csv", "titles.csv", "char_stats.csv",   // 장비 세트 · 명예칭호 · 스탯 포인트 (GameData.Equip.cs — 28-장비_능력치_평판_도감.md)
            "tuning.csv", "arm_passives.csv",   // 리메이크 조정값(아이템 강화 · 증폭옥 · BP상점 추가) · 요괴병기 패시브 수치 (GameData.Tuning.cs — 09-결정_적용_수치.md)
        };

        /// <summary>플레이어 공통 기본 스탯 (직업 없음)</summary>
        public PlayerBaseDef Player { get; private set; } = new PlayerBaseDef();
        /// <summary>요괴병기 계열 (1 세검 · 2 이도 · 3 대검 · 4 탑승 · 5 너클)</summary>
        public Dictionary<int, FamilyDef> Families { get; } = new Dictionary<int, FamilyDef>();
        /// <summary>인덱스 = 레벨 (0 은 비움). Exp[L] = L → L+1 필요량</summary>
        public List<ExpRow> ExpRows { get; } = new List<ExpRow>();
        public Dictionary<int, SkillDef> Skills { get; } = new Dictionary<int, SkillDef>();
        /// <summary>요괴병기 id → 스킬 슬롯 1~8 (0 = 빈 칸). 원작 list_arm.xml skill 8칸 (weapon_skills.csv)</summary>
        public Dictionary<int, int[]> WeaponSkills { get; } = new Dictionary<int, int[]>();
        public Dictionary<int, ItemDef> Items { get; } = new Dictionary<int, ItemDef>();
        public Dictionary<int, MonsterDef> Monsters { get; } = new Dictionary<int, MonsterDef>();
        public Dictionary<int, MapDef> Maps { get; } = new Dictionary<int, MapDef>();
        public List<SpawnDef> Spawns { get; } = new List<SpawnDef>();
        /// <summary>몬스터 모델 → 공격 동작 목록 (번호 순). 없는 모델은 예전처럼 바로 때림</summary>
        public Dictionary<string, List<MonsterAttackDef>> MonsterAttacks { get; } = new Dictionary<string, List<MonsterAttackDef>>();
        /// <summary>큐브 아이템 id → 연성 정의 (cubes.csv)</summary>
        public Dictionary<int, CubeDef> Cubes { get; } = new Dictionary<int, CubeDef>();
        /// <summary>요혼 아이템 id → 1개 양 (souls.csv)</summary>
        public Dictionary<int, SoulDef> Souls { get; } = new Dictionary<int, SoulDef>();
        /// <summary>NPC id → 배치·대사·상점 (npcs.csv · npc_dialogs.csv · npc_shops.csv)</summary>
        public Dictionary<int, NpcDef> Npcs { get; } = new Dictionary<int, NpcDef>();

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

            // skills_tree.csv = 스킬 트리로만 얻는 2Lv·3Lv·갈래 스킬 (같은 열, gen_skill_tree.py — GameData.SkillTree.cs)
            foreach (var r in Table(texts, "skills.csv").Rows.Concat(Table(texts, "skills_tree.csv").Rows))
            {
                var s = new SkillDef
                {
                    Id = r.Int("id"), Name = r.Str("name"), User = r.Enum<SkillUser>("user"),
                    Coef = r.Float("coef"), Flat = r.Float("flat"), Mp = r.Int("mp"),
                    Cooldown = r.Float("cooldown"), Cast = r.Float("cast"),
                    Shape = r.Enum<SkillShape>("shape"), Range = r.Float("range"), Radius = r.Float("radius"),
                };
                if (r.HasColumn("level")) s.Level = r.Int("level");
                s.ElemCoef = r.Float("elem_coef"); s.ElemFlat = r.Float("elem_flat");   // #12 요력 몫 (gen_weapon_skills.py · gen_skill_tree.py — 열이 없으면 로드 오류, 몰래 0 으로 두지 않음)
                s.Anim = r.StrOr("anim", "");
                s.Fx = r.StrOr("fx", "");
                s.Desc = r.StrOr("desc", "");   // #45 (12-03) 원작 스킬 설명 (리메이크 손 행 3001~3901 = 빈 칸 — 원작 스킬 빈 칸은 GameDataValidator 가 잡음)
                if (r.HasColumn("form")) s.Form = r.Int("form");
                if (r.HasColumn("atktype")) s.AtkType = r.Int("atktype");
                var hs = r.StrOr("hits", "");
                if (hs.Length > 0)
                    foreach (var part in hs.Split(';'))
                    {
                        if (!float.TryParse(part.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var h))
                            throw new GameDataException($"{r.Where}: hits '{hs}' 는 초 목록(';' 구분)이어야 함");
                        s.Hits.Add(h);
                    }
                d.Put(d.Skills, s.Id, s, r);
            }

            // 스킬 띄우기 (skill_knock.csv): 동작 이름 → 높이·시간. 같은 동작을 쓰는 스킬 전부에 적용 (영상 기준 추정, 사용자 결정 2026-11-26)
            foreach (var r in Table(texts, "skill_knock.csv").Rows)
            {
                var anim = r.Str("anim");
                int h = r.Int("height"), ms = r.Int("ms");
                if (h < 1 || h > 255 || ms < 1 || ms > 65535) throw new GameDataException($"{r.Where}: height 1~255 · ms 1~65535 이어야 함");
                int n = 0;
                foreach (var s in d.Skills.Values)
                    if (string.Equals(s.Anim, anim, StringComparison.OrdinalIgnoreCase)) { s.KnockHeight = h; s.KnockMs = ms; n++; }
                if (n == 0) throw new GameDataException($"{r.Where}: 동작 '{anim}' 을 쓰는 스킬이 skills.csv 에 없음");
            }

            foreach (var r in Table(texts, "items.csv").Rows)
            {
                var i = new ItemDef
                {
                    Id = r.Int("id"), Name = r.Str("name"), Type = r.Enum<ItemType>("type"), Family = r.Int("family"), Stack = r.Int("stack"),
                    Hp = r.Int("hp"), Mp = r.Int("mp"), Atk = r.Int("atk"), Def = r.Int("def"),
                    Crit = r.Float("crit"), Cooldown = r.Float("cooldown"),
                };
                // 원작 정의 열 (2026-11-28 CONV, tools/data/gen_items.py) — 없으면 기본값
                if (r.HasColumn("kind")) i.Kind = r.Int("kind");
                if (r.HasColumn("price")) i.Price = r.Int("price");
                if (r.HasColumn("level")) i.Level = r.Int("level");
                if (r.HasColumn("gender")) i.Gender = r.Int("gender");
                if (r.HasColumn("set")) i.SetId = r.Int("set");
                i.Origin = r.StrOr("origin", "");
                if (r.HasColumn("orig_id")) i.OrigId = r.Int("orig_id");
                if (r.HasColumn("phase")) i.Phase = r.Int("phase");
                i.OrigAttr = r.StrOr("attr", "");
                d.Put(d.Items, i.Id, i, r);
                // 원작 아이콘 칸 (png "열 행") — 클라 CubeAssets.Icon 이 ItemIcons 로 찾음 (arm_items.csv 와 같은 표)
                var png = r.StrOr("png", "");
                //   리메이크 전용(RM) 아이템의 png 는 한국판 시트 칸 (예 신규 시드 160000247 = 다른 시드와 같은 10 18 — master id_remap 결정)
                if (png.Length > 0) d.ItemIcons[i.Id] = new ItemIconDef { ItemId = i.Id, Origin = i.Origin == "RM" ? "KR" : i.Origin, OrigId = i.OrigId, Png = png };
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
                    BpMin = r.Int("bp_min"), BpMax = r.Int("bp_max"),
                    Respawn = r.Float("respawn"), Boss = r.Bool("boss"), SkillId = r.Int("skill"),
                    Model = r.StrOr("model", ""),
                };
                // 원작 정의 열 (2026-11-28 CONV, tools/data/gen_monsters.py) — 없으면 기본값
                if (r.HasColumn("size")) m.Size = r.Float("size");
                m.Origin = r.StrOr("origin", "");
                if (r.HasColumn("orig_id")) m.OrigId = r.Int("orig_id");
                if (r.HasColumn("phase")) m.Phase = r.Int("phase");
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
                e.CountMax = r.StrOr("count_max", "").Length > 0 ? r.Int("count_max") : e.Count;   // 원작 수량 범위 (2026-11-28 CONV)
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
            // respawn 열(배치별 원작 mobregentime 초, C7) 은 줄에서 생략 가능 — 빈 칸 = 몬스터 최빈값
            var spawnTable = CsvTable.Parse("spawns.csv", texts["spawns.csv"], 1);
            if (!spawnTable.HasColumn("respawn")) d.LoadIssues.Add("spawns.csv: 헤더에 respawn 열이 없음 (맨 끝 열, 빈 칸 = 몬스터 최빈값)");
            foreach (var r in spawnTable.Rows)
            {
                var s = new SpawnDef
                {
                    Id = r.Int("id"), MapId = r.Int("map_id"), MonsterId = r.Int("monster_id"), Count = r.Int("count"),
                    X = r.Float("x"), Z = r.Float("z"), Radius = r.Float("radius"),
                    Respawn = r.StrOr("respawn", "").Length > 0 ? r.Float("respawn") : (float?)null,
                };
                if (!spawnIds.Add(s.Id)) { d.LoadIssues.Add($"{r.Where}: 스폰 id {s.Id} 중복"); continue; }
                d.Spawns.Add(s);
                if (d.Maps.TryGetValue(s.MapId, out var map)) map.Spawns.Add(s);
                else d.LoadIssues.Add($"{r.Where}: 맵 {s.MapId} 가 maps.csv 에 없음");
            }

            foreach (var r in Table(texts, "monster_attacks.csv").Rows)
            {
                var a = new MonsterAttackDef { Model = r.Str("model"), No = r.Int("no"), Sign = r.Float("sign"), Len = r.Float("len") };
                var hs = r.Str("hits");
                foreach (var part in hs.Split(';'))
                {
                    if (!float.TryParse(part.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var h))
                        throw new GameDataException($"{r.Where}: hits '{hs}' 는 초 목록(';' 구분)이어야 함");
                    a.Hits.Add(h);
                }
                if (!d.MonsterAttacks.TryGetValue(a.Model, out var list)) d.MonsterAttacks[a.Model] = list = new List<MonsterAttackDef>();
                if (list.Any(x => x.No == a.No)) { d.LoadIssues.Add($"{r.Where}: {a.Model} 공격 {a.No} 중복"); continue; }
                list.Add(a);
            }

            foreach (var r in Table(texts, "weapon_skills.csv").Rows)
            {
                int w = r.Int("weapon_id"), slot = r.Int("slot"), sid = r.Int("skill_id");
                if (slot < 1 || slot > 8) { d.LoadIssues.Add($"{r.Where}: slot {slot} 은 1~8"); continue; }
                if (!d.WeaponSkills.TryGetValue(w, out var arr)) d.WeaponSkills[w] = arr = new int[8];
                arr[slot - 1] = sid;
            }
            foreach (var l in d.MonsterAttacks.Values) l.Sort((x, y) => x.No.CompareTo(y.No));

            foreach (var r in Table(texts, "cubes.csv").Rows)
            {
                var c = new CubeDef { Id = r.Int("id"), SoulMax = r.Int("soulmax"), Origin = r.Str("origin"), OrigId = r.Int("orig_id"), Png = r.Str("png") };
                if (r.HasColumn("seal")) c.Seal = r.Int("seal") != 0;
                if (r.HasColumn("bp_price")) c.BpPrice = r.Int("bp_price");
                foreach (var part in r.Str("arms").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (!int.TryParse(part, out var a)) throw new GameDataException($"{r.Where}: arms '{part}' 는 요괴병기 번호여야 함");
                    c.Arms.Add(a);
                }
                d.Put(d.Cubes, c.Id, c, r);
            }

            foreach (var r in Table(texts, "souls.csv").Rows)
            {
                var s = new SoulDef { ItemId = r.Int("item_id"), Units = r.Int("units"), Origin = r.Str("origin"), OrigId = r.Int("orig_id"), Png = r.Str("png") };
                d.Put(d.Souls, s.ItemId, s, r);
            }

            LoadNpcs(d, texts);
            LoadWeaponLevels(d, texts);
            LoadArmMenu(d, texts);
            LoadSkillTrees(d, texts);
            LoadSocial(d, texts);   // 금지어 (GameData.Social.cs)
            LoadNpcFunctions(d, texts);   // NPC 기능 교환·소마·증폭옥 (GameData.NpcFunction.cs)
            LoadQuests(d, texts);   // 퀘스트 (GameData.Quest.cs)
            LoadMissions(d, texts);   // 미션 (GameData.Mission.cs) — maps.csv 뒤
            LoadPassiveTree(d, texts);   // 캐릭터 패시브 트리 (GameData.PassiveTree.cs)
            LoadEquip(d, texts);   // 장비 고정 옵션 · 세트 · 명예칭호 · 스탯 포인트 (GameData.Equip.cs)
            LoadTuning(d, texts);   // 조정값 · 요괴병기 패시브 수치 (GameData.Tuning.cs)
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

        /// <summary>NPC 배치 + 대사(선택지 code 별로 제목·페이지 모음) + 상점 품목</summary>
        private static void LoadNpcs(GameData d, Dictionary<string, string> texts)
        {
            foreach (var r in Table(texts, "npcs.csv").Rows)
            {
                var n = new NpcDef
                {
                    Id = r.Int("id"), Name = r.Str("name"), MapId = r.Int("map"),
                    X = r.Float("x"), Y = r.Float("y"), Z = r.Float("z"), Dir = r.Float("dir"),
                    Model = r.StrOr("model", ""), ModelOrigin = r.StrOr("model_origin", ""), TalkRange = r.Float("talk_range"), Comment = r.StrOr("comment", ""),
                    Origin = r.Str("origin"), OrigId = r.Int("orig_id"),
                };
                d.Put(d.Npcs, n.Id, n, r);
            }

            foreach (var r in Table(texts, "npc_dialogs.csv").Rows)
            {
                int npc = r.Int("npc"), code = r.Int("code"), seq = r.Int("seq");
                if (!d.Npcs.TryGetValue(npc, out var n)) { d.LoadIssues.Add($"{r.Where}: NPC {npc} 가 npcs.csv 에 없음"); continue; }
                var dl = n.Dialogs.FirstOrDefault(x => x.Code == code);
                if (seq == 0)
                {
                    if (dl != null) { d.LoadIssues.Add($"{r.Where}: NPC {npc} 선택지 {code} 제목 중복"); continue; }
                    n.Dialogs.Add(new NpcDialogDef { Code = code, Kind = r.Str("kind"), ReqLv = r.Int("reqlv"), DelLv = r.Int("dellv"), Title = r.Str("text") });
                }
                else
                {
                    if (dl == null) { d.LoadIssues.Add($"{r.Where}: NPC {npc} 선택지 {code} 의 제목 줄(seq 0)이 앞에 없음"); continue; }
                    if (seq != dl.Pages.Count + 1) d.LoadIssues.Add($"{r.Where}: NPC {npc} 선택지 {code} 페이지 {seq} 순서가 어긋남");
                    dl.Pages.Add(r.Str("text"));
                }
            }
            foreach (var n in d.Npcs.Values) n.Dialogs.Sort((a, b) => a.Code.CompareTo(b.Code));

            foreach (var r in Table(texts, "npc_shops.csv").Rows)
            {
                var s = new ShopItemDef { Npc = r.Int("npc"), Code = r.Int("code"), Currency = r.Enum<ShopCurrency>("currency"), ItemId = r.Int("item_id"), Price = r.Int("price") };
                if (!d.Npcs.TryGetValue(s.Npc, out var n)) { d.LoadIssues.Add($"{r.Where}: NPC {s.Npc} 가 npcs.csv 에 없음"); continue; }
                if (!n.Shops.TryGetValue(s.Code, out var list)) n.Shops[s.Code] = list = new List<ShopItemDef>();
                if (list.Any(x => x.ItemId == s.ItemId)) { d.LoadIssues.Add($"{r.Where}: NPC {s.Npc} 상점 {s.Code} 에 아이템 {s.ItemId} 중복"); continue; }
                list.Add(s);
            }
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
