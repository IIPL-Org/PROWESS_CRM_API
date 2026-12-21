using System.Data;
using Microsoft.Data.SqlClient;
using PROWESS_CRM.Models;

namespace PROWESS_CRM.Data
{
    public interface IProductAdminRepository
    {
        Task<IEnumerable<ProductAdminDto>> GetAllProductsAsync(string? search = null, string? status = null, CancellationToken cancellationToken = default);
        Task<ProductAdminDto?> GetByIdAsync(int productId, CancellationToken cancellationToken = default);
        Task<bool> ExistsByIdentifierOrCodeAsync(string identifier, string code, int? excludeProductId = null, CancellationToken cancellationToken = default);
        Task<ProductAdminDto> CreateAsync(CreateProductAdminRequest request, int? userId, CancellationToken cancellationToken = default);
        Task<bool> UpdateAsync(int productId, UpdateProductAdminRequest request, int? userId, CancellationToken cancellationToken = default);
        Task<bool> ToggleStatusAsync(int productId, bool isActive, int? userId, CancellationToken cancellationToken = default);
        Task<bool> DeleteAsync(int productId, CancellationToken cancellationToken = default);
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
                    p.Current_Version,
                    p.Description,
                    p.Icon_Name,
                    p.Theme_Color,
                    p.Sort_Order,
                    p.Is_Active,
                    p.Created_Date,
                    p.Updated_Date,
                    CASE
                        WHEN OBJECT_ID(N'[dbo].[Client_Subscription]', N'U') IS NOT NULL
                             AND COL_LENGTH('dbo.Client_Subscription', 'Product_Code') IS NOT NULL
                        THEN (SELECT COUNT(DISTINCT cs.Client_Id) FROM dbo.Client_Subscription cs WHERE UPPER(cs.Product_Code) = UPPER(p.Product_Code))
                        ELSE 0
                    END AS Subscription_Count
                FROM dbo.Product_Master p
                WHERE ISNULL(p.Is_Sellable, 1) = 1
                  AND UPPER(p.Product_Code) NOT IN ('ADMIN', 'CRM', 'TICKET', 'ESPORTAL', 'PAYROLL', 'PW_PAYROLL')
                  AND (@Status IS NULL OR (@Status = 'Active' AND p.Is_Active = 1) OR (@Status = 'Inactive' AND p.Is_Active = 0))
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
            cmd.Parameters.AddWithValue("@Status", string.IsNullOrWhiteSpace(status) || status.Equals("All", StringComparison.OrdinalIgnoreCase) ? DBNull.Value : status.Trim());

