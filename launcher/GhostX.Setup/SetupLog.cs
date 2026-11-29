using System.IO;
using System.Text;

namespace GhostX.Setup;

/// <summary>설치 · 제거 로그 (한글). 기본 %TEMP%\GhostX_Setup.log, --log 로 바꿈.</summary>
public static class SetupLog
{
    static readonly object Lock = new();
    public static string PathLog { get; set; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "GhostX_Setup.log");

    public static void Write(string level, string message)
    {
        try
        {
            lock (Lock)
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(PathLog)!);
                File.AppendAllText(PathLog, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{level}] {message}{Environment.NewLine}", Encoding.UTF8);
            }
        }
        catch
        {
            // 로그 파일을 못 쓰면 화면 안내로만
        }
    }

    public static void Info(string m) => Write("정보", m);
    public static void Error(string m) => Write("오류", m);
}
