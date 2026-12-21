using System.Data;
using Microsoft.Data.SqlClient;
using PROWESS_CRM.Models;

namespace PROWESS_CRM.Data
{
    public interface IEmployeeProductAccessRepository
    {
        Task<List<EmployeeSummaryDto>> GetEmployeesByClientAsync(int clientId, CancellationToken cancellationToken = default);
        Task<EmployeeSummaryDto?> GetEmployeeAsync(int clientId, int empId, CancellationToken cancellationToken = default);
        Task<List<EmployeeAccessMappingDto>> GetMappingsByEmployeeAsync(int clientId, int empId, CancellationToken cancellationToken = default);
        Task<List<EligibleSubscriptionDto>> GetEligibleSubscriptionsAsync(int clientId, CancellationToken cancellationToken = default);
        Task<EmployeeAccessMappingDto?> GetAccessByIdAsync(int accessId, CancellationToken cancellationToken = default);
        Task<int> GetActiveAccessCountForProductAsync(int clientId, string productCode, CancellationToken cancellationToken = default);
        Task<int> UpsertAccessAsync(AssignEmployeeProductRequest req, int? actorId, CancellationToken cancellationToken = default);
        Task<bool> UpdateAccessAsync(int accessId, UpdateEmployeeAccessRequest req, int? actorId, CancellationToken cancellationToken = default);
        Task<bool> UpdateAccessStatusAsync(int accessId, string accessStatus, int? actorId, CancellationToken cancellationToken = default);
        Task<bool> DeleteAccessAsync(int accessId, CancellationToken cancellationToken = default);
        Task SyncSubscriptionActiveUsersAsync(int clientId, string productCode, CancellationToken cancellationToken = default);
        Task<(int ClientId, string CustomerCode)?> ResolveClientByIdOrCodeAsync(int? clientId, string? customerCode, CancellationToken cancellationToken = default);
        Task<string?> ResolveProductApiUrlAsync(int clientId, string productCode, CancellationToken cancellationToken = default);
        Task<EmployeeSummaryDto> UpsertClientEmployeeAsync(int clientId, string customerCode, UpsertClientEmployeeRequest req, int? actorId, CancellationToken cancellationToken = default);
        Task<int> BulkUpsertClientEmployeesAsync(int clientId, string customerCode, string sourceProductCode, IEnumerable<SyncEmployeeItemDto> items, int? actorId, CancellationToken cancellationToken = default);
    }

    public class EmployeeProductAccessRepository : IEmployeeProductAccessRepository
    {
        private readonly IDbConnectionFactory _connectionFactory;

        public EmployeeProductAccessRepository(IDbConnectionFactory connectionFactory)
        {
            _connectionFactory = connectionFactory;
        }

        public async Task<List<EmployeeSummaryDto>> GetEmployeesByClientAsync(int clientId, CancellationToken cancellationToken = default)
        {
            var employees = new Dictionary<int, EmployeeSummaryDto>();

            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);

            // 1. Read from Global Client_Employee_Master (if table exists)
            using (var cmd = (SqlCommand)conn.CreateCommand())
            {
                cmd.CommandText = @"
                    IF OBJECT_ID(N'[dbo].[Client_Employee_Master]', N'U') IS NOT NULL
                    BEGIN
                        SELECT
                            cem.Client_Id,
                            cem.Customer_Code,
                            cem.Emp_Id,
                            cem.Employee_Code,
                            cem.Full_Name,
                            cem.Mobile_No,
                            cem.Email,
                            cem.Department,
                            cem.Designation,
                            cem.Source_Product_Code,
                            cem.Is_Active
                        FROM dbo.Client_Employee_Master cem
                        WHERE cem.Client_Id = @ClientId
                        ORDER BY cem.Full_Name ASC, cem.Emp_Id ASC;
                    END";
                cmd.Parameters.AddWithValue("@ClientId", clientId);

                using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                {
                    int empId = Convert.ToInt32(reader["Emp_Id"]);
                    employees[empId] = new EmployeeSummaryDto
                    {
                        ClientId = clientId,
                        CustomerCode = reader["Customer_Code"]?.ToString() ?? string.Empty,
                        EmpId = empId,
                        EmployeeCode = reader["Employee_Code"]?.ToString() ?? $"EMP-{empId}",
                        EmployeeName = reader["Full_Name"]?.ToString() ?? $"Employee #{empId}",
                        ClientMobile = reader["Mobile_No"] == DBNull.Value ? string.Empty : reader["Mobile_No"]?.ToString() ?? string.Empty,
                        Email = reader["Email"] == DBNull.Value ? null : reader["Email"]?.ToString(),
                        Department = reader["Department"] == DBNull.Value ? null : reader["Department"]?.ToString(),
                        Designation = reader["Designation"] == DBNull.Value ? null : reader["Designation"]?.ToString(),
                        SourceProductCode = reader["Source_Product_Code"]?.ToString() ?? "ERP",
                        IsActive = reader["Is_Active"] != DBNull.Value && Convert.ToBoolean(reader["Is_Active"])
                    };
                }
            }

