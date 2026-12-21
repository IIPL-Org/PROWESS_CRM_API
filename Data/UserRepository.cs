using System.Data;
using Microsoft.Data.SqlClient;
using PROWESS_CRM.Models;

namespace PROWESS_CRM.Data
{
    public interface IUserRepository
    {
        Task<UserMaster?> GetByUsernameOrEmailAsync(string identifier);
        Task UpdateLastLoginAsync(int userId);
        Task<UserMaster?> GetByIdAsync(int userId);
        Task<IEnumerable<UserMaster>> GetAllUsersAsync();
        Task<UserMaster> CreateUserAsync(UserMaster user);
        Task<bool> UpdateUserAsync(UserMaster user);
    }

    public class UserRepository : IUserRepository
    {
        private readonly IDbConnectionFactory _connectionFactory;

        public UserRepository(IDbConnectionFactory connectionFactory)
        {
            _connectionFactory = connectionFactory;
        }

        public async Task<UserMaster?> GetByUsernameOrEmailAsync(string identifier)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync();
            using var cmd = conn.CreateCommand();

            // Uses SQL DecryptByPassPhrase to automatically decrypt SQL-encrypted PasswordHash binary values, handling both VARCHAR and UTF-16 NVARCHAR storage
            cmd.CommandText = @"
                SELECT TOP 1 
                    u.UserId, 
                    u.Username, 
                    u.Email, 
                    ISNULL(
                        CASE 
                            WHEN CHARINDEX(CHAR(0), CAST(DecryptByPassPhrase('PayrollCRM_SecretKey_2026', u.PasswordHash) AS VARCHAR(500))) > 0
                            THEN CAST(DecryptByPassPhrase('PayrollCRM_SecretKey_2026', u.PasswordHash) AS NVARCHAR(500))
                            ELSE CAST(DecryptByPassPhrase('PayrollCRM_SecretKey_2026', u.PasswordHash) AS VARCHAR(500))
                        END,
                        CAST(u.PasswordHash AS NVARCHAR(500))
                    ) AS PasswordHash,
                    u.FullName, 
                    u.RoleId,
                    r.RoleCode,
                    COALESCE(r.RoleName, u.Role) AS Role,
                    u.IsActive, 
                    u.CreatedAt, 
                    u.LastLoginAt, 
                    u.LastLoginAt AS LastLogin,
                    (SELECT STRING_AGG(CAST(up.Product_Id AS VARCHAR(10)), ',') FROM dbo.User_Products up WHERE up.User_Id = u.UserId) AS AssignedProductIds,
                    (SELECT TOP 1 up.Product_Id FROM dbo.User_Products up WHERE up.User_Id = u.UserId AND up.Is_Default = 1) AS DefaultProductId,
                    (SELECT STRING_AGG(CAST(ur.RoleId AS VARCHAR(10)), ',') FROM dbo.User_Roles ur WHERE ur.UserId = u.UserId) AS AssignedRoleIds,
                    (SELECT STRING_AGG(rm.RoleCode, ',') FROM dbo.User_Roles ur INNER JOIN dbo.RoleMaster rm ON ur.RoleId = rm.RoleId WHERE ur.UserId = u.UserId) AS AssignedRoleCodes,
                    (SELECT STRING_AGG(rm.RoleName, ',') FROM dbo.User_Roles ur INNER JOIN dbo.RoleMaster rm ON ur.RoleId = rm.RoleId WHERE ur.UserId = u.UserId) AS AssignedRoleNames
                FROM dbo.UserMaster u
                LEFT JOIN dbo.RoleMaster r ON u.RoleId = r.RoleId
                WHERE (u.Username = @Id OR u.Email = @Id) AND u.IsActive = 1;";

            var param = cmd.CreateParameter();
            param.ParameterName = "@Id";
            param.Value = identifier;
            cmd.Parameters.Add(param);

            using var reader = await cmd.ExecuteReaderAsync();
            if (await reader.ReadAsync())
            {
                return MapUserFromReader(reader);
            }

            return null;
        }

