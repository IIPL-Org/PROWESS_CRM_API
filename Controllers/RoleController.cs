using Microsoft.AspNetCore.Mvc;
using PROWESS_CRM.Data;
using PROWESS_CRM.Models;

namespace PROWESS_CRM.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Produces("application/json")]
    public class RoleController : ControllerBase
    {
        private readonly IRoleRepository _roleRepository;
        private readonly ILogger<RoleController> _logger;

        public RoleController(IRoleRepository roleRepository, ILogger<RoleController> logger)
        {
            _roleRepository = roleRepository;
            _logger = logger;
        }

        /// <summary>
        /// Retrieves all roles from dbo.RoleMaster.
        /// </summary>
        [HttpGet]
        [HttpGet("FetchAllRoles")]
        [ProducesResponseType(typeof(ApiResponse<IEnumerable<RoleMaster>>), StatusCodes.Status200OK)]
        public async Task<IActionResult> FetchAllRoles([FromQuery] bool activeOnly = false)
        {
            try
            {
                var roles = await _roleRepository.GetAllRolesAsync(activeOnly);
                return Ok(ApiResponse<IEnumerable<RoleMaster>>.SuccessResponse(roles, "Roles retrieved successfully."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching roles from RoleMaster");
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponse<IEnumerable<RoleMaster>>.FailureResponse($"Failed to retrieve roles: {ex.Message}"));
            }
        }

        /// <summary>
        /// Creates a new role in dbo.RoleMaster.
        /// </summary>
        [HttpPost("CreateRole")]
        [ProducesResponseType(typeof(ApiResponse<RoleMaster>), StatusCodes.Status201Created)]
        [ProducesResponseType(typeof(ApiResponse<RoleMaster>), StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> CreateRole([FromBody] RoleMaster role)
        {
            if (role == null || string.IsNullOrWhiteSpace(role.RoleName))
            {
                return BadRequest(ApiResponse<RoleMaster>.FailureResponse("RoleName is required."));
            }

            try
            {
                var existing = await _roleRepository.GetByCodeOrNameAsync(role.RoleCode ?? role.RoleName);
                if (existing != null)
                {
                    return BadRequest(ApiResponse<RoleMaster>.FailureResponse($"Role '{role.RoleName}' or code '{role.RoleCode}' already exists."));
                }

                var created = await _roleRepository.CreateRoleAsync(role);
                return CreatedAtAction(nameof(FetchAllRoles), new { id = created.RoleId },
                    ApiResponse<RoleMaster>.SuccessResponse(created, "Role created successfully."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error creating role {RoleName}", role.RoleName);
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponse<RoleMaster>.FailureResponse($"Failed to create role: {ex.Message}"));
            }
        }

        /// <summary>
        /// Updates an existing role in dbo.RoleMaster.
        /// </summary>
        [HttpPost("UpdateRole")]
        [ProducesResponseType(typeof(ApiResponse<RoleMaster>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResponse<RoleMaster>), StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> UpdateRole([FromBody] RoleMaster role)
        {
            if (role == null || role.RoleId <= 0 || string.IsNullOrWhiteSpace(role.RoleName))
            {
                return BadRequest(ApiResponse<RoleMaster>.FailureResponse("Valid RoleId and RoleName are required."));
            }

            try
            {
                bool updated = await _roleRepository.UpdateRoleAsync(role);
                if (!updated)
                {
                    return NotFound(ApiResponse<RoleMaster>.FailureResponse($"Role with ID {role.RoleId} not found."));
                }

                var refreshed = await _roleRepository.GetByIdAsync(role.RoleId);
                return Ok(ApiResponse<RoleMaster>.SuccessResponse(refreshed!, "Role updated successfully."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error updating role ID {RoleId}", role.RoleId);
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponse<RoleMaster>.FailureResponse($"Failed to update role: {ex.Message}"));
            }
        }
    }
}
