using Dapper;
using MySqlConnector;

namespace GhostX.Server.Core.Db;

/// <summary>
/// MySQL 연결 열기 (Dapper 저장소들이 공유). 연결 문자열은 설정 ConnectionStrings:GhostX
/// (= 환경변수 ConnectionStrings__GhostX). 비밀번호가 들어가므로 appsettings 에 쓰지 말 것 — deploy/dev-env.ps1 이 .env 에서 채움.
/// 쿼리는 전부 Dapper 파라미터(@name)로. 문자열 이어붙이기 금지 (설계 06 §4-7).
/// </summary>
public sealed class GxDb
{
    public const string ConnectionName = "GhostX";

    public string ConnectionString { get; }

    public GxDb(string connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new ArgumentException($"DB 연결 문자열이 비어 있음 (ConnectionStrings:{ConnectionName})", nameof(connectionString));
        ConnectionString = connectionString;
    }

    public async Task<MySqlConnection> OpenAsync(CancellationToken ct = default)
    {
        var c = new MySqlConnection(ConnectionString);
        await c.OpenAsync(ct);
        return c;
    }

    /// <summary>상태 확인용: 접속 여부 + 적용된 마이그레이션 수</summary>
    public async Task<(bool Ok, int Migrations, string? Error)> PingAsync(CancellationToken ct = default)
    {
        try
        {
            await using var c = await OpenAsync(ct);
            var n = await c.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM schemaversions", cancellationToken: ct));
            return (true, n, null);
        }
        catch (Exception ex)
        {
            return (false, 0, ex.Message);
        }
    }
}
