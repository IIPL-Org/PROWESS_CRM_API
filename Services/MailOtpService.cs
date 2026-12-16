using System.Net;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using PROWESS_CRM.Data;
using PROWESS_CRM.Models;

namespace PROWESS_CRM.Services
{
    public interface IMailOtpService
    {
        Task<IEnumerable<EmailSmtpConfigDto>> GetAllSmtpConfigsAsync(CancellationToken cancellationToken = default);
        Task<EmailSmtpConfigDto?> SaveSmtpConfigAsync(SaveEmailSmtpConfigDto dto, CancellationToken cancellationToken = default);
        Task<bool> ToggleSmtpConfigStatusAsync(ToggleSmtpConfigStatusDto dto, CancellationToken cancellationToken = default);

        Task<SendEmailResponseDto> SendEmailAsync(SendEmailRequestDto dto, CancellationToken cancellationToken = default);
        Task<SendOtpResponseDto> SendOtpAsync(SendOtpRequestDto dto, CancellationToken cancellationToken = default);
        Task<VerifyOtpResponseDto> VerifyOtpAsync(VerifyOtpRequestDto dto, CancellationToken cancellationToken = default);
    }

    public class MailOtpService : IMailOtpService
    {
        private readonly IMailOtpRepository _repository;
        private readonly IConfiguration _configuration;
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly ILogger<MailOtpService> _logger;

        public MailOtpService(
            IMailOtpRepository repository,
            IConfiguration configuration,
            IHttpClientFactory httpClientFactory,
            ILogger<MailOtpService> logger)
        {
            _repository = repository;
            _configuration = configuration;
            _httpClientFactory = httpClientFactory;
            _logger = logger;
        }

        public async Task<IEnumerable<EmailSmtpConfigDto>> GetAllSmtpConfigsAsync(CancellationToken cancellationToken = default)
        {
            return await _repository.GetAllSmtpConfigsAsync(cancellationToken);
        }

        public async Task<EmailSmtpConfigDto?> SaveSmtpConfigAsync(SaveEmailSmtpConfigDto dto, CancellationToken cancellationToken = default)
        {
            int id = await _repository.SaveSmtpConfigAsync(dto, cancellationToken);
            return await _repository.GetSmtpConfigByIdAsync(id, cancellationToken);
        }

        public async Task<bool> ToggleSmtpConfigStatusAsync(ToggleSmtpConfigStatusDto dto, CancellationToken cancellationToken = default)
        {
            return await _repository.ToggleSmtpConfigStatusAsync(dto.SmtpConfigId, dto.IsActive, dto.ActorUserId, cancellationToken);
        }

        public async Task<SendEmailResponseDto> SendEmailAsync(SendEmailRequestDto dto, CancellationToken cancellationToken = default)
        {
            string purposeCode = string.IsNullOrWhiteSpace(dto.PurposeCode) ? "GENERAL" : dto.PurposeCode.Trim().ToUpperInvariant();
            string? productCode = string.IsNullOrWhiteSpace(dto.ProductCode) ? null : dto.ProductCode.Trim().ToUpperInvariant();

            ResolvedSmtpCredential? cred = await ResolveCredentialAsync(purposeCode, productCode, cancellationToken);
            if (cred == null || string.IsNullOrWhiteSpace(cred.SmtpHost) || string.IsNullOrWhiteSpace(cred.FromEmail))
            {
                _logger.LogInformation("No active SMTP credential found for Purpose={Purpose}, Product={Product}. Email to {To} skipped (DEV_PREVIEW).",
                    purposeCode, productCode ?? "*", dto.ToEmail);

                return new SendEmailResponseDto
                {
                    Sent = false,
                    DeliveryMode = "DEV_PREVIEW",
                    CredentialSource = "NONE",
                    UsedPurposeCode = purposeCode,
                    Message = "No active SMTP credential configured; email logged in preview mode."
                };
            }

            MailAddress fromAddr = string.IsNullOrWhiteSpace(cred.FromName)
                ? new MailAddress(cred.FromEmail)
                : new MailAddress(cred.FromEmail, cred.FromName);

            using var mail = new MailMessage
            {
                From = fromAddr,
                Subject = dto.Subject,
                Body = dto.Body,
                IsBodyHtml = dto.IsHtml
            };
            mail.To.Add(dto.ToEmail.Trim());

            using var client = new SmtpClient(cred.SmtpHost, cred.SmtpPort)
            {
                EnableSsl = cred.EnableSsl,
                Credentials = string.IsNullOrWhiteSpace(cred.SmtpUsername)
                    ? CredentialCache.DefaultNetworkCredentials
                    : new NetworkCredential(cred.SmtpUsername, cred.SmtpPassword ?? string.Empty)
            };

            await client.SendMailAsync(mail, cancellationToken);

            return new SendEmailResponseDto
            {
                Sent = true,
                DeliveryMode = "SMTP",
                CredentialSource = cred.Source,
                UsedPurposeCode = cred.PurposeCode,
                Message = $"Email sent to {dto.ToEmail.Trim()}."
            };
        }

