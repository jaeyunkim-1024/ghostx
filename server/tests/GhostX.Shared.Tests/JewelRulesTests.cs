using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

/// <summary>증폭옥 요괴병기 슬롯 장착 (GitHub #17 — 18-요괴병기_메뉴.md §9, 원작 한국판 list_item.gml 증폭옥 240줄)</summary>
public class JewelRulesTests
{
    static readonly Lazy<GameData> s_data = new(() =>
    {
        var d = TestRepo.Root();
        if (d == null) throw new DirectoryNotFoundException("리포 data/ 폴더를 찾지 못함");
        return GameData.LoadAndValidate(n => { var p = Path.Combine(d.FullName, "data", n); return File.Exists(p) ? File.ReadAllText(p) : null; });
    });
    static GameData D => s_data.Value;

    [Fact]
    public void All_240_original_jewels_are_recognized_with_original_level_band_and_durability()
    {
        var jewels = D.Items.Values.Where(i => JewelRules.IsJewel(D, i.Id)).ToList();
        Assert.Equal(240, jewels.Count);
        foreach (var it in jewels)
        {
            Assert.True(JewelRules.TryGet(D, it.Id, out var j));
            int band = it.Id / 1000 % 100;
            Assert.Equal(band * 5, j.MinLevel);          // 원작 attr 첫 값 = 레벨 띠 × 5
            Assert.Equal(band * 5 + 4, j.MaxLevel);      // 둘째 값 = 띠 × 5 + 4
            Assert.Equal(j.Kind switch { JewelKind.PhysAtk => 1500, JewelKind.MagAtk => 1000, _ => 200 }, j.Durability);   // attr 마지막 값 (quest_rewards addvalue 와 같음)
        }
        Assert.False(JewelRules.IsJewel(D, 180000051));   // 요병옥 — 이번 범위 밖 (다른 효과 · 내구 규칙)
    }

    [Theory]
    [InlineData(180001011, 200)]   // 하급 물공옥 Lv5~9
    [InlineData(180001015, 1000)]  // 최상급 물공옥
    [InlineData(180001034, 350)]   // 상급 물방옥
    [InlineData(180010022, 475)]   // Lv50~ 중급 요공옥 (띠 10~12 는 값이 다름)
    [InlineData(180012045, 500)]   // Lv60~ 최상급 요방옥
    [InlineData(180000051, 0)]     // 요병옥
    public void Original_fixattr_values(int itemId, int permille) => Assert.Equal(permille, JewelRules.OrigPermille(itemId));

    [Fact]
    public void Apply_multiplies_by_permille_only_in_level_range_and_best_of_same_kind()
    {
        PlayerStats S() => new PlayerStats { Atk = 1000, StrAtk = 100, MagAtk = 500, Def = 200, MagDef = 50 };
        var st = JewelRules.Apply(S(), D, 7, new[] { (180001011, 0), (180001023, 0), (180001034, 0), (180001045, 0) });
        Assert.Equal(1200f, st.Atk, 3);      // 물공 하급 +20%
        Assert.Equal(120f, st.StrAtk, 3);
        Assert.Equal(750f, st.MagAtk, 3);    // 요공 중상급 +50%
        Assert.Equal(370f, st.Def, 3);       // 물방 상급 +35% + 요방 최상급 +50% (사용자 확정 12-02: 요방옥도 일반 방어에) = ×1.85
        Assert.Equal(75f, st.MagDef, 3);     // 요방 최상급 +50%

        var magDefOnly = JewelRules.Apply(S(), D, 7, new[] { (180001042, 0) });   // 중급 요방옥 +25% 하나만
        Assert.Equal(250f, magDefOnly.Def, 3);      // 일반 방어(몬스터에게 받는 피해 — CombatFormula 의 p.Stats.Def)에도 적용
        Assert.Equal(62.5f, magDefOnly.MagDef, 3);

        var outOfRange = JewelRules.Apply(S(), D, 10, new[] { (180001015, 0) });   // Lv5~9 증폭옥 · 캐릭터 Lv10 → 효과 없음
        Assert.Equal(1000f, outOfRange.Atk, 3);
        var worn = JewelRules.Apply(S(), D, 7, new[] { (180001015, 1500) });       // 내구도 0 → 효과 없음
        Assert.Equal(1000f, worn.Atk, 3);
        var two = JewelRules.Apply(S(), D, 7, new[] { (180001011, 0), (180001015, 0) });   // 같은 종류 둘(정상 경로에선 막힘) → 큰 값 하나만
        Assert.Equal(2000f, two.Atk, 3);
    }

