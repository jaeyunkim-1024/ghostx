using System.Collections.Generic;

namespace GhostX.Shared.Data
{
    // 정적 정의 (data/*.csv 한 줄 = 객체 하나). 서버·클라가 같은 클래스를 쓴다.
    // Unity C# 9 / netstandard2.1 이라 record·init 대신 일반 속성.

    /// <summary>Revive = 부활 아이템 (원작 부활의 생령). 직접 쓰지 않고, 쓰러졌을 때 사망 창의 [예] 로 씀</summary>
    /// <summary>Cube = 큐브 (cubes.csv, 연성 창에서 요혼을 채워 요괴병기로), Soul = 요혼 (souls.csv, 큐브 충전 재료)</summary>
    public enum ItemType { Consumable, Weapon, Armor, Accessory, Material, Revive, Cube, Soul, Seed /* GX-Seed — 오른쪽 클릭 도감 등록 (arm_items.csv) */,
        // 2026-11-28 CONV (tools/data/gen_items.py, 24-몬스터_아이템_드롭_데이터.md): 원작 아이템 중 리메이크에 그 기능이 아직 없는 것 — 장비 칸에 안 들어가고 사용도 안 됨.
        //   Costume = 원작 의상 (모자·헤어·상의·하의·장갑·신발, ItemDef.Kind 1~5), Gear = 원작 반지·목걸이·장신구·소마 (Kind 6·7·9·19·20),
        //   Etc = 그 밖 (강화·보석·봉인의 궤적·촉매·계약·패키지 …, Kind 로 구분). 원작 능력치는 ItemDef.OrigAttr 원문
        Costume, Gear, Etc }
    public enum SkillShape { Single, Circle, Line }

    /// <summary>
    /// cubes.csv — 원작 list_cube.xml. SoulMax 만큼 요혼을 채우면 Arms(0 이 아닌 칸) 중 하나가 요괴병기로 나옴.
    /// Origin·OrigId·Png 는 원작 에셋 조회용 (리메이크 id → 출처 → 원작 id). 근거 01.Rebuild/03.원작_동작_분석/14-큐브_요혼.md
    /// </summary>
    public sealed class CubeDef
    {
        public int Id { get; set; }
        public int SoulMax { get; set; }
        /// <summary>원작 후보 칸 그대로 (0 = 빈 칸)</summary>
        public List<int> Arms { get; } = new List<int>();
        public string Origin { get; set; } = "";
        public int OrigId { get; set; }
        /// <summary>원작 아이콘 "열 행"</summary>
        public string Png { get; set; } = "";
        /// <summary>원작 seal 속성 (뜻 미확인 — 아직 안 씀)</summary>
        public bool Seal { get; set; }
        /// <summary>BP 상점 판매가 (결정 15 문서, 0 = 판매 없음). 상점이 생기면 씀</summary>
        public int BpPrice { get; set; }
    }

    /// <summary>souls.csv — 요혼 1개가 큐브에 넣는 양 (원작 = 번호 − 130000000)</summary>
    public sealed class SoulDef
    {
        public int ItemId { get; set; }
        public int Units { get; set; }
        public string Origin { get; set; } = "";
        public int OrigId { get; set; }
        public string Png { get; set; } = "";
    }
    public enum SkillUser { Player, Monster }
    /// <summary>Town = 마을 상시 룸 · Dungeon = 미션 파티 인스턴스 · Field = 원작 지역 필드(마을처럼 상시 공유 룸 + spawns.csv 몬스터 리스폰, C7 2026-11-29 — 01.Rebuild/03.원작_동작_분석/C7-필드맵_섬_기타맵.md)</summary>
    public enum MapKind { Town, Dungeon, Field }

    public sealed class ItemStack
    {
        public int ItemId { get; set; }
        public int Count { get; set; }
    }

    /// <summary>
    /// player.csv — 플레이어 공통 기본 스탯 (직업 없음, 남녀 동일). 스탯 = base + per_lv × (레벨 - 1).
    /// 계열 배율(<see cref="FamilyDef"/>)은 그 위에 적용.
    /// </summary>
    public sealed class PlayerBaseDef
    {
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
        /// <summary>새 캐릭터가 장착하고 시작하는 요괴병기 (모두 같음, 계열 선택 없음)</summary>
        public int StartWeapon { get; set; }

