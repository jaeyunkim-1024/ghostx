using System.Text.Json;
using GhostX.Shared.Data;
using GhostX.Shared.Rules;
using Xunit.Abstractions;

namespace GhostX.Shared.Tests;

/// <summary>
/// 미션 상세창 BOSS 단추 (2026-12-03 사용자 요청, 원작에 없음) — Shared MissionBossEntryRules.
/// 1차 범위(phase 1) 전 미션의 보스 방을 데이터로 정할 수 있는지 · 입장 자리(maps.csv spawn — 서버 OnDungeonEnter)가 보스와 겹치지 않고 걷는 칸 안인지(#37 유형) ·
/// 보스 방에 도착하자마자 다시 돌기 이동(도착 계기)으로 끌려 나가지 않는지 집계. 표는 테스트 출력.
/// </summary>
public class MissionBossEntryTests
{
    readonly ITestOutputHelper _out;
    public MissionBossEntryTests(ITestOutputHelper o) => _out = o;

    /// <summary>입장 자리가 보스와 겹치지 않음(#37 유형) = 보스 배치 자리에서 배치 반경 + 보스 공격 사거리(monsters.csv attack_range) + 이 여유(m) 밖. 미궁 작은 방(24×23m)은 방 전체가 보스 인식 거리 15m 안이라 인식 거리는 기준으로 못 씀</summary>
    const float BossClearance = 2f;

    static GameData? s_data;
    static string DataDir() => Path.Combine((TestRepo.Root() ?? throw new DirectoryNotFoundException("리포 data/ 폴더를 찾지 못함")).FullName, "data");
    static GameData Repo() => s_data ??= GameData.LoadFromDirectory(DataDir());

    /// <summary>data/maps/map_N_walk.json 걷는 칸 (서버 GxData.ParseWalk 의 rects 부분만 — 이 테스트는 칸 안인지만 봄)</summary>
    static WalkArea? Walk(int mapId)
    {
        var p = Path.Combine(DataDir(), "maps", $"map_{mapId}_walk.json");
        if (!File.Exists(p)) return null;
        using var j = JsonDocument.Parse(File.ReadAllText(p));
        var rects = j.RootElement.GetProperty("rects").EnumerateArray().Select(r => new WalkArea.Rect
        {
            X0 = r.GetProperty("x0").GetSingle(), X1 = r.GetProperty("x1").GetSingle(),
            Z0 = r.GetProperty("z0").GetSingle(), Z1 = r.GetProperty("z1").GetSingle(),
            Code = r.GetProperty("code").GetInt32(), Floor = float.NegativeInfinity,
        }).ToList();
        return new WalkArea(mapId, rects, new List<WalkArea.Box>());
    }

    /// <summary>보스 배치가 하나도 없어 BOSS 단추를 숨기는 1차 미션 (클리어 퀘스트 목표도 보스가 아님 — #32 OkQuestOnly). 서버는 [BOSS] 를 거절 + Error 로그</summary>
    static readonly int[] NoBossMissions = { 1, 18, 1003 };

