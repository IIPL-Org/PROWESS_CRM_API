using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PROWESS_CRM.Models;
using PROWESS_CRM.Services;

namespace PROWESS_CRM.Controllers
{
    [ApiController]
    [Route("api/admin/employee-access")]
    [Authorize]
    [Produces("application/json")]
    public class EmployeeProductAccessController : ControllerBase
    {
        private readonly IEmployeeProductAccessService _service;
        private readonly IConfiguration _configuration;

        public EmployeeProductAccessController(IEmployeeProductAccessService service, IConfiguration configuration)
        {
            _service = service;
            _configuration = configuration;
        }

        [HttpGet("client/{clientId:int}/employees")]
        public async Task<IActionResult> GetEmployees(int clientId, CancellationToken cancellationToken = default)
        {
            var list = await _service.GetEmployeesByClientAsync(clientId, cancellationToken);
            return Ok(ApiResponse<List<EmployeeSummaryDto>>.SuccessResponse(list, "Employees retrieved."));
        }

        [HttpGet("client/{clientId:int}/employee/{empId:int}")]
        public async Task<IActionResult> GetEmployeeDetail(int clientId, int empId, CancellationToken cancellationToken = default)
        {
            var detail = await _service.GetEmployeeDetailAsync(clientId, empId, cancellationToken);
            if (detail == null) return NotFound(ApiResponse<EmployeeAccessDetailDto>.FailureResponse("Employee not found."));
            return Ok(ApiResponse<EmployeeAccessDetailDto>.SuccessResponse(detail, "Employee access detail retrieved."));
        }

        [HttpPost("assign")]
        public async Task<IActionResult> Assign([FromBody] AssignEmployeeProductRequest request, CancellationToken cancellationToken = default)
        {
            if (!IsSuperAdmin()) return Forbid();
            var (actorId, actorName) = GetActor();
            var (success, message, data) = await _service.AssignAsync(request, actorId, actorName, cancellationToken);
            if (!success) return BadRequest(ApiResponse<EmployeeAccessMappingDto>.FailureResponse(message));
            return Ok(ApiResponse<EmployeeAccessMappingDto>.SuccessResponse(data!, message));
        }

        [HttpPut("{accessId:int}")]
        public async Task<IActionResult> Update(int accessId, [FromBody] UpdateEmployeeAccessRequest request, CancellationToken cancellationToken = default)
        {
            if (!IsSuperAdmin()) return Forbid();
            var (actorId, actorName) = GetActor();
            var (success, message, data) = await _service.UpdateAsync(accessId, request, actorId, actorName, cancellationToken);
            if (!success) return BadRequest(ApiResponse<EmployeeAccessMappingDto>.FailureResponse(message));
            return Ok(ApiResponse<EmployeeAccessMappingDto>.SuccessResponse(data!, message));
        }

        [HttpPatch("{accessId:int}/status")]
        public async Task<IActionResult> ToggleStatus(int accessId, [FromBody] ToggleEmployeeAccessStatusRequest request, CancellationToken cancellationToken = default)
        {
            if (!IsSuperAdmin()) return Forbid();
            var (actorId, actorName) = GetActor();
            var (success, message, data) = await _service.ToggleStatusAsync(accessId, request.AccessStatus, actorId, actorName, cancellationToken);
            if (!success) return BadRequest(ApiResponse<EmployeeAccessMappingDto>.FailureResponse(message));
            return Ok(ApiResponse<EmployeeAccessMappingDto>.SuccessResponse(data!, message));
        }

        [HttpDelete("{accessId:int}")]
        public async Task<IActionResult> Remove(int accessId, CancellationToken cancellationToken = default)
        {
            if (!IsSuperAdmin()) return Forbid();
            var (actorId, actorName) = GetActor();
            var (success, message) = await _service.RemoveAsync(accessId, actorId, actorName, cancellationToken);
            if (!success) return BadRequest(ApiResponse<bool>.FailureResponse(message));
            return Ok(ApiResponse<bool>.SuccessResponse(true, message));
        }

