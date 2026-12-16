using System.Data;
using Microsoft.Data.SqlClient;
using PROWESS_CRM.Helpers;
using PROWESS_CRM.Models;

namespace PROWESS_CRM.Data
{
    public interface IUserMobileDetailRepository
    {
        Task<int> CreateAsync(UserMobileDetail detail, CancellationToken cancellationToken = default);
        Task<bool> UpdateAsync(UserMobileDetail detail, CancellationToken cancellationToken = default);
        Task<UserMobileDetail?> GetByIdAsync(int uMobId, CancellationToken cancellationToken = default);
        Task<UserMobileDetail?> GetByEmpIdAsync(int empId, CancellationToken cancellationToken = default);
        Task<UserMobileDetail?> GetByClientAndEmpIdAsync(int clientId, int empId, string? productCode = null, CancellationToken cancellationToken = default);
        Task<IEnumerable<UserMobileDetail>> GetByClientIdAsync(int clientId, string? status = null, CancellationToken cancellationToken = default);
        Task<IEnumerable<UserMobileDetail>> GetAllAsync(CancellationToken cancellationToken = default);
        Task<IEnumerable<ClientEmployeeConnectionDto>> GetAllWithClientAndConnectionAsync(int? clientId = null, string? productCode = null, string? status = null, CancellationToken cancellationToken = default);
        Task<UserValidationResponseDto?> ValidateUserMobileAsync(string mobileNo, CancellationToken cancellationToken = default);
        Task<bool> IsActiveEmpIdExistsAsync(int clientId, int empId, string? productCode = null, int? excludeUMobId = null, CancellationToken cancellationToken = default);
        Task<bool> IsActiveMobileNumberExistsAsync(string mobileNo, string? productCode = null, int? excludeUMobId = null, CancellationToken cancellationToken = default);
        Task<bool> IsClientActiveAsync(int clientId, CancellationToken cancellationToken = default);
        Task<bool> UpdateStatusAsync(int clientId, int empId, string? productCode, char isActive, int modifiedBy, DateTime modifiedDate, CancellationToken cancellationToken = default);
    }

    public class UserMobileDetailRepository : IUserMobileDetailRepository
    {
        private readonly IDbConnectionFactory _connectionFactory;
        private readonly string? _techEncryptionKey;

        public UserMobileDetailRepository(IDbConnectionFactory connectionFactory, IConfiguration configuration)
        {
            _connectionFactory = connectionFactory;
            _techEncryptionKey = configuration["TechnicalConfigEncryption:Key"];
        }

        public async Task<int> CreateAsync(UserMobileDetail detail, CancellationToken cancellationToken = default)
        {
            const string sql = @"
                INSERT INTO User_Mobile_Detail
                (
                    Client_Id, Emp_Id, Product_Code, Client_Mobile, Is_Active, Created_By, Created_Date
                )
                VALUES
                (
                    @Client_Id, @Emp_Id, @Product_Code, @Client_Mobile, @Is_Active, @Created_By, @Created_Date
                );
                SELECT CAST(SCOPE_IDENTITY() as int);";

            using var connection = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var command = new SqlCommand(sql, connection);

            command.Parameters.AddWithValue("@Client_Id", detail.ClientId);
            command.Parameters.AddWithValue("@Emp_Id", detail.EmpId);
            command.Parameters.AddWithValue("@Product_Code", string.IsNullOrWhiteSpace(detail.ProductCode) ? "HRMS" : detail.ProductCode.Trim().ToUpperInvariant());
            command.Parameters.AddWithValue("@Client_Mobile", detail.ClientMobile);
            command.Parameters.AddWithValue("@Is_Active", detail.IsActive);
            command.Parameters.AddWithValue("@Created_By", detail.CreatedBy);
            command.Parameters.AddWithValue("@Created_Date", detail.CreatedDate);

            var newId = await command.ExecuteScalarAsync(cancellationToken);
            return Convert.ToInt32(newId);
        }

