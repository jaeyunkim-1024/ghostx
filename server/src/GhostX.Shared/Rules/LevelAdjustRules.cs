using System;
using System.Collections.Generic;
using System.Linq;
using GhostX.Shared.Data;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 캐릭터 레벨 내리기 (2026-12-04 사용자 결정 — B안 경험치 곡선 적용과 함께 앞서 나간 캐릭터를 미션 진행도에 맞는 레벨로).
    /// 원작엔 레벨이 내려가는 일이 없어 원작 규칙에 가장 가까운 처리로 정함 (01.Rebuild/00.설계/미션별_적정_레벨.md §5):
    ///   - 스탯: 새 레벨 총 포인트(EquipRules.PointsTotal)보다 많이 분배돼 있으면 능력치 초기화(원작 s_00800 — 다섯 스탯 10, 쓴 포인트 전부 돌려받음).
    ///     넘지 않으면 분배 그대로 (남은 포인트만 줄어듦).
    ///   - 캐릭터 패시브(스킬트리): 쓴 포인트가 새 레벨 포인트보다 많거나, 배운 패시브 중 요구 레벨이 새 레벨보다 높은 게 있으면 스킬트리 초기화
    ///     (원작 「스킬의 재계약」과 같은 결과 — 전부 0, 요괴병기 스킬 중 마스터리 필요 단계는 이전 단계로 PassiveTreeRules.StripMastery).
    ///   - 초기화 횟수: 받은 횟수가 레벨에서 계산되므로(1 + ⌊L ÷ 10⌋) 레벨이 내려가면 줄어듦 → 쓴 횟수를 같은 만큼 빼서 남은 횟수를 그대로 둠(0 아래로는 안 감).
    ///     이번 강제 초기화는 횟수를 쓰지 않음.
    ///   - 레벨 안 경험치: 0 ~ 새 레벨 필요량 − 1 로 자름.
    ///   - 장비는 건드리지 않음. 요괴병기 레벨은 12-05 부터 WeaponLevelAdjustRules 가 같은 명령(CHAR_LEVEL_ADJUST)에서 같이 내림 (12-04 엔 놓침).
    /// </summary>
    public static class LevelAdjustRules
    {
        public sealed class Plan
        {
            public int Level;
            public long Exp;
            public short[] Stats = Array.Empty<short>();
            public bool StatsReset;
            public int StatResetUsed;
            public bool PassivesReset;
            public int PassiveResetUsed;
            /// <summary>패시브 초기화 이유 (로그 · 결과 문구, 없으면 빈 문자열)</summary>
            public string PassiveWhy = "";
        }

        /// <summary>
        /// 내릴 계획. 목표 레벨이 지금 레벨 이상이면 null (이 규칙은 올리지 않음 — 올리기는 관리자 CHAR_EDIT).
        /// </summary>
        public static Plan? Make(GameData d, CharStatsDef c, int curLevel, IReadOnlyList<short> stats, int statResetUsed,
                                 IReadOnlyDictionary<int, int> passives, int passiveResetUsed, int targetLevel, long targetExp)
        {
            if (targetLevel < 1) throw new ArgumentOutOfRangeException(nameof(targetLevel), "목표 레벨은 1 이상");
            if (targetLevel >= curLevel) return null;
            var p = new Plan { Level = targetLevel };

            long need = d.ExpToNext(targetLevel);
            p.Exp = need <= 0 ? 0 : Math.Max(0, Math.Min(targetExp, need - 1));

            p.Stats = stats.ToArray();
            if (EquipRules.PointsLeft(c, targetLevel, stats) < 0)
            {
                p.StatsReset = true;
                for (int i = 0; i < p.Stats.Length; i++) p.Stats[i] = (short)c.StartStat;
            }
            p.StatResetUsed = Math.Max(0, statResetUsed - (EquipRules.ResetsGranted(c, curLevel) - EquipRules.ResetsGranted(c, targetLevel)));

            int spent = PassiveTreeRules.Spent(d, passives);
            int total = PassiveTreeRules.PointsTotal(targetLevel);
            var tooHigh = passives.Where(kv => kv.Value > 0 && d.Passives.TryGetValue(kv.Key, out var def) && def.ReqLevel > targetLevel)
                                  .Select(kv => d.Passives[kv.Key].Name).ToList();
            if (spent > total) p.PassiveWhy = $"쓴 포인트 {spent} > 레벨 {targetLevel} 포인트 {total}";
            if (tooHigh.Count > 0) p.PassiveWhy += (p.PassiveWhy.Length > 0 ? " · " : "") + $"요구 레벨이 {targetLevel} 보다 높은 패시브 {string.Join(", ", tooHigh)}";
            p.PassivesReset = p.PassiveWhy.Length > 0;
            p.PassiveResetUsed = Math.Max(0, passiveResetUsed - (PassiveTreeRules.ResetsGranted(c, curLevel) - PassiveTreeRules.ResetsGranted(c, targetLevel)));
            return p;
        }
    }
}
