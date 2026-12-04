using GhostX.Shared.Data;

namespace GhostX.Shared.Tests;

public class GameDataTests
{
    static string DataDir()
    {
        // --artifacts-path 로 빌드하면 bin 이 리포 밖이라 위로 올라가도 못 찾음 → 서버와 같은 Data__Dir 설정을 먼저 봄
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
        // HP·GP = 원작 HUD (영상 kFnlcPcfxOk Lv10 1535/670, Lv11 1570/690, k7JwK2qLNXw Lv12 1605·Lv13 1640 — 19 문서)
        Assert.Equal(1360, c.Hp(5));
        Assert.Equal(1535, c.Hp(10));
        Assert.Equal(1570, c.Hp(11));
        Assert.Equal(1605, c.Hp(12));
        Assert.Equal(1640, c.Hp(13));
        Assert.Equal(670, c.Mp(10));
        Assert.Equal(690, c.Mp(11));
        Assert.Equal(60, c.MaxLevel);
        Assert.Equal(10, c.Atk(10));   // atk_per_lv 0 — 공격력은 스탯 힘으로 (2026-11-28 EQUIP, char_stats.csv)
        Assert.Equal(18.5f, c.Def(10));
        Assert.Contains(c.StartItems, s => s.ItemId == 100010001 && s.Count == 10);   // 원작 삼각김밥 ×10 (QA-43 — 예전 리메이크 물약 2001)

        // 요괴병기 계열 5종 (무기 ID 첫 자리 규칙). 시작 무기는 모두 같은 로렐라이 (생성 때 계열 선택 없음)
        Assert.Equal(new[] { "세검", "이도", "대검", "탑승", "너클" }, d.Families.Values.OrderBy(f => f.Id).Select(f => f.Name));
        Assert.Equal(10001, c.StartWeapon);
        Assert.Equal(1, d.Items[c.StartWeapon].Family);
        // 기본 공격 최소 간격 = 원작 sap combo 지점 최솟값 (세검 0.20 · 이도 0.20 · 대검 0.37 · 너클 0.20(점프 2타), 탑승 ATK_0 0.7)
        Assert.Equal(new[] { 0.20f, 0.20f, 0.37f, 0.7f, 0.20f }, d.Families.Values.OrderBy(f => f.Id).Select(f => f.AttackInterval));

        // §6-4 공식 50 × L^1.8 (10 단위 반올림) × k (tuning.csv exp.k — 2026-11-28 사용자 결정 15 → 2026-11-30 피드백 19 사용자 결정 25) 을 만렙 60 까지 (Lv1~59). Lv10 까지 누적 9,740 × 25
        //   B안 (2026-12-04 적용): Lv13 부터 × (L ÷ 12) 곡선 (gen_exp.py) — Lv1~12 는 그대로
        Assert.Equal(25, d.Tuning.ExpK);
        Assert.Equal(9740 * 25, d.ExpRows.Where(r => r.Level < 10).Sum(r => r.Need));
        Assert.Equal(205274036L, d.ExpRows.Sum(r => r.Need));        // 12-04 후속: Lv50~59 × 1.7 더 (B안만 = 151,846,754)
        Assert.Equal(59, d.ExpRows.Count);
        foreach (var r in d.ExpRows)
        {
            long b = (long)(Math.Round(50 * Math.Pow(r.Level, 1.8) / 10, MidpointRounding.AwayFromZero) * 10) * 25;
            long want = r.Level <= 12 ? b
                : r.Level < 50 ? (long)Math.Round(b * r.Level / 12.0, MidpointRounding.AwayFromZero)
                : (b * r.Level * 17 + 60) / 120;   // 12-04 후속 §6: Lv50~59 × L/12 × 1.7 (정수 반올림 — gen_exp.py 와 같음)
            Assert.Equal(want, r.Need);
        }
        Assert.Equal(109500, d.ExpToNext(12));                // Lv12 까지 예전 표와 같음 (4,380 × 25)
        Assert.Equal(855208, d.ExpToNext(25));                // 16,420 × 25 × 25/12
        Assert.Equal(457917, d.ExpToNext(20));                // 미션별_적정_레벨.md §4-4 B안 Lv20
        Assert.Equal(5626833, d.ExpToNext(49));               // Lv49 까지 B안 그대로 (× L/12)
        Assert.Equal(10122083, d.ExpToNext(50));              // 12-04 후속 §6: Lv50~59 × L/12 × 1.7 (57,160 × 25 × 50/12 × 1.7)
        Assert.Equal(16089792, d.ExpToNext(59));
        Assert.Equal(-1, d.ExpToNext(60));

        // 던전 = 원작 악마의 발톱3(10010004) 배치 그대로: 미글 9 · 앨리오 4 · 드라크 6 · 모스키 1 (설계 §6-3 의 A30 B15 C6 대신, 2026-11-25)
        var spawns = d.Maps[10010004].Spawns;
        int Count(int id) => spawns.Where(s => s.MonsterId == id).Sum(s => s.Count);
        Assert.Equal(9, Count(1001));
        Assert.Equal(4, Count(1002));
        Assert.Equal(6, Count(1003));
        Assert.Equal(1, Count(1004));
        Assert.Equal(1, Count(10010065));   // 원작 미궁의 아스타로 (배치표 mobidx 2, 메인 결정 2 — C2 2026-11-29)
        // 던전 1회 경험치 ≈ 설계 §6-3 목표 1,755 (2026-11-26 FIX-5: 원작 레벨 Lv10/12 로 바꾸며 재산정, 추정값) — 아스타로 몫은 따로
        Assert.Equal(1757 * 4, spawns.Where(s => s.MonsterId != 10010065).Sum(s => s.Count * d.Monsters[s.MonsterId].Exp));   // × 몬스터 k 4 (tuning exp.mob_k — 2026-11-30 피드백 19 B 15 → 2026-12-04 B안 4)
        Assert.Equal(4, d.Tuning.MobExpK);

        // QA-43 (2026-11-30): 미궁 몬스터 1001~1004 드롭 = 원작 한국판 서버 드롭(도감, orig_id 경유) — 예전 §6-6 MVP 손 드롭표(리메이크 물약 ·
        //   요괴병기 · 시험 아이템 2201 · 2202 · 2301 · 2901)는 원작에 없는 시험 콘텐츠라 1차 실제 던전에서 뺌
        int[] testItems = { 2001, 2002, 2201, 2202, 2301, 2901 };
        foreach (var mid in new[] { 1001, 1002, 1003, 1004 })
        {
            var drops = d.Monsters[mid].Drops.SelectMany(g => g.Entries).ToList();
            Assert.NotEmpty(drops);
            Assert.DoesNotContain(drops, e => testItems.Contains(e.ItemId) || d.Items[e.ItemId].Type == ItemType.Weapon);
        }
        Assert.Equal(0.02f, d.Monsters[1003].Drops.Single(g => g.Group == 1).Chance, 3);   // 장비 11종 × 0.1818%
        Assert.Equal(0.5f, d.Monsters[1004].Drops.Single(g => g.Group == 1).Chance, 3);    // 보스 강화 6종 × 8.3333%
    }

