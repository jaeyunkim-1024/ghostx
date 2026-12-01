using GhostX.Shared.Data;
using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

/// <summary>캐릭터 패시브 트리 규칙 + 원작 값 (01.Rebuild/03.원작_동작_분석/29-캐릭터_패시브_트리.md)</summary>
public class PassiveTreeRulesTests
{
    static readonly Lazy<GameData> s_data = new(() =>
    {
        var d = TestRepo.Root();
        if (d == null) throw new DirectoryNotFoundException("리포 data/ 폴더를 찾지 못함");
        return GameData.LoadAndValidate(n => { var p = Path.Combine(d.FullName, "data", n); return File.Exists(p) ? File.ReadAllText(p) : null; });
    });
    static GameData D => s_data.Value;

    static Dictionary<int, int> L(params (int Passive, int Level)[] x) => x.ToDictionary(t => t.Passive, t => t.Level);

    [Fact]
    public void Original_values_korean_first()
    {
        // 한국판 23 (1차) + 중국판 추가 4 (2차)
        Assert.Equal(23, D.Passives.Values.Count(p => p.Phase == 1));
        Assert.Equal(new[] { 1000024, 1000025, 1000026, 1000027 }, D.Passives.Values.Where(p => p.Phase == 2).Select(p => p.Id).OrderBy(x => x));
        // 근육단련 = 한국판 2·4·8·13·20 (중국판 1~5 아님), REQLEV 5
        var m = D.Passives[1000002];
        Assert.Equal(new[] { 2, 4, 8, 13, 20 }, m.Levels.Select(l => l.Value));
        Assert.Equal((5, 0, 5), (m.ReqLevel, m.ReqPoint, m.MaxLevel));
        // 소드마스터 = 한국판 최대 1 · 세검 수련 Lv5 · Lv40 · 포인트 20 · 효과 번호 801170001 (요괴병기 트리 3Lv REQPASSKILL)
        var sm = D.Passives[1000011];
        Assert.Equal((1, 1000003, 5, 40, 20, 801170001), (sm.MaxLevel, sm.ReqSkill, sm.ReqSkillLevel, sm.ReqLevel, sm.ReqPoint, sm.Levels[0].MapId));
        Assert.True(sm.IsMastery);
        // 마스터리 4종 = 세검 1 · 도 3 · 장착 5 · 이도 2 (탑승 4 는 원작에 마스터리 없음)
        Assert.Equal(new[] { 801170001, 802170001, 803170001, 805170001 },
            D.Passives.Values.Where(p => p.IsMastery).Select(p => p.Levels[0].MapId).OrderBy(x => x));
        // 계열 수련 효과 3 의 계열: 세검 1 · 도 3 · 장착 5 · 이도 2
        Assert.Equal((1, 3, 5, 2), (D.Passives[1000003].Levels[0].Family, D.Passives[1000004].Levels[0].Family,
                                    D.Passives[1000005].Levels[0].Family, D.Passives[1000006].Levels[0].Family));
        // 창 칸 = INDEX − 1000001
        Assert.All(D.Passives.Values, p => Assert.Equal(p.Id - 1000001, p.Btn));
    }

    [Fact]
    public void Points_are_level_div_2()
    {
        Assert.Equal((0, 0, 6, 30), (PassiveTreeRules.PointsTotal(1), PassiveTreeRules.PointsTotal(0), PassiveTreeRules.PointsTotal(12), PassiveTreeRules.PointsTotal(60)));
        Assert.Equal(3, PassiveTreeRules.Spent(D, L((1000002, 2), (1000001, 1))));
        Assert.Equal(3, PassiveTreeRules.Remaining(D, 12, L((1000002, 2), (1000001, 1))));
        Assert.Equal(0, PassiveTreeRules.Remaining(D, 2, L((1000002, 2))));
    }

    [Fact]
    public void Check_returns_original_codes()
    {
        PassiveResult C(int lv, Dictionary<int, int> have, int map) => PassiveTreeRules.Check(D, lv, have, map, out _, out _);
        var none = L();
        Assert.Equal(PassiveResult.Ok, C(12, none, 800020001));
        Assert.Equal(PassiveResult.NoPoints, C(1, none, 800020001));                         // −3 (Lv1 = 0 포인트)
        Assert.Equal(PassiveResult.LowLevel, C(4, none, 800020001));                         // −4 REQLEV 5
        Assert.Equal(PassiveResult.NeedUsedPoints, C(12, L((1000002, 2)), 801030001));       // −6 세검 수련 REQPOINT 5
        Assert.Equal(PassiveResult.NeedPrereq, C(20, L((1000002, 5)), D.Passives[1000007].Levels[0].MapId));   // −5 오토가드 ← 세검 수련 2
        Assert.Equal(PassiveResult.AlreadyHave, C(12, L((1000002, 2)), 800020001));          // −2
        Assert.Equal(PassiveResult.MaxLevel, C(60, L((1000002, 5)), 800020005));             // −1
        Assert.Equal(PassiveResult.BadSkill, C(12, L((1000002, 1)), 800020003));             // 다음 레벨이 아님
        Assert.Equal(PassiveResult.BadSkill, C(12, none, 12345));
        Assert.Equal(PassiveResult.NotOpen, C(60, L((1000003, 5)), 801031001));              // 2차 (중국판 추가)
        // −7 궁극 하나만: 소드마스터가 있으면 무한이도류 거절
        var full = L((1000001, 5), (1000002, 5), (1000003, 5), (1000006, 5), (1000011, 1));
        Assert.Equal(PassiveResult.OneUltimate, C(60, full, 802170001));
        full.Remove(1000011);
        Assert.Equal(PassiveResult.Ok, C(60, full, 802170001));
        // 1레벨 이상이면 REQLEV·선행은 다시 보지 않음 (원작 클라 0x6f6e20 — 레벨 0 일 때만)
        Assert.Equal(PassiveResult.Ok, C(4, L((1000002, 1)), 800020002));
    }

