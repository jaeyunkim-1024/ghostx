using System;
using System.IO;
using UnityEngine;

namespace GhostX.Client
{
    /// <summary>
    /// 클라 접속 설정. 게임 서버(TCP) 주소는 API 의 입장 응답(host·port)을 그대로 따른다 — 여기서는 API 주소만 정한다.
    /// API 주소 (DEPLOY 2026-11-30, 사용자 지시 "로컬 api 바라보던 것도 이제 서버로"): 기본 = 운영 서버 <see cref="ProductionApiBase"/>
    ///   (오라클 오사카 VM, Caddy HTTPS — 정상 Let's Encrypt 인증서라 인증서 검사를 끄지 않는다). 에디터 Play · 개발 빌드 · 배포 빌드 모두 같음.
    /// 덮어쓰기 (앞이 우선) — 로컬 서버(127.0.0.1:5000)로 개발할 때:
    ///   1) 실행 인자 `-api http://127.0.0.1:5000` (런처는 늘 `-api &lt;launcher.json apiBase&gt;` 를 넘김)
    ///   2) 환경변수 `GX_API_BASE`
    ///   3) 에디터 · 개발 빌드만: 개발 계정 파일 Automation/config.json 의 "apiBase" (LaunchAuth.DevConfigPath, git 제외 — 에디터용 덮어쓰기는 여기 한 곳)
    /// </summary>
    public static class ClientConfig
    {
        public const string ProductionApiBase = "https://129-225-183-134.sslip.io";
        public const string DefaultApiBase = ProductionApiBase;
        public const string ClientVersion = "W7";

        /// <summary>하트비트 간격 (서버는 30초 무응답이면 끊음)</summary>
        public const float PingInterval = 5f;
        /// <summary>이동 중 전송 주기 10Hz (설계 §3-5 B)</summary>
        public const float MoveSendInterval = 0.1f;
        /// <summary>남의 개체 보간 지연 100ms</summary>
        public const float InterpolationDelay = 0.1f;

        static string _apiBase;

        [Serializable]
        sealed class DevApi { public string apiBase; }

        public static string ApiBase
        {
            get
            {
                if (_apiBase != null) return _apiBase;
                string v = null, from = null;
                var args = Environment.GetCommandLineArgs();
                for (int i = 0; i < args.Length - 1; i++)
                    if (args[i] == "-api" && !string.IsNullOrWhiteSpace(args[i + 1])) { v = args[i + 1]; from = "실행 인자 -api"; }
                if (v == null)
                {
                    var env = Environment.GetEnvironmentVariable("GX_API_BASE");
                    if (!string.IsNullOrWhiteSpace(env)) { v = env; from = "환경변수 GX_API_BASE"; }
                }
                if (v == null && (Application.isEditor || Debug.isDebugBuild))
                {
                    try
                    {
                        var p = LaunchAuth.DevConfigPath;
                        if (File.Exists(p))
                        {
                            var d = JsonUtility.FromJson<DevApi>(File.ReadAllText(p));
                            if (d != null && !string.IsNullOrWhiteSpace(d.apiBase)) { v = d.apiBase; from = "Automation/config.json apiBase"; }
                        }
                    }
                    catch (Exception e) { Debug.LogError($"[GhostX] Automation/config.json 의 apiBase 를 읽지 못함 — 운영 주소를 씀: {e.Message}"); }
                }
                if (v == null) { v = DefaultApiBase; from = "기본값(운영 서버)"; }
                _apiBase = v.Trim().TrimEnd('/');
                Debug.Log($"[GhostX] API 주소 {_apiBase} ({from})");
                return _apiBase;
            }
        }
    }
}