        public async Task<SendOtpResponseDto> SendOtpAsync(SendOtpRequestDto dto, CancellationToken cancellationToken = default)
        {
            string type = dto.TargetType.Trim().ToUpperInvariant();
            string target = NormalizeTarget(type, dto.TargetValue);
            string purpose = string.IsNullOrWhiteSpace(dto.PurposeCode) ? "GENERAL" : dto.PurposeCode.Trim().ToUpperInvariant();
            string? product = string.IsNullOrWhiteSpace(dto.ProductCode) ? null : dto.ProductCode.Trim().ToUpperInvariant();

            if (type == "EMAIL" && !Regex.IsMatch(target, @"^[^\s@]+@[^\s@]+\.[^\s@]+$"))
            {
                throw new InvalidOperationException("Please enter a valid email address.");
            }
            if (type == "MOBILE" && target.Count(char.IsDigit) < 10)
            {
                throw new InvalidOperationException("Please enter a valid 10-digit mobile number.");
            }

            string otp = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
            string otpHash = HashOtp(otp);
            int expiryMinutes = int.TryParse(_configuration["TrialOtp:ExpiryMinutes"], out int m) && m > 0 ? m : 10;
            DateTime expiresAt = DateTime.Now.AddMinutes(expiryMinutes);

            await _repository.InsertOtpAsync(purpose, product, type, target, otpHash, expiresAt, cancellationToken);

            string deliveryMode = "DEV_PREVIEW";
            if (type == "EMAIL")
            {
                var emailResp = await SendEmailAsync(new SendEmailRequestDto
                {
                    ToEmail = target,
                    Subject = string.IsNullOrWhiteSpace(dto.Subject) ? "Prowess360 Verification OTP" : dto.Subject.Trim(),
                    Body = $"Your Prowess360 verification OTP is {otp}. It is valid for {expiryMinutes} minutes.",
                    IsHtml = false,
                    PurposeCode = purpose,
                    ProductCode = product
                }, cancellationToken);

                deliveryMode = emailResp.DeliveryMode;
            }
            else if (type == "MOBILE")
            {
                string? smsWebhook = _configuration["TrialOtp:SmsWebhookUrl"];
                if (!string.IsNullOrWhiteSpace(smsWebhook))
                {
                    var http = _httpClientFactory.CreateClient();
                    var body = new StringContent(
                        JsonSerializer.Serialize(new { mobile = target, otp, purposeCode = purpose, message = $"Your Prowess360 verification OTP is {otp}." }),
                        Encoding.UTF8, "application/json");
                    var resp = await http.PostAsync(smsWebhook, body, cancellationToken);
                    resp.EnsureSuccessStatusCode();
                    deliveryMode = "SMS_WEBHOOK";
                }
            }

            bool exposeDevOtp = bool.TryParse(_configuration["TrialOtp:ExposeDevOtp"], out bool exp) && exp;
            if (deliveryMode == "DEV_PREVIEW")
            {
                _logger.LogInformation("Common OTP generated for Purpose={Purpose}, {Type}={Target} (DEV_PREVIEW): {Otp}", purpose, type, target, otp);
            }

            return new SendOtpResponseDto
            {
                PurposeCode = purpose,
                ProductCode = product,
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

        public async Task<VerifyOtpResponseDto> VerifyOtpAsync(VerifyOtpRequestDto dto, CancellationToken cancellationToken = default)
        {
            string type = dto.TargetType.Trim().ToUpperInvariant();
            string target = NormalizeTarget(type, dto.TargetValue);
            string purpose = string.IsNullOrWhiteSpace(dto.PurposeCode) ? "GENERAL" : dto.PurposeCode.Trim().ToUpperInvariant();
            string providedHash = HashOtp((dto.Otp ?? string.Empty).Trim());

            CommonOtpRecord? record = await _repository.GetLatestOtpAsync(purpose, type, target, cancellationToken);
            if (record == null)
            {
                throw new InvalidOperationException("No OTP found. Please request a new OTP.");
            }
            if (record.IsVerified)
            {
                throw new InvalidOperationException("OTP already used. Please request a new OTP if needed.");
            }
            if (record.ExpiresAt < DateTime.Now)
            {
                throw new InvalidOperationException("OTP has expired. Please request a new OTP.");
            }
            if (record.AttemptCount >= 5)
            {
                throw new InvalidOperationException("Too many incorrect attempts. Please request a new OTP.");
            }

            if (!string.Equals(record.OtpHash, providedHash, StringComparison.OrdinalIgnoreCase))
            {
                await _repository.IncrementOtpAttemptAsync(record.OtpId, cancellationToken);
                throw new InvalidOperationException("Invalid OTP. Please check and try again.");
            }

            string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
            await _repository.MarkOtpVerifiedAsync(record.OtpId, token, cancellationToken);

            return new VerifyOtpResponseDto
            {
                Verified = true,
                VerificationToken = token,
                Message = $"{type} verified successfully."
            };
        }

        private async Task<ResolvedSmtpCredential?> ResolveCredentialAsync(
            string purposeCode,
            string? productCode,
            CancellationToken cancellationToken)
        {
            // Resolve active SMTP credential strictly from dbo.Email_Smtp_Config
            // Priority: (PurposeCode, ProductCode) -> (PurposeCode, NULL) -> IsDefault = 1
            ResolvedSmtpCredential? dbCred = await _repository.ResolveSmtpConfigAsync(purposeCode, productCode, cancellationToken);
            if (dbCred == null || string.IsNullOrWhiteSpace(dbCred.SmtpHost))
            {
                return null;
            }

            return dbCred;
        }

        private static string NormalizeTarget(string type, string value)
        {
            string trimmed = (value ?? string.Empty).Trim();
            return type == "EMAIL" ? trimmed.ToLowerInvariant() : trimmed;
        }

        private static string HashOtp(string otp)
        {
            byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes(otp));
            return Convert.ToHexString(bytes);
        }
    }
}
