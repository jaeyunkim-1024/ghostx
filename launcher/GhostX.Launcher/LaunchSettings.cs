using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace GhostX.Launcher;

/// <summary>
/// [창모드로 실행] 설정 (QA 3-2 #23, ONECLICK 2026-11-29) — %LOCALAPPDATA%\GhostX\Launcher\launch_settings.json (로그인 정보와 같은 사용자 폴더, 다시 설치해도 유지).
/// 켜면 게임을 Unity 실행 인자 -screen-fullscreen 0 -screen-width W -screen-height H 로 실행 → 그 실행은 인자 우선
/// (게임 GxDisplayMode.LaunchArgsOverride: 인게임 저장 화면 모드를 덮어 적용하지 않음). 끄면 인자 없음 → 게임이 인게임에서 저장한 모드(기본 전체 화면).
/// 창 크기 기본 1600×900 (원작 숫자 없음 — 24~32인치 1920×1080~2560×1440 화면에서 창 테두리까지 들어가는 16:9, 게임 GxDisplayMode 기본과 같음).
/// </summary>
public static class LaunchSettings
{
    public const int DefaultWidth = 1600, DefaultHeight = 900;

    public sealed class Data
    {
        public bool Windowed { get; set; }
        public int Width { get; set; } = DefaultWidth;
        public int Height { get; set; } = DefaultHeight;
    }

    /// <summary>고를 수 있는 창 크기 (16:9 위주 + 1366×768) — 주 모니터에 창 테두리까지 들어가는 것만 보임</summary>
    static readonly (int W, int H)[] Sizes = { (1280, 720), (1366, 768), (1600, 900), (1920, 1080), (2560, 1440) };

    static string PathJson => Path.Combine(LauncherEnv.UserDir, "launch_settings.json");
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static Data Load()
    {
        try
        {
            if (!File.Exists(PathJson)) return new Data();
            var d = JsonSerializer.Deserialize<Data>(File.ReadAllText(PathJson, Encoding.UTF8), Json) ?? new Data();
            if (d.Width < 800 || d.Height < 600) { d.Width = DefaultWidth; d.Height = DefaultHeight; }
            return d;
        }
        catch (Exception e)
        {
            LauncherEnv.Error($"창모드 설정을 읽지 못함 (기본값 사용): {e.Message}");
            return new Data();
        }
    }

    public static void Save(Data d)
    {
        try
        {
            Directory.CreateDirectory(LauncherEnv.UserDir);
            File.WriteAllText(PathJson, JsonSerializer.Serialize(d, Json), Encoding.UTF8);
        }
        catch (Exception e)
        {
            LauncherEnv.Error($"창모드 설정 저장 실패: {e.Message}");
        }
    }

    /// <summary>주 모니터 해상도 (물리 픽셀 — 런처는 PerMonitorV2 DPI 인식이라 GetSystemMetrics 가 실제 픽셀)</summary>
    public static (int W, int H) PrimaryScreen() => (GetSystemMetrics(0), GetSystemMetrics(1));   // SM_CXSCREEN · SM_CYSCREEN

    /// <summary>주 모니터에 들어가는 창 크기 목록 (게임 GxDisplayMode.FitsWindowed 와 같은 여유: 가로 16 · 세로 80)</summary>
    public static List<(int W, int H)> FittingSizes()
    {
        var (sw, sh) = PrimaryScreen();
        var list = Sizes.Where(s => sw <= 0 || (s.W <= sw - 16 && s.H <= sh - 80)).ToList();
        if (list.Count == 0) list.Add(Sizes[0]);
        return list;
    }

    /// <summary>저장값이 목록에 없으면(모니터가 바뀜) 들어가는 것 중 기본에 가장 가까운 것</summary>
    public static (int W, int H) Normalize(Data d)
    {
        var list = FittingSizes();
        if (list.Contains((d.Width, d.Height))) return (d.Width, d.Height);
        if (list.Contains((DefaultWidth, DefaultHeight))) return (DefaultWidth, DefaultHeight);
        return list.Where(s => s.W <= DefaultWidth).DefaultIfEmpty(list[0]).Last();
    }

    /// <summary>게임 실행 인자 (창모드가 꺼져 있으면 없음 → 게임이 인게임 저장값을 씀)</summary>
    public static IEnumerable<string> GameArgs(Data d)
    {
        if (!d.Windowed) yield break;
        var (w, h) = Normalize(d);
        yield return "-screen-fullscreen";
        yield return "0";
        yield return "-screen-width";
        yield return w.ToString();
        yield return "-screen-height";
        yield return h.ToString();
    }

    [DllImport("user32.dll")]
    static extern int GetSystemMetrics(int index);
}
