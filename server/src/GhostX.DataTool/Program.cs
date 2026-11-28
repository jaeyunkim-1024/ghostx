using GhostX.Shared;
using GhostX.Shared.Data;

// GhostX.DataTool — data/*.csv 검증, dataVersion 해시 (설계 06 §5-1)
//   dotnet run --project server/src/GhostX.DataTool -- validate [data 폴더]
//   dotnet run --project server/src/GhostX.DataTool -- hash [data 폴더]
// data 폴더를 안 주면 현재 폴더에서 위로 올라가며 data/player.csv 를 찾는다.
// 종료 코드: 0 통과 · 1 데이터 오류 · 2 사용법/경로 오류

Console.OutputEncoding = System.Text.Encoding.UTF8;

var cmd = args.Length > 0 ? args[0].ToLowerInvariant() : "validate";
var dir = args.Length > 1 ? Path.GetFullPath(args[1]) : FindDataDir();

if (cmd is "-h" or "--help" or "help")
{
    Console.WriteLine("사용법: GhostX.DataTool [validate|hash] [data 폴더]");
    return 0;
}
if (dir == null || !Directory.Exists(dir))
{
    Console.Error.WriteLine("data 폴더를 찾지 못했습니다. 경로를 두 번째 인자로 주세요.");
    return 2;
}

GameData data;
try
{
    data = GameData.LoadFromDirectory(dir);
}
catch (GameDataException ex)
{
    Console.Error.WriteLine($"[형식 오류] {ex.Message}");
    return 1;
}

switch (cmd)
{
    case "hash":
        Console.WriteLine(data.Version);
        return 0;

    case "validate":
        Console.WriteLine($"GhostX DataTool · protocol {GxVersion.Protocol}");
        Console.WriteLine($"data: {dir}");
        Console.WriteLine($"  만렙 {data.Player.MaxLevel} · 계열 {data.Families.Count} ({string.Join("·", data.Families.Values.OrderBy(f => f.Id).Select(f => f.Name))}) · 경험치 {data.ExpRows.Count}단계 · 스킬 {data.Skills.Count} · 아이템 {data.Items.Count}");
        Console.WriteLine($"  몬스터 {data.Monsters.Count} (드롭 그룹 {data.Monsters.Values.Sum(m => m.Drops.Count)}) · 맵 {data.Maps.Count} · 스폰 {data.Spawns.Count} ({data.Spawns.Sum(s => s.Count)}마리)");
        { var qm = data.QuestMissingItems(); Console.WriteLine($"  퀘스트 {data.Quests.Count} (1차 {data.Quests.Values.Count(q => q.Phase == 1)} · 2차 {data.Quests.Values.Count(q => q.Phase == 2)}) · 보상 아이템이 items.csv 에 없는 칸 {qm.Count} (아이템 {qm.Select(x => x.ItemId).Distinct().Count()}종 — 그 퀘스트는 완료 거절)"); }
        Console.WriteLine($"  dataVersion {data.Version}");
        var errors = GameDataValidator.Validate(data);
        if (errors.Count == 0)
        {
            Console.WriteLine("검증 통과");
            return 0;
        }
        Console.Error.WriteLine($"검증 실패 {errors.Count}건");
        foreach (var e in errors) Console.Error.WriteLine("  - " + e);
        return 1;

    default:
        Console.Error.WriteLine($"모르는 명령: {cmd} (validate | hash)");
        return 2;
}

static string? FindDataDir()
{
    var d = new DirectoryInfo(Directory.GetCurrentDirectory());
    while (d != null)
    {
        var p = Path.Combine(d.FullName, "data");
        if (File.Exists(Path.Combine(p, "player.csv"))) return p;
        d = d.Parent;
    }
    return null;
}
