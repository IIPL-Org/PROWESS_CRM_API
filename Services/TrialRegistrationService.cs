using System.Data;
using System.Net;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using PROWESS_CRM.Data;
using PROWESS_CRM.Helpers;
using PROWESS_CRM.Models;

namespace PROWESS_CRM.Services
{
    public interface ITrialRegistrationService
    {
        // Public Trial Portal
        Task<IEnumerable<TrialProductOptionDto>> GetTrialProductsAsync(CancellationToken cancellationToken = default);
        Task<SendTrialOtpResponseDto> SendVerificationOtpAsync(SendTrialOtpRequestDto dto, CancellationToken cancellationToken = default);
        Task<VerifyTrialOtpResponseDto> VerifyOtpAsync(VerifyTrialOtpRequestDto dto, CancellationToken cancellationToken = default);
        Task<GstinVerificationResponseDto> VerifyGstinAsync(string gstin, CancellationToken cancellationToken = default);
        Task<PublicTrialRegistrationResponseDto> SubmitPublicTrialAsync(PublicTrialRegistrationRequestDto dto, CancellationToken cancellationToken = default);
        Task<PublicTrialStatusDto?> CheckTrialStatusAsync(string trialCode, CancellationToken cancellationToken = default);

        // Internal CRM Trial Management
        Task<TrialManagementPagedResultDto> SearchTrialsAsync(TrialManagementFilterDto filter, CancellationToken cancellationToken = default);
        Task<TrialDetailDto?> GetTrialByIdAsync(int trialId, CancellationToken cancellationToken = default);
        Task<bool> ApproveTrialAsync(TrialActionRequestDto dto, CancellationToken cancellationToken = default);
        Task<bool> RejectTrialAsync(TrialActionRequestDto dto, CancellationToken cancellationToken = default);
        Task<TrialManagementRowDto> ActivateTrialAsync(TrialActionRequestDto dto, CancellationToken cancellationToken = default);
        Task<bool> SuspendOrReactivateTrialAsync(TrialActionRequestDto dto, bool suspend, CancellationToken cancellationToken = default);
        Task<ConvertTrialToPaidResponseDto> ConvertToPaidAsync(ConvertTrialToPaidRequestDto dto, CancellationToken cancellationToken = default);
        Task<IEnumerable<ProductDatabaseConfigDto>> GetAllProductDatabaseMappingsAsync(CancellationToken cancellationToken = default);
        Task<ProductDatabaseConfigDto?> GetProductDatabaseMappingAsync(int productId, CancellationToken cancellationToken = default);
        Task<ProductDatabaseConfigDto> UpdateProductDatabaseMappingAsync(UpdateProductDatabaseConfigDto dto, CancellationToken cancellationToken = default);
    }

    public class TrialRegistrationService : ITrialRegistrationService
    {
        private readonly IDbConnectionFactory _connectionFactory;
        private readonly IClientRegistrationService _clientRegistrationService;
        private readonly IConfiguration _configuration;
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly ILogger<TrialRegistrationService> _logger;

        public TrialRegistrationService(
            IDbConnectionFactory connectionFactory,
            IClientRegistrationService clientRegistrationService,
            IConfiguration configuration,
            IHttpClientFactory httpClientFactory,
            ILogger<TrialRegistrationService> logger)
        {
            _connectionFactory = connectionFactory;
            _clientRegistrationService = clientRegistrationService;
            _configuration = configuration;
            _httpClientFactory = httpClientFactory;
            _logger = logger;
        }

        private int DefaultTrialDays =>
            int.TryParse(_configuration["TrialSettings:DefaultDurationDays"], out int days) && days > 0 ? days : 14;

        private bool RequireApproval =>
            !bool.TryParse(_configuration["TrialSettings:RequireApproval"], out bool req) || req;

        private int SystemActorUserId =>
            int.TryParse(_configuration["TrialSettings:SystemActorUserId"], out int uid) && uid > 0 ? uid : 1;

        private static string GenerateTrialCode()
        {
            Span<byte> bytes = stackalloc byte[4];
            RandomNumberGenerator.Fill(bytes);
            uint val = BitConverter.ToUInt32(bytes) % 1000000;
            return $"TRL-{DateTime.UtcNow:yyyyMMdd}-{val:D6}";
        }

        private static int ComputeDaysRemaining(DateTime? endDate, string status)
        {
            if (endDate == null) return 0;
            if (!string.Equals(status, "ACTIVE", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(status, "APPROVED", StringComparison.OrdinalIgnoreCase))
            {
                return 0;
            }
            int diff = (int)Math.Ceiling((endDate.Value.Date - DateTime.Today).TotalDays);
            return diff < 0 ? 0 : diff;
        }

        // =========================================================================
        // 1. PUBLIC: Get Available Trial Products
        // =========================================================================
        public async Task<IEnumerable<TrialProductOptionDto>> GetTrialProductsAsync(CancellationToken cancellationToken = default)
        {
            var result = new List<TrialProductOptionDto>();
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);

            const string sql = @"
                SELECT
                    p.Product_Id,
                    p.Product_Code,
                    p.Product_Name,
                    p.Description,
                    ISNULL(p.Icon_Name, 'MdLayers') AS Icon_Name,
                    ISNULL(p.Theme_Color, '#2563eb') AS Theme_Color,
                    1 AS Has_Active_Trial_Db
                FROM dbo.Product_Master p WITH (NOLOCK)
                INNER JOIN dbo.Product_Database_Config c WITH (NOLOCK)
                    ON c.Product_Id = p.Product_Id
                   AND c.Environment_Type = 'TRIAL'
                   AND c.Is_Active = 1
                WHERE p.Is_Active = 1
                ORDER BY p.Sort_Order ASC, p.Product_Name ASC;";

            using (var cmd = new SqlCommand(sql, conn))
            using (var rdr = await cmd.ExecuteReaderAsync(cancellationToken))
            {
                while (await rdr.ReadAsync(cancellationToken))
                {
                    string code = rdr["Product_Code"]?.ToString()?.Trim() ?? string.Empty;
                    result.Add(new TrialProductOptionDto
                    {
                        ProductId = Convert.ToInt32(rdr["Product_Id"]),
                        ProductCode = code,
                        ProductName = rdr["Product_Name"]?.ToString()?.Trim() ?? string.Empty,
                        Description = rdr["Description"] as string,
                        IconName = rdr["Icon_Name"]?.ToString() ?? "MdLayers",
                        ThemeColor = rdr["Theme_Color"]?.ToString() ?? "#2563eb",
                        HasActiveTrialDatabase = Convert.ToInt32(rdr["Has_Active_Trial_Db"]) == 1
                    });
                }
            }

            // Load HRMS modules from dbo.Module_Master
            foreach (var prod in result)
            {
                if (string.Equals(prod.ProductCode, "HRMS", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(prod.ProductCode, "PAYROLL", StringComparison.OrdinalIgnoreCase))
                {
                    prod.AvailableModules = await LoadHrmsModulesFromDbAsync(conn, cancellationToken);
                }
            }

            return result;
        }

        private async Task<List<string>> LoadHrmsModulesFromDbAsync(
            SqlConnection conn,
            CancellationToken cancellationToken)
        {
            var list = new List<string>();
            try
            {
                const string sql = @"
                    IF OBJECT_ID('dbo.Module_Master', 'U') IS NOT NULL
                    BEGIN
                        SELECT Module_Name
                        FROM dbo.Module_Master WITH (NOLOCK)
                        WHERE UPPER(ISNULL(Is_Active, 'Y')) = 'Y'
                        ORDER BY Module_Id ASC;
                    END";
                using var cmd = new SqlCommand(sql, conn);
                using var rdr = await cmd.ExecuteReaderAsync(cancellationToken);
                while (await rdr.ReadAsync(cancellationToken))
                {
                    var name = rdr["Module_Name"]?.ToString()?.Trim();
                    if (!string.IsNullOrEmpty(name)) list.Add(name);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to load HRMS modules from dbo.Module_Master");
            }
            return list;
        }

        // =========================================================================
        // 1b. PUBLIC: Email & Mobile OTP Verification
        // =========================================================================
        private static string NormalizeOtpTarget(string targetType, string targetValue)
        {
            string val = (targetValue ?? string.Empty).Trim();
            if (string.Equals(targetType, "EMAIL", StringComparison.OrdinalIgnoreCase))
            {
                return val.ToLowerInvariant();
            }
            return new string(val.Where(c => char.IsDigit(c) || c == '+').ToArray());
        }

        private static string HashOtp(string otp)
        {
            byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes(otp));
            return Convert.ToHexString(bytes);
        }

        public async Task<SendTrialOtpResponseDto> SendVerificationOtpAsync(
            SendTrialOtpRequestDto dto,
            CancellationToken cancellationToken = default)
        {
            string type = dto.TargetType.Trim().ToUpperInvariant();
            string target = NormalizeOtpTarget(type, dto.TargetValue);

            if (type == "EMAIL" && !System.Text.RegularExpressions.Regex.IsMatch(target, @"^[^\s@]+@[^\s@]+\.[^\s@]+$"))
            {
                throw new InvalidOperationException("Please enter a valid business email address.");
            }
            if (type == "MOBILE" && target.Count(char.IsDigit) < 10)
            {
                throw new InvalidOperationException("Please enter a valid 10-digit mobile number.");
            }

            string otp = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
            string otpHash = HashOtp(otp);

            int expiryMinutes = int.TryParse(_configuration["TrialOtp:ExpiryMinutes"], out int m) && m > 0 ? m : 10;
            DateTime expiresAt = DateTime.Now.AddMinutes(expiryMinutes);

            using (var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken))
            {
                const string sql = @"
                    INSERT INTO dbo.Trial_Verification_Otp (
                        Target_Type, Target_Value, Otp_Hash, Is_Verified, Attempt_Count, Expires_At, Created_Date
                    )
                    VALUES (
                        @Type, @Value, @Hash, 0, 0, @ExpiresAt, GETDATE()
                    );";
                using var cmd = new SqlCommand(sql, conn);
                cmd.Parameters.AddWithValue("@Type", type);
                cmd.Parameters.AddWithValue("@Value", target);
                cmd.Parameters.AddWithValue("@Hash", otpHash);
                cmd.Parameters.AddWithValue("@ExpiresAt", expiresAt);
                await cmd.ExecuteNonQueryAsync(cancellationToken);
            }

            string deliveryMode = "DEV_PREVIEW";
            if (type == "EMAIL")
            {
                string? smtpHost = _configuration["TrialOtp:Smtp:Host"];
                if (!string.IsNullOrWhiteSpace(smtpHost))
                {
                    int smtpPort = int.TryParse(_configuration["TrialOtp:Smtp:Port"], out int p) && p > 0 ? p : 587;
                    bool enableSsl = !bool.TryParse(_configuration["TrialOtp:Smtp:EnableSsl"], out bool ssl) || ssl;
                    string smtpUser = _configuration["TrialOtp:Smtp:Username"] ?? string.Empty;
                    string smtpPass = _configuration["TrialOtp:Smtp:Password"] ?? string.Empty;
                    string fromEmail = _configuration["TrialOtp:Smtp:FromEmail"] ?? smtpUser;

                    using var mail = new MailMessage(fromEmail, target)
                    {
                        Subject = "Prowess360 Trial Verification OTP",
                        Body = $"Your Prowess360 verification OTP is {otp}. It is valid for {expiryMinutes} minutes."
                    };
                    using var client = new SmtpClient(smtpHost, smtpPort)
                    {
                        EnableSsl = enableSsl,
                        Credentials = string.IsNullOrEmpty(smtpUser) ? CredentialCache.DefaultNetworkCredentials : new NetworkCredential(smtpUser, smtpPass)
                    };
                    await client.SendMailAsync(mail, cancellationToken);
                    deliveryMode = "SMTP";
                }
            }
            else if (type == "MOBILE")
            {
                string? smsWebhook = _configuration["TrialOtp:SmsWebhookUrl"];
                if (!string.IsNullOrWhiteSpace(smsWebhook))
                {
                    var http = _httpClientFactory.CreateClient();
                    var body = new StringContent(
                        JsonSerializer.Serialize(new { mobile = target, otp, message = $"Your Prowess360 verification OTP is {otp}." }),
                        Encoding.UTF8, "application/json");
                    var resp = await http.PostAsync(smsWebhook, body, cancellationToken);
                    resp.EnsureSuccessStatusCode();
                    deliveryMode = "SMS_WEBHOOK";
                }
            }

            bool exposeDevOtp = bool.TryParse(_configuration["TrialOtp:ExposeDevOtp"], out bool exp) && exp;
            if (deliveryMode == "DEV_PREVIEW")
            {
                _logger.LogInformation("Trial OTP generated for {Type}={Target} (DEV_PREVIEW): {Otp}", type, target, otp);
            }

            return new SendTrialOtpResponseDto
            {
                TargetType = type,
                TargetValue = target,
                ExpiresInSeconds = expiryMinutes * 60,
                DeliveryMode = deliveryMode,
                DevOtpPreview = exposeDevOtp ? otp : null,
                Message = deliveryMode == "DEV_PREVIEW"
                    ? $"OTP generated for {type.ToLowerInvariant()} verification."
                    : $"OTP sent to {target}."
            };
        }

        public async Task<VerifyTrialOtpResponseDto> VerifyOtpAsync(
            VerifyTrialOtpRequestDto dto,
            CancellationToken cancellationToken = default)
        {
            string type = dto.TargetType.Trim().ToUpperInvariant();
            string target = NormalizeOtpTarget(type, dto.TargetValue);
            string providedHash = HashOtp((dto.Otp ?? string.Empty).Trim());

            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);

            const string fetchSql = @"
                SELECT TOP 1 Otp_Id, Otp_Hash, Attempt_Count, Expires_At, Is_Verified
                FROM dbo.Trial_Verification_Otp
                WHERE Target_Type = @Type AND Target_Value = @Value
                ORDER BY Otp_Id DESC;";

