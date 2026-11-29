using System.IO;

namespace GhostX.Setup;

/// <summary>
/// 실행 인자.
///   설치:  GhostX_Setup.exe [--target &lt;폴더&gt;] [--no-shortcut] [--no-register] [--silent] [--launch] [--log &lt;파일&gt;]
///   제거:  GhostX_Uninstall.exe --uninstall [--silent] [--no-register] [--purge-user] [--log &lt;파일&gt;]
///   (내부) --uninstall-run --dir &lt;설치 폴더&gt; --wait-pid &lt;pid&gt; — 임시 폴더로 복사한 제거 프로그램이 실제 삭제를 함
/// 시험 옵션: --target 으로 scratch 폴더에, --no-shortcut 은 바탕화면 · 시작 메뉴를, --no-register 는 HKCU(제거 항목 · ghostx://)를 건드리지 않음.
/// </summary>
public sealed class SetupOptions
{
    public string? Target;
    public bool NoShortcut;
    public bool NoRegister;
    public bool Silent;
    public bool Launch;
    public bool Uninstall;
    public bool UninstallRun;
    public bool PurgeUser;
    public string? Dir;
    public int WaitPid;
    public string? LogFile;
    public readonly List<string> Unknown = new();

    public static SetupOptions Parse(string[] args)
    {
        var o = new SetupOptions();
        for (int i = 0; i < args.Length; i++)
        {
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} 뒤에 값이 필요합니다.");
            switch (args[i].ToLowerInvariant())
            {
                case "--target": o.Target = Path.GetFullPath(Next()); break;
                case "--no-shortcut": o.NoShortcut = true; break;
                case "--no-register": o.NoRegister = true; break;
                case "--silent": o.Silent = true; break;
                case "--launch": o.Launch = true; break;
                case "--uninstall": o.Uninstall = true; break;
                case "--uninstall-run": o.UninstallRun = true; break;
                case "--purge-user": o.PurgeUser = true; break;
                case "--dir": o.Dir = Path.GetFullPath(Next()); break;
                case "--wait-pid": o.WaitPid = int.Parse(Next()); break;
                case "--log": o.LogFile = Path.GetFullPath(Next()); break;
                default: o.Unknown.Add(args[i]); break;
            }
        }
        return o;
    }

    /// <summary>제거 실행에 넘길 인자 (같은 선택 유지)</summary>
    public IEnumerable<string> ForwardFlags()
    {
        if (Silent) yield return "--silent";
        if (NoRegister) yield return "--no-register";
        if (NoShortcut) yield return "--no-shortcut";
        if (PurgeUser) yield return "--purge-user";
        if (LogFile != null) { yield return "--log"; yield return LogFile; }
    }
}
