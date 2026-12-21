using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PROWESS_CRM.Models;
using PROWESS_CRM.Services;

namespace PROWESS_CRM.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class MenuController : ControllerBase
    {
        private readonly IMenuService _menuService;
        private readonly ICrmSuiteService _crmSuiteService;

        public MenuController(IMenuService menuService, ICrmSuiteService crmSuiteService)
        {
            _menuService = menuService;
            _crmSuiteService = crmSuiteService;
        }

        /// <summary>
        /// Retrieves permitted sidebar navigation menus for the logged-in user's role and selected CRM suite.
        /// </summary>
        /// <param name="productCode">Optional suite code filter (e.g. 'ADMIN', 'HRMS', 'ERP', 'TICKET'). Common menus are always returned.</param>
        [HttpGet]
        [Authorize]
        [ProducesResponseType(typeof(IEnumerable<MenuMaster>), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetUserMenus([FromQuery] string? productCode = null)
        {
            var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            int.TryParse(userIdClaim, out int userId);

            // Verify the requested suite is assigned to this user (if productCode is specified)
            if (userId > 0 && !string.IsNullOrWhiteSpace(productCode))
            {
                var permittedSuites = await _crmSuiteService.GetSuitesForUserAsync(userId);
                bool hasSuite = permittedSuites.Any(s =>
                    string.Equals(s.SuiteCode, productCode.Trim(), StringComparison.OrdinalIgnoreCase) ||
                    (string.Equals(productCode.Trim(), "CRM", StringComparison.OrdinalIgnoreCase) && string.Equals(s.SuiteCode, "ADMIN", StringComparison.OrdinalIgnoreCase)) ||
                    (string.Equals(productCode.Trim(), "ADMIN", StringComparison.OrdinalIgnoreCase) && string.Equals(s.SuiteCode, "CRM", StringComparison.OrdinalIgnoreCase)) ||
                    (string.Equals(productCode.Trim(), "PAYROLL", StringComparison.OrdinalIgnoreCase) && string.Equals(s.SuiteCode, "ERP", StringComparison.OrdinalIgnoreCase)) ||
                    (string.Equals(productCode.Trim(), "ESPORTAL", StringComparison.OrdinalIgnoreCase) && string.Equals(s.SuiteCode, "TICKET", StringComparison.OrdinalIgnoreCase)));

                if (!hasSuite)
                {
                    return Ok(Enumerable.Empty<MenuMaster>());
                }
            }

            // Extract role, RoleCodes, and RoleIds from JWT claims
            var roleClaim = User.FindFirst(ClaimTypes.Role)?.Value ?? "User";
            var roleCodesClaim = User.FindFirst("RoleCodes")?.Value ?? User.FindFirst("RoleCode")?.Value ?? string.Empty;
            var roleCodes = roleCodesClaim
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var roleIdsClaim = User.FindFirst("RoleIds")?.Value ?? User.FindFirst("RoleId")?.Value ?? string.Empty;
            var roleIds = roleIdsClaim
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(s => int.TryParse(s, out int id) ? id : 0)
                .Where(id => id > 0)
                .Distinct()
                .ToList();

            var menus = await _menuService.GetMenusForRoleAsync(roleClaim, productCode, roleIds, roleCodes);
            return Ok(menus);
        }
    }
}
