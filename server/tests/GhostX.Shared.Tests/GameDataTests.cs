using GhostX.Shared.Data;

namespace GhostX.Shared.Tests;

public class GameDataTests
{
    static string DataDir()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null)
        {
            var p = Path.Combine(d.FullName, "data");
            if (File.Exists(Path.Combine(p, "player.csv"))) return p;
            d = d.Parent;
        }
        throw new DirectoryNotFoundException("리포 data/ 폴더를 찾지 못함");
    }

    static Dictionary<string, string> ReadAll() =>
        GameData.Files.ToDictionary(f => f, f => File.ReadAllText(Path.Combine(DataDir(), f)));

    static GameData LoadWith(Action<Dictionary<string, string>> edit)
    {
        var t = ReadAll();
        edit(t);
        return GameData.Load(n => t.TryGetValue(n, out var s) ? s : null);
    }

    [Fact]
    public void Repo_data_loads_and_validates_clean()
    {
        var d = GameData.LoadFromDirectory(DataDir());
        Assert.Empty(GameDataValidator.Validate(d));
    }

    [Fact]
    public void Values_match_design_06_section_6()
    {
        var d = GameData.LoadFromDirectory(DataDir());

        // §6-1 Lv5 / Lv10 (직업 없음 — 공통 기본 스탯)
        var c = d.Player;
        Assert.Equal(180, c.Hp(5));
        Assert.Equal(122, c.Mp(10));
        Assert.Equal(37, c.Atk(10));
        Assert.Equal(18.5f, c.Def(10));
        Assert.Contains(c.StartItems, s => s.ItemId == 2001 && s.Count == 10);

        // 요괴병기 계열 5종 (무기 ID 첫 자리 규칙), 각 계열 시작 무기 = 그 계열 T1
        Assert.Equal(new[] { "세검", "이도", "대검", "탑승", "너클" }, d.Families.Values.OrderBy(f => f.Id).Select(f => f.Name));
        foreach (var f in d.Families.Values)
        {
            var w = d.Items[f.StartWeapon];
            Assert.Equal(ItemType.Weapon, w.Type);
            Assert.Equal(f.Id, w.Family);
            Assert.Equal(5, w.Atk);
        }
        // 기본 공격 효율(atk_mul / 간격)은 탑승 외 1.25 ± 0.03
        foreach (var f in d.Families.Values.Where(f => f.Name != "탑승"))
            Assert.InRange(f.AtkMul / f.AttackInterval, 1.22f, 1.28f);

        // §6-4 누적 9,740, 공식 50 × L^1.8 (10 단위 반올림)
        Assert.Equal(9740, d.ExpRows.Sum(r => r.Need));
        foreach (var r in d.ExpRows)
            Assert.Equal((long)(Math.Round(50 * Math.Pow(r.Level, 1.8) / 10, MidpointRounding.AwayFromZero) * 10), r.Need);
        Assert.Equal(-1, d.ExpToNext(10));

        // §6-3 던전 1 배치 A30 B15 C6 보스1, 솔로 1회 약 1,755 EXP
        var spawns = d.Maps[101].Spawns;
        int Count(int id) => spawns.Where(s => s.MonsterId == id).Sum(s => s.Count);
        Assert.Equal(30, Count(1001));
        Assert.Equal(15, Count(1002));
        Assert.Equal(6, Count(1003));
        Assert.Equal(1, Count(1004));
        Assert.Equal(1755, spawns.Sum(s => s.Count * d.Monsters[s.MonsterId].Exp));

        // §6-6 정예 C 장비 그룹: T1(무기 5계열 + 방어구) 80 / T2(무기 5계열 + 방어구 + 장신구) 20, 무기 몫 = 방어구 몫
        var g2 = d.Monsters[1003].Drops.Single(g => g.Group == 2);
        Assert.Equal(0.20f, g2.Chance, 3);
        bool IsT1(int id) => id == 2201 || (d.Items[id].Type == ItemType.Weapon && id % 10 == 1);
        Assert.Equal(0.80, (double)g2.Entries.Where(e => IsT1(e.ItemId)).Sum(e => e.Weight) / g2.TotalWeight, 3);
        Assert.Equal(g2.Entries.Single(e => e.ItemId == 2201).Weight,
                     g2.Entries.Where(e => d.Items[e.ItemId].Type == ItemType.Weapon && e.ItemId % 10 == 1).Sum(e => e.Weight));

        // 보스 장비 그룹: T2 3종 균등 (무기 5계열 합 = 방어구 = 장신구)
        var bg = d.Monsters[1004].Drops.Single(g => g.Group == 2);
        int bw = bg.Entries.Where(e => d.Items[e.ItemId].Type == ItemType.Weapon).Sum(e => e.Weight);
        Assert.Equal(bw, bg.Entries.Single(e => e.ItemId == 2202).Weight);
        Assert.Equal(bw, bg.Entries.Single(e => e.ItemId == 2301).Weight);
    }

    [Fact]
    public void Version_ignores_line_endings_and_bom_but_not_content()
    {
        var t = ReadAll();
        var lf = t.ToDictionary(k => k.Key, k => k.Value.Replace("\r\n", "\n"));
        var crlf = lf.ToDictionary(k => k.Key, k => "﻿" + k.Value.Replace("\n", "\r\n"));
        Assert.Equal(GameData.ComputeVersion(lf), GameData.ComputeVersion(crlf));

        var changed = new Dictionary<string, string>(lf) { ["items.csv"] = lf["items.csv"].Replace("2001,체력 물약(소),consumable,0,99,50", "2001,체력 물약(소),consumable,0,99,51") };
        Assert.NotEqual(lf["items.csv"], changed["items.csv"]);   // 바꾸기가 실제로 일어났는지 먼저 확인
        Assert.NotEqual(GameData.ComputeVersion(lf), GameData.ComputeVersion(changed));
    }

    [Fact]
    public void Broken_references_are_reported()
    {
        var d = LoadWith(t =>
        {
            t["drops.csv"] += "1001,9,0.5,9999,1,1\n";          // 없는 아이템
            t["spawns.csv"] += "99,101,4242,1,0,0,0\n";         // 없는 몬스터
            t["items.csv"] += "2001,중복,consumable,0,99,1,0,0,0,0,0\n"; // 중복 id
            t["items.csv"] += "2161,계열없는 무기,weapon,6,1,0,0,5,0,0,0\n"; // 없는 계열
        });
        var errors = GameDataValidator.Validate(d);
        Assert.Contains(errors, e => e.Contains("9999"));
        Assert.Contains(errors, e => e.Contains("4242"));
        Assert.Contains(errors, e => e.Contains("중복"));
        Assert.Contains(errors, e => e.Contains("family 6"));
    }

    [Fact]
    public void Format_error_points_to_file_and_line()
    {
        var ex = Assert.Throws<GameDataException>(() => LoadWith(t => t["monsters.csv"] = t["monsters.csv"].Replace("1001,몬스터 A (근접 잡몹),1,60", "1001,몬스터 A (근접 잡몹),1,육십")));
        Assert.Contains("monsters.csv:", ex.Message);
        Assert.Contains("hp", ex.Message);
    }

    [Fact]
    public void Csv_quotes_and_comments()
    {
        var t = CsvTable.Parse("x.csv", "# 주석\n\nid,name\n1,\"쉼표, 있음\"\n2,\"따옴표 \"\"안\"\"\"\r\n");
        Assert.Equal(2, t.Rows.Count);
        Assert.Equal("쉼표, 있음", t.Rows[0].Str("name"));
        Assert.Equal("따옴표 \"안\"", t.Rows[1].Str("name"));
        Assert.Equal(4, t.Rows[0].Line);
    }
}
