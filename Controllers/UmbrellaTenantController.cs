using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PROWESS_CRM.Models;
using PROWESS_CRM.Services;

namespace PROWESS_CRM.Controllers
{
    [ApiController]
    [Route("api/umbrella/v1")]
    [Produces("application/json")]
    public class UmbrellaTenantController : ControllerBase
    {
        private readonly IUmbrellaTenantService _service;
        private readonly IConfiguration _configuration;

        private static readonly JsonSerializerOptions SnakeCaseJsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
        };

        public UmbrellaTenantController(IUmbrellaTenantService service, IConfiguration configuration)
        {
            _service = service;
            _configuration = configuration;
        }

        /// <summary>
        /// S2S endpoint for backend/gateway services: returns client details, subscribed &amp; unsubscribed products,
        /// and tech config including AES-encrypted connection strings. Requires X-CRM-Sync-Key header.
        /// </summary>
        [HttpGet("resolve-client")]
        [AllowAnonymous]
        public async Task<IActionResult> ResolveClientS2S(
            [FromQuery] string? customerCode = null,
            [FromQuery] int? clientId = null,
            [FromQuery] string? productCode = null,
            [FromHeader(Name = "X-CRM-Sync-Key")] string? crmSyncKey = null,
            CancellationToken cancellationToken = default)
        {
            if (!IsValidSyncKey(crmSyncKey))
                return new JsonResult(ApiResponse<UmbrellaClientResolutionDto>.FailureResponse("Invalid or missing X-CRM-Sync-Key."), SnakeCaseJsonOptions) { StatusCode = StatusCodes.Status401Unauthorized };

            var result = await _service.ResolveClientAsync(customerCode, clientId, includeSensitiveTechConfig: true, productCode, cancellationToken);
            if (result == null)
                return new JsonResult(ApiResponse<UmbrellaClientResolutionDto>.FailureResponse("Customer not found."), SnakeCaseJsonOptions) { StatusCode = StatusCodes.Status404NotFound };

            return new JsonResult(ApiResponse<UmbrellaClientResolutionDto>.SuccessResponse(result, "Client and product configuration resolved."), SnakeCaseJsonOptions) { StatusCode = StatusCodes.Status200OK };
        }

        /// <summary>
        /// Mobile-safe discovery endpoint for the Umbrella app: returns client details, subscribed &amp; unsubscribed products,
        /// deployment type, and API URLs without exposing database connection strings or credentials.
        /// </summary>
        [HttpGet("app-config")]
        [AllowAnonymous]
        [EnableRateLimiting("TrialSubmitPolicy")]
        public async Task<IActionResult> GetAppConfig(
            [FromQuery] string? customerCode = null,
            [FromQuery] int? clientId = null,
            [FromQuery] string? productCode = null,
            CancellationToken cancellationToken = default)
        {
            var result = await _service.ResolveClientAsync(customerCode, clientId, includeSensitiveTechConfig: false, productCode, cancellationToken);
            if (result == null)
                return new JsonResult(ApiResponse<UmbrellaClientResolutionDto>.FailureResponse("Customer not found."), SnakeCaseJsonOptions) { StatusCode = StatusCodes.Status404NotFound };

            return new JsonResult(ApiResponse<UmbrellaClientResolutionDto>.SuccessResponse(result, "Umbrella app configuration retrieved."), SnakeCaseJsonOptions) { StatusCode = StatusCodes.Status200OK };
        }

        private bool IsValidSyncKey(string? headerValue = null)
        {
            var expected = _configuration["TenantRegistry:ApiKey"] ?? _configuration["CrmSync:ApiKey"];
            if (string.IsNullOrWhiteSpace(expected)) return false;

            string? provided = headerValue;
            if (string.IsNullOrWhiteSpace(provided) && Request.Headers.TryGetValue("X-CRM-Sync-Key", out var rawHeader))
            {
                provided = rawHeader.ToString();
            }
            if (string.IsNullOrWhiteSpace(provided)) return false;

            var a = Encoding.UTF8.GetBytes(expected.Trim());
            var b = Encoding.UTF8.GetBytes(provided.Trim());
            return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
        }
    }
}
