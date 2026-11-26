using System;
using System.Collections.Generic;
using System.Linq;
using GhostX.Shared.Data;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 큐브 연성 규칙 (서버 판정·클라 미리보기 공용). 근거 01.Rebuild/03.원작_동작_분석/14-큐브_요혼.md
    /// - 충전 (원작 중국판 exe 0x78fdd4): 넣는 개수 = min(가진 개수, (soulmax − 현재) ÷ 1개 양), 현재 += 개수 × 1개 양. 넘치지 않음.
    /// - 1개 양 > 남은 양이면 못 넣음 → 원작 "요혼 농도를 낮춰주세요." (exe 0x790130)
    /// - 순도 낮추기: 1개 → 1개 양이 100분의 1 인 요혼 100개 (추정 — 서버 규칙이라 원작 클라에 없음, 양 보존)
    /// - 결과: 0 이 아닌 후보 중 균등 (추정 — 서버 규칙)
    /// </summary>
    public static class CubeRules
    {
        /// <summary>순도 낮추기 한 번에 생기는 개수</summary>
        public const int ConvertCount = 100;

        public enum ChargeCheck { Ok, Full, TooPure }

        /// <summary>충전 가능한지 + 넣을 개수 (have = 가진 요혼 개수)</summary>
        public static ChargeCheck Charge(int soulMax, int current, int units, int have, out int count)
        {
            count = 0;
            int left = soulMax - current;
            if (left <= 0) return ChargeCheck.Full;
            if (units > left) return ChargeCheck.TooPure;
            count = Math.Min(have, left / units);
            return ChargeCheck.Ok;
        }

        public static bool IsFull(CubeDef cube, int soul) => soul >= cube.SoulMax;

        /// <summary>후보 (빈 칸 0 제외, 원작 순서)</summary>
        public static List<int> Candidates(CubeDef cube) => cube.Arms.Where(a => a != 0).ToList();

        /// <summary>결과 고르기 — 균등 (추정)</summary>
        public static int Pick(CubeDef cube, Random rng)
        {
            var c = Candidates(cube);
            return c[rng.Next(c.Count)];
        }

        /// <summary>한 단계 낮은 요혼 (1개 양 ÷ 100). 없으면 null</summary>
        public static SoulDef? LowerSoul(GameData d, int soulItemId)
        {
            if (!d.Souls.TryGetValue(soulItemId, out var s) || s.Units <= 1 || s.Units % ConvertCount != 0) return null;
            int want = s.Units / ConvertCount;
            return d.Souls.Values.FirstOrDefault(x => x.Units == want);
        }
    }
}
