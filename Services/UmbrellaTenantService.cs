using System.Data;
using Microsoft.Data.SqlClient;
using PROWESS_CRM.Data;
using PROWESS_CRM.Helpers;
using PROWESS_CRM.Models;

namespace PROWESS_CRM.Services
{
    public interface IUmbrellaTenantService
    {
        Task<UmbrellaClientResolutionDto?> ResolveClientAsync(string? customerCode, int? clientId, bool includeSensitiveTechConfig, string? productCode = null, CancellationToken cancellationToken = default);
    }

    public class UmbrellaTenantService : IUmbrellaTenantService
    {
        private readonly IDbConnectionFactory _connectionFactory;
        private readonly string? _techEncryptionKey;

        public UmbrellaTenantService(IDbConnectionFactory connectionFactory, IConfiguration configuration)
        {
            _connectionFactory = connectionFactory;
            _techEncryptionKey = configuration["TechnicalConfigEncryption:Key"];
        }

        public async Task<UmbrellaClientResolutionDto?> ResolveClientAsync(
            string? customerCode,
            int? clientId,
            bool includeSensitiveTechConfig,
            string? productCode = null,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(customerCode) && (!clientId.HasValue || clientId.Value <= 0))
                return null;

            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);

            // 1. Load Client Details
            UmbrellaClientInfoDto? client = null;
            using (var cmd = (SqlCommand)conn.CreateCommand())
            {
                cmd.CommandText = @"
                    SELECT TOP 1
                        c.Client_Id,
                        COALESCE(NULLIF(LTRIM(RTRIM(c.Customer_Code)), ''), 'CUST-' + RIGHT('000' + CAST(c.Client_Id AS VARCHAR(10)), 3)) AS Customer_Code,
                        c.Client_Name,
                        COALESCE(NULLIF(LTRIM(RTRIM(c.Customer_Status)), ''), CASE WHEN c.Is_Active = 'Y' THEN 'Active' ELSE 'Inactive' END) AS Customer_Status,
                        CASE WHEN ISNULL(c.Is_Active, 'Y') = 'Y' THEN 1 ELSE 0 END AS Is_Active,
                        (SELECT TOP 1 cc.Contact_Name FROM dbo.Client_Contact cc WHERE cc.Client_Id = c.Client_Id AND cc.Is_Active = 'Y' ORDER BY CASE WHEN cc.Is_Primary = 'Y' THEN 0 ELSE 1 END, cc.Contact_Id ASC) AS Primary_Contact_Name,
                        (SELECT TOP 1 COALESCE(NULLIF(cc.Mobile_No, ''), cc.Alternate_Mobile_No) FROM dbo.Client_Contact cc WHERE cc.Client_Id = c.Client_Id AND cc.Is_Active = 'Y' ORDER BY CASE WHEN cc.Is_Primary = 'Y' THEN 0 ELSE 1 END, cc.Contact_Id ASC) AS Primary_Contact_Phone
                    FROM dbo.Client_Master c
                    WHERE (@ClientId IS NOT NULL AND c.Client_Id = @ClientId)
                       OR (@CustomerCode IS NOT NULL AND UPPER(LTRIM(RTRIM(c.Customer_Code))) = UPPER(LTRIM(RTRIM(@CustomerCode))));";
                cmd.Parameters.AddWithValue("@ClientId", (object?)clientId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@CustomerCode", string.IsNullOrWhiteSpace(customerCode) ? DBNull.Value : customerCode.Trim());

                using var r = await cmd.ExecuteReaderAsync(cancellationToken);
                if (await r.ReadAsync(cancellationToken))
                {
                    client = new UmbrellaClientInfoDto
                    {
                        ClientId = Convert.ToInt32(r["Client_Id"]),
                        CustomerCode = r["Customer_Code"]?.ToString() ?? string.Empty,
                        ClientName = r["Client_Name"]?.ToString() ?? string.Empty,
                        CustomerStatus = r["Customer_Status"]?.ToString() ?? "Active",
                        IsActive = Convert.ToInt32(r["Is_Active"]) == 1,
                        PrimaryContactName = r["Primary_Contact_Name"] == DBNull.Value ? null : r["Primary_Contact_Name"]?.ToString(),
                        PrimaryContactPhone = r["Primary_Contact_Phone"] == DBNull.Value ? null : r["Primary_Contact_Phone"]?.ToString()
                    };
                }
            }

            if (client == null) return null;

            // 2. Load Tech Configs for this Client keyed by Product_Code
            var techByProduct = new Dictionary<string, UmbrellaProductTechConfigDto>(StringComparer.OrdinalIgnoreCase);
            using (var techCmd = (SqlCommand)conn.CreateCommand())
            {
                techCmd.CommandText = @"
                    SELECT
                        Product_Code, Deployment_Type, Sql_Version, Server_Host, Port,
                        Database_Name, DB_User, DB_Password, Connection_String,
                        Published_App_Url, Api_Url, Is_Active, Technical_Remarks
                    FROM dbo.Client_Technical_Config
                    WHERE Client_Id = @ClientId
                    ORDER BY Config_Id DESC;";
                techCmd.Parameters.AddWithValue("@ClientId", client.ClientId);

                using var r = await techCmd.ExecuteReaderAsync(cancellationToken);
                while (await r.ReadAsync(cancellationToken))
                {
                    string prodCode = (r["Product_Code"]?.ToString() ?? string.Empty).Trim().ToUpperInvariant();
                    if (string.IsNullOrEmpty(prodCode) || techByProduct.ContainsKey(prodCode)) continue;

                    var tech = new UmbrellaProductTechConfigDto
                    {
                        DeploymentType = r["Deployment_Type"] == DBNull.Value ? "Cloud" : r["Deployment_Type"]?.ToString() ?? "Cloud",
                        SqlVersion = r["Sql_Version"] == DBNull.Value ? null : r["Sql_Version"]?.ToString(),
                        PublishedAppUrl = r["Published_App_Url"] == DBNull.Value ? null : r["Published_App_Url"]?.ToString(),
                        ApiUrl = r["Api_Url"] == DBNull.Value ? null : r["Api_Url"]?.ToString(),
                        IsTechActive = r["Is_Active"] == DBNull.Value ? "Y" : r["Is_Active"]?.ToString() ?? "Y",
                        TechnicalRemarks = r["Technical_Remarks"] == DBNull.Value ? null : r["Technical_Remarks"]?.ToString()
                    };

                    if (includeSensitiveTechConfig)
                    {
                        string? host = DecryptSafe(r["Server_Host"]);
                        string? dbName = DecryptSafe(r["Database_Name"]);
                        string? dbUser = DecryptSafe(r["DB_User"]);
                        string? dbPass = DecryptSafe(r["DB_Password"]);
                        string? rawConn = DecryptSafe(r["Connection_String"]);
                        int? port = r["Port"] == DBNull.Value ? null : Convert.ToInt32(r["Port"]);

                        if (string.IsNullOrWhiteSpace(rawConn) && !string.IsNullOrWhiteSpace(host) && !string.IsNullOrWhiteSpace(dbName))
                        {
                            var sb = new SqlConnectionStringBuilder
                            {
                                DataSource = port.HasValue && port.Value > 0 && port.Value != 1433 ? $"{host},{port.Value}" : host,
                                InitialCatalog = dbName,
                                UserID = dbUser ?? string.Empty,
                                Password = dbPass ?? string.Empty,
                                TrustServerCertificate = true,
                                MultipleActiveResultSets = true
                            };
                            rawConn = sb.ConnectionString;
                        }

                        tech.ServerHost = host;
                        tech.Port = port;
                        tech.DatabaseName = dbName;
                        tech.ConnectionString = string.IsNullOrWhiteSpace(rawConn)
                            ? null
                            : TechnicalConfigEncryptionHelper.Encrypt(rawConn, _techEncryptionKey);
                    }

                    techByProduct[prodCode] = tech;
                }
            }

            // 3. Load All Sellable Products + Subscription Status for this Client
            var products = new List<UmbrellaProductItemDto>();
            using (var prodCmd = (SqlCommand)conn.CreateCommand())
            {
                prodCmd.CommandText = @"
                    SELECT
                        p.Product_Id,
                        COALESCE(NULLIF(LTRIM(RTRIM(p.Product_Identifier)), ''), UPPER(p.Product_Code)) AS Product_Identifier,
                        p.Product_Code,
                        p.Product_Name,
                        CASE WHEN COL_LENGTH('dbo.Product_Master', 'Category') IS NOT NULL THEN p.Category ELSE NULL END AS Category,
                        CASE WHEN COL_LENGTH('dbo.Product_Master', 'Product_Type') IS NOT NULL THEN p.Product_Type ELSE NULL END AS Product_Type,
                        CASE WHEN COL_LENGTH('dbo.Product_Master', 'Is_Standalone') IS NOT NULL THEN ISNULL(p.Is_Standalone, 1) ELSE 1 END AS Is_Standalone,
                        CASE WHEN COL_LENGTH('dbo.Product_Master', 'Is_Suite_App') IS NOT NULL THEN ISNULL(p.Is_Suite_App, 1) ELSE 1 END AS Is_Suite_App,
                        CASE WHEN COL_LENGTH('dbo.Product_Master', 'App_Identifier') IS NOT NULL THEN p.App_Identifier ELSE NULL END AS App_Identifier,
                        CASE WHEN COL_LENGTH('dbo.Product_Master', 'Current_Version') IS NOT NULL THEN p.Current_Version ELSE NULL END AS Current_Version,
                        cs.Subscription_Id,
                        CASE WHEN COL_LENGTH('dbo.Client_Subscription', 'Subscription_Code') IS NOT NULL THEN cs.Subscription_Code ELSE NULL END AS Subscription_Code,
                        CASE WHEN COL_LENGTH('dbo.Client_Subscription', 'Subscription_Mode') IS NOT NULL THEN cs.Subscription_Mode ELSE NULL END AS Subscription_Mode,
                        cs.Subscription_Status,
                        cs.Start_Date,
                        cs.End_Date,
                        ISNULL(cs.Licensed_Users, 0) AS Licence_Count,
                        ISNULL(cs.Active_Users, 0) AS Licences_Used,
                        CASE WHEN COL_LENGTH('dbo.Client_Subscription', 'Env_Reference') IS NOT NULL THEN cs.Env_Reference ELSE NULL END AS Env_Reference
                    FROM dbo.Product_Master p
                    LEFT JOIN dbo.Client_Subscription cs
                        ON cs.Client_Id = @ClientId
                       AND UPPER(cs.Product_Code) = UPPER(p.Product_Code)
                    WHERE p.Is_Active = 1
                      AND ISNULL(p.Is_Sellable, 1) = 1
                      AND UPPER(p.Product_Code) NOT IN ('ADMIN', 'CRM', 'TICKET', 'ESPORTAL', 'PAYROLL', 'PW_PAYROLL')
                    ORDER BY p.Sort_Order ASC, p.Product_Id ASC;";
                prodCmd.Parameters.AddWithValue("@ClientId", client.ClientId);

                using var r = await prodCmd.ExecuteReaderAsync(cancellationToken);
                while (await r.ReadAsync(cancellationToken))
                {
                    bool isSub = r["Subscription_Id"] != DBNull.Value;
                    string status = isSub
                        ? (r["Subscription_Status"]?.ToString() ?? "Active")
                        : "Not Subscribed";
                    DateTime? endDate = r["End_Date"] == DBNull.Value ? null : Convert.ToDateTime(r["End_Date"]);
                    bool notExpired = !endDate.HasValue || endDate.Value.Date >= DateTime.UtcNow.Date;
                    bool isEntitled = client.IsActive
                        && isSub
                        && notExpired
                        && (status.Equals("Active", StringComparison.OrdinalIgnoreCase) || status.Equals("Trial", StringComparison.OrdinalIgnoreCase));

                    string prodCode = (r["Product_Code"]?.ToString() ?? string.Empty).Trim().ToUpperInvariant();
                    techByProduct.TryGetValue(prodCode, out var tech);

                    products.Add(new UmbrellaProductItemDto
                    {
                        ProductId = Convert.ToInt32(r["Product_Id"]),
                        ProductIdentifier = r["Product_Identifier"]?.ToString() ?? string.Empty,
                        ProductCode = prodCode,
                        ProductName = r["Product_Name"]?.ToString() ?? string.Empty,
                        Category = r["Category"] == DBNull.Value ? null : r["Category"]?.ToString(),
                        ProductType = r["Product_Type"] == DBNull.Value ? null : r["Product_Type"]?.ToString(),
                        IsStandalone = Convert.ToBoolean(r["Is_Standalone"]),
                        IsSuiteApp = Convert.ToBoolean(r["Is_Suite_App"]),
                        AppIdentifier = r["App_Identifier"] == DBNull.Value ? null : r["App_Identifier"]?.ToString(),
                        CurrentVersion = r["Current_Version"] == DBNull.Value ? null : r["Current_Version"]?.ToString(),
                        IsSubscribed = isSub,
                        SubscriptionId = isSub ? Convert.ToInt32(r["Subscription_Id"]) : null,
                        SubscriptionCode = r["Subscription_Code"] == DBNull.Value ? null : r["Subscription_Code"]?.ToString(),
                        SubscriptionMode = r["Subscription_Mode"] == DBNull.Value ? null : r["Subscription_Mode"]?.ToString(),
                        SubscriptionStatus = status,
                        IsEntitled = isEntitled,
                        StartDate = r["Start_Date"] == DBNull.Value ? null : Convert.ToDateTime(r["Start_Date"]),
                        EndDate = endDate,
                        LicenceCount = Convert.ToInt32(r["Licence_Count"]),
                        LicencesUsed = Convert.ToInt32(r["Licences_Used"]),
                        EnvReference = r["Env_Reference"] == DBNull.Value ? null : r["Env_Reference"]?.ToString(),
                        TechConfig = tech
                    });
                }
            }

            if (!string.IsNullOrWhiteSpace(productCode))
            {
                string filter = productCode.Trim();
                products = products
                    .Where(p => string.Equals(p.ProductCode, filter, StringComparison.OrdinalIgnoreCase)
                             || string.Equals(p.ProductIdentifier, filter, StringComparison.OrdinalIgnoreCase))
                    .ToList();
            }

            return new UmbrellaClientResolutionDto
            {
                Client = client,
                Products = products
            };
        }

        private string? DecryptSafe(object dbVal)
        {
            if (dbVal == null || dbVal == DBNull.Value) return null;
            var raw = dbVal.ToString();
            if (string.IsNullOrWhiteSpace(raw)) return null;
            try
            {
                return TechnicalConfigEncryptionHelper.Decrypt(raw, _techEncryptionKey);
            }
            catch
            {
                return raw;
            }
        }
    }
}
