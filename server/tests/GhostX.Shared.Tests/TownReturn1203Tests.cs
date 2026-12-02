using GhostX.Shared.Data;
using GhostX.Shared.Rules;
using Xunit.Abstractions;

namespace GhostX.Shared.Tests;

/// <summary>
/// ESC 메뉴 [미션포기] · [쇼핑타운] 활성 규칙 (사용자 요청 12-03) — Shared TownReturnRules. 클라 단추 밝기 · 서버 OnTownReturn / OnDungeonLeave 공용.
/// 사용자 표: 미션 안 = 포기 O · 쇼핑타운 X / 그 외 맵 = 포기 X · 쇼핑타운 O / 좌측 상단 던전(악마의 발톱 · 최종훈련코스 등) = 포기 X · 쇼핑타운 O
/// </summary>
public class TownReturn1203Tests
{
    readonly ITestOutputHelper _out;
    public TownReturn1203Tests(ITestOutputHelper o) => _out = o;

    static GameData? s_data;
    static GameData Repo()
    {
        if (s_data != null) return s_data;
        var d = TestRepo.Root();
        Assert.True(d != null, "리포 data/ 폴더를 찾지 못함");
        return s_data = GameData.LoadFromDirectory(Path.Combine(d!.FullName, "data"));
    }

    [Theory]
    [InlineData(120, EscPlace.ShoppingTown, false, false)]       // 쇼핑타운
    [InlineData(121, EscPlace.Other, false, true)]               // 화이트오로라 기지 (마을)
    [InlineData(10122, EscPlace.Mission, true, false)]           // 미션 1 시작 방
    [InlineData(1007, EscPlace.Mission, true, false)]            // 4자리 미션 보스 맵 (미션 4 야외공연장)
    [InlineData(10010001, EscPlace.ExtraDungeon, false, true)]   // 악마의 발톱 1001
    [InlineData(10030001, EscPlace.ExtraDungeon, false, true)]   // 최종훈련코스 1003
    [InlineData(11, EscPlace.Tutorial, false, false)]            // 튜토리얼
    public void Place_and_buttons(int map, EscPlace place, bool giveUp, bool town)
    {
        var d = Repo();
        var p = TownReturnRules.PlaceOf(d, map);
        Assert.Equal(place, p);
        Assert.Equal(giveUp, TownReturnRules.CanGiveUpMission(p));
        Assert.Equal(town, TownReturnRules.CanReturnTown(p));
        Assert.Equal(town, TownReturnRules.ReturnTownDenyText(p) == null);
    }

    /// <summary>조립된 맵 전수 분류 (보고 표) — 미션 맵 표에 든 맵은 모두 dungeon 종류 · 공용 맵은 미션이 아님</summary>
    [Fact]
    public void Survey_all_maps()
    {
        var d = Repo();
        var byPlace = d.Maps.Values.GroupBy(m => TownReturnRules.PlaceOf(d, m.Id)).OrderBy(g => g.Key);
        foreach (var g in byPlace)
        {
            var kinds = string.Join(" · ", g.GroupBy(m => m.Kind).Select(k => $"{k.Key} {k.Count()}"));
            _out.WriteLine($"{TownReturnRules.PlaceName(g.Key)}: {g.Count()}개 ({kinds}) 포기 {(TownReturnRules.CanGiveUpMission(g.Key) ? "O" : "X")} · 쇼핑타운 {(TownReturnRules.CanReturnTown(g.Key) ? "O" : "X")}");
            if (g.Key == EscPlace.Mission || g.Key == EscPlace.ExtraDungeon)
                Assert.All(g, m => Assert.Equal(MapKind.Dungeon, m.Kind));
            else if (g.Key != EscPlace.Tutorial)
                Assert.All(g, m => Assert.NotEqual(MapKind.Dungeon, m.Kind));
        }
        foreach (var m in d.Missions.Values.Where(m => m.IsDungeon).OrderBy(m => m.Level).ThenBy(m => m.Id))
        {
            var maps = d.Maps.Values.Where(x => d.MissionOfMap(x.Id)?.Id == m.Id).Select(x => x.Id).ToList();
            _out.WriteLine($"추가 던전 {m.Id} {m.Title} (단계 {m.Phase} · Lv {m.Level}) 조립 맵 {maps.Count}: {string.Join(" ", maps)}");
        }
    }
}