        public async Task<bool> UpdateAsync(UserMobileDetail detail, CancellationToken cancellationToken = default)
        {
            const string sql = @"
                    UPDATE User_Mobile_Detail
                    SET
                        Client_Mobile = @Client_Mobile,
                        Is_Active = @Is_Active,
                        Modified_By = @Modified_By,
                        Modified_Date = @Modified_Date
                    WHERE Client_Id = @Client_Id
                      AND Emp_Id = @Emp_Id
                      AND UPPER(LTRIM(RTRIM(ISNULL(Product_Code, 'HRMS')))) = UPPER(LTRIM(RTRIM(@Product_Code)));";

            using var connection = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var command = new SqlCommand(sql, connection);

            command.Parameters.AddWithValue("@Client_Id", detail.ClientId);
            command.Parameters.AddWithValue("@Emp_Id", detail.EmpId);
            command.Parameters.AddWithValue("@Product_Code", string.IsNullOrWhiteSpace(detail.ProductCode) ? "HRMS" : detail.ProductCode.Trim().ToUpperInvariant());
            command.Parameters.AddWithValue("@Client_Mobile", detail.ClientMobile ?? (object)DBNull.Value);
            command.Parameters.AddWithValue("@Is_Active", detail.IsActive);
            command.Parameters.AddWithValue("@Modified_By", (object?)detail.ModifiedBy ?? DBNull.Value);
            command.Parameters.AddWithValue("@Modified_Date", (object?)detail.ModifiedDate ?? DBNull.Value);

            int rowsAffected = await command.ExecuteNonQueryAsync(cancellationToken);
            return rowsAffected > 0;
        }

        public async Task<UserMobileDetail?> GetByIdAsync(int uMobId, CancellationToken cancellationToken = default)
        {
            const string sql = @"
                SELECT UMob_Id, Client_Id, Emp_Id, ISNULL(NULLIF(LTRIM(RTRIM(Product_Code)), ''), 'HRMS') AS Product_Code, Client_Mobile, Is_Active, Created_By, Created_Date, Modified_By, Modified_Date
                FROM User_Mobile_Detail
                WHERE UMob_Id = @UMob_Id;";

            using var connection = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var command = new SqlCommand(sql, connection);
            command.Parameters.AddWithValue("@UMob_Id", uMobId);

            using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                return MapReaderToEntity(reader);
            }

            return null;
        }

        public async Task<UserMobileDetail?> GetByEmpIdAsync(int empId, CancellationToken cancellationToken = default)
        {
            const string sql = @"
                SELECT TOP 1 UMob_Id, Client_Id, Emp_Id, ISNULL(NULLIF(LTRIM(RTRIM(Product_Code)), ''), 'HRMS') AS Product_Code, Client_Mobile, Is_Active, Created_By, Created_Date, Modified_By, Modified_Date
                FROM User_Mobile_Detail
                WHERE Emp_Id = @Emp_Id;";

            using var connection = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var command = new SqlCommand(sql, connection);
            command.Parameters.AddWithValue("@Emp_Id", empId);

            using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                return MapReaderToEntity(reader);
            }