            int otpId = 0;
            string storedHash = string.Empty;
            int attempts = 0;
            DateTime expiresAt = DateTime.MinValue;
            bool isVerified = false;

            using (var cmd = new SqlCommand(fetchSql, conn))
            {
                cmd.Parameters.AddWithValue("@Type", type);
                cmd.Parameters.AddWithValue("@Value", target);
                using var rdr = await cmd.ExecuteReaderAsync(cancellationToken);
                if (!await rdr.ReadAsync(cancellationToken))
                {
                    throw new InvalidOperationException("No OTP found. Please request a new OTP.");
                }
                otpId = Convert.ToInt32(rdr["Otp_Id"]);
                storedHash = rdr["Otp_Hash"]?.ToString() ?? string.Empty;
                attempts = Convert.ToInt32(rdr["Attempt_Count"]);
                expiresAt = Convert.ToDateTime(rdr["Expires_At"]);
                isVerified = Convert.ToBoolean(rdr["Is_Verified"]);
            }

            if (isVerified)
            {
                throw new InvalidOperationException("OTP already used. Please request a new OTP if needed.");
            }
            if (expiresAt < DateTime.Now)
            {
                throw new InvalidOperationException("OTP has expired. Please request a new OTP.");
            }
            if (attempts >= 5)
            {
                throw new InvalidOperationException("Too many incorrect attempts. Please request a new OTP.");
            }

            if (!string.Equals(storedHash, providedHash, StringComparison.OrdinalIgnoreCase))
            {
                using var failCmd = new SqlCommand("UPDATE dbo.Trial_Verification_Otp SET Attempt_Count = Attempt_Count + 1 WHERE Otp_Id = @Id;", conn);
                failCmd.Parameters.AddWithValue("@Id", otpId);
                await failCmd.ExecuteNonQueryAsync(cancellationToken);
                throw new InvalidOperationException("Invalid OTP. Please check and try again.");
            }

            string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
            const string okSql = @"
                UPDATE dbo.Trial_Verification_Otp
                SET Is_Verified        = 1,
                    Verification_Token = @Token,
                    Verified_At        = GETDATE()
                WHERE Otp_Id = @Id;";
            using (var okCmd = new SqlCommand(okSql, conn))
            {
                okCmd.Parameters.AddWithValue("@Id", otpId);
                okCmd.Parameters.AddWithValue("@Token", token);
                await okCmd.ExecuteNonQueryAsync(cancellationToken);
            }

            return new VerifyTrialOtpResponseDto
            {
                Verified = true,
                VerificationToken = token,
                Message = $"{type} verified successfully."
            };
        }

        private async Task EnsureOtpVerifiedAsync(
            string targetType,
            string targetValue,
            string? verificationToken,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(verificationToken))
            {
                throw new InvalidOperationException($"Please verify your {targetType.ToLowerInvariant()} via OTP before submitting.");
            }

            string target = NormalizeOtpTarget(targetType, targetValue);
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            const string sql = @"
                SELECT TOP 1 Expires_At
                FROM dbo.Trial_Verification_Otp WITH (NOLOCK)
                WHERE Target_Type = @Type
                  AND Target_Value = @Value
                  AND Verification_Token = @Token
                  AND Is_Verified = 1
                ORDER BY Otp_Id DESC;";

