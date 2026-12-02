using System;
using System.Collections.Generic;
using System.Linq;
using GhostX.Shared.Data;

namespace GhostX.Shared.Rules
{
    /// <summary>가방 정렬 방식 (C2S_BagSort.Mode)</summary>
    public enum BagSortMode : byte
    {
        /// <summary>아이템 종류별 (묶음 순서 + 묶음 안 규칙)</summary>
        Kind = 1,
        /// <summary>소지 수량 내림차순 (칸별 개수)</summary>
        Count = 2,
    }

    /// <summary>종류별 정렬 묶음 — 값 = 가방 앞에서부터의 순서</summary>
    public enum BagSortGroup : byte
    {
        /// <summary>회복 아이템: HP 회복(체력) 먼저 → GP 회복(기력) → 이름</summary>
        Recovery = 0,
        /// <summary>요괴병기 시드: 등록하는 요괴병기 레벨 오름차순 → 이름</summary>
        Seed = 1,
        /// <summary>요괴병기 아이템 (사양에 없음 — 시드 바로 뒤, 그 칸의 요괴병기 레벨 오름차순 → 이름)</summary>
        Weapon = 2,
        /// <summary>퀘스트 아이템: 이름. 원작 아이템 종류에 퀘스트 분류가 없고 퀘스트 수집물은 가방 아이템이 아님 → 지금 데이터엔 해당 없음 (자리만)</summary>
        Quest = 3,
        /// <summary>소마(원작 분류 19 소마의 진 · 20 소마의 인 — 옷에 결합하는 것): 진 → 인 → 결합 레벨 오름차순 → 이름. 사용자 요청 12-03 「의상 앞에」 (예전엔 기타로 맨 뒤)</summary>
        Soma = 4,
        /// <summary>의상(입는 것 전부): 장비 칸 순서(모자 · 상의 · 하의 · 장갑 · 신발 · 악세서리 · 율패 · 목걸이 · 반지) → 착용 레벨 오름차순 → 이름</summary>
        Wear = 5,
        /// <summary>
        /// 몬스터 드랍 아이템 = 원작 재료 종류(17 재료 · 22 천연석): 같은 아이콘끼리 모음(IconKey) → 아이콘 묶음 안은 소지 개수 내림차순 → 이름.
        /// 아이콘 묶음끼리 = 그 묶음 칸 중 가장 많은 개수 내림차순 → 아이콘 키 순 (사용자 요청 12-03, 묶음 순서는 추천으로 정한 것)
        /// </summary>
        MonsterDrop = 6,
        /// <summary>그 밖: 이름 → 같은 이름은 소지 개수 내림차순</summary>
        Etc = 7,
    }

    /// <summary>
    /// 가방 정렬 (게시판 #54 · GitHub #15, 사용자 지정 사양 2026-12-02). 서버(GameWorld.Bag.cs — 칸 재배치)와 클라가 같은 규칙.
    /// 원작: 한국판 가방엔 정렬 없음, 중국판(같은 엔진) inven.xml [정리] 단추 CLEANUP 5666 → 패킷 0x241f(내용 없음, exe 0x71a932) = 가방 전체를 서버가 한 번에 정리.
    /// 정렬 기준은 서버 쪽이라 원작 근거 없음 → 사용자 사양 + 모호한 곳은 이슈 #15 「추천으로 정한 것」. 근거 01.Rebuild/03.원작_동작_분석/31-가방_창.md §9
    /// - 가방 전체(90칸, 쪽 구분 없이)를 칸 0번부터 빈틈 없이 채움. 묶음은 합치지 않음(칸 자리만 바뀜).
    /// - 종류별: 묶음 순서(BagSortGroup — 회복 · 시드 · 요괴병기 · 퀘스트 · 소마 · 의상 · 몬스터 드랍 · 기타) → 묶음 안 규칙. 수량: 칸 개수 내림차순 → 같은 개수는 종류별 순서.
    /// - 마지막 동점은 아이템 id → 원래 칸 번호 (같은 입력이면 늘 같은 결과).
    /// </summary>
    public static class BagSortRules
    {
        /// <summary>정렬할 가방 칸 하나</summary>
        public sealed class Entry
        {
            public long Uid { get; set; }
            public int ItemId { get; set; }
            public int Slot { get; set; }
            public int Count { get; set; }
            /// <summary>요괴병기 칸의 레벨 (0 = 아직 안 정함 → 원작 base level)</summary>
            public int ArmLevel { get; set; }
        }

        public static bool IsValidMode(byte mode) => mode == (byte)BagSortMode.Kind || mode == (byte)BagSortMode.Count;

