using System;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;

namespace GhostX.Client
{
    /// <summary>
    /// 게임 밖에서 받은 로그인 (사용자 결정 2026-11-25).
    /// 게임 클라이언트 안에는 로그인·가입 화면이 없다. 로그인·가입은 별도 웹페이지와 런처에서 하고, 런처가 토큰을 넘겨 게임을 실행한다.
    /// 토큰을 얻는 순서:
    ///   1) 런처가 넘긴 토큰: 실행 인자 `--gx-token &lt;jwt&gt;` 또는 환경변수 `GX_TOKEN` (런처는 아직 없음 — 받는 자리만)
    ///   2) 에디터·개발 빌드: 개발 계정 `Automation/config.json` {"email","password"} 로 API 로그인.
    ///      이 파일은 git 에서 빠져 있다. 비밀번호를 코드·문서에 쓰지 않는다.
    ///   3) 둘 다 없으면 실패 (안내 문구)
    /// </summary>
    public static class LaunchAuth
    {
        [Serializable]
        sealed class DevAccount { public string email; public string password; }

        /// <summary>에디터: 프로젝트 폴더/Automation/config.json, 빌드: exe 옆 Automation/config.json</summary>
        public static string DevConfigPath => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Automation", "config.json"));

        public const string MissingMessage = "로그인 정보가 없습니다. 런처로 실행하세요. (개발: Automation/config.json)";

        /// <summary>런처가 넘긴 토큰 (없으면 null)</summary>
        public static string LauncherToken()
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == "--gx-token" && !string.IsNullOrWhiteSpace(args[i + 1])) return args[i + 1].Trim();
            var env = Environment.GetEnvironmentVariable("GX_TOKEN");
            return string.IsNullOrWhiteSpace(env) ? null : env.Trim();
        }

        static bool DevAllowed => Application.isEditor || Debug.isDebugBuild;

        /// <summary>
        /// ApiClient.AccessToken 을 채운다. 이미 있으면 그대로 둔다.
        /// 돌려줌: (성공, 실패 안내 또는 계정 이름)
        /// </summary>
        public static async Task<(bool ok, string message)> AcquireAsync()
        {
            if (!string.IsNullOrEmpty(ApiClient.AccessToken)) return (true, "");

            var launcher = LauncherToken();
            if (launcher != null)
            {
                ApiClient.AccessToken = launcher;
                return (true, "");
            }

            if (!DevAllowed) return (false, MissingMessage);
            DevAccount acc = null;
            try
            {
                if (File.Exists(DevConfigPath)) acc = JsonUtility.FromJson<DevAccount>(File.ReadAllText(DevConfigPath));
            }
            catch (Exception e) { Debug.LogWarning($"[GhostX] {DevConfigPath} 읽기 실패: {e.Message}"); }
            if (acc == null || string.IsNullOrEmpty(acc.email) || string.IsNullOrEmpty(acc.password))
                return (false, MissingMessage);

            var r = await ApiClient.Login(acc.email.Trim(), acc.password);
            if (!r.Ok) return (false, "개발 계정 로그인 실패: " + (r.Error?.Message ?? $"API 서버({ClientConfig.ApiBase})를 확인하세요"));
            ApiClient.AccessToken = r.Value.AccessToken;
            Debug.Log("[GhostX] 개발 계정으로 로그인 (Automation/config.json)");
            return (true, r.Value.Name ?? "");
        }
    }
}
