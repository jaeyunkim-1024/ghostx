using System;
using System.Collections.Generic;
using GhostX.Shared.Data;

namespace GhostX.Shared.Rules
{
    /// <summary>플레이어 최종 전투 스탯</summary>
    public sealed class PlayerStats
    {
        public int MaxHp { get; set; }
        public int MaxMp { get; set; }
        public float Atk { get; set; }
        public float Def { get; set; }
        public float CritRate { get; set; }
        public float CritMul { get; set; }
        public float MoveSpeed { get; set; }
        /// <summary>기본 공격(3001) 간격·사거리 — 장착 무기 계열 값</summary>
        public float AttackInterval { get; set; }
        public float AttackRange { get; set; }
        /// <summary>장착 무기 계열 (0 = 무기 없음)</summary>
        public int FamilyId { get; set; }

        // ---- 2026-11-28 EQUIP (28 문서 §5): 스탯 · 옵션이 있을 때만 채움 (CharStatInput 없이 계산하면 0)
        /// <summary>최종 힘 · 기 · 체 · 속 · 인 (분배 + 요괴병기 + 옵션)</summary>
        public int[] Stat { get; set; } = new int[EquipRules.StatCount];
        /// <summary>방어율 0~def_rate_max — 몬스터에게 맞는 데미지 × (1 − 방어율)</summary>
        public float DefRate { get; set; }
        /// <summary>요력공격 · 요력방어 (표시만, 전투 미반영 — 결정 필요)</summary>
        public float MagAtk { get; set; }
        public float MagDef { get; set; }
    }

    /// <summary>스탯 포인트 · 장비 옵션 · 칭호 몫 (StatCalc.Compute 의 추가 입력 — EquipRules)</summary>
    public sealed class CharStatInput
    {
        /// <summary>분배한 힘 · 기 · 체 · 속 · 인 (시작 10)</summary>
        public short[] Stats { get; set; } = { 10, 10, 10, 10, 10 };
        /// <summary>활성 요괴병기 힘기체속인 (WeaponExpRules.Stat, 없으면 null)</summary>
        public int[]? WeaponStats { get; set; }
        public EquipRules.Bonus Bonus { get; set; } = EquipRules.Bonus.Empty;
        /// <summary>계수 (운영값을 덮어쓴 것 — null 이면 data.CharStats = char_stats.csv)</summary>
        public CharStatsDef? Def { get; set; }
    }

    /// <summary>
    /// 플레이어 스탯 (설계 06 §6-1 + 2026-11-24 요괴병기 계열 결정):
    ///   기본 = player.csv base + per_lv × (레벨 − 1)
    ///   ATK = (기본 + 장비 ATK) × 계열 atk_mul       ← 설계 예: Lv1 10 + 무기 T1 5 = 15 (세검 ×1.0)
    ///   최대 HP = 기본 × 계열 hp_mul + 장비 HP
    ///   DEF = 기본 + 장비 DEF + 계열 def_add
    ///   치명률 = 기본 + 장비 + 계열 crit_add, 이동속도 = 기본 × 계열 move_mul
    ///   기본 공격 간격·사거리 = 계열 attack_interval / attack_range (무기 없으면 스킬 3001 값)
    /// 반올림은 HP·MP 만 (ATK·DEF 는 공식에 실수 그대로).
    /// </summary>
    public static class StatCalc
    {
        public const int BasicAttackSkillId = 3001;

        /// <param name="weaponLevel">장착 요괴병기 레벨 — 무기 ATK × 원작 (14L+86)/100 (WeaponExpRules.AtkMul, 1 = 배율 없음)</param>
        public static PlayerStats Compute(GameData data, int level, IEnumerable<int> equippedItemIds, int weaponLevel = 1) =>
            Compute(data, level, equippedItemIds, weaponLevel, null);

