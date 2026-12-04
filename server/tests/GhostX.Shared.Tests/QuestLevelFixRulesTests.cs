using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

/// <summary>
/// 2026-12-04 사용자 지시 — 레벨을 내린 캐릭터의 퀘스트 되돌리기 + 보상 아이템 회수 (QuestLevelFixRules, server_command CHAR_QUEST_LEVEL_FIX · migration 038).
/// 운영 DB 12-04 SELECT 로 미리 계산한 모더니아(Lv13) 모양을 일부 씀 — 미션별_적정_레벨.md §7.
/// </summary>
public class QuestLevelFixRulesTests
{
    static GameData? s_data;
    static GameData Repo()
    {
        var d = TestRepo.Root();
        Assert.True(d != null, "리포 data/ 폴더를 찾지 못함");
        return s_data ??= GameData.LoadFromDirectory(Path.Combine(d!.FullName, "data"));
    }

    static byte[] Bits(params int[] done)
    {
        var b = Array.Empty<byte>();
        foreach (var q in done) b = QuestRules.SetDone(b, q);
        return b;
    }

    [Fact]
    public void Quests_above_level_are_reverted_and_missions_reported()
    {
        var d = Repo();
        // 모더니아 Lv13: 11(Lv1) · 112 · 113(미션 6, Lv15) · 133(미션 7 입장 조건) · 134 · 142(미션 7 클리어 퀘스트, Lv17) 완료, 201(Lv21) · 34(Lv6) 진행
        var rows = new Dictionary<int, QuestState> { [201] = QuestState.Progress, [34] = QuestState.Progress };
        var p = QuestLevelFixRules.Make(d, 13, Bits(11, 112, 113, 133, 134, 142), rows);
        Assert.Equal(new[] { 112, 113, 133, 134, 142 }, p.DoneIds.ToArray());
        var act = p.Reverts.Where(r => r.Kind == QuestLevelFixRules.Kind.Active).ToList();
        Assert.Single(act);
        Assert.Equal(201, act[0].QuestId);
        Assert.Equal(QuestState.Progress, act[0].State);
        Assert.StartsWith("수락 레벨 21 > 13", act[0].Why);
        Assert.True(QuestRules.IsDone(p.Bits, 11));
        foreach (var q in p.DoneIds) Assert.False(QuestRules.IsDone(p.Bits, q));
        Assert.Contains(7, p.MissionsReopened);   // 142 = 미션 7 okquest
        Assert.Contains(7, p.MissionsRelocked);   // 133 = 미션 7 limit
        // 되돌린 뒤 지금 레벨로는 다시 받을 수 없고(−15), 레벨이 되면 받을 수 있음
        Assert.All(p.DoneIds, q => Assert.True(d.Quests[q].ReqLevel > 13));
    }

    [Fact]
    public void Chain_follows_req_quest_and_offered_rows()
    {
        var d = Repo();
        // 1차 데이터의 유일한 「선행 수락 레벨 > 후속 수락 레벨」 쌍: 11(Lv1) 의 선행 14(Lv2)
        Assert.Equal(14, d.Quests[11].ReqQuest);
        Assert.True(d.Quests[14].ReqLevel > d.Quests[11].ReqLevel);
        var rows = new Dictionary<int, QuestState> { [11] = QuestState.Available };
        var p = QuestLevelFixRules.Make(d, 1, Bits(14), rows);
        Assert.Equal(new[] { 14 }, p.DoneIds.ToArray());
        var off = Assert.Single(p.Reverts, r => r.Kind == QuestLevelFixRules.Kind.Offered);
        Assert.Equal(11, off.QuestId);
        Assert.Contains("선행 퀘스트 14", off.Why);
        // 레벨 안이면 아무것도 안 함 · 데이터에 없는 퀘스트는 알리고 건드리지 않음
        var unknown = new List<int>();
        var none = QuestLevelFixRules.Make(d, 60, Bits(14, 11, 16000), new Dictionary<int, QuestState>(), unknown.Add);
        Assert.Empty(none.Reverts);
        Assert.Equal(new[] { 16000 }, unknown);
        Assert.True(QuestRules.IsDone(none.Bits, 16000));
    }

