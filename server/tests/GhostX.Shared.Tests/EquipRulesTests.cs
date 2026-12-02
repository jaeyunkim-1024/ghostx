using GhostX.Shared.Data;
using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

/// <summary>장비 10칸 · 옵션 · 세트 · 칭호 · 스탯 포인트 (01.Rebuild/03.원작_동작_분석/28-장비_능력치_평판_도감.md)</summary>
public class EquipRulesTests
{
    static readonly Lazy<GameData> s_data = new(() =>
    {
        var d = TestRepo.Root();
        if (d == null) throw new DirectoryNotFoundException("리포 data/ 폴더를 찾지 못함");
        return GameData.LoadAndValidate(n => { var p = Path.Combine(d.FullName, "data", n); return File.Exists(p) ? File.ReadAllText(p) : null; });
    });
    static GameData D => s_data.Value;

    [Fact]
    public void Slots_follow_original_kind_table()
    {
        // 원작 칸 + 10 (exe 0x4a1cce): 반지(6) → 반지A·B, 목걸이(7) → 18, 율패(9) → 17, 의상 분류 1~5 → 11~15, 소마(19·20) = 장착 아님
        Assert.Equal(new[] { EquipRules.SlotRingA, EquipRules.SlotRingB }, EquipRules.SlotsFor(D.Items[60110102]));
        Assert.Equal(new[] { EquipRules.SlotNecklace }, EquipRules.SlotsFor(D.Items[70110102]));
        Assert.Equal(new[] { EquipRules.SlotYulpae }, EquipRules.SlotsFor(D.Items[90010001]));
        Assert.Equal(new[] { EquipRules.SlotJacket }, EquipRules.SlotsFor(D.Items[20023001]));
        Assert.Empty(EquipRules.SlotsFor(D.Items[190120004]));
        // 리메이크 전용 방어구 → 상의, 장신구 → 악세서리 (원작 분류가 없는 칸)
        Assert.Equal(new[] { 12 }, EquipRules.SlotsFor(D.Items[2201]));
        Assert.Equal(new[] { 16 }, EquipRules.SlotsFor(D.Items[2301]));
        Assert.Empty(EquipRules.SlotsFor(D.Items[100010001]));   // 소비 = 원작 삼각김밥 (QA-43 — 예전 리메이크 물약 2001)
        Assert.Equal((12, 16), (BagPlanner.EquipArmor, BagPlanner.EquipAccessory));
    }

    [Fact]
    public void Wear_checks_level_and_gender()
    {
        var top = D.Items[20023001];   // 옐로우 탑: 레벨 12 · 여자(2)
        Assert.Equal(EquipCode.LowLevel, EquipRules.CanWear(top, 11, 1));
        Assert.Equal(EquipCode.WrongGender, EquipRules.CanWear(top, 12, 0));
        Assert.Equal(EquipCode.Ok, EquipRules.CanWear(top, 12, 1));
        Assert.Equal(EquipCode.NotEquipment, EquipRules.CanWear(D.Items[100010001], 60, 0));
        // 반지: A 비면 A → B → 둘 다 차면 A, 칸을 지정하면 그 칸
        var ring = D.Items[60110102];
        Assert.Equal(19, EquipRules.PickSlot(ring, 0, _ => false));
        Assert.Equal(20, EquipRules.PickSlot(ring, 0, s => s == 19));
        Assert.Equal(19, EquipRules.PickSlot(ring, 0, _ => true));
        Assert.Equal(20, EquipRules.PickSlot(ring, 20, _ => false));
    }

