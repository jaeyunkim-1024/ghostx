using System;
using System.Collections.Generic;
using GhostX.Shared.Data;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 드롭 굴림 (설계 06 §6-6): 몬스터마다 그룹 여러 개. 그룹마다 chance 로 한 번 굴리고, 나오면 그룹 안에서 weight 로 1개.
    /// 골드는 gold_min~max 따로. 난수는 주입 (서버 = 인스턴스 난수, 테스트 = 고정 시드).
    /// 운영값 적용 순서 (설계 06 §4-8): CSV 기본값 → live_override(몬스터별 drop.{몬스터}.g{그룹} 이 있으면 그 값) → 전체 배율(drop.mult).
    /// 그룹 안 아이템 weight 도 운영값 drop.{몬스터}.g{그룹}.w{아이템} 으로 덮어씀 (#29, 0 = 드롭 안 함).
    /// goldMul (gold.mult).
    /// </summary>
    public static class DropRoller
    {
        /// <param name="allowItem">굴릴 수 있는 아이템인지 (null = 전부). 운영값 content.phase 로 2차(중국판 전용) 아이템을 빼는 데 씀 —
        /// 빠진 줄의 무게는 그룹 합에서도 빠짐 (그룹 안 다른 아이템 비율 유지). 아무것도 안 빠지면 난수 순서가 예전과 같음</param>
        /// <param name="itemWeight">#29 (2026-12-02 관리자 몬스터 드롭표): (그룹, 아이템) → 운영값 weight drop.{몬스터}.g{그룹}.w{아이템} (null = CSV weight, 0 = 드롭 안 함).
        /// 그룹 안에 덮어쓴 아이템이 하나라도 있으면 그 그룹만 실수 weight 로 고름 — 없으면 예전 정수 굴림 그대로(난수 순서 같음). 그룹 weight 합이 0 이면 그 그룹은 안 나옴</param>
        public static List<ItemStack> Roll(MonsterDef m, Random rng, float chanceMul = 1f, Func<int, float?>? groupChance = null, Func<int, bool>? allowItem = null,
            Func<int, int, double?>? itemWeight = null)
        {
            var result = new List<ItemStack>();
            foreach (var g in m.Drops)
            {
                var over = groupChance?.Invoke(g.Group);
                var chance = (over ?? g.Chance) * chanceMul;
                if (itemWeight != null && TryRollWeighted(g, rng, chance, allowItem, itemWeight, out var picked))
                {
                    if (picked != null) result.Add(picked);
                    continue;
                }
                int total = g.TotalWeight;
                if (allowItem != null)
                {
                    total = 0;
                    foreach (var e in g.Entries) if (allowItem(e.ItemId)) total += e.Weight;
                }
                if (chance <= 0 || total <= 0) continue;
                if (chance < 1f && rng.NextDouble() >= chance) continue;

                var pick = rng.Next(total);
                foreach (var e in g.Entries)
                {
                    if (allowItem != null && !allowItem(e.ItemId)) continue;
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

        /// <summary>
        /// #29: 그룹 안에 운영값 weight 가 하나라도 있으면 실수 weight 로 굴림 (true 반환, picked = 나온 아이템 · 안 나오면 null).
        /// 덮어쓴 아이템이 없으면 false — 호출한 쪽이 예전 정수 굴림.
        /// </summary>
        static bool TryRollWeighted(DropGroup g, Random rng, float chance, Func<int, bool>? allowItem, Func<int, int, double?> itemWeight, out ItemStack? picked)
        {
            picked = null;
            var any = false;
            var weights = new double[g.Entries.Count];
            double total = 0;
            for (int i = 0; i < g.Entries.Count; i++)
            {
                var e = g.Entries[i];
                var ow = itemWeight(g.Group, e.ItemId);
                if (ow != null) any = true;
                var w = ow ?? e.Weight;
                if (allowItem != null && !allowItem(e.ItemId)) w = 0;
                if (!(w > 0) || double.IsInfinity(w)) w = 0;   // 음수 · NaN · 무한은 0 (운영값 검사는 RuntimeSettings.Apply 에서 먼저 걸러짐)
                weights[i] = w;
                total += w;
            }
            if (!any) return false;
            if (chance <= 0 || total <= 0) return true;   // 그룹 아이템이 전부 「드롭 안 함」이면 그룹 안 나옴
            if (chance < 1f && rng.NextDouble() >= chance) return true;

            var pick = rng.NextDouble() * total;
            int last = -1;
            for (int i = 0; i < weights.Length; i++)
            {
                if (weights[i] <= 0) continue;
                last = i;
                if (pick < weights[i]) break;
                pick -= weights[i];
            }
            // 실수 오차로 끝까지 가면 마지막 남은(weight > 0) 아이템
            var en = g.Entries[last];
            var count = en.CountMax > en.Count ? rng.Next(en.Count, en.CountMax + 1) : en.Count;
            picked = new ItemStack { ItemId = en.ItemId, Count = count };
            return true;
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
