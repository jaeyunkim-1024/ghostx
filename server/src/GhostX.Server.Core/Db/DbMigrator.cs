using System.Reflection;
using DbUp;
using DbUp.Engine.Output;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using MySqlConnector;

namespace GhostX.Server.Core.Db;

/// <summary>
/// DB 스키마 마이그레이션 (설계 06 §2-4). deploy/db/migrations/NNN_*.sql 을 이 어셈블리에 넣어 두고 DbUp 으로 적용.
/// API·게임 서버가 시작할 때 부른다. 둘이 동시에 떠도 MySQL GET_LOCK 으로 한 쪽만 적용.
/// 이미 적용한 파일은 고치지 말 것 — 바꿀 일은 새 번호 파일로.
/// </summary>
public static class DbMigrator
{
    public const string ResourcePrefix = "GhostX.Migrations.";
    const string LockName = "ghostx_migrate";

    public sealed record Result(bool Ok, IReadOnlyList<string> Applied, string? Error);

    /// <summary>어셈블리에 든 마이그레이션 파일 이름 (번호 순)</summary>
    public static IReadOnlyList<string> Scripts() =>
        typeof(DbMigrator).Assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal) && n.EndsWith(".sql", StringComparison.Ordinal))
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList();

    public static Result Upgrade(string connectionString, ILogger? logger = null)
    {
        logger ??= NullLogger.Instance;
        try
        {
            using var lockConn = new MySqlConnection(connectionString);
            lockConn.Open();
            using (var cmd = new MySqlCommand($"SELECT GET_LOCK('{LockName}', 60)", lockConn))
            {
                if (Convert.ToInt32(cmd.ExecuteScalar()) != 1)
                    return new Result(false, Array.Empty<string>(), "마이그레이션 잠금을 60초 안에 얻지 못함 (다른 서버가 적용 중?)");
            }
            try
            {
                var engine = DeployChanges.To
                    .MySqlDatabase(connectionString)
                    .WithScriptsEmbeddedInAssembly(typeof(DbMigrator).Assembly, n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal))
                    .LogTo(new LoggerAdapter(logger))
                    .Build();

                var r = engine.PerformUpgrade();
                var applied = r.Scripts.Select(s => s.Name).ToList();
                if (!r.Successful)
                    return new Result(false, applied, $"{r.ErrorScript?.Name}: {r.Error?.Message}");
                if (applied.Count > 0) logger.LogInformation("DB 마이그레이션 적용: {Scripts}", string.Join(", ", applied));
                else logger.LogInformation("DB 스키마 최신 (적용할 마이그레이션 없음)");
                return new Result(true, applied, null);
            }
            finally
            {
                using var rel = new MySqlCommand($"SELECT RELEASE_LOCK('{LockName}')", lockConn);
                rel.ExecuteScalar();
            }
        }
        catch (Exception ex)
        {
            return new Result(false, Array.Empty<string>(), ex.Message);
        }
    }

    sealed class LoggerAdapter : IUpgradeLog
    {
        readonly ILogger _l;
        public LoggerAdapter(ILogger l) => _l = l;
        public void LogTrace(string format, params object[] args) => _l.LogTrace(format, args);
        public void LogDebug(string format, params object[] args) => _l.LogDebug(format, args);
        public void LogInformation(string format, params object[] args) => _l.LogInformation(format, args);
        public void LogWarning(string format, params object[] args) => _l.LogWarning(format, args);
        public void LogError(string format, params object[] args) => _l.LogError(format, args);
        public void LogError(Exception ex, string format, params object[] args) => _l.LogError(ex, format, args);
    }
}