            using var cmd = new SqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@Type", targetType);
            cmd.Parameters.AddWithValue("@Value", target);
            cmd.Parameters.AddWithValue("@Token", verificationToken.Trim());
            var obj = await cmd.ExecuteScalarAsync(cancellationToken);
            if (obj == null || obj == DBNull.Value)
            {
                throw new InvalidOperationException($"{targetType} verification is invalid or does not match the entered {targetType.ToLowerInvariant()}.");
            }
        }

        // =========================================================================
        // 1c. PUBLIC: GSTIN Verification (dbo.Einvoice_Credentials -> CharteredInfo)
        // =========================================================================
        public async Task<GstinVerificationResponseDto> VerifyGstinAsync(
            string gstin,
            CancellationToken cancellationToken = default)
        {
            string normalized = (gstin ?? string.Empty).Trim().ToUpperInvariant();
            if (!System.Text.RegularExpressions.Regex.IsMatch(normalized, @"^[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z][1-9A-Z]Z[0-9A-Z]$"))
            {
                return new GstinVerificationResponseDto
                {
                    IsValid = false,
                    Gstin = normalized,
                    Message = "Invalid GSTIN format. Must be 15 characters (e.g. 27AABCA4821K1Z6)."
                };
            }

            string? searchUrl = null;
            string? aspId = null;
            string? aspPassword = null;
            string? aspGstin = null;

            using (var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken))
            {
                const string credSql = @"
                    IF OBJECT_ID('dbo.Einvoice_Credentials', 'U') IS NOT NULL
                    BEGIN
                        SELECT TOP 1 search_taxpayer_url, Asp_id, Asp_password, GSTN
                        FROM dbo.Einvoice_Credentials WITH (NOLOCK)
                        WHERE UPPER(ISNULL(Active, 'N')) = 'Y'
                          AND search_taxpayer_url IS NOT NULL
                        ORDER BY CASE WHEN search_taxpayer_url LIKE '%SearchGstin=%' THEN 0 ELSE 1 END, Crede_ID ASC;
                    END";
                using var cmd = new SqlCommand(credSql, conn);
                using var rdr = await cmd.ExecuteReaderAsync(cancellationToken);
                if (await rdr.ReadAsync(cancellationToken))
                {
                    searchUrl = rdr["search_taxpayer_url"]?.ToString()?.Trim();
                    aspId = rdr["Asp_id"]?.ToString()?.Trim();
                    aspPassword = rdr["Asp_password"]?.ToString()?.Trim();
                    aspGstin = rdr["GSTN"]?.ToString()?.Trim();
                }
            }

            if (string.IsNullOrWhiteSpace(searchUrl) || string.IsNullOrWhiteSpace(aspId) || string.IsNullOrWhiteSpace(aspPassword))
            {
                throw new InvalidOperationException("GSTIN verification credentials are not configured in dbo.Einvoice_Credentials.");
            }

            string targetUrl;
            if (searchUrl.EndsWith("=", StringComparison.Ordinal))
            {
                targetUrl = searchUrl + Uri.EscapeDataString(normalized);
            }
            else if (searchUrl.Contains("SearchGstin=", StringComparison.OrdinalIgnoreCase))
            {
                targetUrl = searchUrl + Uri.EscapeDataString(normalized);
            }
            else
            {
                string sep = searchUrl.EndsWith("?", StringComparison.Ordinal) || searchUrl.EndsWith("&", StringComparison.Ordinal) ? "" : (searchUrl.Contains('?') ? "&" : "?");
                string gParam = string.IsNullOrWhiteSpace(aspGstin) ? "11AAAAA2222Q1Z2" : aspGstin;
                targetUrl = $"{searchUrl}{sep}Action=TP&Gstin={Uri.EscapeDataString(gParam)}&SearchGstin={Uri.EscapeDataString(normalized)}";
            }

            try
            {
                var http = _httpClientFactory.CreateClient();
                http.Timeout = TimeSpan.FromSeconds(30);
                using var req = new HttpRequestMessage(HttpMethod.Get, targetUrl);
                req.Headers.TryAddWithoutValidation("aspid", aspId);
                req.Headers.TryAddWithoutValidation("password", aspPassword);

                using var resp = await http.SendAsync(req, cancellationToken);
                string raw = await resp.Content.ReadAsStringAsync(cancellationToken);

                if (!resp.IsSuccessStatusCode)
                {
                    _logger.LogWarning("GSTIN API returned HTTP {Status} for {Gstin}: {Body}", (int)resp.StatusCode, normalized, raw);
                    return new GstinVerificationResponseDto
                    {
                        IsValid = false,
                        Gstin = normalized,
                        Message = $"GSTIN lookup failed (HTTP {(int)resp.StatusCode})."
                    };
                }

                return ParseGstinApiResponse(normalized, raw);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error verifying GSTIN {Gstin}", normalized);
                return new GstinVerificationResponseDto
                {
                    IsValid = false,
                    Gstin = normalized,
                    Message = $"Unable to verify GSTIN right now: {ex.Message}"
                };
            }
        }

        private static GstinVerificationResponseDto ParseGstinApiResponse(string gstin, string rawJson)
        {
            var dto = new GstinVerificationResponseDto
            {
                Gstin = gstin,
                PanNo = gstin.Length >= 12 ? gstin.Substring(2, 10) : null
            };

            try
            {
                using var doc = JsonDocument.Parse(rawJson);
                var root = doc.RootElement;

                // Unwrap common envelope keys (data / result) if present
                JsonElement payload = root;
                if (root.TryGetProperty("data", out var dataEl) && dataEl.ValueKind == JsonValueKind.Object)
                    payload = dataEl;
                else if (root.TryGetProperty("Data", out var dataEl2) && dataEl2.ValueKind == JsonValueKind.Object)
                    payload = dataEl2;
                else if (root.TryGetProperty("result", out var resEl) && resEl.ValueKind == JsonValueKind.Object)
                    payload = resEl;

                string? statusCd = GetJsonString(root, "status_cd") ?? GetJsonString(root, "Status") ?? GetJsonString(payload, "status_cd");
                string? errMsg = GetJsonString(root, "error") ?? GetJsonString(root, "ErrorMessage") ?? GetJsonString(root, "message");
                if (root.TryGetProperty("error", out var errObj) && errObj.ValueKind == JsonValueKind.Object)
                {
                    errMsg = GetJsonString(errObj, "message") ?? GetJsonString(errObj, "error_cd") ?? errMsg;
                }

                string? legalName = GetJsonString(payload, "lgnm") ?? GetJsonString(payload, "legalName");
                string? tradeName = GetJsonString(payload, "tradeNam") ?? GetJsonString(payload, "tradeName");
                string? sts = GetJsonString(payload, "sts") ?? GetJsonString(payload, "status");

                dto.LegalName = legalName;
                dto.TradeName = tradeName;
                dto.TaxpayerStatus = sts;

                if (payload.TryGetProperty("pradr", out var pradr) && pradr.ValueKind == JsonValueKind.Object &&
                    pradr.TryGetProperty("addr", out var addr) && addr.ValueKind == JsonValueKind.Object)
                {
                    var parts = new[]
                    {
                        GetJsonString(addr, "bno"),
                        GetJsonString(addr, "flno"),
                        GetJsonString(addr, "bnm"),
                        GetJsonString(addr, "st"),
                        GetJsonString(addr, "loc")
                    }.Where(s => !string.IsNullOrWhiteSpace(s));
                    dto.Address = string.Join(", ", parts);
                    dto.City = GetJsonString(addr, "dst") ?? GetJsonString(addr, "loc");
                    dto.State = GetJsonString(addr, "stcd");
                    dto.PinCode = GetJsonString(addr, "pncd");
                }

                bool hasName = !string.IsNullOrWhiteSpace(legalName) || !string.IsNullOrWhiteSpace(tradeName);
                bool statusOk = string.IsNullOrWhiteSpace(statusCd) || statusCd == "1" || statusCd.Equals("true", StringComparison.OrdinalIgnoreCase);

                if (hasName && statusOk)
                {
                    bool isActiveTaxpayer = string.IsNullOrWhiteSpace(sts) || sts.Equals("Active", StringComparison.OrdinalIgnoreCase);
                    dto.IsValid = isActiveTaxpayer;
                    dto.Message = isActiveTaxpayer
                        ? $"GSTIN verified ({sts ?? "Active"})."
                        : $"GSTIN found, but taxpayer status is '{sts}'.";
                }
                else
                {
                    dto.IsValid = false;
                    dto.Message = !string.IsNullOrWhiteSpace(errMsg) ? errMsg : "GSTIN not found or invalid.";
                }
            }
            catch
            {
                dto.IsValid = false;
                dto.Message = "Received invalid response from GSTIN verification service.";
            }

            return dto;
        }

        private static string? GetJsonString(JsonElement el, string prop)
        {
            if (el.ValueKind != JsonValueKind.Object) return null;
            if (!el.TryGetProperty(prop, out var val)) return null;
            return val.ValueKind switch
            {
                JsonValueKind.String => val.GetString(),
                JsonValueKind.Number => val.ToString(),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                _ => null
            };
        }

        // =========================================================================
        // 2. PUBLIC: Submit Trial Registration (Atomic CRM + Trial Transaction)
        // =========================================================================
        public async Task<PublicTrialRegistrationResponseDto> SubmitPublicTrialAsync(
            PublicTrialRegistrationRequestDto dto,
            CancellationToken cancellationToken = default)
        {
            // Bot-protection checks
            if (!string.IsNullOrWhiteSpace(dto.Honeypot))
            {
                throw new InvalidOperationException("Invalid submission detected.");
            }
            if (dto.CaptchaLeft.HasValue && dto.CaptchaRight.HasValue)
            {
                if (!dto.CaptchaAnswer.HasValue || dto.CaptchaAnswer.Value != dto.CaptchaLeft.Value + dto.CaptchaRight.Value)
                {
                    throw new InvalidOperationException("Verification challenge answer is incorrect.");
                }
            }

            if (!dto.TermsAccepted || !dto.PrivacyAccepted || !dto.AccuracyConfirmed)
            {
                throw new InvalidOperationException("You must accept the Trial Terms, Privacy Policy, and confirm accuracy before submitting.");
            }

            if (dto.SelectedProducts == null || dto.SelectedProducts.Count == 0)
            {
                throw new InvalidOperationException("Select at least one product for trial.");
            }

            bool requireOtp = !bool.TryParse(_configuration["TrialOtp:RequireEmailAndMobileVerification"], out bool reqOtp) || reqOtp;
            if (requireOtp)
            {
                await EnsureOtpVerifiedAsync("EMAIL", dto.Email, dto.EmailVerificationToken, cancellationToken);
                await EnsureOtpVerifiedAsync("MOBILE", dto.MobileNo, dto.MobileVerificationToken, cancellationToken);
            }

            // Deduplicate product selections by ProductId
            var uniqueSelections = dto.SelectedProducts
                .GroupBy(p => p.ProductId)
                .Select(g => g.First())
                .ToList();

            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);

            // Idempotency check
            if (!string.IsNullOrWhiteSpace(dto.IdempotencyKey))
            {
                var existing = await TryGetByIdempotencyKeyAsync(conn, dto.IdempotencyKey.Trim(), cancellationToken);
                if (existing != null)
                {
                    return existing;
                }
            }

            // Resolve selected products & their active TRIAL database configs
            var productMap = new Dictionary<int, (string ProductCode, string ProductName, string? DatabaseKey)>();
            const string prodSql = @"
                SELECT
                    p.Product_Id,
                    p.Product_Code,
                    p.Product_Name,
                    c.Database_Key
                FROM dbo.Product_Master p WITH (NOLOCK)
                INNER JOIN dbo.Product_Database_Config c WITH (NOLOCK)
                    ON c.Product_Id = p.Product_Id
                   AND c.Environment_Type = 'TRIAL'
                   AND c.Is_Active = 1
                WHERE p.Product_Id = @ProductId AND p.Is_Active = 1;";

            foreach (var sel in uniqueSelections)
            {
                using var pCmd = new SqlCommand(prodSql, conn);
                pCmd.Parameters.AddWithValue("@ProductId", sel.ProductId);
                using var pRdr = await pCmd.ExecuteReaderAsync(cancellationToken);
                if (!await pRdr.ReadAsync(cancellationToken))
                {
                    throw new InvalidOperationException($"Selected product ID {sel.ProductId} is not enabled for public trial.");
                }
                string pCode = pRdr["Product_Code"]?.ToString()?.Trim() ?? string.Empty;
                string pName = pRdr["Product_Name"]?.ToString()?.Trim() ?? string.Empty;
                string? dbKey = pRdr["Database_Key"] as string;
                productMap[sel.ProductId] = (pCode, pName, string.IsNullOrWhiteSpace(dbKey) ? null : dbKey.Trim());
            }

            int durationDays = DefaultTrialDays;
            bool requireApproval = RequireApproval;
            DateTime now = DateTime.Now;
            DateTime? initialStart = requireApproval ? null : now;
            DateTime? initialEnd = requireApproval ? null : now.AddDays(durationDays);
            string initialTrialStatus = requireApproval ? "PENDING" : "ACTIVE";
            string initialApprovalStatus = requireApproval ? "PENDING" : "APPROVED";

            // Build CRM ClientRegistrationRequestDto reusing existing pipeline
            var crmDto = new ClientRegistrationRequestDto
            {
                ClientName = dto.ClientName.Trim(),
                DisplayName = string.IsNullOrWhiteSpace(dto.DisplayName) ? dto.ClientName.Trim() : dto.DisplayName.Trim(),
                CustomerType = dto.CustomerType.Trim(),
                IndustryCategory = dto.IndustryCategory.Trim(),
                Website = dto.Website?.Trim(),
                RelationshipManagerId = dto.RelationshipManagerId,
                CustomerStatus = "Trial",
                RegistrationDate = DateTime.Today,
                RegistrationStage = "COMPLETED",
                IsActive = "Y",
                CreatedBy = SystemActorUserId,
                PanNo = dto.PanNo.Trim().ToUpperInvariant(),
                GstRegistrationType = string.IsNullOrWhiteSpace(dto.GstinPrimary) ? "Unregistered" : "Regular",
                GstinPrimary = string.IsNullOrWhiteSpace(dto.GstinPrimary) ? null : dto.GstinPrimary.Trim().ToUpperInvariant(),
                CinNo = !string.IsNullOrWhiteSpace(dto.CinOrLlpinNo) && dto.CinOrLlpinNo.Trim().Length > 8 ? dto.CinOrLlpinNo.Trim().ToUpperInvariant() : null,
                LlpinNo = !string.IsNullOrWhiteSpace(dto.CinOrLlpinNo) && dto.CinOrLlpinNo.Trim().Length <= 8 ? dto.CinOrLlpinNo.Trim().ToUpperInvariant() : null,
                ClientAddress = dto.ClientAddress.Trim(),
                BillingAddress = string.IsNullOrWhiteSpace(dto.BillingAddress) ? dto.ClientAddress.Trim() : dto.BillingAddress.Trim(),
                Country = "India",
                State = dto.State.Trim(),
                City = dto.City.Trim(),
                PinCode = dto.PinCode.Trim(),
                InternalRemarks = "Registered via Public Customer Trial Portal.",
                Contacts = new List<ClientContactDto>
                {
                    new()
                    {
                        ContactName = dto.ContactName.Trim(),
                        Designation = dto.Designation?.Trim(),
                        ContactCategory = "Primary Contact",
                        MobileNo = dto.MobileNo.Trim(),
                        AlternateMobileNo = dto.AlternateMobileNo?.Trim(),
                        Email = dto.Email.Trim(),
                        IsPrimary = "Y",
                        IsActive = "Y"
                    }
                },
                Branches = new List<ClientBranchDto>
                {
                    new()
                    {
                        BranchCode = "BR-01",
                        BranchName = "Head Office",
                        BranchType = "Head Office",
                        Gstin = string.IsNullOrWhiteSpace(dto.GstinPrimary) ? null : dto.GstinPrimary.Trim().ToUpperInvariant(),
                        Address = dto.ClientAddress.Trim(),
                        Country = "India",
                        State = dto.State.Trim(),
                        City = dto.City.Trim(),
                        PinCode = dto.PinCode.Trim(),
                        ContactPerson = dto.ContactName.Trim(),
                        MobileNo = dto.MobileNo.Trim(),
                        Email = dto.Email.Trim(),
                        IsHeadOffice = "Y",
                        BranchStatus = "Active"
                    }
                },
                Commercial = new ClientCommercialDto
                {
                    BillingEntity = dto.ClientName.Trim(),
                    BillingAddress = string.IsNullOrWhiteSpace(dto.BillingAddress) ? dto.ClientAddress.Trim() : dto.BillingAddress.Trim(),
                    BillingGstin = string.IsNullOrWhiteSpace(dto.GstinPrimary) ? null : dto.GstinPrimary.Trim().ToUpperInvariant(),
                    BillingContactPerson = dto.ContactName.Trim(),
                    BillingEmail = dto.Email.Trim(),
                    Currency = "INR",
                    AccountsRemarks = "Created via Public Trial Portal."
                },
                Subscriptions = uniqueSelections.Select(sel =>
                {
                    var pInfo = productMap[sel.ProductId];
                    return new ClientSubscriptionDto
                    {
                        ProductCode = pInfo.ProductCode,
                        SubscriptionType = "Trial",
                        Edition = string.IsNullOrWhiteSpace(sel.Edition) ? "Professional" : sel.Edition.Trim(),
                        LicenseType = "Trial",
                        LicensedUsers = sel.ExpectedUsers > 0 ? sel.ExpectedUsers : 10,
                        ActiveUsers = 0,
                        StartDate = DateTime.Today,
                        EndDate = DateTime.Today.AddDays(durationDays),
                        SubscriptionStatus = requireApproval ? "Pending Approval" : "Trial",
                        BranchLimit = sel.ExpectedBranches > 0 ? sel.ExpectedBranches : 1,
                        DbLimit = 1,
                        SubscriptionRemarks = sel.RequestedModules != null && sel.RequestedModules.Count > 0
                            ? "Requested modules: " + string.Join(", ", sel.RequestedModules)
                            : "Public trial request",
                        IsActive = "Y"
                    };
                }).ToList(),
                AuditLogs = new List<ClientAuditLogDto>
                {
                    new()
                    {
                        SectionName = "Trial Registration",
                        TableName = "Client_Master",
                        FieldName = "Customer_Status",
                        PreviousValue = "—",
                        UpdatedValue = "Trial",
                        ChangeReason = "Public Trial Portal application submitted",
                        ChangedBy = SystemActorUserId
                    }
                }
            };

            ClientRegistrationResponseDto savedClient;
            var createdTrials = new List<PublicTrialItemResultDto>();

            using var transaction = (SqlTransaction)await conn.BeginTransactionAsync(cancellationToken);
            try
            {
                savedClient = await _clientRegistrationService.SaveClientRegistrationInTransactionAsync(
                    crmDto, conn, transaction, cancellationToken);

                foreach (var sel in uniqueSelections)
                {
                    var pInfo = productMap[sel.ProductId];

                    // Fetch Subscription_Id created in the same transaction
                    int? subscriptionId = null;
                    const string subIdSql = @"
                        SELECT TOP 1 Subscription_Id
                        FROM dbo.Client_Subscription
                        WHERE Client_Id = @ClientId AND Product_Code = @ProductCode;";
                    using (var sCmd = new SqlCommand(subIdSql, conn, transaction))
                    {
                        sCmd.Parameters.AddWithValue("@ClientId", savedClient.ClientId);
                        sCmd.Parameters.AddWithValue("@ProductCode", pInfo.ProductCode.ToUpperInvariant());
                        var obj = await sCmd.ExecuteScalarAsync(cancellationToken);
                        if (obj != null && obj != DBNull.Value)
                        {
                            subscriptionId = Convert.ToInt32(obj);
                        }
                    }

                    string trialCode = GenerateTrialCode();
                    string provStatus = pInfo.DatabaseKey == null ? "UNAVAILABLE" : "NOT_PROVISIONED";
                    string provMsg = pInfo.DatabaseKey == null
                        ? "No active TRIAL database mapping configured in Product_Database_Config."
                        : (requireApproval ? "Awaiting internal approval before dummy DB provisioning." : "Pending dummy DB verification.");

                    const string insertTrialSql = @"
                        INSERT INTO dbo.Client_Trial_Details (
                            Client_Id, Product_Id, Subscription_Id, Trial_Code,
                            Requested_Edition, Requested_Modules, Expected_Users, Expected_Branches, Expected_Employees,
                            Trial_Start_Date, Trial_End_Date, Trial_Status, Approval_Status,
                            Approved_By, Approved_Date, Activated_Date,
                            Trial_Database_Key, Provisioning_Status, Provisioning_Message,
                            Idempotency_Key, Terms_Accepted, Privacy_Accepted, Accuracy_Confirmed,
                            Created_Date, Created_By
                        )
                        OUTPUT INSERTED.Trial_Id
                        VALUES (
                            @ClientId, @ProductId, @SubscriptionId, @TrialCode,
                            @RequestedEdition, @RequestedModules, @ExpectedUsers, @ExpectedBranches, @ExpectedEmployees,
                            @TrialStartDate, @TrialEndDate, @TrialStatus, @ApprovalStatus,
                            @ApprovedBy, @ApprovedDate, @ActivatedDate,
                            @TrialDatabaseKey, @ProvisioningStatus, @ProvisioningMessage,
                            @IdempotencyKey, @TermsAccepted, @PrivacyAccepted, @AccuracyConfirmed,
                            GETDATE(), @CreatedBy
                        );";

                    using var tCmd = new SqlCommand(insertTrialSql, conn, transaction);
                    tCmd.Parameters.AddWithValue("@ClientId", savedClient.ClientId);
                    tCmd.Parameters.AddWithValue("@ProductId", sel.ProductId);
                    tCmd.Parameters.AddWithValue("@SubscriptionId", (object?)subscriptionId ?? DBNull.Value);
                    tCmd.Parameters.AddWithValue("@TrialCode", trialCode);
                    tCmd.Parameters.AddWithValue("@RequestedEdition", string.IsNullOrWhiteSpace(sel.Edition) ? "Professional" : sel.Edition.Trim());
                    tCmd.Parameters.AddWithValue("@RequestedModules",
                        sel.RequestedModules != null && sel.RequestedModules.Count > 0
                            ? string.Join(", ", sel.RequestedModules)
                            : DBNull.Value);
                    tCmd.Parameters.AddWithValue("@ExpectedUsers", sel.ExpectedUsers > 0 ? sel.ExpectedUsers : 10);
                    tCmd.Parameters.AddWithValue("@ExpectedBranches", sel.ExpectedBranches > 0 ? sel.ExpectedBranches : 1);
                    tCmd.Parameters.AddWithValue("@ExpectedEmployees", sel.ExpectedEmployees.HasValue && sel.ExpectedEmployees.Value > 0 ? sel.ExpectedEmployees.Value : DBNull.Value);
                    tCmd.Parameters.AddWithValue("@TrialStartDate", (object?)initialStart ?? DBNull.Value);
                    tCmd.Parameters.AddWithValue("@TrialEndDate", (object?)initialEnd ?? DBNull.Value);
                    tCmd.Parameters.AddWithValue("@TrialStatus", initialTrialStatus);
                    tCmd.Parameters.AddWithValue("@ApprovalStatus", initialApprovalStatus);
                    tCmd.Parameters.AddWithValue("@ApprovedBy", requireApproval ? DBNull.Value : SystemActorUserId);
                    tCmd.Parameters.AddWithValue("@ApprovedDate", requireApproval ? DBNull.Value : now);
                    tCmd.Parameters.AddWithValue("@ActivatedDate", requireApproval ? DBNull.Value : now);
                    tCmd.Parameters.AddWithValue("@TrialDatabaseKey", (object?)pInfo.DatabaseKey ?? DBNull.Value);
                    tCmd.Parameters.AddWithValue("@ProvisioningStatus", provStatus);
                    tCmd.Parameters.AddWithValue("@ProvisioningMessage", provMsg);
                    tCmd.Parameters.AddWithValue("@IdempotencyKey", string.IsNullOrWhiteSpace(dto.IdempotencyKey) ? DBNull.Value : dto.IdempotencyKey.Trim());
                    tCmd.Parameters.AddWithValue("@TermsAccepted", dto.TermsAccepted);
                    tCmd.Parameters.AddWithValue("@PrivacyAccepted", dto.PrivacyAccepted);
                    tCmd.Parameters.AddWithValue("@AccuracyConfirmed", dto.AccuracyConfirmed);
                    tCmd.Parameters.AddWithValue("@CreatedBy", SystemActorUserId);

                    int trialId = Convert.ToInt32(await tCmd.ExecuteScalarAsync(cancellationToken));

                    if (string.Equals(pInfo.ProductCode, "HRMS", StringComparison.OrdinalIgnoreCase) &&
                        sel.RequestedModules != null && sel.RequestedModules.Count > 0)
                    {
                        await SaveHrmsClientModulesAsync(conn, transaction, savedClient.ClientId, sel.RequestedModules, cancellationToken);
                    }

                    createdTrials.Add(new PublicTrialItemResultDto
                    {
                        TrialId = trialId,
                        TrialCode = trialCode,
                        ProductId = sel.ProductId,
                        ProductCode = pInfo.ProductCode,
                        ProductName = pInfo.ProductName,
                        Edition = string.IsNullOrWhiteSpace(sel.Edition) ? "Professional" : sel.Edition.Trim(),
                        TrialStatus = initialTrialStatus,
                        ApprovalStatus = initialApprovalStatus,
                        TrialStartDate = initialStart,
                        TrialEndDate = initialEnd,
                        ProvisioningStatus = provStatus,
                        ProvisioningMessage = provMsg
                    });
                }

                await transaction.CommitAsync(cancellationToken);
            }
            catch
            {
                try { await transaction.RollbackAsync(cancellationToken); } catch { }
                throw;
            }

            // External (non-transactional) dummy DB verification if auto-activated
            if (!requireApproval)
            {
                foreach (var tr in createdTrials)
                {
                    var dbKey = productMap[tr.ProductId].DatabaseKey;
                    var (provStatus, provMsg) = await VerifyDummyDatabaseAvailabilityAsync(dbKey, cancellationToken);
                    tr.ProvisioningStatus = provStatus;
                    tr.ProvisioningMessage = provMsg;
                    await UpdateProvisioningResultAsync(conn, tr.TrialId, provStatus, provMsg, cancellationToken);
                }
            }

            return new PublicTrialRegistrationResponseDto
            {
                ApplicationReference = createdTrials.FirstOrDefault()?.TrialCode ?? savedClient.CustomerCode,
                ClientId = savedClient.ClientId,
                CustomerCode = savedClient.CustomerCode,
                ClientName = savedClient.ClientName,
                CustomerStatus = "Trial",
                Trials = createdTrials,
                NextSteps = requireApproval
                    ? new List<string>
                    {
                        "Your trial application has been registered in Prowess CRM.",
                        "Our team will review and approve your request shortly.",
                        "Once approved, your product-wise demo environment will be activated for " + durationDays + " days.",
                        "Use your Trial Reference Code to check status anytime."
                    }
                    : new List<string>
                    {
                        "Your trial has been activated for " + durationDays + " days.",
                        "Your selected products are mapped to their respective demo environments.",
                        "Our onboarding team will send access instructions to your business email."
                    }
            };
        }

        private async Task<PublicTrialRegistrationResponseDto?> TryGetByIdempotencyKeyAsync(
            SqlConnection conn,
            string idempotencyKey,
            CancellationToken cancellationToken)
        {
            const string sql = @"
                SELECT
                    t.Trial_Id, t.Trial_Code, t.Product_Id, p.Product_Code, p.Product_Name,
                    t.Requested_Edition, t.Trial_Status, t.Approval_Status,
                    t.Trial_Start_Date, t.Trial_End_Date, t.Provisioning_Status, t.Provisioning_Message,
                    m.Client_Id, m.Customer_Code, m.Client_Name, m.Customer_Status
                FROM dbo.Client_Trial_Details t WITH (NOLOCK)
                INNER JOIN dbo.Client_Master m WITH (NOLOCK) ON m.Client_Id = t.Client_Id
                INNER JOIN dbo.Product_Master p WITH (NOLOCK) ON p.Product_Id = t.Product_Id
                WHERE t.Idempotency_Key = @Key
                ORDER BY t.Trial_Id ASC;";

            var trials = new List<PublicTrialItemResultDto>();
            int clientId = 0;
            string customerCode = string.Empty;
            string clientName = string.Empty;
            string customerStatus = "Trial";

            using var cmd = new SqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@Key", idempotencyKey);
            using var rdr = await cmd.ExecuteReaderAsync(cancellationToken);
            while (await rdr.ReadAsync(cancellationToken))
            {
                clientId = Convert.ToInt32(rdr["Client_Id"]);
                customerCode = rdr["Customer_Code"]?.ToString() ?? string.Empty;
                clientName = rdr["Client_Name"]?.ToString() ?? string.Empty;
                customerStatus = rdr["Customer_Status"]?.ToString() ?? "Trial";
                trials.Add(new PublicTrialItemResultDto
                {
                    TrialId = Convert.ToInt32(rdr["Trial_Id"]),
                    TrialCode = rdr["Trial_Code"]?.ToString() ?? string.Empty,
                    ProductId = Convert.ToInt32(rdr["Product_Id"]),
                    ProductCode = rdr["Product_Code"]?.ToString() ?? string.Empty,
                    ProductName = rdr["Product_Name"]?.ToString() ?? string.Empty,
                    Edition = rdr["Requested_Edition"]?.ToString() ?? "Professional",
                    TrialStatus = rdr["Trial_Status"]?.ToString() ?? "PENDING",
                    ApprovalStatus = rdr["Approval_Status"]?.ToString() ?? "PENDING",
                    TrialStartDate = rdr["Trial_Start_Date"] as DateTime?,
                    TrialEndDate = rdr["Trial_End_Date"] as DateTime?,
                    ProvisioningStatus = rdr["Provisioning_Status"]?.ToString() ?? "NOT_PROVISIONED",
                    ProvisioningMessage = rdr["Provisioning_Message"] as string
                });
            }

            if (trials.Count == 0) return null;

            return new PublicTrialRegistrationResponseDto
            {
                ApplicationReference = trials[0].TrialCode,
                ClientId = clientId,
                CustomerCode = customerCode,
                ClientName = clientName,
                CustomerStatus = customerStatus,
                Trials = trials,
                NextSteps = new List<string> { "Duplicate submission prevented — returning your existing trial application." }
            };
        }

        // =========================================================================
        // 3. PUBLIC: Check Trial Status by TrialCode
        // =========================================================================
        public async Task<PublicTrialStatusDto?> CheckTrialStatusAsync(string trialCode, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(trialCode)) return null;

            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            await ExpireOverdueTrialsAsync(conn, cancellationToken);

            const string sql = @"
                SELECT TOP 1
                    t.Trial_Code, m.Customer_Code, m.Client_Name,
                    p.Product_Code, p.Product_Name,
                    t.Trial_Status, t.Approval_Status,
                    t.Trial_Start_Date, t.Trial_End_Date,
                    t.Provisioning_Status
                FROM dbo.Client_Trial_Details t WITH (NOLOCK)
                INNER JOIN dbo.Client_Master m WITH (NOLOCK) ON m.Client_Id = t.Client_Id
                INNER JOIN dbo.Product_Master p WITH (NOLOCK) ON p.Product_Id = t.Product_Id
                WHERE UPPER(LTRIM(RTRIM(t.Trial_Code))) = UPPER(LTRIM(RTRIM(@TrialCode)));";

            using var cmd = new SqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@TrialCode", trialCode.Trim());
            using var rdr = await cmd.ExecuteReaderAsync(cancellationToken);
            if (!await rdr.ReadAsync(cancellationToken)) return null;

            string status = rdr["Trial_Status"]?.ToString() ?? string.Empty;
            DateTime? endDate = rdr["Trial_End_Date"] as DateTime?;

            return new PublicTrialStatusDto
            {
                TrialCode = rdr["Trial_Code"]?.ToString() ?? string.Empty,
                CustomerCode = rdr["Customer_Code"]?.ToString() ?? string.Empty,
                ClientName = rdr["Client_Name"]?.ToString() ?? string.Empty,
                ProductCode = rdr["Product_Code"]?.ToString() ?? string.Empty,
                ProductName = rdr["Product_Name"]?.ToString() ?? string.Empty,
                TrialStatus = status,
                ApprovalStatus = rdr["Approval_Status"]?.ToString() ?? string.Empty,
                TrialStartDate = rdr["Trial_Start_Date"] as DateTime?,
                TrialEndDate = endDate,
                DaysRemaining = ComputeDaysRemaining(endDate, status),
                ProvisioningStatus = rdr["Provisioning_Status"]?.ToString() ?? string.Empty
            };
        }

        // =========================================================================
        // 4. INTERNAL: Search, Detail, Approve, Reject, Activate, Suspend
        // =========================================================================
        public async Task<TrialManagementPagedResultDto> SearchTrialsAsync(
            TrialManagementFilterDto filter,
            CancellationToken cancellationToken = default)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            await ExpireOverdueTrialsAsync(conn, cancellationToken);

            int page = filter.Page > 0 ? filter.Page : 1;
            int pageSize = filter.PageSize is > 0 and <= 100 ? filter.PageSize : 20;
            int offset = (page - 1) * pageSize;

            string sortCol = (filter.SortBy ?? "CreatedDate").Trim().ToUpperInvariant() switch
            {
                "TRIALCODE" => "t.Trial_Code",
                "CLIENTNAME" => "m.Client_Name",
                "TRIALENDDATE" => "t.Trial_End_Date",
                "TRIALSTATUS" => "t.Trial_Status",
                _ => "t.Created_Date"
            };
            string sortDir = string.Equals(filter.SortDir, "ASC", StringComparison.OrdinalIgnoreCase) ? "ASC" : "DESC";

            string whereSql = @"
                WHERE 1 = 1
                  AND (@Q IS NULL OR t.Trial_Code LIKE '%' + @Q + '%' OR m.Client_Name LIKE '%' + @Q + '%' OR m.Customer_Code LIKE '%' + @Q + '%')
                  AND (@TrialStatus IS NULL OR t.Trial_Status = @TrialStatus)
                  AND (@ApprovalStatus IS NULL OR t.Approval_Status = @ApprovalStatus)
                  AND (@ProductId IS NULL OR t.Product_Id = @ProductId)";

            string countSql = $@"
                SELECT COUNT(1)
                FROM dbo.Client_Trial_Details t WITH (NOLOCK)
                INNER JOIN dbo.Client_Master m WITH (NOLOCK) ON m.Client_Id = t.Client_Id
                {whereSql};";

            int totalCount;
            using (var cCmd = new SqlCommand(countSql, conn))
            {
                BindFilterParams(cCmd, filter);
                totalCount = Convert.ToInt32(await cCmd.ExecuteScalarAsync(cancellationToken));
            }

            string dataSql = $@"
                SELECT
                    t.Trial_Id, t.Trial_Code, t.Client_Id, m.Customer_Code, m.Client_Name,
                    ISNULL(m.Customer_Status, 'Trial') AS Customer_Status,
                    t.Product_Id, p.Product_Code, p.Product_Name, t.Subscription_Id,
                    t.Requested_Edition, t.Requested_Modules, t.Expected_Users, t.Expected_Branches, t.Expected_Employees,
                    t.Trial_Start_Date, t.Trial_End_Date, t.Trial_Status, t.Approval_Status,
                    t.Trial_Database_Key, t.Trial_Database_Name, t.Provisioning_Status, t.Provisioning_Message, t.Created_Date
                FROM dbo.Client_Trial_Details t WITH (NOLOCK)
                INNER JOIN dbo.Client_Master m WITH (NOLOCK) ON m.Client_Id = t.Client_Id
                INNER JOIN dbo.Product_Master p WITH (NOLOCK) ON p.Product_Id = t.Product_Id
                {whereSql}
                ORDER BY {sortCol} {sortDir}
                OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;";

            var items = new List<TrialManagementRowDto>();
            using (var dCmd = new SqlCommand(dataSql, conn))
            {
                BindFilterParams(dCmd, filter);
                dCmd.Parameters.AddWithValue("@Offset", offset);
                dCmd.Parameters.AddWithValue("@PageSize", pageSize);

                using var rdr = await dCmd.ExecuteReaderAsync(cancellationToken);
                while (await rdr.ReadAsync(cancellationToken))
                {
                    items.Add(MapRow(rdr));
                }
            }

            return new TrialManagementPagedResultDto
            {
                Items = items,
                TotalCount = totalCount,
                Page = page,
                PageSize = pageSize
            };
        }

        public async Task<TrialDetailDto?> GetTrialByIdAsync(int trialId, CancellationToken cancellationToken = default)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            await ExpireOverdueTrialsAsync(conn, cancellationToken);

            const string sql = @"
                SELECT TOP 1
                    t.*, m.Customer_Code, m.Client_Name, ISNULL(m.Customer_Status, 'Trial') AS Customer_Status,
                    m.PAN_No, m.GSTIN_Primary, m.City, m.State,
                    p.Product_Code, p.Product_Name,
                    c.Contact_Name, c.Email, c.Mobile_No
                FROM dbo.Client_Trial_Details t WITH (NOLOCK)
                INNER JOIN dbo.Client_Master m WITH (NOLOCK) ON m.Client_Id = t.Client_Id
                INNER JOIN dbo.Product_Master p WITH (NOLOCK) ON p.Product_Id = t.Product_Id
                OUTER APPLY (
                    SELECT TOP 1 Contact_Name, Email, Mobile_No
                    FROM dbo.Client_Contact cc WITH (NOLOCK)
                    WHERE cc.Client_Id = m.Client_Id AND cc.Is_Active = 'Y'
                    ORDER BY CASE WHEN cc.Is_Primary = 'Y' THEN 0 ELSE 1 END, cc.Contact_Id ASC
                ) c
                WHERE t.Trial_Id = @TrialId;";

            TrialDetailDto? detail = null;
            using (var cmd = new SqlCommand(sql, conn))
            {
                cmd.Parameters.AddWithValue("@TrialId", trialId);
                using var rdr = await cmd.ExecuteReaderAsync(cancellationToken);
                if (await rdr.ReadAsync(cancellationToken))
                {
                    var baseRow = MapRow(rdr);
                    detail = new TrialDetailDto
                    {
                        TrialId = baseRow.TrialId,
                        TrialCode = baseRow.TrialCode,
                        ClientId = baseRow.ClientId,
                        CustomerCode = baseRow.CustomerCode,
                        ClientName = baseRow.ClientName,
                        CustomerStatus = baseRow.CustomerStatus,
                        ProductId = baseRow.ProductId,
                        ProductCode = baseRow.ProductCode,
                        ProductName = baseRow.ProductName,
                        SubscriptionId = baseRow.SubscriptionId,
                        RequestedEdition = baseRow.RequestedEdition,
                        RequestedModules = baseRow.RequestedModules,
                        ExpectedUsers = baseRow.ExpectedUsers,
                        ExpectedBranches = baseRow.ExpectedBranches,
                        ExpectedEmployees = baseRow.ExpectedEmployees,
                        TrialStartDate = baseRow.TrialStartDate,
                        TrialEndDate = baseRow.TrialEndDate,
                        DaysRemaining = baseRow.DaysRemaining,
                        TrialStatus = baseRow.TrialStatus,
                        ApprovalStatus = baseRow.ApprovalStatus,
                        TrialDatabaseKey = baseRow.TrialDatabaseKey,
                        TrialDatabaseName = baseRow.TrialDatabaseName,
                        ProvisioningStatus = baseRow.ProvisioningStatus,
                        ProvisioningMessage = baseRow.ProvisioningMessage,
                        CreatedDate = baseRow.CreatedDate,
                        PrimaryContactName = rdr["Contact_Name"] as string,
                        PrimaryContactEmail = rdr["Email"] as string,
                        PrimaryContactMobile = rdr["Mobile_No"] as string,
                        PanNo = rdr["PAN_No"] as string,
                        GstinPrimary = rdr["GSTIN_Primary"] as string,
                        City = rdr["City"] as string,
                        State = rdr["State"] as string,
                        ApprovedBy = rdr["Approved_By"] == DBNull.Value ? null : Convert.ToInt32(rdr["Approved_By"]),
                        ApprovedDate = rdr["Approved_Date"] as DateTime?,
                        RejectionReason = rdr["Rejection_Reason"] as string,
                        ActivatedDate = rdr["Activated_Date"] as DateTime?,
                        ExpiredDate = rdr["Expired_Date"] as DateTime?
                    };
                }
            }

            if (detail == null) return null;

            const string sibSql = @"
                SELECT
                    t.Trial_Id, t.Trial_Code, t.Client_Id, m.Customer_Code, m.Client_Name,
                    ISNULL(m.Customer_Status, 'Trial') AS Customer_Status,
                    t.Product_Id, p.Product_Code, p.Product_Name, t.Subscription_Id,
                    t.Requested_Edition, t.Requested_Modules, t.Expected_Users, t.Expected_Branches, t.Expected_Employees,
                    t.Trial_Start_Date, t.Trial_End_Date, t.Trial_Status, t.Approval_Status,
                    t.Trial_Database_Key, t.Trial_Database_Name, t.Provisioning_Status, t.Provisioning_Message, t.Created_Date
                FROM dbo.Client_Trial_Details t WITH (NOLOCK)
                INNER JOIN dbo.Client_Master m WITH (NOLOCK) ON m.Client_Id = t.Client_Id
                INNER JOIN dbo.Product_Master p WITH (NOLOCK) ON p.Product_Id = t.Product_Id
                WHERE t.Client_Id = @ClientId
                ORDER BY t.Trial_Id ASC;";

            using var sCmd = new SqlCommand(sibSql, conn);
            sCmd.Parameters.AddWithValue("@ClientId", detail.ClientId);
            using var sRdr = await sCmd.ExecuteReaderAsync(cancellationToken);
            while (await sRdr.ReadAsync(cancellationToken))
            {
                detail.SiblingProductTrials.Add(MapRow(sRdr));
            }

            return detail;
        }

        public async Task<bool> ApproveTrialAsync(TrialActionRequestDto dto, CancellationToken cancellationToken = default)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var tx = (SqlTransaction)await conn.BeginTransactionAsync(cancellationToken);
            try
            {
                const string sql = @"
                    UPDATE dbo.Client_Trial_Details
                    SET Approval_Status = 'APPROVED',
                        Trial_Status    = CASE WHEN Trial_Status = 'PENDING' THEN 'APPROVED' ELSE Trial_Status END,
                        Approved_By     = @ActorUserId,
                        Approved_Date   = GETDATE(),
                        Modified_Date   = GETDATE()
                    OUTPUT INSERTED.Client_Id
                    WHERE Trial_Id = @TrialId AND Trial_Status IN ('PENDING', 'APPROVED');";

                using var cmd = new SqlCommand(sql, conn, tx);
                cmd.Parameters.AddWithValue("@TrialId", dto.TrialId);
                cmd.Parameters.AddWithValue("@ActorUserId", dto.ActorUserId);
                var clientIdObj = await cmd.ExecuteScalarAsync(cancellationToken);
                if (clientIdObj == null || clientIdObj == DBNull.Value)
                {
                    throw new InvalidOperationException("Trial record not found or not in a state eligible for approval.");
                }

                await InsertAuditLogAsync(conn, tx, Convert.ToInt32(clientIdObj), "Trial Management", "Client_Trial_Details", dto.TrialId,
                    "Approval_Status", "PENDING", "APPROVED", dto.Remarks ?? "Trial approved", dto.ActorUserId, cancellationToken);

                await tx.CommitAsync(cancellationToken);
                return true;
            }
            catch
            {
                try { await tx.RollbackAsync(cancellationToken); } catch { }
                throw;
            }
        }

        public async Task<bool> RejectTrialAsync(TrialActionRequestDto dto, CancellationToken cancellationToken = default)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var tx = (SqlTransaction)await conn.BeginTransactionAsync(cancellationToken);
            try
            {
                const string sql = @"
                    UPDATE dbo.Client_Trial_Details
                    SET Approval_Status  = 'REJECTED',
                        Trial_Status     = 'REJECTED',
                        Approved_By      = @ActorUserId,
                        Approved_Date    = GETDATE(),
                        Rejection_Reason = @Reason,
                        Modified_Date    = GETDATE()
                    OUTPUT INSERTED.Client_Id
                    WHERE Trial_Id = @TrialId AND Trial_Status IN ('PENDING', 'APPROVED');";

                using var cmd = new SqlCommand(sql, conn, tx);
                cmd.Parameters.AddWithValue("@TrialId", dto.TrialId);
                cmd.Parameters.AddWithValue("@ActorUserId", dto.ActorUserId);
                cmd.Parameters.AddWithValue("@Reason", string.IsNullOrWhiteSpace(dto.Remarks) ? "Rejected by CRM team" : dto.Remarks.Trim());
                var clientIdObj = await cmd.ExecuteScalarAsync(cancellationToken);
                if (clientIdObj == null || clientIdObj == DBNull.Value)
                {
                    throw new InvalidOperationException("Trial record not found or cannot be rejected in its current state.");
                }

                await InsertAuditLogAsync(conn, tx, Convert.ToInt32(clientIdObj), "Trial Management", "Client_Trial_Details", dto.TrialId,
                    "Trial_Status", "PENDING", "REJECTED", dto.Remarks ?? "Trial rejected", dto.ActorUserId, cancellationToken);

                await tx.CommitAsync(cancellationToken);
                return true;
            }
            catch
            {
                try { await tx.RollbackAsync(cancellationToken); } catch { }
                throw;
            }
        }

        public async Task<TrialManagementRowDto> ActivateTrialAsync(TrialActionRequestDto dto, CancellationToken cancellationToken = default)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);

            // Resolve trial + active Product_Database_Config
            const string fetchSql = @"
                SELECT TOP 1
                    t.Trial_Id, t.Client_Id, t.Product_Id, t.Subscription_Id, t.Trial_Status,
                    t.Trial_Database_Name,
                    m.Customer_Code, p.Product_Code,
                    c.Database_Key, c.Is_Active AS Config_Active
                FROM dbo.Client_Trial_Details t WITH (NOLOCK)
                INNER JOIN dbo.Client_Master m WITH (NOLOCK) ON m.Client_Id = t.Client_Id
                INNER JOIN dbo.Product_Master p WITH (NOLOCK) ON p.Product_Id = t.Product_Id
                LEFT JOIN dbo.Product_Database_Config c WITH (NOLOCK)
                    ON c.Product_Id = t.Product_Id AND c.Environment_Type = 'TRIAL'
                WHERE t.Trial_Id = @TrialId;";

            int clientId, productId;
            int? subscriptionId;
            string currentStatus, customerCode, productCode;
            string? existingDbName;
            string? dbKey;
            bool configActive;

            using (var fCmd = new SqlCommand(fetchSql, conn))
            {
                fCmd.Parameters.AddWithValue("@TrialId", dto.TrialId);
                using var rdr = await fCmd.ExecuteReaderAsync(cancellationToken);
                if (!await rdr.ReadAsync(cancellationToken))
                {
                    throw new InvalidOperationException($"Trial ID {dto.TrialId} not found.");
                }
                clientId = Convert.ToInt32(rdr["Client_Id"]);
                productId = Convert.ToInt32(rdr["Product_Id"]);
                subscriptionId = rdr["Subscription_Id"] == DBNull.Value ? null : Convert.ToInt32(rdr["Subscription_Id"]);
                currentStatus = rdr["Trial_Status"]?.ToString() ?? string.Empty;
                customerCode = rdr["Customer_Code"]?.ToString()?.Trim() ?? string.Empty;
                productCode = rdr["Product_Code"]?.ToString()?.Trim() ?? string.Empty;
                existingDbName = rdr["Trial_Database_Name"] as string;
                dbKey = rdr["Database_Key"] as string;
                configActive = rdr["Config_Active"] != DBNull.Value && Convert.ToBoolean(rdr["Config_Active"]);
            }

            if (currentStatus is "REJECTED" or "CONVERTED")
            {
                throw new InvalidOperationException($"Cannot activate a trial in '{currentStatus}' status.");
            }

            if (string.IsNullOrWhiteSpace(dbKey) || !configActive)
            {
                await UpdateProvisioningResultAsync(conn, dto.TrialId, "UNAVAILABLE",
                    "Active TRIAL database mapping is missing in dbo.Product_Database_Config.", cancellationToken);
                throw new InvalidOperationException("No active TRIAL database mapping found for this product in Product_Database_Config.");
            }

            // Provision dedicated trial DB from .bak template if TrialProvisioning is configured; otherwise verify shared dummy DB
            string? trialDbName = existingDbName;
            string provStatus, provMsg;

            string? provServerConn = _configuration["TrialProvisioning:ServerConnectionString"];
            string? templateBakPath = _configuration[$"TrialProvisioning:Templates:{dbKey.Trim()}"];

            if (!string.IsNullOrWhiteSpace(provServerConn) && !string.IsNullOrWhiteSpace(templateBakPath))
            {
                var restoreRes = await ProvisionTrialDatabaseFromBackupAsync(
                    provServerConn, templateBakPath, productCode, customerCode, existingDbName, cancellationToken);
                provStatus = restoreRes.Status;
                provMsg = restoreRes.Message;
                trialDbName = restoreRes.DatabaseName;
            }
            else
            {
                (provStatus, provMsg) = await VerifyDummyDatabaseAvailabilityAsync(dbKey.Trim(), cancellationToken);
            }

            if (provStatus == "UNAVAILABLE" || provStatus == "FAILED")
            {
                await UpdateProvisioningResultAsync(conn, dto.TrialId, provStatus, provMsg, cancellationToken);
                throw new InvalidOperationException(provMsg);
            }

            int durationDays = dto.DurationDays.HasValue && dto.DurationDays.Value > 0 ? dto.DurationDays.Value : DefaultTrialDays;
            DateTime start = DateTime.Now;
            DateTime end = start.AddDays(durationDays);

            using var tx = (SqlTransaction)await conn.BeginTransactionAsync(cancellationToken);
            try
            {
                const string actSql = @"
                    UPDATE dbo.Client_Trial_Details
                    SET Approval_Status      = 'APPROVED',
                        Trial_Status         = 'ACTIVE',
                        Approved_By          = COALESCE(Approved_By, @ActorUserId),
                        Approved_Date        = COALESCE(Approved_Date, GETDATE()),
                        Trial_Start_Date     = @StartDate,
                        Trial_End_Date       = @EndDate,
                        Activated_Date       = GETDATE(),
                        Trial_Database_Key   = @DbKey,
                        Trial_Database_Name  = @DbName,
                        Provisioning_Status  = @ProvStatus,
                        Provisioning_Message = @ProvMsg,
                        Modified_Date        = GETDATE()
                    WHERE Trial_Id = @TrialId;";

                using (var aCmd = new SqlCommand(actSql, conn, tx))
                {
                    aCmd.Parameters.AddWithValue("@TrialId", dto.TrialId);
                    aCmd.Parameters.AddWithValue("@ActorUserId", dto.ActorUserId);
                    aCmd.Parameters.AddWithValue("@StartDate", start);
                    aCmd.Parameters.AddWithValue("@EndDate", end);
                    aCmd.Parameters.AddWithValue("@DbKey", dbKey.Trim());
                    aCmd.Parameters.AddWithValue("@DbName", string.IsNullOrWhiteSpace(trialDbName) ? DBNull.Value : trialDbName.Trim());
                    aCmd.Parameters.AddWithValue("@ProvStatus", provStatus);
                    aCmd.Parameters.AddWithValue("@ProvMsg", provMsg);
                    await aCmd.ExecuteNonQueryAsync(cancellationToken);
                }

                if (subscriptionId.HasValue)
                {
                    const string subUpdSql = @"
                        UPDATE dbo.Client_Subscription
                        SET Subscription_Status = 'Trial',
                            Start_Date = @StartDate,
                            End_Date = @EndDate,
                            Modified_By = @ActorUserId,
                            Modified_Date = GETDATE()
                        WHERE Subscription_Id = @SubscriptionId;";
                    using var sCmd = new SqlCommand(subUpdSql, conn, tx);
                    sCmd.Parameters.AddWithValue("@SubscriptionId", subscriptionId.Value);
                    sCmd.Parameters.AddWithValue("@StartDate", start.Date);
                    sCmd.Parameters.AddWithValue("@EndDate", end.Date);
                    sCmd.Parameters.AddWithValue("@ActorUserId", dto.ActorUserId);
                    await sCmd.ExecuteNonQueryAsync(cancellationToken);
                }

                await InsertAuditLogAsync(conn, tx, clientId, "Trial Management", "Client_Trial_Details", dto.TrialId,
                    "Trial_Status", currentStatus, "ACTIVE", dto.Remarks ?? $"Activated with dummy DB '{dbKey}' for {durationDays} days",
                    dto.ActorUserId, cancellationToken);

                await tx.CommitAsync(cancellationToken);
            }
            catch
            {
                try { await tx.RollbackAsync(cancellationToken); } catch { }
                throw;
            }

            var detail = await GetTrialByIdAsync(dto.TrialId, cancellationToken);

            // Push assigned HRMS modules to the cloud HRMS instance after activation
            if (string.Equals(productCode, "HRMS", StringComparison.OrdinalIgnoreCase))
            {
                await PushHrmsModulesOnActivationAsync(conn, clientId, cancellationToken);
            }

            return detail!;
        }

        private async Task PushHrmsModulesOnActivationAsync(
            SqlConnection conn,
            int clientId,
            CancellationToken cancellationToken)
        {
            string? hrmsCloudUrl = _configuration["HrmsCloudApiUrl"] ?? _configuration["TrialProvisioning:HrmsCloudApiUrl"];
            if (string.IsNullOrWhiteSpace(hrmsCloudUrl)) return;

            try
            {
                var modules = new List<object>();
                const string sql = @"
                    IF OBJECT_ID('dbo.Client_Modules', 'U') IS NOT NULL
                       AND OBJECT_ID('dbo.Module_Master', 'U') IS NOT NULL
                    BEGIN
                        SELECT m.Module_Id, m.Module_Name, m.Short_Name, m.Description
                        FROM dbo.Client_Modules cm WITH (NOLOCK)
                        INNER JOIN dbo.Module_Master m WITH (NOLOCK) ON m.Module_Id = cm.Module_Id
                        WHERE cm.Client_Id = @ClientId
                          AND UPPER(ISNULL(m.Is_Active, 'Y')) = 'Y'
                        ORDER BY m.Module_Id ASC;
                    END";
                using (var cmd = new SqlCommand(sql, conn))
                {
                    cmd.Parameters.AddWithValue("@ClientId", clientId);
                    using var rdr = await cmd.ExecuteReaderAsync(cancellationToken);
                    while (await rdr.ReadAsync(cancellationToken))
                    {
                        modules.Add(new
                        {
                            ModuleId = Convert.ToInt32(rdr["Module_Id"]),
                            ModuleName = rdr["Module_Name"]?.ToString() ?? string.Empty,
                            ShortName = rdr["Short_Name"]?.ToString() ?? string.Empty,
                            Description = rdr["Description"] as string
                        });
                    }
                }

                if (modules.Count == 0) return;

                string syncUrl = $"{hrmsCloudUrl.TrimEnd('/')}/api/CrmSync/sync-client-modules?clientId={clientId}";
                var http = _httpClientFactory.CreateClient();
                using var req = new HttpRequestMessage(HttpMethod.Post, syncUrl)
                {
                    Content = new StringContent(JsonSerializer.Serialize(modules), Encoding.UTF8, "application/json")
                };
                string? syncKey = _configuration["TenantRegistry:ApiKey"];
                if (!string.IsNullOrWhiteSpace(syncKey))
                {
                    req.Headers.TryAddWithoutValidation("X-CRM-Sync-Key", syncKey.Trim());
                }

                var resp = await http.SendAsync(req, cancellationToken);
                if (!resp.IsSuccessStatusCode)
                {
                    string err = await resp.Content.ReadAsStringAsync(cancellationToken);
                    _logger.LogWarning("HRMS module sync failed for ClientId={ClientId}: {Status} {Error}", clientId, (int)resp.StatusCode, err);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Exception pushing HRMS modules on trial activation for ClientId={ClientId}", clientId);
            }
        }

        public async Task<bool> SuspendOrReactivateTrialAsync(TrialActionRequestDto dto, bool suspend, CancellationToken cancellationToken = default)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var tx = (SqlTransaction)await conn.BeginTransactionAsync(cancellationToken);
            try
            {
                string targetStatus = suspend ? "SUSPENDED" : "ACTIVE";
                string allowedFrom = suspend ? "ACTIVE" : "SUSPENDED";

                const string sql = @"
                    UPDATE dbo.Client_Trial_Details
                    SET Trial_Status  = @TargetStatus,
                        Modified_Date = GETDATE()
                    OUTPUT INSERTED.Client_Id
                    WHERE Trial_Id = @TrialId AND Trial_Status = @AllowedFrom;";

                using var cmd = new SqlCommand(sql, conn, tx);
                cmd.Parameters.AddWithValue("@TrialId", dto.TrialId);
                cmd.Parameters.AddWithValue("@TargetStatus", targetStatus);
                cmd.Parameters.AddWithValue("@AllowedFrom", allowedFrom);
                var clientIdObj = await cmd.ExecuteScalarAsync(cancellationToken);
                if (clientIdObj == null || clientIdObj == DBNull.Value)
                {
                    throw new InvalidOperationException($"Trial must be in '{allowedFrom}' status to perform this action.");
                }

                await InsertAuditLogAsync(conn, tx, Convert.ToInt32(clientIdObj), "Trial Management", "Client_Trial_Details", dto.TrialId,
                    "Trial_Status", allowedFrom, targetStatus, dto.Remarks ?? $"Trial {targetStatus.ToLowerInvariant()}",
                    dto.ActorUserId, cancellationToken);

                await tx.CommitAsync(cancellationToken);
                return true;
            }
            catch
            {
                try { await tx.RollbackAsync(cancellationToken); } catch { }
                throw;
            }
        }

        // =========================================================================
        // 5. INTERNAL: Trial-to-Paid Conversion (Partial or Full, Same Client_Id)
        // =========================================================================
        public async Task<ConvertTrialToPaidResponseDto> ConvertToPaidAsync(
            ConvertTrialToPaidRequestDto dto,
            CancellationToken cancellationToken = default)
        {
            if (dto.TrialIds == null || dto.TrialIds.Count == 0)
            {
                throw new InvalidOperationException("Select at least one trial product to convert.");
            }

            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            using var tx = (SqlTransaction)await conn.BeginTransactionAsync(cancellationToken);

            try
            {
                // Verify existing Client_Master record (NEVER create a duplicate Client_Master)
                const string masterSql = @"
                    SELECT Client_Id, Customer_Code, Client_Name, Customer_Status
                    FROM dbo.Client_Master
                    WHERE Client_Id = @ClientId;";

                string customerCode, clientName, prevStatus;
                using (var mCmd = new SqlCommand(masterSql, conn, tx))
                {
                    mCmd.Parameters.AddWithValue("@ClientId", dto.ClientId);
                    using var rdr = await mCmd.ExecuteReaderAsync(cancellationToken);
                    if (!await rdr.ReadAsync(cancellationToken))
                    {
                        throw new InvalidOperationException($"Client ID {dto.ClientId} not found.");
                    }
                    customerCode = rdr["Customer_Code"]?.ToString() ?? string.Empty;
                    clientName = rdr["Client_Name"]?.ToString() ?? string.Empty;
                    prevStatus = rdr["Customer_Status"]?.ToString() ?? "Trial";
                }

                // Update existing Client_Master status to Active (if still Trial/Onboarding/Prospect)
                const string updMasterSql = @"
                    UPDATE dbo.Client_Master
                    SET Customer_Status    = 'Active',
                        Registration_Stage = 'COMPLETED',
                        Is_Active          = 'Y',
                        Modified_By        = @ActorUserId,
                        Modified_Date      = GETDATE()
                    WHERE Client_Id = @ClientId;";
                using (var umCmd = new SqlCommand(updMasterSql, conn, tx))
                {
                    umCmd.Parameters.AddWithValue("@ClientId", dto.ClientId);
                    umCmd.Parameters.AddWithValue("@ActorUserId", dto.ActorUserId);
                    await umCmd.ExecuteNonQueryAsync(cancellationToken);
                }

                var convertedIds = new List<int>();
                DateTime startDate = dto.ContractStartDate ?? DateTime.Today;
                string subTypeNorm = (dto.SubscriptionType ?? "Annual").Trim();
                DateTime computedEnd = subTypeNorm.ToUpperInvariant() switch
                {
                    "MONTHLY" => startDate.AddMonths(1).AddDays(-1),
                    "MULTI-YEAR" => startDate.AddYears(3).AddDays(-1),
                    "PERPETUAL + AMC" => startDate.AddYears(99),
                    _ => startDate.AddYears(1).AddDays(-1)
                };
                DateTime endDate = dto.ContractEndDate ?? computedEnd;
                DateTime renewalDate = string.Equals(subTypeNorm, "Perpetual + AMC", StringComparison.OrdinalIgnoreCase)
                    ? startDate.AddYears(1).AddDays(-1)
                    : endDate;

                foreach (int trialId in dto.TrialIds.Distinct())
                {
                    const string updTrialSql = @"
                        UPDATE dbo.Client_Trial_Details
                        SET Trial_Status  = 'CONVERTED',
                            Modified_Date = GETDATE()
                        OUTPUT INSERTED.Subscription_Id, INSERTED.Product_Id, INSERTED.Trial_Database_Key, INSERTED.Trial_Database_Name
                        WHERE Trial_Id = @TrialId AND Client_Id = @ClientId AND Trial_Status <> 'CONVERTED';";

                    int? subId = null;
                    int productId = 0;
                    string? trialDbKey = null;
                    string? trialDbName = null;
                    using (var utCmd = new SqlCommand(updTrialSql, conn, tx))
                    {
                        utCmd.Parameters.AddWithValue("@TrialId", trialId);
                        utCmd.Parameters.AddWithValue("@ClientId", dto.ClientId);
                        using var tRdr = await utCmd.ExecuteReaderAsync(cancellationToken);
                        if (!await tRdr.ReadAsync(cancellationToken))
                        {
                            throw new InvalidOperationException($"Trial ID {trialId} not found for Client ID {dto.ClientId} or already converted.");
                        }
                        subId = tRdr["Subscription_Id"] == DBNull.Value ? null : Convert.ToInt32(tRdr["Subscription_Id"]);
                        productId = Convert.ToInt32(tRdr["Product_Id"]);
                        trialDbKey = tRdr["Trial_Database_Key"] as string;
                        trialDbName = tRdr["Trial_Database_Name"] as string;
                    }

                    // Resolve Product_Code for Client_Technical_Config sync
                    string? prodCode = null;
                    using (var pcCmd = new SqlCommand("SELECT Product_Code FROM dbo.Product_Master WHERE Product_Id = @ProductId;", conn, tx))
                    {
                        pcCmd.Parameters.AddWithValue("@ProductId", productId);
                        prodCode = (await pcCmd.ExecuteScalarAsync(cancellationToken))?.ToString()?.Trim().ToUpperInvariant();
                    }

                    if (!string.IsNullOrWhiteSpace(prodCode))
                    {
                        await SyncTrialDbToTechnicalConfigAsync(
                            conn, tx, dto.ClientId, prodCode, trialDbName, trialDbKey, dto.ActorUserId, cancellationToken);
                    }

                    if (subId.HasValue)
                    {
                        const string updSubSql = @"
                            UPDATE dbo.Client_Subscription
                            SET Subscription_Type   = COALESCE(@SubType, 'Annual'),
                                Edition             = COALESCE(@Edition, Edition),
                                License_Type        = 'Named user',
                                Licensed_Users      = COALESCE(@Users, Licensed_Users),
                                Start_Date          = @StartDate,
                                End_Date            = @EndDate,
                                Renewal_Date        = @RenewalDate,
                                Subscription_Status = 'Confirmed',
                                Modified_By         = @ActorUserId,
                                Modified_Date       = GETDATE()
                            WHERE Subscription_Id = @SubscriptionId;";

                        using var usCmd = new SqlCommand(updSubSql, conn, tx);
                        usCmd.Parameters.AddWithValue("@SubscriptionId", subId.Value);
                        usCmd.Parameters.AddWithValue("@SubType", string.IsNullOrWhiteSpace(dto.SubscriptionType) ? DBNull.Value : dto.SubscriptionType.Trim());
                        usCmd.Parameters.AddWithValue("@Edition", string.IsNullOrWhiteSpace(dto.Edition) ? DBNull.Value : dto.Edition.Trim());
                        usCmd.Parameters.AddWithValue("@Users", (object?)dto.LicensedUsers ?? DBNull.Value);
                        usCmd.Parameters.AddWithValue("@StartDate", startDate);
                        usCmd.Parameters.AddWithValue("@EndDate", endDate);
                        usCmd.Parameters.AddWithValue("@RenewalDate", renewalDate);
                        usCmd.Parameters.AddWithValue("@ActorUserId", dto.ActorUserId);
                        await usCmd.ExecuteNonQueryAsync(cancellationToken);
                    }

                    convertedIds.Add(trialId);
                }

                // Update commercial info if provided
                if (!string.IsNullOrWhiteSpace(dto.PaymentTerms) ||
                    !string.IsNullOrWhiteSpace(dto.BillingContactPerson) ||
                    !string.IsNullOrWhiteSpace(dto.BillingEmail))
                {
                    const string comSql = @"
                        UPDATE dbo.Client_Commercial
                        SET Payment_Terms          = COALESCE(@PaymentTerms, Payment_Terms),
                            Billing_Contact_Person = COALESCE(@BillingContact, Billing_Contact_Person),
                            Billing_Email          = COALESCE(@BillingEmail, Billing_Email),
                            Contract_Start_Date    = @StartDate,
                            Contract_End_Date      = @EndDate,
                            Modified_By            = @ActorUserId,
                            Modified_Date          = GETDATE()
                        WHERE Client_Id = @ClientId;";
                    using var cCmd = new SqlCommand(comSql, conn, tx);
                    cCmd.Parameters.AddWithValue("@ClientId", dto.ClientId);
                    cCmd.Parameters.AddWithValue("@PaymentTerms", string.IsNullOrWhiteSpace(dto.PaymentTerms) ? DBNull.Value : dto.PaymentTerms.Trim());
                    cCmd.Parameters.AddWithValue("@BillingContact", string.IsNullOrWhiteSpace(dto.BillingContactPerson) ? DBNull.Value : dto.BillingContactPerson.Trim());
                    cCmd.Parameters.AddWithValue("@BillingEmail", string.IsNullOrWhiteSpace(dto.BillingEmail) ? DBNull.Value : dto.BillingEmail.Trim());
                    cCmd.Parameters.AddWithValue("@StartDate", startDate);
                    cCmd.Parameters.AddWithValue("@EndDate", endDate);
                    cCmd.Parameters.AddWithValue("@ActorUserId", dto.ActorUserId);
                    await cCmd.ExecuteNonQueryAsync(cancellationToken);
                }

                await InsertAuditLogAsync(conn, tx, dto.ClientId, "Trial Conversion", "Client_Master", dto.ClientId,
                    "Customer_Status", prevStatus, "Active",
                    dto.Remarks ?? $"Converted {convertedIds.Count} trial product(s) to Paid subscription.",
                    dto.ActorUserId, cancellationToken);

                const string remSql = @"
                    SELECT COUNT(1)
                    FROM dbo.Client_Trial_Details
                    WHERE Client_Id = @ClientId AND Trial_Status IN ('PENDING', 'APPROVED', 'ACTIVE');";
                int remaining;
                using (var rCmd = new SqlCommand(remSql, conn, tx))
                {
                    rCmd.Parameters.AddWithValue("@ClientId", dto.ClientId);
                    remaining = Convert.ToInt32(await rCmd.ExecuteScalarAsync(cancellationToken));
                }

                await tx.CommitAsync(cancellationToken);

                return new ConvertTrialToPaidResponseDto
                {
                    ClientId = dto.ClientId,
                    CustomerCode = customerCode,
                    ClientName = clientName,
                    CustomerStatus = "Active",
                    ConvertedTrialIds = convertedIds,
                    RemainingActiveOrPendingTrials = remaining,
                    Message = $"Converted {convertedIds.Count} trial product(s) to paid under existing ClientId {dto.ClientId} ({customerCode}). Continue technical/11-step activation for production deployment."
                };
            }
            catch
            {
                try { await tx.RollbackAsync(cancellationToken); } catch { }
                throw;
            }
        }

        // =========================================================================
        // 6. Product-Wise Dummy Database Config Management
        // =========================================================================
        public async Task<IEnumerable<ProductDatabaseConfigDto>> GetAllProductDatabaseMappingsAsync(CancellationToken cancellationToken = default)
        {
            var list = new List<ProductDatabaseConfigDto>();
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);

            const string sql = @"
                SELECT
                    ISNULL(c.Config_Id, 0) AS Config_Id,
                    p.Product_Id,
                    p.Product_Code,
                    p.Product_Name,
                    ISNULL(c.Database_Key, '') AS Database_Key,
                    ISNULL(c.Environment_Type, 'TRIAL') AS Environment_Type,
                    ISNULL(c.Is_Active, 0) AS Is_Active,
                    ISNULL(c.Created_Date, p.Created_Date) AS Created_Date,
                    c.Modified_Date
                FROM dbo.Product_Master p WITH (NOLOCK)
                LEFT JOIN dbo.Product_Database_Config c WITH (NOLOCK)
                    ON c.Product_Id = p.Product_Id AND c.Environment_Type = 'TRIAL'
                WHERE p.Is_Active = 1
                ORDER BY p.Sort_Order ASC;";

            using var cmd = new SqlCommand(sql, conn);
            using var rdr = await cmd.ExecuteReaderAsync(cancellationToken);
            while (await rdr.ReadAsync(cancellationToken))
            {
                string dbKey = rdr["Database_Key"]?.ToString() ?? string.Empty;
                list.Add(new ProductDatabaseConfigDto
                {
                    ConfigId = Convert.ToInt32(rdr["Config_Id"]),
                    ProductId = Convert.ToInt32(rdr["Product_Id"]),
                    ProductCode = rdr["Product_Code"]?.ToString() ?? string.Empty,
                    ProductName = rdr["Product_Name"]?.ToString() ?? string.Empty,
                    DatabaseKey = dbKey,
                    EnvironmentType = rdr["Environment_Type"]?.ToString() ?? "TRIAL",
                    IsActive = Convert.ToBoolean(rdr["Is_Active"]),
                    IsServerConnectionConfigured = !string.IsNullOrWhiteSpace(dbKey) &&
                        !string.IsNullOrWhiteSpace(_configuration[$"TrialDatabases:{dbKey}"]),
                    CreatedDate = Convert.ToDateTime(rdr["Created_Date"]),
                    ModifiedDate = rdr["Modified_Date"] as DateTime?
                });
            }

            return list;
        }

        public async Task<ProductDatabaseConfigDto?> GetProductDatabaseMappingAsync(int productId, CancellationToken cancellationToken = default)
        {
            var all = await GetAllProductDatabaseMappingsAsync(cancellationToken);
            return all.FirstOrDefault(x => x.ProductId == productId);
        }

        public async Task<ProductDatabaseConfigDto> UpdateProductDatabaseMappingAsync(
            UpdateProductDatabaseConfigDto dto,
            CancellationToken cancellationToken = default)
        {
            using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            string envType = string.IsNullOrWhiteSpace(dto.EnvironmentType) ? "TRIAL" : dto.EnvironmentType.Trim().ToUpperInvariant();
            string dbKey = dto.DatabaseKey.Trim().ToUpperInvariant();

            const string sql = @"
                IF EXISTS (SELECT 1 FROM dbo.Product_Database_Config WHERE Product_Id = @ProductId AND Environment_Type = @EnvType)
                BEGIN
                    UPDATE dbo.Product_Database_Config
                    SET Database_Key  = @DbKey,
                        Is_Active     = @IsActive,
                        Modified_Date = GETDATE()
                    WHERE Product_Id = @ProductId AND Environment_Type = @EnvType;
                END
                ELSE
                BEGIN
                    INSERT INTO dbo.Product_Database_Config (Product_Id, Database_Key, Environment_Type, Is_Active, Created_Date)
                    VALUES (@ProductId, @DbKey, @EnvType, @IsActive, GETDATE());
                END";

            using var cmd = new SqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@ProductId", dto.ProductId);
            cmd.Parameters.AddWithValue("@DbKey", dbKey);
            cmd.Parameters.AddWithValue("@EnvType", envType);
            cmd.Parameters.AddWithValue("@IsActive", dto.IsActive);
            await cmd.ExecuteNonQueryAsync(cancellationToken);

            var updated = await GetProductDatabaseMappingAsync(dto.ProductId, cancellationToken);
            return updated ?? throw new InvalidOperationException($"Product ID {dto.ProductId} not found.");
        }

        // =========================================================================
        // Helpers: Dummy DB Verification, Expiry, Audit, Mapping
        // =========================================================================
        private async Task SyncTrialDbToTechnicalConfigAsync(
            SqlConnection conn,
            SqlTransaction tx,
            int clientId,
            string productCode,
            string? trialDbName,
            string? trialDbKey,
            int actorUserId,
            CancellationToken cancellationToken)
        {
            string? baseConnStr = null;
            if (!string.IsNullOrWhiteSpace(trialDbName))
            {
                baseConnStr = _configuration["TrialProvisioning:ServerConnectionString"];
            }
            if (string.IsNullOrWhiteSpace(baseConnStr) && !string.IsNullOrWhiteSpace(trialDbKey))
            {
                baseConnStr = _configuration[$"TrialDatabases:{trialDbKey.Trim()}"];
            }
            if (string.IsNullOrWhiteSpace(baseConnStr))
            {
                return;
            }

            SqlConnectionStringBuilder builder;
            try
            {
                builder = new SqlConnectionStringBuilder(baseConnStr.Trim());
                if (!string.IsNullOrWhiteSpace(trialDbName))
                {
                    builder.InitialCatalog = trialDbName.Trim();
                }
                builder.MultipleActiveResultSets = true;
                builder.TrustServerCertificate = true;
            }
            catch
            {
                return;
            }

            string dataSource = builder.DataSource ?? string.Empty;
            string serverHost = dataSource;
            int port = 1433;
            int commaIdx = dataSource.LastIndexOf(',');
            if (commaIdx > 0 && int.TryParse(dataSource[(commaIdx + 1)..].Trim(), out int parsedPort))
            {
                serverHost = dataSource[..commaIdx].Trim();
                port = parsedPort;
            }

            string? techEncryptionKey = _configuration["TechnicalConfigEncryption:Key"];
            string? encHost = string.IsNullOrWhiteSpace(serverHost) ? null : TechnicalConfigEncryptionHelper.Encrypt(serverHost, techEncryptionKey);
            string? encDb = string.IsNullOrWhiteSpace(builder.InitialCatalog) ? null : TechnicalConfigEncryptionHelper.Encrypt(builder.InitialCatalog, techEncryptionKey);
            string? encUser = string.IsNullOrWhiteSpace(builder.UserID) ? null : TechnicalConfigEncryptionHelper.Encrypt(builder.UserID, techEncryptionKey);
            string? encPass = string.IsNullOrWhiteSpace(builder.Password) ? null : TechnicalConfigEncryptionHelper.Encrypt(builder.Password, techEncryptionKey);
            string? encConn = string.IsNullOrWhiteSpace(builder.ConnectionString) ? null : TechnicalConfigEncryptionHelper.Encrypt(builder.ConnectionString, techEncryptionKey);

            const string upsertSql = @"
                IF EXISTS (SELECT 1 FROM dbo.Client_Technical_Config WHERE Client_Id = @ClientId AND Product_Code = @ProductCode)
                BEGIN
                    UPDATE dbo.Client_Technical_Config
                    SET Deployment_Type   = 'Cloud',
                        SQL_Version       = COALESCE(SQL_Version, 'SQL Server 2022'),
                        Server_Host       = @ServerHost,
                        Port              = @Port,
                        Database_Name     = @DatabaseName,
                        DB_User           = @DbUser,
                        DB_Password       = @DbPassword,
                        Connection_String = @ConnectionString,
                        Is_Active         = 'Y',
                        Technical_Remarks = @Remarks,
                        Modified_By       = @ActorUserId,
                        Modified_Date     = GETDATE()
                    WHERE Client_Id = @ClientId AND Product_Code = @ProductCode;
                END
                ELSE
                BEGIN
                    INSERT INTO dbo.Client_Technical_Config (
                        Client_Id, Product_Code, Deployment_Type, SQL_Version,
                        Server_Host, Port, Database_Name, DB_User, DB_Password, Connection_String,
                        Is_Active, Technical_Remarks, Created_By, Created_Date
                    )
                    VALUES (
                        @ClientId, @ProductCode, 'Cloud', 'SQL Server 2022',
                        @ServerHost, @Port, @DatabaseName, @DbUser, @DbPassword, @ConnectionString,
                        'Y', @Remarks, @ActorUserId, GETDATE()
                    );
                END";

            using var cmd = new SqlCommand(upsertSql, conn, tx);
            cmd.Parameters.AddWithValue("@ClientId", clientId);
            cmd.Parameters.AddWithValue("@ProductCode", productCode);
            cmd.Parameters.AddWithValue("@ServerHost", (object?)encHost ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@Port", port);
            cmd.Parameters.AddWithValue("@DatabaseName", (object?)encDb ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@DbUser", (object?)encUser ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@DbPassword", (object?)encPass ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@ConnectionString", (object?)encConn ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@Remarks", "Auto-migrated from Trial database on Paid conversion.");
            cmd.Parameters.AddWithValue("@ActorUserId", actorUserId);
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        private static async Task SaveHrmsClientModulesAsync(
            SqlConnection conn,
            SqlTransaction tx,
            int clientId,
            List<string> requestedModules,
            CancellationToken cancellationToken)
        {
            const string sql = @"
                IF OBJECT_ID('dbo.Module_Master', 'U') IS NOT NULL
                   AND OBJECT_ID('dbo.Client_Modules', 'U') IS NOT NULL
                BEGIN
                    INSERT INTO dbo.Client_Modules (Client_Id, Module_Id)
                    SELECT @ClientId, m.Module_Id
                    FROM dbo.Module_Master m
                    WHERE UPPER(LTRIM(RTRIM(m.Module_Name))) = UPPER(LTRIM(RTRIM(@ModuleName)))
                      AND UPPER(ISNULL(m.Is_Active, 'Y')) = 'Y'
                      AND NOT EXISTS (
                          SELECT 1 FROM dbo.Client_Modules cm
                          WHERE cm.Client_Id = @ClientId AND cm.Module_Id = m.Module_Id
                      );
                END";

            foreach (var modName in requestedModules.Where(m => !string.IsNullOrWhiteSpace(m)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                using var cmd = new SqlCommand(sql, conn, tx);
                cmd.Parameters.AddWithValue("@ClientId", clientId);
                cmd.Parameters.AddWithValue("@ModuleName", modName.Trim());
                await cmd.ExecuteNonQueryAsync(cancellationToken);
            }
        }

        private async Task<(string Status, string Message, string? DatabaseName)> ProvisionTrialDatabaseFromBackupAsync(
            string serverConnStr,
            string bakPath,
            string productCode,
            string customerCode,
            string? existingDbName,
            CancellationToken cancellationToken)
        {
            // Never allow TrialProvisioning to point to the primary CRM database server/catalog
            string? crmConnStr = _configuration.GetConnectionString("DefaultConnection");
            if (!string.IsNullOrWhiteSpace(crmConnStr) &&
                string.Equals(serverConnStr.Trim(), crmConnStr.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return ("UNAVAILABLE", "Security block: TrialProvisioning cannot point to the primary CRM database.", null);
            }

            string cleanProd = new string((productCode ?? "TRIAL").ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());
            string cleanCode = new string((customerCode ?? "CLIENT").ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());
            string targetDbName = !string.IsNullOrWhiteSpace(existingDbName)
                ? existingDbName.Trim()
                : $"{cleanProd}_TRIAL_{cleanCode}";

            // Strict identifier validation (alphanumeric + underscore only)
            if (!System.Text.RegularExpressions.Regex.IsMatch(targetDbName, @"^[A-Z0-9_]{3,120}$"))
            {
                return ("FAILED", $"Invalid generated trial database name '{targetDbName}'.", null);
            }

            try
            {
                var masterBuilder = new SqlConnectionStringBuilder(serverConnStr)
                {
                    InitialCatalog = "master",
                    ConnectTimeout = 10
                };
                using var srvConn = new SqlConnection(masterBuilder.ConnectionString);
                await srvConn.OpenAsync(cancellationToken);

                // 1. Check if DB already exists (idempotent re-activation)
                using (var existsCmd = new SqlCommand("SELECT DB_ID(@DbName);", srvConn))
                {
                    existsCmd.Parameters.AddWithValue("@DbName", targetDbName);
                    var dbIdObj = await existsCmd.ExecuteScalarAsync(cancellationToken);
                    if (dbIdObj != null && dbIdObj != DBNull.Value)
                    {
                        return ("PROVISIONED", $"Dedicated trial database '{targetDbName}' already exists and is ready.", targetDbName);
                    }
                }

                // 2. Read logical file names from .bak via RESTORE FILELISTONLY
                string? logicalData = null;
                string? logicalLog = null;
                using (var flCmd = new SqlCommand("RESTORE FILELISTONLY FROM DISK = @BakPath;", srvConn))
                {
                    flCmd.CommandTimeout = 120;
                    flCmd.Parameters.AddWithValue("@BakPath", bakPath.Trim());
                    using var rdr = await flCmd.ExecuteReaderAsync(cancellationToken);
                    while (await rdr.ReadAsync(cancellationToken))
                    {
                        string type = rdr["Type"]?.ToString()?.Trim().ToUpperInvariant() ?? "";
                        string logicalName = rdr["LogicalName"]?.ToString()?.Trim() ?? "";
                        if (type == "D" && logicalData == null) logicalData = logicalName;
                        else if (type == "L" && logicalLog == null) logicalLog = logicalName;
                    }
                }

                if (string.IsNullOrWhiteSpace(logicalData) || string.IsNullOrWhiteSpace(logicalLog))
                {
                    return ("FAILED", $"Could not read logical Data/Log file names from backup '{bakPath}'.", null);
                }

                string dataDir = (_configuration["TrialProvisioning:DataFileDirectory"] ?? @"C:\SQLData\Trial\").TrimEnd('\\') + @"\";
                string logDir = (_configuration["TrialProvisioning:LogFileDirectory"] ?? dataDir).TrimEnd('\\') + @"\";
                string mdfPath = $"{dataDir}{targetDbName}.mdf";
                string ldfPath = $"{logDir}{targetDbName}_log.ldf";

                // 3. Restore dedicated database for this client
                string restoreSql = $@"
                    RESTORE DATABASE [{targetDbName}]
                    FROM DISK = @BakPath
                    WITH MOVE @LogicalData TO @MdfPath,
                         MOVE @LogicalLog TO @LdfPath,
                         REPLACE,
                         RECOVERY;";

                using (var resCmd = new SqlCommand(restoreSql, srvConn))
                {
                    resCmd.CommandTimeout = 300;
                    resCmd.Parameters.AddWithValue("@BakPath", bakPath.Trim());
                    resCmd.Parameters.AddWithValue("@LogicalData", logicalData);
                    resCmd.Parameters.AddWithValue("@LogicalLog", logicalLog);
                    resCmd.Parameters.AddWithValue("@MdfPath", mdfPath);
                    resCmd.Parameters.AddWithValue("@LdfPath", ldfPath);
                    await resCmd.ExecuteNonQueryAsync(cancellationToken);
                }

                // Ensure the configured SQL login is mapped (fixes orphaned user after .bak restore)
                if (!string.IsNullOrWhiteSpace(masterBuilder.UserID))
                {
                    string safeLogin = masterBuilder.UserID.Trim().Replace("]", "]]");
                    string fixUserSql = $@"
                        USE [{targetDbName}];
                        IF USER_ID(@LoginName) IS NULL
                            CREATE USER [{safeLogin}] FOR LOGIN [{safeLogin}];
                        ELSE
                            ALTER USER [{safeLogin}] WITH LOGIN = [{safeLogin}];
                        ALTER ROLE [db_owner] ADD MEMBER [{safeLogin}];";
                    using var uCmd = new SqlCommand(fixUserSql, srvConn);
                    uCmd.Parameters.AddWithValue("@LoginName", masterBuilder.UserID.Trim());
                    await uCmd.ExecuteNonQueryAsync(cancellationToken);
                }

                _logger.LogInformation("Provisioned dedicated trial DB '{DbName}' from '{BakPath}'", targetDbName, bakPath);
                return ("PROVISIONED", $"Dedicated trial database '{targetDbName}' restored from template.", targetDbName);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to restore trial database '{DbName}' from '{BakPath}'", targetDbName, bakPath);
                return ("FAILED", $"Failed to provision trial DB '{targetDbName}': {ex.Message}", null);
            }
        }

        private async Task<(string Status, string Message)> VerifyDummyDatabaseAvailabilityAsync(
            string? databaseKey,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(databaseKey))
            {
                return ("UNAVAILABLE", "No TrialDatabaseKey configured.");
            }

            string? connStr = _configuration[$"TrialDatabases:{databaseKey}"];
            if (string.IsNullOrWhiteSpace(connStr))
            {
                return ("NOT_PROVISIONED", $"Logical key '{databaseKey}' mapped; server-side connection string TrialDatabases:{databaseKey} is not yet configured.");
            }

            // Never allow TrialDatabases to point to the primary CRM database by mistake
            string? crmConnStr = _configuration.GetConnectionString("DefaultConnection");
            if (!string.IsNullOrWhiteSpace(crmConnStr) &&
                string.Equals(connStr.Trim(), crmConnStr.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return ("UNAVAILABLE", "Security block: Trial database cannot point to the primary CRM database.");
            }

            try
            {
                var builder = new SqlConnectionStringBuilder(connStr) { ConnectTimeout = 3 };
                using var dummyConn = new SqlConnection(builder.ConnectionString);
                await dummyConn.OpenAsync(cancellationToken);
                using var ping = new SqlCommand("SELECT 1;", dummyConn);
                await ping.ExecuteScalarAsync(cancellationToken);
                return ("PROVISIONED", $"Dummy environment '{databaseKey}' verified and active.");
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Dummy database '{DatabaseKey}' unreachable during verification.", databaseKey);
                return ("UNAVAILABLE", $"Dummy environment '{databaseKey}' is currently unreachable.");
            }
        }

        private static async Task UpdateProvisioningResultAsync(
            SqlConnection conn,
            int trialId,
            string status,
            string message,
            CancellationToken cancellationToken)
        {
            const string sql = @"
                UPDATE dbo.Client_Trial_Details
                SET Provisioning_Status  = @Status,
                    Provisioning_Message = @Message,
                    Modified_Date        = GETDATE()
                WHERE Trial_Id = @TrialId;";
            using var cmd = new SqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@TrialId", trialId);
            cmd.Parameters.AddWithValue("@Status", status);
            cmd.Parameters.AddWithValue("@Message", message);
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        private static async Task ExpireOverdueTrialsAsync(SqlConnection conn, CancellationToken cancellationToken)
        {
            const string sql = @"
                UPDATE dbo.Client_Trial_Details
                SET Trial_Status  = 'EXPIRED',
                    Expired_Date  = GETDATE(),
                    Modified_Date = GETDATE()
                WHERE Trial_Status = 'ACTIVE'
                  AND Trial_End_Date IS NOT NULL
                  AND Trial_End_Date < GETDATE();";
            using var cmd = new SqlCommand(sql, conn);
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        private static async Task InsertAuditLogAsync(
            SqlConnection conn,
            SqlTransaction tx,
            int clientId,
            string sectionName,
            string tableName,
            int recordId,
            string fieldName,
            string? prevVal,
            string? nextVal,
            string? reason,
            int actorUserId,
            CancellationToken cancellationToken)
        {
            const string sql = @"
                INSERT INTO dbo.Client_Audit_Log (
                    Client_Id, Section_Name, Table_Name, Record_Id,
                    Field_Name, Previous_Value, Updated_Value, Change_Reason,
                    Changed_By, Changed_Date
                )
                VALUES (
                    @ClientId, @SectionName, @TableName, @RecordId,
                    @FieldName, @PreviousValue, @UpdatedValue, @ChangeReason,
                    @ChangedBy, GETDATE()
                );";

            try
            {
                using var cmd = new SqlCommand(sql, conn, tx);
                cmd.Parameters.AddWithValue("@ClientId", clientId);
                cmd.Parameters.AddWithValue("@SectionName", sectionName);
                cmd.Parameters.AddWithValue("@TableName", tableName);
                cmd.Parameters.AddWithValue("@RecordId", recordId);
                cmd.Parameters.AddWithValue("@FieldName", fieldName);
                cmd.Parameters.AddWithValue("@PreviousValue", (object?)prevVal ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@UpdatedValue", (object?)nextVal ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@ChangeReason", (object?)reason ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@ChangedBy", actorUserId);
                await cmd.ExecuteNonQueryAsync(cancellationToken);
            }
            catch
            {
                // Ignore if Client_Audit_Log is not yet deployed in older environments
            }
        }

        private static void BindFilterParams(SqlCommand cmd, TrialManagementFilterDto filter)
        {
            cmd.Parameters.AddWithValue("@Q", string.IsNullOrWhiteSpace(filter.SearchQuery) ? DBNull.Value : filter.SearchQuery.Trim());
            cmd.Parameters.AddWithValue("@TrialStatus", string.IsNullOrWhiteSpace(filter.TrialStatus) ? DBNull.Value : filter.TrialStatus.Trim().ToUpperInvariant());
            cmd.Parameters.AddWithValue("@ApprovalStatus", string.IsNullOrWhiteSpace(filter.ApprovalStatus) ? DBNull.Value : filter.ApprovalStatus.Trim().ToUpperInvariant());
            cmd.Parameters.AddWithValue("@ProductId", filter.ProductId.HasValue && filter.ProductId.Value > 0 ? filter.ProductId.Value : DBNull.Value);
        }

        private static TrialManagementRowDto MapRow(SqlDataReader rdr)
        {
            string status = rdr["Trial_Status"]?.ToString() ?? string.Empty;
            DateTime? endDate = rdr["Trial_End_Date"] as DateTime?;
            return new TrialManagementRowDto
            {
                TrialId = Convert.ToInt32(rdr["Trial_Id"]),
                TrialCode = rdr["Trial_Code"]?.ToString() ?? string.Empty,
                ClientId = Convert.ToInt32(rdr["Client_Id"]),
                CustomerCode = rdr["Customer_Code"]?.ToString() ?? string.Empty,
                ClientName = rdr["Client_Name"]?.ToString() ?? string.Empty,
                CustomerStatus = rdr["Customer_Status"]?.ToString() ?? "Trial",
                ProductId = Convert.ToInt32(rdr["Product_Id"]),
                ProductCode = rdr["Product_Code"]?.ToString() ?? string.Empty,
                ProductName = rdr["Product_Name"]?.ToString() ?? string.Empty,
                SubscriptionId = rdr["Subscription_Id"] == DBNull.Value ? null : Convert.ToInt32(rdr["Subscription_Id"]),
                RequestedEdition = rdr["Requested_Edition"] as string,
                RequestedModules = rdr["Requested_Modules"] as string,
                ExpectedUsers = rdr["Expected_Users"] == DBNull.Value ? 10 : Convert.ToInt32(rdr["Expected_Users"]),
                ExpectedBranches = rdr["Expected_Branches"] == DBNull.Value ? 1 : Convert.ToInt32(rdr["Expected_Branches"]),
                ExpectedEmployees = rdr["Expected_Employees"] == DBNull.Value ? null : Convert.ToInt32(rdr["Expected_Employees"]),
                TrialStartDate = rdr["Trial_Start_Date"] as DateTime?,
                TrialEndDate = endDate,
                DaysRemaining = ComputeDaysRemaining(endDate, status),
                TrialStatus = status,
                ApprovalStatus = rdr["Approval_Status"]?.ToString() ?? string.Empty,
                TrialDatabaseKey = rdr["Trial_Database_Key"] as string,
                TrialDatabaseName = rdr["Trial_Database_Name"] as string,
                ProvisioningStatus = rdr["Provisioning_Status"]?.ToString() ?? string.Empty,
                ProvisioningMessage = rdr["Provisioning_Message"] as string,
                CreatedDate = Convert.ToDateTime(rdr["Created_Date"])
            };
        }
    }
}
