using GhostX.Shared.Data;
using Microsoft.Extensions.Configuration;

namespace GhostX.Server.Core;

/// <summary>서버들이 data/*.csv 를 찾고 읽는 공용 코드</summary>
public static class GxData
{
    /// <summary>설정 Data:Dir, 없으면 시작 위치·현재 폴더·실행 파일 위치에서 위로 올라가며 data/player.csv 를 찾는다.</summary>
    public static string FindDataDir(IConfiguration cfg, params string[] starts)
    {
        var configured = cfg["Data:Dir"];
        if (!string.IsNullOrWhiteSpace(configured)) return Path.GetFullPath(configured);
        foreach (var start in starts.Concat(new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory }))
        {
            var d = new DirectoryInfo(start);
            while (d != null)
            {
                var p = Path.Combine(d.FullName, "data");
                if (File.Exists(Path.Combine(p, "player.csv"))) return p;
                d = d.Parent;
            }
        }
        throw new DirectoryNotFoundException("data/ 폴더를 찾지 못함 — 설정 Data:Dir (환경변수 Data__Dir) 로 지정하세요.");
    }

    /// <summary>
    /// data/maps/map_&lt;id&gt;_walk.json → 맵 id → 이동 판정 (L2). 파일이 없는 맵은 사전에 없음(→ 서버는 넓은 경계만 검사).
    /// 형식: data/maps/README.md
    /// </summary>
    public static Dictionary<int, WalkArea> LoadWalkAreas(IConfiguration cfg, params string[] starts)
    {
        var result = new Dictionary<int, WalkArea>();
        var dir = Path.Combine(FindDataDir(cfg, starts), "maps");
        if (!Directory.Exists(dir)) return result;
        foreach (var f in Directory.EnumerateFiles(dir, "map_*_walk.json"))
        {
            var a = ParseWalk(File.ReadAllText(f));
            result[a.MapId] = a;
        }
        return result;
    }

    public static WalkArea ParseWalk(string json)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var root = doc.RootElement;
        var rects = new List<WalkArea.Rect>();
        foreach (var r in root.GetProperty("rects").EnumerateArray())
            rects.Add(new WalkArea.Rect
            {
                X0 = r.GetProperty("x0").GetSingle(), X1 = r.GetProperty("x1").GetSingle(),
                Z0 = r.GetProperty("z0").GetSingle(), Z1 = r.GetProperty("z1").GetSingle(),
                Code = r.GetProperty("code").GetInt32(),
                // 원작 바닥 높이 (rangelist 다섯 번째 값) — 칸 높이 조건 (QA-21, 원작 0x558e60). 없는 json 은 조건 없음
                Floor = r.TryGetProperty("slope", out var fl) ? fl.GetSingle() : float.NegativeInfinity,
            });
        // 원작 출구 표지 route (exits[].route.toMap, tools/maps/export_map_walk.py) → 같은 코드의 출구 사각형 목적지 (원작 우선, 04-포털_맵_표지.md)
        if (root.TryGetProperty("exits", out var exits) && exits.ValueKind == System.Text.Json.JsonValueKind.Array)
            foreach (var x in exits.EnumerateArray())
            {
                if (!x.TryGetProperty("route", out var route) || route.ValueKind != System.Text.Json.JsonValueKind.Object
                    || !route.TryGetProperty("toMap", out var to) || !x.TryGetProperty("code", out var code)) continue;
                int flag = route.TryGetProperty("flag", out var fl) ? fl.GetInt32() : 1;   // 원작 route flag (0 = 닫힌 문 — GitHub #50 · #51)
                foreach (var r in rects) if (r.Code == code.GetInt32()) { r.RouteToMap = to.GetInt32(); r.RouteFlag = flag; }
                // FIN-A 11-29: 같은 출구의 다른 원작 route 목적지 (route.alt — 121 event 1 → 1001) → GameWorld.QuestRoute 가 퀘스트로 고름
                if (route.TryGetProperty("alt", out var alt) && alt.ValueKind == System.Text.Json.JsonValueKind.Array)
                    foreach (var r in rects)
                        if (r.Code == code.GetInt32())
                            foreach (var a in alt.EnumerateArray()) r.RouteAlt.Add(a.GetInt32());
            }
        var boxes = new List<WalkArea.Box>();
        if (root.TryGetProperty("keepouts", out var ks))
            foreach (var k in ks.EnumerateArray())
            {
                var min = k.GetProperty("min"); var max = k.GetProperty("max");
                boxes.Add(new WalkArea.Box
                {
                    MinX = Math.Min(min[0].GetSingle(), max[0].GetSingle()), MaxX = Math.Max(min[0].GetSingle(), max[0].GetSingle()),
                    MinZ = Math.Min(min[2].GetSingle(), max[2].GetSingle()), MaxZ = Math.Max(min[2].GetSingle(), max[2].GetSingle()),
                    // 원작 keepout 높이 (내 캐릭터 이동 검증 = 높이 규칙 WalkArea.IsWalkable(x, z, feetY) — QA-T 2026-11-29)
                    MinY = Math.Min(min[1].GetSingle(), max[1].GetSingle()), MaxY = Math.Max(min[1].GetSingle(), max[1].GetSingle()),
                });
            }
        var area = new WalkArea(root.GetProperty("mapId").GetInt32(), rects, boxes);
        // 원작 keepout 상자 그대로 (자르지 않음, export_map_walk "keepouts3d") → 높이 판정 (QA-T 2026-11-29). 없는 json 은 잘린 상자로 대신
        if (root.TryGetProperty("keepouts3d", out var k3) && k3.ValueKind == System.Text.Json.JsonValueKind.Array)
            foreach (var k in k3.EnumerateArray())
            {
                var min = k.GetProperty("min"); var max = k.GetProperty("max");
                area.Keepouts3D.Add(new WalkArea.Box
                {
                    MinX = Math.Min(min[0].GetSingle(), max[0].GetSingle()), MaxX = Math.Max(min[0].GetSingle(), max[0].GetSingle()),
                    MinY = Math.Min(min[1].GetSingle(), max[1].GetSingle()), MaxY = Math.Max(min[1].GetSingle(), max[1].GetSingle()),
                    MinZ = Math.Min(min[2].GetSingle(), max[2].GetSingle()), MaxZ = Math.Max(min[2].GetSingle(), max[2].GetSingle()),
                });
            }
        // QA-26: 원작 tpglist 판정 개체 (export_map_walk.tpg_judge) — 사다리 · 숨은 판정 상자 · 경사로. 없는 json 은 빈 목록
        if (root.TryGetProperty("ladders", out var ls) && ls.ValueKind == System.Text.Json.JsonValueKind.Array)
            foreach (var l in ls.EnumerateArray())
            {
                var b = WalkBox(l);
                area.Ladders.Add(new WalkArea.Ladder
                {
                    MinX = b.MinX, MaxX = b.MaxX, MinY = b.MinY, MaxY = b.MaxY, MinZ = b.MinZ, MaxZ = b.MaxZ,
                    Rot = l.TryGetProperty("rot", out var rot) ? rot.GetInt32() : 0,
                });
            }
        if (root.TryGetProperty("stands", out var ss) && ss.ValueKind == System.Text.Json.JsonValueKind.Array)
            foreach (var s in ss.EnumerateArray()) area.Stands.Add(WalkBox(s));
        if (root.TryGetProperty("slopes", out var sl) && sl.ValueKind == System.Text.Json.JsonValueKind.Array)
            foreach (var s in sl.EnumerateArray())
                area.Slopes.Add(new WalkArea.Slope
                {
                    Box = WalkBox(s),
                    AxisZ = s.TryGetProperty("axis", out var ax) && ax.GetString() == "z",
                    YAtMin = s.GetProperty("yAtMin").GetSingle(),
                    YAtMax = s.GetProperty("yAtMax").GetSingle(),
                });
        return area;
    }

    static WalkArea.Box WalkBox(System.Text.Json.JsonElement e)
    {
        var min = e.GetProperty("min"); var max = e.GetProperty("max");
        return new WalkArea.Box
        {
            MinX = Math.Min(min[0].GetSingle(), max[0].GetSingle()), MaxX = Math.Max(min[0].GetSingle(), max[0].GetSingle()),
            MinY = Math.Min(min[1].GetSingle(), max[1].GetSingle()), MaxY = Math.Max(min[1].GetSingle(), max[1].GetSingle()),
            MinZ = Math.Min(min[2].GetSingle(), max[2].GetSingle()), MaxZ = Math.Max(min[2].GetSingle(), max[2].GetSingle()),
        };
    }

    /// <summary>읽고 검증까지 (오류가 있으면 예외 — 서버 시작 중단)</summary>
    public static GameData Load(IConfiguration cfg, params string[] starts)
    {
        var dir = FindDataDir(cfg, starts);
        return GameData.LoadAndValidate(n =>
        {
            var p = Path.Combine(dir, n);
            return File.Exists(p) ? File.ReadAllText(p) : null;
        });
    }
}
