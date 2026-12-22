namespace PROWESS_CRM.Models
{
    public class CustomerPickerDto
    {
        public int ClientId { get; set; }
        public string CustomerCode { get; set; } = string.Empty;
        public string ClientName { get; set; } = string.Empty;
        public string CustomerStatus { get; set; } = "Active";
        public string? PrimaryContactName { get; set; }
        public string? PrimaryContactPhone { get; set; }
    }

    public class CustomerSubscriptionRowDto
    {
        public int ProductId { get; set; }
        public string ProductIdentifier { get; set; } = string.Empty;
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string ThemeColor { get; set; } = "#2563eb";
        public bool IsSubscribed { get; set; }
        public int? SubscriptionId { get; set; }
        public string? SubscriptionCode { get; set; }
        public string? SubscriptionMode { get; set; }
        public DateTime? StartDate { get; set; }
        public DateTime? EndDate { get; set; }
        public string SubscriptionStatus { get; set; } = "Not Subscribed";
        public int LicencesUsed { get; set; }
        public int LicenceCount { get; set; }
        public string? EnvReference { get; set; }
        public DateTime? ActivatedDate { get; set; }
        public DateTime? UpdatedDate { get; set; }
    }

    public class CustomerSubscriptionsOverviewDto
    {
        public CustomerPickerDto Customer { get; set; } = new();
        public int LiveCount { get; set; }
        public int PendingCount { get; set; }
        public int ExpiredOrSuspendedCount { get; set; }
        public int NotSubscribedCount { get; set; }
        public List<CustomerSubscriptionRowDto> Rows { get; set; } = new();
    }

    public class SaveCustomerSubscriptionRequest
    {
        public int ClientId { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string? SubscriptionMode { get; set; }
        public string SubscriptionStatus { get; set; } = "Pending Activation";
        public DateTime StartDate { get; set; }
        public DateTime EndDate { get; set; }
        public int LicenceCount { get; set; } = 10;
        public string? Reason { get; set; }
    }

    public class UpdateSubscriptionStatusRequest
    {
        public string SubscriptionStatus { get; set; } = string.Empty;
        public string? Reason { get; set; }
    }

    public class ExtendSubscriptionRequest
    {
        public DateTime NewEndDate { get; set; }
    }

    public class RenewSubscriptionRequest
    {
        public DateTime? NewEndDate { get; set; }
    }

    public class SubscriptionAuditItemDto
    {
        public long AuditId { get; set; }
        public string Action { get; set; } = string.Empty;
        public string? BeforeJson { get; set; }
        public string? AfterJson { get; set; }
        public string? PerformedByName { get; set; }
        public DateTime PerformedAt { get; set; }
    }

    public class MatrixProductHeaderDto
    {
        public int ProductId { get; set; }
        public string ProductIdentifier { get; set; } = string.Empty;
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string ThemeColor { get; set; } = "#2563eb";
    }

    public class CustomerMatrixCellDto
    {
        public string ProductCode { get; set; } = string.Empty;
        public string ProductIdentifier { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string ThemeColor { get; set; } = "#2563eb";
        public bool IsSubscribed { get; set; }
        public int? SubscriptionId { get; set; }
        public string? SubscriptionCode { get; set; }
        public string? SubscriptionMode { get; set; }
        public string SubscriptionStatus { get; set; } = "Not Subscribed";
        public DateTime? StartDate { get; set; }
        public DateTime? EndDate { get; set; }
        public string PublishStatus { get; set; } = "Not required"; // Configured | Missing or outdated | Not required
        public int LicencesUsed { get; set; }
        public int LicenceCount { get; set; }
        public string? EnvReference { get; set; }
        public string? DeploymentType { get; set; }
        public DateTime? ActivatedDate { get; set; }
        public DateTime? LastUpdated { get; set; }
    }

    public class CustomerMatrixRowDto
    {
        public int ClientId { get; set; }
        public string CustomerCode { get; set; } = string.Empty;
        public string ClientName { get; set; } = string.Empty;
        public string CustomerStatus { get; set; } = "Active";
        public List<CustomerMatrixCellDto> Cells { get; set; } = new();
    }

    public class CustomerProductMatrixDto
    {
        public List<MatrixProductHeaderDto> Products { get; set; } = new();
        public List<CustomerMatrixRowDto> Customers { get; set; } = new();
    }
}
