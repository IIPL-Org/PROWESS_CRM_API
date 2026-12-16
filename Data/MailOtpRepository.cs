using Microsoft.Data.SqlClient;
using PROWESS_CRM.Helpers;
using PROWESS_CRM.Models;

namespace PROWESS_CRM.Data
{
    public interface IMailOtpRepository
    {
        Task<IEnumerable<EmailSmtpConfigDto>> GetAllSmtpConfigsAsync(CancellationToken cancellationToken = default);
        Task<EmailSmtpConfigDto?> GetSmtpConfigByIdAsync(int smtpConfigId, CancellationToken cancellationToken = default);
        Task<ResolvedSmtpCredential?> ResolveSmtpConfigAsync(string purposeCode, string? productCode = null, CancellationToken cancellationToken = default);
        Task<int> SaveSmtpConfigAsync(SaveEmailSmtpConfigDto dto, CancellationToken cancellationToken = default);
        Task<bool> ToggleSmtpConfigStatusAsync(int smtpConfigId, char isActive, int actorUserId, CancellationToken cancellationToken = default);

        Task InsertOtpAsync(string purposeCode, string? productCode, string targetType, string targetValue, string otpHash, DateTime expiresAt, CancellationToken cancellationToken = default);
        Task<CommonOtpRecord?> GetLatestOtpAsync(string purposeCode, string targetType, string targetValue, CancellationToken cancellationToken = default);
        Task IncrementOtpAttemptAsync(int otpId, CancellationToken cancellationToken = default);
        Task MarkOtpVerifiedAsync(int otpId, string verificationToken, CancellationToken cancellationToken = default);
    }

    public class MailOtpRepository : IMailOtpRepository
    {
        private readonly IDbConnectionFactory _connectionFactory;
        private readonly string? _encryptionKey;

        public MailOtpRepository(IDbConnectionFactory connectionFactory, IConfiguration configuration)
        {
            _connectionFactory = connectionFactory;
            _encryptionKey = configuration["TechnicalConfigEncryption:Key"];
        }

        private async Task EnsureTablesExistAsync(SqlConnection conn, CancellationToken cancellationToken)
        {
            const string ddl = @"
                IF OBJECT_ID('dbo.Email_Smtp_Config', 'U') IS NULL
                BEGIN
                    CREATE TABLE dbo.Email_Smtp_Config (
                        Smtp_Config_Id INT IDENTITY(1,1) PRIMARY KEY,
                        Purpose_Code   VARCHAR(50)   NOT NULL,
                        Product_Code   VARCHAR(20)   NULL,
                        Display_Name   NVARCHAR(100) NULL,
                        Smtp_Host      NVARCHAR(200) NOT NULL,
                        Smtp_Port      INT           NOT NULL DEFAULT 587,
                        Enable_Ssl     BIT           NOT NULL DEFAULT 1,
                        Smtp_Username  NVARCHAR(200) NULL,
                        Smtp_Password  NVARCHAR(500) NULL,
                        From_Email     NVARCHAR(200) NOT NULL,
                        From_Name      NVARCHAR(150) NULL,
                        Is_Default     BIT           NOT NULL DEFAULT 0,
                        Is_Active      CHAR(1)       NOT NULL DEFAULT 'Y',
                        Created_By     INT           NULL,
                        Created_Date   DATETIME      NOT NULL DEFAULT GETDATE(),
                        Modified_By    INT           NULL,
                        Modified_Date  DATETIME      NULL
                    );
                END;

                IF OBJECT_ID('dbo.Common_Otp_Verification', 'U') IS NULL
                BEGIN
                    CREATE TABLE dbo.Common_Otp_Verification (
                        Otp_Id             INT IDENTITY(1,1) PRIMARY KEY,
                        Purpose_Code       VARCHAR(50)   NOT NULL DEFAULT 'GENERAL',
                        Product_Code       VARCHAR(20)   NULL,
                        Target_Type        VARCHAR(20)   NOT NULL,
                        Target_Value       NVARCHAR(200) NOT NULL,
                        Otp_Hash           VARCHAR(128)  NOT NULL,
                        Is_Verified        BIT           NOT NULL DEFAULT 0,
                        Attempt_Count      INT           NOT NULL DEFAULT 0,
                        Verification_Token VARCHAR(100)  NULL,
                        Expires_At         DATETIME      NOT NULL,
                        Verified_At        DATETIME      NULL,
                        Created_Date       DATETIME      NOT NULL DEFAULT GETDATE()
                    );
                END;";

            using var cmd = new SqlCommand(ddl, conn);
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        public async Task<IEnumerable<EmailSmtpConfigDto>> GetAllSmtpConfigsAsync(CancellationToken cancellationToken = default)
        {
            var list = new List<EmailSmtpConfigDto>();
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            await EnsureTablesExistAsync(conn, cancellationToken);

            const string sql = @"
                SELECT Smtp_Config_Id, Purpose_Code, Product_Code, Display_Name,
                       Smtp_Host, Smtp_Port, Enable_Ssl, Smtp_Username, Smtp_Password,
                       From_Email, From_Name, Is_Default, ISNULL(Is_Active, 'Y') AS Is_Active,
                       Created_Date, Modified_Date
                FROM dbo.Email_Smtp_Config
                ORDER BY Is_Default DESC, Purpose_Code ASC, Product_Code ASC, Smtp_Config_Id DESC;";

            using var cmd = new SqlCommand(sql, conn);
            using var rdr = await cmd.ExecuteReaderAsync(cancellationToken);
            while (await rdr.ReadAsync(cancellationToken))
            {
                list.Add(MapSmtpDto(rdr));
            }
            return list;
        }

        public async Task<EmailSmtpConfigDto?> GetSmtpConfigByIdAsync(int smtpConfigId, CancellationToken cancellationToken = default)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            await EnsureTablesExistAsync(conn, cancellationToken);

            const string sql = @"
                SELECT Smtp_Config_Id, Purpose_Code, Product_Code, Display_Name,
                       Smtp_Host, Smtp_Port, Enable_Ssl, Smtp_Username, Smtp_Password,
                       From_Email, From_Name, Is_Default, ISNULL(Is_Active, 'Y') AS Is_Active,
                       Created_Date, Modified_Date
                FROM dbo.Email_Smtp_Config
                WHERE Smtp_Config_Id = @Id;";

            using var cmd = new SqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@Id", smtpConfigId);
            using var rdr = await cmd.ExecuteReaderAsync(cancellationToken);
            return await rdr.ReadAsync(cancellationToken) ? MapSmtpDto(rdr) : null;
        }

