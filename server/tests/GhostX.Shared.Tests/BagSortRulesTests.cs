using GhostX.Shared.Data;
using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

/// <summary>가방 정렬 (게시판 #54 · GitHub #15, 사용자 지정 사양 — 31-가방_창.md §9)</summary>
public class BagSortRulesTests
{
    static readonly Lazy<GameData> s_data = new(() =>
    {
        var d = TestRepo.Root();
        if (d == null) throw new DirectoryNotFoundException("리포 data/ 폴더를 찾지 못함");
        return GameData.LoadAndValidate(n => { var p = Path.Combine(d.FullName, "data", n); return File.Exists(p) ? File.ReadAllText(p) : null; });
    });
    static GameData D => s_data.Value;

    static long s_uid;
    static BagSortRules.Entry E(int itemId, int slot, int count = 1, int armLevel = 0) =>
        new() { Uid = ++s_uid, ItemId = itemId, Slot = slot, Count = count, ArmLevel = armLevel };

    [Fact]
    public void Kind_sort_follows_spec_groups_and_rules()
    {
        // 일부러 뒤섞은 가방 (칸 번호 띄엄띄엄 — 정렬하면 0번부터 빈틈 없이)
        var bag = new List<BagSortRules.Entry>
        {
            E(210000001, 0, 5),      // 리매 — 기타
            E(130000001, 3, 40),     // 순도 1% 요혼 — 기타
            E(170011087, 7, 2),      // 바쿠이의 티타늄바퀴 — 몬스터 드랍(재료 17) 2개
            E(220000001, 8, 30),     // 붉은 천연석 — 몬스터 드랍(천연석 22) 30개
            E(60110102, 9),          // 광기의 눈동자 반지 — 의상(반지, 장비 칸 맨 끝)
            E(20023001, 12),         // 옐로우 탑 — 의상(상의) 레벨 12
            E(10012001, 13),         // 와이즈 뽀족머리 — 의상(모자) 레벨 13
            E(100020003, 20, 3),     // 이온 소다수 — 회복(GP)
            E(100010003, 21, 3),     // 햄버거 — 회복(HP)
            E(100010001, 22, 9),     // 삼각김밥 — 회복(HP)
            E(160000007, 30),        // 로렐라이 시드 — 요괴병기 레벨 8
            E(160000001, 31),        // 비류 시드 — 요괴병기 레벨 1
            E(10001, 40, 1, 20),     // 요괴병기 로렐라이 Lv 20 — 시드 뒤
            E(150000001, 50, 1),     // 부활의 생령 — 회복 아님 → 기타
            E(190120004, 60),        // 훈련 소마 진 (레벨 10) — 소마(의상 앞)
            E(200000001, 61),        // 소마의 인 Lv 1 — 소마, 진 뒤
            E(190000004, 62),        // 소마의 진 Lv 4
        };
        var sorted = BagSortRules.Sorted(D, BagSortMode.Kind, bag).Select(x => x.ItemId).ToList();
        Assert.Equal(new[]
        {
            100010001, 100010003,    // 회복: HP 먼저(삼각김밥 · 햄버거 이름순) → GP
            100020003,
            160000001, 160000007,    // 시드: 요괴병기 레벨 1 → 8
            10001,                   // 요괴병기 아이템
            190000004, 190120004, 200000001,   // 소마: 진(레벨 4 → 10) → 인 — 의상 앞 (사용자 요청 12-03)
            10012001, 20023001, 60110102,   // 의상: 모자 → 상의 → 반지 (장비 칸 순서)
            220000001, 170011087,    // 몬스터 드랍: 아이콘이 서로 달라 아이콘 묶음 최대 개수 30 → 2
            210000001, 150000001, 130000001,   // 기타: 가나다(리매 · 부활의 생령 · 순도 1% 요혼)
        }.ToList(), sorted);
        Assert.Equal(BagSortGroup.Recovery, BagSortRules.GroupOf(D.Items[100020003]));
        Assert.Equal(BagSortGroup.Etc, BagSortRules.GroupOf(D.Items[150000001]));
        Assert.Equal(BagSortGroup.Etc, BagSortRules.GroupOf(null));
        Assert.Equal(BagSortGroup.Soma, BagSortRules.GroupOf(D.Items[200000001]));

        // 계획 = 자리가 바뀌는 칸만, 새 칸은 0번부터
        var plan = BagSortRules.Plan(D, BagSortMode.Kind, bag).ToDictionary(p => p.Uid, p => p.Slot);
        var after = bag.Select(b => new BagSortRules.Entry { Uid = b.Uid, ItemId = b.ItemId, Slot = plan.TryGetValue(b.Uid, out var s) ? s : b.Slot, Count = b.Count, ArmLevel = b.ArmLevel }).ToList();
        Assert.Equal(Enumerable.Range(0, bag.Count), after.Select(a => a.Slot).OrderBy(x => x));
        Assert.Equal(sorted, after.OrderBy(a => a.Slot).Select(a => a.ItemId).ToList());
        // 한 번 더 정렬하면 바뀌는 칸 없음
        Assert.Empty(BagSortRules.Plan(D, BagSortMode.Kind, after));
    }

