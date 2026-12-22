using System.Data;
using Microsoft.Data.SqlClient;
using PROWESS_CRM.Models;

namespace PROWESS_CRM.Data
{
    public interface IProductAdminRepository
    {
        Task<IEnumerable<ProductAdminDto>> GetAllProductsAsync(string? search = null, string? status = null, CancellationToken cancellationToken = default);
        Task<ProductAdminDto?> GetByIdAsync(int productId, bool includeCustomers = false, CancellationToken cancellationToken = default);
        Task<bool> ExistsByIdentifierOrCodeAsync(string identifier, string code, int? excludeProductId = null, CancellationToken cancellationToken = default);
        Task<ProductAdminDto> CreateAsync(CreateProductAdminRequest request, int? userId, CancellationToken cancellationToken = default);
        Task<bool> UpdateAsync(int productId, UpdateProductAdminRequest request, int? userId, CancellationToken cancellationToken = default);
        Task<bool> ToggleStatusAsync(int productId, bool isActive, string status, int? userId, CancellationToken cancellationToken = default);
    }

    public class ProductAdminRepository : IProductAdminRepository
    {
        private readonly IDbConnectionFactory _connectionFactory;

        public ProductAdminRepository(IDbConnectionFactory connectionFactory)
        {
            _connectionFactory = connectionFactory;
        }

        public async Task<IEnumerable<ProductAdminDto>> GetAllProductsAsync(string? search = null, string? status = null, CancellationToken cancellationToken = default)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var cmd = (SqlCommand)conn.CreateCommand();

            cmd.CommandText = @"
                SELECT
                    p.Product_Id,
                    COALESCE(NULLIF(LTRIM(RTRIM(p.Product_Identifier)), ''), UPPER(p.Product_Code)) AS Product_Identifier,
                    p.Product_Code,
                    p.Product_Name,
                    p.Category,
                    p.Product_Type,
                    ISNULL(p.Is_Standalone, 1) AS Is_Standalone,
                    ISNULL(p.Is_Suite_App, 1) AS Is_Suite_App,
                    p.App_Identifier,
                    CASE WHEN COL_LENGTH('dbo.Product_Master', 'Android_Package') IS NOT NULL THEN p.Android_Package ELSE NULL END AS Android_Package,
                    CASE WHEN COL_LENGTH('dbo.Product_Master', 'Ios_Bundle') IS NOT NULL THEN p.Ios_Bundle ELSE NULL END AS Ios_Bundle,
                    p.Current_Version,
                    CASE WHEN COL_LENGTH('dbo.Product_Master', 'Web_Publish_Ref') IS NOT NULL THEN p.Web_Publish_Ref ELSE NULL END AS Web_Publish_Ref,
                    CASE WHEN COL_LENGTH('dbo.Product_Master', 'Mobile_Publish_Ref') IS NOT NULL THEN p.Mobile_Publish_Ref ELSE NULL END AS Mobile_Publish_Ref,
                    p.Description,
                    p.Icon_Name,
                    p.Theme_Color,
                    p.Sort_Order,
                    CASE
                        WHEN COL_LENGTH('dbo.Product_Master', 'Product_Status') IS NOT NULL AND p.Product_Status IS NOT NULL
                        THEN p.Product_Status
                        WHEN p.Is_Active = 1 THEN 'Active'
                        ELSE 'Inactive'
                    END AS Product_Status,
                    p.Is_Active,
                    p.Created_Date,
                    p.Updated_Date,
                    CASE
                        WHEN OBJECT_ID(N'[dbo].[Client_Subscription]', N'U') IS NOT NULL
                             AND COL_LENGTH('dbo.Client_Subscription', 'Product_Code') IS NOT NULL
                        THEN (
                            SELECT COUNT(DISTINCT cs.Client_Id)
                            FROM dbo.Client_Subscription cs
                            WHERE UPPER(cs.Product_Code) = UPPER(p.Product_Code)
                              AND cs.Subscription_Status IN ('Active', 'Trial')
                        )
                        ELSE 0
                    END AS Subscription_Count
                FROM dbo.Product_Master p
                WHERE ISNULL(p.Is_Sellable, 1) = 1
                  AND UPPER(p.Product_Code) NOT IN ('ADMIN', 'CRM', 'TICKET', 'ESPORTAL', 'PAYROLL', 'PW_PAYROLL')
                  AND (
                      @Search IS NULL
                      OR p.Product_Name LIKE '%' + @Search + '%'
                      OR p.Product_Code LIKE '%' + @Search + '%'
                      OR p.Product_Identifier LIKE '%' + @Search + '%'
                      OR p.Category LIKE '%' + @Search + '%'
                      OR p.App_Identifier LIKE '%' + @Search + '%'
                  )
                ORDER BY p.Sort_Order ASC, p.Product_Id ASC;";