            return null;
        }

        public async Task<UserMobileDetail?> GetByClientAndEmpIdAsync(int clientId, int empId, string? productCode = null, CancellationToken cancellationToken = default)
        {
            const string sql = @"
                SELECT TOP 1 UMob_Id, Client_Id, Emp_Id, ISNULL(NULLIF(LTRIM(RTRIM(Product_Code)), ''), 'HRMS') AS Product_Code, Client_Mobile, Is_Active, Created_By, Created_Date, Modified_By, Modified_Date
                FROM User_Mobile_Detail
                WHERE Client_Id = @Client_Id
                  AND Emp_Id = @Emp_Id
                  AND UPPER(LTRIM(RTRIM(ISNULL(Product_Code, 'HRMS')))) = UPPER(LTRIM(RTRIM(@Product_Code)));";

            using var connection = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var command = new SqlCommand(sql, connection);
            command.Parameters.AddWithValue("@Client_Id", clientId);
            command.Parameters.AddWithValue("@Emp_Id", empId);
            command.Parameters.AddWithValue("@Product_Code", string.IsNullOrWhiteSpace(productCode) ? "HRMS" : productCode.Trim().ToUpperInvariant());

            using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                return MapReaderToEntity(reader);
            }

            return null;
        }

        public async Task<IEnumerable<UserMobileDetail>> GetByClientIdAsync(int clientId, string? status = null, CancellationToken cancellationToken = default)
        {
            string sql = @"
                SELECT UMob_Id, Client_Id, Emp_Id, ISNULL(NULLIF(LTRIM(RTRIM(Product_Code)), ''), 'HRMS') AS Product_Code, Client_Mobile, Is_Active, Created_By, Created_Date, Modified_By, Modified_Date
                FROM User_Mobile_Detail
                WHERE Client_Id = @Client_Id";

            if (!string.IsNullOrWhiteSpace(status))
            {
                sql += " AND UPPER(Is_Active) = UPPER(@Status)";
            }

            sql += ";";

            var list = new List<UserMobileDetail>();
            using var connection = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var command = new SqlCommand(sql, connection);
            command.Parameters.AddWithValue("@Client_Id", clientId);

            if (!string.IsNullOrWhiteSpace(status))
            {
                command.Parameters.AddWithValue("@Status", status);
            }

            using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                list.Add(MapReaderToEntity(reader));
            }

            return list;
        }

        public async Task<IEnumerable<UserMobileDetail>> GetAllAsync(CancellationToken cancellationToken = default)
        {
            const string sql = @"
                SELECT UMob_Id, Client_Id, Emp_Id, ISNULL(NULLIF(LTRIM(RTRIM(Product_Code)), ''), 'HRMS') AS Product_Code, Client_Mobile, Is_Active, Created_By, Created_Date, Modified_By, Modified_Date
                FROM User_Mobile_Detail;";

            var list = new List<UserMobileDetail>();
            using var connection = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var command = new SqlCommand(sql, connection);

            using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                list.Add(MapReaderToEntity(reader));
            }

            return list;
        }

        public async Task<IEnumerable<ClientEmployeeConnectionDto>> GetAllWithClientAndConnectionAsync(
            int? clientId = null,
            string? productCode = null,
            string? status = null,
            CancellationToken cancellationToken = default)
        {
            string sql = @"
                SELECT
                    umd.UMob_Id,
                    umd.Client_Id,
                    cm.Customer_Code,
                    cm.Client_Name,
                    ISNULL(cm.Is_Active, 'N') AS Client_Is_Active,
                    umd.Emp_Id,
                    umd.Client_Mobile,
                    umd.Is_Active,
                    umd.Created_Date,
                    umd.Modified_Date,
                    ISNULL(NULLIF(LTRIM(RTRIM(umd.Product_Code)), ''), 'HRMS') AS Product_Code,
                    ctc.Deployment_Type,
                    ctc.Is_Active AS Tech_Config_Is_Active,
                    ctc.Server_Host,
                    ctc.Port,
                    ctc.Database_Name,
                    ctc.DB_User,
                    ctc.DB_Password,
                    ctc.Connection_String,
                    ctc.Api_Url,
                    ctc.Published_App_Url
                FROM User_Mobile_Detail umd
                INNER JOIN Client_Master cm ON umd.Client_Id = cm.Client_Id
                LEFT JOIN dbo.Client_Technical_Config ctc
                    ON umd.Client_Id = ctc.Client_Id
                   AND UPPER(LTRIM(RTRIM(ISNULL(NULLIF(umd.Product_Code, ''), 'HRMS')))) = UPPER(LTRIM(RTRIM(ISNULL(ctc.Product_Code, ''))))
                WHERE (@ClientId IS NULL OR umd.Client_Id = @ClientId)
                  AND (@ProductCode IS NULL OR UPPER(LTRIM(RTRIM(ISNULL(NULLIF(umd.Product_Code, ''), 'HRMS')))) = UPPER(LTRIM(RTRIM(@ProductCode))))
                  AND (@Status IS NULL OR UPPER(LTRIM(RTRIM(ISNULL(umd.Is_Active, '')))) = UPPER(LTRIM(RTRIM(@Status))))
                ORDER BY cm.Client_Name ASC, umd.Product_Code ASC, umd.Emp_Id ASC;";

            var list = new List<ClientEmployeeConnectionDto>();
            using var connection = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var command = new SqlCommand(sql, connection);

            command.Parameters.AddWithValue("@ClientId", (object?)clientId ?? DBNull.Value);
            command.Parameters.AddWithValue("@ProductCode", string.IsNullOrWhiteSpace(productCode) ? DBNull.Value : productCode.Trim());
            command.Parameters.AddWithValue("@Status", string.IsNullOrWhiteSpace(status) ? DBNull.Value : status.Trim());

            using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                list.Add(new ClientEmployeeConnectionDto
                {
                    UMobId = reader.GetInt32(reader.GetOrdinal("UMob_Id")),
                    ClientId = reader.GetInt32(reader.GetOrdinal("Client_Id")),
                    CustomerCode = reader.IsDBNull(reader.GetOrdinal("Customer_Code")) ? null : reader.GetString(reader.GetOrdinal("Customer_Code")),
                    ClientName = reader.IsDBNull(reader.GetOrdinal("Client_Name")) ? string.Empty : reader.GetString(reader.GetOrdinal("Client_Name")),
                    ClientIsActive = reader.IsDBNull(reader.GetOrdinal("Client_Is_Active")) ? "N" : reader.GetString(reader.GetOrdinal("Client_Is_Active")),
                    EmpId = reader.GetInt32(reader.GetOrdinal("Emp_Id")),
                    ClientMobile = reader.GetString(reader.GetOrdinal("Client_Mobile")),
                    IsActive = Convert.ToChar(reader.GetString(reader.GetOrdinal("Is_Active"))),
                    CreatedDate = reader.GetDateTime(reader.GetOrdinal("Created_Date")),
                    ModifiedDate = reader.IsDBNull(reader.GetOrdinal("Modified_Date")) ? null : reader.GetDateTime(reader.GetOrdinal("Modified_Date")),
                    ProductCode = reader.IsDBNull(reader.GetOrdinal("Product_Code")) ? null : reader.GetString(reader.GetOrdinal("Product_Code"))?.Trim(),
                    DeploymentType = reader.IsDBNull(reader.GetOrdinal("Deployment_Type")) ? null : reader.GetString(reader.GetOrdinal("Deployment_Type"))?.Trim(),
                    TechConfigIsActive = reader.IsDBNull(reader.GetOrdinal("Tech_Config_Is_Active")) ? null : reader.GetString(reader.GetOrdinal("Tech_Config_Is_Active"))?.Trim(),
                    ConnectionString = ResolveConnectionString(reader),
                    ApiUrl = reader.IsDBNull(reader.GetOrdinal("Api_Url")) ? null : reader.GetString(reader.GetOrdinal("Api_Url"))?.Trim(),
                    PublishedAppUrl = reader.IsDBNull(reader.GetOrdinal("Published_App_Url")) ? null : reader.GetString(reader.GetOrdinal("Published_App_Url"))?.Trim(),
                });
            }

            return list;
        }

        public async Task<UserValidationResponseDto?> ValidateUserMobileAsync(string mobileNo, CancellationToken cancellationToken = default)
        {
            const string sql = @"
                SELECT
                    umd.Client_Id,
                    umd.Emp_Id,
                    cm.Customer_Code,
                    cm.Client_Name,
                    cm.HRMS_API_Link,
                    ISNULL(NULLIF(LTRIM(RTRIM(umd.Product_Code)), ''), 'HRMS') AS Product_Code,
                    ctc.Server_Host,
                    ctc.Port,
                    ctc.Database_Name,
                    ctc.DB_User,
                    ctc.DB_Password,
                    ctc.Connection_String,
                    ctc.Api_Url,
                    ctc.Published_App_Url
                FROM User_Mobile_Detail umd
                INNER JOIN Client_Master cm ON umd.Client_Id = cm.Client_Id
                LEFT JOIN dbo.Client_Technical_Config ctc
                    ON umd.Client_Id = ctc.Client_Id
                   AND UPPER(ISNULL(ctc.Is_Active, 'N')) = 'Y'
                   AND UPPER(LTRIM(RTRIM(ISNULL(NULLIF(umd.Product_Code, ''), 'HRMS')))) = UPPER(LTRIM(RTRIM(ISNULL(ctc.Product_Code, ''))))
                WHERE LTRIM(RTRIM(umd.Client_Mobile)) = @Client_Mobile
                  AND UPPER(LTRIM(RTRIM(ISNULL(umd.Is_Active, '')))) = 'Y'
                  AND UPPER(LTRIM(RTRIM(ISNULL(cm.Is_Active, '')))) = 'Y'
                ORDER BY
                    CASE WHEN UPPER(LTRIM(RTRIM(ISNULL(NULLIF(umd.Product_Code, ''), 'HRMS')))) = 'HRMS' THEN 0 ELSE 1 END,
                    umd.Product_Code ASC,
                    ctc.Config_Id DESC;";

            using var connection = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var command = new SqlCommand(sql, connection);
            command.Parameters.AddWithValue("@Client_Mobile", mobileNo);

            using var reader = await command.ExecuteReaderAsync(cancellationToken);
            UserValidationResponseDto? response = null;
            var seenProducts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            while (await reader.ReadAsync(cancellationToken))
            {
                int clientId = reader.GetInt32(reader.GetOrdinal("Client_Id"));
                string? customerCode = reader.IsDBNull(reader.GetOrdinal("Customer_Code")) ? null : reader.GetString(reader.GetOrdinal("Customer_Code"));
                string? clientName = reader.IsDBNull(reader.GetOrdinal("Client_Name")) ? null : reader.GetString(reader.GetOrdinal("Client_Name"));
                int empId = reader.GetInt32(reader.GetOrdinal("Emp_Id"));
                string rowProductCode = (reader.IsDBNull(reader.GetOrdinal("Product_Code")) ? "HRMS" : reader.GetString(reader.GetOrdinal("Product_Code"))).Trim().ToUpperInvariant();
                string? connStr = ResolveConnectionString(reader);
                string? apiUrl = reader.IsDBNull(reader.GetOrdinal("Api_Url")) ? null : reader.GetString(reader.GetOrdinal("Api_Url"))?.Trim();
                string? publishedAppUrl = reader.IsDBNull(reader.GetOrdinal("Published_App_Url")) ? null : reader.GetString(reader.GetOrdinal("Published_App_Url"))?.Trim();
                string? hrmsApiLink = reader.IsDBNull(reader.GetOrdinal("HRMS_API_Link")) ? null : reader.GetString(reader.GetOrdinal("HRMS_API_Link"));

                if (response == null)
                {
                    response = new UserValidationResponseDto
                    {
                        Status = "Y",
                        Message = "User mobile validation successful.",
                        IsExist = true,
                        ClientId = clientId,
                        CustomerCode = customerCode,
                        ClientName = clientName
                    };
                }

                string dedupeKey = $"{clientId}:{rowProductCode}";
                if (seenProducts.Add(dedupeKey))
                {
                    response.Products.Add(new UserValidationProductDto
                    {
                        EmpId = empId,
                        ProductCode = rowProductCode,
                        ConnectionString = connStr,
                        ApiUrl = apiUrl,
                        PublishedAppUrl = publishedAppUrl,
                        HrmsApiLink = hrmsApiLink
                    });
                }
            }

            return response;
        }

        private string? ResolveConnectionString(SqlDataReader reader)
        {
            try
            {
                string? rawConn = reader.IsDBNull(reader.GetOrdinal("Connection_String")) ? null : reader.GetString(reader.GetOrdinal("Connection_String"));
                string? decryptedConn = string.IsNullOrWhiteSpace(rawConn)
                    ? null
                    : TechnicalConfigEncryptionHelper.Decrypt(rawConn, _techEncryptionKey)?.Trim();

                if (!string.IsNullOrWhiteSpace(decryptedConn))
                {
                    return decryptedConn;
                }

                string? rawHost = reader.IsDBNull(reader.GetOrdinal("Server_Host")) ? null : reader.GetString(reader.GetOrdinal("Server_Host"));
                int? port = reader.IsDBNull(reader.GetOrdinal("Port")) ? null : Convert.ToInt32(reader["Port"]);
                string? rawDb = reader.IsDBNull(reader.GetOrdinal("Database_Name")) ? null : reader.GetString(reader.GetOrdinal("Database_Name"));
                string? rawUser = reader.IsDBNull(reader.GetOrdinal("DB_User")) ? null : reader.GetString(reader.GetOrdinal("DB_User"));
                string? rawPass = reader.IsDBNull(reader.GetOrdinal("DB_Password")) ? null : reader.GetString(reader.GetOrdinal("DB_Password"));

                string? host = TechnicalConfigEncryptionHelper.Decrypt(rawHost, _techEncryptionKey);
                string? db = TechnicalConfigEncryptionHelper.Decrypt(rawDb, _techEncryptionKey);
                string? user = TechnicalConfigEncryptionHelper.Decrypt(rawUser, _techEncryptionKey);
                string? pass = TechnicalConfigEncryptionHelper.Decrypt(rawPass, _techEncryptionKey);

                if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(db) || string.IsNullOrWhiteSpace(user) || string.IsNullOrWhiteSpace(pass))
                {
                    return null;
                }

                var builder = new SqlConnectionStringBuilder
                {
                    DataSource = port.HasValue && port.Value > 0 && port.Value != 1433
                        ? $"{host.Trim()},{port.Value}"
                        : host.Trim(),
                    InitialCatalog = db.Trim(),
                    UserID = user.Trim(),
                    Password = pass,
                    MultipleActiveResultSets = true,
                    TrustServerCertificate = true
                };

                return builder.ConnectionString;
            }
            catch
            {
                return null;
            }
        }

        public async Task<bool> IsActiveEmpIdExistsAsync(int clientId, int empId, string? productCode = null, int? excludeUMobId = null, CancellationToken cancellationToken = default)
        {
            string sql = @"
                SELECT COUNT(1) 
                FROM User_Mobile_Detail 
                WHERE Client_Id = @Client_Id
                  AND Emp_Id = @Emp_Id
                  AND UPPER(LTRIM(RTRIM(ISNULL(NULLIF(Product_Code, ''), 'HRMS')))) = UPPER(LTRIM(RTRIM(@Product_Code)))
                  AND UPPER(Is_Active) = 'Y'";

            if (excludeUMobId.HasValue)
            {
                sql += " AND UMob_Id <> @ExcludeUMobId";
            }

            using var connection = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var command = new SqlCommand(sql, connection);
            command.Parameters.AddWithValue("@Client_Id", clientId);
            command.Parameters.AddWithValue("@Emp_Id", empId);
            command.Parameters.AddWithValue("@Product_Code", string.IsNullOrWhiteSpace(productCode) ? "HRMS" : productCode.Trim().ToUpperInvariant());

            if (excludeUMobId.HasValue)
            {
                command.Parameters.AddWithValue("@ExcludeUMobId", excludeUMobId.Value);
            }

            var count = (int)(await command.ExecuteScalarAsync(cancellationToken) ?? 0);
            return count > 0;
        }

        public async Task<bool> IsActiveMobileNumberExistsAsync(string mobileNo, string? productCode = null, int? excludeUMobId = null, CancellationToken cancellationToken = default)
        {
            string sql = @"
                SELECT COUNT(1) 
                FROM User_Mobile_Detail 
                WHERE Client_Mobile = @Client_Mobile
                  AND UPPER(LTRIM(RTRIM(ISNULL(NULLIF(Product_Code, ''), 'HRMS')))) = UPPER(LTRIM(RTRIM(@Product_Code)))
                  AND UPPER(Is_Active) = 'Y'";

            if (excludeUMobId.HasValue)
            {
                sql += " AND UMob_Id <> @ExcludeUMobId";
            }

            using var connection = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var command = new SqlCommand(sql, connection);
            command.Parameters.AddWithValue("@Client_Mobile", mobileNo.Trim());
            command.Parameters.AddWithValue("@Product_Code", string.IsNullOrWhiteSpace(productCode) ? "HRMS" : productCode.Trim().ToUpperInvariant());

            if (excludeUMobId.HasValue)
            {
                command.Parameters.AddWithValue("@ExcludeUMobId", excludeUMobId.Value);
            }

            var count = (int)(await command.ExecuteScalarAsync(cancellationToken) ?? 0);
            return count > 0;
        }

        public async Task<bool> IsClientActiveAsync(int clientId, CancellationToken cancellationToken = default)
        {
            const string sql = @"
                SELECT COUNT(1) 
                FROM Client_Master 
                WHERE Client_Id = @Client_Id 
                  AND UPPER(Is_Active) = 'Y';";

            using var connection = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var command = new SqlCommand(sql, connection);
            command.Parameters.AddWithValue("@Client_Id", clientId);

            var count = (int)(await command.ExecuteScalarAsync(cancellationToken) ?? 0);
            return count > 0;
        }

        public async Task<bool> UpdateStatusAsync(int clientId, int empId, string? productCode, char isActive, int modifiedBy, DateTime modifiedDate, CancellationToken cancellationToken = default)
        {
            const string sql = @"
                UPDATE User_Mobile_Detail
                SET
                    Is_Active = @Is_Active,
                    Modified_By = @Modified_By,
                    Modified_Date = @Modified_Date
                WHERE Client_Id = @Client_Id
                  AND Emp_Id = @Emp_Id
                  AND UPPER(LTRIM(RTRIM(ISNULL(NULLIF(Product_Code, ''), 'HRMS')))) = UPPER(LTRIM(RTRIM(@Product_Code)));";

            using var connection = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var command = new SqlCommand(sql, connection);

            command.Parameters.AddWithValue("@Client_Id", clientId);
            command.Parameters.AddWithValue("@Emp_Id", empId);
            command.Parameters.AddWithValue("@Product_Code", string.IsNullOrWhiteSpace(productCode) ? "HRMS" : productCode.Trim().ToUpperInvariant());
            command.Parameters.AddWithValue("@Is_Active", isActive.ToString());
            command.Parameters.AddWithValue("@Modified_By", modifiedBy);
            command.Parameters.AddWithValue("@Modified_Date", modifiedDate);

            int rowsAffected = await command.ExecuteNonQueryAsync(cancellationToken);
            return rowsAffected > 0;
        }

        private static UserMobileDetail MapReaderToEntity(SqlDataReader reader)
        {
            return new UserMobileDetail
            {
                UMobId = reader.GetInt32(reader.GetOrdinal("UMob_Id")),
                ClientId = reader.GetInt32(reader.GetOrdinal("Client_Id")),
                EmpId = reader.GetInt32(reader.GetOrdinal("Emp_Id")),
                ProductCode = reader.IsDBNull(reader.GetOrdinal("Product_Code")) ? "HRMS" : reader.GetString(reader.GetOrdinal("Product_Code")).Trim(),
                ClientMobile = reader.GetString(reader.GetOrdinal("Client_Mobile")),
                IsActive = Convert.ToChar(reader.GetString(reader.GetOrdinal("Is_Active"))),
                CreatedBy = reader.GetInt32(reader.GetOrdinal("Created_By")),
                CreatedDate = reader.GetDateTime(reader.GetOrdinal("Created_Date")),
                ModifiedBy = reader.IsDBNull(reader.GetOrdinal("Modified_By")) ? null : reader.GetInt32(reader.GetOrdinal("Modified_By")),
                ModifiedDate = reader.IsDBNull(reader.GetOrdinal("Modified_Date")) ? null : reader.GetDateTime(reader.GetOrdinal("Modified_Date"))
            };
        }
    }
}