    [Fact]
    public void Bonus_sums_fixed_options_set_and_title()
    {
        // 광기의 눈동자 반지 fixattr "3 2 1 9 9 7 140" = 기 +1 · 물공 +9 · HP +140, attr 셋째 물방 27
        var b = EquipRules.Sum(D, new[] { 60110102 }, 0);
        Assert.Equal((1, 9, 140, 27), (b[EquipOpt.Spr], b[EquipOpt.PhysAtk], b[EquipOpt.Hp], b.BasePhysDef));
        // 세트 1 하수도의 보물 (지저분한 반지 60110101 + 지저분한 목걸이 70110102): 2개 → 인 +1. 고정 옵션 물공 5 + 5, 목걸이 요방 80
        var s1 = EquipRules.Sum(D, new[] { 60110101 }, 0);
        Assert.Equal(0, s1[EquipOpt.Pat]);
        var s2 = EquipRules.Sum(D, new[] { 60110101, 70110102 }, 0);
        Assert.Equal((1, 10, 19, 80), (s2[EquipOpt.Pat], s2[EquipOpt.PhysAtk], s2.BasePhysDef, s2.BaseMagDef));
        // 칭호 40001 초보 요괴병기 헌터 = 요공 13 · 물공 1 · 물방 1
        var t = EquipRules.Sum(D, Array.Empty<int>(), 40001);
        Assert.Equal((13, 1, 1), (t[EquipOpt.MagAtk], t[EquipOpt.PhysAtk], t[EquipOpt.PhysDef]));
        // 결합된 소마 (훈련 소마 진 190120004: attr "10 0 108 217" = 물방 108 · 요방 217, 고정 옵션 물공 8 · HP 120) + 노란 옵션 줄
        var so = EquipRules.Sum(D, new[] { 190120004 }, 0, new[] { new EquipOptValue(9, 5), new EquipOptValue(4, 2) });
        Assert.Equal((108, 217, 13, 120, 2), (so.BasePhysDef, so.BaseMagDef, so[EquipOpt.PhysAtk], so[EquipOpt.Hp], so[EquipOpt.Dex]));
        // 피드백 16: 칸 줄이 있는 고유 장비(미션 보상 정예 요원의 반지 60110336 "3 9 38 7 300" = fixattr 9:38;7:300)는 칸 줄만 — 고정 옵션을 두 번 더하지 않음
        var row = new[] { new EquipOptValue(9, 38), new EquipOptValue(7, 300) };
        var once = EquipRules.Sum(D, new[] { 60110336 }, 0, row, new[] { 60110336 });
        Assert.Equal((38, 300), (once[EquipOpt.PhysAtk], once[EquipOpt.Hp]));
        var two = EquipRules.Sum(D, new[] { 60110336, 60110336 }, 0, row, new[] { 60110336 });   // 같은 반지 둘 중 하나만 칸 줄 → 다른 하나는 고정 옵션 (칸 줄 = fixattr 라 줄 없는 둘과 같음)
        var plain = EquipRules.Sum(D, new[] { 60110336, 60110336 }, 0);
        Assert.Equal((plain[EquipOpt.PhysAtk], plain[EquipOpt.Hp]), (two[EquipOpt.PhysAtk], two[EquipOpt.Hp]));
        // 세트 952 수제자 = 소마만으로 된 세트 (190120004 · 200120004 · 200120005) → 소마도 세트 개수에 들어감
        var sm = EquipRules.Sum(D, new[] { 190120004, 200120004 }, 0);
        Assert.Equal(2, sm.SetCounts[952]);
        // 세트 누적: 사랑의 거래 953 = 2개 속 4 · HP 400, 3개 물공 30 … (필요 개수 이하 모두)
        Assert.Contains(D.Sets[953].Bonus, x => x.Need == 2 && x.Kind == 7 && x.Value == 400);
    }

    [Fact]
    public void Stat_points_and_migration_keep_old_attack()
    {
        var c = D.CharStats;
        // 사용자 확정 2026-12-02 (원작): 첫 생성 = 다섯 스탯 10 + 포인트 5, 레벨업마다 +2 → 총 5 + 2 × (L − 1)
        Assert.Equal((10, 5, 2), (c.StartStat, c.StartPoints, c.PointsPerLevel));
        short[] fresh = { 10, 10, 10, 10, 10 };
        Assert.Equal(5, EquipRules.PointsLeft(c, 1, fresh));
        Assert.Equal(7, EquipRules.PointsLeft(c, 2, fresh));           // 레벨업 +2
        Assert.Equal(5 + 2 * 58, EquipRules.PointsLeft(c, 59, fresh)); // Lv59 = 121
        // 스탯을 찍기 전 공격력 = 기본 10 (atk_per_lv 0), 힘 24 를 찍으면 10 + str_atk × 24 (12-02 A안 str_atk 10 → 250, 그중 힘 몫 240)
        Assert.Equal(10f, StatCalc.Compute(D, 25, Array.Empty<int>(), 1, new CharStatInput { Stats = fresh }).Atk, 3);
        short[] st = { 34, 10, 10, 10, 10 };
        Assert.Equal(5 + 2 * 24 - 24, EquipRules.PointsLeft(c, 25, st));
        var s = StatCalc.Compute(D, 25, Array.Empty<int>(), 1, new CharStatInput { Stats = st });
        Assert.Equal(10f + 24 * c.StrAtk, s.Atk, 3);
        Assert.Equal(24 * c.StrAtk, s.StrAtk, 3);
        Assert.Equal(new[] { 34, 10, 10, 10, 10 }, s.Stat);
        Assert.Equal(0f, s.DefRate);
        // 초기화 = 다섯 스탯 10 → 총 포인트 그대로 돌아옴
        Assert.Equal(EquipRules.PointsTotal(c, 25), EquipRules.PointsLeft(c, 25, fresh));
        // 체 · 속 · 인
        var s2 = StatCalc.Compute(D, 1, Array.Empty<int>(), 1, new CharStatInput { Stats = new short[] { 10, 10, 20, 20, 20 } });
        Assert.Equal((int)Math.Round(D.Player.Hp(1) + 10 * c.VitHp), s2.MaxHp);
        Assert.Equal(D.Player.CritRate + 10 * c.DexCrit, s2.CritRate, 4);
        Assert.Equal(10 * c.PatRate, s2.DefRate, 4);
        // 방어율 상한
        var s3 = StatCalc.Compute(D, 1, Array.Empty<int>(), 1, new CharStatInput { Stats = new short[] { 10, 10, 10, 10, 30000 } });
        Assert.Equal(c.DefRateMax, s3.DefRate, 4);
    }