        /// <summary>종류별 묶음. 아이템 표에 없는 아이템 = 기타</summary>
        public static BagSortGroup GroupOf(ItemDef? d)
        {
            if (d == null) return BagSortGroup.Etc;
            if (d.Type == ItemType.Consumable && (d.Hp > 0 || d.Mp > 0)) return BagSortGroup.Recovery;
            if (d.Type == ItemType.Seed) return BagSortGroup.Seed;
            if (d.Type == ItemType.Weapon) return BagSortGroup.Weapon;
            if (IsSoma(d)) return BagSortGroup.Soma;
            if (EquipRules.SlotsFor(d).Length > 0) return BagSortGroup.Wear;
            if (d.Type == ItemType.Material) return BagSortGroup.MonsterDrop;
            return BagSortGroup.Etc;
        }

        /// <summary>소마 = 원작 아이템 분류 19(소마의 진) · 20(소마의 인) — 훈련 소마 진 등 중국판 소마 포함</summary>
        public static bool IsSoma(ItemDef d) => d.Kind == 19 || d.Kind == 20;

        /// <summary>
        /// 의상 종류 순서 = 원작 장비 창(phone_infoequip) 칸 순서: 모자 11 · 상의 12 · 하의 13 · 장갑 14 · 신발 15 · 악세서리 16 · 율패 17 · 목걸이 18 · 반지 19
        /// (EquipRules 칸 번호 — 반지는 A·B 두 칸 중 첫 칸)
        /// </summary>
        public static int WearOrder(ItemDef d)
        {
            var slots = EquipRules.SlotsFor(d);
            return slots.Length > 0 ? slots[0] : int.MaxValue;
        }

        /// <summary>시드가 등록하는 요괴병기의 원작 레벨 (arm_create.csv seed → weapon_levels base_level). 모르면 맨 뒤</summary>
        public static int SeedLevel(GameData data, int seedItemId) =>
            data.SeedWeapons.TryGetValue(seedItemId, out var w) && data.WeaponLevels.TryGetValue(w, out var lv) ? lv.BaseLevel : int.MaxValue;

        /// <summary>
        /// 칸 그림을 고르는 아이콘 키 = 클라 CubeAssets.Icon 과 같은 순서(큐브 → 요혼 → ItemIcons(items.csv · arm_items.csv png))의
        /// "출처 열 행" (출처 KR/CN = 시트 icon_item / cn_icon_item). 아이콘 표에 없으면 null
        /// </summary>
        public static string? IconKey(GameData data, int itemId)
        {
            string? png = null, origin = null;
            if (data.Cubes.TryGetValue(itemId, out var c)) { png = c.Png; origin = c.Origin; }
            else if (data.Souls.TryGetValue(itemId, out var s)) { png = s.Png; origin = s.Origin; }
            else if (data.ItemIcons.TryGetValue(itemId, out var ic)) { png = ic.Png; origin = ic.Origin; }
            if (string.IsNullOrEmpty(png)) return null;
            return origin + " " + png;
        }

        /// <summary>몬스터 드랍 아이콘 묶음 키 — 아이콘이 없는 아이템은 저마다 따로 (칸에 이름 글자라 그림이 같지 않음)</summary>
        static string DropIconKey(GameData data, int itemId) => IconKey(data, itemId) ?? "~" + itemId;

        /// <summary>새 칸 배치: 정렬된 순서대로 칸 0, 1, 2 … (반환 = 정렬 순서의 칸 목록)</summary>
        public static List<Entry> Sorted(GameData data, BagSortMode mode, IEnumerable<Entry> bag)
        {
            var list = bag.ToList();
            // 종류별: 몬스터 드랍 아이콘 묶음마다 가장 많은 칸 개수를 미리 계산 (묶음끼리 순서 — 비교 함수 하나로는 못 구함)
            Dictionary<string, int>? iconMax = null;
            if (mode == BagSortMode.Kind)
            {
                iconMax = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var e in list)
                {
                    if (GroupOf(Def(data, e.ItemId)) != BagSortGroup.MonsterDrop) continue;
                    var k = DropIconKey(data, e.ItemId);
                    if (!iconMax.TryGetValue(k, out var m) || e.Count > m) iconMax[k] = e.Count;
                }
            }
            list.Sort((a, b) => Compare(data, mode, a, b, iconMax));
            return list;
        }

        /// <summary>자리가 바뀌는 칸만 (uid, 새 칸). 빈 목록 = 이미 정렬됨</summary>
        public static List<(long Uid, int Slot)> Plan(GameData data, BagSortMode mode, IEnumerable<Entry> bag)
        {
            var sorted = Sorted(data, mode, bag);
            var moves = new List<(long, int)>();
            for (int i = 0; i < sorted.Count; i++)
                if (sorted[i].Slot != i) moves.Add((sorted[i].Uid, i));
            return moves;
        }

        /// <param name="iconMax">몬스터 드랍 아이콘 묶음 → 그 묶음 최대 칸 개수 (Sorted 가 종류별일 때 계산). null = 아이콘 묶음 없이 개수 내림차순 → 이름 (수량순 정렬의 같은 개수 순서 — 예전 그대로)</param>
        public static int Compare(GameData data, BagSortMode mode, Entry a, Entry b, IReadOnlyDictionary<string, int>? iconMax = null)
        {
            int c;
            if (mode == BagSortMode.Count && (c = b.Count.CompareTo(a.Count)) != 0) return c;
            c = CompareKind(data, a, b, iconMax);
            if (c != 0) return c;
            if ((c = a.ItemId.CompareTo(b.ItemId)) != 0) return c;
            return a.Slot.CompareTo(b.Slot);
        }

