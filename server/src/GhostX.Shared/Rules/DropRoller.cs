using System;
using System.Collections.Generic;
using GhostX.Shared.Data;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 드롭 굴림 (설계 06 §6-6): 몬스터마다 그룹 여러 개. 그룹마다 chance 로 한 번 굴리고, 나오면 그룹 안에서 weight 로 1개.
    /// 골드는 gold_min~max 따로. 난수는 주입 (서버 = 인스턴스 난수, 테스트 = 고정 시드).
    /// 운영값 적용 순서 (설계 06 §4-8): CSV 기본값 → live_override(몬스터별 drop.{몬스터}.g{그룹} 이 있으면 그 값) → 전체 배율(drop.mult).
    /// goldMul (gold.mult).
    /// </summary>
    public static class DropRoller
    {
        public static List<ItemStack> Roll(MonsterDef m, Random rng, float chanceMul = 1f, Func<int, float?>? groupChance = null)
        {
            var result = new List<ItemStack>();
            foreach (var g in m.Drops)
            {
                var over = groupChance?.Invoke(g.Group);
                var chance = (over ?? g.Chance) * chanceMul;
                if (chance <= 0 || g.TotalWeight <= 0) continue;
                if (chance < 1f && rng.NextDouble() >= chance) continue;

                var pick = rng.Next(g.TotalWeight);
                foreach (var e in g.Entries)
                {
                    if (pick < e.Weight)
                    {
                        // 원작 수량 범위 (drops.csv count~count_max, 2026-11-28 CONV). 범위가 없으면 난수를 더 쓰지 않음 (예전 시드 결과 그대로)
                        var count = e.CountMax > e.Count ? rng.Next(e.Count, e.CountMax + 1) : e.Count;
                        result.Add(new ItemStack { ItemId = e.ItemId, Count = count });
                        break;
                    }
                    pick -= e.Weight;
                }
            }
            return result;
        }

        public static int RollGold(MonsterDef m, Random rng, float goldMul = 1f)
        {
            if (m.GoldMax <= 0) return 0;
            var g = rng.Next(m.GoldMin, m.GoldMax + 1);
            return (int)Math.Round(g * Math.Max(0f, goldMul), MidpointRounding.AwayFromZero);
        }

        /// <summary>
        /// 처치 BP: [min, max] 균등 랜덤 × 운영 배율 (2026-11-25 사용자 결정: PvP 없음, BP = 사냥).
        /// min·max 는 monsters.csv bp_min/bp_max 또는 운영값 bp.{몬스터}.min/max. 서버 난수만
        /// </summary>
        public static int RollBp(int min, int max, Random rng, float bpMul = 1f)
        {
            if (max <= 0 || max < min) return 0;
            var b = rng.Next(Math.Max(0, min), max + 1);
            return (int)Math.Round(b * Math.Max(0f, bpMul), MidpointRounding.AwayFromZero);
        }

        /// <summary>골드를 n 명에게 균등 (나머지는 첫 사람 = 막타)</summary>
        public static int[] Split(int gold, int n)
        {
            if (n <= 0) return Array.Empty<int>();
            var each = gold / n;
            var arr = new int[n];
            for (int i = 0; i < n; i++) arr[i] = each;
            arr[0] += gold - each * n;
            return arr;
        }
    }
}