        public async Task<ResolvedSmtpCredential?> ResolveSmtpConfigAsync(
            string purposeCode,
            string? productCode = null,
            CancellationToken cancellationToken = default)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            await EnsureTablesExistAsync(conn, cancellationToken);

            string normPurpose = string.IsNullOrWhiteSpace(purposeCode) ? "GENERAL" : purposeCode.Trim().ToUpperInvariant();
            string? normProduct = string.IsNullOrWhiteSpace(productCode) ? null : productCode.Trim().ToUpperInvariant();

            const string sql = @"
                SELECT TOP 1
                    Smtp_Config_Id, Purpose_Code, Product_Code, Smtp_Host, Smtp_Port,
                    Enable_Ssl, Smtp_Username, Smtp_Password, From_Email, From_Name
                FROM dbo.Email_Smtp_Config WITH (NOLOCK)
                WHERE UPPER(LTRIM(RTRIM(ISNULL(Is_Active, 'N')))) = 'Y'
                  AND (
                        (UPPER(LTRIM(RTRIM(Purpose_Code))) = @PurposeCode AND (@ProductCode IS NOT NULL AND UPPER(LTRIM(RTRIM(ISNULL(Product_Code, '')))) = @ProductCode))
                     OR (UPPER(LTRIM(RTRIM(Purpose_Code))) = @PurposeCode AND NULLIF(LTRIM(RTRIM(ISNULL(Product_Code, ''))), '') IS NULL)
                     OR (Is_Default = 1)
                  )
                ORDER BY
                    CASE WHEN UPPER(LTRIM(RTRIM(Purpose_Code))) = @PurposeCode AND @ProductCode IS NOT NULL AND UPPER(LTRIM(RTRIM(ISNULL(Product_Code, '')))) = @ProductCode THEN 0
                         WHEN UPPER(LTRIM(RTRIM(Purpose_Code))) = @PurposeCode AND NULLIF(LTRIM(RTRIM(ISNULL(Product_Code, ''))), '') IS NULL THEN 1
                         WHEN Is_Default = 1 THEN 2
                         ELSE 3 END,
                    Smtp_Config_Id DESC;";

            using var cmd = new SqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@PurposeCode", normPurpose);
            cmd.Parameters.AddWithValue("@ProductCode", (object?)normProduct ?? DBNull.Value);

            using var rdr = await cmd.ExecuteReaderAsync(cancellationToken);
            if (!await rdr.ReadAsync(cancellationToken))
            {
                return null;
            }

