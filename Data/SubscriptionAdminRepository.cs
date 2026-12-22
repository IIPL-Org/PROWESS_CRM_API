using System.Data;
using Microsoft.Data.SqlClient;
using PROWESS_CRM.Models;

namespace PROWESS_CRM.Data
{
    public interface ISubscriptionAdminRepository
    {
        Task<IEnumerable<CustomerPickerDto>> GetCustomersAsync(CancellationToken cancellationToken = default);
        Task<CustomerPickerDto?> GetCustomerByIdAsync(int clientId, CancellationToken cancellationToken = default);
        Task<List<CustomerSubscriptionRowDto>> GetCustomerProductRowsAsync(int clientId, CancellationToken cancellationToken = default);
        Task<CustomerSubscriptionRowDto?> GetSubscriptionByIdAsync(int subscriptionId, CancellationToken cancellationToken = default);
        Task<CustomerSubscriptionRowDto?> GetByClientAndProductAsync(int clientId, string productCode, CancellationToken cancellationToken = default);
        Task<int> UpsertSubscriptionAsync(SaveCustomerSubscriptionRequest req, string subCode, string envRef, int? userId, CancellationToken cancellationToken = default);
        Task<bool> UpdateStatusAsync(int subscriptionId, string status, int? userId, CancellationToken cancellationToken = default);
        Task<bool> ExtendValidityAsync(int subscriptionId, DateTime newEndDate, int? userId, CancellationToken cancellationToken = default);
        Task<bool> RenewAsync(int subscriptionId, DateTime newEndDate, int? userId, CancellationToken cancellationToken = default);
        Task<CustomerProductMatrixDto> GetCustomerProductMatrixAsync(string? search = null, CancellationToken cancellationToken = default);
    }

    public class SubscriptionAdminRepository : ISubscriptionAdminRepository
    {
        private readonly IDbConnectionFactory _connectionFactory;

        public SubscriptionAdminRepository(IDbConnectionFactory connectionFactory)
        {
            _connectionFactory = connectionFactory;
        }

        public async Task<IEnumerable<CustomerPickerDto>> GetCustomersAsync(CancellationToken cancellationToken = default)
        {
            var list = new List<CustomerPickerDto>();
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var cmd = (SqlCommand)conn.CreateCommand();
            cmd.CommandText = @"
                SELECT
                    c.Client_Id,
                    COALESCE(NULLIF(LTRIM(RTRIM(c.Customer_Code)), ''), 'CUST-' + RIGHT('000' + CAST(c.Client_Id AS VARCHAR(10)), 3)) AS Customer_Code,
                    c.Client_Name,
                    COALESCE(NULLIF(LTRIM(RTRIM(c.Customer_Status)), ''), CASE WHEN c.Is_Active = 'Y' THEN 'Active' ELSE 'Inactive' END) AS Customer_Status,
                    (SELECT TOP 1 cc.Contact_Name FROM dbo.Client_Contact cc WHERE cc.Client_Id = c.Client_Id AND cc.Is_Active = 'Y' ORDER BY CASE WHEN cc.Is_Primary = 'Y' THEN 0 ELSE 1 END, cc.Contact_Id ASC) AS Primary_Contact_Name,
                    (SELECT TOP 1 COALESCE(NULLIF(cc.Mobile_No, ''), cc.Alternate_Mobile_No) FROM dbo.Client_Contact cc WHERE cc.Client_Id = c.Client_Id AND cc.Is_Active = 'Y' ORDER BY CASE WHEN cc.Is_Primary = 'Y' THEN 0 ELSE 1 END, cc.Contact_Id ASC) AS Primary_Contact_Phone
                FROM dbo.Client_Master c
                WHERE ISNULL(c.Is_Active, 'Y') = 'Y'
                ORDER BY c.Client_Name ASC;";

            using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                list.Add(MapCustomer(reader));
            }
            return list;
        }

