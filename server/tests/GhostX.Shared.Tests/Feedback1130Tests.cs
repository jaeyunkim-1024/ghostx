using GhostX.Shared.Data;
using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

/// <summary>2026-11-30 피드백 9 후속 · 12 — 시티맵 지역 열림(대표 레벨 − 5) · 요괴병기 스킬 데미지 배율</summary>
public class Feedback1130Tests
{
    static string DataDir()
    {
        var env = Environment.GetEnvironmentVariable("Data__Dir");
        if (!string.IsNullOrEmpty(env) && File.Exists(Path.Combine(env, "player.csv"))) return env;
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null)
        {
            var p = Path.Combine(d.FullName, "data");
            if (File.Exists(Path.Combine(p, "player.csv"))) return p;
            d = d.Parent;
        }
        throw new DirectoryNotFoundException("리포 data/ 폴더를 찾지 못함");
    }

    static CityZones.Field F(string name)
    {
        foreach (var f in CityZones.SeoulFields) if (f.Name == name) return f;
        throw new InvalidOperationException(name);
    }

    [Fact]
    public void City_regions_open_by_level()
    {
        var d = GameData.LoadFromDirectory(DataDir());
        Assert.Equal(4, CityZones.RegionLevel(d, F("지하수로")));
        Assert.Equal(12, CityZones.RegionLevel(d, F("강남역")));
        Assert.True(CityZones.RegionOpen(d, F("쇼핑타운"), 1));
        Assert.True(CityZones.RegionOpen(d, F("지하수로"), 1));
        Assert.True(CityZones.RegionOpen(d, F("시민의 숲"), 1));
        Assert.False(CityZones.RegionOpen(d, F("강남역"), 6));
        Assert.True(CityZones.RegionOpen(d, F("강남역"), 7));     // 대표 12 − 5
        Assert.False(CityZones.RegionOpen(d, F("마천루 거리"), 20));
        Assert.True(CityZones.RegionOpen(d, F("수련의 방"), 1));    // 지역 맵 없음 = 늘 열림
        Assert.True(CityZones.RegionOpen(d, F("비행장"), 1));       // 맵이 아닌 단추는 이 규칙 밖
    }

    [Fact]
    public void Missions_open_by_limit_quest_and_level()
    {
        var d = GameData.LoadFromDirectory(DataDir());
        var m1 = d.Missions[1]; var m2 = d.Missions[2]; var maze = d.Missions[1001];
        Assert.True(MissionRules.Open(m1, 1, _ => false));                       // 미션 1 = 선행 없음 · Lv 1
        Assert.False(MissionRules.Open(m2, 9, _ => false));                      // 선행 퀘스트 22 안 함
        Assert.False(MissionRules.Open(m2, 4, q => q == m2.LimitQuest));         // 레벨 부족 (Lv 5)
        Assert.True(MissionRules.Open(m2, 5, q => q == m2.LimitQuest));
        Assert.False(MissionRules.Open(maze, 9, q => q == maze.LimitQuest));     // 악마의 발톱 Lv 10
    }

    [Fact]
    public void Sell_price_is_half_and_soma_seed_stack()
    {
        var d = GameData.LoadFromDirectory(DataDir());
        var food = d.Items[100010008];   // 해물 라면 — 원작 상점가 1200
        Assert.Equal(food.Price / 2, ShopRules.SellPrice(food));
        Assert.Equal(0, ShopRules.SellPrice(d.Items[10001]));   // 요괴병기는 못 팖
        Assert.True(d.Items[190000001].Stack > 1);               // 소마의 진 Lv1 — 피드백 14 겹침
        Assert.True(d.Items[160000001].Stack > 1);               // GX-seed 비류
    }

    [Fact]
    public void Weapon_skills_get_damage_mul_but_basic_does_not()
    {
        var d = GameData.LoadFromDirectory(DataDir());
        Assert.Equal(3.0, SkillAfterRules.DamageMul(d.Tuning, 110030009), 3);   // 탄검음 — tuning skill.dmg_pct 300
        Assert.Equal(1.0, SkillAfterRules.DamageMul(d.Tuning, 3001), 3);        // 기본 공격
        Assert.Equal(1.0, SkillAfterRules.DamageMul(d.Tuning, 3004), 3);        // 대쉬 공격
    }
}