            cmd.Parameters.AddWithValue("@Search", string.IsNullOrWhiteSpace(search) ? DBNull.Value : search.Trim());

            var list = new List<ProductAdminDto>();
            using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var dto = MapDto(reader);
                if (string.IsNullOrWhiteSpace(status) || status.Equals("All", StringComparison.OrdinalIgnoreCase) || dto.Status.Equals(status.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    list.Add(dto);
                }
            }
            return list;
        }

        public async Task<ProductAdminDto?> GetByIdAsync(int productId, bool includeCustomers = false, CancellationToken cancellationToken = default)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            ProductAdminDto? item = null;

            using (var cmd = (SqlCommand)conn.CreateCommand())
            {
                cmd.CommandText = @"
                    SELECT
                        p.Product_Id,
                        COALESCE(NULLIF(LTRIM(RTRIM(p.Product_Identifier)), ''), UPPER(p.Product_Code)) AS Product_Identifier,
                        p.Product_Code,
                        p.Product_Name,
                        p.Category,
                        p.Product_Type,
                        ISNULL(p.Is_Standalone, 1) AS Is_Standalone,
                        ISNULL(p.Is_Suite_App, 1) AS Is_Suite_App,
                        p.App_Identifier,
                        CASE WHEN COL_LENGTH('dbo.Product_Master', 'Android_Package') IS NOT NULL THEN p.Android_Package ELSE NULL END AS Android_Package,
                        CASE WHEN COL_LENGTH('dbo.Product_Master', 'Ios_Bundle') IS NOT NULL THEN p.Ios_Bundle ELSE NULL END AS Ios_Bundle,
                        p.Current_Version,
                        CASE WHEN COL_LENGTH('dbo.Product_Master', 'Web_Publish_Ref') IS NOT NULL THEN p.Web_Publish_Ref ELSE NULL END AS Web_Publish_Ref,
                        CASE WHEN COL_LENGTH('dbo.Product_Master', 'Mobile_Publish_Ref') IS NOT NULL THEN p.Mobile_Publish_Ref ELSE NULL END AS Mobile_Publish_Ref,
                        p.Description,
                        p.Icon_Name,
                        p.Theme_Color,
                        p.Sort_Order,
                        CASE
                            WHEN COL_LENGTH('dbo.Product_Master', 'Product_Status') IS NOT NULL AND p.Product_Status IS NOT NULL
                            THEN p.Product_Status
                            WHEN p.Is_Active = 1 THEN 'Active'
                            ELSE 'Inactive'
                        END AS Product_Status,
                        p.Is_Active,
                        p.Created_Date,
                        p.Updated_Date,
                        CASE
                            WHEN OBJECT_ID(N'[dbo].[Client_Subscription]', N'U') IS NOT NULL
                                 AND COL_LENGTH('dbo.Client_Subscription', 'Product_Code') IS NOT NULL
                            THEN (
                                SELECT COUNT(DISTINCT cs.Client_Id)
                                FROM dbo.Client_Subscription cs
                                WHERE UPPER(cs.Product_Code) = UPPER(p.Product_Code)
                                  AND cs.Subscription_Status IN ('Active', 'Trial')
                            )
                            ELSE 0
                        END AS Subscription_Count
                    FROM dbo.Product_Master p
                    WHERE p.Product_Id = @ProductId;";
                cmd.Parameters.AddWithValue("@ProductId", productId);

                using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
                if (await reader.ReadAsync(cancellationToken))
                {
                    item = MapDto(reader);
                }
            }

