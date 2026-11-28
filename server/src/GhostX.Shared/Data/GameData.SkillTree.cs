using System.Collections.Generic;
using System.Linq;

namespace GhostX.Shared.Data
{
    /// <summary>
    /// 요괴병기 스킬 트리 한 칸 (data/skill_trees.csv — 원작 interface/petskilltree.xml &lt;PETSKILL&gt;, tools/data/gen_skill_tree.py 가 만듦).
    /// 근거 01.Rebuild/03.원작_동작_분석/21-요괴병기_스킬트리.md
    /// </summary>
    public sealed class SkillTreeNodeDef
    {
        public int TreeId { get; set; }
        /// <summary>창 안 칸 번호 1~6 (원작 NODEINDEX — 위치는 SkillTreeRules.NodePos)</summary>
        public int Node { get; set; }
        public int SkillId { get; set; }
        /// <summary>선행 스킬 (원작 REQSKILL) — 배우려면 그 칸의 지금 스킬이 이것이어야 함. 0 = 칸이 비어 있어야 함</summary>
        public int ReqSkill { get; set; }
        /// <summary>요괴병기 레벨 (원작 REQLEV)</summary>
        public int ReqLevel { get; set; }
        /// <summary>소모 포인트 (원작 CONSUMEPOINT)</summary>
        public int Cost { get; set; }
        /// <summary>선행 캐릭터 스킬 (원작 REQPASSKILL 80X170001 = 무기형태 최종 마스터리 — 0 = 없음)</summary>
        public int ReqPassive { get; set; }
    }

    /// <summary>요괴병기 스킬 칸 하나의 트리 (data/weapon_skill_trees.csv — 원작 petskillslot.xml SLOT)</summary>
    public sealed class WeaponTreeSlot
    {
        public int TreeId { get; set; }
        /// <summary>원작 VISIBLE: false(0) = 기본 스킬(weapon_skills.csv)이 트리 1번 칸 · true(1) = 기본 스킬 없음, 트리에서 배워야 생김</summary>
        public bool NoBase { get; set; }
    }

    public sealed partial class GameData
    {
        /// <summary>트리 id → 칸 목록 (칸 번호 순)</summary>
        public Dictionary<int, List<SkillTreeNodeDef>> SkillTrees { get; } = new Dictionary<int, List<SkillTreeNodeDef>>();
        /// <summary>요괴병기 id → 스킬 칸 1~8 의 트리 (인덱스 0~7, 트리 없는 칸 = null)</summary>
        public Dictionary<int, WeaponTreeSlot?[]> WeaponSkillTrees { get; } = new Dictionary<int, WeaponTreeSlot?[]>();

        static void LoadSkillTrees(GameData d, Dictionary<string, string> texts)
        {
            foreach (var r in Table(texts, "skill_trees.csv").Rows)
            {
                var n = new SkillTreeNodeDef
                {
                    TreeId = r.Int("tree_id"), Node = r.Int("node"), SkillId = r.Int("skill_id"), ReqSkill = r.Int("req_skill"),
                    ReqLevel = r.Int("req_level"), Cost = r.Int("cost"), ReqPassive = r.Int("req_passive"),
                };
                if (!d.SkillTrees.TryGetValue(n.TreeId, out var list)) d.SkillTrees[n.TreeId] = list = new List<SkillTreeNodeDef>();
                if (list.Any(x => x.Node == n.Node)) { d.LoadIssues.Add($"{r.Where}: 트리 {n.TreeId} 칸 {n.Node} 중복"); continue; }
                if (list.Any(x => x.SkillId == n.SkillId)) { d.LoadIssues.Add($"{r.Where}: 트리 {n.TreeId} 스킬 {n.SkillId} 중복"); continue; }
                list.Add(n);
            }
            foreach (var l in d.SkillTrees.Values) l.Sort((a, b) => a.Node.CompareTo(b.Node));

            foreach (var r in Table(texts, "weapon_skill_trees.csv").Rows)
            {
                int w = r.Int("weapon_id"), slot = r.Int("slot");
                if (slot < 1 || slot > 8) { d.LoadIssues.Add($"{r.Where}: slot {slot} 은 1~8"); continue; }
                if (!d.WeaponSkillTrees.TryGetValue(w, out var arr)) d.WeaponSkillTrees[w] = arr = new WeaponTreeSlot?[8];
                if (arr[slot - 1] != null) { d.LoadIssues.Add($"{r.Where}: 요괴병기 {w} 칸 {slot} 중복"); continue; }
                arr[slot - 1] = new WeaponTreeSlot { TreeId = r.Int("tree_id"), NoBase = r.Int("visible") != 0 };
            }
        }

