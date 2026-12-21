using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PROWESS_CRM.Models;
using PROWESS_CRM.Services;

namespace PROWESS_CRM.Controllers
{
    [ApiController]
    [Route("api/admin/products")]
    [Authorize]
    [Produces("application/json")]
    public class ProductAdminController : ControllerBase
    {
        private readonly IProductAdminService _service;

        public ProductAdminController(IProductAdminService service)
        {
            _service = service;
        }

        [HttpGet]
        public async Task<IActionResult> GetAll([FromQuery] string? search = null, [FromQuery] string? status = null, CancellationToken cancellationToken = default)
        {
            var data = await _service.GetAllAsync(search, status, cancellationToken);
            return Ok(ApiResponse<IEnumerable<ProductAdminDto>>.SuccessResponse(data, "Products retrieved."));
        }

        [HttpGet("{id:int}")]
        public async Task<IActionResult> GetById(int id, CancellationToken cancellationToken = default)
        {
            var item = await _service.GetByIdAsync(id, cancellationToken);
            if (item == null)
                return NotFound(ApiResponse<ProductAdminDto>.FailureResponse("Product not found."));
            return Ok(ApiResponse<ProductAdminDto>.SuccessResponse(item, "Product retrieved."));
        }

        [HttpPost]
        public async Task<IActionResult> Create([FromBody] CreateProductAdminRequest request, CancellationToken cancellationToken = default)
        {
            if (!IsSuperAdmin())
                return Forbid();

            var (userId, userName) = GetActor();
            var (success, message, data) = await _service.CreateAsync(request, userId, userName, cancellationToken);
            if (!success)
                return BadRequest(ApiResponse<ProductAdminDto>.FailureResponse(message));

            return CreatedAtAction(nameof(GetById), new { id = data!.ProductId }, ApiResponse<ProductAdminDto>.SuccessResponse(data, message));
        }

        [HttpPut("{id:int}")]
        public async Task<IActionResult> Update(int id, [FromBody] UpdateProductAdminRequest request, CancellationToken cancellationToken = default)
        {
            if (!IsSuperAdmin())
                return Forbid();

            var (userId, userName) = GetActor();
            var (success, message, data) = await _service.UpdateAsync(id, request, userId, userName, cancellationToken);
            if (!success)
                return BadRequest(ApiResponse<ProductAdminDto>.FailureResponse(message));

            return Ok(ApiResponse<ProductAdminDto>.SuccessResponse(data!, message));
        }

        [HttpPatch("{id:int}/status")]
        public async Task<IActionResult> ToggleStatus(int id, [FromBody] ToggleProductStatusRequest request, CancellationToken cancellationToken = default)
        {
            if (!IsSuperAdmin())
                return Forbid();

            var (userId, userName) = GetActor();
            var (success, message, data) = await _service.ToggleStatusAsync(id, request.IsActive, userId, userName, cancellationToken);
            if (!success)
                return BadRequest(ApiResponse<ProductAdminDto>.FailureResponse(message));

            return Ok(ApiResponse<ProductAdminDto>.SuccessResponse(data!, message));
        }

        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken = default)
        {
            if (!IsSuperAdmin())
                return Forbid();

            var (userId, userName) = GetActor();
            var (success, message) = await _service.DeleteAsync(id, userId, userName, cancellationToken);
            if (!success)
                return BadRequest(ApiResponse<bool>.FailureResponse(message));

            return Ok(ApiResponse<bool>.SuccessResponse(true, message));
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