    [Fact]
    public void Stat_up_and_reset_rules()
    {
        var c = D.CharStats;
        short[] fresh = { 10, 10, 10, 10, 10 };
        Assert.Equal(EquipCode.Ok, EquipRules.CheckStatUp(c, 1, fresh, 0));   // 첫 생성 포인트 5
        Assert.Equal(EquipCode.NoPoints, EquipRules.CheckStatUp(c, 1, new short[] { 15, 10, 10, 10, 10 }, 0));
        Assert.Equal(EquipCode.Ok, EquipRules.CheckStatUp(c, 2, fresh, 4));
        Assert.Equal(EquipCode.BadStat, EquipRules.CheckStatUp(c, 2, fresh, 5));
        // 초기화: 이미 모두 10 → s_00799, 횟수 0 → 막힘
        Assert.Equal(EquipCode.AlreadyReset, EquipRules.CheckReset(c, fresh, 3));
        short[] used = { 11, 10, 10, 10, 10 };
        Assert.Equal(EquipCode.NoResetCount, EquipRules.CheckReset(c, used, 0));
        Assert.Equal(EquipCode.Ok, EquipRules.CheckReset(c, used, 1));

        // 사용자 결정 S2: 처음 1회 + 10레벨마다 1회 (Lv10 · 20 … 에 +1), 남은 = 받은 + 추가 − 쓴
        Assert.Equal((1, 1), (c.ResetFirst, EquipRules.ResetsGranted(c, 1)));
        Assert.Equal(1, EquipRules.ResetsGranted(c, 9));
        Assert.Equal(2, EquipRules.ResetsGranted(c, 10));
        Assert.Equal(6, EquipRules.ResetsGranted(c, 59));
        Assert.Equal(1, EquipRules.ResetsLeft(c, 10, 0, 1));
        Assert.Equal(0, EquipRules.ResetsLeft(c, 1, 0, 3));
        var every0 = c.Clone();
        Assert.True(every0.TrySet("reset_every_levels", 0));
        Assert.Equal(1, EquipRules.ResetsGranted(every0, 59));
    }

    [Fact]
    public void Char_stats_live_override_keys_and_ranges()
    {
        // 사용자 결정 S1: char_stats.csv 값 전부를 운영값 stat.{열} 로 — 열 이름 = Spec 키, csv 값은 모두 범위 안 (검증기)
        var c = D.CharStats.Clone();
        Assert.Equal(19, CharStatsDef.Spec.Length);   // + PTREE passive_reset_first · passive_reset_every_levels (2026-11-29) + #12 str_skill_pct · dex_critmul · crit_mul_max (12-02)
        Assert.True(c.TrySet("str_atk", 5));
        Assert.Equal(5f, c.StrAtk);
        Assert.True(c.TrySet("crit_mul_max", 2.5));
        Assert.False(c.TrySet("crit_mul_max", 0.5));      // 하한 1
        Assert.True(c.TrySet("reset_every_levels", 5));
        Assert.Equal(3, EquipRules.ResetsGranted(c, 10));   // 1 + ⌊10 ÷ 5⌋
        Assert.False(c.TrySet("def_rate_max", 0.99));      // 상한 0.95
        Assert.False(c.TrySet("points_per_level", 2.5));   // 정수 키
        Assert.False(c.TrySet("nope", 1));
        Assert.Equal(10f, D.CharStats.StrAtk);             // 원본은 그대로 (Clone) — 12-02 A안 10 (#12 4 × 2.5)
        foreach (var s in CharStatsDef.Spec) Assert.False(double.IsNaN(D.CharStats.Get(s.Key)), s.Key);
    }

