using System.Collections.Generic;
using System.Linq;

namespace GhostX.Shared.Data
{
    /// <summary>
    /// 정적 데이터 의미 검사. 문제 목록을 돌려준다 (빈 목록 = 통과).
    /// DataTool validate·서버 시작·테스트가 같은 검사를 쓴다.
    /// </summary>
    public static class GameDataValidator
    {
        public static List<string> Validate(GameData d)
        {
            var e = new List<string>(d.LoadIssues);

            // 플레이어 기본 스탯
            {
                var c = d.Player;
                string w = "player.csv";
                if (c.MaxLevel < 1) e.Add($"{w}: max_level < 1");
                if (c.HpBase <= 0 || c.MpBase < 0 || c.AtkBase <= 0 || c.DefBase < 0) e.Add($"{w}: 기본 스탯 값 이상 (hp/atk > 0, mp/def ≥ 0)");
                if (c.HpPerLv < 0 || c.MpPerLv < 0 || c.AtkPerLv < 0 || c.DefPerLv < 0) e.Add($"{w}: 레벨당 증가량이 음수");
                if (c.CritRate < 0 || c.CritRate > 1) e.Add($"{w}: crit_rate 는 0~1");
                if (c.CritMul < 1) e.Add($"{w}: crit_mul < 1");
                if (c.MoveSpeed <= 0) e.Add($"{w}: move_speed ≤ 0");
                if (c.RegenRate < 0 || c.RegenRate > 1) e.Add($"{w}: regen_rate 는 0~1");
                foreach (var s in c.StartItems)
                {
                    if (!d.Items.TryGetValue(s.ItemId, out var it)) e.Add($"{w}: start_items 의 아이템 {s.ItemId} 없음");
                    else if (it.Type == ItemType.Weapon) e.Add($"{w}: start_items 에 무기 {s.ItemId} — 무기는 start_weapon 으로");
                    else if (s.Count < 1 || s.Count > it.Stack) e.Add($"{w}: start_items 아이템 {s.ItemId} 개수 {s.Count} (1~{it.Stack})");
                }

                if (!d.Items.TryGetValue(c.StartWeapon, out var sw)) e.Add($"{w}: start_weapon {c.StartWeapon} 없음");
                else if (sw.Type != ItemType.Weapon || !d.Families.ContainsKey(sw.Family)) e.Add($"{w}: start_weapon {c.StartWeapon} 은 계열 있는 무기가 아님");

                // 경험치표: 1 ~ max_level-1 이 빠짐없이
                for (int lv = 1; lv < c.MaxLevel; lv++)
                    if (d.ExpToNext(lv) <= 0) e.Add($"exp.csv: 레벨 {lv} → {lv + 1} 필요량 없음 (만렙 {c.MaxLevel})");
            }

            // 요괴병기 계열
            if (d.Families.Count == 0) e.Add("families.csv: 계열이 하나도 없음");
            foreach (var f in d.Families.Values)
            {
                string w = $"families.csv 계열 {f.Id}";
                if (f.Id < 1 || f.Id > 9) e.Add($"{w}: id 는 1~9 (무기 ID 첫 자리)");
                if (f.AtkMul <= 0 || f.HpMul <= 0 || f.MoveMul <= 0) e.Add($"{w}: atk_mul/hp_mul/move_mul > 0");
                if (f.DefAdd < 0 || f.CritAdd < 0 || f.CritAdd > 1) e.Add($"{w}: def_add ≥ 0, crit_add 0~1");
                if (f.AttackInterval <= 0 || f.AttackRange <= 0) e.Add($"{w}: attack_interval/attack_range > 0");
                if (!d.Items.Values.Any(i => i.Type == ItemType.Weapon && i.Family == f.Id)) e.Add($"{w}: 이 계열 무기가 items.csv 에 없음");
            }

            // 경험치
            var seenLv = new HashSet<int>();
            long prev = 0;
            foreach (var r in d.ExpRows)
            {
                if (!seenLv.Add(r.Level)) e.Add($"exp.csv: 레벨 {r.Level} 중복");
                if (r.Need <= 0) e.Add($"exp.csv: 레벨 {r.Level} need ≤ 0");
                if (r.Need < prev) e.Add($"exp.csv: 레벨 {r.Level} need {r.Need} 가 앞 레벨({prev})보다 작음");
                prev = r.Need;
            }

            // 스킬
            foreach (var s in d.Skills.Values)
            {
                string w = $"skills.csv 스킬 {s.Id}";
                if (s.Coef < 0 || s.Flat < 0 || s.Mp < 0 || s.Cooldown < 0 || s.Cast < 0) e.Add($"{w}: 음수 값");
                // #45 (12-03): 원작 요괴병기 스킬(9자리 ID — skills.csv 생성 행 · skills_tree.csv)은 원작 설명이 있어야 함 (말풍선 표시, gen_weapon_skills.skill_desc)
                if (s.User == SkillUser.Player && s.Id >= 100000000 && s.Desc.Length == 0) e.Add($"{w}: 원작 스킬인데 설명(desc)이 비어 있음");
                if (!s.Usable) continue;   // 패시브 · 형태 전환 자체는 판정 값 없음 (형태 전용 스킬은 #23 부터 씀 → 판정 값 검사)
                if (s.Form == 1 && !Rules.WeaponFormRules.FormOnlyId(s.Id)) e.Add($"{w}: form 1(형태 전용)인데 원작 번호 규칙(번호 % 1000만 ≥ 10만)과 안 맞음");
                if (s.Shape == SkillShape.Single && s.Range <= 0) e.Add($"{w}: single 인데 range ≤ 0");
                if (s.Shape == SkillShape.Circle && s.Radius <= 0) e.Add($"{w}: circle 인데 radius ≤ 0");
                if (s.Shape == SkillShape.Line && (s.Range <= 0 || s.Radius <= 0)) e.Add($"{w}: line 인데 range·radius(폭) ≤ 0");
                foreach (var h in s.Hits) if (h < 0 || h > 10) e.Add($"{w}: hits {h} 는 0~10초");
            }
            foreach (var kv in d.WeaponSkills)
            {
                if (!d.Items.TryGetValue(kv.Key, out var wi) || wi.Type != ItemType.Weapon) e.Add($"weapon_skills.csv: 무기 {kv.Key} 없음");
                foreach (var sid in kv.Value)
                    if (sid != 0 && (!d.Skills.TryGetValue(sid, out var ws) || ws.User != SkillUser.Player)) e.Add($"weapon_skills.csv: 무기 {kv.Key} 스킬 {sid} 없음(또는 플레이어 스킬 아님)");
            }

            // 아이템
            foreach (var i in d.Items.Values)
            {
                string w = $"items.csv 아이템 {i.Id}";
                if (i.Stack < 1) e.Add($"{w}: stack < 1");
                if (i.IsEquipment && i.Stack != 1) e.Add($"{w}: 장비는 stack 1");
                if (i.Type == ItemType.Consumable && i.Hp <= 0 && i.Mp <= 0) e.Add($"{w}: 소비 아이템인데 효과(hp/mp) 없음");
                if (i.Crit < 0 || i.Crit > 1) e.Add($"{w}: crit 는 0~1");
                if (i.Type == ItemType.Weapon)
                {
                    if (!d.Families.ContainsKey(i.Family)) e.Add($"{w}: 무기 family {i.Family} 가 families.csv 에 없음");
                    else if (i.Id < 10000 || i.Id > 99999 || i.Id / 10000 != i.Family)
                        e.Add($"{w}: 원작 요괴병기 번호(5자리, 첫 자리 = 계열)와 family {i.Family} 가 다름");
                }
                else if (i.Family != 0) e.Add($"{w}: 무기가 아닌데 family {i.Family}");
                if (i.Type == ItemType.Cube && !d.Cubes.ContainsKey(i.Id)) e.Add($"{w}: 큐브인데 cubes.csv 에 없음");
                if (i.Type == ItemType.Soul && !d.Souls.ContainsKey(i.Id)) e.Add($"{w}: 요혼인데 souls.csv 에 없음");
                if (i.Type == ItemType.Cube && i.Stack != 1) e.Add($"{w}: 큐브는 stack 1 (원작 max=1, 칸마다 충전량이 다름)");
                // 원작 정의 열 (2026-11-28 CONV, tools/data/gen_items.py). arm_items.csv 행은 origin 이 아이콘 표(ItemIcons)에 있어 여기선 빈 값
                if (i.Origin.Length > 0)
                {
                    if (i.Origin != "KR" && i.Origin != "CN" && i.Origin != "RM") e.Add($"{w}: origin '{i.Origin}' 은 KR/CN/RM");
                    else if (i.Origin == "RM" ? i.OrigId != 0 : i.OrigId <= 0) e.Add($"{w}: orig_id {i.OrigId} (원작 출신은 원작 번호, 리메이크 전용 RM 은 0)");
                    if (i.Phase != 1 && i.Phase != 2) e.Add($"{w}: phase {i.Phase} 는 1(1차)/2(2차)");
                    if (i.Origin == "CN" && i.Phase != 2 && i.Type != ItemType.Weapon) e.Add($"{w}: 중국판 출신인데 phase {i.Phase} (2차 = 중국판 전용)");
                }
                if (i.Kind < 0 || i.Price < 0 || i.Level < 0 || i.Gender < 0 || i.Gender > 2 || i.SetId < 0) e.Add($"{w}: kind·price·level·set ≥ 0, gender 0~2");
                // 소마의 진 · 인(분류 19 · 20)은 겹침 허용 (피드백 14, 2026-11-30 사용자 결정 — 강화 · 옵션 칸은 서버가 안 겹침)
                if ((i.Type == ItemType.Costume || i.Type == ItemType.Gear) && i.Kind != 19 && i.Kind != 20 && i.Stack != 1) e.Add($"{w}: 원작 의상·장비는 stack 1 (소마 제외)");
                if ((i.Type == ItemType.Costume || i.Type == ItemType.Gear || i.Type == ItemType.Etc) && (i.Hp != 0 || i.Mp != 0 || i.Atk != 0 || i.Def != 0 || i.Crit != 0))
                    e.Add($"{w}: {i.Type} 는 리메이크 효과 열이 0 이어야 함 (원작 능력치는 attr 원문 — 장비 체계가 생길 때 옮김)");
            }

            // 큐브·요혼 (원작 list_cube.xml / 요혼 아이템 — 14-큐브_요혼.md)
            foreach (var c in d.Cubes.Values)
            {
                string w = $"cubes.csv 큐브 {c.Id}";
                if (!d.Items.TryGetValue(c.Id, out var ci) || ci.Type != ItemType.Cube) e.Add($"{w}: items.csv 에 type=cube 로 없음");
                if (c.SoulMax <= 0) e.Add($"{w}: soulmax ≤ 0");
                if (!c.Arms.Any(a => a != 0)) e.Add($"{w}: 후보 요괴병기가 없음");
                foreach (var a in c.Arms)
                    if (a != 0 && (!d.Items.TryGetValue(a, out var ai) || ai.Type != ItemType.Weapon)) e.Add($"{w}: 후보 {a} 가 items.csv 무기가 아님");
                if (c.Origin != "KR" && c.Origin != "CN") e.Add($"{w}: origin 은 KR/CN");
            }
            foreach (var s in d.Souls.Values)
            {
                string w = $"souls.csv 요혼 {s.ItemId}";
                if (!d.Items.TryGetValue(s.ItemId, out var si) || si.Type != ItemType.Soul) e.Add($"{w}: items.csv 에 type=soul 로 없음");
                if (s.Units <= 0) e.Add($"{w}: units ≤ 0");
                if (s.Units > 1 && GhostX.Shared.Rules.CubeRules.LowerSoul(d, s.ItemId) == null) e.Add($"{w}: 순도 낮추기 대상(units {s.Units / 100}) 요혼이 없음");
                if (s.Origin != "KR" && s.Origin != "CN") e.Add($"{w}: origin 은 KR/CN");
            }

            // 몬스터 + 드롭
            foreach (var (model, list) in d.MonsterAttacks)
            {
                foreach (var a in list)
                {
                    string w = $"monster_attacks.csv {model}#{a.No}";
                    if (a.No < 1) e.Add($"{w}: no ≥ 1");
                    if (a.Sign < 0 || a.Len <= 0) e.Add($"{w}: sign ≥ 0, len > 0");
                    if (a.Hits.Count == 0) e.Add($"{w}: hits 가 비어 있음");
                    foreach (var h in a.Hits) if (h < 0 || h > a.Len) e.Add($"{w}: hit {h} 가 0~len({a.Len}) 밖");
                }
                if (!d.Monsters.Values.Any(m => m.Model == model)) e.Add($"monster_attacks.csv: 모델 {model} 을 쓰는 몬스터가 monsters.csv 에 없음");
            }

            foreach (var m in d.Monsters.Values)
            {
                string w = $"monsters.csv 몬스터 {m.Id}";
                if (m.Level < 1) e.Add($"{w}: level < 1");
                if (m.Hp <= 0 || m.Atk < 0 || m.Def < 0) e.Add($"{w}: hp > 0, atk/def ≥ 0");
                if (m.AttackInterval <= 0 || m.AttackRange <= 0 || m.MoveSpeed <= 0) e.Add($"{w}: attack_interval/attack_range/move_speed > 0");
                if (m.AggroRange < m.AttackRange) e.Add($"{w}: aggro_range({m.AggroRange}) < attack_range({m.AttackRange})");
                if (m.Exp < 0) e.Add($"{w}: exp < 0");
                if (m.GoldMin < 0 || m.GoldMax < m.GoldMin) e.Add($"{w}: gold_min ≤ gold_max, 0 이상");
                if (m.BpMin < 0 || m.BpMax < m.BpMin) e.Add($"{w}: bp_min ≤ bp_max, 0 이상");
                if (m.Respawn < 0) e.Add($"{w}: respawn < 0");
                // 원작 정의 열 (2026-11-28 CONV, tools/data/gen_monsters.py)
                if (m.Size <= 0) e.Add($"{w}: size ≤ 0");
                if (m.Origin.Length > 0)
                {
                    if (m.Origin != "KR" && m.Origin != "CN") e.Add($"{w}: origin '{m.Origin}' 은 KR/CN");
                    if (m.OrigId <= 0) e.Add($"{w}: orig_id {m.OrigId} (원작 번호)");
                    if (m.Phase != (m.Origin == "CN" ? 2 : 1)) e.Add($"{w}: phase {m.Phase} — KR 출신 1(1차), CN 출신 2(2차)");
                }
                if (m.SkillId != 0)
                {
                    if (!d.Skills.TryGetValue(m.SkillId, out var sk)) e.Add($"{w}: skill {m.SkillId} 없음");
                    else if (sk.User != SkillUser.Monster) e.Add($"{w}: skill {m.SkillId} 는 몬스터용(user=monster)이 아님");
                }
                foreach (var g in m.Drops)
                {
                    string gw = $"drops.csv 몬스터 {m.Id} 그룹 {g.Group}";
                    if (g.Chance <= 0 || g.Chance > 1) e.Add($"{gw}: chance 는 0 초과 1 이하");
                    if (g.TotalWeight <= 0) e.Add($"{gw}: weight 합이 0");
                    var dupItems = g.Entries.GroupBy(x => x.ItemId).Where(x => x.Count() > 1).Select(x => x.Key).ToList();
                    foreach (var di in dupItems) e.Add($"{gw}: 아이템 {di} 이 같은 그룹에 두 번");
                    foreach (var en in g.Entries)
                    {
                        string ew = $"drops.csv:{en.Line}";
                        if (!d.Items.TryGetValue(en.ItemId, out var it)) e.Add($"{ew}: 아이템 {en.ItemId} 없음");
                        else if (en.Count < 1 || en.Count > it.Stack) e.Add($"{ew}: count {en.Count} (1~{it.Stack})");
                        else if (en.CountMax < en.Count || en.CountMax > it.Stack) e.Add($"{ew}: count_max {en.CountMax} ({en.Count}~{it.Stack})");
                        if (en.Weight <= 0) e.Add($"{ew}: weight ≤ 0");
                    }
                }
            }

            // 맵 + 스폰
            if (!d.Maps.Values.Any(m => m.Kind == MapKind.Town)) e.Add("maps.csv: 마을(town) 맵이 없음");
            foreach (var m in d.Maps.Values)
            {
                if (m.MaxPlayers < 1) e.Add($"maps.csv 맵 {m.Id}: max_players < 1");
                if (m.Kind == MapKind.Town && m.Spawns.Count > 0) e.Add($"maps.csv 맵 {m.Id}: 마을에 몬스터 스폰이 있음");
                if (m.PortalRadius < 0) e.Add($"maps.csv 맵 {m.Id}: portal_radius < 0");
                if (m.Kind == MapKind.Dungeon && m.PortalRadius > 0) e.Add($"maps.csv 맵 {m.Id}: 던전에는 포털을 두지 않음 (마을 포털에서 입장)");            }
            foreach (var s in d.Spawns)
            {
                string w = $"spawns.csv 스폰 {s.Id}";
                if (!d.Monsters.ContainsKey(s.MonsterId)) e.Add($"{w}: 몬스터 {s.MonsterId} 없음");
                if (s.Count < 1) e.Add($"{w}: count < 1");
                if (s.Radius < 0) e.Add($"{w}: radius < 0");
                if (s.Respawn < 0) e.Add($"{w}: respawn < 0");
            }

            // NPC (npcs.csv · npc_dialogs.csv · npc_shops.csv) + NPC 기능 표 — GameData.Npc.cs (25-NPC_기능.md)
            GameData.ValidateNpcs(d, e);

            GameData.ValidateWeaponLevels(d, e);   // 요괴병기 레벨·경험치 (GameData.WeaponLevel.cs)
            GameData.ValidateArmMenu(d, e);        // 요괴병기 메뉴 생성·합성 (GameData.ArmMenu.cs)
            GameData.ValidateSkillTrees(d, e);     // 요괴병기 스킬 트리 (GameData.SkillTree.cs)
            GameData.ValidateQuests(d, e);         // 퀘스트 (GameData.Quest.cs)
            GameData.ValidatePassiveTree(d, e);    // 캐릭터 패시브 트리 (GameData.PassiveTree.cs — 29-캐릭터_패시브_트리.md)
            GameData.ValidateEquip(d, e);          // 장비 고정 옵션 · 세트 · 명예칭호 · 스탯 포인트 (GameData.Equip.cs — 28 문서)
            GameData.ValidateMissions(d, e);       // 미션 (GameData.Mission.cs — 30-미션_진행.md)
            GameData.ValidateTuning(d, e);         // 조정값 · 요괴병기 패시브 수치 (GameData.Tuning.cs — 09-결정_적용_수치.md)
            return e;
        }
    }
}
