using System.ComponentModel.DataAnnotations;

namespace PROWESS_CRM.Models
{
    // =========================================================================
    // Public Trial Registration DTOs
    // =========================================================================

    public class TrialProductOptionDto
    {
        public int ProductId { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string? Description { get; set; }
        public string IconName { get; set; } = "MdLayers";
        public string ThemeColor { get; set; } = "#2563eb";
        public bool HasActiveTrialDatabase { get; set; }
        public List<string> AvailableEditions { get; set; } = new() { "Standard", "Professional", "Enterprise" };
        public List<string> AvailableModules { get; set; } = new();
    }

    public class PublicTrialProductSelectionDto
    {
        [Required]
        public int ProductId { get; set; }

        [StringLength(50)]
        public string Edition { get; set; } = "Professional";

        public List<string> RequestedModules { get; set; } = new();

        [Range(1, 100000)]
        public int ExpectedUsers { get; set; } = 10;

        [Range(1, 10000)]
        public int ExpectedBranches { get; set; } = 1;

        [Range(1, 500000)]
        public int? ExpectedEmployees { get; set; }
    }

    public class PublicTrialRegistrationRequestDto
    {
        // A. Basic Information
        [Required(ErrorMessage = "Legal Company Name is required.")]
        [StringLength(200)]
        public string ClientName { get; set; } = string.Empty;

        [StringLength(200)]
        public string? DisplayName { get; set; }

        [Required(ErrorMessage = "Customer Type is required.")]
        [StringLength(50)]
        public string CustomerType { get; set; } = "Private Limited";

        [Required(ErrorMessage = "Industry is required.")]
        [StringLength(100)]
        public string IndustryCategory { get; set; } = string.Empty;

        [StringLength(200)]
        public string? Website { get; set; }

        public int? RelationshipManagerId { get; set; }

        // B. Statutory Information
        [Required(ErrorMessage = "PAN Number is required.")]
        [RegularExpression(@"^[A-Z]{5}[0-9]{4}[A-Z]$", ErrorMessage = "Invalid PAN format (e.g. AABCA4821K).")]
        public string PanNo { get; set; } = string.Empty;

        [RegularExpression(@"^[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z][1-9A-Z]Z[0-9A-Z]$", ErrorMessage = "Invalid GSTIN format.")]
        public string? GstinPrimary { get; set; }

        [StringLength(21)]
        public string? CinOrLlpinNo { get; set; }

        [Required(ErrorMessage = "Registered Address is required.")]
        [StringLength(500)]
        public string ClientAddress { get; set; } = string.Empty;

        [Required(ErrorMessage = "State is required.")]
        [StringLength(100)]
        public string State { get; set; } = string.Empty;

        [Required(ErrorMessage = "City is required.")]
        [StringLength(100)]
        public string City { get; set; } = string.Empty;

        [Required(ErrorMessage = "PIN Code is required.")]
        [RegularExpression(@"^[1-9][0-9]{5}$", ErrorMessage = "PIN Code must be a valid 6-digit Indian postal code.")]
        public string PinCode { get; set; } = string.Empty;

        [StringLength(500)]
        public string? BillingAddress { get; set; }

        // C. Contact Information
        [Required(ErrorMessage = "Contact Person Name is required.")]
        [StringLength(150)]
        public string ContactName { get; set; } = string.Empty;

        [StringLength(100)]
        public string? Designation { get; set; }

        [Required(ErrorMessage = "Business Email is required.")]
        [EmailAddress(ErrorMessage = "Invalid email format.")]
        [StringLength(150)]
        public string Email { get; set; } = string.Empty;

        [Required(ErrorMessage = "Mobile Number is required.")]
        [RegularExpression(@"^[0-9+\-\s]{10,15}$", ErrorMessage = "Mobile Number must be 10 to 15 digits.")]
        public string MobileNo { get; set; } = string.Empty;

        [StringLength(15)]
        public string? AlternateMobileNo { get; set; }

        // D. Product Selection
        [Required(ErrorMessage = "Please select at least one product for trial.")]
        [MinLength(1, ErrorMessage = "Please select at least one product for trial.")]
        public List<PublicTrialProductSelectionDto> SelectedProducts { get; set; } = new();

        // E. Terms & Security
        public bool TermsAccepted { get; set; }
        public bool PrivacyAccepted { get; set; }
        public bool AccuracyConfirmed { get; set; }

        [StringLength(100)]
        public string? IdempotencyKey { get; set; }

