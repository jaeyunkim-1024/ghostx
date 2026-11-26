using System;
using System.Collections.Generic;
using GhostX.Shared.Data;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 요괴병기 경험치·레벨 (원작). 근거 01.Rebuild/03.원작_동작_분석/16-요괴병기_경험치_레벨.md
    ///   - 경험치를 받는 요괴병기 = 지금 데리고 있는 활성 칸 하나 (중국판 exe 0x59de89 → 0x484aa0 활성 칸, 없으면 안 받음)
    ///   - 한 번에 받는 양 = 그 처치로 주인이 받은 캐릭터 경험치와 같음 (원작 양은 서버 값 — 추정)
    ///   - 레벨업 = weapon_exp.csv, 최고 GameData.WeaponMaxLevel(59 — 2026-11-27, 예전 52 는 NEXT "-" 표시 규칙이었음)
    ///   - 레벨이 바꾸는 것: 요괴병기 공격력 × (14 × 레벨 + 86) / 100 (exe 0x6fbeb5~0x6fbed9),
    ///     힘 기 체 속 인 = stat + (레벨 − 1) × statplus (exe 0x6fc12b~), 스킬 개방 = 스킬 습득 레벨 ≤ 요괴병기 레벨 (exe 0x5aba43)
    /// </summary>
    public static class WeaponExpRules
    {
        /// <summary>DB arm_level 0 = 아직 안 정함 (새로 얻은 요괴병기) → 원작 list_arm level (weapon_levels.csv base_level)</summary>
        public static int LevelOf(GameData data, int weaponItemId, int armLevel)
        {
            if (armLevel > 0) return armLevel;
            return data.WeaponLevels.TryGetValue(weaponItemId, out var w) ? w.BaseLevel : 1;
        }

        /// <summary>원작 요괴병기 공격력 배율 (14L + 86) / 100 — Lv1 = 1.0 (exe 0x84792c=14, 0x847928=86, 0x844f58=0.005 × (min+max))</summary>
        public static float AtkMul(int weaponLevel) => weaponLevel <= 1 ? 1f : (14f * weaponLevel + 86f) / 100f;

        /// <summary>힘 기 체 속 인 (i = 0~4). 표에 없으면 -1</summary>
        public static int Stat(WeaponLevelDef? w, int i, int level)
        {
            if (w?.Stat == null || w.StatPlus == null || i < 0 || i > 4) return -1;
            return w.Stat[i] + Math.Max(0, level - 1) * w.StatPlus[i];
        }

        /// <summary>
        /// 진화 결과 요괴병기 (없으면 0). 원작: 레벨이 진화 레벨(= 진화 후 병기의 원작 level)에 닿으면 초록 원 단추, 재료 없음·100%
        /// (도감 evolution_rule, exe 0x58f286 레벨업 패킷 진화 가능 byte). 진화 결과가 게임 자료(items.csv)에 없으면 0
        /// </summary>
        public static int EvolveTarget(GameData data, int weaponItemId, int level)
        {
            if (!data.WeaponLevels.TryGetValue(weaponItemId, out var w) || w.EvolveTo == 0) return 0;
            if (level < w.EvolveLevel || !data.Items.ContainsKey(w.EvolveTo)) return 0;
            return w.EvolveTo;
        }

        public readonly struct Gain
        {
            public readonly int Level;
            public readonly long Exp;
            public readonly int LevelsGained;
            public readonly long Added;
            public Gain(int level, long exp, int gained, long added) { Level = level; Exp = exp; LevelsGained = gained; Added = added; }
        }

        /// <summary>(레벨, 이번 레벨에서 쌓인 양) 에 amount 를 더함. 최고 레벨이면 쌓지 않음 (Added 0)</summary>
        public static Gain Add(GameData data, int level, long exp, long amount)
        {
            int start = level;
            if (level >= GameData.WeaponMaxLevel || amount <= 0) return new Gain(level, level >= GameData.WeaponMaxLevel ? 0 : exp, 0, 0);
            exp += amount;
            while (level < GameData.WeaponMaxLevel)
            {
                var need = data.WeaponExpToNext(level);
                if (need <= 0 || exp < need) break;
                exp -= need;
                level++;
            }
            if (level >= GameData.WeaponMaxLevel) exp = 0;
            return new Gain(level, exp, level - start, amount);
        }

        /// <summary>구슬 한 덩어리 — 원작 0x447980 이 경험치 양을 나눈 단위. Big = 크기 0.6 (아니면 0.3), Red = 빨간 그림(soul3+soul1, 아니면 초록 soul4+soul2)</summary>
        public readonly struct Orb
        {
            public readonly int Amount;
            public readonly bool Big;
            public readonly bool Red;
            public Orb(int amount, bool big, bool red) { Amount = amount; Big = big; Red = red; }
            public float Size => Big ? 0.6f : 0.3f;
        }

        /// <summary>
        /// 원작 구슬 나누기 (중국판 exe 0x447980, 종류 130000002). remain = 이번 레벨 남은 양 (필요 − 현재).
        ///   remain 0 → 큰 빨간 1개(전부) · 양 &lt; 400 → 80씩 작은 초록 + 나머지 · 400~559 → 80×3 작은 + 160씩 큰 + 나머지 큰 ·
        ///   그 이상 → (양 ÷ remain &gt; 0.1 이면 remain×0.1 의 배수만큼 큰 빨간 1개) + 320씩 작은 빨간 + (남은 게 160 미만이면 80 + 80 나머지 작은 초록,
        ///   아니면 160씩 큰 초록 + 나머지 작은 초록). 원작은 나머지가 0 이어도 구슬을 만듦(양 0) — 그대로.
        /// </summary>
        public static List<Orb> Split(int amount, long remain)
        {
            var list = new List<Orb>();
            if (amount <= 0) return list;
            if (remain <= 0) { list.Add(new Orb(amount, true, true)); return list; }
            if (amount < 400)
            {
                for (int i = 0; i < amount / 80; i++) list.Add(new Orb(80, false, false));
                list.Add(new Orb(amount % 80, false, false));
                return list;
            }
            if (amount < 560)
            {
                for (int i = 0; i < 3; i++) list.Add(new Orb(80, false, false));
                int a = amount - 240;
                for (int i = 0; i < a / 160; i++) list.Add(new Orb(160, true, false));
                list.Add(new Orb(a % 160, true, false));
                return list;
            }
            int left = amount;
            if ((double)amount / remain > 0.1)
            {
                int c = Math.Max(1, (int)(remain * 0.1));   // 원작은 remain < 10 이면 0 으로 나눔 — 1 로 막음
                int rem = left % c;
                list.Add(new Orb(left - rem, true, true));
                left = rem;
            }
            while (left >= 320) { list.Add(new Orb(320, false, true)); left -= 320; }
            if (left < 160)
            {
                if (left > 80) list.Add(new Orb(80, false, false));
                list.Add(new Orb(left % 80, false, false));
            }
            else
            {
                for (int i = 0; i < left / 160; i++) list.Add(new Orb(160, true, false));
                list.Add(new Orb(left % 160, false, false));
            }
            return list;
        }
    }
}
