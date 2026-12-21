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
