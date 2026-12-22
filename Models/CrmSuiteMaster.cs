namespace PROWESS_CRM.Models
{
    /// <summary>
    /// Represents a Prowess360 internal control-plane suite (ADMIN, HRMS, ERP, TICKET)
    /// used for Prowess360 staff access and sidebar navigation.
    /// </summary>
    public class CrmSuiteMaster
    {
        public int SuiteId { get; set; }
        public string SuiteCode { get; set; } = string.Empty;
        public string SuiteName { get; set; } = string.Empty;
        public string? Description { get; set; }
        public string? IconName { get; set; }
        public string ThemeColor { get; set; } = "#2563eb";
        public int SortOrder { get; set; } = 0;
        public bool IsActive { get; set; } = true;
    }

    /// <summary>
    /// Lightweight DTO for Prowess360 suite selection on staff login and topbar switcher.
    /// </summary>
    public class CrmSuiteDto
    {
        public int SuiteId { get; set; }
        public string SuiteCode { get; set; } = string.Empty;
        public string SuiteName { get; set; } = string.Empty;
        public string? Description { get; set; }
        public string? IconName { get; set; }
        public string ThemeColor { get; set; } = "#2563eb";
    }
}
