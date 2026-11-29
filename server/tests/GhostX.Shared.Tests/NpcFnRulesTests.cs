using System.Linq;
using GhostX.Shared.Data;
using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

/// <summary>NPC 49명 변환 · NPC 기능 표·규칙 (01.Rebuild/03.원작_동작_분석/25-NPC_기능.md)</summary>
public class NpcFnRulesTests
{
    static GameData Data()
    {
        var d = TestRepo.Root();
        return GameData.LoadFromDirectory(Path.Combine(d!.FullName, "data"));
    }

    [Fact]
    public void All_49_original_npcs_with_placement_and_assembled_map_npcs_visible()
    {
        var data = Data();
        Assert.Equal(49, data.Npcs.Count);
        Assert.Equal(26, data.Npcs.Values.Count(n => n.Origin == "KR"));
        Assert.Equal(23, data.Npcs.Values.Count(n => n.Origin == "CN"));
        Assert.Equal(36, data.Npcs.Values.Count(n => n.Placed));   // 35 + 비샤포 16 = 700 요계섬입구 (C6 11-29, gen_npcs ESTIMATED_PLACE — 맵은 fieldquest.xml 확인 · 좌표 추정)
        // 지금 조립된 마을 맵(120·121·122·124·128·129)에 나타나는 NPC (원작 list_mapnpclist). 122 루나의 방 루나 11 = 2026-11-28 MAPUI
        var shown = data.Npcs.Values.Where(n => data.Maps.ContainsKey(n.MapId)).Select(n => (n.MapId, n.Id)).OrderBy(x => x).ToList();
        // 2026-11-29 2단계: 다른 작업자가 조립한 181 · 빼마 210~213 · 236 · 246 + C6 요계섬 700 비샤포
        Assert.Equal(new[] { (120, 8), (120, 14), (120, 33), (120, 34), (121, 12), (121, 13), (121, 18), (122, 11), (123, 9), (124, 10), (124, 32), (128, 6), (129, 7),
            (140, 15), (181, 30), (210, 20), (211, 21), (211, 22), (211, 25), (212, 24), (212, 26), (212, 27), (213, 23), (236, 31), (246, 29), (700, 16) }, shown);
        // 단위·좌표 규칙 = (−x/100, y/100, −z/100): 랲어랲어 (7500, 0, 1500) · 히파히파 (11573, 91, 1124)
        Assert.Equal((-75f, -15f), (data.Npcs[13].X, data.Npcs[13].Z));
        Assert.Equal((-115.73f, 0.91f, -11.24f), (data.Npcs[14].X, data.Npcs[14].Y, data.Npcs[14].Z));
        // 의료실 123 오버귀 = 2026-11-29 C1 조립 (town) · 배치 자료 없는 티켓 상점 다이나미스 = map 0
        Assert.Equal(123, data.Npcs[9].MapId);
        Assert.True(data.Maps.ContainsKey(123));
        Assert.Equal(0, data.Npcs[17].MapId);
        // 모델: 중국판 33·34·32 도 한국판 클라에 있는 모델이면 KR 판
        Assert.Equal(("n00022", "KR"), (data.Npcs[33].Model, data.Npcs[33].ModelOrigin));
        Assert.Equal(("n00040", "CN"), (data.Npcs[40].Model, data.Npcs[40].ModelOrigin));
    }

    [Fact]
    public void Dialog_choice_kinds_follow_original_title_tags()
    {
        var data = Data();
        string K(int npc, int code) => data.Npcs[npc].Dialogs.Single(d => d.Code == code).Kind;
        Assert.Equal("heal", K(9, 1));            // 오버귀 [치유]
        Assert.Equal("enhance", K(13, 1));        // 랲어랲어 [아이템강화] Lv8~
        Assert.Equal(8, data.Npcs[13].Dialogs.Single(d => d.Code == 1).ReqLv);
        Assert.Equal(new[] { "storage", "market", "marketreg", "storageexpand", "bagexpand" }, data.Npcs[14].Dialogs.Where(d => d.Code is >= 1 and <= 5).Select(d => d.Kind));
        Assert.Equal("soma", K(18, 1));           // X-1 [소마분리]
        Assert.Equal("jewel", K(12, 1));          // 트위너 [증폭옥생성] Lv20~
        Assert.Equal("gift", K(33, 1));           // 중국판 선물 배달원 (페이지 없는 선택지)
        Assert.Equal("heal", K(40, 1));           // 중국판 [治疗] → [치유]
        Assert.Equal("bpshop", K(42, 2));         // 중국판 [PVP商店] → [BP상점]
        Assert.Contains("[name]", data.Npcs[41].Dialogs.Single(d => d.Code == 1).Pages[0]);
        Assert.Empty(data.Npcs[19].Dialogs);     // 모야군 = 원작 대사 파일 없음
    }

