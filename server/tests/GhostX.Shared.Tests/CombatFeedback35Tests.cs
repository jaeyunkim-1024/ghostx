using GhostX.Shared.Data;
using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

/// <summary>
/// 피드백 #35 (2026-12-01): 기본 공격 몸 겹침 · 요괴병기 스킬 범위 안 전부 (원작 스킬 패킷 0xc1f 에 대상 목록 없음 — 38-기본공격_타격범위.md §5).
/// 계열 5종 요괴병기 스킬 전부 × 모인 몬스터 · 도는 스킬 둘레 원. 남녀는 판정에 성별이 없어 같음(원작 패킷에도 성별 없음).
/// </summary>
public class CombatFeedback35Tests
{
    static GameData Data() => GameData.LoadFromDirectory(Path.Combine(TestRepo.Root()!.FullName, "data"));

    /// <summary>앞(+Z)으로 몰린 몬스터 6마리 — 1.2~1.8m, 좌우 ±35° 안</summary>
    static readonly List<(float X, float Z)> FrontPack = new()
    {
        (0f, 1.2f), (0.5f, 1.4f), (-0.5f, 1.4f), (0f, 1.8f), (0.9f, 1.3f), (-0.9f, 1.3f),
    };

    /// <summary>캐릭터 둘레 1.5m 에 8마리 (앞 · 옆 · 뒤 모두)</summary>
    static readonly List<(float X, float Z)> Ring = Enumerable.Range(0, 8)
        .Select(i => ((float)(1.5 * Math.Sin(i * Math.PI / 4)), (float)(1.5 * Math.Cos(i * Math.PI / 4)))).ToList();

    [Fact]
    public void Tuning_has_overlap_and_unlimited_skill_targets()
    {
        var t = Data().Tuning;
        Assert.Equal(0, t.SkillMaxTargets);    // 범위 안 전부 (원작 최대 수 칸 없음)
        Assert.Equal(100, t.BasicOverlapCm);   // 몸 반지름 0.5 × 2
        Assert.Equal(1f, BasicAttackRules.Overlap(t), 3);
    }

    /// <summary>몸이 겹친 몬스터(중심이 캐릭터 옆 · 뒤 0.6m)는 앞 반원 기본 공격에도 맞음 — 예전엔 1cm 안만 봐줘서 빠짐</summary>
    [Fact]
    public void Basic_attack_hits_overlapping_monster_behind()
    {
        var t = Data().Tuning;
        var mobs = new List<(float X, float Z)> { (0f, -0.6f), (0.7f, -0.3f), (0f, -1.6f), (0f, 1.5f) };
        Assert.Equal(new[] { 0, 1, 3 }, BasicAttackRules.Pick(mobs, 0, 0, 0, 2.5f, 180f, 0, BasicAttackRules.Overlap(t)));   // 뒤 1.6m(2)만 제외
        Assert.Equal(new[] { 3 }, BasicAttackRules.Pick(mobs, 0, 0, 0, 2.5f, 180f, 0));                                    // 겹침 거리 0 = 예전 규칙
        Assert.True(BasicAttackRules.InLine(0, 0, 0, 0.2f, -0.8f, 3f, 1.5f, 1f));                                          // 직선 스킬도 몸 겹침은 맞음
    }

    /// <summary>계열 5종 × 기본 공격: 앞에 몰린 6마리 전부 (계열 사거리 1.5~2.6m + 여유)</summary>
    [Fact]
    public void Basic_attack_every_family_hits_whole_front_pack()
    {
        var d = Data();
        foreach (var f in d.Families.Values)
        {
            var hit = BasicAttackRules.Pick(FrontPack, 0, 0, 0, f.AttackRange + BasicAttackRules.RangeSlack, BasicAttackRules.ArcDeg(d.Tuning), BasicAttackRules.MaxTargets(d.Tuning), BasicAttackRules.Overlap(d.Tuning));
            Assert.True(hit.Count == FrontPack.Count, $"{f.Name} 기본 공격 {hit.Count}/{FrontPack.Count}");
        }
    }

    /// <summary>
    /// 계열 5종 요괴병기의 공격 스킬 전부(weapon_skills.csv 장착 칸 · 보통 스킬 form 0 · 데미지 있음): 앞에 몰린 6마리 전부 맞음 (최대 수 제한 없음).
    /// 예전: single = 1마리 · line 폭 1.5 = 2~3마리
    /// </summary>
    [Fact]
    public void Every_family_attack_skill_hits_whole_front_pack()
    {
        var d = Data();
        var checkedFamilies = new HashSet<int>();
        int n = 0;
        foreach (var kv in d.WeaponSkills)
        {
            int family = kv.Key / 10000;
            foreach (var id in kv.Value)
            {
                if (id == 0 || !d.Skills.TryGetValue(id, out var sk) || !sk.Usable || sk.User != SkillUser.Player || sk.Coef <= 0) continue;
                var hit = SkillAreaRules.Pick(sk, FrontPack, 0, 0, 0, d.Tuning);
                Assert.True(hit.Count == FrontPack.Count, $"요괴병기 {kv.Key} 스킬 {sk.Id} {sk.Name} ({SkillAreaRules.AreaOf(sk)}) {hit.Count}/{FrontPack.Count}");
                checkedFamilies.Add(family);
                n++;
            }
        }
        Assert.True(n > 30, $"검사한 스킬 칸 {n}");
        Assert.Superset(new HashSet<int> { 1, 2, 3, 5 }, checkedFamilies);   // 탑승(4)은 원작 스킬이 패시브 · 버프뿐 (08 문서)
    }

    /// <summary>원작 동작이 한 바퀴 이상 도는 스킬 = 둘레 원: 대검 질풍도(B_GAIL 3바퀴, E 칸) · 너클 돌개바람 · 이도 표풍류 — 등 뒤까지 8마리 전부</summary>
    [Fact]
    public void Spin_skills_hit_all_around()
    {
        var d = Data();
        foreach (var id in new[] { 310050005, 510030016, 210030012, 310050001, 510050013 })
        {
            var sk = d.Skills[id];
            Assert.Equal(SkillArea.Circle, SkillAreaRules.AreaOf(sk));
            Assert.Equal(Ring.Count, SkillAreaRules.Pick(sk, Ring, 0, 0, 0, d.Tuning).Count);
        }
        // 회전 없이 앞을 베는 스킬(잔월야 W_HALFMOON)은 앞 반원 — 등 뒤 1.5m 는 안 맞음
        var half = d.Skills[110030001];
        Assert.Equal(SkillArea.Fan, SkillAreaRules.AreaOf(half));
        Assert.DoesNotContain(4, SkillAreaRules.Pick(half, Ring, 0, 0, 0, d.Tuning));   // 4 = 정 뒤
        // 30002 타이거샤크 E 칸 = 질풍도
        Assert.Equal(310050005, d.WeaponSkills[30002][2]);
    }

    /// <summary>최대 수를 정하면 가까운 순으로 그만큼 (조정값 동작)</summary>
    [Fact]
    public void Skill_max_targets_caps_nearest()
    {
        var d = Data();
        var t = new TuningDef { BasicArcDeg = 180, BasicOverlapCm = 100, SkillMaxTargets = 2 };
        var hit = SkillAreaRules.Pick(d.Skills[310030015], Ring.Concat(new[] { (0.1f, 0.2f) }).ToList(), 0, 0, 0, t);   // 단마류 원
        Assert.Equal(2, hit.Count);
        Assert.Equal(8, hit[0]);   // 가장 가까운 것 먼저
    }
}