            if (item != null && includeCustomers)
            {
                using var custCmd = (SqlCommand)conn.CreateCommand();
                custCmd.CommandText = @"
                    SELECT TOP 8
                        c.Client_Id,
                        COALESCE(NULLIF(LTRIM(RTRIM(c.Customer_Code)), ''), 'CUST-' + RIGHT('000' + CAST(c.Client_Id AS VARCHAR(10)), 3)) AS Customer_Code,
                        c.Client_Name,
                        cs.Subscription_Status,
                        cs.End_Date
                    FROM dbo.Client_Subscription cs
                    INNER JOIN dbo.Client_Master c ON c.Client_Id = cs.Client_Id
                    WHERE UPPER(cs.Product_Code) = UPPER(@ProductCode)
                    ORDER BY CASE WHEN cs.Subscription_Status IN ('Active', 'Trial') THEN 0 ELSE 1 END, cs.End_Date DESC;";
                custCmd.Parameters.AddWithValue("@ProductCode", item.ProductCode);

                using var cr = await custCmd.ExecuteReaderAsync(cancellationToken);
                while (await cr.ReadAsync(cancellationToken))
                {
                    item.Customers.Add(new ProductCustomerPreviewDto
                    {
                        ClientId = Convert.ToInt32(cr["Client_Id"]),
                        CustomerCode = cr["Customer_Code"]?.ToString() ?? string.Empty,
                        ClientName = cr["Client_Name"]?.ToString() ?? string.Empty,
                        SubscriptionStatus = cr["Subscription_Status"]?.ToString() ?? "Active",
                        EndDate = cr["End_Date"] == DBNull.Value ? null : Convert.ToDateTime(cr["End_Date"])
                    });
                }
            }

