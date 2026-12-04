using System.Text.Json;
using GhostX.Shared.Data;
using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

/// <summary>
/// 이슈 #40 (2026-12-05 사용자 결정): 미션 9 빌딩 옥상 90149 가운데 지붕 → 동쪽 지붕 트위너 복귀 칸 (Shared InMapHopRules — 원작에 없는 추가).
/// 표 검사: 출발 칸이 지붕 칸(바닥 ≥ 발 높이 하한) 위 · 길바닥 칸에선 발 높이로 막힘 · 출구 사각형과 안 겹침 · 도착이 원작 걷는 칸 안이고 벽 keepout 밖 · NPC 근처.
/// </summary>
public class Issue40RoofHopTests
{
    static string DataDir() => Path.Combine((TestRepo.Root() ?? throw new DirectoryNotFoundException("리포 data/ 폴더를 찾지 못함")).FullName, "data");

    sealed record R(float X0, float X1, float Z0, float Z1, float Floor, int Code)
    {
        public bool Contains(float x, float z) => x >= X0 && x <= X1 && z >= Z0 && z <= Z1;
    }

    static (List<R> rects, List<(float[] min, float[] max)> k3d) Walk(int map)
    {
        using var j = JsonDocument.Parse(File.ReadAllText(Path.Combine(DataDir(), "maps", $"map_{map}_walk.json")));
        var rects = j.RootElement.GetProperty("rects").EnumerateArray()
            .Select(r => new R(r.GetProperty("x0").GetSingle(), r.GetProperty("x1").GetSingle(), r.GetProperty("z0").GetSingle(), r.GetProperty("z1").GetSingle(),
                               r.GetProperty("slope").GetSingle(), r.GetProperty("code").GetInt32())).ToList();
        var k3d = j.RootElement.GetProperty("keepouts3d").EnumerateArray()
            .Select(k => (k.GetProperty("min").EnumerateArray().Select(v => v.GetSingle()).ToArray(), k.GetProperty("max").EnumerateArray().Select(v => v.GetSingle()).ToArray())).ToList();
        return (rects, k3d);
    }

    [Fact]
    public void Issue40_hops_start_on_roof_and_land_near_npc()
    {
        Assert.NotEmpty(InMapHopRules.All);
        var npcs = CsvTable.Parse("mission_npcs.csv", File.ReadAllText(Path.Combine(DataDir(), "mission_npcs.csv"))).Rows
            .Select(r => (id: r.Int("id"), map: r.Int("map"), x: r.Float("x"), z: r.Float("z"))).ToList();
        var codes = new HashSet<(int, int)>();
        foreach (var h in InMapHopRules.All)
        {
            Assert.True(InMapHopRules.IsHopCode(h.Code), $"복귀 칸 코드 {h.Code} 가 9000 대가 아님");
            Assert.True(codes.Add((h.MapId, h.Code)), $"맵 {h.MapId} 복귀 칸 코드 {h.Code} 중복");
            var (rects, k3d) = Walk(h.MapId);

            // 출발 사각형 가운데가 발 높이 하한 이상 바닥 칸(지붕) 안 · 그 아래 낮은 칸(길바닥)은 하한보다 2m 이상 아래
            float cx = (h.X0 + h.X1) / 2, cz = (h.Z0 + h.Z1) / 2;
            var under = rects.Where(r => r.Code == 0 && r.Contains(cx, cz)).ToList();
            Assert.Contains(under, r => r.Floor >= h.MinFeetY - 0.6f && r.Floor <= h.MinFeetY + 1f);
            Assert.All(under.Where(r => r.Floor < h.MinFeetY - 0.6f), r => Assert.True(r.Floor <= h.MinFeetY - 2f, $"길바닥 칸 {r.Floor} 이 발 높이 하한 {h.MinFeetY} 와 너무 가까움"));
            // 출구 사각형과 안 겹침 (출구 안내가 먼저라 겹치면 복귀 칸이 안 보임)
            Assert.DoesNotContain(rects, r => r.Code != 0 && r.X0 < h.X1 && r.X1 > h.X0 && r.Z0 < h.Z1 && r.Z1 > h.Z0);

            // 도착: 원작 걷는 칸(가장 높은 칸) 안, 그 높이에서 몸이 걸리는 keepout 상자 밖, 도착 칸이 출발 칸보다 높음 (점프로 빠듯한 쪽으로 옮김)
            var land = rects.Where(r => r.Contains(h.ToX, h.ToZ)).OrderByDescending(r => r.Floor).First();
            Assert.True(land.Floor > h.MinFeetY, $"도착 칸 바닥 {land.Floor} 이 출발 쪽보다 높지 않음");
            Assert.DoesNotContain(rects, r => r.Code != 0 && r.Contains(h.ToX, h.ToZ));
            foreach (var (min, max) in k3d)
                if (h.ToX >= min[0] && h.ToX <= max[0] && h.ToZ >= min[2] && h.ToZ <= max[2])
                    Assert.True(max[1] <= land.Floor + 0.05f || min[1] >= land.Floor + 1.8f, $"도착 ({h.ToX}, {h.ToZ}) 이 keepout 상자(y {min[1]}~{max[1]}) 에 걸림");

            Assert.Same(h, InMapHopRules.Near(h.MapId, cx, cz, h.MinFeetY + 0.5f, 0f));
            Assert.Null(InMapHopRules.Near(h.MapId, cx, cz, 0f, 0f));      // 길바닥 높이에선 안 뜸
            Assert.Null(InMapHopRules.Near(h.MapId, h.ToX, h.ToZ, land.Floor, 0f));   // 도착 자리에서 다시 안 뜸
        }

        // #40: 90149 트위너(91012) 근처 5m 안, 루나 지붕 쪽 출발 칸은 가운데 지붕 동쪽 끝
        var tw = InMapHopRules.Of(90149, 9001);
        Assert.NotNull(tw);
        var tweener = npcs.Single(n => n.id == 91012 && n.map == 90149);
        float d = MathF.Sqrt((tw!.ToX - tweener.x) * (tw.ToX - tweener.x) + (tw.ToZ - tweener.z) * (tw.ToZ - tweener.z));
        Assert.True(d <= 5f, $"도착이 트위너에서 {d:0.0}m");
        Assert.True(tw.X1 >= -36.8f && tw.X0 >= -42f, "출발 칸이 가운데 지붕 동쪽 끝이 아님");
    }
}
