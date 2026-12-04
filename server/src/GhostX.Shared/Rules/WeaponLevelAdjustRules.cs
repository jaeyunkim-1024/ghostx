using System;
using System.Collections.Generic;
using System.Linq;
using GhostX.Shared.Data;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 요괴병기 레벨 내리기 (2026-12-05 사용자 결정 — 12-04 캐릭터 레벨을 내릴 때 요괴병기 레벨을 놓침, 01.Rebuild/00.설계/미션별_적정_레벨.md §8).
    /// 원작엔 레벨이 내려가는 일이 없어 원작 규칙에 가장 가까운 처리로 정함:
    ///   - C = 캐릭터 레벨(내린 뒤), base = 원작 얻을 때 레벨(weapon_levels.csv base_level).
    ///   - 목표 = min(지금, max(C, base)) — 경험치로 오른 몫은 캐릭터 레벨까지(원작 16 문서 「캐릭터와 비슷한 속도」), 원작에 없는 「기본 레벨보다 낮은 요괴병기」는 만들지 않음.
    ///   - 데리고 다니는 칸(장비 칸 0 활성 · 3 · 4 대기)에 있으면 목표를 C + 4 이하로 더 자름 (원작 s_01898 ArmMenuRules.CanCarry — 칸에 있는 건 제한 안에 둠).
    ///     창고 · 가방은 기본 레벨이 C + 4 를 넘어도 그대로 (원작에서 그 요괴병기를 얻은 상태와 같음 — 꺼낼 때 원작 규칙이 막음).
    ///   - 내리면 레벨 안 경험치 0 (캐릭터를 내릴 때 백수의왕사자 경험치 0 과 같은 방식).
    ///   - 요괴병기 스킬트리: 배운 스킬의 쓴 포인트가 새 레벨 포인트(레벨 ÷ 4)보다 많거나, 요구 레벨이 새 레벨보다 높은 스킬이 있으면
    ///     초기화(원작 「요괴병기 스킬의 재계약」과 같은 결과 — 전부 기본). 아니면 그대로.
    ///   - 진화는 되돌리지 않음 (진화 결과 병기의 레벨만 내림). 공격 배율 · 힘기체속인은 레벨에서 바로 계산돼 따로 저장된 값 없음.
    /// </summary>
    public static class WeaponLevelAdjustRules
    {
        public sealed class Plan
        {
            public int FromLevel;
            public int Level;
            public long Exp;
            public bool SkillsReset;
            /// <summary>스킬 초기화 이유 (없으면 빈 문자열)</summary>
            public string SkillWhy = "";
        }

        /// <summary>데리고 다니는 칸(장비 container 1 안 칸 0 · 3 · 4)인지</summary>
        public static bool IsCarrySlot(int container, int slot) =>
            container == 1 && (slot == BagPlanner.EquipWeapon || slot == BagPlanner.WeaponWait1 || slot == BagPlanner.WeaponWait2);

        /// <summary>목표 레벨 (내리지 않으면 지금 레벨 그대로)</summary>
        public static int Target(GameData d, int charLevel, int weaponId, int armLevel, bool carried)
        {
            if (charLevel < 1) throw new ArgumentOutOfRangeException(nameof(charLevel), "캐릭터 레벨은 1 이상");
            int cur = WeaponExpRules.LevelOf(d, weaponId, armLevel);
            int bas = d.WeaponLevels.TryGetValue(weaponId, out var w) ? w.BaseLevel : 1;
            int t = Math.Min(cur, Math.Max(charLevel, bas));
            if (carried)
            {
                int cap = charLevel + 4;   // ArmMenuRules.CanCarry: 요괴병기 레벨 < 캐릭터 + 5
                while (cap > 1 && !ArmMenuRules.CanCarry(charLevel, cap)) cap--;
                t = Math.Min(t, cap);
            }
            return Math.Max(1, t);
        }

        /// <summary>내릴 계획. 목표가 지금 레벨 이상이면 null (이 규칙은 올리지 않음)</summary>
        public static Plan? Make(GameData d, int charLevel, int weaponId, int armLevel, long armExp, bool carried, IReadOnlyList<int>? learned)
        {
            int cur = WeaponExpRules.LevelOf(d, weaponId, armLevel);
            int t = Target(d, charLevel, weaponId, armLevel, carried);
            if (t >= cur) return null;
            var p = new Plan { FromLevel = cur, Level = t, Exp = 0 };
            if (learned != null && learned.Any(x => x != 0))
            {
                int spent = SkillTreeRules.Spent(d, weaponId, learned);
                int total = SkillTreeRules.PointsTotal(t);
                var tooHigh = HighSkills(d, weaponId, learned, t);
                if (spent > total) p.SkillWhy = $"쓴 포인트 {spent} > 레벨 {t} 포인트 {total}";
                if (tooHigh.Count > 0) p.SkillWhy += (p.SkillWhy.Length > 0 ? " · " : "") + $"요구 레벨이 {t} 보다 높은 스킬 {string.Join(", ", tooHigh)}";
                p.SkillsReset = p.SkillWhy.Length > 0;
            }
            return p;
        }

        /// <summary>배운 스킬(선행 사슬 포함) 중 요구 레벨이 level 보다 높은 스킬 번호</summary>
        public static List<int> HighSkills(GameData d, int weaponId, IReadOnlyList<int> learned, int level)
        {
            var r = new List<int>();
            for (int i = 0; i < SkillTreeRules.Slots && i < learned.Count; i++)
            {
                if (learned[i] == 0) continue;
                var tree = d.TreeOf(weaponId, i);
                if (tree == null) continue;
                int cur = learned[i];
                for (int guard = 0; cur != 0 && guard < 16; guard++)
                {
                    var n = tree.FirstOrDefault(x => x.SkillId == cur);
                    if (n == null) break;
                    if (n.ReqLevel > level) r.Add(n.SkillId);
                    cur = n.ReqSkill;
                }
            }
            return r;
        }
    }
}
