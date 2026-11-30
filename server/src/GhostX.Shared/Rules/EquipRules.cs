using System;
using System.Collections.Generic;
using System.Linq;
using GhostX.Shared.Data;

namespace GhostX.Shared.Rules
{
    /// <summary>옵션 종류 (원작 1~14 — 중국판 exe 0x6ee3ac 점프표, 도감 option_names). 28 문서 §2</summary>
    public enum EquipOpt : byte
    {
        None = 0, Str = 1, Spr = 2, Vit = 3, Dex = 4, Pat = 5, AllStats = 6, Hp = 7, Gp = 8,
        PhysAtk = 9, MagAtk = 10, PhysDef = 11, MagDef = 12, Crit = 13, DefRate = 14,
    }

    /// <summary>장비 · 스탯 · 칭호 요청 종류 (S2C_EquipResult.Op)</summary>
    public enum EquipOp : byte { Equip = 1, StatUp = 2, StatReset = 3, TitleSet = 4, TitleDelete = 5, TitlePromote = 6 }

    /// <summary>장비 · 스탯 · 칭호 결과 (S2C_EquipResult.Code). 원작 문구는 EquipRules.Text</summary>
    public enum EquipCode : byte
    {
        Ok = 0,
        NotFound = 1, NotEquipment = 2, BadSlot = 3, LowLevel = 4, WrongGender = 5, Busy = 6, DbError = 7, Dead = 8,
        NoPoints = 10, BadStat = 11, AlreadyReset = 12, NoResetCount = 13,
        NoTitle = 20, TitleFull = 21, TitleStandby = 22, NotOpen = 23,
    }

    /// <summary>
    /// 장비 10칸 · 옵션 합산 · 세트 · 스탯 포인트 (원작). 근거 01.Rebuild/03.원작_동작_분석/28-장비_능력치_평판_도감.md
    /// - 리메이크 장비 칸 = 원작 칸 + 10 (container 1): 11 모자 · 12 상의 · 13 하의 · 14 장갑 · 15 신발 · 16 악세서리 · 17 율패 · 18 목걸이 · 19 반지A · 20 반지B.
    ///   0 활성 요괴병기 · 3·4 대기 요괴병기는 그대로 (BagPlanner). 원작 칸 → 분류: 중국판 exe 0x499e3d (칸 → 분류) · 0x4a1cce (분류 → 칸)
    /// - 분류 = ItemDef.Kind (원작 번호 ÷ 10,000,000): 1~5 의상 → 같은 칸, 6 반지 → 19·20, 7 목걸이 → 18, 9 장신구(율패) → 17,
    ///   19·20 소마 = 장착이 아니라 옷에 결합(K NPC 기능). 리메이크 전용 방어구 → 12, 장신구 → 16 (원작 분류가 없는 악세서리 칸 — 메인 결정)
    /// - 옵션 합산 = 고유 장비 고정 옵션(items.csv opts) + 세트 누적 효과(sets.csv) + 장착 칭호(titles.csv ability) + 반지 물방 · 목걸이 요방 기본값(attr 셋째)
    /// </summary>
    public static class EquipRules
    {
        public const int SlotCap = 11, SlotJacket = 12, SlotPants = 13, SlotGlove = 14, SlotShoe = 15,
                         SlotAccessory = 16, SlotYulpae = 17, SlotNecklace = 18, SlotRingA = 19, SlotRingB = 20;
        public const int FirstSlot = SlotCap, LastSlot = SlotRingB;
        /// <summary>겉모습에 보이는 의상 칸 (머리 · 상의 · 하의 · 장갑 · 신발) — EntityInfo.Costumes 순서 (2026-11-30)</summary>
        public static readonly int[] CostumeSlots = { SlotCap, SlotJacket, SlotPants, SlotGlove, SlotShoe };
        /// <summary>스탯 순서 (원작 phone_info STR · SPR · VIT · DEX · PAT = 힘 · 기 · 체 · 속 · 인)</summary>
        public const int StatCount = 5;
        public static readonly string[] StatNames = { "힘", "기", "체", "속", "인" };

        public static bool IsGearSlot(int slot) => slot >= FirstSlot && slot <= LastSlot;

        /// <summary>장비 칸 이름 (로그 · 안내)</summary>
        public static string SlotName(int slot) => slot switch
        {
            SlotCap => "모자", SlotJacket => "상의", SlotPants => "하의", SlotGlove => "장갑", SlotShoe => "신발",
            SlotAccessory => "악세서리", SlotYulpae => "율패", SlotNecklace => "목걸이", SlotRingA => "반지A", SlotRingB => "반지B",
            BagPlanner.EquipWeapon => "요괴병기", _ => $"칸 {slot}",
        };

