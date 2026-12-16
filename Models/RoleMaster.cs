namespace PROWESS_CRM.Models
{
    /// <summary>
    /// Maps to dbo.RoleMaster table for role definitions and role-based access control.
    /// </summary>
    public class RoleMaster
    {
        public int RoleId { get; set; }
        public string RoleCode { get; set; } = string.Empty;
        public string RoleName { get; set; } = string.Empty;
        public string? Description { get; set; }
        public string? BadgeColor { get; set; } = "badge-indigo";
        public bool IsActive { get; set; } = true;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