        public async Task<CustomerPickerDto?> GetCustomerByIdAsync(int clientId, CancellationToken cancellationToken = default)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var cmd = (SqlCommand)conn.CreateCommand();
            cmd.CommandText = @"
                SELECT
                    c.Client_Id,
                    COALESCE(NULLIF(LTRIM(RTRIM(c.Customer_Code)), ''), 'CUST-' + RIGHT('000' + CAST(c.Client_Id AS VARCHAR(10)), 3)) AS Customer_Code,
                    c.Client_Name,
                    COALESCE(NULLIF(LTRIM(RTRIM(c.Customer_Status)), ''), CASE WHEN c.Is_Active = 'Y' THEN 'Active' ELSE 'Inactive' END) AS Customer_Status,
                    (SELECT TOP 1 cc.Contact_Name FROM dbo.Client_Contact cc WHERE cc.Client_Id = c.Client_Id AND cc.Is_Active = 'Y' ORDER BY CASE WHEN cc.Is_Primary = 'Y' THEN 0 ELSE 1 END, cc.Contact_Id ASC) AS Primary_Contact_Name,
                    (SELECT TOP 1 COALESCE(NULLIF(cc.Mobile_No, ''), cc.Alternate_Mobile_No) FROM dbo.Client_Contact cc WHERE cc.Client_Id = c.Client_Id AND cc.Is_Active = 'Y' ORDER BY CASE WHEN cc.Is_Primary = 'Y' THEN 0 ELSE 1 END, cc.Contact_Id ASC) AS Primary_Contact_Phone
                FROM dbo.Client_Master c
                WHERE c.Client_Id = @ClientId;";
            cmd.Parameters.AddWithValue("@ClientId", clientId);

