namespace PROWESS_CRM.Models
{
    public class EmployeeProductChipDto
    {
        public string ProductCode { get; set; } = string.Empty;
        public string ProductIdentifier { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string AccessStatus { get; set; } = "Active";
    }

    public class EmployeeSummaryDto
    {
        public int ClientId { get; set; }
        public string CustomerCode { get; set; } = string.Empty;
        public int EmpId { get; set; }
        public string EmployeeCode { get; set; } = string.Empty;
        public string EmployeeName { get; set; } = string.Empty;
        public string ClientMobile { get; set; } = string.Empty;
        public string? Email { get; set; }
        public string? Department { get; set; }
        public string? Designation { get; set; }
        public string SourceProductCode { get; set; } = "ERP";
        public bool IsActive { get; set; } = true;
        public List<EmployeeProductChipDto> AssignedProducts { get; set; } = new();
    }

    public class EmployeeAccessMappingDto
    {
        public int AccessId { get; set; }
        public int ClientId { get; set; }
        public int EmpId { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string ProductIdentifier { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string? SubscriptionMode { get; set; }
        public string AssignedRole { get; set; } = "User";
        public string AccessStatus { get; set; } = "Active";
        public DateTime? EffectiveFrom { get; set; }
        public DateTime? EffectiveTo { get; set; }
        public string SubscriptionStatus { get; set; } = "Active";
    }

    public class EligibleSubscriptionDto
    {
        public string ProductCode { get; set; } = string.Empty;
        public string ProductIdentifier { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string? SubscriptionMode { get; set; }
        public string SubscriptionStatus { get; set; } = string.Empty;
        public int LicencesUsed { get; set; }
        public int LicenceCount { get; set; }
    }

    public class EmployeeAccessDetailDto
    {
        public EmployeeSummaryDto Employee { get; set; } = new();
        public List<EmployeeAccessMappingDto> Mappings { get; set; } = new();
        public List<EligibleSubscriptionDto> EligibleSubscriptions { get; set; } = new();
    }

    public class AssignEmployeeProductRequest
    {
        public int ClientId { get; set; }
        public int EmpId { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string AssignedRole { get; set; } = "User";
        public string AccessStatus { get; set; } = "Active";
        public DateTime? EffectiveFrom { get; set; }
        public DateTime? EffectiveTo { get; set; }
        public string? EmployeeName { get; set; }
        public string? Email { get; set; }
        public string? Department { get; set; }
        public string? Designation { get; set; }
    }

    public class UpdateEmployeeAccessRequest
    {
        public string AssignedRole { get; set; } = "User";
        public string AccessStatus { get; set; } = "Active";
        public DateTime? EffectiveFrom { get; set; }
        public DateTime? EffectiveTo { get; set; }
    }

    public class ToggleEmployeeAccessStatusRequest
    {
        public string AccessStatus { get; set; } = "Active";
    }

    public class UpsertClientEmployeeRequest
    {
        public int? EmpId { get; set; }
        public string EmployeeCode { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
        public string? MobileNo { get; set; }
        public string? Email { get; set; }
        public string? Department { get; set; }
        public string? Designation { get; set; }
        public string SourceProductCode { get; set; } = "ERP";
        public bool IsActive { get; set; } = true;
    }

    public class SyncEmployeeItemDto
    {
        public int? EmpId { get; set; }
        public string EmployeeCode { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
        public string? MobileNo { get; set; }
        public string? Email { get; set; }
        public string? Department { get; set; }
        public string? Designation { get; set; }
        public bool IsActive { get; set; } = true;
    }

    public class SyncClientEmployeesRequest
    {
        public string CustomerCode { get; set; } = string.Empty;
        public string SourceProductCode { get; set; } = "ERP";
        public List<SyncEmployeeItemDto> Employees { get; set; } = new();
    }

    public class PullEmployeesFromProductRequest
    {
        public string ProductCode { get; set; } = "ERP";
        public string? Search { get; set; }
    }

    public class SyncEmployeesResultDto
    {
        public string CustomerCode { get; set; } = string.Empty;
        public string SourceProductCode { get; set; } = string.Empty;
        public int SyncedCount { get; set; }
    }
}
