namespace PROWESS_CRM.Models
{
    /// <summary>
    /// Represents a Product Suite within the company (e.g., HRMS, Payroll, ESPortal, CRM)
    /// </summary>
    public class ProductMaster
    {
        public int ProductId { get; set; }
        public string ProductCode { get; set; } = string.Empty; // 'CRM', 'HRMS', 'PAYROLL', 'ESPORTAL'
        public string ProductName { get; set; } = string.Empty;
        public string? Description { get; set; }
        public string? IconName { get; set; }
        public string ThemeColor { get; set; } = "#3b82f6";
        public int SortOrder { get; set; } = 0;
        public bool IsActive { get; set; } = true;
    }

    /// <summary>
    /// Lightweight DTO for product selection on login and topbar switcher
    /// </summary>
    public class ProductDto
    {
        public int ProductId { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string? Description { get; set; }
        public string? IconName { get; set; }
        public string ThemeColor { get; set; } = "#3b82f6";
    }

    public class ProductCustomerPreviewDto
    {
        public int ClientId { get; set; }
        public string CustomerCode { get; set; } = string.Empty;
        public string ClientName { get; set; } = string.Empty;
        public string SubscriptionStatus { get; set; } = string.Empty;
        public DateTime? EndDate { get; set; }
    }

    /// <summary>
    /// Full Product Master admin DTO for Products &amp; Subscriptions (Section 4).
    /// </summary>
    public class ProductAdminDto
    {
        public int ProductId { get; set; }
        public string ProductIdentifier { get; set; } = string.Empty; // Permanent ID (e.g., BST-001, ERP-001)
        public string ProductCode { get; set; } = string.Empty;       // Internal code (e.g., BST, ERP, ERP_CRM)
        public string ProductName { get; set; } = string.Empty;
        public string? Category { get; set; }
        public string? ProductType { get; set; }
        public bool IsStandalone { get; set; } = true;
        public bool IsSuiteApp { get; set; } = true;
        public string? AppIdentifier { get; set; }
        public string? AndroidPackage { get; set; }
        public string? IosBundle { get; set; }
        public string? CurrentVersion { get; set; }
        public string? WebPublishRef { get; set; }
        public string? MobilePublishRef { get; set; }
        public string? Description { get; set; }
        public string? IconName { get; set; }
        public string ThemeColor { get; set; } = "#2563eb";
        public int SortOrder { get; set; } = 0;
        public int SubscriptionCount { get; set; } = 0;
        public string Status { get; set; } = "Active"; // Active | Draft | Inactive | Planned
        public bool IsActive { get; set; } = true;
        public DateTime CreatedDate { get; set; }
        public DateTime? UpdatedDate { get; set; }
        public List<ProductCustomerPreviewDto> Customers { get; set; } = new();
    }

    public class CreateProductAdminRequest
    {
        public string ProductIdentifier { get; set; } = string.Empty;
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string? Category { get; set; }
        public string? ProductType { get; set; }
        public bool IsStandalone { get; set; } = true;
        public bool IsSuiteApp { get; set; } = true;
        public string? AppIdentifier { get; set; }
        public string? AndroidPackage { get; set; }
        public string? IosBundle { get; set; }
        public string? CurrentVersion { get; set; }
        public string? WebPublishRef { get; set; }
        public string? MobilePublishRef { get; set; }
        public string? Description { get; set; }
        public string? IconName { get; set; }
        public string? ThemeColor { get; set; }
        public int SortOrder { get; set; } = 0;
    }

    public class UpdateProductAdminRequest
    {
        // Note: ProductIdentifier is permanent and intentionally cannot be updated.
        public string ProductName { get; set; } = string.Empty;
        public string? Category { get; set; }
        public string? ProductType { get; set; }
        public bool IsStandalone { get; set; } = true;
        public bool IsSuiteApp { get; set; } = true;
        public string? AppIdentifier { get; set; }
        public string? AndroidPackage { get; set; }
        public string? IosBundle { get; set; }
        public string? CurrentVersion { get; set; }
        public string? WebPublishRef { get; set; }
        public string? MobilePublishRef { get; set; }
        public string? Description { get; set; }
        public string? IconName { get; set; }
        public string? ThemeColor { get; set; }
        public int SortOrder { get; set; } = 0;
    }

    public class ToggleProductStatusRequest
    {
        public bool IsActive { get; set; }
        public string? Status { get; set; }
        public string? Reason { get; set; }
    }
}

