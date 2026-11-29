namespace GhostX.Launcher;

/// <summary>
/// 런처 · 릴리스 버전 비교 — SemVer 2.0 (DEPLOY 2026-11-30, 사용자 결정: 버전 = SemVer, 예 0.0.2-beta · 태그 v0.0.2-beta).
/// System.Version 은 "0.0.2-beta" 를 못 읽어서(TryParse 실패) 자기 업데이트가 "릴리스 정보 내용이 올바르지 않습니다" 로 멈췄음 → 이걸로 바꿈.
/// 규칙: 주.부.수 숫자 비교 → 같으면 프리릴리스(-beta 등)가 없는 쪽이 더 새 것 → 둘 다 있으면 점으로 나눈 조각을 차례로
///   (숫자끼리는 수 크기, 글자는 ASCII 순, 숫자 조각 &lt; 글자 조각, 앞이 같으면 조각이 많은 쪽이 새 것). "+빌드정보" 와 앞의 'v' 는 무시.
///   예: 0.0.1-beta &lt; 0.0.2-beta &lt; 0.0.2 &lt; 0.1.0-beta.1 &lt; 0.1.0-beta.2 &lt; 0.1.0-rc.1 &lt; 0.1.0
/// 옛 4자리 형식(0.3.1.0 — 파일 버전)도 앞 세 자리로 읽음.
/// </summary>
public sealed class GxSemVer : IComparable<GxSemVer>
{
    public int Major { get; }
    public int Minor { get; }
    public int Patch { get; }
    /// <summary>프리릴리스 조각 (없으면 빈 배열)</summary>
    public string[] Pre { get; }

    GxSemVer(int major, int minor, int patch, string[] pre) { Major = major; Minor = minor; Patch = patch; Pre = pre; }

    public static readonly GxSemVer Zero = new(0, 0, 0, Array.Empty<string>());

    public static bool TryParse(string? s, out GxSemVer v)
    {
        v = Zero;
        if (string.IsNullOrWhiteSpace(s)) return false;
        s = s.Trim();
        if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase)) s = s[1..];
        var plus = s.IndexOf('+');
        if (plus >= 0) s = s[..plus];
        string core = s, pre = "";
        var dash = s.IndexOf('-');
        if (dash >= 0) { core = s[..dash]; pre = s[(dash + 1)..]; if (pre.Length == 0) return false; }
        var nums = core.Split('.');
        if (nums.Length < 3 || nums.Length > 4) return false;
        var n = new int[3];
        for (int i = 0; i < nums.Length; i++)
        {
            if (nums[i].Length == 0 || !nums[i].All(char.IsAsciiDigit) || !int.TryParse(nums[i], out var x)) return false;
            if (i < 3) n[i] = x;
        }
        var parts = pre.Length == 0 ? Array.Empty<string>() : pre.Split('.');
        if (parts.Any(p => p.Length == 0 || !p.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))) return false;
        v = new GxSemVer(n[0], n[1], n[2], parts);
        return true;
    }

    public int CompareTo(GxSemVer? o)
    {
        if (o is null) return 1;
        int c = Major.CompareTo(o.Major);
        if (c == 0) c = Minor.CompareTo(o.Minor);
        if (c == 0) c = Patch.CompareTo(o.Patch);
        if (c != 0) return c;
        if (Pre.Length == 0 && o.Pre.Length == 0) return 0;
        if (Pre.Length == 0) return 1;     // 0.0.2 > 0.0.2-beta
        if (o.Pre.Length == 0) return -1;
        for (int i = 0; i < Math.Min(Pre.Length, o.Pre.Length); i++)
        {
            string a = Pre[i], b = o.Pre[i];
            bool an = a.All(char.IsAsciiDigit), bn = b.All(char.IsAsciiDigit);
            if (an && bn)
            {
                // 숫자 조각: 길이 → 글자 순 (아주 긴 수도 넘치지 않게)
                var x = a.TrimStart('0'); var y = b.TrimStart('0');
                c = x.Length != y.Length ? x.Length.CompareTo(y.Length) : string.CompareOrdinal(x, y);
            }
            else if (an) c = -1;
            else if (bn) c = 1;
            else c = string.CompareOrdinal(a, b);
            if (c != 0) return c;
        }
        return Pre.Length.CompareTo(o.Pre.Length);
    }

    public bool IsPrerelease => Pre.Length > 0;
    public override string ToString() => $"{Major}.{Minor}.{Patch}" + (Pre.Length > 0 ? "-" + string.Join('.', Pre) : "");
    public override bool Equals(object? obj) => obj is GxSemVer o && CompareTo(o) == 0;
    public override int GetHashCode() => ToString().GetHashCode();

    public static bool operator >(GxSemVer a, GxSemVer b) => a.CompareTo(b) > 0;
    public static bool operator <(GxSemVer a, GxSemVer b) => a.CompareTo(b) < 0;
    public static bool operator >=(GxSemVer a, GxSemVer b) => a.CompareTo(b) >= 0;
    public static bool operator <=(GxSemVer a, GxSemVer b) => a.CompareTo(b) <= 0;
}