        /// <summary>이 아이템이 들어갈 수 있는 장비 칸 (10칸 쪽). 없으면 빈 배열 — 요괴병기는 BagPlanner.EquipWeapon 따로</summary>
        public static int[] SlotsFor(ItemDef d)
        {
            switch (d.Type)
            {
                case ItemType.Armor: return new[] { SlotJacket };
                case ItemType.Accessory: return new[] { SlotAccessory };
                case ItemType.Costume:
                    return d.Kind >= 1 && d.Kind <= 5 ? new[] { 10 + d.Kind } : Array.Empty<int>();
                case ItemType.Gear:
                    switch (d.Kind)
                    {
                        case 6: return new[] { SlotRingA, SlotRingB };
                        case 7: return new[] { SlotNecklace };
                        case 9: return new[] { SlotYulpae };
                        default: return Array.Empty<int>();   // 19·20 소마 = 옷에 결합 (장착 아님)
                    }
                default: return Array.Empty<int>();
            }
        }

        public static bool CanGoTo(ItemDef d, int slot) => Array.IndexOf(SlotsFor(d), slot) >= 0;

        /// <summary>착용 조건 (원작 attr 첫 값 = 레벨, 의상 둘째 = 성별 1 남 · 2 여). 캐릭터 성별 0 남 · 1 여</summary>
        public static EquipCode CanWear(ItemDef d, int level, int gender)
        {
            if (SlotsFor(d).Length == 0) return EquipCode.NotEquipment;
            if (d.Level > 0 && level < d.Level) return EquipCode.LowLevel;
            if (d.Gender != 0 && d.Gender != gender + 1) return EquipCode.WrongGender;
            return EquipCode.Ok;
        }

        /// <summary>
        /// 장착할 칸 고르기: want 가 이 아이템 칸이면 그 칸, 아니면 첫 칸.
        /// 반지는 A 가 비면 A, 아니면 B 가 비면 B, 둘 다 차면 A (원작은 끌어다 놓은 칸 — 추정)
        /// </summary>
        public static int PickSlot(ItemDef d, int want, Func<int, bool> occupied)
        {
            var slots = SlotsFor(d);
            if (slots.Length == 0) return -1;
            if (Array.IndexOf(slots, want) >= 0) return want;
            foreach (var s in slots) if (!occupied(s)) return s;
            return slots[0];
        }

        /// <summary>장비 · 세트 · 칭호 옵션 합 (인덱스 = EquipOpt 1~14) + 반지 · 목걸이 · 소마 기본 방어</summary>
        public sealed class Bonus
        {
            public readonly int[] Opt = new int[15];
            /// <summary>반지(6)·소마 attr 셋째 = 물리방어</summary>
            public int BasePhysDef;
            /// <summary>목걸이(7) attr 셋째 · 소마 넷째 = 요력방어</summary>
            public int BaseMagDef;
            /// <summary>끼고 있는 세트 → 개수 (정보 표시)</summary>
            public readonly Dictionary<int, int> SetCounts = new Dictionary<int, int>();

            public int this[EquipOpt k] => Opt[(int)k];
            public static readonly Bonus Empty = new Bonus();
        }

        /// <param name="gearItemIds">장비 칸 11~20 (+ 리메이크 방어구 · 장신구) 의 아이템 + 그 옷에 결합된 소마 — 요괴병기 제외
        /// (원작 exe 0x6ee2d0: 장비마다 옷 + 소마 두 덩이, 세트 개수에도 소마가 들어감 — 세트 952 수제자는 소마만으로 된 세트)</param>
        /// <param name="titleId">장착한 명예칭호 (0 = 없음)</param>
        /// <param name="extra">장착한 아이템의 노란 옵션 줄 (character_item_option — 원작 아이템 +0x514 종류 · +0x518 값)</param>
        /// <param name="rowItemIds">
        /// 노란 옵션 줄(extra)이 칸에 따로 있는 아이템 번호 (같은 번호가 여러 칸이면 그 수만큼) — 이 아이템들은 고유 장비 고정 옵션(fixattr)을 더하지 않음.
        /// 원작 fixattr 은 아이템 칸 +0x514 옵션의 처음 값이라(미션 보상 "번호 등급 종류 값" = 같은 꼴) 칸 줄이 있으면 그 줄이 곧 그 아이템 옵션 (피드백 16, 2026-11-30 — 두 번 더하던 것 고침).
        /// 옷에 박힌 소마는 옷 칸 줄이 그 소마의 줄 → 소마 번호를 넣음
        /// </param>
        public static Bonus Sum(GameData data, IEnumerable<int> gearItemIds, int titleId, IEnumerable<EquipOptValue>? extra = null, IEnumerable<int>? rowItemIds = null)
        {
            var b0 = SumCore(data, gearItemIds, titleId, rowItemIds);
            if (extra != null) foreach (var o in extra) Add(b0, o.Kind, o.Value);
            return b0;
        }