        public async Task<UserMaster?> GetByIdAsync(int userId)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync();
            bool useSuites = await HasUserSuitesTableAsync(conn);
            string suiteSelect = useSuites
                ? @"(SELECT STRING_AGG(CAST(us.Suite_Id AS VARCHAR(10)), ',') FROM dbo.User_Suites us WHERE us.User_Id = u.UserId) AS AssignedProductIds,
                    (SELECT TOP 1 us.Suite_Id FROM dbo.User_Suites us WHERE us.User_Id = u.UserId AND us.Is_Default = 1) AS DefaultProductId,"
                : @"(SELECT STRING_AGG(CAST(up.Product_Id AS VARCHAR(10)), ',') FROM dbo.User_Products up WHERE up.User_Id = u.UserId) AS AssignedProductIds,
                    (SELECT TOP 1 up.Product_Id FROM dbo.User_Products up WHERE up.User_Id = u.UserId AND up.Is_Default = 1) AS DefaultProductId,";

            using var cmd = conn.CreateCommand();
            cmd.CommandText = $@"
                SELECT 
                    u.UserId, 
                    u.Username, 
                    u.Email, 
                    ISNULL(
                        CASE 
                            WHEN CHARINDEX(CHAR(0), CAST(DecryptByPassPhrase('PayrollCRM_SecretKey_2026', u.PasswordHash) AS VARCHAR(500))) > 0
                            THEN CAST(DecryptByPassPhrase('PayrollCRM_SecretKey_2026', u.PasswordHash) AS NVARCHAR(500))
                            ELSE CAST(DecryptByPassPhrase('PayrollCRM_SecretKey_2026', u.PasswordHash) AS VARCHAR(500))
                        END,
                        CAST(u.PasswordHash AS NVARCHAR(500))
                    ) AS PasswordHash,
                    u.FullName, 
                    u.RoleId,
                    r.RoleCode,
                    COALESCE(r.RoleName, u.Role) AS Role,
                    u.IsActive, 
                    u.CreatedAt, 
                    u.LastLoginAt, 
                    u.LastLoginAt AS LastLogin,
                    {suiteSelect}
                    (SELECT STRING_AGG(CAST(ur.RoleId AS VARCHAR(10)), ',') FROM dbo.User_Roles ur WHERE ur.UserId = u.UserId) AS AssignedRoleIds,
                    (SELECT STRING_AGG(rm.RoleCode, ',') FROM dbo.User_Roles ur INNER JOIN dbo.RoleMaster rm ON ur.RoleId = rm.RoleId WHERE ur.UserId = u.UserId) AS AssignedRoleCodes,
                    (SELECT STRING_AGG(rm.RoleName, ',') FROM dbo.User_Roles ur INNER JOIN dbo.RoleMaster rm ON ur.RoleId = rm.RoleId WHERE ur.UserId = u.UserId) AS AssignedRoleNames
                FROM dbo.UserMaster u
                LEFT JOIN dbo.RoleMaster r ON u.RoleId = r.RoleId
                WHERE u.UserId = @UserId;";

            var param = cmd.CreateParameter();
            param.ParameterName = "@UserId";
            param.Value = userId;
            cmd.Parameters.Add(param);

            using var reader = await cmd.ExecuteReaderAsync();
            if (await reader.ReadAsync())
            {
                return MapUserFromReader(reader);
            }