            using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            return await reader.ReadAsync(cancellationToken) ? MapCustomer(reader) : null;
        }

        public async Task<List<CustomerSubscriptionRowDto>> GetCustomerProductRowsAsync(int clientId, CancellationToken cancellationToken = default)
        {
            var list = new List<CustomerSubscriptionRowDto>();
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var cmd = (SqlCommand)conn.CreateCommand();
            cmd.CommandText = @"
                SELECT
                    p.Product_Id,
                    COALESCE(NULLIF(LTRIM(RTRIM(p.Product_Identifier)), ''), UPPER(p.Product_Code)) AS Product_Identifier,
                    p.Product_Code,
                    p.Product_Name,
                    ISNULL(p.Theme_Color, '#2563eb') AS Theme_Color,
                    cs.Subscription_Id,
                    CASE WHEN COL_LENGTH('dbo.Client_Subscription', 'Subscription_Code') IS NOT NULL THEN cs.Subscription_Code ELSE NULL END AS Subscription_Code,
                    CASE WHEN COL_LENGTH('dbo.Client_Subscription', 'Subscription_Mode') IS NOT NULL THEN cs.Subscription_Mode ELSE NULL END AS Subscription_Mode,
                    cs.Start_Date,
                    cs.End_Date,
                    cs.Subscription_Status,
                    ISNULL(cs.Active_Users, 0) AS Licences_Used,
                    ISNULL(cs.Licensed_Users, 0) AS Licence_Count,
                    CASE WHEN COL_LENGTH('dbo.Client_Subscription', 'Env_Reference') IS NOT NULL THEN cs.Env_Reference ELSE NULL END AS Env_Reference,
                    CASE WHEN COL_LENGTH('dbo.Client_Subscription', 'Activated_Date') IS NOT NULL THEN cs.Activated_Date ELSE cs.Created_Date END AS Activated_Date,
                    COALESCE(cs.Modified_Date, cs.Created_Date) AS Updated_Date
                FROM dbo.Product_Master p
                LEFT JOIN dbo.Client_Subscription cs
                    ON cs.Client_Id = @ClientId
                   AND UPPER(cs.Product_Code) = UPPER(p.Product_Code)
                WHERE p.Is_Active = 1
                  AND ISNULL(p.Is_Sellable, 1) = 1
                  AND UPPER(p.Product_Code) NOT IN ('ADMIN', 'CRM', 'TICKET', 'ESPORTAL')
                ORDER BY p.Sort_Order ASC, p.Product_Id ASC;";
            cmd.Parameters.AddWithValue("@ClientId", clientId);

            using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                list.Add(MapRow(reader));
            }
            return list;
        }

        public async Task<CustomerSubscriptionRowDto?> GetSubscriptionByIdAsync(int subscriptionId, CancellationToken cancellationToken = default)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var cmd = (SqlCommand)conn.CreateCommand();
            cmd.CommandText = @"
                SELECT TOP 1
                    ISNULL(p.Product_Id, 0) AS Product_Id,
                    COALESCE(NULLIF(LTRIM(RTRIM(p.Product_Identifier)), ''), UPPER(cs.Product_Code)) AS Product_Identifier,
                    cs.Product_Code,
                    ISNULL(p.Product_Name, cs.Product_Code) AS Product_Name,
                    ISNULL(p.Theme_Color, '#2563eb') AS Theme_Color,
                    cs.Subscription_Id,
                    CASE WHEN COL_LENGTH('dbo.Client_Subscription', 'Subscription_Code') IS NOT NULL THEN cs.Subscription_Code ELSE NULL END AS Subscription_Code,
                    CASE WHEN COL_LENGTH('dbo.Client_Subscription', 'Subscription_Mode') IS NOT NULL THEN cs.Subscription_Mode ELSE NULL END AS Subscription_Mode,
                    cs.Start_Date,
                    cs.End_Date,
                    cs.Subscription_Status,
                    ISNULL(cs.Active_Users, 0) AS Licences_Used,
                    ISNULL(cs.Licensed_Users, 0) AS Licence_Count,
                    CASE WHEN COL_LENGTH('dbo.Client_Subscription', 'Env_Reference') IS NOT NULL THEN cs.Env_Reference ELSE NULL END AS Env_Reference,
                    CASE WHEN COL_LENGTH('dbo.Client_Subscription', 'Activated_Date') IS NOT NULL THEN cs.Activated_Date ELSE cs.Created_Date END AS Activated_Date,
                    COALESCE(cs.Modified_Date, cs.Created_Date) AS Updated_Date
                FROM dbo.Client_Subscription cs
                LEFT JOIN dbo.Product_Master p ON UPPER(p.Product_Code) = UPPER(cs.Product_Code)
                WHERE cs.Subscription_Id = @SubscriptionId;";
            cmd.Parameters.AddWithValue("@SubscriptionId", subscriptionId);

            using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            return await reader.ReadAsync(cancellationToken) ? MapRow(reader) : null;
        }

        public async Task<CustomerSubscriptionRowDto?> GetByClientAndProductAsync(int clientId, string productCode, CancellationToken cancellationToken = default)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var cmd = (SqlCommand)conn.CreateCommand();
            cmd.CommandText = @"
                SELECT TOP 1
                    ISNULL(p.Product_Id, 0) AS Product_Id,
                    COALESCE(NULLIF(LTRIM(RTRIM(p.Product_Identifier)), ''), UPPER(cs.Product_Code)) AS Product_Identifier,
                    cs.Product_Code,
                    ISNULL(p.Product_Name, cs.Product_Code) AS Product_Name,
                    ISNULL(p.Theme_Color, '#2563eb') AS Theme_Color,
                    cs.Subscription_Id,
                    CASE WHEN COL_LENGTH('dbo.Client_Subscription', 'Subscription_Code') IS NOT NULL THEN cs.Subscription_Code ELSE NULL END AS Subscription_Code,
                    CASE WHEN COL_LENGTH('dbo.Client_Subscription', 'Subscription_Mode') IS NOT NULL THEN cs.Subscription_Mode ELSE NULL END AS Subscription_Mode,
                    cs.Start_Date,
                    cs.End_Date,
                    cs.Subscription_Status,
                    ISNULL(cs.Active_Users, 0) AS Licences_Used,
                    ISNULL(cs.Licensed_Users, 0) AS Licence_Count,
                    CASE WHEN COL_LENGTH('dbo.Client_Subscription', 'Env_Reference') IS NOT NULL THEN cs.Env_Reference ELSE NULL END AS Env_Reference,
                    CASE WHEN COL_LENGTH('dbo.Client_Subscription', 'Activated_Date') IS NOT NULL THEN cs.Activated_Date ELSE cs.Created_Date END AS Activated_Date,
                    COALESCE(cs.Modified_Date, cs.Created_Date) AS Updated_Date
                FROM dbo.Client_Subscription cs
                LEFT JOIN dbo.Product_Master p ON UPPER(p.Product_Code) = UPPER(cs.Product_Code)
                WHERE cs.Client_Id = @ClientId AND UPPER(cs.Product_Code) = UPPER(@ProductCode);";
            cmd.Parameters.AddWithValue("@ClientId", clientId);
            cmd.Parameters.AddWithValue("@ProductCode", productCode.Trim());

            using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            return await reader.ReadAsync(cancellationToken) ? MapRow(reader) : null;
        }

        public async Task<int> UpsertSubscriptionAsync(SaveCustomerSubscriptionRequest req, string subCode, string envRef, int? userId, CancellationToken cancellationToken = default)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var cmd = (SqlCommand)conn.CreateCommand();
            cmd.CommandText = @"
                IF EXISTS (SELECT 1 FROM dbo.Client_Subscription WHERE Client_Id = @ClientId AND UPPER(Product_Code) = UPPER(@ProductCode))
                BEGIN
                    UPDATE dbo.Client_Subscription
                    SET Subscription_Mode   = @SubscriptionMode,
                        Subscription_Status = @SubscriptionStatus,
                        Start_Date          = @StartDate,
                        End_Date            = @EndDate,
                        Licensed_Users      = @LicenceCount,
                        Subscription_Code   = COALESCE(NULLIF(LTRIM(RTRIM(Subscription_Code)), ''), @SubCode),
                        Env_Reference       = COALESCE(NULLIF(LTRIM(RTRIM(Env_Reference)), ''), @EnvRef),
                        Activated_Date      = CASE WHEN @SubscriptionStatus = 'Active' AND Activated_Date IS NULL THEN GETUTCDATE() ELSE Activated_Date END,
                        Is_Active           = CASE WHEN @SubscriptionStatus IN ('Active', 'Trial', 'Pending Activation') THEN 'Y' ELSE 'N' END,
                        Modified_By         = @UserId,
                        Modified_Date       = GETUTCDATE()
                    WHERE Client_Id = @ClientId AND UPPER(Product_Code) = UPPER(@ProductCode);

                    SELECT TOP 1 Subscription_Id FROM dbo.Client_Subscription WHERE Client_Id = @ClientId AND UPPER(Product_Code) = UPPER(@ProductCode);
                END
                ELSE
                BEGIN
                    INSERT INTO dbo.Client_Subscription (
                        Client_Id, Product_Code, Subscription_Type, Subscription_Mode,
                        Subscription_Code, Env_Reference, Subscription_Status,
                        Start_Date, End_Date, Licensed_Users, Active_Users,
                        Activated_Date, Is_Active, Created_By, Created_Date, Modified_Date
                    )
                    VALUES (
                        @ClientId, @ProductCode, 'Subscription', @SubscriptionMode,
                        @SubCode, @EnvRef, @SubscriptionStatus,
                        @StartDate, @EndDate, @LicenceCount, 0,
                        CASE WHEN @SubscriptionStatus = 'Active' THEN GETUTCDATE() ELSE NULL END,
                        CASE WHEN @SubscriptionStatus IN ('Active', 'Trial', 'Pending Activation') THEN 'Y' ELSE 'N' END,
                        @UserId, GETUTCDATE(), GETUTCDATE()
                    );
                    SELECT CAST(SCOPE_IDENTITY() AS INT);
                END";

            cmd.Parameters.AddWithValue("@ClientId", req.ClientId);
            cmd.Parameters.AddWithValue("@ProductCode", req.ProductCode.Trim().ToUpperInvariant());
            cmd.Parameters.AddWithValue("@SubscriptionMode", (object?)req.SubscriptionMode ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@SubscriptionStatus", req.SubscriptionStatus.Trim());
            cmd.Parameters.AddWithValue("@StartDate", req.StartDate.Date);
            cmd.Parameters.AddWithValue("@EndDate", req.EndDate.Date);
            cmd.Parameters.AddWithValue("@LicenceCount", req.LicenceCount);
            cmd.Parameters.AddWithValue("@SubCode", subCode);
            cmd.Parameters.AddWithValue("@EnvRef", envRef);
            cmd.Parameters.AddWithValue("@UserId", (object?)userId ?? DBNull.Value);

            return Convert.ToInt32(await cmd.ExecuteScalarAsync(cancellationToken));
        }

        public async Task<bool> UpdateStatusAsync(int subscriptionId, string status, int? userId, CancellationToken cancellationToken = default)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var cmd = (SqlCommand)conn.CreateCommand();
            cmd.CommandText = @"
                UPDATE dbo.Client_Subscription
                SET Subscription_Status = @Status,
                    Activated_Date      = CASE WHEN @Status = 'Active' AND Activated_Date IS NULL THEN GETUTCDATE() ELSE Activated_Date END,
                    Is_Active           = CASE WHEN @Status IN ('Active', 'Trial', 'Pending Activation') THEN 'Y' ELSE 'N' END,
                    Modified_By         = @UserId,
                    Modified_Date       = GETUTCDATE()
                WHERE Subscription_Id = @SubscriptionId;";
            cmd.Parameters.AddWithValue("@SubscriptionId", subscriptionId);
            cmd.Parameters.AddWithValue("@Status", status);
            cmd.Parameters.AddWithValue("@UserId", (object?)userId ?? DBNull.Value);
            return await cmd.ExecuteNonQueryAsync(cancellationToken) > 0;
        }

        public async Task<bool> ExtendValidityAsync(int subscriptionId, DateTime newEndDate, int? userId, CancellationToken cancellationToken = default)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var cmd = (SqlCommand)conn.CreateCommand();
            cmd.CommandText = @"
                UPDATE dbo.Client_Subscription
                SET End_Date      = @NewEndDate,
                    Modified_By   = @UserId,
                    Modified_Date = GETUTCDATE()
                WHERE Subscription_Id = @SubscriptionId;";
            cmd.Parameters.AddWithValue("@SubscriptionId", subscriptionId);
            cmd.Parameters.AddWithValue("@NewEndDate", newEndDate.Date);
            cmd.Parameters.AddWithValue("@UserId", (object?)userId ?? DBNull.Value);
            return await cmd.ExecuteNonQueryAsync(cancellationToken) > 0;
        }

        public async Task<bool> RenewAsync(int subscriptionId, DateTime newEndDate, int? userId, CancellationToken cancellationToken = default)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var cmd = (SqlCommand)conn.CreateCommand();
            cmd.CommandText = @"
                UPDATE dbo.Client_Subscription
                SET End_Date            = @NewEndDate,
                    Subscription_Status = 'Active',
                    Activated_Date      = COALESCE(Activated_Date, GETUTCDATE()),
                    Is_Active           = 'Y',
                    Modified_By         = @UserId,
                    Modified_Date       = GETUTCDATE()
                WHERE Subscription_Id = @SubscriptionId;";
            cmd.Parameters.AddWithValue("@SubscriptionId", subscriptionId);
            cmd.Parameters.AddWithValue("@NewEndDate", newEndDate.Date);
            cmd.Parameters.AddWithValue("@UserId", (object?)userId ?? DBNull.Value);
            return await cmd.ExecuteNonQueryAsync(cancellationToken) > 0;
        }

        public async Task<CustomerProductMatrixDto> GetCustomerProductMatrixAsync(string? search = null, CancellationToken cancellationToken = default)
        {
            var result = new CustomerProductMatrixDto();
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);

            // 1. Load active sellable products
            using (var prodCmd = (SqlCommand)conn.CreateCommand())
            {
                prodCmd.CommandText = @"
                    SELECT
                        p.Product_Id,
                        COALESCE(NULLIF(LTRIM(RTRIM(p.Product_Identifier)), ''), UPPER(p.Product_Code)) AS Product_Identifier,
                        UPPER(LTRIM(RTRIM(p.Product_Code))) AS Product_Code,
                        p.Product_Name,
                        ISNULL(p.Theme_Color, '#2563eb') AS Theme_Color
                    FROM dbo.Product_Master p
                    WHERE p.Is_Active = 1
                      AND ISNULL(p.Is_Sellable, 1) = 1
                      AND UPPER(p.Product_Code) NOT IN ('ADMIN', 'CRM', 'TICKET', 'ESPORTAL', 'PAYROLL', 'PW_PAYROLL')
                    ORDER BY p.Sort_Order ASC, p.Product_Id ASC;";
                using var r = await prodCmd.ExecuteReaderAsync(cancellationToken);
                while (await r.ReadAsync(cancellationToken))
                {
                    result.Products.Add(new MatrixProductHeaderDto
                    {
                        ProductId = Convert.ToInt32(r["Product_Id"]),
                        ProductIdentifier = r["Product_Identifier"]?.ToString() ?? string.Empty,
                        ProductCode = r["Product_Code"]?.ToString() ?? string.Empty,
                        ProductName = r["Product_Name"]?.ToString() ?? string.Empty,
                        ThemeColor = r["Theme_Color"]?.ToString() ?? "#2563eb"
                    });
                }
            }

            // 2. Load customers
            var customerMap = new Dictionary<int, CustomerMatrixRowDto>();
            using (var custCmd = (SqlCommand)conn.CreateCommand())
            {
                custCmd.CommandText = @"
                    SELECT
                        c.Client_Id,
                        COALESCE(NULLIF(LTRIM(RTRIM(c.Customer_Code)), ''), 'CUST-' + RIGHT('000' + CAST(c.Client_Id AS VARCHAR(10)), 3)) AS Customer_Code,
                        c.Client_Name,
                        COALESCE(NULLIF(LTRIM(RTRIM(c.Customer_Status)), ''), CASE WHEN c.Is_Active = 'Y' THEN 'Active' ELSE 'Inactive' END) AS Customer_Status
                    FROM dbo.Client_Master c
                    WHERE ISNULL(c.Is_Active, 'Y') = 'Y'
                      AND (
                          @Search IS NULL
                          OR c.Client_Name LIKE '%' + @Search + '%'
                          OR c.Customer_Code LIKE '%' + @Search + '%'
                      )
                    ORDER BY c.Client_Name ASC;";
                custCmd.Parameters.AddWithValue("@Search", string.IsNullOrWhiteSpace(search) ? DBNull.Value : search.Trim());

                using var r = await custCmd.ExecuteReaderAsync(cancellationToken);
                while (await r.ReadAsync(cancellationToken))
                {
                    int clientId = Convert.ToInt32(r["Client_Id"]);
                    var row = new CustomerMatrixRowDto
                    {
                        ClientId = clientId,
                        CustomerCode = r["Customer_Code"]?.ToString() ?? string.Empty,
                        ClientName = r["Client_Name"]?.ToString() ?? string.Empty,
                        CustomerStatus = r["Customer_Status"]?.ToString() ?? "Active"
                    };
                    customerMap[clientId] = row;
                    result.Customers.Add(row);
                }
            }

            if (result.Customers.Count == 0 || result.Products.Count == 0)
                return result;

            // 3. Load subscriptions
            var subs = new Dictionary<(int ClientId, string ProductCode), (int SubId, string? SubCode, string? Mode, string Status, DateTime? StartDate, DateTime? EndDate, int Used, int Limit, string? EnvRef, DateTime? Activated, DateTime? Updated)>();
            using (var subCmd = (SqlCommand)conn.CreateCommand())
            {
                subCmd.CommandText = @"
                    SELECT
                        Subscription_Id,
                        Client_Id,
                        UPPER(LTRIM(RTRIM(Product_Code))) AS Product_Code,
                        CASE WHEN COL_LENGTH('dbo.Client_Subscription', 'Subscription_Code') IS NOT NULL THEN Subscription_Code ELSE NULL END AS Subscription_Code,
                        CASE WHEN COL_LENGTH('dbo.Client_Subscription', 'Subscription_Mode') IS NOT NULL THEN Subscription_Mode ELSE NULL END AS Subscription_Mode,
                        Subscription_Status,
                        Start_Date,
                        End_Date,
                        ISNULL(Active_Users, 0) AS Licences_Used,
                        ISNULL(Licensed_Users, 0) AS Licence_Count,
                        CASE WHEN COL_LENGTH('dbo.Client_Subscription', 'Env_Reference') IS NOT NULL THEN Env_Reference ELSE NULL END AS Env_Reference,
                        CASE WHEN COL_LENGTH('dbo.Client_Subscription', 'Activated_Date') IS NOT NULL THEN Activated_Date ELSE Created_Date END AS Activated_Date,
                        COALESCE(Modified_Date, Created_Date) AS Updated_Date
                    FROM dbo.Client_Subscription;";
                using var r = await subCmd.ExecuteReaderAsync(cancellationToken);
                while (await r.ReadAsync(cancellationToken))
                {
                    int cid = Convert.ToInt32(r["Client_Id"]);
                    string pcode = r["Product_Code"]?.ToString() ?? string.Empty;
                    subs[(cid, pcode)] = (
                        Convert.ToInt32(r["Subscription_Id"]),
                        r["Subscription_Code"] == DBNull.Value ? null : r["Subscription_Code"]?.ToString(),
                        r["Subscription_Mode"] == DBNull.Value ? null : r["Subscription_Mode"]?.ToString(),
                        r["Subscription_Status"]?.ToString() ?? "Active",
                        r["Start_Date"] == DBNull.Value ? null : Convert.ToDateTime(r["Start_Date"]),
                        r["End_Date"] == DBNull.Value ? null : Convert.ToDateTime(r["End_Date"]),
                        Convert.ToInt32(r["Licences_Used"]),
                        Convert.ToInt32(r["Licence_Count"]),
                        r["Env_Reference"] == DBNull.Value ? null : r["Env_Reference"]?.ToString(),
                        r["Activated_Date"] == DBNull.Value ? null : Convert.ToDateTime(r["Activated_Date"]),
                        r["Updated_Date"] == DBNull.Value ? null : Convert.ToDateTime(r["Updated_Date"])
                    );
                }
            }

            // 4. Load latest Tech Config status (without returning any secrets/connection strings)
            var tech = new Dictionary<(int ClientId, string ProductCode), (bool IsConfigured, string? DeploymentType, DateTime? Updated)>();
            using (var techCmd = (SqlCommand)conn.CreateCommand())
            {
                techCmd.CommandText = @"
                    SELECT
                        Client_Id,
                        UPPER(LTRIM(RTRIM(Product_Code))) AS Product_Code,
                        Deployment_Type,
                        Is_Active,
                        CASE WHEN NULLIF(LTRIM(RTRIM(Api_Url)), '') IS NOT NULL
                               OR NULLIF(LTRIM(RTRIM(Database_Name)), '') IS NOT NULL
                               OR NULLIF(LTRIM(RTRIM(Connection_String)), '') IS NOT NULL
                             THEN 1 ELSE 0 END AS Has_Config,
                        COALESCE(Modified_Date, Created_Date) AS Updated_Date
                    FROM dbo.Client_Technical_Config
                    ORDER BY Config_Id DESC;";
                using var r = await techCmd.ExecuteReaderAsync(cancellationToken);
                while (await r.ReadAsync(cancellationToken))
                {
                    int cid = Convert.ToInt32(r["Client_Id"]);
                    string pcode = r["Product_Code"]?.ToString() ?? string.Empty;
                    if (tech.ContainsKey((cid, pcode))) continue;

                    bool active = string.Equals(r["Is_Active"]?.ToString(), "Y", StringComparison.OrdinalIgnoreCase);
                    bool hasCfg = Convert.ToInt32(r["Has_Config"]) == 1;
                    tech[(cid, pcode)] = (
                        active && hasCfg,
                        r["Deployment_Type"] == DBNull.Value ? null : r["Deployment_Type"]?.ToString(),
                        r["Updated_Date"] == DBNull.Value ? null : Convert.ToDateTime(r["Updated_Date"])
                    );
                }
            }

            // 5. Assemble grid cells
            foreach (var cust in result.Customers)
            {
                foreach (var prod in result.Products)
                {
                    bool hasSub = subs.TryGetValue((cust.ClientId, prod.ProductCode), out var sub);
                    bool hasTech = tech.TryGetValue((cust.ClientId, prod.ProductCode), out var tc);

                    string publishStatus;
                    if (!hasSub || prod.ProductCode == "BST")
                    {
                        publishStatus = "Not required";
                    }
                    else if (hasTech && tc.IsConfigured)
                    {
                        publishStatus = "Configured";
                    }
                    else
                    {
                        publishStatus = "Missing or outdated";
                    }

                    cust.Cells.Add(new CustomerMatrixCellDto
                    {
                        ProductCode = prod.ProductCode,
                        ProductIdentifier = prod.ProductIdentifier,
                        ProductName = prod.ProductName,
                        ThemeColor = prod.ThemeColor,
                        IsSubscribed = hasSub,
                        SubscriptionId = hasSub ? sub.SubId : null,
                        SubscriptionCode = hasSub ? sub.SubCode : null,
                        SubscriptionMode = hasSub ? sub.Mode : null,
                        SubscriptionStatus = hasSub ? sub.Status : "Not Subscribed",
                        StartDate = hasSub ? sub.StartDate : null,
                        EndDate = hasSub ? sub.EndDate : null,
                        PublishStatus = publishStatus,
                        LicencesUsed = hasSub ? sub.Used : 0,
                        LicenceCount = hasSub ? sub.Limit : 0,
                        EnvReference = hasSub ? sub.EnvRef : null,
                        DeploymentType = hasTech ? tc.DeploymentType : null,
                        ActivatedDate = hasSub ? sub.Activated : null,
                        LastUpdated = hasTech && tc.Updated.HasValue ? tc.Updated : (hasSub ? sub.Updated : null)
                    });
                }
            }

            return result;
        }

        private static CustomerPickerDto MapCustomer(IDataRecord r) => new()
        {
            ClientId = Convert.ToInt32(r["Client_Id"]),
            CustomerCode = r["Customer_Code"]?.ToString() ?? string.Empty,
            ClientName = r["Client_Name"]?.ToString() ?? string.Empty,
            CustomerStatus = r["Customer_Status"]?.ToString() ?? "Active",
            PrimaryContactName = r["Primary_Contact_Name"] == DBNull.Value ? null : r["Primary_Contact_Name"]?.ToString(),
            PrimaryContactPhone = r["Primary_Contact_Phone"] == DBNull.Value ? null : r["Primary_Contact_Phone"]?.ToString()
        };

        private static CustomerSubscriptionRowDto MapRow(IDataRecord r)
        {
            bool hasSub = r["Subscription_Id"] != DBNull.Value;
            return new CustomerSubscriptionRowDto
            {
                ProductId = Convert.ToInt32(r["Product_Id"]),
                ProductIdentifier = r["Product_Identifier"]?.ToString() ?? string.Empty,
                ProductCode = r["Product_Code"]?.ToString() ?? string.Empty,
                ProductName = r["Product_Name"]?.ToString() ?? string.Empty,
                ThemeColor = r["Theme_Color"]?.ToString() ?? "#2563eb",
                IsSubscribed = hasSub,
                SubscriptionId = hasSub ? Convert.ToInt32(r["Subscription_Id"]) : null,
                SubscriptionCode = r["Subscription_Code"] == DBNull.Value ? null : r["Subscription_Code"]?.ToString(),
                SubscriptionMode = r["Subscription_Mode"] == DBNull.Value ? null : r["Subscription_Mode"]?.ToString(),
                StartDate = r["Start_Date"] == DBNull.Value ? null : Convert.ToDateTime(r["Start_Date"]),
                EndDate = r["End_Date"] == DBNull.Value ? null : Convert.ToDateTime(r["End_Date"]),
                SubscriptionStatus = hasSub
                    ? (r["Subscription_Status"] == DBNull.Value ? "Active" : r["Subscription_Status"]?.ToString() ?? "Active")
                    : "Not Subscribed",
                LicencesUsed = r["Licences_Used"] == DBNull.Value ? 0 : Convert.ToInt32(r["Licences_Used"]),
                LicenceCount = r["Licence_Count"] == DBNull.Value ? 0 : Convert.ToInt32(r["Licence_Count"]),
                EnvReference = r["Env_Reference"] == DBNull.Value ? null : r["Env_Reference"]?.ToString(),
                ActivatedDate = r["Activated_Date"] == DBNull.Value ? null : Convert.ToDateTime(r["Activated_Date"]),
                UpdatedDate = r["Updated_Date"] == DBNull.Value ? null : Convert.ToDateTime(r["Updated_Date"])
            };
        }
    }
}
