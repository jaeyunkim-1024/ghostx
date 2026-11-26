using System;
using System.Collections.Generic;

namespace GhostX.Shared.Data
{
    /// <summary>
    /// 요괴병기 레벨·성장 한 줄 (data/weapon_levels.csv, tools/data/gen_weapon_levels.py 가 만듦).
    /// 근거 01.Rebuild/03.원작_동작_분석/16-요괴병기_경험치_레벨.md
    /// </summary>
    public sealed class WeaponLevelDef
    {
        public int WeaponId { get; set; }
        public string Name { get; set; } = "";
        /// <summary>원작 출처 KR / CN, 원작 ID (arm_assets.csv 와 같음)</summary>
        public string Origin { get; set; } = "";
        public int OrigId { get; set; }
        /// <summary>얻었을 때 레벨 = 원작 list_arm.xml level (한국판 우선)</summary>
        public int BaseLevel { get; set; }
        /// <summary>힘 기 체 속 인 (중국판 list_arm stat / statplus). 없으면 null — 정보창 표시용</summary>
        public int[]? Stat { get; set; }
        public int[]? StatPlus { get; set; }
        /// <summary>원작 진화 (도감 data.js). 0 = 없음. 진화 기능은 아직 없음 — 표만</summary>
        public int EvolveTo { get; set; }
        public int EvolveLevel { get; set; }
        /// <summary>정보창 코드 "GX-102X" · 타입 "특수계" (원작 list_arm code·extratype)</summary>
        public string Code { get; set; } = "";
        public string Kind { get; set; } = "";
        /// <summary>진화 장면(es8888) 요괴병기 대사 %E·%R — 한국판 pet_caption.xml &lt;evolution id=진화 결과&gt; caption1·2 (원작에 없으면 빈 칸)</summary>
        public string EvolveSay1 { get; set; } = "";
        public string EvolveSay2 { get; set; } = "";
    }

    public sealed partial class GameData
    {
        /// <summary>요괴병기 최고 레벨 = 59 (2026-11-27 확정, 16 문서 §1-1). 중국판 얼티밋 list_arm 최고 level 59 이고 진화 사슬이
        /// Lv52 → 54·55, 53 → 56 → 59 (예 뇌익의 칼날 → 현소의 칼날 → 파천의 칼날)처럼 52 를 넘어 레벨을 올려야만 닿음.
        /// 중국판 exe 에는 요괴병기 레벨 상한 비교가 없음 (+0x38c 레벨을 쓰는 곳 중 비교는 NEXT 표시 두 곳뿐, 필요 경험치는 서버가 보냄 0x6fb3d0).
        /// 예전 52 는 아래 NEXT 표시 규칙을 상한으로 잘못 읽은 것</summary>
        public const int WeaponMaxLevel = 59;
        /// <summary>정보 칸 NEXT 를 "-" 로 보이는 레벨 (원작 표시 규칙, 중국판 exe 0x6fc2f2·0x6fd9a9 cmp word [+0x38c], 0x34 → 52 이상 "-").
        /// 경험치는 WeaponMaxLevel 까지 계속 쌓임</summary>
        public const int WeaponNextHiddenLevel = 52;

        /// <summary>요괴병기 id → 레벨·성장 (weapon_levels.csv)</summary>
        public Dictionary<int, WeaponLevelDef> WeaponLevels { get; } = new Dictionary<int, WeaponLevelDef>();
        /// <summary>요괴병기 레벨 L → L+1 필요 경험치 (weapon_exp.csv)</summary>
        public Dictionary<int, long> WeaponExp { get; } = new Dictionary<int, long>();

        /// <summary>요괴병기 레벨 L → L+1 필요량. 최고 레벨이거나 표에 없으면 -1</summary>
        public long WeaponExpToNext(int level) =>
            level >= WeaponMaxLevel ? -1 : WeaponExp.TryGetValue(level, out var n) ? n : -1;

        static void LoadWeaponLevels(GameData d, Dictionary<string, string> texts)
        {
            foreach (var r in Table(texts, "weapon_levels.csv").Rows)
            {
                var w = new WeaponLevelDef
                {
                    WeaponId = r.Int("weapon_id"), Name = r.Str("name"), Origin = r.Str("origin"), OrigId = r.Int("orig_id"),
                    BaseLevel = r.Int("base_level"),
                    Stat = Five(r, "stat"), StatPlus = Five(r, "statplus"),
                    Code = r.StrOr("code", ""), Kind = r.StrOr("type", ""),
                    EvolveSay1 = r.StrOr("evo_say1", ""), EvolveSay2 = r.StrOr("evo_say2", ""),
                };
                var et = r.StrOr("evolve_to", "");
                if (et.Length > 0) { w.EvolveTo = r.Int("evolve_to"); w.EvolveLevel = r.Int("evolve_level"); }
                d.Put(d.WeaponLevels, w.WeaponId, w, r);
            }
            foreach (var r in Table(texts, "weapon_exp.csv").Rows)
            {
                int lv = r.Int("level");
                if (d.WeaponExp.ContainsKey(lv)) { d.LoadIssues.Add($"{r.Where}: 레벨 {lv} 중복"); continue; }
                d.WeaponExp[lv] = r.Int("need");
            }
        }

        static int[]? Five(CsvRow r, string col)
        {
            var s = r.StrOr(col, "");
            if (s.Length == 0) return null;
            var parts = s.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 5) throw new GameDataException($"{r.Where}: {col} '{s}' 는 숫자 5개(힘 기 체 속 인)여야 함");
            var a = new int[5];
            for (int i = 0; i < 5; i++)
                if (!int.TryParse(parts[i], out a[i])) throw new GameDataException($"{r.Where}: {col} '{s}' 는 숫자 5개여야 함");
            return a;
        }

        /// <summary>요괴병기 레벨 표 검사 (GameDataValidator 가 부름)</summary>
        internal static void ValidateWeaponLevels(GameData d, List<string> e)
        {
            for (int lv = 1; lv < WeaponMaxLevel; lv++)
                if (!d.WeaponExp.TryGetValue(lv, out var n) || n <= 0) e.Add($"weapon_exp.csv: 레벨 {lv} → {lv + 1} 필요량 없음 (최고 {WeaponMaxLevel})");
            foreach (var it in d.Items.Values)
                if (it.Type == ItemType.Weapon && !d.WeaponLevels.ContainsKey(it.Id))
                    e.Add($"weapon_levels.csv: 요괴병기 {it.Id} {it.Name} 줄 없음 → python -I tools/data/gen_weapon_levels.py");
            foreach (var w in d.WeaponLevels.Values)
            {
                if (!d.Items.TryGetValue(w.WeaponId, out var it) || it.Type != ItemType.Weapon) e.Add($"weapon_levels.csv: {w.WeaponId} 는 items.csv 무기가 아님");
                if (w.BaseLevel < 1 || w.BaseLevel > 99) e.Add($"weapon_levels.csv: {w.WeaponId} base_level {w.BaseLevel} 이상");
                if ((w.Stat == null) != (w.StatPlus == null)) e.Add($"weapon_levels.csv: {w.WeaponId} stat·statplus 는 둘 다 있거나 둘 다 없어야 함");
                if (w.EvolveTo != 0 && w.EvolveLevel < 1) e.Add($"weapon_levels.csv: {w.WeaponId} 진화 레벨 없음");
            }
        }
    }
}