    [Fact]
    public void Version_ignores_line_endings_and_bom_but_not_content()
    {
        var t = ReadAll();
        var lf = t.ToDictionary(k => k.Key, k => k.Value.Replace("\r\n", "\n"));
        var crlf = lf.ToDictionary(k => k.Key, k => "﻿" + k.Value.Replace("\n", "\r\n"));
        Assert.Equal(GameData.ComputeVersion(lf), GameData.ComputeVersion(crlf));

        var changed = new Dictionary<string, string>(lf) { ["items.csv"] = lf["items.csv"].Replace("100010001,삼각김밥,consumable,0,99,1200", "100010001,삼각김밥,consumable,0,99,1201") };
        Assert.NotEqual(lf["items.csv"], changed["items.csv"]);   // 바꾸기가 실제로 일어났는지 먼저 확인
        Assert.NotEqual(GameData.ComputeVersion(lf), GameData.ComputeVersion(changed));
    }

    [Fact]
    public void Broken_references_are_reported()
    {
        var d = LoadWith(t =>
        {
            // 2026-11-28 CONV: items.csv 23칸 (원작 정의 열 kind~attr + 고정 옵션 grade·opts) · drops.csv 8칸 (count_max·src) — tools/data/gen_items.py·gen_drops.py
            t["drops.csv"] += "1001,9,0.5,9999,1,1,,\n";          // 없는 아이템
            t["spawns.csv"] += "9999,10010004,4242,1,0,0,0\n";       // 없는 몬스터 (id 는 실제 표와 안 겹치게 — 미궁 방 배치로 spawns.csv 가 126 까지, MAPUI 2026-11-28)
            t["items.csv"] += "100010001,중복,consumable,0,20,1,0,0,0,0,0,0,0,0,0,0,KR,100010001,1,,,0,\n"; // 중복 id (원작 삼각김밥 번호)
            t["items.csv"] += "2161,계열없는 무기,weapon,6,1,0,0,5,0,0,0,0,0,0,0,0,RM,0,1,,,0,\n"; // 없는 계열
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
        var ex = Assert.Throws<GameDataException>(() => LoadWith(t => t["monsters.csv"] = t["monsters.csv"].Replace("1001,미궁의 미글,11,2711", "1001,미궁의 미글,11,백삼십")));   // 레벨 원작 11 (QA-43) · hp = 밸런스 값 (#12 12-02)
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