    [Fact]
    public void Shops_exchanges_somas_jewels_come_from_original_tables()
    {
        var data = Data();
        // 상점: 마트 주인 17종 · 의류 상인 133종 (도감 kr), 제노바 요혼 3종 값 그대로
        Assert.Equal(17, data.Npcs[8].Shops[1].Count);
        Assert.Equal(133, data.Npcs[7].Shops[1].Count);
        Assert.Equal(new[] { 12L, 1200L, 120000L }, data.Npcs[10].Shops[2].Select(s => s.Price));
        Assert.Equal(600, data.Npcs[10].Shops[10].Single(s => s.ItemId == 122000101).Price);   // 결정: 슈퍼큐브 1 = 600 BP
        // 교환: 한국판 원본 42줄 중 원래 번호 NPC 32줄 (X-1 18 = 31, 27 = 1), key 10 = 원본 그대로 재료 2개·보상 20개 (master 표 오류 줄)
        Assert.Equal(32, data.NpcExchanges.Count);
        Assert.Equal(31, data.ExchangesOf(18).Count);
        var x10 = data.NpcExchanges[10];
        Assert.Equal((2, 100010004, 20, 15, 18), (x10.Req.Count, x10.Reward, x10.RewardCount, x10.LvMin, x10.LvMax));
        // 소마: 진 Lv1 = 물방 24 · 요방 47 · 84원
        var s = data.Somas[190000001];
        Assert.Equal((19, 1, 24, 47, 84), (s.Kind, s.Level, s.PDef, s.MDef, s.Price));
        // 증폭옥 36줄
        Assert.Equal(36, data.JewelRecipes.Count);
        Assert.Equal(new[] { (170022016, 5), (170012025, 5), (130000001, 50) }, data.JewelRecipes[180004011].Req);
    }

    [Fact]
    public void Rules_match_original_client_values()
    {
        // 소마: 진 → 상의·하의, 인 → 모자·장갑·신발
        Assert.True(NpcFnRules.SomaFits(190000001, 20013001));
        Assert.True(NpcFnRules.SomaFits(190000001, 30010001));
        Assert.False(NpcFnRules.SomaFits(190000001, 10012001));
        Assert.True(NpcFnRules.SomaFits(200000001, 10012001));
        Assert.True(NpcFnRules.SomaFits(200000001, 50010001));
        Assert.False(NpcFnRules.SomaFits(200000001, 20013001));
        Assert.Equal(21L, NpcFnRules.SomaDetachCost(new SomaDef { Price = 84 }));
        // 강화 비용 = round(2L² + 16·2^(L/9)) (exe 0x76210e)
        Assert.Equal(new[] { 19L, 235L, 1961L, 5753L }, new[] { 1, 10, 30, 50 }.Select(NpcFnRules.EnchantCost));
        Assert.True(NpcFnRules.EnchantTarget(60010006));
        Assert.True(NpcFnRules.EnchantTarget(190000001));
        Assert.False(NpcFnRules.EnchantTarget(20013001));
        Assert.True(NpcFnRules.IsNamed(200110151));
        // 증폭옥 촉매 바닥 등급
        var r = new JewelRecipeDef { Id = 180004011 };
        Assert.Equal(180004011, NpcFnRules.JewelResult(r, 0));
        Assert.Equal(180004012, NpcFnRules.JewelResult(r, 250000101));
        Assert.Equal(180004015, NpcFnRules.JewelResult(r, 250000104));
        // 창고: 처음부터 90칸(탭 3 전부, 결정 N1) → 확장 없음 · 가방도 처음부터 90칸(N2) → 확장 없음
        Assert.Equal(-1L, NpcFnRules.NextStorageExpandCost(0));
        Assert.Equal(-1L, NpcFnRules.NextStorageExpandCost(90));
        Assert.Equal(90, NpcFnRules.StorageMaxSlots);
        Assert.Equal((90, 30), (BagPlanner.BagSlots, BagPlanner.BagPageSlots));
        Assert.False(NpcFnRules.BagExpandable(BagPlanner.BagSlots));
    }
}
