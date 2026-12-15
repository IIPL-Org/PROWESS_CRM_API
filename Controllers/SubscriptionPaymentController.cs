using System;
using System.IO;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using PROWESS_CRM.Models;
using PROWESS_CRM.Services;

namespace PROWESS_CRM.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class SubscriptionPaymentController : ControllerBase
    {
        private readonly ISubscriptionPaymentService _paymentService;
        private readonly IConfiguration _configuration;

        public SubscriptionPaymentController(
            ISubscriptionPaymentService paymentService,
            IConfiguration configuration)
        {
            _paymentService = paymentService;
            _configuration = configuration;
        }

        [HttpPost("CreateCheckoutSession")]
        [AllowAnonymous]
        public async Task<IActionResult> CreateCheckoutSession(
            [FromBody] CreateCheckoutSessionRequestDto request,
            CancellationToken cancellationToken)
        {
            if (!IsValidSyncKey())
            {
                return Unauthorized(ApiResponse<object>.FailureResponse("Invalid or missing X-CRM-Sync-Key."));
            }

            if (request == null || !ModelState.IsValid)
            {
                return BadRequest(ApiResponse<object>.FailureResponse("Invalid checkout request."));
            }

            var result = await _paymentService.CreateCheckoutSessionAsync(request, cancellationToken);
            if (!result.Success)
            {
                return BadRequest(result);
            }

            return Ok(result);
        }

        [HttpPost("Webhook")]
        [AllowAnonymous]
        public async Task<IActionResult> Webhook(CancellationToken cancellationToken)
        {
            using var reader = new StreamReader(Request.Body, Encoding.UTF8);
            string rawBody = await reader.ReadToEndAsync(cancellationToken);

            string? signature = Request.Headers["X-Razorpay-Signature"].ToString();
            if (string.IsNullOrWhiteSpace(signature))
            {
                signature = Request.Headers["X-Webhook-Signature"].ToString();
            }

            var result = await _paymentService.ProcessWebhookAsync(rawBody, signature, cancellationToken);
            if (!result.Success)
            {
                return BadRequest(result);
            }

            return Ok(result);
        }

        [HttpGet("PlanPricing")]
        [Authorize]
        public async Task<IActionResult> GetPlanPricing(
            [FromQuery] string? productCode,
            CancellationToken cancellationToken)
        {
            var result = await _paymentService.GetPlanPricingAsync(productCode, cancellationToken);
            return Ok(result);
        }

        [HttpPut("PlanPricing")]
        [Authorize]
        public async Task<IActionResult> UpdatePlanPricing(
            [FromBody] UpdatePlanPricingRequestDto request,
            CancellationToken cancellationToken)
        {
            if (request == null || !ModelState.IsValid)
            {
                return BadRequest(ApiResponse<object>.FailureResponse("Invalid pricing update request."));
            }

            int actorUserId = GetCurrentUserId();
            var result = await _paymentService.UpdatePlanPricingAsync(request, actorUserId, cancellationToken);
            if (!result.Success)
            {
                return BadRequest(result);
            }

            return Ok(result);
        }

        private bool IsValidSyncKey()
        {
            string expectedKey = _configuration["TenantRegistry:ApiKey"]?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(expectedKey))
            {
                return false;
            }

            string providedKey = Request.Headers["X-CRM-Sync-Key"].ToString().Trim();
            if (string.IsNullOrWhiteSpace(providedKey))
            {
                return false;
            }

            byte[] a = Encoding.UTF8.GetBytes(expectedKey);
            byte[] b = Encoding.UTF8.GetBytes(providedKey);
            return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
        }

        private int GetCurrentUserId()
        {
            string? val = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("UserId");
            return int.TryParse(val, out int id) ? id : 1;
        }
    }
}
