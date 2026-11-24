using System.Collections.Generic;

namespace GhostX.Shared.Data
{
    // 정적 정의 (data/*.csv 한 줄 = 객체 하나). 서버·클라가 같은 클래스를 쓴다.
    // Unity C# 9 / netstandard2.1 이라 record·init 대신 일반 속성.

    public enum ItemType { Consumable, Weapon, Armor, Accessory, Material }
    public enum SkillShape { Single, Circle }
    public enum SkillUser { Player, Monster }
    public enum MapKind { Town, Dungeon }

    public sealed class ItemStack
    {
        public int ItemId { get; set; }
        public int Count { get; set; }
    }

    /// <summary>classes.csv — 스탯 = base + per_lv × (레벨 - 1)</summary>
    public sealed class ClassDef
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public int MaxLevel { get; set; }
        public float HpBase { get; set; }
        public float HpPerLv { get; set; }
        public float MpBase { get; set; }
        public float MpPerLv { get; set; }
        public float AtkBase { get; set; }
        public float AtkPerLv { get; set; }
        public float DefBase { get; set; }
        public float DefPerLv { get; set; }
        public float CritRate { get; set; }
        public float CritMul { get; set; }
        public float MoveSpeed { get; set; }
        /// <summary>비전투 후 회복 시작까지 초</summary>
        public float RegenDelay { get; set; }
        /// <summary>초당 최대치 대비 회복 비율</summary>
        public float RegenRate { get; set; }
        public List<ItemStack> StartItems { get; set; } = new List<ItemStack>();

        public float Hp(int level) => HpBase + HpPerLv * (level - 1);
        public float Mp(int level) => MpBase + MpPerLv * (level - 1);
        public float Atk(int level) => AtkBase + AtkPerLv * (level - 1);
        public float Def(int level) => DefBase + DefPerLv * (level - 1);
    }

    /// <summary>exp.csv — level → level+1 필요 경험치</summary>
    public sealed class ExpRow
    {
        public int Level { get; set; }
        public long Need { get; set; }
    }

    /// <summary>skills.csv — 데미지 raw = ATK × Coef + Flat</summary>
    public sealed class SkillDef
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public SkillUser User { get; set; }
        public float Coef { get; set; }
        public float Flat { get; set; }
        public int Mp { get; set; }
        public float Cooldown { get; set; }
        public float Cast { get; set; }
        public SkillShape Shape { get; set; }
        public float Range { get; set; }
        public float Radius { get; set; }
    }

    /// <summary>items.csv</summary>
    public sealed class ItemDef
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public ItemType Type { get; set; }
        public int Stack { get; set; }
        public int Hp { get; set; }
        public int Mp { get; set; }
        public int Atk { get; set; }
        public int Def { get; set; }
        public float Crit { get; set; }
        public float Cooldown { get; set; }

        public bool IsEquipment => Type == ItemType.Weapon || Type == ItemType.Armor || Type == ItemType.Accessory;
    }

    /// <summary>monsters.csv</summary>
    public sealed class MonsterDef
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public int Level { get; set; }
        public int Hp { get; set; }
        public int Atk { get; set; }
        public int Def { get; set; }
        public float AttackInterval { get; set; }
        public float AttackRange { get; set; }
        public float AggroRange { get; set; }
        public float MoveSpeed { get; set; }
        public int Exp { get; set; }
        public int GoldMin { get; set; }
        public int GoldMax { get; set; }
        /// <summary>리스폰 초. 0 = 리스폰 없음</summary>
        public float Respawn { get; set; }
        public bool Boss { get; set; }
        /// <summary>패턴 스킬 id, 0 = 없음</summary>
        public int SkillId { get; set; }
        /// <summary>외형 모델 (원작 m 번호, 임시)</summary>
        public string Model { get; set; } = "";
        /// <summary>drops.csv 에서 채움 (그룹 번호 순)</summary>
        public List<DropGroup> Drops { get; set; } = new List<DropGroup>();
    }

    /// <summary>drops.csv 의 한 그룹: Chance 로 한 번 굴리고 나오면 Entries 중 가중치로 1개</summary>
    public sealed class DropGroup
    {
        public int Group { get; set; }
        public float Chance { get; set; }
        public List<DropEntry> Entries { get; set; } = new List<DropEntry>();
        public int TotalWeight { get; set; }
    }

    public sealed class DropEntry
    {
        public int ItemId { get; set; }
        public int Weight { get; set; }
        public int Count { get; set; }
        public int Line { get; set; }
    }

    /// <summary>maps.csv</summary>
    public sealed class MapDef
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public MapKind Kind { get; set; }
        public int MaxPlayers { get; set; }
        public float SpawnX { get; set; }
        public float SpawnZ { get; set; }
        public float Dir { get; set; }
        /// <summary>spawns.csv 에서 채움</summary>
        public List<SpawnDef> Spawns { get; set; } = new List<SpawnDef>();
    }

    /// <summary>spawns.csv — 구역 (X,Z) 반경 Radius 안에 Count 마리</summary>
    public sealed class SpawnDef
    {
        public int Id { get; set; }
        public int MapId { get; set; }
        public int MonsterId { get; set; }
        public int Count { get; set; }
        public float X { get; set; }
        public float Z { get; set; }
        public float Radius { get; set; }
    }
}
