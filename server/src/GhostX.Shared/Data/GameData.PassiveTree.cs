using System.Collections.Generic;
using System.Linq;

namespace GhostX.Shared.Data
{
    /// <summary>
    /// 캐릭터 패시브 한 칸 (data/passive_skills.csv — 원작 interface/passiveskill.xml, tools/data/gen_passive_tree.py 가 만듦).
    /// 근거 01.Rebuild/03.원작_동작_분석/29-캐릭터_패시브_트리.md
    /// </summary>
    public sealed class PassiveSkillDef
    {
        /// <summary>원작 INDEX 1000001~</summary>
        public int Id { get; set; }
        public string Name { get; set; } = "";
        /// <summary>아이콘 = skill_icon 56×50 칸 (원작 POS "열 행", 행 20~ = skill_icon1)</summary>
        public int IconCol { get; set; }
        public int IconRow { get; set; }
        /// <summary>창 칸 BTNnn (passive_skill_tree.xml ID_PASSIVETREE_SPR_BTNnn) = Id − 1000001</summary>
        public int Btn { get; set; }
        /// <summary>선행 패시브 (0 = 없음)와 그 레벨</summary>
        public int ReqSkill { get; set; }
        public int ReqSkillLevel { get; set; }
        /// <summary>캐릭터 레벨 (원작 REQLEV)</summary>
        public int ReqLevel { get; set; }
        /// <summary>지금까지 쓴 포인트 (원작 REQPOINT "포인트사용 %d이상 필요")</summary>
        public int ReqPoint { get; set; }
        public int MaxLevel { get; set; }
        /// <summary>레벨당 소모 포인트 (원작 CONSUMEPOINT — 전부 1)</summary>
        public int Cost { get; set; }
        /// <summary>1 = 한국판(1차) · 2 = 중국판 추가(2차)</summary>
        public int Phase { get; set; }
        public string Explain { get; set; } = "";
        public string[] LevelExplain { get; set; } = System.Array.Empty<string>();
        /// <summary>레벨 1~MaxLevel 의 효과 (인덱스 0 = 레벨 1)</summary>
        public List<PassiveEffectDef> Levels { get; } = new List<PassiveEffectDef>();
        /// <summary>무기형태 최종 마스터리 (효과 17 — "궁극 스킬은 하나만", 원작 0xd4c −7)</summary>
        public bool IsMastery => Levels.Any(l => l.Effect == 17);
    }

    /// <summary>패시브 한 레벨의 효과 (data/passive_effects.csv — 원작 passiveskillmap.xml)</summary>
    public sealed class PassiveEffectDef
    {
        /// <summary>원작 효과 번호 = 캐릭터 스킬 번호 (character_skill.skill_id 로 저장, 요괴병기 트리 REQPASSKILL 이 가리킴)</summary>
        public int MapId { get; set; }
        public int Passive { get; set; }
        public int Level { get; set; }
        /// <summary>종류 1~21 (Rules.PassiveEffect)</summary>
        public int Effect { get; set; }
        public int Value { get; set; }
        public int Value2 { get; set; }
        /// <summary>원작 계열 1 세검 · 2 이도 · 3 도 · 5 장착 · 0 공통 (리메이크 families.csv id 와 같음)</summary>
        public int Family { get; set; }
    }

    public sealed partial class GameData
    {
        /// <summary>패시브 INDEX → 정의 (passive_skills.csv)</summary>
        public Dictionary<int, PassiveSkillDef> Passives { get; } = new Dictionary<int, PassiveSkillDef>();
        /// <summary>효과 번호(캐릭터 스킬 번호) → 효과 (passive_effects.csv)</summary>
        public Dictionary<int, PassiveEffectDef> PassiveEffects { get; } = new Dictionary<int, PassiveEffectDef>();

        static void LoadPassiveTree(GameData d, Dictionary<string, string> texts)
        {
            foreach (var r in Table(texts, "passive_skills.csv").Rows)
            {
                var p = new PassiveSkillDef
                {
                    Id = r.Int("id"), Name = r.Str("name"), IconCol = r.Int("col"), IconRow = r.Int("row"), Btn = r.Int("btn"),
                    ReqSkill = r.Int("req_skill"), ReqSkillLevel = r.Int("req_skill_level"), ReqLevel = r.Int("req_level"), ReqPoint = r.Int("req_point"),
                    MaxLevel = r.Int("max_level"), Cost = r.Int("cost"), Phase = r.Int("phase"), Explain = r.Str("explain"),
                    LevelExplain = r.Str("lev_explain").Split('|'),
                };
                if (d.Passives.ContainsKey(p.Id)) { d.LoadIssues.Add($"{r.Where}: 패시브 {p.Id} 중복"); continue; }
                d.Passives[p.Id] = p;
            }
            foreach (var r in Table(texts, "passive_effects.csv").Rows)
            {
                var e = new PassiveEffectDef
                {
                    MapId = r.Int("map_id"), Passive = r.Int("passive"), Level = r.Int("level"), Effect = r.Int("effect"),
                    Value = r.Int("value"), Value2 = r.Int("value2"), Family = r.Int("family"),
                };
                if (d.PassiveEffects.ContainsKey(e.MapId)) { d.LoadIssues.Add($"{r.Where}: 효과 번호 {e.MapId} 중복"); continue; }
                if (!d.Passives.TryGetValue(e.Passive, out var p)) { d.LoadIssues.Add($"{r.Where}: 패시브 {e.Passive} 가 passive_skills.csv 에 없음"); continue; }
                d.PassiveEffects[e.MapId] = e;
                p.Levels.Add(e);
            }
            foreach (var p in d.Passives.Values) p.Levels.Sort((a, b) => a.Level.CompareTo(b.Level));
        }

        /// <summary>패시브 트리 표 검사 (GameDataValidator 가 부름)</summary>
        internal static void ValidatePassiveTree(GameData d, List<string> e)
        {
            if (d.Passives.Count == 0) e.Add("passive_skills.csv: 패시브가 없음 → python -I tools/data/gen_passive_tree.py");
            foreach (var p in d.Passives.Values)
            {
                string w = $"passive_skills.csv 패시브 {p.Id} {p.Name}";
                if (p.Levels.Count != p.MaxLevel) e.Add($"{w}: 효과 {p.Levels.Count}줄 ≠ 최대 레벨 {p.MaxLevel}");
                for (int i = 0; i < p.Levels.Count; i++)
                    if (p.Levels[i].Level != i + 1) e.Add($"{w}: 효과 레벨 {p.Levels[i].Level} 이 {i + 1} 번째");
                if (p.Cost < 1) e.Add($"{w}: 소모 포인트 {p.Cost}");
                if (p.Btn != p.Id - 1000001) e.Add($"{w}: 창 칸 {p.Btn} ≠ INDEX − 1000001");
                if (p.ReqSkill != 0)
                {
                    if (!d.Passives.TryGetValue(p.ReqSkill, out var q)) e.Add($"{w}: 선행 패시브 {p.ReqSkill} 없음");
                    else
                    {
                        if (p.ReqSkillLevel < 1 || p.ReqSkillLevel > q.MaxLevel) e.Add($"{w}: 선행 레벨 {p.ReqSkillLevel} (1~{q.MaxLevel})");
                        if (q.Phase > p.Phase) e.Add($"{w}: 1차 패시브가 2차 패시브 {q.Id} 를 선행으로 가짐");
                    }
                }
                foreach (var l in p.Levels)
                    if (l.Effect < 1 || l.Effect > 21) e.Add($"{w}: 효과 종류 {l.Effect} (1~21)");
            }
        }
    }
}
