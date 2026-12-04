using System.Linq;
using GhostX.Shared.Data;
using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

/// <summary>
/// 공통-6 원작 → 리메이크 변환기 (2026-11-28 CONV): tools/data/gen_items.py · gen_monsters.py · gen_drops.py 결과.
/// 근거 01.Rebuild/03.원작_동작_분석/24-몬스터_아이템_드롭_데이터.md
/// </summary>
public class OrigDataConvTests
{
    static string DataDir()
    {
        var d = TestRepo.Root();
        return Path.Combine(d!.FullName, "data");
    }

    static GameData Data() => GameData.LoadFromDirectory(DataDir());

    static GameData LoadWith(string file, Func<string, string> edit)
    {
        var t = GameData.Files.ToDictionary(f => f, f => File.ReadAllText(Path.Combine(DataDir(), f)));
        t[file] = edit(t[file]);
        return GameData.Load(n => t.TryGetValue(n, out var s) ? s : null);
    }

    [Fact]
    public void Kept_rows_keep_their_ids_and_values()
    {
        var d = Data();
        // QA-43 (2026-11-30, 원작 우선): 리메이크 물약 2001 · 2002 폐기 → HP 회복 = 원작 삼각김밥 그대로 (묶음 20 · HP 1200 · 5초)
        Assert.False(d.Items.ContainsKey(2001));
        Assert.False(d.Items.ContainsKey(2002));
        var hp = d.Items[100010001];
        Assert.Equal((ItemType.Consumable, 99, 1200, 5f, "KR", 100010001), (hp.Type, hp.Stack, hp.Hp, hp.Cooldown, hp.Origin, hp.OrigId));
        Assert.Equal(79, d.Items[10001].Atk);
        Assert.Equal(("KR", 10001, 1), (d.Items[10001].Origin, d.Items[10001].OrigId, d.Items[10001].Phase));
        Assert.Equal(("CN", 30069, 2), (d.Items[30069].Origin, d.Items[30069].OrigId, d.Items[30069].Phase));
        var revive = d.Items[150000001];
        Assert.Equal((ItemType.Revive, 99, 15), (revive.Type, revive.Stack, revive.Kind));   // 묶음 99 = 예전 값 그대로 (원작 max 100)
        Assert.Equal("2 13", d.ItemIcons[150000001].Png);                                    // 원작 아이콘 칸 (icon_item_02)

        var mig = d.Monsters[1001];
        Assert.Equal((11, 2711, 79, 10, 17 * 4, 45f), (mig.Level, mig.Hp, mig.Atk, mig.Def, mig.Exp, mig.Respawn));   // 레벨 원작 11 (QA-43 — 중국판 list_mob · 도감) · exp × 몬스터 k 4 (exp.mob_k — 2026-11-30 피드백 19 B 15 → 2026-12-04 B안 4) · atk = 밸런스 (피드백 9) · hp = #12 밸런스 (12-02, balance_monsters.py)
        Assert.Equal((1, 3), (mig.BpMin, mig.BpMax));   // B안 공식 Lv11
        Assert.Equal(("KR", 10010008, 1), (mig.Origin, mig.OrigId, mig.Phase));
        Assert.Equal(3901, d.Monsters[1004].SkillId);
        // 원작 번호 10010008 등은 유지 행 1001~1004 로 대신 — 같은 몬스터를 두 번 넣지 않음
        Assert.All(new[] { 10010008, 10010026, 10010007, 10010060 }, id => Assert.False(d.Monsters.ContainsKey(id)));
        Assert.Single(d.Monsters.Values, m => m.OrigId == 10010060);
    }

    [Fact]
    public void Original_items_are_converted_with_origin_kind_and_icon()
    {
        var d = Data();
        // 원작 삼각김밥: attr "0 5 1200" → HP 1200 · 재사용 5초, 묶음 = 원작 max 20 → 99 (2026-11-30 사용자)
        var rice = d.Items[100010001];
        Assert.Equal((ItemType.Consumable, 1200, 0, 5f, 99, 10, "KR", 1), (rice.Type, rice.Hp, rice.Mp, rice.Cooldown, rice.Stack, rice.Kind, rice.Origin, rice.Phase));
        Assert.Equal("1 0", d.ItemIcons[100010001].Png);
        // 원작 소다수 = GP
        Assert.Equal((ItemType.Consumable, 300), (d.Items[100020001].Type, d.Items[100020001].Mp));
        // 의상: 모자 kind 1 · 남 · 착용 Lv13
        var hat = d.Items[10012001];
        Assert.Equal((ItemType.Costume, 1, 1, 13, 450), (hat.Type, hat.Kind, hat.Gender, hat.Level, hat.Price));
        // 원작 장비: 반지 attr 원문 보존, 리메이크 효과 열 0 (장비 칸에 안 들어감)
        var ring = d.Items[60010006];
        Assert.Equal((ItemType.Gear, 6, 6, "6 0 20 0", 0), (ring.Type, ring.Kind, ring.Level, ring.OrigAttr, ring.Def));
        Assert.False(ring.IsEquipment);
        Assert.Equal(-1, BagPlanner.EquipSlotOf(ring));
        // 중국판 충돌 번호 → id_remap 새 번호, 원작 번호는 orig_id
        var cn = d.Items[170912095];
        Assert.Equal((ItemType.Material, "CN", 170012095, 2), (cn.Type, cn.Origin, cn.OrigId, cn.Phase));
        // 원작 아이템 1차·2차 모두 들어옴 (arm_items.csv 와 번호가 겹치지 않음 — 겹치면 로드 오류)
        Assert.True(d.Items.Values.Count(i => i.Phase == 1 && i.Origin == "KR") > 1300);
        Assert.True(d.Items.Values.Count(i => i.Phase == 2) > 1800);
    }

