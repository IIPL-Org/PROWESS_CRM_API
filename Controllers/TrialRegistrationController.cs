using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PROWESS_CRM.Models;
using PROWESS_CRM.Services;

namespace PROWESS_CRM.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Produces("application/json")]
    [AllowAnonymous]
    public class TrialRegistrationController : ControllerBase
    {
        private readonly ITrialRegistrationService _trialService;
        private readonly ILogger<TrialRegistrationController> _logger;

        public TrialRegistrationController(
            ITrialRegistrationService trialService,
            ILogger<TrialRegistrationController> logger)
        {
            _trialService = trialService;
            _logger = logger;
        }

        /// <summary>
        /// Public: Returns active products available for self-service trial registration.
        /// </summary>
        [HttpGet("Products")]
        [ProducesResponseType(typeof(ApiResponse<IEnumerable<TrialProductOptionDto>>), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetProducts(CancellationToken cancellationToken)
        {
            var products = await _trialService.GetTrialProductsAsync(cancellationToken);
            return Ok(ApiResponse<IEnumerable<TrialProductOptionDto>>.SuccessResponse(products));
        }

        /// <summary>
        /// Public: Sends a 6-digit OTP to the applicant's business email or mobile number.
        /// </summary>
        [HttpPost("SendOtp")]
        [EnableRateLimiting("TrialSubmitPolicy")]
        [ProducesResponseType(typeof(ApiResponse<SendTrialOtpResponseDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResponse<SendTrialOtpResponseDto>), StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> SendOtp([FromBody] SendTrialOtpRequestDto dto, CancellationToken cancellationToken)
        {
            if (!ModelState.IsValid)
            {
                var errors = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).ToList();
                return BadRequest(ApiResponse<SendTrialOtpResponseDto>.FailureResponse("Validation failed.", errors));
            }
            try
            {
                var res = await _trialService.SendVerificationOtpAsync(dto, cancellationToken);
                return Ok(ApiResponse<SendTrialOtpResponseDto>.SuccessResponse(res, res.Message));
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(ApiResponse<SendTrialOtpResponseDto>.FailureResponse(ex.Message));
            }
        }

        /// <summary>
        /// Public: Verifies a 6-digit OTP and returns a verification token required for trial submission.
        /// </summary>
        [HttpPost("VerifyOtp")]
        [EnableRateLimiting("TrialSubmitPolicy")]
        [ProducesResponseType(typeof(ApiResponse<VerifyTrialOtpResponseDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResponse<VerifyTrialOtpResponseDto>), StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> VerifyOtp([FromBody] VerifyTrialOtpRequestDto dto, CancellationToken cancellationToken)
        {
            if (!ModelState.IsValid)
            {
                var errors = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).ToList();
                return BadRequest(ApiResponse<VerifyTrialOtpResponseDto>.FailureResponse("Validation failed.", errors));
            }
            try
            {
                var res = await _trialService.VerifyOtpAsync(dto, cancellationToken);
                return Ok(ApiResponse<VerifyTrialOtpResponseDto>.SuccessResponse(res, res.Message));
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(ApiResponse<VerifyTrialOtpResponseDto>.FailureResponse(ex.Message));
            }
        }

        /// <summary>
        /// Public: Verifies a GSTIN against the GST Taxpayer Search API using dbo.Einvoice_Credentials.
        /// </summary>
        [HttpGet("VerifyGstin")]
        [EnableRateLimiting("TrialSubmitPolicy")]
        [ProducesResponseType(typeof(ApiResponse<GstinVerificationResponseDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResponse<GstinVerificationResponseDto>), StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> VerifyGstin([FromQuery] string gstin, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(gstin))
            {
                return BadRequest(ApiResponse<GstinVerificationResponseDto>.FailureResponse("GSTIN is required."));
            }
            try
            {
                var res = await _trialService.VerifyGstinAsync(gstin, cancellationToken);
                return Ok(ApiResponse<GstinVerificationResponseDto>.SuccessResponse(res, res.Message));
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(ApiResponse<GstinVerificationResponseDto>.FailureResponse(ex.Message));
            }
        }

        /// <summary>
        /// Public: Submits a customer self-service trial application.
        /// Atomically creates CRM Client_Master (Status='Trial'), Contacts, Subscriptions, and Client_Trial_Details.
        /// </summary>
        [HttpPost("Submit")]
        [EnableRateLimiting("TrialSubmitPolicy")]
        [ProducesResponseType(typeof(ApiResponse<PublicTrialRegistrationResponseDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResponse<PublicTrialRegistrationResponseDto>), StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> Submit([FromBody] PublicTrialRegistrationRequestDto dto, CancellationToken cancellationToken)
        {
            if (!ModelState.IsValid)
            {
                var errors = ModelState.Values
                    .SelectMany(v => v.Errors)
                    .Select(e => e.ErrorMessage)
                    .ToList();
                return BadRequest(ApiResponse<PublicTrialRegistrationResponseDto>.FailureResponse("Validation failed.", errors));
            }

            try
            {
                var result = await _trialService.SubmitPublicTrialAsync(dto, cancellationToken);
                return Ok(ApiResponse<PublicTrialRegistrationResponseDto>.SuccessResponse(result, "Trial application submitted successfully."));
            }
            catch (InvalidOperationException ex)
            {
                _logger.LogWarning(ex, "Validation/Duplicate error during public trial submit for {ClientName}", dto.ClientName);
                return BadRequest(ApiResponse<PublicTrialRegistrationResponseDto>.FailureResponse(ex.Message));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error processing public trial submit for {ClientName}", dto.ClientName);
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponse<PublicTrialRegistrationResponseDto>.FailureResponse("Failed to process trial registration. Please try again."));
            }
        }

        /// <summary>
        /// Public: Checks trial application/environment status by TrialCode without exposing internal CRM data.
        /// </summary>
        [HttpGet("CheckStatus/{trialCode}")]
        [ProducesResponseType(typeof(ApiResponse<PublicTrialStatusDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResponse<PublicTrialStatusDto>), StatusCodes.Status404NotFound)]
        public async Task<IActionResult> CheckStatus(string trialCode, CancellationToken cancellationToken)
        {
            var status = await _trialService.CheckTrialStatusAsync(trialCode, cancellationToken);
            if (status == null)
            {
                return NotFound(ApiResponse<PublicTrialStatusDto>.FailureResponse($"Trial reference '{trialCode}' was not found."));
            }

            return Ok(ApiResponse<PublicTrialStatusDto>.SuccessResponse(status));
        }
    }
}