    [Fact]
    public void Seed_display_name_is_weapon_name_then_serial()
    {
        // 사용자 결정 2026-11-30: "비류(GX-101W)" — 요괴병기 이름 먼저, 괄호에 원작 시드 번호, "GX-seed :" 없음
        Assert.Equal("비류(GX-101W)", GameData.SeedDisplayName("GX-seed : GX-101W 비류(飛流)", "비류"));
        Assert.Equal("파군성(GX-310W)", GameData.SeedDisplayName("GX-seed : GX-310W 파군성(破軍星)", null));
        Assert.Equal("북극곰", GameData.SeedDisplayName("GX-seed : 북극곰", null));
        Assert.Equal("비류(GX-101W)", D.Items[160000001].Name);
        Assert.DoesNotContain(D.Items.Values, i => i.Type == ItemType.Seed && i.Name.StartsWith("GX-seed", System.StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Showcase_seed_names_match_game()
    {
        // 런처 전시(tools/site/gen_showcase.py seed_display_name)가 게임(SeedDisplayName)과 같은 이름을 쓰는지 — 어긋나면 생성기 다시 돌리기
        var path = System.IO.Path.Combine(TestRepo.Root()!.FullName, "launcher", "GhostX.Launcher", "Showcase", "showcase.json");
        using var doc = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(path));
        int checkedSeeds = 0;
        var bad = new List<string>();
        void Walk(System.Text.Json.JsonElement e)
        {
            if (e.ValueKind == System.Text.Json.JsonValueKind.Array) { foreach (var x in e.EnumerateArray()) Walk(x); return; }
            if (e.ValueKind != System.Text.Json.JsonValueKind.Object) return;
            if (e.TryGetProperty("id", out var id) && id.ValueKind == System.Text.Json.JsonValueKind.Number && id.TryGetInt32(out var iid)
                && e.TryGetProperty("name", out var nm) && nm.ValueKind == System.Text.Json.JsonValueKind.String
                && D.Items.TryGetValue(iid, out var it) && it.Type == ItemType.Seed)
            {
                checkedSeeds++;
                if (nm.GetString() != it.Name) bad.Add($"{iid}: 전시 '{nm.GetString()}' ≠ 게임 '{it.Name}'");
            }
            foreach (var p in e.EnumerateObject()) Walk(p.Value);
        }
        Walk(doc.RootElement);
        Assert.True(checkedSeeds > 0, "showcase.json 에 시드가 없음");
        Assert.True(bad.Count == 0, "python -I -X utf8 tools/site/gen_showcase.py 다시 돌리기:\n" + string.Join("\n", bad.Take(10)));
    }

    [Fact]
    public void Titles_loaded_from_original_reputation()
    {
        // 한국판 list_reputation 64 + 예외 GM 칭호 50216 (운영자 지급 전용, 2026-11-30) = 1차 65 — 도감 조건 10종 (40001~40010)
        Assert.Equal(65, D.Titles.Values.Count(t => t.Phase == 1));
        // 사용자 결정 S4: 중국판 전용 칭호 전부 제거 (옵션 종류 15 · 16 도 같이 사라짐), 중국판 미션 퍼펙트는 칭호 없음
        Assert.Equal(65, D.Titles.Count);
        Assert.True(D.Titles.TryGetValue(50216, out var gm) && gm.Name == "GM" && gm.Cond == "etc");
        Assert.DoesNotContain(D.Titles.Values, t => t.Ability.Any(o => o.Kind == 15 || o.Kind == 16));
        Assert.All(D.Missions.Values.Where(m => m.Phase == 2 && m.RewardTitle.Length > 0), m => Assert.True(GameData.MissionTitleExcluded(m)));
        Assert.All(D.Missions.Values.Where(m => m.Phase == 1 && m.RewardTitle.Trim().Length > 0), m => Assert.Contains(D.Titles.Values, t => t.Name == m.RewardTitle.Trim()));
        var dogam = D.Titles.Values.Where(t => t.Cond == "dogam" && t.Phase == 1).OrderBy(t => t.Id).ToList();
        Assert.Equal(10, dogam.Count);
        Assert.Equal((5, 5), (dogam[0].CondLevel, dogam[0].CondCount));
        Assert.Contains(D.Titles.Values, t => t.Cond == "mission" && t.Ref == 5 && t.Phase == 1);
    }
}
