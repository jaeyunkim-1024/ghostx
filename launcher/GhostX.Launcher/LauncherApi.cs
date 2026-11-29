using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;

namespace GhostX.Launcher;

/// <summary>
/// 런처가 쓰는 API (server/src/GhostX.Api — AuthEndpoints · Program /health). JSON 은 camelCase.
/// 요청 · 응답 형태는 GhostX.Shared.Api.ApiModels 와 같다(런처는 Shared 를 참조하지 않으므로 필요한 것만 다시 적음).
/// 실패는 서버가 준 한국어 Message 를 그대로, 연결 실패는 이유를 붙여 돌려준다.
/// </summary>
public sealed class LauncherApi
{
    // ---- DTO ----
    public sealed class HealthDb { public bool Ok { get; set; } public int Migrations { get; set; } public string? Error { get; set; } }
    public sealed class Health { public string Status { get; set; } = ""; public int Protocol { get; set; } public string DataVersion { get; set; } = ""; public HealthDb? Db { get; set; } }
    public sealed class EmailCodeResult { public int ExpiresInSeconds { get; set; } }
    public sealed class LoginResult { public string AccessToken { get; set; } = ""; public int ExpiresIn { get; set; } public string Name { get; set; } = ""; }
    sealed class ApiError { public string Code { get; set; } = ""; public string Message { get; set; } = ""; }

    public sealed class Result<T>
    {
        public bool Ok { get; init; }
        public T? Value { get; init; }
        public int Status { get; init; }
        public string Code { get; init; } = "";
        public string Message { get; init; } = "";
    }

    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    readonly HttpClient _http;
    public string BaseUrl { get; }

    public LauncherApi(HttpClient http)
    {
        _http = http;
        BaseUrl = http.BaseAddress?.ToString().TrimEnd('/') ?? "";
    }

    public static LauncherApi Create(string apiBase) =>
        new(new HttpClient { BaseAddress = new Uri(apiBase.TrimEnd('/') + "/"), Timeout = TimeSpan.FromSeconds(10) });

    public Task<Result<Health>> HealthAsync(CancellationToken ct = default) => Send<Health>(HttpMethod.Get, "health", null, ct);

    public Task<Result<EmailCodeResult>> EmailCodeAsync(string email, CancellationToken ct = default) =>
        Send<EmailCodeResult>(HttpMethod.Post, "auth/email-code", new { email }, ct);

    public Task<Result<LoginResult>> RegisterAsync(string email, string code, string password, string name, CancellationToken ct = default) =>
        Send<LoginResult>(HttpMethod.Post, "auth/register", new { email, code, password, name }, ct);

    public Task<Result<LoginResult>> LoginAsync(string email, string password, CancellationToken ct = default) =>
        Send<LoginResult>(HttpMethod.Post, "auth/login", new { email, password }, ct);

    async Task<Result<T>> Send<T>(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        HttpResponseMessage res;
        try
        {
            using var req = new HttpRequestMessage(method, path);
            if (body != null) req.Content = JsonContent.Create(body, options: Json);
            res = await _http.SendAsync(req, ct);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return Fail<T>(0, "timeout", $"서버 응답 시간이 초과됐습니다 ({BaseUrl}).");
        }
        catch (HttpRequestException e)
        {
            return Fail<T>(0, "connect", $"서버에 연결할 수 없습니다 ({BaseUrl}). 서버가 켜져 있는지 확인해 주세요. [{e.Message}]");
        }

        using (res)
        {
            var text = await res.Content.ReadAsStringAsync(ct);
            if (res.IsSuccessStatusCode)
            {
                try
                {
                    var v = JsonSerializer.Deserialize<T>(text, Json);
                    if (v == null) return Fail<T>((int)res.StatusCode, "bad_response", "서버 응답이 비어 있습니다.");
                    return new Result<T> { Ok = true, Value = v, Status = (int)res.StatusCode };
                }
                catch (JsonException e)
                {
                    return Fail<T>((int)res.StatusCode, "bad_response", $"서버 응답을 읽지 못했습니다: {e.Message}");
                }
            }

            ApiError? err = null;
            try { err = JsonSerializer.Deserialize<ApiError>(text, Json); } catch (JsonException) { }
            if (err != null && !string.IsNullOrWhiteSpace(err.Message))
                return Fail<T>((int)res.StatusCode, err.Code, err.Message);
            return Fail<T>((int)res.StatusCode, "http", $"서버 오류 (HTTP {(int)res.StatusCode}).");
        }
    }

    static Result<T> Fail<T>(int status, string code, string message) => new() { Ok = false, Status = status, Code = code, Message = message };
}