            return null;
        }

        public async Task UpdateLastLoginAsync(int userId)
        {
            try
            {
                using var conn = await _connectionFactory.CreateConnectionAsync();
                using var cmd = conn.CreateCommand();

                cmd.CommandText = "UPDATE dbo.UserMaster SET LastLoginAt = GETUTCDATE() WHERE UserId = @UserId;";

                var param = cmd.CreateParameter();
                param.ParameterName = "@UserId";
                param.Value = userId;
                cmd.Parameters.Add(param);

                await cmd.ExecuteNonQueryAsync();
            }
            catch
            {
                // Non-critical background update
            }
        }

        public async Task<IEnumerable<UserMaster>> GetAllUsersAsync()
        {
            var list = new List<UserMaster>();
            using var conn = await _connectionFactory.CreateConnectionAsync();
            bool useSuites = await HasUserSuitesTableAsync(conn);
            string suiteSelect = useSuites
                ? @"(SELECT STRING_AGG(CAST(us.Suite_Id AS VARCHAR(10)), ',') FROM dbo.User_Suites us WHERE us.User_Id = u.UserId) AS AssignedProductIds,
                    (SELECT TOP 1 us.Suite_Id FROM dbo.User_Suites us WHERE us.User_Id = u.UserId AND us.Is_Default = 1) AS DefaultProductId,"
                : @"(SELECT STRING_AGG(CAST(up.Product_Id AS VARCHAR(10)), ',') FROM dbo.User_Products up WHERE up.User_Id = u.UserId) AS AssignedProductIds,
                    (SELECT TOP 1 up.Product_Id FROM dbo.User_Products up WHERE up.User_Id = u.UserId AND up.Is_Default = 1) AS DefaultProductId,";

            using var cmd = conn.CreateCommand();
            cmd.CommandText = $@"
                SELECT 
                    u.UserId, 
                    u.Username, 
                    u.Email, 
                    ISNULL(
                        CASE 
                            WHEN CHARINDEX(CHAR(0), CAST(DecryptByPassPhrase('PayrollCRM_SecretKey_2026', u.PasswordHash) AS VARCHAR(500))) > 0
                            THEN CAST(DecryptByPassPhrase('PayrollCRM_SecretKey_2026', u.PasswordHash) AS NVARCHAR(500))
                            ELSE CAST(DecryptByPassPhrase('PayrollCRM_SecretKey_2026', u.PasswordHash) AS VARCHAR(500))
                        END,
                        CAST(u.PasswordHash AS NVARCHAR(500))
                    ) AS PasswordHash,
                    u.FullName, 
                    u.RoleId,
                    r.RoleCode,
                    COALESCE(r.RoleName, u.Role) AS Role,
                    u.IsActive, 
                    u.CreatedAt, 
                    u.LastLoginAt, 
                    u.LastLoginAt AS LastLogin,
                    {suiteSelect}
                    (SELECT STRING_AGG(CAST(ur.RoleId AS VARCHAR(10)), ',') FROM dbo.User_Roles ur WHERE ur.UserId = u.UserId) AS AssignedRoleIds,
                    (SELECT STRING_AGG(rm.RoleCode, ',') FROM dbo.User_Roles ur INNER JOIN dbo.RoleMaster rm ON ur.RoleId = rm.RoleId WHERE ur.UserId = u.UserId) AS AssignedRoleCodes,
                    (SELECT STRING_AGG(rm.RoleName, ',') FROM dbo.User_Roles ur INNER JOIN dbo.RoleMaster rm ON ur.RoleId = rm.RoleId WHERE ur.UserId = u.UserId) AS AssignedRoleNames
                FROM dbo.UserMaster u
                LEFT JOIN dbo.RoleMaster r ON u.RoleId = r.RoleId
                ORDER BY u.UserId DESC;";

            using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                list.Add(MapUserFromReader(reader));
            }

            return list;
        }

        public async Task<UserMaster> CreateUserAsync(UserMaster user)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync();
            await ResolveUserRoleAsync(conn, user);

            using var cmd = conn.CreateCommand();

            cmd.CommandText = @"
                INSERT INTO dbo.UserMaster (Username, Email, PasswordHash, FullName, Role, RoleId, IsActive, CreatedAt)
                VALUES (@Username, @Email, EncryptByPassPhrase('PayrollCRM_SecretKey_2026', CAST(@PasswordHash AS VARCHAR(500))), @FullName, @Role, @RoleId, @IsActive, GETUTCDATE());
                SELECT SCOPE_IDENTITY();";

            AddParam(cmd, "@Username", user.Username);
            AddParam(cmd, "@Email", user.Email);
            AddParam(cmd, "@PasswordHash", string.IsNullOrEmpty(user.PasswordHash) ? "123456" : user.PasswordHash);
            AddParam(cmd, "@FullName", user.FullName);
            AddParam(cmd, "@Role", user.Role ?? "User");
            AddParam(cmd, "@RoleId", (object?)user.RoleId ?? DBNull.Value);
            AddParam(cmd, "@IsActive", user.IsActive ? 1 : 0);

            var scalar = await cmd.ExecuteScalarAsync();
            int newId = Convert.ToInt32(scalar);
            user.UserId = newId;

            // Assign CRM suites into dbo.User_Suites (or legacy dbo.User_Products)
            var suiteIds = user.AssignedProductIds != null && user.AssignedProductIds.Count > 0
                ? user.AssignedProductIds
                : new List<int> { 1, 2, 3, 4 };

            int defaultId = user.DefaultProductId ?? suiteIds.FirstOrDefault();
            await SyncUserSuitesAsync(conn, newId, suiteIds, defaultId, replaceExisting: false);

            user.AssignedProductIds = suiteIds;
            user.DefaultProductId = defaultId;

            await SyncUserRolesAsync(conn, newId, user);
            return user;
        }

        public async Task<bool> UpdateUserAsync(UserMaster user)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync();
            await ResolveUserRoleAsync(conn, user);

            using var cmd = conn.CreateCommand();

            cmd.CommandText = @"
                UPDATE dbo.UserMaster 
                SET Username = @Username,
                    Email = @Email,
                    FullName = @FullName,
                    Role = @Role,
                    RoleId = @RoleId,
                    IsActive = @IsActive,
                    UpdatedAt = GETUTCDATE(),
                    PasswordHash = CASE 
                        WHEN @PasswordHash IS NOT NULL AND LEN(@PasswordHash) > 0 
                        THEN EncryptByPassPhrase('PayrollCRM_SecretKey_2026', CAST(@PasswordHash AS VARCHAR(500))) 
                        ELSE PasswordHash 
                    END
                WHERE UserId = @UserId;";

            AddParam(cmd, "@UserId", user.UserId);
            AddParam(cmd, "@Username", user.Username);
            AddParam(cmd, "@Email", user.Email);
            AddParam(cmd, "@PasswordHash", user.PasswordHash);
            AddParam(cmd, "@FullName", user.FullName);
            AddParam(cmd, "@Role", user.Role ?? "User");
            AddParam(cmd, "@RoleId", (object?)user.RoleId ?? DBNull.Value);
            AddParam(cmd, "@IsActive", user.IsActive ? 1 : 0);

            int rows = await cmd.ExecuteNonQueryAsync();

            // Update assigned CRM suites if provided
            if (user.AssignedProductIds != null && user.AssignedProductIds.Count > 0)
            {
                int defaultId = user.DefaultProductId ?? user.AssignedProductIds.FirstOrDefault();
                await SyncUserSuitesAsync(conn, user.UserId, user.AssignedProductIds, defaultId, replaceExisting: true);
            }

            await SyncUserRolesAsync(conn, user.UserId, user);

            return rows > 0;
        }

        private static async Task<bool> HasUserSuitesTableAsync(IDbConnection conn)
        {
            using var checkCmd = conn.CreateCommand();
            checkCmd.CommandText = "SELECT CASE WHEN OBJECT_ID(N'[dbo].[User_Suites]', N'U') IS NOT NULL THEN 1 ELSE 0 END;";
            var result = await ((SqlCommand)checkCmd).ExecuteScalarAsync();
            return result != null && Convert.ToInt32(result) == 1;
        }

        private static async Task SyncUserSuitesAsync(IDbConnection conn, int userId, List<int> suiteIds, int defaultId, bool replaceExisting)
        {
            bool useSuites = await HasUserSuitesTableAsync(conn);
            string tableName = useSuites ? "dbo.User_Suites" : "dbo.User_Products";
            string idCol = useSuites ? "Suite_Id" : "Product_Id";

            if (replaceExisting)
            {
                using var delCmd = conn.CreateCommand();
                delCmd.CommandText = $"DELETE FROM {tableName} WHERE User_Id = @UserId;";
                AddParam(delCmd, "@UserId", userId);
                await ((SqlCommand)delCmd).ExecuteNonQueryAsync();
            }

            foreach (var suiteId in suiteIds)
            {
                using var pCmd = conn.CreateCommand();
                pCmd.CommandText = replaceExisting
                    ? $@"INSERT INTO {tableName} (User_Id, {idCol}, Is_Default, Assigned_Date)
                         VALUES (@UserId, @SuiteId, @IsDefault, GETUTCDATE());"
                    : $@"IF NOT EXISTS (SELECT 1 FROM {tableName} WHERE User_Id = @UserId AND {idCol} = @SuiteId)
                         BEGIN
                             INSERT INTO {tableName} (User_Id, {idCol}, Is_Default, Assigned_Date)
                             VALUES (@UserId, @SuiteId, @IsDefault, GETUTCDATE());
                         END";
                AddParam(pCmd, "@UserId", userId);
                AddParam(pCmd, "@SuiteId", suiteId);
                AddParam(pCmd, "@IsDefault", suiteId == defaultId ? 1 : 0);
                await ((SqlCommand)pCmd).ExecuteNonQueryAsync();
            }
        }

        private static async Task SyncUserRolesAsync(IDbConnection conn, int userId, UserMaster user)
        {
            var roleIds = (user.AssignedRoleIds ?? new List<int>())
                .Where(id => id > 0)
                .Distinct()
                .ToList();

            if (roleIds.Count == 0 && user.RoleId.HasValue && user.RoleId.Value > 0)
            {
                roleIds.Add(user.RoleId.Value);
            }

            if (roleIds.Count == 0) return;

            int primaryRoleId = (user.RoleId.HasValue && roleIds.Contains(user.RoleId.Value))
                ? user.RoleId.Value
                : roleIds[0];

            using var delCmd = conn.CreateCommand();
            delCmd.CommandText = "DELETE FROM dbo.User_Roles WHERE UserId = @UserId;";
            AddParam(delCmd, "@UserId", userId);
            await ((SqlCommand)delCmd).ExecuteNonQueryAsync();

            foreach (var rId in roleIds)
            {
                using var rCmd = conn.CreateCommand();
                rCmd.CommandText = @"
                    INSERT INTO dbo.User_Roles (UserId, RoleId, IsPrimary, AssignedDate)
                    VALUES (@UserId, @RoleId, @IsPrimary, GETUTCDATE());";
                AddParam(rCmd, "@UserId", userId);
                AddParam(rCmd, "@RoleId", rId);
                AddParam(rCmd, "@IsPrimary", rId == primaryRoleId ? 1 : 0);
                await ((SqlCommand)rCmd).ExecuteNonQueryAsync();
            }

            user.AssignedRoleIds = roleIds;
        }

        private static async Task ResolveUserRoleAsync(IDbConnection conn, UserMaster user)
        {
            if ((!user.RoleId.HasValue || user.RoleId.Value <= 0) && user.AssignedRoleIds != null && user.AssignedRoleIds.Count > 0)
            {
                user.RoleId = user.AssignedRoleIds.FirstOrDefault(id => id > 0);
            }

            using var cmd = conn.CreateCommand();
            if (user.RoleId.HasValue && user.RoleId.Value > 0)
            {
                cmd.CommandText = "SELECT TOP 1 RoleId, RoleCode, RoleName FROM dbo.RoleMaster WHERE RoleId = @RoleId;";
                AddParam(cmd, "@RoleId", user.RoleId.Value);
            }
            else if (!string.IsNullOrWhiteSpace(user.Role))
            {
                cmd.CommandText = @"
                    SELECT TOP 1 RoleId, RoleCode, RoleName
                    FROM dbo.RoleMaster
                    WHERE LOWER(LTRIM(RTRIM(RoleName))) = LOWER(LTRIM(RTRIM(@Role)))
                       OR LOWER(LTRIM(RTRIM(RoleCode))) = LOWER(LTRIM(RTRIM(@Role)));";
                AddParam(cmd, "@Role", user.Role);
            }
            else
            {
                return;
            }

            using var reader = await ((SqlCommand)cmd).ExecuteReaderAsync();
            if (await reader.ReadAsync())
            {
                user.RoleId = Convert.ToInt32(reader["RoleId"]);
                user.RoleCode = reader["RoleCode"]?.ToString();
                user.Role = reader["RoleName"]?.ToString() ?? user.Role;
            }
        }

        private static void AddParam(System.Data.IDbCommand cmd, string name, object val)
        {
            var p = cmd.CreateParameter();
            p.ParameterName = name;
            p.Value = val ?? DBNull.Value;
            cmd.Parameters.Add(p);
        }

        private static UserMaster MapUserFromReader(IDataRecord reader)
        {
            string passHash = GetStringSafe(reader, "PasswordHash");

            string prodIdsStr = GetStringSafe(reader, "AssignedProductIds");
            var prodIds = new List<int>();
            if (!string.IsNullOrWhiteSpace(prodIdsStr))
            {
                prodIds = prodIdsStr.Split(',', StringSplitOptions.RemoveEmptyEntries)
                                    .Select(s => int.TryParse(s.Trim(), out int id) ? id : 0)
                                    .Where(id => id > 0)
                                    .ToList();
            }

            string roleIdsStr = GetStringSafe(reader, "AssignedRoleIds");
            var roleIds = string.IsNullOrWhiteSpace(roleIdsStr)
                ? new List<int>()
                : roleIdsStr.Split(',', StringSplitOptions.RemoveEmptyEntries)
                            .Select(s => int.TryParse(s.Trim(), out int id) ? id : 0)
                            .Where(id => id > 0)
                            .Distinct()
                            .ToList();

            string roleCodesStr = GetStringSafe(reader, "AssignedRoleCodes");
            var roleCodes = string.IsNullOrWhiteSpace(roleCodesStr)
                ? new List<string>()
                : roleCodesStr.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToList();

            string roleNamesStr = GetStringSafe(reader, "AssignedRoleNames");
            var roleNames = string.IsNullOrWhiteSpace(roleNamesStr)
                ? new List<string>()
                : roleNamesStr.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToList();

            int? primaryRoleId = GetNullableInt(reader, "RoleId");
            string primaryRoleCode = GetStringSafe(reader, "RoleCode");
            string primaryRoleName = GetStringSafe(reader, "Role", "User");

            if (roleIds.Count == 0 && primaryRoleId.HasValue && primaryRoleId.Value > 0) roleIds.Add(primaryRoleId.Value);
            if (roleCodes.Count == 0 && !string.IsNullOrWhiteSpace(primaryRoleCode)) roleCodes.Add(primaryRoleCode);
            if (roleNames.Count == 0 && !string.IsNullOrWhiteSpace(primaryRoleName)) roleNames.Add(primaryRoleName);

            return new UserMaster
            {
                UserId = GetIntSafe(reader, "UserId"),
                Username = GetStringSafe(reader, "Username"),
                Email = GetStringSafe(reader, "Email"),
                PasswordHash = passHash,
                FullName = GetStringSafe(reader, "FullName"),
                RoleId = primaryRoleId,
                RoleCode = primaryRoleCode,
                Role = primaryRoleName,
                AssignedRoleIds = roleIds,
                AssignedRoleCodes = roleCodes,
                AssignedRoleNames = roleNames,
                IsActive = GetBoolSafe(reader, "IsActive"),
                CreatedAt = GetDateTimeSafe(reader, "CreatedAt"),
                UpdatedAt = GetNullableDateTime(reader, "UpdatedAt"),
                LastLoginAt = GetNullableDateTime(reader, "LastLoginAt") ?? GetNullableDateTime(reader, "LastLogin"),
                LastLogin = GetNullableDateTime(reader, "LastLoginAt") ?? GetNullableDateTime(reader, "LastLogin"),
                AssignedProductIds = prodIds,
                DefaultProductId = GetNullableInt(reader, "DefaultProductId")
            };
        }

        private static int GetIntSafe(IDataRecord r, string col)
        {
            try { int ord = r.GetOrdinal(col); return r.IsDBNull(ord) ? 0 : Convert.ToInt32(r.GetValue(ord)); }
            catch { return 0; }
        }

        private static string GetStringSafe(IDataRecord r, string col, string defaultVal = "")
        {
            try { int ord = r.GetOrdinal(col); return r.IsDBNull(ord) ? defaultVal : r.GetString(ord); }
            catch { return defaultVal; }
        }

        private static bool GetBoolSafe(IDataRecord r, string col)
        {
            try { int ord = r.GetOrdinal(col); return !r.IsDBNull(ord) && Convert.ToBoolean(r.GetValue(ord)); }
            catch { return false; }
        }

        private static DateTime GetDateTimeSafe(IDataRecord r, string col)
        {
            try { int ord = r.GetOrdinal(col); return r.IsDBNull(ord) ? DateTime.UtcNow : Convert.ToDateTime(r.GetValue(ord)); }
            catch { return DateTime.UtcNow; }
        }

        private static DateTime? GetNullableDateTime(IDataRecord r, string col)
        {
            try { int ord = r.GetOrdinal(col); return r.IsDBNull(ord) ? null : Convert.ToDateTime(r.GetValue(ord)); }
            catch { return null; }
        }

        private static int? GetNullableInt(IDataRecord r, string col)
        {
            try { int ord = r.GetOrdinal(col); return r.IsDBNull(ord) ? null : Convert.ToInt32(r.GetValue(ord)); }
            catch { return null; }
        }
    }
}
