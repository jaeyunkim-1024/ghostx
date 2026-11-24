using System;

namespace GhostX.Client
{
    /// <summary>
    /// 클라 접속 설정. 기본 = 로컬 개발 (API 127.0.0.1:5000). 게임 서버 주소는 API 의 입장 응답(host·port)을 따른다.
    /// 빌드에서는 실행 인자 `-api https://주소` 로 바꿀 수 있다 (VM 배포 W13).
    /// </summary>
    public static class ClientConfig
    {
        public const string DefaultApiBase = "http://127.0.0.1:5000";
        public const string ClientVersion = "W7";

        /// <summary>하트비트 간격 (서버는 30초 무응답이면 끊음)</summary>
        public const float PingInterval = 5f;
        /// <summary>이동 중 전송 주기 10Hz (설계 §3-5 B)</summary>
        public const float MoveSendInterval = 0.1f;
        /// <summary>남의 개체 보간 지연 100ms</summary>
        public const float InterpolationDelay = 0.1f;

        static string _apiBase;

        public static string ApiBase
        {
            get
            {
                if (_apiBase != null) return _apiBase;
                _apiBase = DefaultApiBase;
                var args = Environment.GetCommandLineArgs();
                for (int i = 0; i < args.Length - 1; i++)
                    if (args[i] == "-api") _apiBase = args[i + 1].TrimEnd('/');
                return _apiBase;
            }
        }
    }
}
