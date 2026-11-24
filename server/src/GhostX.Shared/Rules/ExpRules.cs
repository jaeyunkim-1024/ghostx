using System;
using GhostX.Shared.Data;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 경험치 (설계 06 §6-4):
    ///   파티: 총량 × (1 + 0.1(n−1)) 를 30m 안 파티원 n 명에게 균등 분배
    ///   몬스터가 나보다 5레벨 이상 낮으면 × 0.5
    ///   레벨업 = exp.csv (L → L+1 필요량), 만렙(player.csv max_level) 이면 더 쌓지 않음
    ///   사망해도 경험치 손실 없음
    /// DB character.exp 는 "현재 레벨에서 쌓인 양" (레벨업 때 필요량만큼 빼고 넘김).
    /// </summary>
    public static class ExpRules
    {
        public const float PartyShareRange = 30f;
        public const double PartyBonusPerMember = 0.1;
        public const int LowLevelGap = 5;
        public const double LowLevelPenalty = 0.5;

        /// <summary>한 사람 몫 (보너스 포함 총량 ÷ n, 반올림 전)</summary>
        public static double PartyShare(int monsterExp, int membersInRange)
        {
            var n = Math.Max(1, membersInRange);
            return monsterExp * (1 + PartyBonusPerMember * (n - 1)) / n;
        }

        /// <summary>몫 × 낮은 레벨 감쇄 → 정수</summary>
        public static int ForMember(int monsterExp, int membersInRange, int playerLevel, int monsterLevel)
        {
            var v = PartyShare(monsterExp, membersInRange);
            if (monsterLevel <= playerLevel - LowLevelGap) v *= LowLevelPenalty;
            return (int)Math.Round(v, MidpointRounding.AwayFromZero);
        }

        public readonly struct Gain
        {
            public readonly int Level;
            public readonly long Exp;
            public readonly int LevelsGained;
            public Gain(int level, long exp, int gained) { Level = level; Exp = exp; LevelsGained = gained; }
        }

        /// <summary>현재 (레벨, 쌓인 양) 에 amount 를 더해 레벨업 처리</summary>
        public static Gain Add(GameData data, int level, long exp, long amount)
        {
            int max = data.Player.MaxLevel;
            int start = level;
            if (level >= max) return new Gain(max, 0, 0);
            exp += Math.Max(0, amount);
            while (level < max)
            {
                var need = data.ExpToNext(level);
                if (need <= 0 || exp < need) break;
                exp -= need;
                level++;
            }
            if (level >= max) exp = 0;
            return new Gain(level, exp, level - start);
        }
    }
}