        /// <summary>요괴병기 스킬 칸(0~7)의 트리. 없으면 null</summary>
        public List<SkillTreeNodeDef>? TreeOf(int weaponId, int slotIndex)
        {
            if (slotIndex < 0 || slotIndex > 7 || !WeaponSkillTrees.TryGetValue(weaponId, out var arr) || arr[slotIndex] == null) return null;
            return SkillTrees.TryGetValue(arr[slotIndex]!.TreeId, out var t) ? t : null;
        }

        /// <summary>스킬 트리 표 검사 (GameDataValidator 가 부름)</summary>
        internal static void ValidateSkillTrees(GameData d, List<string> e)
        {
            foreach (var t in d.SkillTrees)
            {
                string w = $"skill_trees.csv 트리 {t.Key}";
                var ids = new HashSet<int>(t.Value.Select(n => n.SkillId));
                if (t.Value.Count(n => n.ReqSkill == 0) < 1) e.Add($"{w}: 선행 스킬 없는 첫 칸이 없음");
                foreach (var n in t.Value)
                {
                    if (n.Node < 1 || n.Node > 6) e.Add($"{w}: 칸 번호 {n.Node} 는 1~6 (원작 창 한 칸 = 6자리)");
                    if (!d.Skills.TryGetValue(n.SkillId, out var s) || s.User != SkillUser.Player) e.Add($"{w}: 스킬 {n.SkillId} 가 skills.csv·skills_tree.csv 에 없음 → python -I tools/data/gen_skill_tree.py");
                    if (n.ReqSkill != 0 && !ids.Contains(n.ReqSkill)) e.Add($"{w}: {n.SkillId} 의 선행 스킬 {n.ReqSkill} 이 트리에 없음");
                    if (n.ReqLevel < 0 || n.ReqLevel > WeaponMaxLevel) e.Add($"{w}: {n.SkillId} 레벨 {n.ReqLevel} (0~{WeaponMaxLevel})");
                    if (n.Cost < 0) e.Add($"{w}: {n.SkillId} 소모 포인트 음수");
                }
            }
            foreach (var kv in d.WeaponSkillTrees)
            {
                string w = $"weapon_skill_trees.csv 요괴병기 {kv.Key}";
                if (!d.Items.TryGetValue(kv.Key, out var it) || it.Type != ItemType.Weapon) e.Add($"{w}: items.csv 무기가 아님");
                d.WeaponSkills.TryGetValue(kv.Key, out var baseSlots);
                for (int i = 0; i < 8; i++)
                {
                    var s = kv.Value[i];
                    if (s == null) continue;
                    if (!d.SkillTrees.TryGetValue(s.TreeId, out var nodes)) { e.Add($"{w}: 칸 {i + 1} 트리 {s.TreeId} 가 skill_trees.csv 에 없음"); continue; }
                    int b = baseSlots != null ? baseSlots[i] : 0;
                    if (s.NoBase && b != 0) e.Add($"{w}: 칸 {i + 1} 은 기본 스킬 없음(visible 1)인데 weapon_skills.csv 에 {b}");
                }
            }
        }
    }
}
