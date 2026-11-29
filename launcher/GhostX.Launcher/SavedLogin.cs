using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace GhostX.Launcher;

/// <summary>
/// 로그인 유지 — %LOCALAPPDATA%\GhostX\Launcher\login.dat.
/// API 에 갱신 토큰이 없으므로(액세스 토큰 1시간, GxTokens) 이메일 · 비밀번호를 Windows DPAPI(현재 사용자)로 암호화해 두고
/// 런처를 켤 때 다시 로그인한다. 다른 PC · 다른 Windows 계정에서는 풀리지 않는다. 로그인 유지를 끄면 이메일만 기억.
/// </summary>
public static class SavedLogin
{
    public sealed class Data
    {
        public string Email { get; set; } = "";
        public bool Remember { get; set; }
        /// <summary>DPAPI 로 암호화한 비밀번호 (Base64). Remember 가 꺼져 있으면 빈 값</summary>
        public string Secret { get; set; } = "";
    }

    static string PathDat => Path.Combine(LauncherEnv.UserDir, "login.dat");
    static readonly byte[] Entropy = Encoding.UTF8.GetBytes("GhostX.Launcher.v1");

    public static Data? Load()
    {
        try
        {
            if (!File.Exists(PathDat)) return null;
            return JsonSerializer.Deserialize<Data>(File.ReadAllText(PathDat, Encoding.UTF8));
        }
        catch (Exception e)
        {
            LauncherEnv.Error($"저장된 로그인 정보를 읽지 못함: {e.Message}");
            return null;
        }
    }

    public static string? UnprotectPassword(Data d)
    {
        if (!d.Remember || string.IsNullOrEmpty(d.Secret)) return null;
        try
        {
            var raw = ProtectedData.Unprotect(Convert.FromBase64String(d.Secret), Entropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(raw);
        }
        catch (Exception e)
        {
            LauncherEnv.Error($"저장된 비밀번호를 풀지 못함 (다른 PC/계정에서 만든 파일?): {e.Message}");
            return null;
        }
    }

    public static void Save(string email, bool remember, string? password)
    {
        try
        {
            Directory.CreateDirectory(LauncherEnv.UserDir);
            var d = new Data { Email = email, Remember = remember && password != null };
            if (d.Remember)
                d.Secret = Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(password!), Entropy, DataProtectionScope.CurrentUser));
            File.WriteAllText(PathDat, JsonSerializer.Serialize(d), Encoding.UTF8);
        }
        catch (Exception e)
        {
            LauncherEnv.Error($"로그인 정보 저장 실패: {e.Message}");
        }
    }

    /// <summary>로그아웃: 비밀번호는 지우고 이메일만 남김</summary>
    public static void ForgetPassword()
    {
        var d = Load();
        if (d != null) Save(d.Email, false, null);
    }
}