            return item;
        }

        public async Task<bool> ExistsByIdentifierOrCodeAsync(string identifier, string code, int? excludeProductId = null, CancellationToken cancellationToken = default)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var cmd = (SqlCommand)conn.CreateCommand();
            cmd.CommandText = @"
                SELECT COUNT(1)
                FROM dbo.Product_Master
                WHERE (UPPER(Product_Identifier) = UPPER(@Identifier) OR UPPER(Product_Code) = UPPER(@Code))
                  AND (@ExcludeId IS NULL OR Product_Id <> @ExcludeId);";
            cmd.Parameters.AddWithValue("@Identifier", identifier.Trim());
            cmd.Parameters.AddWithValue("@Code", code.Trim());
            cmd.Parameters.AddWithValue("@ExcludeId", (object?)excludeProductId ?? DBNull.Value);

            var count = Convert.ToInt32(await cmd.ExecuteScalarAsync(cancellationToken));
            return count > 0;
        }

        public async Task<ProductAdminDto> CreateAsync(CreateProductAdminRequest request, int? userId, CancellationToken cancellationToken = default)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var cmd = (SqlCommand)conn.CreateCommand();
            cmd.CommandText = @"
                INSERT INTO dbo.Product_Master (
                    Product_Identifier, Product_Code, Product_Name, Category, Product_Type,
                    Is_Standalone, Is_Suite_App, App_Identifier, Android_Package, Ios_Bundle,
                    Current_Version, Web_Publish_Ref, Mobile_Publish_Ref,
                    Description, Icon_Name, Theme_Color, Sort_Order, Product_Status, Is_Active, Is_Sellable,
                    Created_Date, Updated_Date, Updated_By
                )
                VALUES (
                    @ProductIdentifier, @ProductCode, @ProductName, @Category, @ProductType,
                    @IsStandalone, @IsSuiteApp, @AppIdentifier, @AndroidPackage, @IosBundle,
                    @CurrentVersion, @WebPublishRef, @MobilePublishRef,
                    @Description, @IconName, @ThemeColor, @SortOrder, 'Draft', 0, 1,
                    GETUTCDATE(), GETUTCDATE(), @UpdatedBy
                );
                SELECT CAST(SCOPE_IDENTITY() AS INT);";

            cmd.Parameters.AddWithValue("@ProductIdentifier", request.ProductIdentifier.Trim().ToUpperInvariant());
            cmd.Parameters.AddWithValue("@ProductCode", request.ProductCode.Trim().ToUpperInvariant());
            cmd.Parameters.AddWithValue("@ProductName", request.ProductName.Trim());
            cmd.Parameters.AddWithValue("@Category", (object?)request.Category?.Trim() ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@ProductType", (object?)request.ProductType?.Trim() ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@IsStandalone", request.IsStandalone);
            cmd.Parameters.AddWithValue("@IsSuiteApp", request.IsSuiteApp);
            cmd.Parameters.AddWithValue("@AppIdentifier", (object?)request.AppIdentifier?.Trim() ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@AndroidPackage", (object?)request.AndroidPackage?.Trim() ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@IosBundle", (object?)request.IosBundle?.Trim() ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@CurrentVersion", (object?)request.CurrentVersion?.Trim() ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@WebPublishRef", (object?)request.WebPublishRef?.Trim() ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@MobilePublishRef", (object?)request.MobilePublishRef?.Trim() ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@Description", (object?)request.Description?.Trim() ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@IconName", string.IsNullOrWhiteSpace(request.IconName) ? "MdLayers" : request.IconName.Trim());
            cmd.Parameters.AddWithValue("@ThemeColor", string.IsNullOrWhiteSpace(request.ThemeColor) ? "#2563eb" : request.ThemeColor.Trim());
            cmd.Parameters.AddWithValue("@SortOrder", request.SortOrder);
            cmd.Parameters.AddWithValue("@UpdatedBy", (object?)userId ?? DBNull.Value);

            int newId = Convert.ToInt32(await cmd.ExecuteScalarAsync(cancellationToken));
            return (await GetByIdAsync(newId, false, cancellationToken))!;
        }

        public async Task<bool> UpdateAsync(int productId, UpdateProductAdminRequest request, int? userId, CancellationToken cancellationToken = default)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var cmd = (SqlCommand)conn.CreateCommand();
            cmd.CommandText = @"
                UPDATE dbo.Product_Master
                SET Product_Name       = @ProductName,
                    Category           = @Category,
                    Product_Type       = @ProductType,
                    Is_Standalone      = @IsStandalone,
                    Is_Suite_App       = @IsSuiteApp,
                    App_Identifier     = @AppIdentifier,
                    Android_Package    = @AndroidPackage,
                    Ios_Bundle         = @IosBundle,
                    Current_Version    = @CurrentVersion,
                    Web_Publish_Ref    = @WebPublishRef,
                    Mobile_Publish_Ref = @MobilePublishRef,
                    Description        = @Description,
                    Icon_Name          = @IconName,
                    Theme_Color        = @ThemeColor,
                    Sort_Order         = @SortOrder,
                    Updated_Date       = GETUTCDATE(),
                    Updated_By         = @UpdatedBy
                WHERE Product_Id = @ProductId;";

            cmd.Parameters.AddWithValue("@ProductId", productId);
            cmd.Parameters.AddWithValue("@ProductName", request.ProductName.Trim());
            cmd.Parameters.AddWithValue("@Category", (object?)request.Category?.Trim() ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@ProductType", (object?)request.ProductType?.Trim() ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@IsStandalone", request.IsStandalone);
            cmd.Parameters.AddWithValue("@IsSuiteApp", request.IsSuiteApp);
            cmd.Parameters.AddWithValue("@AppIdentifier", (object?)request.AppIdentifier?.Trim() ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@AndroidPackage", (object?)request.AndroidPackage?.Trim() ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@IosBundle", (object?)request.IosBundle?.Trim() ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@CurrentVersion", (object?)request.CurrentVersion?.Trim() ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@WebPublishRef", (object?)request.WebPublishRef?.Trim() ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@MobilePublishRef", (object?)request.MobilePublishRef?.Trim() ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@Description", (object?)request.Description?.Trim() ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@IconName", string.IsNullOrWhiteSpace(request.IconName) ? "MdLayers" : request.IconName.Trim());
            cmd.Parameters.AddWithValue("@ThemeColor", string.IsNullOrWhiteSpace(request.ThemeColor) ? "#2563eb" : request.ThemeColor.Trim());
            cmd.Parameters.AddWithValue("@SortOrder", request.SortOrder);
            cmd.Parameters.AddWithValue("@UpdatedBy", (object?)userId ?? DBNull.Value);

            return await cmd.ExecuteNonQueryAsync(cancellationToken) > 0;
        }

        public async Task<bool> ToggleStatusAsync(int productId, bool isActive, string status, int? userId, CancellationToken cancellationToken = default)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var cmd = (SqlCommand)conn.CreateCommand();
            cmd.CommandText = @"
                UPDATE dbo.Product_Master
                SET Is_Active      = @IsActive,
                    Product_Status = @ProductStatus,
                    Updated_Date   = GETUTCDATE(),
                    Updated_By     = @UpdatedBy
                WHERE Product_Id = @ProductId;";
            cmd.Parameters.AddWithValue("@ProductId", productId);
            cmd.Parameters.AddWithValue("@IsActive", isActive);
            cmd.Parameters.AddWithValue("@ProductStatus", status);
            cmd.Parameters.AddWithValue("@UpdatedBy", (object?)userId ?? DBNull.Value);

            return await cmd.ExecuteNonQueryAsync(cancellationToken) > 0;
        }

        private static ProductAdminDto MapDto(IDataRecord r)
        {
            return new ProductAdminDto
            {
                ProductId = Convert.ToInt32(r["Product_Id"]),
                ProductIdentifier = r["Product_Identifier"]?.ToString() ?? string.Empty,
                ProductCode = r["Product_Code"]?.ToString() ?? string.Empty,
                ProductName = r["Product_Name"]?.ToString() ?? string.Empty,
                Category = r["Category"] == DBNull.Value ? null : r["Category"]?.ToString(),
                ProductType = r["Product_Type"] == DBNull.Value ? null : r["Product_Type"]?.ToString(),
                IsStandalone = r["Is_Standalone"] != DBNull.Value && Convert.ToBoolean(r["Is_Standalone"]),
                IsSuiteApp = r["Is_Suite_App"] != DBNull.Value && Convert.ToBoolean(r["Is_Suite_App"]),
                AppIdentifier = r["App_Identifier"] == DBNull.Value ? null : r["App_Identifier"]?.ToString(),
                AndroidPackage = r["Android_Package"] == DBNull.Value ? null : r["Android_Package"]?.ToString(),
                IosBundle = r["Ios_Bundle"] == DBNull.Value ? null : r["Ios_Bundle"]?.ToString(),
                CurrentVersion = r["Current_Version"] == DBNull.Value ? null : r["Current_Version"]?.ToString(),
                WebPublishRef = r["Web_Publish_Ref"] == DBNull.Value ? null : r["Web_Publish_Ref"]?.ToString(),
                MobilePublishRef = r["Mobile_Publish_Ref"] == DBNull.Value ? null : r["Mobile_Publish_Ref"]?.ToString(),
                Description = r["Description"] == DBNull.Value ? null : r["Description"]?.ToString(),
                IconName = r["Icon_Name"] == DBNull.Value ? "MdLayers" : r["Icon_Name"]?.ToString(),
                ThemeColor = r["Theme_Color"] == DBNull.Value ? "#2563eb" : r["Theme_Color"]?.ToString() ?? "#2563eb",
                SortOrder = r["Sort_Order"] == DBNull.Value ? 0 : Convert.ToInt32(r["Sort_Order"]),
                SubscriptionCount = r["Subscription_Count"] == DBNull.Value ? 0 : Convert.ToInt32(r["Subscription_Count"]),
                Status = r["Product_Status"]?.ToString() ?? "Active",
                IsActive = r["Is_Active"] != DBNull.Value && Convert.ToBoolean(r["Is_Active"]),
                CreatedDate = r["Created_Date"] == DBNull.Value ? DateTime.UtcNow : Convert.ToDateTime(r["Created_Date"]),
                UpdatedDate = r["Updated_Date"] == DBNull.Value ? null : Convert.ToDateTime(r["Updated_Date"])
            };
        }
    }
}
