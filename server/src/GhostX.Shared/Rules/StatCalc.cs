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
        public static PlayerStats Compute(GameData data, int level, IEnumerable<int> equippedItemIds, int weaponLevel = 1)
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