    [Fact]
    public void Original_monsters_have_phase_origin_and_estimated_stats_by_level()
    {
        var d = Data();
        Assert.Equal(703, d.Monsters.Values.Count(m => m.Phase == 1));   // 1차 = 공통+한국판 703 (HANDOFF 2026-11-28 후보 1)
        Assert.True(d.Monsters.Values.Count(m => m.Phase == 2) > 200);
        var morae = d.Monsters[1];                                          // 고장난 모레 Lv3 (원작)
        Assert.Equal((3, false, "KR", 1, "m00001"), (morae.Level, morae.Boss, morae.Origin, morae.OrigId, morae.Model));
        var fox = d.Monsters[300301];                                       // 금여우 Lv50 보스 (중국판)
        Assert.Equal((50, true, "CN", 2), (fox.Level, fox.Boss, fox.Origin, fox.Phase));
        // 추정 능력치는 레벨이 오를수록 커짐 (FIX-5 Lv10 기준 비례), 보스 > 같은 레벨 일반
        var lv50 = d.Monsters.Values.Where(m => m.Level == 50 && !m.Boss && m.Origin.Length > 0 && m.Id > 1004).First();
        Assert.True(lv50.Hp > morae.Hp && lv50.Atk > morae.Atk && lv50.Exp > morae.Exp);
        Assert.True(fox.Hp > lv50.Hp * 5);
        // BP = B안 공식 (일반 max(1,⌊L/10⌋)~max(2,⌈L/5⌉), 보스 ×10)
        Assert.Equal((5, 10), (lv50.BpMin, lv50.BpMax));
        Assert.Equal((50, 100), (fox.BpMin, fox.BpMax));
    }

    [Fact]
    public void Drops_follow_korean_server_rules_and_route_decisions()
    {
        var d = Data();
        var morae = d.Monsters[1];
        // 한국판 서버 드롭 (도감): 강화 그룹 10%, 장비 3종 중 1 = 2%, 재료 30% 1~2개
        Assert.Contains(morae.Drops, g => Math.Abs(g.Chance - 0.1f) < 1e-6 && g.Entries.Any(e => e.ItemId == 110000001));
        var equip = morae.Drops.Single(g => g.Entries.Any(e => e.ItemId == 190000001));
        Assert.Equal((0.02f, 3), (equip.Chance, equip.Entries.Count));
        var mat = morae.Drops.Single(g => g.Entries.Any(e => e.ItemId == 170021002)).Entries.Single();
        Assert.Equal((1, 2), (mat.Count, mat.CountMax));
        // 확률 0 (HP·GP 음식) 은 넣지 않음
        Assert.DoesNotContain(morae.Drops, g => g.Entries.Any(e => e.ItemId == 100010001));
        // 요괴병기 획득 루트 결정: 금여우 → 시드 5% 별도 그룹
        var fox = d.Monsters[300301];
        var seeds = fox.Drops.Where(g => g.Entries.Count == 1 && d.Items[g.Entries[0].ItemId].Type == ItemType.Seed).ToList();
        Assert.True(seeds.Count >= 1);
        Assert.All(seeds, g => Assert.Equal(0.05f, g.Chance, 4));
        // 원작 수량: 모스키(1004, QA-43 부터 원작 드롭) 장비 1개 고정 · 강화 1~2개
        Assert.All(d.Monsters[1004].Drops.Single(g => g.Group == 2).Entries, e => Assert.Equal((1, 1), (e.Count, e.CountMax)));
        Assert.All(d.Monsters[1004].Drops.Single(g => g.Group == 1).Entries, e => Assert.Equal((1, 2), (e.Count, e.CountMax)));
    }

    [Fact]
    public void Drop_count_range_rolls_inside_min_max()
    {
        var m = new MonsterDef { Id = 1 };
        var g = new DropGroup { Group = 1, Chance = 1f, TotalWeight = 1 };
        g.Entries.Add(new DropEntry { ItemId = 170021002, Weight = 1, Count = 2, CountMax = 4 });
        m.Drops.Add(g);
        var rng = new Random(42);
        var seen = new HashSet<int>();
        for (int i = 0; i < 300; i++)
        {
            var got = DropRoller.Roll(m, rng).Single();
            Assert.InRange(got.Count, 2, 4);
            seen.Add(got.Count);
        }
        Assert.Equal(new[] { 2, 3, 4 }, seen.OrderBy(x => x));
    }

    [Fact]
    public void Validator_catches_bad_conv_columns()
    {
        // count_max < count
        var d1 = LoadWith("drops.csv", t => t + "\n1,99,0.5,170021002,1,3,2,테스트\n");
        Assert.Contains(GameDataValidator.Validate(d1), x => x.Contains("count_max 2"));
        // 아이템 origin 이 KR/CN/RM 밖
        var d2 = LoadWith("items.csv", t => t.Replace("100010001,삼각김밥,consumable,0,99,1200,0,0,0,0,5,10,1,0,0,0,KR,", "100010001,삼각김밥,consumable,0,99,1200,0,0,0,0,5,10,1,0,0,0,XX,"));
        Assert.Contains(GameDataValidator.Validate(d2), x => x.Contains("100010001") && x.Contains("origin"));
        // 원작 장비(gear)에 리메이크 효과 열을 넣으면 오류
        var d3 = LoadWith("items.csv", t => t.Replace("60010006,여행자의 반지,gear,0,1,0,0,0,0,", "60010006,여행자의 반지,gear,0,1,0,0,0,20,"));
        Assert.Contains(GameDataValidator.Validate(d3), x => x.Contains("60010006") && x.Contains("효과 열"));
    }
}
