

using AuditLog.BLL.Interfaces;
using Microsoft.Data.SqlClient;
using System.Data;

namespace AuditLog.DAL.Repositories
{
    public class AuditRetentionRepository : IAuditRetentionRepository
    {
        private readonly string _connectionString;

        public AuditRetentionRepository(string connectionString)
        {
            _connectionString = connectionString;
        }

        public async Task<int> ArchiveOlderThanAsync(
            DateTime cutoffUtc,
            CancellationToken cancellationToken,
            string? accountId)
        {
            const string sql = """
            UPDATE dbo.AuditEvents
            SET
                IsArchived = 1,
                ArchivedAtUtc = SYSUTCDATETIME()
            WHERE
                IsArchived = 0
                AND EventTimestampUtc < @CutoffUtc
                AND (@AccountId IS NULL OR AccountId = @AccountId);
            """;

            await using var connection =
                new SqlConnection(_connectionString);

            await using var command =
                new SqlCommand(sql, connection);

            command.Parameters.Add("@CutoffUtc", SqlDbType.DateTime2)
                .Value = cutoffUtc;
            command.Parameters.Add("@AccountId", SqlDbType.NVarChar, 150)
                .Value = (object?)accountId ?? DBNull.Value;

            await connection.OpenAsync(cancellationToken);

            return await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }
}