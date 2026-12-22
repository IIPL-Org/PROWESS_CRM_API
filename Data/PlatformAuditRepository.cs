using System.Data;
using Microsoft.Data.SqlClient;
using PROWESS_CRM.Models;

namespace PROWESS_CRM.Data
{
    public interface IPlatformAuditRepository
    {
        Task LogAsync(string entityType, string entityId, string action, string? beforeJson, string? afterJson, int? userId, string? userName, CancellationToken cancellationToken = default);
        Task<IEnumerable<SubscriptionAuditItemDto>> GetByEntityAsync(string entityType, string entityId, int limit = 50, CancellationToken cancellationToken = default);
    }

    public class PlatformAuditRepository : IPlatformAuditRepository
    {
        private readonly IDbConnectionFactory _connectionFactory;

        public PlatformAuditRepository(IDbConnectionFactory connectionFactory)
        {
            _connectionFactory = connectionFactory;
        }

        public async Task LogAsync(
            string entityType,
            string entityId,
            string action,
            string? beforeJson,
            string? afterJson,
            int? userId,
            string? userName,
            CancellationToken cancellationToken = default)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var cmd = (SqlCommand)conn.CreateCommand();
            cmd.CommandText = @"
                IF OBJECT_ID(N'[dbo].[Platform_Audit_Log]', N'U') IS NOT NULL
                BEGIN
                    INSERT INTO dbo.Platform_Audit_Log
                        (Entity_Type, Entity_Id, Action, Before_Json, After_Json, Performed_By_User_Id, Performed_By_Name, Performed_At)
                    VALUES
                        (@EntityType, @EntityId, @Action, @BeforeJson, @AfterJson, @UserId, @UserName, GETUTCDATE());
                END";

            cmd.Parameters.AddWithValue("@EntityType", entityType);
            cmd.Parameters.AddWithValue("@EntityId", entityId);
            cmd.Parameters.AddWithValue("@Action", action);
            cmd.Parameters.AddWithValue("@BeforeJson", (object?)beforeJson ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@AfterJson", (object?)afterJson ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@UserId", (object?)userId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@UserName", (object?)userName ?? DBNull.Value);

            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        public async Task<IEnumerable<SubscriptionAuditItemDto>> GetByEntityAsync(string entityType, string entityId, int limit = 50, CancellationToken cancellationToken = default)
        {
            var list = new List<SubscriptionAuditItemDto>();
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var cmd = (SqlCommand)conn.CreateCommand();
            cmd.CommandText = @"
                IF OBJECT_ID(N'[dbo].[Platform_Audit_Log]', N'U') IS NOT NULL
                BEGIN
                    SELECT TOP (@Limit)
                        Audit_Id, Action, Before_Json, After_Json, Performed_By_Name, Performed_At
                    FROM dbo.Platform_Audit_Log
                    WHERE Entity_Type = @EntityType AND Entity_Id = @EntityId
                    ORDER BY Performed_At DESC;
                END";

            cmd.Parameters.AddWithValue("@Limit", limit);
            cmd.Parameters.AddWithValue("@EntityType", entityType);
            cmd.Parameters.AddWithValue("@EntityId", entityId);

            using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                list.Add(new SubscriptionAuditItemDto
                {
                    AuditId = Convert.ToInt64(reader["Audit_Id"]),
                    Action = reader["Action"]?.ToString() ?? string.Empty,
                    BeforeJson = reader["Before_Json"] == DBNull.Value ? null : reader["Before_Json"]?.ToString(),
                    AfterJson = reader["After_Json"] == DBNull.Value ? null : reader["After_Json"]?.ToString(),
                    PerformedByName = reader["Performed_By_Name"] == DBNull.Value ? "System" : reader["Performed_By_Name"]?.ToString(),
                    PerformedAt = Convert.ToDateTime(reader["Performed_At"])
                });
            }

            return list;
        }
    }
}
