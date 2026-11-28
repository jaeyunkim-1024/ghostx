using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Xunit;

namespace GhostX.Shared.Tests;

/// <summary>거래 칸 계획·마켓 수수료·크루 이름 (26-거래_친구_마켓_크루.md)</summary>
public class SocialRulesTests
{
    static readonly Dictionary<int, ItemDef> Defs = new()
    {
        [1] = new ItemDef { Id = 1, Name = "물약", Type = ItemType.Consumable, Stack = 99 },
        [2] = new ItemDef { Id = 2, Name = "요혼", Type = ItemType.Soul, Stack = 100 },
        [3] = new ItemDef { Id = 3, Name = "갑옷", Type = ItemType.Armor, Stack = 1 },
        [9] = new ItemDef { Id = 9, Name = "요괴병기", Type = ItemType.Weapon, Stack = 1 },
    };
    static ItemDef? Def(int id) => Defs.TryGetValue(id, out var d) ? d : null;
    static TradePlanner.Row R(long uid, int item, int slot, int count, byte enh = 0) => new() { Uid = uid, ItemId = item, Slot = slot, Count = count, Enhance = enh };
    static TradePlanner.Offer O(long uid, int count) => new() { Uid = uid, Count = count };

    [Fact]
    public void Trade_plan_removes_first_then_merges_into_existing_stack()
    {
        var a = new List<TradePlanner.Row> { R(10, 1, 0, 50), R(11, 2, 1, 30) };
        var b = new List<TradePlanner.Row> { R(20, 1, 0, 90), R(21, 3, 1, 1, enh: 5) };
        var plan = TradePlanner.Make(a, new[] { O(10, 20), O(11, 30) }, b, new[] { O(21, 1) }, Def);
        Assert.Equal(0, plan.Fail);
        Assert.Contains(plan.A.Removals, r => r.Uid == 10 && r.NewCount == 30 && r.Removed == 20);
        Assert.Contains(plan.A.Removals, r => r.Uid == 11 && r.NewCount == 0);
        // B: 물약 90 + 20 → 기존 칸 99 + 새 칸 11 / 요혼 30 → 빈 칸 (B 의 갑옷이 빠져 칸 1 이 빔)
        Assert.Contains(plan.B.Adds, x => x.Uid == 20 && x.NewCount == 99 && x.Added == 9);
        Assert.Contains(plan.B.Adds, x => x.Uid == 0 && x.ItemId == 1 && x.NewCount == 11);
        Assert.Contains(plan.B.Adds, x => x.Uid == 0 && x.ItemId == 2 && x.NewCount == 30);
        Assert.Equal(new[] { 1, 2 }, plan.B.Adds.Where(x => x.Uid == 0).Select(x => x.Slot).OrderBy(s => s).ToArray());
        // 강화된 갑옷은 강화 수치 그대로 새 칸
        Assert.Contains(plan.A.Adds, x => x.ItemId == 3 && x.Enhance == 5 && x.Slot == 1);
    }

    [Fact]
    public void Trade_plan_rejects_duplicate_or_missing_offers_and_full_bags()
    {
        var a = new List<TradePlanner.Row> { R(10, 1, 0, 10) };
        var b = new List<TradePlanner.Row>();
        Assert.Equal(3, TradePlanner.Make(a, new[] { O(10, 6), O(10, 6) }, b, Array.Empty<TradePlanner.Offer>(), Def).Fail);   // 같은 칸 두 번 (복제)
        Assert.Equal(3, TradePlanner.Make(a, new[] { O(99, 1) }, b, Array.Empty<TradePlanner.Offer>(), Def).Fail);           // 없는 칸
        var full = Enumerable.Range(0, BagPlanner.BagSlots).Select(i => R(100 + i, 3, i, 1)).ToList();
        Assert.Equal(2, TradePlanner.Make(a, new[] { O(10, 1) }, full, Array.Empty<TradePlanner.Offer>(), Def).Fail);       // 받는 B 가방 가득
        // B 도 하나 내놓으면 칸이 비어 받을 수 있음
        Assert.Equal(0, TradePlanner.Make(a, new[] { O(10, 1) }, full, new[] { O(100, 1) }, Def).Fail);
    }

    [Fact]
    public void Market_fee_is_five_percent_and_weapons_are_not_tradeable()
    {
        Assert.Equal(50, SocialRules.MarketFee(100, 10));
        Assert.Equal(0, SocialRules.MarketFee(10, 1));   // 0.5 → 버림
        Assert.False(SocialRules.Tradeable(Defs[9]));
        Assert.True(SocialRules.Tradeable(Defs[3]));
        Assert.Equal(TimeSpan.FromDays(31), SocialRules.MailExpire(DateTime.UnixEpoch, true) - DateTime.UnixEpoch);
        Assert.Equal(TimeSpan.FromDays(3), SocialRules.MailExpire(DateTime.UnixEpoch, false) - DateTime.UnixEpoch);
    }

    [Fact]
    public void Crew_name_rules_use_original_forbidden_words()
    {
        var words = new[] { "크루", "운영자" };
        Assert.Equal(SocialRules.NameResult.Ok, SocialRules.CheckCrewName("하늘바람", words));
        Assert.Equal(SocialRules.NameResult.Empty, SocialRules.CheckCrewName(" ", words));
        Assert.Equal(SocialRules.NameResult.Forbidden, SocialRules.CheckCrewName("나의크루", words));
        Assert.Equal(SocialRules.NameResult.TooLong, SocialRules.CheckCrewName("가나다라마바사아", words));   // 한글 7자 초과
        Assert.Equal(SocialRules.NameResult.BadChar, SocialRules.CheckCrewName("하늘 바람", words));
    }

    [Fact]
    public void Social_message_ids_are_in_assigned_ranges()
    {
        foreach (var (id, t) in MessageRegistry.All)
            if (t.Namespace == typeof(C2S_TradeRequest).Namespace && t.Name.Contains("Trade") || t.Name.Contains("Friend") || t.Name.Contains("Mail")
                || t.Name.Contains("Market") || t.Name.Contains("Crew") || t.Name.Contains("Whisper"))
                Assert.True(id >= 0x0510 && id <= 0x051F || id >= 0x0800 && id <= 0x08FF, $"{t.Name} 0x{id:X4}");
    }

    /// <summary>리포 data/ (빌드 출력이 리포 밖(--artifacts-path)이어도 찾게 소스 파일 위치에서도 올라감)</summary>
    static GameData Repo([System.Runtime.CompilerServices.CallerFilePath] string src = "")
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Path.GetDirectoryName(src)! })
        {
            var d = new DirectoryInfo(start);
            while (d != null && !File.Exists(Path.Combine(d.FullName, "data", "player.csv"))) d = d.Parent;
            if (d != null) return GameData.LoadFromDirectory(Path.Combine(d.FullName, "data"));
        }
        throw new DirectoryNotFoundException("data/ 를 찾지 못함");
    }

    [Fact]
    public void Real_data_has_original_forbidden_word_list()
    {
        var d = Repo();
        Assert.True(d.ForbiddenWords.Count > 500);
        Assert.Contains("크루", d.ForbiddenWords);
    }
}
