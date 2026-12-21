namespace PROWESS_CRM.Models
{
    public class UmbrellaClientInfoDto
    {
        public int ClientId { get; set; }
        public string CustomerCode { get; set; } = string.Empty;
        public string ClientName { get; set; } = string.Empty;
        public string CustomerStatus { get; set; } = "Active";
        public bool IsActive { get; set; }
        public string? PrimaryContactName { get; set; }
        public string? PrimaryContactPhone { get; set; }
    }

    public class UmbrellaProductTechConfigDto
    {
        public string DeploymentType { get; set; } = "Cloud";
        public string? SqlVersion { get; set; }
        public string? PublishedAppUrl { get; set; }
        public string? ApiUrl { get; set; }
        public string IsTechActive { get; set; } = "Y";
        public string? TechnicalRemarks { get; set; }

        // Populated only on S2S-authenticated server-to-server calls (never on mobile app-config)
        public string? ServerHost { get; set; }
        public int? Port { get; set; }
        public string? DatabaseName { get; set; }
        public string? ConnectionString { get; set; }
    }

    public class UmbrellaProductItemDto
    {
        public int ProductId { get; set; }
        public string ProductIdentifier { get; set; } = string.Empty;
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string? Category { get; set; }
        public string? ProductType { get; set; }
        public bool IsStandalone { get; set; }
        public bool IsSuiteApp { get; set; }
        public string? AppIdentifier { get; set; }
        public string? CurrentVersion { get; set; }

        public bool IsSubscribed { get; set; }
        public int? SubscriptionId { get; set; }
        public string? SubscriptionCode { get; set; }
        public string? SubscriptionMode { get; set; }
        public string SubscriptionStatus { get; set; } = "Not Subscribed";
        public bool IsEntitled { get; set; }
        public DateTime? StartDate { get; set; }
        public DateTime? EndDate { get; set; }
        public int LicenceCount { get; set; }
        public int LicencesUsed { get; set; }
        public string? EnvReference { get; set; }

        public UmbrellaProductTechConfigDto? TechConfig { get; set; }
    }

    public class UmbrellaClientResolutionDto
    {
        public UmbrellaClientInfoDto Client { get; set; } = new();
        public List<UmbrellaProductItemDto> Products { get; set; } = new();
    }
}