        /// <summary>
        /// 스탯 포인트 · 장비 옵션 · 세트 · 칭호까지 (2026-11-28 EQUIP, 28 문서 §5-2 — 계수는 char_stats.csv, 원작 숫자 없음 → 결정 필요):
        ///   스탯 = 분배 + 요괴병기 stat + 옵션 1~5 + 옵션 6
        ///   ATK = (기본 + (힘−10)×str_atk + 옵션9 + 장비 ATK) × 계열 atk_mul · DEF = 기본 + 장비 + 계열 + 옵션11 + 반지·소마 물방
        ///   최대 HP = 기본×hp_mul + 장비 + (체−10)×vit_hp + 옵션7 · GP = 기본 + 장비 + 옵션8
        ///   치명 = 기본 + 장비 + 계열 + ((속−10) + 옵션13)×단위 · 방어율 = ((인−10) + 옵션14)×단위 (상한 def_rate_max)
        ///   요력공격 = 기본 + (기−10)×spr_matk + 옵션10 + 요괴병기 공격 · 요력방어 = 옵션12 + 목걸이·소마 요방 (표시만)
        /// input 이 null 이면 예전 공식 그대로.
        /// </summary>
        public static PlayerStats Compute(GameData data, int level, IEnumerable<int> equippedItemIds, int weaponLevel, CharStatInput? input)
        {
            var p = data.Player;
            float atkEq = 0, defEq = 0, hpEq = 0, mpEq = 0, critEq = 0;
            int family = 0;
            foreach (var id in equippedItemIds)
            {
                if (!data.Items.TryGetValue(id, out var it) || !it.IsEquipment) continue;
                atkEq += it.Type == ItemType.Weapon ? it.Atk * WeaponExpRules.AtkMul(weaponLevel) : it.Atk;
                defEq += it.Def; hpEq += it.Hp; mpEq += it.Mp; critEq += it.Crit;
                if (it.Type == ItemType.Weapon) family = it.Family;
            }

            data.Families.TryGetValue(family, out var fam);
            data.Skills.TryGetValue(BasicAttackSkillId, out var basic);

            if (input != null)
            {
                var c = input.Def ?? data.CharStats;
                var b = input.Bonus ?? EquipRules.Bonus.Empty;
                var st = EquipRules.Totals(input.Stats, input.WeaponStats, b);
                float weaponAtk = 0;
                foreach (var id in equippedItemIds)
                    if (data.Items.TryGetValue(id, out var wi) && wi.Type == ItemType.Weapon) weaponAtk += wi.Atk * WeaponExpRules.AtkMul(weaponLevel);
                int s0 = c.StartStat;
                return new PlayerStats
                {
                    FamilyId = fam != null ? family : 0,
                    Atk = (p.Atk(level) + (st[0] - s0) * c.StrAtk + b[EquipOpt.PhysAtk] + atkEq) * (fam?.AtkMul ?? 1f),
                    Def = p.Def(level) + defEq + (fam?.DefAdd ?? 0f) + b[EquipOpt.PhysDef] + b.BasePhysDef,
                    MaxHp = (int)Math.Round(p.Hp(level) * (fam?.HpMul ?? 1f) + hpEq + (st[2] - s0) * c.VitHp + b[EquipOpt.Hp], MidpointRounding.AwayFromZero),
                    MaxMp = (int)Math.Round(p.Mp(level) + mpEq + b[EquipOpt.Gp], MidpointRounding.AwayFromZero),
                    CritRate = Math.Max(0f, Math.Min(1f, p.CritRate + critEq + (fam?.CritAdd ?? 0f) + ((st[3] - s0) * c.DexCrit + b[EquipOpt.Crit] * c.OptRateUnit))),
                    CritMul = p.CritMul,
                    MoveSpeed = p.MoveSpeed * (fam?.MoveMul ?? 1f),
                    AttackInterval = fam?.AttackInterval ?? basic?.Cooldown ?? 0.8f,
                    AttackRange = fam?.AttackRange ?? basic?.Range ?? 2f,
                    Stat = st,
                    DefRate = Math.Max(0f, Math.Min(c.DefRateMax, (st[4] - s0) * c.PatRate + b[EquipOpt.DefRate] * c.OptRateUnit)),
                    MagAtk = p.AtkBase + (st[1] - s0) * c.SprMatk + b[EquipOpt.MagAtk] + weaponAtk,
                    MagDef = b[EquipOpt.MagDef] + b.BaseMagDef,
                };
            }

            return new PlayerStats
            {
                FamilyId = fam != null ? family : 0,
                Atk = (p.Atk(level) + atkEq) * (fam?.AtkMul ?? 1f),
                Def = p.Def(level) + defEq + (fam?.DefAdd ?? 0f),
                MaxHp = (int)Math.Round(p.Hp(level) * (fam?.HpMul ?? 1f) + hpEq, MidpointRounding.AwayFromZero),
                MaxMp = (int)Math.Round(p.Mp(level) + mpEq, MidpointRounding.AwayFromZero),
                CritRate = Math.Min(1f, p.CritRate + critEq + (fam?.CritAdd ?? 0f)),
                CritMul = p.CritMul,
                MoveSpeed = p.MoveSpeed * (fam?.MoveMul ?? 1f),
                AttackInterval = fam?.AttackInterval ?? basic?.Cooldown ?? 0.8f,
                AttackRange = fam?.AttackRange ?? basic?.Range ?? 2f,
            };
        }
    }
}