            // 2. Merge any legacy User_Mobile_Detail rows not yet in Client_Employee_Master
            using (var cmd = (SqlCommand)conn.CreateCommand())
            {
                cmd.CommandText = @"
                    SELECT
                        u.Client_Id,
                        COALESCE(NULLIF(LTRIM(RTRIM(c.Customer_Code)), ''), 'CUST-' + RIGHT('000' + CAST(u.Client_Id AS VARCHAR(10)), 3)) AS Customer_Code,
                        u.Emp_Id,
                        MAX(u.Client_Mobile) AS Client_Mobile,
                        COALESCE(NULLIF(UPPER(MAX(u.Product_Code)), ''), 'HRMS') AS Source_Product_Code,
                        MAX(CASE WHEN u.Is_Active = 'Y' THEN 1 ELSE 0 END) AS Is_Active
                    FROM dbo.User_Mobile_Detail u
                    LEFT JOIN dbo.Client_Master c ON c.Client_Id = u.Client_Id
                    WHERE u.Client_Id = @ClientId
                    GROUP BY u.Client_Id, c.Customer_Code, u.Emp_Id
                    ORDER BY u.Emp_Id ASC;";
                cmd.Parameters.AddWithValue("@ClientId", clientId);

                using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                {
                    int empId = Convert.ToInt32(reader["Emp_Id"]);
                    if (employees.ContainsKey(empId)) continue;

                    employees[empId] = new EmployeeSummaryDto
                    {
                        ClientId = clientId,
                        CustomerCode = reader["Customer_Code"]?.ToString() ?? string.Empty,
                        EmpId = empId,
                        EmployeeCode = $"EMP-{empId}",
                        EmployeeName = $"Employee #{empId}",
                        ClientMobile = reader["Client_Mobile"]?.ToString() ?? string.Empty,
                        SourceProductCode = reader["Source_Product_Code"]?.ToString() ?? "HRMS",
                        IsActive = Convert.ToInt32(reader["Is_Active"]) == 1
                    };
                }
            }

            if (employees.Count == 0)
                return new List<EmployeeSummaryDto>();