    [Fact]
    public void Bonus_applies_original_effects()
    {
        var b = PassiveTreeRules.Bonus(D, L((1000002, 2), (1000003, 3), (1000015, 3), (1000019, 3), (1000022, 2), (1000023, 1)));
        Assert.Equal((4, 2000, 1200, 500, 1000), (b[PassiveEffect.PhysAtk], b[PassiveEffect.GpCost], b[PassiveEffect.Cooldown], b[PassiveEffect.ArmExp], b[PassiveEffect.CritDamage]));
        // #12 안 B (12-02 사용자 확정): 세검 무기 = ATK 100 × (1 + 3 × 10%) 계열 수련 3차 × (1 + 4%) 근육단련 = 135.2 · 힘 몫도 같은 배율 / 대검 무기 = 100 × 1.04
        var sword = PassiveTreeRules.Apply(new PlayerStats { Atk = 100, StrAtk = 40, CritMul = 1.5f, FamilyId = 1 }, b);
        Assert.Equal(135.2f, sword.Atk, 3);
        Assert.Equal(54.08f, sword.StrAtk, 3);
        Assert.Equal(1.6f, sword.CritMul, 3);   // 치명적 손상 1 = +0.1 (상한 뒤 더함)
        Assert.Equal(104f, PassiveTreeRules.Apply(new PlayerStats { Atk = 100, FamilyId = 3 }, b).Atk, 3);
        // 차크라 활성화 5 = 요력공격 +20%
        var yo = PassiveTreeRules.Apply(new PlayerStats { Atk = 100, MagAtk = 200 }, PassiveTreeRules.Bonus(D, L((1000001, 5))));
        Assert.Equal(100f, yo.Atk, 3);
        Assert.Equal(240f, yo.MagAtk, 3);
        // GP 20% 감소 · 쿨타임 12% · 요괴병기 경험치 5%
        Assert.Equal((24, 0), (PassiveTreeRules.MpCost(30, b), PassiveTreeRules.MpCost(0, b)));
        Assert.Equal(8.8f, PassiveTreeRules.Cooldown(10f, b), 3);
        Assert.Equal(105, PassiveTreeRules.WeaponExp(100, b));
        Assert.Same(PassiveBonus.Empty, PassiveTreeRules.Bonus(D, L()));
        Assert.Equal(30, PassiveTreeRules.MpCost(30, PassiveBonus.Empty));
    }

    sealed class FixedRandom : Random
    {
        readonly double _v;
        public FixedRandom(double v) => _v = v;
        public override double NextDouble() => _v;
    }

    [Fact]
    public void Gp_absorb_uses_original_value_chance()
    {
        var b = PassiveTreeRules.Bonus(D, L((1000018, 2)));   // 요력흡수 Lv2 = 500 (5%) · GP 1
        Assert.Equal(1, PassiveTreeRules.GpAbsorb(b, new FixedRandom(0.049)));
        Assert.Equal(0, PassiveTreeRules.GpAbsorb(b, new FixedRandom(0.05)));
        Assert.Equal(0, PassiveTreeRules.GpAbsorb(PassiveBonus.Empty, new FixedRandom(0)));
    }

    [Fact]
    public void Saved_ids_roundtrip_and_reset_strips_mastery_skills()
    {
        var lv = L((1000002, 3), (1000011, 1));
        Assert.Equal(new[] { 800020003, 801170001 }, PassiveTreeRules.CurrentMapIds(D, lv));
        Assert.Equal(new[] { 800020001, 800020002, 800020003, 801170001 }, PassiveTreeRules.MapIdsUpTo(D, lv).OrderBy(x => x));
        Assert.Equal(lv, PassiveTreeRules.LevelsFromSkills(D, new[] { 3001, 800020003, 801170001 }));
        Assert.Equal(lv, PassiveTreeRules.LevelsFromSkills(D, PassiveTreeRules.MapIdsUpTo(D, lv).Append(3001)));
        // 로렐라이 칸 1: 탄검음 3Lv(소드마스터 필요) → 2Lv, 2Lv 만 있으면 그대로(null)
        Assert.Equal(new[] { 110030109, 0, 0, 0, 0, 0, 0, 0 }, PassiveTreeRules.StripMastery(D, 10001, new[] { 110030209, 0, 0, 0, 0, 0, 0, 0 }));
        Assert.Null(PassiveTreeRules.StripMastery(D, 10001, new[] { 110030109, 0, 0, 0, 0, 0, 0, 0 }));
        Assert.Null(PassiveTreeRules.StripMastery(D, 10001, Array.Empty<int>()));
    }
}