        /// <summary>종류별 순서 (묶음 → 묶음 안 규칙). 동점이면 0</summary>
        public static int CompareKind(GameData data, Entry a, Entry b, IReadOnlyDictionary<string, int>? iconMax = null)
        {
            var da = Def(data, a.ItemId); var db = Def(data, b.ItemId);
            var ga = GroupOf(da); var gb = GroupOf(db);
            int c = ((byte)ga).CompareTo((byte)gb);
            if (c != 0) return c;
            string na = Name(da, a.ItemId), nb = Name(db, b.ItemId);
            switch (ga)
            {
                case BagSortGroup.Recovery:
                    // 체력(HP 회복) 먼저, 그 뒤 기력(GP 회복) → 이름
                    if ((c = (da!.Hp > 0 ? 0 : 1).CompareTo(db!.Hp > 0 ? 0 : 1)) != 0) return c;
                    return NaturalCompare(na, nb);
                case BagSortGroup.Seed:
                    if ((c = SeedLevel(data, a.ItemId).CompareTo(SeedLevel(data, b.ItemId))) != 0) return c;
                    return NaturalCompare(na, nb);
                case BagSortGroup.Weapon:
                    if ((c = WeaponExpRules.LevelOf(data, a.ItemId, a.ArmLevel).CompareTo(WeaponExpRules.LevelOf(data, b.ItemId, b.ArmLevel))) != 0) return c;
                    return NaturalCompare(na, nb);
                case BagSortGroup.Soma:
                    if ((c = da!.Kind.CompareTo(db!.Kind)) != 0) return c;   // 진(19) → 인(20)
                    if ((c = da.Level.CompareTo(db.Level)) != 0) return c;
                    return NaturalCompare(na, nb);
                case BagSortGroup.Wear:
                    if ((c = WearOrder(da!).CompareTo(WearOrder(db!))) != 0) return c;
                    if ((c = da!.Level.CompareTo(db!.Level)) != 0) return c;
                    return NaturalCompare(na, nb);
                case BagSortGroup.MonsterDrop:
                    if (iconMax != null)
                    {
                        // 같은 아이콘끼리: 묶음 최대 개수 내림차순 → 아이콘 키(서수 비교) → 묶음 안 개수 내림차순 → 이름
                        string ka = DropIconKey(data, a.ItemId), kb = DropIconKey(data, b.ItemId);
                        if (!string.Equals(ka, kb, StringComparison.Ordinal))
                        {
                            int ma = iconMax.TryGetValue(ka, out var x) ? x : a.Count, mb = iconMax.TryGetValue(kb, out var y) ? y : b.Count;
                            if ((c = mb.CompareTo(ma)) != 0) return c;
                            return string.CompareOrdinal(ka, kb);
                        }
                    }
                    if ((c = b.Count.CompareTo(a.Count)) != 0) return c;
                    return NaturalCompare(na, nb);
                default:   // 퀘스트 = 이름 · 기타 = 이름 → 같은 이름은 개수 내림차순
                    if ((c = NaturalCompare(na, nb)) != 0) return c;
                    return b.Count.CompareTo(a.Count);
            }
        }

        /// <summary>
        /// 이름순: 글자는 유니코드 순서(한글 가나다 · 서버와 클라가 같은 결과 — 문화권 비교 안 씀), 숫자 덩어리는 크기순("Lv 4" &lt; "Lv 12")
        /// </summary>
        public static int NaturalCompare(string a, string b)
        {
            a ??= ""; b ??= "";
            int i = 0, j = 0;
            while (i < a.Length && j < b.Length)
            {
                char ca = a[i], cb = b[j];
                if (IsDigit(ca) && IsDigit(cb))
                {
                    int si = i, sj = j;
                    while (i < a.Length && IsDigit(a[i])) i++;
                    while (j < b.Length && IsDigit(b[j])) j++;
                    // 앞 0 을 빼고 자리 수 → 같은 자리 수면 글자 비교 = 크기 비교
                    var ra = a.Substring(si, i - si).TrimStart('0'); var rb = b.Substring(sj, j - sj).TrimStart('0');
                    int c = ra.Length.CompareTo(rb.Length);
                    if (c != 0) return c;
                    c = string.CompareOrdinal(ra, rb);
                    if (c != 0) return c;
                    continue;
                }
                if (ca != cb) return ca.CompareTo(cb);
                i++; j++;
            }
            return (a.Length - i).CompareTo(b.Length - j);
        }

        static bool IsDigit(char c) => c >= '0' && c <= '9';

        static ItemDef? Def(GameData data, int itemId) => data.Items.TryGetValue(itemId, out var d) ? d : null;

        static string Name(ItemDef? d, int itemId) => d?.Name ?? itemId.ToString();
    }
}
