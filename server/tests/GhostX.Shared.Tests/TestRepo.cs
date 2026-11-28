namespace GhostX.Shared.Tests;

/// <summary>
/// 테스트가 읽을 리포 루트 (data/player.csv 가 있는 폴더). 서버와 같은 Data__Dir 환경 변수를 먼저 보고
/// (--artifacts-path 로 빌드하면 bin 이 리포 밖이라 위로 올라가도 못 찾음), 없으면 빌드 출력 위치에서 위로 올라감.
/// 못 찾으면 null — 호출하는 쪽이 "리포 data/ 폴더를 찾지 못함" 으로 실패시킨다.
/// </summary>
static class TestRepo
{
    public static DirectoryInfo? Root()
    {
        var env = Environment.GetEnvironmentVariable("Data__Dir");
        if (!string.IsNullOrEmpty(env) && File.Exists(Path.Combine(env, "player.csv")))
            return new DirectoryInfo(env).Parent;
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "data", "player.csv"))) d = d.Parent;
        return d;
    }
}
