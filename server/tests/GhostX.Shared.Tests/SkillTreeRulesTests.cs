using GhostX.Shared.Data;
using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

/// <summary>요괴병기 스킬 트리 규칙 + 원작 값 (01.Rebuild/03.원작_동작_분석/21-요괴병기_스킬트리.md)</summary>
public class SkillTreeRulesTests
{
    static GameData Repo()
    {
        var d = TestRepo.Root();
        if (d == null) throw new DirectoryNotFoundException("리포 data/ 폴더를 찾지 못함");
        return GameData.LoadAndValidate(n => { var p = Path.Combine(d.FullName, "data", n); return File.Exists(p) ? File.ReadAllText(p) : null; });
    }

    static readonly Func<int, bool> NoMastery = _ => false;

    [Fact]
    public void Original_tree_values_for_lorelei_and_biryu()
    {
        var d = Repo();
        // 원작 petskillslot 10001 로렐라이: 칸 1~4 = 8100401·8100601·8100701·8100801, 칸 5~8 트리 없음
        Assert.Equal(new[] { 8100401, 8100601, 8100701, 8100801 }, Enumerable.Range(0, 4).Select(i => d.WeaponSkillTrees[10001][i]!.TreeId));
        Assert.Null(d.WeaponSkillTrees[10001][4]);
        // 원작 petskilltree 8100101 (비천검류): 1Lv REQLEV 2·1점 → 2Lv 13·1점 → 3Lv 20·2점 + 소드마스터(801170001)
        var t = d.SkillTrees[8100101];
        Assert.Equal((110030004, 0, 2, 1, 0), (t[0].SkillId, t[0].ReqSkill, t[0].ReqLevel, t[0].Cost, t[0].ReqPassive));
        Assert.Equal((110030104, 110030004, 13, 1, 0), (t[1].SkillId, t[1].ReqSkill, t[1].ReqLevel, t[1].Cost, t[1].ReqPassive));
        Assert.Equal((110030204, 110030104, 20, 2, 801170001), (t[2].SkillId, t[2].ReqSkill, t[2].ReqLevel, t[2].Cost, t[2].ReqPassive));
        // 2Lv·3Lv = 별도 스킬 (master/skill.csv 한국판 value): 비천검류 damagemulti 13 → 16 → 21, 동작은 1Lv 와 같음
        Assert.Equal((1.3f, 1.6f, 2.1f), (d.Skills[110030004].Coef, d.Skills[110030104].Coef, d.Skills[110030204].Coef));
        Assert.Equal(d.Skills[110030004].Anim, d.Skills[110030204].Anim);
        Assert.Equal(d.Skills[110030004].Fx, d.Skills[110030104].Fx);
        // 선풍연격 1 → 2Lv 27 → 3Lv 36 (20 문서), 염화는 초열을 배운 뒤
        Assert.Contains(d.SkillTrees.Values.SelectMany(x => x), n => n.SkillId == 910012002 && n.ReqLevel == 27);
        Assert.Contains(d.SkillTrees.Values.SelectMany(x => x), n => n.SkillId == 960026001 && n.ReqSkill == 980000002);
    }

    [Fact]
    public void Points_are_level_div_4_and_default_skill_is_free()
    {
        var d = Repo();
        Assert.Equal((0, 0, 1, 2, 14), (SkillTreeRules.PointsTotal(1), SkillTreeRules.PointsTotal(3), SkillTreeRules.PointsTotal(4), SkillTreeRules.PointsTotal(8), SkillTreeRules.PointsTotal(59)));
        // 기본 스킬만 = 쓴 포인트 0
        Assert.Equal(0, SkillTreeRules.Spent(d, 10001, null));
        Assert.Equal(new[] { 110030009, 110030002, 110030011, 110030010, 0, 0, 0, 0 }, SkillTreeRules.Effective(d, 10001, null));
        // 탄검음 2Lv(1점) + 3Lv(2점) = 3점
        var learned = new[] { 110030209, 0, 0, 0, 0, 0, 0, 0 };
        Assert.Equal(3, SkillTreeRules.Spent(d, 10001, learned));
        Assert.Equal(4, SkillTreeRules.Remaining(d, 10001, 28, learned));
    }