        public float Hp(int level) => HpBase + HpPerLv * (level - 1);
        public float Mp(int level) => MpBase + MpPerLv * (level - 1);
        public float Atk(int level) => AtkBase + AtkPerLv * (level - 1);
        public float Def(int level) => DefBase + DefPerLv * (level - 1);
    }

    /// <summary>
    /// families.csv — 요괴병기 계열 (1 세검 · 2 이도 · 3 대검 · 4 탑승 · 5 너클, 무기 ID 첫 자리).
    /// 장착한 무기의 계열이 전투 성격을 정한다. 최종 ATK = (기본 + 무기) × AtkMul.
    /// </summary>
    public sealed class FamilyDef
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public float AtkMul { get; set; }
        public float HpMul { get; set; }
        public float DefAdd { get; set; }
        public float CritAdd { get; set; }
        /// <summary>기본 공격 간격(초) — 스킬 3001 값을 덮어씀</summary>
        public float AttackInterval { get; set; }
        /// <summary>기본 공격 사거리(m)</summary>
        public float AttackRange { get; set; }
        public float MoveMul { get; set; }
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
        /// <summary>#12 (12-02): 요력 몫 — 원작 elementmulti ÷ 10 · elementadditional (skills.csv elem_coef · elem_flat). 스킬 데미지 += 요력공격 × ElemCoef + ElemFlat</summary>
        public float ElemCoef { get; set; }
        public float ElemFlat { get; set; }
        public int Mp { get; set; }
        public float Cooldown { get; set; }
        public float Cast { get; set; }
        public SkillShape Shape { get; set; }
        public float Range { get; set; }
        public float Radius { get; set; }
        /// <summary>습득 레벨 (원작 value[0])</summary>
        public int Level { get; set; } = 1;
        /// <summary>캐릭터 동작 CA_X_&lt;Anim&gt; (빈 값 = 없음)</summary>
        public string Anim { get; set; } = "";
        /// <summary>시전 시작부터 타격 시각(초, 원작 sap atk 이벤트). 비면 즉시 한 번</summary>
        public List<float> Hits { get; } = new List<float>();
        /// <summary>0 보통 · 1 두 번째 형태 전용 · 8 패시브·버프 · 9 형태 전환 — 키로 쓰는 규칙 = Rules.WeaponFormRules.CanUse (#23)</summary>
        public int Form { get; set; }
        /// <summary>원작 atktype (판정 분류 근거)</summary>
        public int AtkType { get; set; }
        /// <summary>원작 이펙트 묶음 이름 (effect/&lt;Fx&gt;.pps)</summary>
        public string Fx { get; set; } = "";
        /// <summary>#45 (12-03): 원작 스킬 설명 (skills.csv desc — 한국판 list_skill.gml comment 그대로). 스킬 트리 말풍선 마지막 줄 · HUD 스킬 칸 말풍선</summary>
        public string Desc { get; set; } = "";
        /// <summary>
        /// 맞은 몬스터 띄우기 높이(원작 패킷 정수, 0 = 안 띄움)·시간(ms). skill_knock.csv 가 동작(Anim) 이름으로 줌.
        /// 원작 클라 처리 = 중국판 exe 0x524d50 (포물선 최고 = 높이 × 1.25). 값은 영상 기준 추정 (사용자 결정 2026-11-26)
        /// </summary>
        public int KnockHeight { get; set; }
        public int KnockMs { get; set; }
        /// <summary>
        /// 판정 있는 공격 스킬 (보통 0 · 형태 전용 1). 지금 형태에서 키로 쓸 수 있는지는 Rules.WeaponFormRules.CanUse (#23 — 예전엔 0 만이라
        /// 레드윙 섬전궁 · 매그넘 머신건 같은 형태 전용 스킬과 형태 전환 자체를 못 썼음). 형태 전환(9)은 판정 없음 · 패시브(8)는 키로 안 씀
        /// </summary>
        public bool Usable => Form == 0 || Form == 1;
    }

    /// <summary>items.csv</summary>
    public sealed class ItemDef
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public ItemType Type { get; set; }
        /// <summary>무기 계열 (families.csv id). 무기가 아니면 0</summary>
        public int Family { get; set; }
        public int Stack { get; set; }
        public int Hp { get; set; }
        public int Mp { get; set; }
        public int Atk { get; set; }
        public int Def { get; set; }
        public float Crit { get; set; }
        public float Cooldown { get; set; }

        // ---- 원작 정의 (2026-11-28 CONV, tools/data/gen_items.py — 열이 없는 옛 csv 면 기본값)
        /// <summary>원작 종류 (도감 item_kinds 1~53, 중국판 전용 분류는 번호 앞 세 자리). 리메이크 전용 0</summary>
        public int Kind { get; set; }
        /// <summary>원작 판매가 (원)</summary>
        public int Price { get; set; }
        /// <summary>원작 착용·사용 레벨 (0 = 제한 없음)</summary>
        public int Level { get; set; }
        /// <summary>의상 성별 (1 남 · 2 여, 0 = 공용)</summary>
        public int Gender { get; set; }
        /// <summary>원작 세트 번호 (master set.csv, 0 = 없음)</summary>
        public int SetId { get; set; }
        /// <summary>원작 출처 판 KR / CN, 리메이크 전용 RM (리메이크 id → 출처 → 원작 id)</summary>
        public string Origin { get; set; } = "";
        public int OrigId { get; set; }
        /// <summary>1 = 1차 (공통·한국판·리메이크 전용), 2 = 2차 (중국판 전용)</summary>
        public int Phase { get; set; }
        /// <summary>원작 attr 원문 (종류별 뜻 24 문서 §2-3) — 원작 장비 체계가 생기면 여기서 능력치를 읽음</summary>
        public string OrigAttr { get; set; } = "";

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
        /// <summary>처치 BP 최소·최대 (균등 랜덤). 운영값 bp.{몬스터}.min/max 가 있으면 그 값 (2026-11-25 사용자 결정: PvP 없음, BP = 사냥)</summary>
        public int BpMin { get; set; }
        public int BpMax { get; set; }
        /// <summary>리스폰 초. 0 = 리스폰 없음</summary>
        public float Respawn { get; set; }
        public bool Boss { get; set; }
        /// <summary>패턴 스킬 id, 0 = 없음</summary>
        public int SkillId { get; set; }
        /// <summary>외형 모델 (원작 m 번호, 임시)</summary>
        public string Model { get; set; } = "";
        // ---- 원작 정의 (2026-11-28 CONV, tools/data/gen_monsters.py — 열이 없는 옛 csv 면 기본값)
        /// <summary>원작 크기 배율 (중국판 list_mob size, 기본 1)</summary>
        public float Size { get; set; } = 1f;
        /// <summary>원작 출처 판 KR / CN (리메이크 id → 출처 → 원작 id)</summary>
        public string Origin { get; set; } = "";
        public int OrigId { get; set; }
        /// <summary>1 = 1차 (공통·한국판), 2 = 2차 (중국판 전용)</summary>
        public int Phase { get; set; }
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
        /// <summary>나오는 개수 상한 (Count~CountMax 균등, 원작 수량 범위 — drops.csv count_max, 비면 Count)</summary>
        public int CountMax { get; set; }
        public int Line { get; set; }
    }

    /// <summary>maps.csv</summary>
    public sealed class MapDef
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        /// <summary>마을의 던전 포털 (원작 시티맵 출구 등). PortalRadius 0 = 포털 정보 없음</summary>
        public float PortalX { get; set; }
        public float PortalZ { get; set; }
        public float PortalRadius { get; set; }
        public MapKind Kind { get; set; }
        public int MaxPlayers { get; set; }
        public float SpawnX { get; set; }
        public float SpawnZ { get; set; }
        public float Dir { get; set; }
        /// <summary>spawns.csv 에서 채움</summary>
        public List<SpawnDef> Spawns { get; set; } = new List<SpawnDef>();
    }

    /// <summary>
    /// monster_attacks.csv — 몬스터 모델별 공격 동작 (원작 sap). 예비 동작 Sign 초 → 공격 동작 Len 초, 그 안의 Hits 시각(초)에 데미지
    /// </summary>
    public sealed class MonsterAttackDef
    {
        public string Model { get; set; } = "";
        /// <summary>MA_SIGN_n / MA_ATK_n 의 n</summary>
        public int No { get; set; }
        public float Sign { get; set; }
        public float Len { get; set; }
        public List<float> Hits { get; set; } = new List<float>();
    }

    /// <summary>
    /// npcs.csv — 원작 NPC 배치 (마을 맵에 서 있는 NPC, 클라·서버 같은 표). 근거 01.Rebuild/03.원작_동작_분석/15-NPC_제노바.md
    /// Model = 원작 n 모델 번호(list_mapnpclist npcface), Origin·OrigId = 원작 출처·번호 (리메이크 id → 출처 → 원작 id)
    /// </summary>
    public sealed class NpcDef
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public int MapId { get; set; }
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public float Dir { get; set; }
        public string Model { get; set; } = "";
        /// <summary>모델 glb 를 가져올 판 KR/CN (한국판 클라에 있으면 KR — gen_npcs.py). 빈 값 = 모델 없음</summary>
        public string ModelOrigin { get; set; } = "";
        /// <summary>D 로 말 거는 거리 (m)</summary>
        public float TalkRange { get; set; }
        public string Comment { get; set; } = "";
        public string Origin { get; set; } = "";
        public int OrigId { get; set; }
        /// <summary>npc_dialogs.csv (code 순)</summary>
        public List<NpcDialogDef> Dialogs { get; set; } = new List<NpcDialogDef>();
        /// <summary>npc_shops.csv (code → 품목, 파일 순서). 아이템 표에 아직 없는 원작 번호도 들어 있음 → <see cref="ShopItems"/> 로 거름</summary>
        public Dictionary<int, List<ShopItemDef>> Shops { get; set; } = new Dictionary<int, List<ShopItemDef>>();

        /// <summary>원작 배치 맵이 있는지 (map 0 = 원작 배치 자료 없음). 그 맵이 maps.csv 에 있어야 게임에 나타남</summary>
        public bool Placed => MapId != 0;

        /// <summary>그 선택지(code)의 상점 품목 중 아이템 표(items)에 있는 것만 (원작 번호 아이템이 아직 안 들어온 품목은 뺌), pending = 뺀 개수</summary>
        public List<ShopItemDef> ShopItems(int code, IReadOnlyDictionary<int, ItemDef> items, out int pending)
        {
            var list = new List<ShopItemDef>();
            pending = 0;
            if (!Shops.TryGetValue(code, out var all)) return list;
            foreach (var s in all)
                if (items.ContainsKey(s.ItemId)) list.Add(s); else pending++;
            return list;
        }
    }

    /// <summary>npc_dialogs.csv 의 선택지 하나 (code 0 = 인사말). 보이는 레벨 = ReqLv ≤ 레벨 &lt; DelLv</summary>
    public sealed class NpcDialogDef
    {
        public int Code { get; set; }
        /// <summary>say · petmenu · shop · bpshop · petbank · talk …</summary>
        public string Kind { get; set; } = "";
        public int ReqLv { get; set; }
        public int DelLv { get; set; }
        /// <summary>선택지 제목 (인사말이면 인사말 본문)</summary>
        public string Title { get; set; } = "";
        public List<string> Pages { get; set; } = new List<string>();
        public bool VisibleAt(int level) => Code == 0 || (level >= ReqLv && level < DelLv);
    }

    public enum ShopCurrency : byte { Gold = 1, Bp = 2 }

    /// <summary>npc_shops.csv 의 품목 하나</summary>
    public sealed class ShopItemDef
    {
        public int Npc { get; set; }
        public int Code { get; set; }
        public ShopCurrency Currency { get; set; }
        public int ItemId { get; set; }
        public long Price { get; set; }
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
        /// <summary>배치별 다시 나오는 초 = 원작 list_mapmoblist mobregentime ÷ 1000 (열 respawn, C7 2026-11-29 메인 결정 3). null(빈 칸) = monsters.csv respawn(몬스터 최빈값), 0 = 안 나옴</summary>
        public float? Respawn { get; set; }
    }
}