            string? encryptedPass = rdr.IsDBNull(rdr.GetOrdinal("Smtp_Password")) ? null : rdr.GetString(rdr.GetOrdinal("Smtp_Password"));
            string? plainPass = string.IsNullOrWhiteSpace(encryptedPass)
                ? null
                : TechnicalConfigEncryptionHelper.Decrypt(encryptedPass, _encryptionKey);

            return new ResolvedSmtpCredential
            {
                SmtpConfigId = rdr.GetInt32(rdr.GetOrdinal("Smtp_Config_Id")),
                PurposeCode = rdr.GetString(rdr.GetOrdinal("Purpose_Code")).Trim(),
                ProductCode = rdr.IsDBNull(rdr.GetOrdinal("Product_Code")) ? null : rdr.GetString(rdr.GetOrdinal("Product_Code"))?.Trim(),
                SmtpHost = rdr.GetString(rdr.GetOrdinal("Smtp_Host")).Trim(),
                SmtpPort = rdr.GetInt32(rdr.GetOrdinal("Smtp_Port")),
                EnableSsl = rdr.GetBoolean(rdr.GetOrdinal("Enable_Ssl")),
                SmtpUsername = rdr.IsDBNull(rdr.GetOrdinal("Smtp_Username")) ? null : rdr.GetString(rdr.GetOrdinal("Smtp_Username"))?.Trim(),
                SmtpPassword = plainPass,
                FromEmail = rdr.GetString(rdr.GetOrdinal("From_Email")).Trim(),
                FromName = rdr.IsDBNull(rdr.GetOrdinal("From_Name")) ? null : rdr.GetString(rdr.GetOrdinal("From_Name"))?.Trim(),
                Source = "DB"
            };
        }

        public async Task<int> SaveSmtpConfigAsync(SaveEmailSmtpConfigDto dto, CancellationToken cancellationToken = default)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            await EnsureTablesExistAsync(conn, cancellationToken);

            string normPurpose = dto.PurposeCode.Trim().ToUpperInvariant();
            string? normProduct = string.IsNullOrWhiteSpace(dto.ProductCode) ? null : dto.ProductCode.Trim().ToUpperInvariant();
            string? encryptedPass = string.IsNullOrWhiteSpace(dto.SmtpPassword)
                ? null
                : TechnicalConfigEncryptionHelper.Encrypt(dto.SmtpPassword, _encryptionKey);

            if (dto.IsDefault)
            {
                using var resetCmd = new SqlCommand("UPDATE dbo.Email_Smtp_Config SET Is_Default = 0 WHERE Is_Default = 1;", conn);
                await resetCmd.ExecuteNonQueryAsync(cancellationToken);
            }

