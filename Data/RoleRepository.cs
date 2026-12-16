using System.Data;
using PROWESS_CRM.Models;

namespace PROWESS_CRM.Data
{
    public interface IRoleRepository
    {
        Task<IEnumerable<RoleMaster>> GetAllRolesAsync(bool activeOnly = false);
        Task<RoleMaster?> GetByIdAsync(int roleId);
        Task<RoleMaster?> GetByCodeOrNameAsync(string identifier);
        Task<RoleMaster> CreateRoleAsync(RoleMaster role);
        Task<bool> UpdateRoleAsync(RoleMaster role);
    }

    public class RoleRepository : IRoleRepository
    {
        private readonly IDbConnectionFactory _connectionFactory;

        public RoleRepository(IDbConnectionFactory connectionFactory)
        {
            _connectionFactory = connectionFactory;
        }

        public async Task<IEnumerable<RoleMaster>> GetAllRolesAsync(bool activeOnly = false)
        {
            var list = new List<RoleMaster>();
            using var conn = await _connectionFactory.CreateConnectionAsync();
            using var cmd = conn.CreateCommand();

            cmd.CommandText = activeOnly
                ? "SELECT RoleId, RoleCode, RoleName, Description, BadgeColor, IsActive, CreatedAt FROM dbo.RoleMaster WHERE IsActive = 1 ORDER BY RoleId ASC;"
                : "SELECT RoleId, RoleCode, RoleName, Description, BadgeColor, IsActive, CreatedAt FROM dbo.RoleMaster ORDER BY RoleId ASC;";

            using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                list.Add(MapRoleFromReader(reader));
            }

            return list;
        }

        public async Task<RoleMaster?> GetByIdAsync(int roleId)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync();
            using var cmd = conn.CreateCommand();

            cmd.CommandText = "SELECT RoleId, RoleCode, RoleName, Description, BadgeColor, IsActive, CreatedAt FROM dbo.RoleMaster WHERE RoleId = @RoleId;";
            AddParam(cmd, "@RoleId", roleId);

            using var reader = await cmd.ExecuteReaderAsync();
            if (await reader.ReadAsync())
            {
                return MapRoleFromReader(reader);
            }

            return null;
        }

        public async Task<RoleMaster?> GetByCodeOrNameAsync(string identifier)
        {
            if (string.IsNullOrWhiteSpace(identifier)) return null;

            using var conn = await _connectionFactory.CreateConnectionAsync();
            using var cmd = conn.CreateCommand();

            cmd.CommandText = @"
                SELECT TOP 1 RoleId, RoleCode, RoleName, Description, BadgeColor, IsActive, CreatedAt
                FROM dbo.RoleMaster
                WHERE LOWER(LTRIM(RTRIM(RoleCode))) = LOWER(LTRIM(RTRIM(@Id)))
                   OR LOWER(LTRIM(RTRIM(RoleName))) = LOWER(LTRIM(RTRIM(@Id)));";
            AddParam(cmd, "@Id", identifier);

            using var reader = await cmd.ExecuteReaderAsync();
            if (await reader.ReadAsync())
            {
                return MapRoleFromReader(reader);
            }

            return null;
        }

        public async Task<RoleMaster> CreateRoleAsync(RoleMaster role)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync();
            using var cmd = conn.CreateCommand();

            string normalizedCode = string.IsNullOrWhiteSpace(role.RoleCode)
                ? role.RoleName.Trim().ToUpperInvariant().Replace(" ", "_")
                : role.RoleCode.Trim().ToUpperInvariant();

            cmd.CommandText = @"
                INSERT INTO dbo.RoleMaster (RoleCode, RoleName, Description, BadgeColor, IsActive, CreatedAt)
                VALUES (@RoleCode, @RoleName, @Description, @BadgeColor, @IsActive, GETUTCDATE());
                SELECT SCOPE_IDENTITY();";

            AddParam(cmd, "@RoleCode", normalizedCode);
            AddParam(cmd, "@RoleName", role.RoleName.Trim());
            AddParam(cmd, "@Description", (object?)role.Description?.Trim() ?? DBNull.Value);
            AddParam(cmd, "@BadgeColor", string.IsNullOrWhiteSpace(role.BadgeColor) ? "badge-indigo" : role.BadgeColor.Trim());
            AddParam(cmd, "@IsActive", role.IsActive ? 1 : 0);

            var scalar = await cmd.ExecuteScalarAsync();
            role.RoleId = Convert.ToInt32(scalar);
            role.RoleCode = normalizedCode;
            return role;
        }

        public async Task<bool> UpdateRoleAsync(RoleMaster role)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync();
            using var cmd = conn.CreateCommand();

            string normalizedCode = string.IsNullOrWhiteSpace(role.RoleCode)
                ? role.RoleName.Trim().ToUpperInvariant().Replace(" ", "_")
                : role.RoleCode.Trim().ToUpperInvariant();

            cmd.CommandText = @"
                UPDATE dbo.RoleMaster
                SET RoleCode = @RoleCode,
                    RoleName = @RoleName,
                    Description = @Description,
                    BadgeColor = @BadgeColor,
                    IsActive = @IsActive
                WHERE RoleId = @RoleId;";

            AddParam(cmd, "@RoleId", role.RoleId);
            AddParam(cmd, "@RoleCode", normalizedCode);
            AddParam(cmd, "@RoleName", role.RoleName.Trim());
            AddParam(cmd, "@Description", (object?)role.Description?.Trim() ?? DBNull.Value);
            AddParam(cmd, "@BadgeColor", string.IsNullOrWhiteSpace(role.BadgeColor) ? "badge-indigo" : role.BadgeColor.Trim());
            AddParam(cmd, "@IsActive", role.IsActive ? 1 : 0);

            int rows = await cmd.ExecuteNonQueryAsync();
            return rows > 0;
        }

        private static void AddParam(IDbCommand cmd, string name, object val)
        {
            var p = cmd.CreateParameter();
            p.ParameterName = name;
            p.Value = val ?? DBNull.Value;
            cmd.Parameters.Add(p);
        }

        private static RoleMaster MapRoleFromReader(IDataRecord r)
        {
            return new RoleMaster
            {
                RoleId = Convert.ToInt32(r["RoleId"]),
                RoleCode = r["RoleCode"]?.ToString() ?? string.Empty,
                RoleName = r["RoleName"]?.ToString() ?? string.Empty,
                Description = r["Description"] == DBNull.Value ? null : r["Description"]?.ToString(),
                BadgeColor = r["BadgeColor"] == DBNull.Value ? "badge-indigo" : r["BadgeColor"]?.ToString(),
                IsActive = r["IsActive"] != DBNull.Value && Convert.ToBoolean(r["IsActive"]),
                CreatedAt = r["CreatedAt"] == DBNull.Value ? DateTime.UtcNow : Convert.ToDateTime(r["CreatedAt"])
            };
        }
    }
}