        // Bot-protection challenge (math/honeypot)
        public string? Honeypot { get; set; }
        public int? CaptchaLeft { get; set; }
        public int? CaptchaRight { get; set; }
        public int? CaptchaAnswer { get; set; }

        [StringLength(100)]
        public string? EmailVerificationToken { get; set; }

        [StringLength(100)]
        public string? MobileVerificationToken { get; set; }
    }

    public class SendTrialOtpRequestDto
    {
        [Required]
        [RegularExpression(@"^(EMAIL|MOBILE)$", ErrorMessage = "TargetType must be EMAIL or MOBILE.")]
        public string TargetType { get; set; } = string.Empty;

        [Required]
        [StringLength(150)]
        public string TargetValue { get; set; } = string.Empty;
    }

    public class SendTrialOtpResponseDto
    {
        public string TargetType { get; set; } = string.Empty;
        public string TargetValue { get; set; } = string.Empty;
        public int ExpiresInSeconds { get; set; }
        public string DeliveryMode { get; set; } = string.Empty;
        public string? DevOtpPreview { get; set; }
        public string Message { get; set; } = string.Empty;
    }

    public class VerifyTrialOtpRequestDto
    {
        [Required]
        [RegularExpression(@"^(EMAIL|MOBILE)$", ErrorMessage = "TargetType must be EMAIL or MOBILE.")]
        public string TargetType { get; set; } = string.Empty;

        [Required]
        [StringLength(150)]
        public string TargetValue { get; set; } = string.Empty;

        [Required]
        [StringLength(10)]
        public string Otp { get; set; } = string.Empty;
    }

    public class VerifyTrialOtpResponseDto
    {
        public bool Verified { get; set; }
        public string VerificationToken { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
    }

    public class GstinVerificationResponseDto
    {
        public bool IsValid { get; set; }
        public string Gstin { get; set; } = string.Empty;
        public string? LegalName { get; set; }
        public string? TradeName { get; set; }
        public string? TaxpayerStatus { get; set; }
        public string? Address { get; set; }
        public string? State { get; set; }
        public string? City { get; set; }
        public string? PinCode { get; set; }
        public string? PanNo { get; set; }
        public string Message { get; set; } = string.Empty;
    }

    public class PublicTrialItemResultDto
    {
        public int TrialId { get; set; }
        public string TrialCode { get; set; } = string.Empty;
        public int ProductId { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string Edition { get; set; } = string.Empty;
        public string TrialStatus { get; set; } = "PENDING";
        public string ApprovalStatus { get; set; } = "PENDING";
        public DateTime? TrialStartDate { get; set; }
        public DateTime? TrialEndDate { get; set; }
        public string ProvisioningStatus { get; set; } = "NOT_PROVISIONED";
        public string? ProvisioningMessage { get; set; }
    }

    public class PublicTrialRegistrationResponseDto
    {
        public string ApplicationReference { get; set; } = string.Empty;
        public int ClientId { get; set; }
        public string CustomerCode { get; set; } = string.Empty;
        public string ClientName { get; set; } = string.Empty;
        public string CustomerStatus { get; set; } = "Trial";
        public List<PublicTrialItemResultDto> Trials { get; set; } = new();
        public List<string> NextSteps { get; set; } = new();
    }

    public class PublicTrialStatusDto
    {
        public string TrialCode { get; set; } = string.Empty;
        public string CustomerCode { get; set; } = string.Empty;
        public string ClientName { get; set; } = string.Empty;
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string TrialStatus { get; set; } = string.Empty;
        public string ApprovalStatus { get; set; } = string.Empty;
        public DateTime? TrialStartDate { get; set; }
        public DateTime? TrialEndDate { get; set; }
        public int DaysRemaining { get; set; }
        public string ProvisioningStatus { get; set; } = string.Empty;
    }

    // =========================================================================
    // Internal CRM Trial Management DTOs
    // =========================================================================

    public class TrialManagementFilterDto
    {
        public string? SearchQuery { get; set; }
        public string? TrialStatus { get; set; }
        public string? ApprovalStatus { get; set; }
        public int? ProductId { get; set; }
        public string? SortBy { get; set; } = "CreatedDate";
        public string? SortDir { get; set; } = "DESC";
        public int Page { get; set; } = 1;
        public int PageSize { get; set; } = 20;
    }