    [Fact]
    public void Wear_same_kind_by_level_then_etc_same_name_by_count()
    {
        // 신발 3개: 레벨 1 · 17 · 33 순
        var shoes = new[] { E(50016001, 0), E(50016003, 1), E(50016002, 2) };
        Assert.Equal(new[] { 50016002, 50016003, 50016001 }, BagSortRules.Sorted(D, BagSortMode.Kind, shoes).Select(x => x.ItemId));
        // 기타 같은 이름(같은 아이템 여러 칸) = 개수 내림차순
        var etc = new[] { E(210000001, 0, 3), E(210000001, 1, 50), E(210000001, 2, 10) };
        Assert.Equal(new[] { 50, 10, 3 }, BagSortRules.Sorted(D, BagSortMode.Kind, etc).Select(x => x.Count));
    }

    [Fact]
    public void Monster_drop_groups_same_icon_then_count_desc()
    {
        // 사용자 예시 (12-03): 드라크의 날개가죽 · 미글의 어깨근육 = 같은 아이콘 / 그루의 뿌리조각 · 샛바라무의 나무조각 · 마리오의 나무팔 = 같은 아이콘
        const int drak = 170031001, migl = 170031003, gru = 170032009, saet = 170032011, mario = 170032014, redStone = 220000001;
        Assert.Equal("KR 7 11", BagSortRules.IconKey(D, drak));
        Assert.Equal("KR 7 11", BagSortRules.IconKey(D, migl));
        Assert.Equal("KR 6 11", BagSortRules.IconKey(D, gru));
        Assert.Equal("KR 6 11", BagSortRules.IconKey(D, saet));
        Assert.Equal("KR 6 11", BagSortRules.IconKey(D, mario));
        Assert.Equal("KR 1 22", BagSortRules.IconKey(D, redStone));
        foreach (var id in new[] { drak, migl, gru, saet, mario, redStone }) Assert.Equal(BagSortGroup.MonsterDrop, BagSortRules.GroupOf(D.Items[id]));

        var bag = new[] { E(drak, 0, 10), E(gru, 1, 20), E(redStone, 2, 40), E(mario, 3, 5), E(migl, 4, 45), E(saet, 5, 33), E(210000001, 6, 1) };
        // 아이콘 묶음 순서 = 묶음 최대 개수: 7 11(45) → 1 22(40) → 6 11(33). 묶음 안은 개수 내림차순. 기타는 그 뒤
        Assert.Equal(new[] { (migl, 45), (drak, 10), (redStone, 40), (saet, 33), (gru, 20), (mario, 5), (210000001, 1) },
            BagSortRules.Sorted(D, BagSortMode.Kind, bag).Select(x => (x.ItemId, x.Count)));
        // 같은 아이템 여러 칸도 같은 아이콘 묶음 안에서 개수순
        var same = new[] { E(gru, 0, 3), E(drak, 1, 7), E(gru, 2, 9) };
        Assert.Equal(new[] { (gru, 9), (gru, 3), (drak, 7) }, BagSortRules.Sorted(D, BagSortMode.Kind, same).Select(x => (x.ItemId, x.Count)));
        // 수량순 정렬은 그대로 (칸 개수 내림차순)
        Assert.Equal(new[] { 45, 40, 33, 20, 10, 5, 1 }, BagSortRules.Sorted(D, BagSortMode.Count, bag).Select(x => x.Count));
    }

    [Fact]
    public void Count_sort_is_per_slot_descending_then_kind_order()
    {
        var bag = new[] { E(210000001, 0, 5), E(100010001, 1, 5), E(220000001, 2, 99), E(100010001, 3, 40), E(10001, 4, 1) };
        var sorted = BagSortRules.Sorted(D, BagSortMode.Count, bag).Select(x => (x.ItemId, x.Count)).ToList();
        // 칸별 개수(합치지 않음) 99 → 40 → 5(같은 개수는 종류별: 회복 → 기타) → 1
        Assert.Equal(new[] { (220000001, 99), (100010001, 40), (100010001, 5), (210000001, 5), (10001, 1) }, sorted);
        Assert.False(BagSortRules.IsValidMode(0));
        Assert.False(BagSortRules.IsValidMode(3));
    }

    [Fact]
    public void Names_compare_numbers_by_size()
    {
        Assert.True(BagSortRules.NaturalCompare("소마의 진 Lv 4", "소마의 진 Lv 12") < 0);
        Assert.True(BagSortRules.NaturalCompare("가방", "나무") < 0);
        Assert.True(BagSortRules.NaturalCompare("Lv 007", "Lv 7") == 0);
        Assert.True(BagSortRules.NaturalCompare("리매", "리매 상자") < 0);
    }
}