    [Fact]
    public void Every_phase1_mission_has_a_safe_boss_room()
    {
        var d = Repo();
        var bad = new List<string>();
        var none = new List<int>();
        _out.WriteLine("미션 | 제목 | 보스 방 | 방 이름 | 보스 | 근거 | 입장 자리 (문 = 앞 방) | 보스와 거리 | 도착 계기 다시 돌기 이동");
        foreach (var m in d.Missions.Values.Where(x => x.Phase == 1).OrderBy(x => x.Id))
        {
            var room = MissionBossEntryRules.Find(d, m, out var why);
            if (room == null) { none.Add(m.Id); _out.WriteLine($"{m.Id} | {m.Title} | (없음 — 단추 숨김) | {why}"); continue; }
            var map = d.Maps[room.MapId];
            var bossSpawns = map.Spawns.Where(s => room.Bosses.Contains(s.MonsterId)).ToList();
            Assert.NotEmpty(bossSpawns);   // 보스가 그 방에 배치돼 있음 (SpawnMonsters 가 그 방 인스턴스를 만들 때 나옴)
            var area = Walk(room.MapId);
            if (area == null) { bad.Add($"미션 {m.Id}: 보스 방 {room.MapId} 걷는 칸 json 없음"); continue; }
            var (x, z, via) = MissionBossEntryRules.Arrival(d, m, room.MapId, area);
            float dist = bossSpawns.Min(s => MathF.Sqrt((x - s.X) * (x - s.X) + (z - s.Z) * (z - s.Z)));
            bool inside = area.IsWalkable(x, z);
            var route = MissionFlowRules.ReplayRoute(d, m, 1);
            var arrivalMoves = route.Where(mv => mv.From == room.MapId && mv.Kills.Count == 0).Select(mv => $"{mv.To}{(mv.Once ? "(한 번 · 방문 조건)" : "")}").ToList();
            _out.WriteLine($"{m.Id} | {m.Title} | {room.MapId} | {map.Name} | {string.Join(", ", room.Bosses.Select(id => $"{d.Monsters[id].Name}({id})"))} | {room.Basis} | ({x:0.##}, {z:0.##}) {(via != 0 ? $"문 = {via}" : "maps.csv 입장 위치")} | {dist:0.0}m{(inside ? "" : " · 걷는 칸 밖!")} | {(arrivalMoves.Count == 0 ? "없음" : string.Join(", ", arrivalMoves))}");
            if (!inside) bad.Add($"미션 {m.Id}: 보스 방 {room.MapId} 입장 자리 ({x}, {z}) 가 걷는 칸 안이 아님");
            float need = bossSpawns.Max(s => s.Radius + d.Monsters[s.MonsterId].AttackRange) + BossClearance;
            if (dist < need) bad.Add($"미션 {m.Id}: 보스 방 {room.MapId} 입장 자리 ({x}, {z}) 가 보스 배치와 {dist:0.0}m (≥ {need:0.0}m 필요, #37 유형)");
            if (route.Any(mv => mv.From == room.MapId && mv.Kills.Count == 0 && !mv.Once)) bad.Add($"미션 {m.Id}: 보스 방 {room.MapId} 에 도착하자마자 다시 돌기 이동(도착 계기)으로 끌려 나감");
        }
        foreach (var b in bad) _out.WriteLine("결함: " + b);
        _out.WriteLine($"보스 방 못 정함(단추 숨김): {string.Join(", ", none)}");
        Assert.Empty(bad);
        Assert.Equal(NoBossMissions, none.ToArray());
    }

    [Fact]
    public void Button_only_for_cleared_missions_in_phase()
    {
        var d = Repo();
        var m = d.Missions[3];
        Assert.False(MissionBossEntryRules.ButtonVisible(d, m, 1, _ => false));           // 안 깬 미션 = 숨김
        Assert.True(MissionBossEntryRules.ButtonVisible(d, m, 1, q => q == m.OkQuest));   // 클리어 퀘스트 완료 = 보임
        var cn = d.Missions.Values.FirstOrDefault(x => x.Phase == 2);
        if (cn != null) Assert.False(MissionBossEntryRules.ButtonVisible(d, cn, 1, _ => true));   // 콘텐츠 단계 밖 = 숨김
    }

    [Fact]
    public void Final_boss_is_chosen_for_multi_boss_missions()
    {
        var d = Repo();
        // 미션 14: 아스타로 · 하이잭 형제(앞 보스)가 아니라 클리어 퀘스트 보스 플리전드(1016 기관실) — MissionClearRules 와 같은 「최종 보스」
        var r14 = MissionBossEntryRules.Find(d, d.Missions[14], out _);
        Assert.NotNull(r14);
        Assert.Equal(1016, r14!.MapId);
    }
}
