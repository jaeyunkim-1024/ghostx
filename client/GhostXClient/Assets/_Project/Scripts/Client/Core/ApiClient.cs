using System;
using System.Text;
using System.Threading.Tasks;
using GhostX.Shared.Api;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using UnityEngine;
using UnityEngine.Networking;

namespace GhostX.Client
{
    /// <summary>API 호출 결과: 성공이면 Value, 실패면 Error (서버의 ApiError 그대로, 네트워크 오류는 code "network")</summary>
    public sealed class ApiResult<T>
    {
        public T Value;
        public ApiError Error;
        public long Status;
        public bool Ok => Error == null;
    }

    /// <summary>
    /// REST API (설계 06 §3-2). Shared 의 요청·응답 클래스를 camelCase JSON 으로 주고받는다.
    /// await 는 Unity 메인 스레드로 돌아온다 (UnitySynchronizationContext).
    /// </summary>
    public static class ApiClient
    {
        public static string AccessToken { get; set; }

        static readonly JsonSerializerSettings Json = new JsonSerializerSettings
        {
            ContractResolver = new CamelCasePropertyNamesContractResolver(),
            NullValueHandling = NullValueHandling.Ignore,
        };

        public static Task<ApiResult<object>> SendEmailCode(string email) =>
            Send<object>("POST", "/auth/email-code", new EmailCodeRequest { Email = email });

        public static Task<ApiResult<LoginResponse>> Register(RegisterRequest req) =>
            Send<LoginResponse>("POST", "/auth/register", req);

        public static Task<ApiResult<LoginResponse>> Login(string email, string password) =>
            Send<LoginResponse>("POST", "/auth/login", new LoginRequest { Email = email, Password = password });

        public static Task<ApiResult<CharacterListResponse>> ListCharacters() =>
            Send<CharacterListResponse>("GET", "/characters", null);

        public static Task<ApiResult<CharacterSummary>> CreateCharacter(CreateCharacterRequest req) =>
            Send<CharacterSummary>("POST", "/characters", req);

        public static Task<ApiResult<object>> DeleteCharacter(long id) =>
            Send<object>("DELETE", $"/characters/{id}", null);

        public static Task<ApiResult<EnterResponse>> Enter(long id) =>
            Send<EnterResponse>("POST", $"/characters/{id}/enter", null);

        /// <summary>피드백 글 등록 응답 (API FeedbackEndpoints.CreateForm 201 {id})</summary>
        public sealed class FeedbackCreated { public long Id { get; set; } }

        /// <summary>
        /// 인게임 리포트 (사용자 요청 2026-12-04): 피드백 게시판 QA 글 + 스크린샷 1장 (API POST /feedback/form, multipart — 마이그레이션 037).
        /// token = 게임 서버가 지금 세션으로 새로 내준 액세스 토큰 (NetPump.RequestApiTokenAsync — 런처 토큰은 1시간이라 만료됐을 수 있음).
        /// 몇백 KB 를 보내므로 시간 제한 60초
        /// </summary>
        public static async Task<ApiResult<FeedbackCreated>> PostFeedbackReport(string token, string title, string body, byte[] jpg)
        {
            var form = new WWWForm();
            form.AddField("title", title, Encoding.UTF8);
            form.AddField("body", body, Encoding.UTF8);
            form.AddField("category", "0");   // 0 = QA (API FeedbackEndpoints.CategoryQa)
            form.AddBinaryData("images", jpg, "report.jpg", "image/jpeg");
            using (var req = UnityWebRequest.Post(ClientConfig.ApiBase + "/feedback/form", form))
            {
                req.downloadHandler = new DownloadHandlerBuffer();
                req.SetRequestHeader("Authorization", "Bearer " + token);
                req.timeout = 60;
                return await Run<FeedbackCreated>(req, "POST", "/feedback/form");
            }
        }

        static async Task<ApiResult<T>> Send<T>(string method, string path, object body)
        {
            var url = ClientConfig.ApiBase + path;
            using (var req = new UnityWebRequest(url, method))
            {
                req.downloadHandler = new DownloadHandlerBuffer();
                if (body != null)
                {
                    req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(body, Json)));
                    req.SetRequestHeader("Content-Type", "application/json; charset=utf-8");
                }
                if (!string.IsNullOrEmpty(AccessToken)) req.SetRequestHeader("Authorization", "Bearer " + AccessToken);
                req.timeout = 15;
                return await Run<T>(req, method, path);
            }
        }

        /// <summary>보내고 기다린 뒤 결과 해석 (JSON · multipart 공용)</summary>
        static async Task<ApiResult<T>> Run<T>(UnityWebRequest req, string method, string path)
        {
            {
                var tcs = new TaskCompletionSource<bool>();
                req.SendWebRequest().completed += _ => tcs.TrySetResult(true);
                await tcs.Task;

                var result = new ApiResult<T> { Status = req.responseCode };
                var text = req.downloadHandler?.text;
                if (req.result == UnityWebRequest.Result.ConnectionError || req.result == UnityWebRequest.Result.DataProcessingError)
                {
                    result.Error = new ApiError { Code = "network", Message = $"서버에 연결할 수 없습니다. ({req.error})" };
                    return result;
                }
                if (req.responseCode >= 200 && req.responseCode < 300)
                {
                    try
                    {
                        if (!string.IsNullOrEmpty(text) && typeof(T) != typeof(object))
                            result.Value = JsonConvert.DeserializeObject<T>(text, Json);
                    }
                    catch (Exception e)
                    {
                        result.Error = new ApiError { Code = "parse", Message = "서버 응답을 읽지 못했습니다." };
                        Debug.LogWarning($"[GhostX] API 응답 해석 실패 {method} {path}: {e.Message}");
                    }
                    return result;
                }
                ApiError err = null;
                try { if (!string.IsNullOrEmpty(text)) err = JsonConvert.DeserializeObject<ApiError>(text, Json); } catch { }
                result.Error = err != null && !string.IsNullOrEmpty(err.Message)
                    ? err
                    : new ApiError { Code = "http_" + req.responseCode, Message = $"요청이 실패했습니다. (HTTP {req.responseCode})" };
                return result;
            }
        }
    }
}