    [Fact]
    public void Learn_checks_follow_original_result_codes()
    {
        var d = Repo();
        int[]? none = null;
        // 기본 스킬(1번 칸)은 이미 있음 → −24
        Assert.Equal(SkillTreeResult.AlreadyHave, SkillTreeRules.Check(d, 10001, 15, none, 0, 110030009, NoMastery, out _));
        // 2Lv: 레벨 15 필요 (−16), 포인트 1 필요 (Lv14 = 3점이라 레벨만 막힘)
        Assert.Equal(SkillTreeResult.LowLevel, SkillTreeRules.Check(d, 10001, 14, none, 0, 110030109, NoMastery, out _));
        Assert.Equal(SkillTreeResult.Ok, SkillTreeRules.Check(d, 10001, 15, none, 0, 110030109, NoMastery, out var n2));
        Assert.Equal(1, n2!.Cost);
        // 3Lv 를 2Lv 없이 → −26 (업그레이드 불가)
        Assert.Equal(SkillTreeResult.CannotUpgrade, SkillTreeRules.Check(d, 10001, 40, none, 0, 110030209, NoMastery, out _));
        // 3Lv: 소드마스터 없으면 −27, 있으면 됨
        var l2 = SkillTreeRules.Learn(none, 0, 110030109);
        Assert.Equal(SkillTreeResult.NoMastery, SkillTreeRules.Check(d, 10001, 40, l2, 0, 110030209, NoMastery, out _));
        Assert.Equal(SkillTreeResult.Ok, SkillTreeRules.Check(d, 10001, 40, l2, 0, 110030209, id => id == 801170001, out _));
        // 포인트 부족 −25: Lv16 = 4점, 2Lv 네 칸에 4점 쓰고 하나 더
        var four = new[] { 110030109, 110030102, 110030111, 0, 0, 0, 0, 0 };
        Assert.Equal(3, SkillTreeRules.Spent(d, 10001, four));
        Assert.Equal(SkillTreeResult.Ok, SkillTreeRules.Check(d, 10001, 16, four, 3, 110030110, NoMastery, out _));
        var full = SkillTreeRules.Learn(four, 3, 110030110);
        Assert.Equal(0, SkillTreeRules.Remaining(d, 10001, 16, full));
        // 다른 칸 트리의 스킬 −21, 트리 없는 칸 −22, 이미 지나온 1Lv −24
        Assert.Equal(SkillTreeResult.BadSkill, SkillTreeRules.Check(d, 10001, 40, none, 0, 110030102, NoMastery, out _));
        Assert.Equal(SkillTreeResult.NoTree, SkillTreeRules.Check(d, 10001, 40, none, 5, 110030102, NoMastery, out _));
        Assert.Equal(SkillTreeResult.AlreadyHave, SkillTreeRules.Check(d, 10001, 40, l2, 0, 110030009, NoMastery, out _));
        // 2Lv 를 배우면 칸 스킬이 바뀜 (1Lv 는 더 없음)
        Assert.Equal(110030109, SkillTreeRules.Effective(d, 10001, l2)[0]);
    }

    [Fact]
    public void Branch_is_exclusive_and_evolve_carries_skills_in_same_slot_tree()
    {
        var d = Repo();
        // 옥토퍼스 10005 칸 1 = 8100402: 탄검음 1→2→3 과 단천검(선행 탄검음1Lv) 갈래
        var a = SkillTreeRules.Learn(null, 0, 110030014);
        Assert.Equal(SkillTreeResult.Ok, SkillTreeRules.Check(d, 10005, 10, null, 0, 110030014, NoMastery, out _));
        Assert.Equal(SkillTreeResult.CannotUpgrade, SkillTreeRules.Check(d, 10005, 20, a, 0, 110030109, NoMastery, out _));
        // 로렐라이 → 옥토퍼스 진화: 칸 1 탄검음2Lv 는 새 트리에도 있어 그대로
        var carried = SkillTreeRules.CarryOver(d, 10005, new[] { 110030109, 0, 0, 0, 0, 0, 0, 0 }, out var dropped);
        Assert.Equal(110030109, carried![0]);
        Assert.Empty(dropped);
    }

    [Fact]
    public void Encode_decode_and_layout()
    {
        Assert.Null(SkillTreeRules.Encode(new int[8]));
        Assert.Equal("110030104 0 0 0 0 0 0 0", SkillTreeRules.Encode(new[] { 110030104, 0, 0, 0, 0, 0, 0, 0 }));
        Assert.Equal(110030104, SkillTreeRules.Decode("110030104 0 0 0 0 0 0 0", out var e1)[0]);
        Assert.Null(e1);
        Assert.Empty(SkillTreeRules.Decode(null, out _));
        SkillTreeRules.Decode("1 2", out var e2);
        Assert.NotNull(e2);

        var d = Repo();
        // 원작 배치 (exe 0x6adb20): 1→2→3 사슬 = 3, 1→2→3 + 1→4→5 = 6
        Assert.Equal(3, SkillTreeRules.LayoutCode(d.SkillTrees[8100101]));
        Assert.Equal(6, SkillTreeRules.LayoutCode(d.SkillTrees[8100402]));
        Assert.Equal((41, 7), SkillTreeRules.NodePos(3, 1));
        Assert.Equal((78, 160), SkillTreeRules.NodePos(6, 5));
        // 모든 트리가 원작 배치 표에 들어감
        foreach (var t in d.SkillTrees.Values)
        {
            int code = SkillTreeRules.LayoutCode(t);
            foreach (var n in t) Assert.True(SkillTreeRules.NodePos(code, n.Node) != null, $"트리 {t[0].TreeId} 칸 {n.Node} 배치 {code}");
        }
    }
}