            if (dto.SmtpConfigId.HasValue && dto.SmtpConfigId.Value > 0)
            {
                string updateSql = @"
                    UPDATE dbo.Email_Smtp_Config
                    SET Purpose_Code  = @PurposeCode,
                        Product_Code  = @ProductCode,
                        Display_Name  = @DisplayName,
                        Smtp_Host     = @SmtpHost,
                        Smtp_Port     = @SmtpPort,
                        Enable_Ssl    = @EnableSsl,
                        Smtp_Username = @SmtpUsername,
                        " + (encryptedPass != null ? "Smtp_Password = @SmtpPassword," : "") + @"
                        From_Email    = @FromEmail,
                        From_Name     = @FromName,
                        Is_Default    = @IsDefault,
                        Is_Active     = @IsActive,
                        Modified_By   = @ActorUserId,
                        Modified_Date = GETDATE()
                    WHERE Smtp_Config_Id = @Id;";

                using var cmd = new SqlCommand(updateSql, conn);
                cmd.Parameters.AddWithValue("@Id", dto.SmtpConfigId.Value);
                cmd.Parameters.AddWithValue("@PurposeCode", normPurpose);
                cmd.Parameters.AddWithValue("@ProductCode", (object?)normProduct ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@DisplayName", (object?)dto.DisplayName?.Trim() ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@SmtpHost", dto.SmtpHost.Trim());
                cmd.Parameters.AddWithValue("@SmtpPort", dto.SmtpPort);
                cmd.Parameters.AddWithValue("@EnableSsl", dto.EnableSsl);
                cmd.Parameters.AddWithValue("@SmtpUsername", (object?)dto.SmtpUsername?.Trim() ?? DBNull.Value);
                if (encryptedPass != null)
                {
                    cmd.Parameters.AddWithValue("@SmtpPassword", encryptedPass);
                }
                cmd.Parameters.AddWithValue("@FromEmail", dto.FromEmail.Trim());
                cmd.Parameters.AddWithValue("@FromName", (object?)dto.FromName?.Trim() ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@IsDefault", dto.IsDefault);
                cmd.Parameters.AddWithValue("@IsActive", char.ToUpperInvariant(dto.IsActive).ToString());
                cmd.Parameters.AddWithValue("@ActorUserId", dto.ActorUserId);

                await cmd.ExecuteNonQueryAsync(cancellationToken);
                return dto.SmtpConfigId.Value;
            }
            else
            {
                const string insertSql = @"
                    INSERT INTO dbo.Email_Smtp_Config (
                        Purpose_Code, Product_Code, Display_Name, Smtp_Host, Smtp_Port,
                        Enable_Ssl, Smtp_Username, Smtp_Password, From_Email, From_Name,
                        Is_Default, Is_Active, Created_By, Created_Date
                    )
                    VALUES (
                        @PurposeCode, @ProductCode, @DisplayName, @SmtpHost, @SmtpPort,
                        @EnableSsl, @SmtpUsername, @SmtpPassword, @FromEmail, @FromName,
                        @IsDefault, @IsActive, @ActorUserId, GETDATE()
                    );
                    SELECT CAST(SCOPE_IDENTITY() AS INT);";

                using var cmd = new SqlCommand(insertSql, conn);
                cmd.Parameters.AddWithValue("@PurposeCode", normPurpose);
                cmd.Parameters.AddWithValue("@ProductCode", (object?)normProduct ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@DisplayName", (object?)dto.DisplayName?.Trim() ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@SmtpHost", dto.SmtpHost.Trim());
                cmd.Parameters.AddWithValue("@SmtpPort", dto.SmtpPort);
                cmd.Parameters.AddWithValue("@EnableSsl", dto.EnableSsl);
                cmd.Parameters.AddWithValue("@SmtpUsername", (object?)dto.SmtpUsername?.Trim() ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@SmtpPassword", (object?)encryptedPass ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@FromEmail", dto.FromEmail.Trim());
                cmd.Parameters.AddWithValue("@FromName", (object?)dto.FromName?.Trim() ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@IsDefault", dto.IsDefault);
                cmd.Parameters.AddWithValue("@IsActive", char.ToUpperInvariant(dto.IsActive).ToString());
                cmd.Parameters.AddWithValue("@ActorUserId", dto.ActorUserId);

                return Convert.ToInt32(await cmd.ExecuteScalarAsync(cancellationToken));
            }
        }

        public async Task<bool> ToggleSmtpConfigStatusAsync(int smtpConfigId, char isActive, int actorUserId, CancellationToken cancellationToken = default)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            await EnsureTablesExistAsync(conn, cancellationToken);

            const string sql = @"
                UPDATE dbo.Email_Smtp_Config
                SET Is_Active = @IsActive, Modified_By = @ActorUserId, Modified_Date = GETDATE()
                WHERE Smtp_Config_Id = @Id;";

            using var cmd = new SqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@Id", smtpConfigId);
            cmd.Parameters.AddWithValue("@IsActive", char.ToUpperInvariant(isActive).ToString());
            cmd.Parameters.AddWithValue("@ActorUserId", actorUserId);

            return await cmd.ExecuteNonQueryAsync(cancellationToken) > 0;
        }

        public async Task InsertOtpAsync(
            string purposeCode,
            string? productCode,
            string targetType,
            string targetValue,
            string otpHash,
            DateTime expiresAt,
            CancellationToken cancellationToken = default)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            await EnsureTablesExistAsync(conn, cancellationToken);

            const string sql = @"
                INSERT INTO dbo.Common_Otp_Verification (
                    Purpose_Code, Product_Code, Target_Type, Target_Value,
                    Otp_Hash, Is_Verified, Attempt_Count, Expires_At, Created_Date
                )
                VALUES (
                    @PurposeCode, @ProductCode, @TargetType, @TargetValue,
                    @OtpHash, 0, 0, @ExpiresAt, GETDATE()
                );";