            using (var mapCmd = (SqlCommand)conn.CreateCommand())
            {
                mapCmd.CommandText = @"
                    IF OBJECT_ID(N'[dbo].[Employee_Product_Access]', N'U') IS NOT NULL
                    BEGIN
                        SELECT
                            epa.Emp_Id,
                            epa.Product_Code,
                            COALESCE(NULLIF(LTRIM(RTRIM(p.Product_Identifier)), ''), UPPER(epa.Product_Code)) AS Product_Identifier,
                            ISNULL(p.Product_Name, epa.Product_Code) AS Product_Name,
                            epa.Access_Status,
                            epa.Employee_Name,
                            epa.Email,
                            epa.Department,
                            epa.Designation
                        FROM dbo.Employee_Product_Access epa
                        LEFT JOIN dbo.Product_Master p ON UPPER(p.Product_Code) = UPPER(epa.Product_Code)
                        WHERE epa.Client_Id = @ClientId
                        ORDER BY epa.Access_Id ASC;
                    END";
                mapCmd.Parameters.AddWithValue("@ClientId", clientId);

                using var r = await mapCmd.ExecuteReaderAsync(cancellationToken);
                while (await r.ReadAsync(cancellationToken))
                {
                    int empId = Convert.ToInt32(r["Emp_Id"]);
                    if (!employees.TryGetValue(empId, out var emp)) continue;

                    if (r["Employee_Name"] != DBNull.Value && !string.IsNullOrWhiteSpace(r["Employee_Name"]?.ToString()))
                        emp.EmployeeName = r["Employee_Name"]!.ToString()!;
                    if (r["Email"] != DBNull.Value && string.IsNullOrWhiteSpace(emp.Email))
                        emp.Email = r["Email"]?.ToString();
                    if (r["Department"] != DBNull.Value && string.IsNullOrWhiteSpace(emp.Department))
                        emp.Department = r["Department"]?.ToString();
                    if (r["Designation"] != DBNull.Value && string.IsNullOrWhiteSpace(emp.Designation))
                        emp.Designation = r["Designation"]?.ToString();

                    emp.AssignedProducts.Add(new EmployeeProductChipDto
                    {
                        ProductCode = r["Product_Code"]?.ToString() ?? string.Empty,
                        ProductIdentifier = r["Product_Identifier"]?.ToString() ?? string.Empty,
                        ProductName = r["Product_Name"]?.ToString() ?? string.Empty,
                        AccessStatus = r["Access_Status"]?.ToString() ?? "Active"
                    });
                }
            }

            return employees.Values.ToList();
        }

        public async Task<EmployeeSummaryDto?> GetEmployeeAsync(int clientId, int empId, CancellationToken cancellationToken = default)
        {
            var all = await GetEmployeesByClientAsync(clientId, cancellationToken);
            return all.FirstOrDefault(e => e.EmpId == empId);
        }

        public async Task<List<EmployeeAccessMappingDto>> GetMappingsByEmployeeAsync(int clientId, int empId, CancellationToken cancellationToken = default)
        {
            var list = new List<EmployeeAccessMappingDto>();
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var cmd = (SqlCommand)conn.CreateCommand();
            cmd.CommandText = @"
                IF OBJECT_ID(N'[dbo].[Employee_Product_Access]', N'U') IS NOT NULL
                BEGIN
                    SELECT
                        epa.Access_Id,
                        epa.Client_Id,
                        epa.Emp_Id,
                        epa.Product_Code,
                        COALESCE(NULLIF(LTRIM(RTRIM(p.Product_Identifier)), ''), UPPER(epa.Product_Code)) AS Product_Identifier,
                        ISNULL(p.Product_Name, epa.Product_Code) AS Product_Name,
                        CASE WHEN COL_LENGTH('dbo.Client_Subscription', 'Subscription_Mode') IS NOT NULL THEN cs.Subscription_Mode ELSE NULL END AS Subscription_Mode,
                        epa.Assigned_Role,
                        epa.Access_Status,
                        epa.Effective_From,
                        epa.Effective_To,
                        ISNULL(cs.Subscription_Status, 'Not Subscribed') AS Subscription_Status
                    FROM dbo.Employee_Product_Access epa
                    LEFT JOIN dbo.Product_Master p ON UPPER(p.Product_Code) = UPPER(epa.Product_Code)
                    LEFT JOIN dbo.Client_Subscription cs ON cs.Client_Id = epa.Client_Id AND UPPER(cs.Product_Code) = UPPER(epa.Product_Code)
                    WHERE epa.Client_Id = @ClientId AND epa.Emp_Id = @EmpId
                    ORDER BY epa.Access_Id ASC;
                END";
            cmd.Parameters.AddWithValue("@ClientId", clientId);
            cmd.Parameters.AddWithValue("@EmpId", empId);

            using var r = await cmd.ExecuteReaderAsync(cancellationToken);
            while (await r.ReadAsync(cancellationToken))
            {
                list.Add(MapAccess(r));
            }
            return list;
        }