        [HttpPost("client/{clientId:int}/employees")]
        public async Task<IActionResult> UpsertEmployee(int clientId, [FromBody] UpsertClientEmployeeRequest request, CancellationToken cancellationToken = default)
        {
            if (!IsSuperAdmin()) return Forbid();
            var (actorId, actorName) = GetActor();
            var (success, message, data) = await _service.UpsertClientEmployeeAsync(clientId, request, actorId, actorName, cancellationToken);
            if (!success) return BadRequest(ApiResponse<EmployeeSummaryDto>.FailureResponse(message));
            return Ok(ApiResponse<EmployeeSummaryDto>.SuccessResponse(data!, message));
        }

        [HttpPost("client/{clientId:int}/sync-from-product")]
        public async Task<IActionResult> PullFromProduct(int clientId, [FromBody] PullEmployeesFromProductRequest request, CancellationToken cancellationToken = default)
        {
            if (!IsSuperAdmin()) return Forbid();
            var (actorId, actorName) = GetActor();
            var (success, message, data) = await _service.PullEmployeesFromProductAsync(clientId, request.ProductCode, request.Search, actorId, actorName, cancellationToken);
            if (!success) return BadRequest(ApiResponse<SyncEmployeesResultDto>.FailureResponse(message));
            return Ok(ApiResponse<SyncEmployeesResultDto>.SuccessResponse(data!, message));
        }

        [HttpPost("s2s/sync-employees")]
        [AllowAnonymous]
        public async Task<IActionResult> SyncEmployeesS2S([FromBody] SyncClientEmployeesRequest request, CancellationToken cancellationToken = default)
        {
            if (!IsValidSyncKey())
                return Unauthorized(ApiResponse<SyncEmployeesResultDto>.FailureResponse("Invalid or missing X-CRM-Sync-Key."));

            var (success, message, data) = await _service.SyncEmployeesS2SAsync(request, cancellationToken);
            if (!success) return BadRequest(ApiResponse<SyncEmployeesResultDto>.FailureResponse(message));
            return Ok(ApiResponse<SyncEmployeesResultDto>.SuccessResponse(data!, message));
        }

        private bool IsValidSyncKey()
        {
            var expected = _configuration["TenantRegistry:ApiKey"] ?? _configuration["CrmSync:ApiKey"];
            if (string.IsNullOrWhiteSpace(expected)) return false;
            if (!Request.Headers.TryGetValue("X-CRM-Sync-Key", out var provided)) return false;

            var a = Encoding.UTF8.GetBytes(expected.Trim());
            var b = Encoding.UTF8.GetBytes(provided.ToString().Trim());
            return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
        }

        private bool IsSuperAdmin()
        {
            var role = User.FindFirst(ClaimTypes.Role)?.Value ?? string.Empty;
            var roleCode = User.FindFirst("RoleCode")?.Value ?? string.Empty;
            var roleCodes = User.FindFirst("RoleCodes")?.Value ?? string.Empty;

            if (role.Equals("Admin", StringComparison.OrdinalIgnoreCase)
                || role.Equals("Administrator", StringComparison.OrdinalIgnoreCase)
                || role.Equals("SuperAdmin", StringComparison.OrdinalIgnoreCase)
                || roleCode.Equals("ADMIN", StringComparison.OrdinalIgnoreCase)
                || roleCode.Equals("SUPER_ADMIN", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return roleCodes
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Any(c => c.Equals("ADMIN", StringComparison.OrdinalIgnoreCase) || c.Equals("SUPER_ADMIN", StringComparison.OrdinalIgnoreCase));
        }

        private (int? UserId, string? UserName) GetActor()
        {
            int? userId = int.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id) ? id : null;
            string? userName = User.FindFirst("FullName")?.Value ?? User.FindFirst(ClaimTypes.Name)?.Value;
            return (userId, userName);
        }
    }
}