            var list = new List<ProductAdminDto>();
            using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                list.Add(MapDto(reader));
            }
            return list;
        }

        public async Task<ProductAdminDto?> GetByIdAsync(int productId, CancellationToken cancellationToken = default)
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
                    p.Current_Version,
                    p.Description,
                    p.Icon_Name,
                    p.Theme_Color,
                    p.Sort_Order,
                    p.Is_Active,
                    p.Created_Date,
                    p.Updated_Date,
                    CASE
                        WHEN OBJECT_ID(N'[dbo].[Client_Subscription]', N'U') IS NOT NULL
                             AND COL_LENGTH('dbo.Client_Subscription', 'Product_Code') IS NOT NULL
                        THEN (SELECT COUNT(DISTINCT cs.Client_Id) FROM dbo.Client_Subscription cs WHERE UPPER(cs.Product_Code) = UPPER(p.Product_Code))
                        ELSE 0
                    END AS Subscription_Count
                FROM dbo.Product_Master p
                WHERE p.Product_Id = @ProductId;";
            cmd.Parameters.AddWithValue("@ProductId", productId);

            using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            return await reader.ReadAsync(cancellationToken) ? MapDto(reader) : null;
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
                    Is_Standalone, Is_Suite_App, App_Identifier, Current_Version,
                    Description, Icon_Name, Theme_Color, Sort_Order, Is_Active, Is_Sellable, Created_Date, Updated_Date, Updated_By
                )
                VALUES (
                    @ProductIdentifier, @ProductCode, @ProductName, @Category, @ProductType,
                    @IsStandalone, @IsSuiteApp, @AppIdentifier, @CurrentVersion,
                    @Description, @IconName, @ThemeColor, @SortOrder, @IsActive, 1, GETUTCDATE(), GETUTCDATE(), @UpdatedBy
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
            cmd.Parameters.AddWithValue("@CurrentVersion", (object?)request.CurrentVersion?.Trim() ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@Description", (object?)request.Description?.Trim() ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@IconName", string.IsNullOrWhiteSpace(request.IconName) ? "MdLayers" : request.IconName.Trim());
            cmd.Parameters.AddWithValue("@ThemeColor", string.IsNullOrWhiteSpace(request.ThemeColor) ? "#2563eb" : request.ThemeColor.Trim());
            cmd.Parameters.AddWithValue("@SortOrder", request.SortOrder);
            cmd.Parameters.AddWithValue("@IsActive", request.IsActive);
            cmd.Parameters.AddWithValue("@UpdatedBy", (object?)userId ?? DBNull.Value);

            int newId = Convert.ToInt32(await cmd.ExecuteScalarAsync(cancellationToken));
            return (await GetByIdAsync(newId, cancellationToken))!;
        }

        public async Task<bool> UpdateAsync(int productId, UpdateProductAdminRequest request, int? userId, CancellationToken cancellationToken = default)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var cmd = (SqlCommand)conn.CreateCommand();
            cmd.CommandText = @"
                UPDATE dbo.Product_Master
                SET Product_Name    = @ProductName,
                    Category        = @Category,
                    Product_Type    = @ProductType,
                    Is_Standalone   = @IsStandalone,
                    Is_Suite_App    = @IsSuiteApp,
                    App_Identifier  = @AppIdentifier,
                    Current_Version = @CurrentVersion,
                    Description     = @Description,
                    Icon_Name       = @IconName,
                    Theme_Color     = @ThemeColor,
                    Sort_Order      = @SortOrder,
                    Updated_Date    = GETUTCDATE(),
                    Updated_By      = @UpdatedBy
                WHERE Product_Id = @ProductId;";

            cmd.Parameters.AddWithValue("@ProductId", productId);
            cmd.Parameters.AddWithValue("@ProductName", request.ProductName.Trim());
            cmd.Parameters.AddWithValue("@Category", (object?)request.Category?.Trim() ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@ProductType", (object?)request.ProductType?.Trim() ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@IsStandalone", request.IsStandalone);
            cmd.Parameters.AddWithValue("@IsSuiteApp", request.IsSuiteApp);
            cmd.Parameters.AddWithValue("@AppIdentifier", (object?)request.AppIdentifier?.Trim() ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@CurrentVersion", (object?)request.CurrentVersion?.Trim() ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@Description", (object?)request.Description?.Trim() ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@IconName", string.IsNullOrWhiteSpace(request.IconName) ? "MdLayers" : request.IconName.Trim());
            cmd.Parameters.AddWithValue("@ThemeColor", string.IsNullOrWhiteSpace(request.ThemeColor) ? "#2563eb" : request.ThemeColor.Trim());
            cmd.Parameters.AddWithValue("@SortOrder", request.SortOrder);
            cmd.Parameters.AddWithValue("@UpdatedBy", (object?)userId ?? DBNull.Value);

            return await cmd.ExecuteNonQueryAsync(cancellationToken) > 0;
        }

        public async Task<bool> ToggleStatusAsync(int productId, bool isActive, int? userId, CancellationToken cancellationToken = default)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var cmd = (SqlCommand)conn.CreateCommand();
            cmd.CommandText = @"
                UPDATE dbo.Product_Master
                SET Is_Active    = @IsActive,
                    Updated_Date = GETUTCDATE(),
                    Updated_By   = @UpdatedBy
                WHERE Product_Id = @ProductId;";
            cmd.Parameters.AddWithValue("@ProductId", productId);
            cmd.Parameters.AddWithValue("@IsActive", isActive);
            cmd.Parameters.AddWithValue("@UpdatedBy", (object?)userId ?? DBNull.Value);

            return await cmd.ExecuteNonQueryAsync(cancellationToken) > 0;
        }

        public async Task<bool> DeleteAsync(int productId, CancellationToken cancellationToken = default)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var cmd = (SqlCommand)conn.CreateCommand();
            cmd.CommandText = "DELETE FROM dbo.Product_Master WHERE Product_Id = @ProductId;";
            cmd.Parameters.AddWithValue("@ProductId", productId);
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
                CurrentVersion = r["Current_Version"] == DBNull.Value ? null : r["Current_Version"]?.ToString(),
                Description = r["Description"] == DBNull.Value ? null : r["Description"]?.ToString(),
                IconName = r["Icon_Name"] == DBNull.Value ? "MdLayers" : r["Icon_Name"]?.ToString(),
                ThemeColor = r["Theme_Color"] == DBNull.Value ? "#2563eb" : r["Theme_Color"]?.ToString() ?? "#2563eb",
                SortOrder = r["Sort_Order"] == DBNull.Value ? 0 : Convert.ToInt32(r["Sort_Order"]),
                SubscriptionCount = r["Subscription_Count"] == DBNull.Value ? 0 : Convert.ToInt32(r["Subscription_Count"]),
                IsActive = r["Is_Active"] != DBNull.Value && Convert.ToBoolean(r["Is_Active"]),
                CreatedDate = r["Created_Date"] == DBNull.Value ? DateTime.UtcNow : Convert.ToDateTime(r["Created_Date"]),
                UpdatedDate = r["Updated_Date"] == DBNull.Value ? null : Convert.ToDateTime(r["Updated_Date"])
            };
        }
    }
}