    [Fact]
    public void CheckEquip_slots_level_and_same_kind()
    {
        var empty = new int[3];
        Assert.Equal(JewelCode.Ok, JewelRules.CheckEquip(D, 180001011, 5, empty, -1, out var to));
        Assert.Equal(0, to);
        Assert.Equal(JewelCode.Ok, JewelRules.CheckEquip(D, 180001011, 9, new[] { 180001021, 0, 0 }, -1, out to));
        Assert.Equal(1, to);
        Assert.Equal(JewelCode.Level, JewelRules.CheckEquip(D, 180001011, 4, empty, -1, out _));    // 범위 아래
        Assert.Equal(JewelCode.Level, JewelRules.CheckEquip(D, 180001011, 10, empty, -1, out _));   // 범위 위
        Assert.Equal(JewelCode.SameKind, JewelRules.CheckEquip(D, 180001015, 7, new[] { 0, 180001011, 0 }, -1, out _));
        Assert.Equal(JewelCode.Ok, JewelRules.CheckEquip(D, 180001015, 7, new[] { 0, 180001011, 0 }, 1, out to));   // 같은 칸에 놓으면 바꾸기
        Assert.Equal(1, to);
        Assert.Equal(JewelCode.Full, JewelRules.CheckEquip(D, 180001041, 7, new[] { 180001011, 180001021, 180001031 }, -1, out _));
        Assert.Equal(JewelCode.Ok, JewelRules.CheckEquip(D, 180001041, 7, new[] { 180001011, 180001021, 180001031 }, 2, out to));   // 찬 칸 바꾸기
        Assert.Equal(JewelCode.NotJewel, JewelRules.CheckEquip(D, 180000051, 7, empty, -1, out _));
        Assert.Equal(JewelCode.BadSlot, JewelRules.CheckEquip(D, 180001011, 7, empty, 3, out _));
    }

    [Fact]
    public void Wear_rules_by_kind()
    {
        Assert.True(JewelRules.WearsOnDeal(JewelKind.PhysAtk, true));
        Assert.True(JewelRules.WearsOnDeal(JewelKind.PhysAtk, false));
        Assert.False(JewelRules.WearsOnDeal(JewelKind.MagAtk, true));
        Assert.True(JewelRules.WearsOnDeal(JewelKind.MagAtk, false));
        Assert.False(JewelRules.WearsOnDeal(JewelKind.PhysDef, false));
        Assert.True(JewelRules.WearsOnHurt(JewelKind.PhysDef));
        Assert.True(JewelRules.WearsOnHurt(JewelKind.MagDef));
        Assert.False(JewelRules.WearsOnHurt(JewelKind.PhysAtk));
    }

    [Fact]
    public void Protocol_37_messages_are_registered()
    {
        Assert.True(GxVersion.Protocol >= 37);
        Assert.Equal(MessageRegistry.JewelEquip, MessageRegistry.IdOf(typeof(C2S_JewelEquip)));
        Assert.Equal(MessageRegistry.JewelUnequip, MessageRegistry.IdOf(typeof(C2S_JewelUnequip)));
        Assert.Equal(MessageRegistry.StorageSort, MessageRegistry.IdOf(typeof(C2S_StorageSort)));
        Assert.Equal(5, S2C_StorageResult.OpSort);
    }
}