        public async Task<List<EligibleSubscriptionDto>> GetEligibleSubscriptionsAsync(int clientId, CancellationToken cancellationToken = default)
        {
            var list = new List<EligibleSubscriptionDto>();
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var cmd = (SqlCommand)conn.CreateCommand();
            cmd.CommandText = @"
                SELECT
                    cs.Product_Code,
                    COALESCE(NULLIF(LTRIM(RTRIM(p.Product_Identifier)), ''), UPPER(cs.Product_Code)) AS Product_Identifier,
                    ISNULL(p.Product_Name, cs.Product_Code) AS Product_Name,
                    CASE WHEN COL_LENGTH('dbo.Client_Subscription', 'Subscription_Mode') IS NOT NULL THEN cs.Subscription_Mode ELSE NULL END AS Subscription_Mode,
                    cs.Subscription_Status,
                    ISNULL(cs.Active_Users, 0) AS Licences_Used,
                    ISNULL(cs.Licensed_Users, 0) AS Licence_Count
                FROM dbo.Client_Subscription cs
                LEFT JOIN dbo.Product_Master p ON UPPER(p.Product_Code) = UPPER(cs.Product_Code)
                WHERE cs.Client_Id = @ClientId
                  AND cs.Subscription_Status IN ('Active', 'Trial')
                ORDER BY ISNULL(p.Sort_Order, 99) ASC;";
            cmd.Parameters.AddWithValue("@ClientId", clientId);

            using var r = await cmd.ExecuteReaderAsync(cancellationToken);
            while (await r.ReadAsync(cancellationToken))
            {
                list.Add(new EligibleSubscriptionDto
                {
                    ProductCode = r["Product_Code"]?.ToString() ?? string.Empty,
                    ProductIdentifier = r["Product_Identifier"]?.ToString() ?? string.Empty,
                    ProductName = r["Product_Name"]?.ToString() ?? string.Empty,
                    SubscriptionMode = r["Subscription_Mode"] == DBNull.Value ? null : r["Subscription_Mode"]?.ToString(),
                    SubscriptionStatus = r["Subscription_Status"]?.ToString() ?? string.Empty,
                    LicencesUsed = Convert.ToInt32(r["Licences_Used"]),
                    LicenceCount = Convert.ToInt32(r["Licence_Count"])
                });
            }
            return list;
        }

        public async Task<EmployeeAccessMappingDto?> GetAccessByIdAsync(int accessId, CancellationToken cancellationToken = default)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var cmd = (SqlCommand)conn.CreateCommand();
            cmd.CommandText = @"
                SELECT
                    epa.Access_Id, epa.Client_Id, epa.Emp_Id, epa.Product_Code,
                    COALESCE(NULLIF(LTRIM(RTRIM(p.Product_Identifier)), ''), UPPER(epa.Product_Code)) AS Product_Identifier,
                    ISNULL(p.Product_Name, epa.Product_Code) AS Product_Name,
                    CASE WHEN COL_LENGTH('dbo.Client_Subscription', 'Subscription_Mode') IS NOT NULL THEN cs.Subscription_Mode ELSE NULL END AS Subscription_Mode,
                    epa.Assigned_Role, epa.Access_Status, epa.Effective_From, epa.Effective_To,
                    ISNULL(cs.Subscription_Status, 'Not Subscribed') AS Subscription_Status
                FROM dbo.Employee_Product_Access epa
                LEFT JOIN dbo.Product_Master p ON UPPER(p.Product_Code) = UPPER(epa.Product_Code)
                LEFT JOIN dbo.Client_Subscription cs ON cs.Client_Id = epa.Client_Id AND UPPER(cs.Product_Code) = UPPER(epa.Product_Code)
                WHERE epa.Access_Id = @AccessId;";
            cmd.Parameters.AddWithValue("@AccessId", accessId);

