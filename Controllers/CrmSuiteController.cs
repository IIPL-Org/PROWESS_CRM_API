using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PROWESS_CRM.Models;
using PROWESS_CRM.Services;

namespace PROWESS_CRM.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Produces("application/json")]
    public class CrmSuiteController : ControllerBase
    {
        private readonly ICrmSuiteService _crmSuiteService;
        private readonly ILogger<CrmSuiteController> _logger;

        public CrmSuiteController(ICrmSuiteService crmSuiteService, ILogger<CrmSuiteController> logger)
        {
            _crmSuiteService = crmSuiteService;
            _logger = logger;
        }

        /// <summary>
        /// Retrieves all active Prowess360 internal suites for staff login dropdown.
        /// </summary>
        [HttpGet]
        [AllowAnonymous]
        [ProducesResponseType(typeof(ApiResponse<IEnumerable<CrmSuiteDto>>), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetAllActiveSuites(CancellationToken cancellationToken)
        {
            try
            {
                var suites = await _crmSuiteService.GetAllActiveSuitesAsync(cancellationToken);
                return Ok(ApiResponse<IEnumerable<CrmSuiteDto>>.SuccessResponse(suites, "Active CRM suites retrieved successfully."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error retrieving active CRM suites");
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponse<IEnumerable<CrmSuiteDto>>.FailureResponse("An error occurred while fetching CRM suites.", new List<string> { ex.Message }));
            }
        }

        /// <summary>
        /// Retrieves Prowess360 suites accessible to the currently authenticated staff user.
        /// </summary>
        [HttpGet("my-suites")]
        [Authorize]
        [ProducesResponseType(typeof(ApiResponse<IEnumerable<CrmSuiteDto>>), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        public async Task<IActionResult> GetMySuites(CancellationToken cancellationToken)
        {
            var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrEmpty(userIdClaim) || !int.TryParse(userIdClaim, out int userId))
            {
                return Unauthorized(ApiResponse<IEnumerable<CrmSuiteDto>>.FailureResponse("Invalid token claims."));
            }

            try
            {
                var suites = await _crmSuiteService.GetSuitesForUserAsync(userId, cancellationToken);
                return Ok(ApiResponse<IEnumerable<CrmSuiteDto>>.SuccessResponse(suites, "User CRM suites retrieved successfully."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error retrieving CRM suites for userId {UserId}", userId);
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponse<IEnumerable<CrmSuiteDto>>.FailureResponse("An error occurred while fetching user CRM suites."));
            }
        }
    }
}