    public class TrialManagementRowDto
    {
        public int TrialId { get; set; }
        public string TrialCode { get; set; } = string.Empty;
        public int ClientId { get; set; }
        public string CustomerCode { get; set; } = string.Empty;
        public string ClientName { get; set; } = string.Empty;
        public string CustomerStatus { get; set; } = string.Empty;
        public int ProductId { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public int? SubscriptionId { get; set; }
        public string? RequestedEdition { get; set; }
        public string? RequestedModules { get; set; }
        public int ExpectedUsers { get; set; }
        public int ExpectedBranches { get; set; }
        public int? ExpectedEmployees { get; set; }
        public DateTime? TrialStartDate { get; set; }
        public DateTime? TrialEndDate { get; set; }
        public int DaysRemaining { get; set; }
        public string TrialStatus { get; set; } = string.Empty;
        public string ApprovalStatus { get; set; } = string.Empty;
        public string? TrialDatabaseKey { get; set; }
        public string? TrialDatabaseName { get; set; }
        public string ProvisioningStatus { get; set; } = string.Empty;
        public string? ProvisioningMessage { get; set; }
        public DateTime CreatedDate { get; set; }
    }

    public class TrialManagementPagedResultDto
    {
        public List<TrialManagementRowDto> Items { get; set; } = new();
        public int TotalCount { get; set; }
        public int Page { get; set; }
        public int PageSize { get; set; }
    }

    public class TrialDetailDto : TrialManagementRowDto
    {
        public string? PrimaryContactName { get; set; }
        public string? PrimaryContactEmail { get; set; }
        public string? PrimaryContactMobile { get; set; }
        public string? PanNo { get; set; }
        public string? GstinPrimary { get; set; }
        public string? City { get; set; }
        public string? State { get; set; }
        public int? ApprovedBy { get; set; }
        public DateTime? ApprovedDate { get; set; }
        public string? RejectionReason { get; set; }
        public DateTime? ActivatedDate { get; set; }
        public DateTime? ExpiredDate { get; set; }
        public List<TrialManagementRowDto> SiblingProductTrials { get; set; } = new();
    }

    public class TrialActionRequestDto
    {
        [Required]
        public int TrialId { get; set; }
        public int ActorUserId { get; set; } = 1;
        [StringLength(500)]
        public string? Remarks { get; set; }
        public int? DurationDays { get; set; }
    }

    public class ConvertTrialToPaidRequestDto
    {
        [Required]
        public int ClientId { get; set; }

        [Required]
        [MinLength(1, ErrorMessage = "Select at least one trial product to convert.")]
        public List<int> TrialIds { get; set; } = new();

        public int ActorUserId { get; set; } = 1;

        [StringLength(50)]
        public string? Edition { get; set; }

        [StringLength(30)]
        public string? SubscriptionType { get; set; } = "Annual";

        public int? LicensedUsers { get; set; }
        public DateTime? ContractStartDate { get; set; }
        public DateTime? ContractEndDate { get; set; }

        [StringLength(20)]
        public string? PaymentTerms { get; set; }

        [StringLength(150)]
        public string? BillingContactPerson { get; set; }

        [StringLength(150)]
        public string? BillingEmail { get; set; }

        [StringLength(500)]
        public string? Remarks { get; set; }
    }

    public class ConvertTrialToPaidResponseDto
    {
        public int ClientId { get; set; }
        public string CustomerCode { get; set; } = string.Empty;
        public string ClientName { get; set; } = string.Empty;
        public string CustomerStatus { get; set; } = "Active";
        public List<int> ConvertedTrialIds { get; set; } = new();
        public int RemainingActiveOrPendingTrials { get; set; }
        public string Message { get; set; } = string.Empty;
    }

    public class ProductDatabaseConfigDto
    {
        public int ConfigId { get; set; }
        public int ProductId { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string DatabaseKey { get; set; } = string.Empty;
        public string EnvironmentType { get; set; } = "TRIAL";
        public bool IsActive { get; set; }
        public bool IsServerConnectionConfigured { get; set; }
        public DateTime CreatedDate { get; set; }
        public DateTime? ModifiedDate { get; set; }
    }

    public class UpdateProductDatabaseConfigDto
    {
        [Required]
        public int ProductId { get; set; }

        [Required]
        [StringLength(100)]
        [RegularExpression(@"^[A-Z0-9_]+$", ErrorMessage = "DatabaseKey must contain only uppercase letters, numbers, and underscores.")]
        public string DatabaseKey { get; set; } = string.Empty;

        [StringLength(30)]
        public string EnvironmentType { get; set; } = "TRIAL";

        public bool IsActive { get; set; } = true;
    }
}