            using var r = await cmd.ExecuteReaderAsync(cancellationToken);
            return await r.ReadAsync(cancellationToken) ? MapAccess(r) : null;
        }

        public async Task<int> GetActiveAccessCountForProductAsync(int clientId, string productCode, CancellationToken cancellationToken = default)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var cmd = (SqlCommand)conn.CreateCommand();
            cmd.CommandText = @"
                SELECT COUNT(1)
                FROM dbo.Employee_Product_Access
                WHERE Client_Id = @ClientId
                  AND UPPER(Product_Code) = UPPER(@ProductCode)
                  AND Access_Status = 'Active';";
            cmd.Parameters.AddWithValue("@ClientId", clientId);
            cmd.Parameters.AddWithValue("@ProductCode", productCode.Trim());
            return Convert.ToInt32(await cmd.ExecuteScalarAsync(cancellationToken));
        }

        public async Task<int> UpsertAccessAsync(AssignEmployeeProductRequest req, int? actorId, CancellationToken cancellationToken = default)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var cmd = (SqlCommand)conn.CreateCommand();
            cmd.CommandText = @"
                IF EXISTS (SELECT 1 FROM dbo.Employee_Product_Access WHERE Client_Id = @ClientId AND Emp_Id = @EmpId AND UPPER(Product_Code) = UPPER(@ProductCode))
                BEGIN
                    UPDATE dbo.Employee_Product_Access
                    SET Assigned_Role  = @AssignedRole,
                        Access_Status  = @AccessStatus,
                        Effective_From = @EffectiveFrom,
                        Effective_To   = @EffectiveTo,
                        Employee_Name  = COALESCE(@EmployeeName, Employee_Name),
                        Email          = COALESCE(@Email, Email),
                        Department     = COALESCE(@Department, Department),
                        Designation    = COALESCE(@Designation, Designation),
                        Modified_By    = @ActorId,
                        Modified_Date  = GETUTCDATE()
                    WHERE Client_Id = @ClientId AND Emp_Id = @EmpId AND UPPER(Product_Code) = UPPER(@ProductCode);

                    SELECT TOP 1 Access_Id FROM dbo.Employee_Product_Access WHERE Client_Id = @ClientId AND Emp_Id = @EmpId AND UPPER(Product_Code) = UPPER(@ProductCode);
                END
                ELSE
                BEGIN
                    INSERT INTO dbo.Employee_Product_Access (
                        Client_Id, Emp_Id, Product_Code, Assigned_Role, Access_Status,
                        Effective_From, Effective_To, Employee_Name, Email, Department, Designation,
                        Created_By, Created_Date
                    )
                    VALUES (
                        @ClientId, @EmpId, @ProductCode, @AssignedRole, @AccessStatus,
                        @EffectiveFrom, @EffectiveTo, @EmployeeName, @Email, @Department, @Designation,
                        @ActorId, GETUTCDATE()
                    );
                    SELECT CAST(SCOPE_IDENTITY() AS INT);
                END";

            cmd.Parameters.AddWithValue("@ClientId", req.ClientId);
            cmd.Parameters.AddWithValue("@EmpId", req.EmpId);
            cmd.Parameters.AddWithValue("@ProductCode", req.ProductCode.Trim().ToUpperInvariant());
            cmd.Parameters.AddWithValue("@AssignedRole", string.IsNullOrWhiteSpace(req.AssignedRole) ? "User" : req.AssignedRole.Trim());
            cmd.Parameters.AddWithValue("@AccessStatus", string.IsNullOrWhiteSpace(req.AccessStatus) ? "Active" : req.AccessStatus.Trim());
            cmd.Parameters.AddWithValue("@EffectiveFrom", (object?)req.EffectiveFrom?.Date ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@EffectiveTo", (object?)req.EffectiveTo?.Date ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@EmployeeName", string.IsNullOrWhiteSpace(req.EmployeeName) ? DBNull.Value : req.EmployeeName.Trim());
            cmd.Parameters.AddWithValue("@Email", string.IsNullOrWhiteSpace(req.Email) ? DBNull.Value : req.Email.Trim());
            cmd.Parameters.AddWithValue("@Department", string.IsNullOrWhiteSpace(req.Department) ? DBNull.Value : req.Department.Trim());
            cmd.Parameters.AddWithValue("@Designation", string.IsNullOrWhiteSpace(req.Designation) ? DBNull.Value : req.Designation.Trim());
            cmd.Parameters.AddWithValue("@ActorId", (object?)actorId ?? DBNull.Value);

            return Convert.ToInt32(await cmd.ExecuteScalarAsync(cancellationToken));
        }

        public async Task<bool> UpdateAccessAsync(int accessId, UpdateEmployeeAccessRequest req, int? actorId, CancellationToken cancellationToken = default)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var cmd = (SqlCommand)conn.CreateCommand();
            cmd.CommandText = @"
                UPDATE dbo.Employee_Product_Access
                SET Assigned_Role  = @AssignedRole,
                    Access_Status  = @AccessStatus,
                    Effective_From = @EffectiveFrom,
                    Effective_To   = @EffectiveTo,
                    Modified_By    = @ActorId,
                    Modified_Date  = GETUTCDATE()
                WHERE Access_Id = @AccessId;";
            cmd.Parameters.AddWithValue("@AccessId", accessId);
            cmd.Parameters.AddWithValue("@AssignedRole", req.AssignedRole.Trim());
            cmd.Parameters.AddWithValue("@AccessStatus", req.AccessStatus.Trim());
            cmd.Parameters.AddWithValue("@EffectiveFrom", (object?)req.EffectiveFrom?.Date ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@EffectiveTo", (object?)req.EffectiveTo?.Date ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@ActorId", (object?)actorId ?? DBNull.Value);
            return await cmd.ExecuteNonQueryAsync(cancellationToken) > 0;
        }

        public async Task<bool> UpdateAccessStatusAsync(int accessId, string accessStatus, int? actorId, CancellationToken cancellationToken = default)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var cmd = (SqlCommand)conn.CreateCommand();
            cmd.CommandText = @"
                UPDATE dbo.Employee_Product_Access
                SET Access_Status = @AccessStatus,
                    Modified_By   = @ActorId,
                    Modified_Date = GETUTCDATE()
                WHERE Access_Id = @AccessId;";
            cmd.Parameters.AddWithValue("@AccessId", accessId);
            cmd.Parameters.AddWithValue("@AccessStatus", accessStatus.Trim());
            cmd.Parameters.AddWithValue("@ActorId", (object?)actorId ?? DBNull.Value);
            return await cmd.ExecuteNonQueryAsync(cancellationToken) > 0;
        }

        public async Task<bool> DeleteAccessAsync(int accessId, CancellationToken cancellationToken = default)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var cmd = (SqlCommand)conn.CreateCommand();
            cmd.CommandText = "DELETE FROM dbo.Employee_Product_Access WHERE Access_Id = @AccessId;";
            cmd.Parameters.AddWithValue("@AccessId", accessId);
            return await cmd.ExecuteNonQueryAsync(cancellationToken) > 0;
        }

        public async Task SyncSubscriptionActiveUsersAsync(int clientId, string productCode, CancellationToken cancellationToken = default)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var cmd = (SqlCommand)conn.CreateCommand();
            cmd.CommandText = @"
                UPDATE dbo.Client_Subscription
                SET Active_Users = (
                    SELECT COUNT(1)
                    FROM dbo.Employee_Product_Access
                    WHERE Client_Id = @ClientId AND UPPER(Product_Code) = UPPER(@ProductCode) AND Access_Status = 'Active'
                )
                WHERE Client_Id = @ClientId AND UPPER(Product_Code) = UPPER(@ProductCode);";
            cmd.Parameters.AddWithValue("@ClientId", clientId);
            cmd.Parameters.AddWithValue("@ProductCode", productCode.Trim());
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        public async Task<(int ClientId, string CustomerCode)?> ResolveClientByIdOrCodeAsync(int? clientId, string? customerCode, CancellationToken cancellationToken = default)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var cmd = (SqlCommand)conn.CreateCommand();
            cmd.CommandText = @"
                SELECT TOP 1
                    Client_Id,
                    COALESCE(NULLIF(LTRIM(RTRIM(Customer_Code)), ''), 'CUST-' + RIGHT('000' + CAST(Client_Id AS VARCHAR(10)), 3)) AS Customer_Code
                FROM dbo.Client_Master
                WHERE (@ClientId IS NOT NULL AND Client_Id = @ClientId)
                   OR (@CustomerCode IS NOT NULL AND UPPER(LTRIM(RTRIM(Customer_Code))) = UPPER(LTRIM(RTRIM(@CustomerCode))));";
            cmd.Parameters.AddWithValue("@ClientId", (object?)clientId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@CustomerCode", string.IsNullOrWhiteSpace(customerCode) ? DBNull.Value : customerCode.Trim());

            using var r = await cmd.ExecuteReaderAsync(cancellationToken);
            if (!await r.ReadAsync(cancellationToken)) return null;
            return (Convert.ToInt32(r["Client_Id"]), r["Customer_Code"]?.ToString() ?? string.Empty);
        }

        public async Task<string?> ResolveProductApiUrlAsync(int clientId, string productCode, CancellationToken cancellationToken = default)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var cmd = (SqlCommand)conn.CreateCommand();
            cmd.CommandText = @"
                SELECT TOP 1 Api_Url
                FROM dbo.Client_Technical_Config
                WHERE Client_Id = @ClientId
                  AND UPPER(Product_Code) = UPPER(@ProductCode)
                  AND ISNULL(Is_Active, 'Y') = 'Y'
                  AND NULLIF(LTRIM(RTRIM(Api_Url)), '') IS NOT NULL
                ORDER BY Config_Id DESC;";
            cmd.Parameters.AddWithValue("@ClientId", clientId);
            cmd.Parameters.AddWithValue("@ProductCode", productCode.Trim());
            var val = await cmd.ExecuteScalarAsync(cancellationToken);
            return val == null || val == DBNull.Value ? null : val.ToString()?.Trim();
        }

        public async Task<EmployeeSummaryDto> UpsertClientEmployeeAsync(int clientId, string customerCode, UpsertClientEmployeeRequest req, int? actorId, CancellationToken cancellationToken = default)
        {
            string empCode = req.EmployeeCode.Trim();
            int empId = req.EmpId.HasValue && req.EmpId.Value > 0
                ? req.EmpId.Value
                : Math.Abs(empCode.ToUpperInvariant().GetHashCode(StringComparison.Ordinal));
            if (empId == 0) empId = 1;

            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var cmd = (SqlCommand)conn.CreateCommand();
            cmd.CommandText = @"
                IF EXISTS (SELECT 1 FROM dbo.Client_Employee_Master WHERE Client_Id = @ClientId AND UPPER(Employee_Code) = UPPER(@EmployeeCode))
                BEGIN
                    UPDATE dbo.Client_Employee_Master
                    SET Customer_Code       = @CustomerCode,
                        Full_Name           = @FullName,
                        Mobile_No           = COALESCE(@MobileNo, Mobile_No),
                        Email               = COALESCE(@Email, Email),
                        Department          = COALESCE(@Department, Department),
                        Designation         = COALESCE(@Designation, Designation),
                        Source_Product_Code = @SourceProductCode,
                        Is_Active           = @IsActive,
                        Last_Synced_At      = GETUTCDATE(),
                        Modified_By         = @ActorId,
                        Modified_Date       = GETUTCDATE()
                    WHERE Client_Id = @ClientId AND UPPER(Employee_Code) = UPPER(@EmployeeCode);
                END
                ELSE
                BEGIN
                    INSERT INTO dbo.Client_Employee_Master (
                        Client_Id, Customer_Code, Emp_Id, Employee_Code, Full_Name,
                        Mobile_No, Email, Department, Designation, Source_Product_Code,
                        Is_Active, Last_Synced_At, Created_By, Created_Date
                    )
                    VALUES (
                        @ClientId, @CustomerCode, @EmpId, @EmployeeCode, @FullName,
                        @MobileNo, @Email, @Department, @Designation, @SourceProductCode,
                        @IsActive, GETUTCDATE(), @ActorId, GETUTCDATE()
                    );
                END";

            cmd.Parameters.AddWithValue("@ClientId", clientId);
            cmd.Parameters.AddWithValue("@CustomerCode", customerCode);
            cmd.Parameters.AddWithValue("@EmpId", empId);
            cmd.Parameters.AddWithValue("@EmployeeCode", empCode);
            cmd.Parameters.AddWithValue("@FullName", req.FullName.Trim());
            cmd.Parameters.AddWithValue("@MobileNo", string.IsNullOrWhiteSpace(req.MobileNo) ? DBNull.Value : req.MobileNo.Trim());
            cmd.Parameters.AddWithValue("@Email", string.IsNullOrWhiteSpace(req.Email) ? DBNull.Value : req.Email.Trim());
            cmd.Parameters.AddWithValue("@Department", string.IsNullOrWhiteSpace(req.Department) ? DBNull.Value : req.Department.Trim());
            cmd.Parameters.AddWithValue("@Designation", string.IsNullOrWhiteSpace(req.Designation) ? DBNull.Value : req.Designation.Trim());
            cmd.Parameters.AddWithValue("@SourceProductCode", string.IsNullOrWhiteSpace(req.SourceProductCode) ? "ERP" : req.SourceProductCode.Trim().ToUpperInvariant());
            cmd.Parameters.AddWithValue("@IsActive", req.IsActive);
            cmd.Parameters.AddWithValue("@ActorId", (object?)actorId ?? DBNull.Value);

            await cmd.ExecuteNonQueryAsync(cancellationToken);
            var all = await GetEmployeesByClientAsync(clientId, cancellationToken);
            return all.First(e => e.EmployeeCode.Equals(empCode, StringComparison.OrdinalIgnoreCase));
        }

        public async Task<int> BulkUpsertClientEmployeesAsync(int clientId, string customerCode, string sourceProductCode, IEnumerable<SyncEmployeeItemDto> items, int? actorId, CancellationToken cancellationToken = default)
        {
            int count = 0;
            foreach (var item in items)
            {
                if (string.IsNullOrWhiteSpace(item.EmployeeCode) && !item.EmpId.HasValue) continue;
                string code = string.IsNullOrWhiteSpace(item.EmployeeCode) ? $"EMP-{item.EmpId}" : item.EmployeeCode.Trim();
                await UpsertClientEmployeeAsync(clientId, customerCode, new UpsertClientEmployeeRequest
                {
                    EmpId = item.EmpId,
                    EmployeeCode = code,
                    FullName = string.IsNullOrWhiteSpace(item.FullName) ? code : item.FullName.Trim(),
                    MobileNo = item.MobileNo,
                    Email = item.Email,
                    Department = item.Department,
                    Designation = item.Designation,
                    SourceProductCode = sourceProductCode,
                    IsActive = item.IsActive
                }, actorId, cancellationToken);
                count++;
            }
            return count;
        }

        private static EmployeeAccessMappingDto MapAccess(IDataRecord r) => new()
        {
            AccessId = Convert.ToInt32(r["Access_Id"]),
            ClientId = Convert.ToInt32(r["Client_Id"]),
            EmpId = Convert.ToInt32(r["Emp_Id"]),
            ProductCode = r["Product_Code"]?.ToString() ?? string.Empty,
            ProductIdentifier = r["Product_Identifier"]?.ToString() ?? string.Empty,
            ProductName = r["Product_Name"]?.ToString() ?? string.Empty,
            SubscriptionMode = r["Subscription_Mode"] == DBNull.Value ? null : r["Subscription_Mode"]?.ToString(),
            AssignedRole = r["Assigned_Role"]?.ToString() ?? "User",
            AccessStatus = r["Access_Status"]?.ToString() ?? "Active",
            EffectiveFrom = r["Effective_From"] == DBNull.Value ? null : Convert.ToDateTime(r["Effective_From"]),
            EffectiveTo = r["Effective_To"] == DBNull.Value ? null : Convert.ToDateTime(r["Effective_To"]),
            SubscriptionStatus = r["Subscription_Status"]?.ToString() ?? "Not Subscribed"
        };
    }
}