    [Fact]
    public void Reclaim_takes_logged_rewards_and_skips_missing_equipped_and_modified()
    {
        var d = Repo();
        const int Revive = 150000001, Cube = 120000002;   // 부활의 생령(겹침 99) · 견고한 큐브(겹침 1)
        Assert.True(d.Items[Revive].Stack > 1);
        Assert.True(d.Items[Cube].Stack <= 1);
        var weapon = d.Items.Values.First(i => i.Stack <= 1 && i.Type == ItemType.Weapon).Id;
        var grants = new List<QuestLevelFixRules.Grant>
        {
            new(111, 416, Revive, 1), new(133, 416, Revive, 1),   // 모더니아: 같은 칸에 합쳐진 두 번
            new(110, 793, Cube, 1),                               // 이미 사용 (칸 없음)
            new(900, 1000, weapon, 1),                            // 장착 중
            new(901, 1001, weapon, 1),                            // 강화됨
            new(902, 1002, weapon, 1),                            // 가방 그대로
        };
        var holdings = new List<QuestLevelFixRules.Holding>
        {
            new() { ItemUid = 416, ItemId = Revive, Container = 0, Slot = 12, Count = 8 },
            new() { ItemUid = 1000, ItemId = weapon, Container = 1, Slot = 0, Count = 1 },
            new() { ItemUid = 1001, ItemId = weapon, Container = 0, Slot = 3, Count = 1, Modified = true },
            new() { ItemUid = 1002, ItemId = weapon, Container = 2, Slot = 4, Count = 1 },
        };
        var r = QuestLevelFixRules.PlanReclaim(d, new[] { 110, 111, 133, 900, 901, 902 }, grants, holdings);
        var rv = r.Takes.Where(t => t.ItemId == Revive).ToList();
        Assert.Equal(2, rv.Sum(t => t.Count));
        Assert.Equal(6, rv.Min(t => t.Left));
        var w = Assert.Single(r.Takes, t => t.ItemId == weapon);
        Assert.Equal(1002, w.ItemUid);
        Assert.Equal(0, w.Left);
        Assert.Contains(r.Skips, s => s.QuestId == 110 && !s.NeedsDecision && s.Why.Contains("가진 것 없음"));
        Assert.Contains(r.Skips, s => s.QuestId == 900 && s.NeedsDecision && s.Why.Contains("장착 중"));
        Assert.Contains(r.Skips, s => s.QuestId == 901 && s.NeedsDecision && s.Why.Contains("강화"));
        Assert.Empty(r.NoLogQuests);
    }

    [Fact]
    public void Reclaim_without_log_uses_quest_rewards_but_never_goes_negative()
    {
        var d = Repo();
        // 보상 아이템이 겹치는 아이템 하나뿐인 퀘스트 (지급 기록이 없는 경우 — 데이터 보상으로 판단)
        var q = d.Quests.Values.Where(x => x.Phase == 1 && x.Rewards.Count == 1 && x.SelCount == 0 && d.Items.TryGetValue(x.Rewards[0].ItemId, out var i) && i.Stack > 1)
                               .OrderBy(x => x.Id).First();
        var item = q.Rewards[0].ItemId; int need = q.Rewards[0].Count;
        var holdings = new List<QuestLevelFixRules.Holding> { new() { ItemUid = 5, ItemId = item, Container = 2, Slot = 0, Count = 1 } };
        var r = QuestLevelFixRules.PlanReclaim(d, new[] { q.Id }, new List<QuestLevelFixRules.Grant>(), holdings);
        Assert.Equal(new[] { q.Id }, r.NoLogQuests);
        Assert.Equal(1, r.Takes.Sum(t => t.Count));
        Assert.Equal(0, r.Takes[0].Left);
        if (need > 1) Assert.Contains(r.Skips, s => s.Count == need - 1);
    }
}
