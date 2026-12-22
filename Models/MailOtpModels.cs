using System.ComponentModel.DataAnnotations;

namespace PROWESS_CRM.Models
{
    public class EmailSmtpConfigDto
    {
        public int SmtpConfigId { get; set; }
        public string PurposeCode { get; set; } = string.Empty;
        public string? ProductCode { get; set; }
        public string? DisplayName { get; set; }
        public string SmtpHost { get; set; } = string.Empty;
        public int SmtpPort { get; set; } = 587;
        public bool EnableSsl { get; set; } = true;
        public string? SmtpUsername { get; set; }
        public bool HasPassword { get; set; }
        public string FromEmail { get; set; } = string.Empty;
        public string? FromName { get; set; }
        public bool IsDefault { get; set; }
        public char IsActive { get; set; } = 'Y';
        public DateTime CreatedDate { get; set; }
        public DateTime? ModifiedDate { get; set; }
    }

    public class SaveEmailSmtpConfigDto
    {
        public int? SmtpConfigId { get; set; }

        [Required(ErrorMessage = "PurposeCode is required.")]
        [StringLength(50)]
        public string PurposeCode { get; set; } = "GENERAL";

        [StringLength(20)]
        public string? ProductCode { get; set; }

        [StringLength(100)]
        public string? DisplayName { get; set; }

        [Required(ErrorMessage = "SmtpHost is required.")]
        [StringLength(200)]
        public string SmtpHost { get; set; } = string.Empty;

        [Range(1, 65535)]
        public int SmtpPort { get; set; } = 587;

        public bool EnableSsl { get; set; } = true;

        [StringLength(200)]
        public string? SmtpUsername { get; set; }

        [StringLength(500)]
        public string? SmtpPassword { get; set; }

        [Required(ErrorMessage = "FromEmail is required.")]
        [EmailAddress]
        [StringLength(200)]
        public string FromEmail { get; set; } = string.Empty;

        [StringLength(150)]
        public string? FromName { get; set; }

        public bool IsDefault { get; set; } = false;

        [RegularExpression("^[YNyn]$", ErrorMessage = "IsActive must be 'Y' or 'N'.")]
        public char IsActive { get; set; } = 'Y';

        public int ActorUserId { get; set; } = 1;
    }

    public class ToggleSmtpConfigStatusDto
    {
        [Required]
        public int SmtpConfigId { get; set; }

        [RegularExpression("^[YNyn]$", ErrorMessage = "IsActive must be 'Y' or 'N'.")]
        public char IsActive { get; set; } = 'Y';

        public int ActorUserId { get; set; } = 1;
    }

    public class ResolvedSmtpCredential
    {
        public int? SmtpConfigId { get; set; }
        public string PurposeCode { get; set; } = "GENERAL";
        public string? ProductCode { get; set; }
        public string SmtpHost { get; set; } = string.Empty;
        public int SmtpPort { get; set; } = 587;
        public bool EnableSsl { get; set; } = true;
        public string? SmtpUsername { get; set; }
        public string? SmtpPassword { get; set; }
        public string FromEmail { get; set; } = string.Empty;
        public string? FromName { get; set; }
        public string Source { get; set; } = "DB"; // DB or APPSETTINGS
    }

    public class SendEmailRequestDto
    {
        [Required(ErrorMessage = "ToEmail is required.")]
        [EmailAddress]
        public string ToEmail { get; set; } = string.Empty;

        [Required(ErrorMessage = "Subject is required.")]
        [StringLength(250)]
        public string Subject { get; set; } = string.Empty;

        [Required(ErrorMessage = "Body is required.")]
        public string Body { get; set; } = string.Empty;

        public bool IsHtml { get; set; } = false;
        public string PurposeCode { get; set; } = "GENERAL";
        public string? ProductCode { get; set; }
    }

    public class SendEmailResponseDto
    {
        public bool Sent { get; set; }
        public string DeliveryMode { get; set; } = "DEV_PREVIEW"; // SMTP or DEV_PREVIEW
        public string CredentialSource { get; set; } = "NONE";   // DB, APPSETTINGS, or NONE
        public string? UsedPurposeCode { get; set; }
        public string Message { get; set; } = string.Empty;
    }

    public class SendOtpRequestDto
    {
        [Required]
        [RegularExpression("^(EMAIL|MOBILE|email|mobile)$", ErrorMessage = "TargetType must be EMAIL or MOBILE.")]
        public string TargetType { get; set; } = "EMAIL";

        [Required]
        [StringLength(200)]
        public string TargetValue { get; set; } = string.Empty;

        [StringLength(50)]
        public string PurposeCode { get; set; } = "GENERAL";

        [StringLength(20)]
        public string? ProductCode { get; set; }

        [StringLength(200)]
        public string? Subject { get; set; }
    }

    public class SendOtpResponseDto
    {
        public string PurposeCode { get; set; } = "GENERAL";
        public string? ProductCode { get; set; }
        public string TargetType { get; set; } = string.Empty;
        public string TargetValue { get; set; } = string.Empty;
        public int ExpiresInSeconds { get; set; }
        public string DeliveryMode { get; set; } = "DEV_PREVIEW";
        public string? DevOtpPreview { get; set; }
        public string Message { get; set; } = string.Empty;
    }

    public class VerifyOtpRequestDto
    {
        [Required]
        [RegularExpression("^(EMAIL|MOBILE|email|mobile)$", ErrorMessage = "TargetType must be EMAIL or MOBILE.")]
        public string TargetType { get; set; } = "EMAIL";

        [Required]
        [StringLength(200)]
        public string TargetValue { get; set; } = string.Empty;

        [Required]
        [StringLength(10)]
        public string Otp { get; set; } = string.Empty;

        [StringLength(50)]
        public string PurposeCode { get; set; } = "GENERAL";
    }

    public class VerifyOtpResponseDto
    {
        public bool Verified { get; set; }
        public string? VerificationToken { get; set; }
        public string Message { get; set; } = string.Empty;
    }

    public class CommonOtpRecord
    {
        public int OtpId { get; set; }
        public string OtpHash { get; set; } = string.Empty;
        public int AttemptCount { get; set; }
        public DateTime ExpiresAt { get; set; }
        public bool IsVerified { get; set; }
    }
}