        static Bonus SumCore(GameData data, IEnumerable<int> gearItemIds, int titleId, IEnumerable<int>? rowItemIds)
        {
            var b = new Bonus();
            var ids = gearItemIds.ToList();
            var rows = new Dictionary<int, int>();
            if (rowItemIds != null) foreach (var r in rowItemIds) rows[r] = (rows.TryGetValue(r, out var rn) ? rn : 0) + 1;
            foreach (var id in ids)
            {
                if (!data.Items.TryGetValue(id, out var d)) continue;
                if (rows.TryGetValue(id, out var left) && left > 0) rows[id] = left - 1;   // 칸 줄(extra)이 이 아이템 옵션 — 고정 옵션은 안 더함
                else if (data.ItemFixOpts.TryGetValue(id, out var opts))
                    foreach (var o in opts) Add(b, o.Kind, o.Value);
                if (d.Type == ItemType.Gear)
                {
                    var a = Attr(d.OrigAttr);
                    if (d.Kind == 6 && a.Length >= 3) b.BasePhysDef += a[2];
                    else if (d.Kind == 7 && a.Length >= 3) b.BaseMagDef += a[2];
                    else if ((d.Kind == 19 || d.Kind == 20) && a.Length >= 4) { b.BasePhysDef += a[2]; b.BaseMagDef += a[3]; }   // 소마 attr 셋째 물방 · 넷째 요방 (24 문서 §2-3)
                    // 율패(9) attr "0 0 a b" 뜻 미확인 (원작 정보창 합산 0x6ee944 도 무시) → 안 씀 (결정 필요)
                }
                if (d.SetId != 0) b.SetCounts[d.SetId] = (b.SetCounts.TryGetValue(d.SetId, out var n) ? n : 0) + 1;
            }
            // 세트: 낀 개수 ≥ 필요 개수인 효과 모두 (누적 — exe 0x6ee5c2~0x6ee703)
            foreach (var kv in b.SetCounts)
            {
                if (!data.Sets.TryGetValue(kv.Key, out var set)) continue;
                foreach (var e in set.Bonus) if (kv.Value >= e.Need) Add(b, e.Kind, e.Value);
            }
            if (titleId != 0 && data.Titles.TryGetValue(titleId, out var t))
                foreach (var o in t.Ability) Add(b, o.Kind, o.Value);
            return b;
        }

        static void Add(Bonus b, int kind, int value)
        {
            if (kind < 1 || kind > 14) return;
            b.Opt[kind] += value;
        }

        static int[] Attr(string s)
        {
            if (string.IsNullOrEmpty(s)) return Array.Empty<int>();
            var parts = s.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var r = new int[parts.Length];
            for (int i = 0; i < parts.Length; i++) int.TryParse(parts[i], out r[i]);
            return r;
        }

        // ------------------------------------------------------------------ 스탯 포인트

        /// <summary>레벨 L 의 총 스탯 포인트 = 첫 지급 + 레벨당 × (L − 1) (사용자 결정 2026-11-28: 5 + 5 × (L − 1))</summary>
        public static int PointsTotal(CharStatsDef c, int level) => c.StartPoints + c.PointsPerLevel * Math.Max(0, level - 1);

        /// <summary>
        /// 남은 스탯 포인트 = 총 포인트 − Σ(분배 − 시작값). 저장하지 않음 (char_stats.csv 를 바꾸면 바로 따라감).
        /// 초기화하면 분배가 모두 시작값이 되어 쓴 포인트가 전부 돌아옴
        /// </summary>
        public static int PointsLeft(CharStatsDef c, int level, IReadOnlyList<short> stats)
        {
            int spent = 0;
            for (int i = 0; i < StatCount && i < stats.Count; i++) spent += stats[i] - c.StartStat;
            return PointsTotal(c, level) - spent;
        }

