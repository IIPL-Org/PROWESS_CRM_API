using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PROWESS_CRM.Models;
using PROWESS_CRM.Services;

namespace PROWESS_CRM.Controllers
{
    [ApiController]
    [Route("api/admin/subscriptions")]
    [Authorize]
    [Produces("application/json")]
    public class CustomerSubscriptionController : ControllerBase
    {
        private const string ReadOnlyDeniedMessage = "Support analysts can view Customer Subscriptions but not change it. Ask a super administrator.";
        private readonly ISubscriptionAdminService _service;

        public CustomerSubscriptionController(ISubscriptionAdminService service)
        {
            _service = service;
        }

        [HttpGet("customers")]
        public async Task<IActionResult> GetCustomers(CancellationToken cancellationToken = default)
        {
            var data = await _service.GetCustomersAsync(cancellationToken);
            return Ok(ApiResponse<IEnumerable<CustomerPickerDto>>.SuccessResponse(data, "Customers retrieved."));
        }

        [HttpGet("client/{clientId:int}")]
        public async Task<IActionResult> GetCustomerOverview(int clientId, CancellationToken cancellationToken = default)
        {
            var data = await _service.GetCustomerOverviewAsync(clientId, cancellationToken);
            if (data == null)
                return NotFound(ApiResponse<CustomerSubscriptionsOverviewDto>.FailureResponse("Customer not found."));
            return Ok(ApiResponse<CustomerSubscriptionsOverviewDto>.SuccessResponse(data, "Customer subscriptions retrieved."));
        }

        [HttpPost("save")]
        public async Task<IActionResult> Save([FromBody] SaveCustomerSubscriptionRequest request, CancellationToken cancellationToken = default)
        {
            if (!IsSuperAdmin()) return StatusCode(StatusCodes.Status403Forbidden, ApiResponse<CustomerSubscriptionRowDto>.FailureResponse(ReadOnlyDeniedMessage));
            var (userId, userName) = GetActor();
            var (success, message, data) = await _service.SaveSubscriptionAsync(request, userId, userName, cancellationToken);
            if (!success) return BadRequest(ApiResponse<CustomerSubscriptionRowDto>.FailureResponse(message));
            return Ok(ApiResponse<CustomerSubscriptionRowDto>.SuccessResponse(data!, message));
        }

        [HttpPatch("{subscriptionId:int}/status")]
        public async Task<IActionResult> UpdateStatus(int subscriptionId, [FromBody] UpdateSubscriptionStatusRequest request, CancellationToken cancellationToken = default)
        {
            if (!IsSuperAdmin()) return StatusCode(StatusCodes.Status403Forbidden, ApiResponse<CustomerSubscriptionRowDto>.FailureResponse(ReadOnlyDeniedMessage));
            var (userId, userName) = GetActor();
            var (success, message, data) = await _service.UpdateStatusAsync(subscriptionId, request.SubscriptionStatus, request.Reason, userId, userName, cancellationToken);
            if (!success) return BadRequest(ApiResponse<CustomerSubscriptionRowDto>.FailureResponse(message));
            return Ok(ApiResponse<CustomerSubscriptionRowDto>.SuccessResponse(data!, message));
        }

        [HttpPost("{subscriptionId:int}/extend")]
        public async Task<IActionResult> ExtendValidity(int subscriptionId, [FromBody] ExtendSubscriptionRequest request, CancellationToken cancellationToken = default)
        {
            if (!IsSuperAdmin()) return StatusCode(StatusCodes.Status403Forbidden, ApiResponse<CustomerSubscriptionRowDto>.FailureResponse(ReadOnlyDeniedMessage));
            var (userId, userName) = GetActor();
            var (success, message, data) = await _service.ExtendValidityAsync(subscriptionId, request.NewEndDate, userId, userName, cancellationToken);
            if (!success) return BadRequest(ApiResponse<CustomerSubscriptionRowDto>.FailureResponse(message));
            return Ok(ApiResponse<CustomerSubscriptionRowDto>.SuccessResponse(data!, message));
        }

        [HttpPost("{subscriptionId:int}/renew")]
        public async Task<IActionResult> Renew(int subscriptionId, [FromBody] RenewSubscriptionRequest? request = null, CancellationToken cancellationToken = default)
        {
            if (!IsSuperAdmin()) return StatusCode(StatusCodes.Status403Forbidden, ApiResponse<CustomerSubscriptionRowDto>.FailureResponse(ReadOnlyDeniedMessage));
            var (userId, userName) = GetActor();
            var (success, message, data) = await _service.RenewAsync(subscriptionId, request?.NewEndDate, userId, userName, cancellationToken);
            if (!success) return BadRequest(ApiResponse<CustomerSubscriptionRowDto>.FailureResponse(message));
            return Ok(ApiResponse<CustomerSubscriptionRowDto>.SuccessResponse(data!, message));
        }

        [HttpGet("{subscriptionCode}/history")]
        public async Task<IActionResult> GetHistory(string subscriptionCode, CancellationToken cancellationToken = default)
        {
            var data = await _service.GetHistoryAsync(subscriptionCode, cancellationToken);
            return Ok(ApiResponse<IEnumerable<SubscriptionAuditItemDto>>.SuccessResponse(data, "History retrieved."));
        }

        [HttpGet("matrix")]
        public async Task<IActionResult> GetMatrix([FromQuery] string? search = null, CancellationToken cancellationToken = default)
        {
            var data = await _service.GetMatrixAsync(search, cancellationToken);
            return Ok(ApiResponse<CustomerProductMatrixDto>.SuccessResponse(data, "Customer product matrix retrieved."));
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
