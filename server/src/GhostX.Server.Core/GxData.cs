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