        public static EquipCode CheckStatUp(CharStatsDef c, int level, IReadOnlyList<short> stats, int stat)
        {
            if (stat < 0 || stat >= StatCount) return EquipCode.BadStat;
            if (stats[stat] >= short.MaxValue) return EquipCode.BadStat;
            return PointsLeft(c, level, stats) >= 1 ? EquipCode.Ok : EquipCode.NoPoints;
        }

        /// <summary>초기화: 다섯 스탯이 이미 모두 시작값이면 s_00799 · 남은 횟수 0 이면 막힘 (원작은 0회면 단추를 숨김)</summary>
        /// <summary>
        /// 레벨 L 까지 받은 능력치 초기화 횟수 = 처음 reset_first + ⌊L ÷ reset_every_levels⌋ (사용자 결정 2026-11-28 S2: 처음 1회 + 레벨 구간마다 1회,
        /// 기본 Lv10 · 20 · 30 … 에 +1). 저장하지 않고 계산 → 기존 캐릭터도 지금 레벨 기준으로 받은 것, 구간을 바꾸면 바로 따라감
        /// </summary>
        public static int ResetsGranted(CharStatsDef c, int level) =>
            c.ResetFirst + (c.ResetEveryLevels > 0 ? Math.Max(0, level) / c.ResetEveryLevels : 0);

        /// <summary>남은 능력치 초기화 횟수 = 받은 횟수 + 아이템 등 추가(stat_reset_count, 원작 s_00688) − 쓴 횟수(stat_reset_used)</summary>
        public static int ResetsLeft(CharStatsDef c, int level, int bonus, int used) => Math.Max(0, ResetsGranted(c, level) + bonus - used);

        public static EquipCode CheckReset(CharStatsDef c, IReadOnlyList<short> stats, int resetCount)
        {
            bool all = true;
            for (int i = 0; i < StatCount; i++) if (stats[i] != c.StartStat) { all = false; break; }
            if (all) return EquipCode.AlreadyReset;
            return resetCount > 0 ? EquipCode.Ok : EquipCode.NoResetCount;
        }

        /// <summary>최종 스탯 (인덱스 0~4) = 분배 + 요괴병기 stat + 옵션 1~5 + 옵션 6(다섯 모두)</summary>
        public static int[] Totals(IReadOnlyList<short> stats, IReadOnlyList<int>? weaponStats, Bonus b)
        {
            var r = new int[StatCount];
            for (int i = 0; i < StatCount; i++)
                r[i] = stats[i] + (weaponStats != null && i < weaponStats.Count ? Math.Max(0, weaponStats[i]) : 0) + b.Opt[i + 1] + b.Opt[(int)EquipOpt.AllStats];
            return r;
        }

        /// <summary>원작 문구 (없으면 리메이크가 이유를 풀어 씀)</summary>
        public static string Text(EquipCode c) => c switch
        {
            EquipCode.Ok => "",
            EquipCode.NotFound => "아이템을 찾을 수 없습니다.",
            EquipCode.NotEquipment => "착용할 수 없는 아이템입니다.",   // 원작 s_00175 "착용아이템 오류" 를 풀어 씀
            EquipCode.BadSlot => "그 칸에는 착용할 수 없습니다.",       // 원작 s_00176 "착용슬롯 오류"
            EquipCode.LowLevel => "레벨이 부족하여 착용할 수 없습니다.",
            EquipCode.WrongGender => "성별이 맞지 않아 착용할 수 없습니다.",
            EquipCode.Busy => "잠시 후 다시 시도해 주세요.",
            EquipCode.DbError => "저장하지 못했습니다. 잠시 후 다시 시도해 주세요.",
            EquipCode.Dead => "쓰러진 상태에서는 할 수 없습니다.",
            EquipCode.NoPoints => "남은 스탯 포인트가 없습니다.",
            EquipCode.BadStat => "잘못된 능력치입니다.",
            EquipCode.AlreadyReset => "이미 초기화 상태입니다.",          // 원작 s_01872
            EquipCode.NoResetCount => "능력치 초기화 횟수가 없습니다.",
            EquipCode.NoTitle => "가지고 있지 않은 명예칭호입니다.",
            EquipCode.TitleFull => "명예칭호가 가득찼습니다.",             // 원작 s_01838
            EquipCode.TitleStandby => "대기 명예칭호는 [정식] 으로 옮긴 뒤 쓸 수 있습니다.",
            EquipCode.NotOpen => "아직 열리지 않은 명예칭호입니다.",
            _ => "알 수 없는 오류입니다.",
        };
    }
}