            using var cmd = new SqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@PurposeCode", purposeCode);
            cmd.Parameters.AddWithValue("@ProductCode", (object?)productCode ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@TargetType", targetType);
            cmd.Parameters.AddWithValue("@TargetValue", targetValue);
            cmd.Parameters.AddWithValue("@OtpHash", otpHash);
            cmd.Parameters.AddWithValue("@ExpiresAt", expiresAt);
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        public async Task<CommonOtpRecord?> GetLatestOtpAsync(
            string purposeCode,
            string targetType,
            string targetValue,
            CancellationToken cancellationToken = default)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            await EnsureTablesExistAsync(conn, cancellationToken);

            const string sql = @"
                SELECT TOP 1 Otp_Id, Otp_Hash, Attempt_Count, Expires_At, Is_Verified
                FROM dbo.Common_Otp_Verification
                WHERE UPPER(LTRIM(RTRIM(Purpose_Code))) = UPPER(LTRIM(RTRIM(@PurposeCode)))
                  AND Target_Type = @TargetType
                  AND Target_Value = @TargetValue
                ORDER BY Otp_Id DESC;";

            using var cmd = new SqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@PurposeCode", purposeCode);
            cmd.Parameters.AddWithValue("@TargetType", targetType);
            cmd.Parameters.AddWithValue("@TargetValue", targetValue);

            using var rdr = await cmd.ExecuteReaderAsync(cancellationToken);
            if (!await rdr.ReadAsync(cancellationToken))
            {
                return null;
            }

            return new CommonOtpRecord
            {
                OtpId = Convert.ToInt32(rdr["Otp_Id"]),
                OtpHash = rdr["Otp_Hash"]?.ToString() ?? string.Empty,
                AttemptCount = Convert.ToInt32(rdr["Attempt_Count"]),
                ExpiresAt = Convert.ToDateTime(rdr["Expires_At"]),
                IsVerified = Convert.ToBoolean(rdr["Is_Verified"])
            };
        }

        public async Task IncrementOtpAttemptAsync(int otpId, CancellationToken cancellationToken = default)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            const string sql = "UPDATE dbo.Common_Otp_Verification SET Attempt_Count = Attempt_Count + 1 WHERE Otp_Id = @Id;";
            using var cmd = new SqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@Id", otpId);
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        public async Task MarkOtpVerifiedAsync(int otpId, string verificationToken, CancellationToken cancellationToken = default)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            const string sql = @"
                UPDATE dbo.Common_Otp_Verification
                SET Is_Verified = 1, Verification_Token = @Token, Verified_At = GETDATE()
                WHERE Otp_Id = @Id;";
            using var cmd = new SqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@Id", otpId);
            cmd.Parameters.AddWithValue("@Token", verificationToken);
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        private static EmailSmtpConfigDto MapSmtpDto(SqlDataReader rdr)
        {
            string? pass = rdr.IsDBNull(rdr.GetOrdinal("Smtp_Password")) ? null : rdr.GetString(rdr.GetOrdinal("Smtp_Password"));
            return new EmailSmtpConfigDto
            {
                SmtpConfigId = rdr.GetInt32(rdr.GetOrdinal("Smtp_Config_Id")),
                PurposeCode = rdr.GetString(rdr.GetOrdinal("Purpose_Code")).Trim(),
                ProductCode = rdr.IsDBNull(rdr.GetOrdinal("Product_Code")) ? null : rdr.GetString(rdr.GetOrdinal("Product_Code"))?.Trim(),
                DisplayName = rdr.IsDBNull(rdr.GetOrdinal("Display_Name")) ? null : rdr.GetString(rdr.GetOrdinal("Display_Name")),
                SmtpHost = rdr.GetString(rdr.GetOrdinal("Smtp_Host")).Trim(),
                SmtpPort = rdr.GetInt32(rdr.GetOrdinal("Smtp_Port")),
                EnableSsl = rdr.GetBoolean(rdr.GetOrdinal("Enable_Ssl")),
                SmtpUsername = rdr.IsDBNull(rdr.GetOrdinal("Smtp_Username")) ? null : rdr.GetString(rdr.GetOrdinal("Smtp_Username")),
                HasPassword = !string.IsNullOrWhiteSpace(pass),
                FromEmail = rdr.GetString(rdr.GetOrdinal("From_Email")).Trim(),
                FromName = rdr.IsDBNull(rdr.GetOrdinal("From_Name")) ? null : rdr.GetString(rdr.GetOrdinal("From_Name")),
                IsDefault = rdr.GetBoolean(rdr.GetOrdinal("Is_Default")),
                IsActive = Convert.ToChar(rdr.GetString(rdr.GetOrdinal("Is_Active"))),
                CreatedDate = rdr.GetDateTime(rdr.GetOrdinal("Created_Date")),
                ModifiedDate = rdr.IsDBNull(rdr.GetOrdinal("Modified_Date")) ? null : rdr.GetDateTime(rdr.GetOrdinal("Modified_Date"))
            };
        }
    }
}
