using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PROWESS_CRM.Models;
using PROWESS_CRM.Services;

namespace PROWESS_CRM.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Produces("application/json")]
    public class CommonMailOtpController : ControllerBase
    {
        private readonly IMailOtpService _service;
        private readonly ILogger<CommonMailOtpController> _logger;

        public CommonMailOtpController(IMailOtpService service, ILogger<CommonMailOtpController> logger)
        {
            _service = service;
            _logger = logger;
        }

        [HttpPost("SendEmail")]
        [Authorize]
        [ProducesResponseType(typeof(ApiResponse<SendEmailResponseDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResponse<SendEmailResponseDto>), StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> SendEmail([FromBody] SendEmailRequestDto dto, CancellationToken cancellationToken)
        {
            if (!ModelState.IsValid)
            {
                var errors = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).ToList();
                return BadRequest(ApiResponse<SendEmailResponseDto>.FailureResponse("Validation failed.", errors));
            }

            try
            {
                var result = await _service.SendEmailAsync(dto, cancellationToken);
                return Ok(ApiResponse<SendEmailResponseDto>.SuccessResponse(result, result.Message));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error sending email to {ToEmail}", dto.ToEmail);
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponse<SendEmailResponseDto>.FailureResponse("Failed to send email."));
            }
        }

        [HttpPost("SendOtp")]
        [AllowAnonymous]
        [ProducesResponseType(typeof(ApiResponse<SendOtpResponseDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResponse<SendOtpResponseDto>), StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> SendOtp([FromBody] SendOtpRequestDto dto, CancellationToken cancellationToken)
        {
            if (!ModelState.IsValid)
            {
                var errors = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).ToList();
                return BadRequest(ApiResponse<SendOtpResponseDto>.FailureResponse("Validation failed.", errors));
            }

            try
            {
                var result = await _service.SendOtpAsync(dto, cancellationToken);
                return Ok(ApiResponse<SendOtpResponseDto>.SuccessResponse(result, result.Message));
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(ApiResponse<SendOtpResponseDto>.FailureResponse(ex.Message));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error sending OTP for {TargetType}={TargetValue}", dto.TargetType, dto.TargetValue);
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponse<SendOtpResponseDto>.FailureResponse("Failed to send OTP."));
            }
        }

        [HttpPost("VerifyOtp")]
        [AllowAnonymous]
        [ProducesResponseType(typeof(ApiResponse<VerifyOtpResponseDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResponse<VerifyOtpResponseDto>), StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> VerifyOtp([FromBody] VerifyOtpRequestDto dto, CancellationToken cancellationToken)
        {
            if (!ModelState.IsValid)
            {
                var errors = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).ToList();
                return BadRequest(ApiResponse<VerifyOtpResponseDto>.FailureResponse("Validation failed.", errors));
            }

            try
            {
                var result = await _service.VerifyOtpAsync(dto, cancellationToken);
                return Ok(ApiResponse<VerifyOtpResponseDto>.SuccessResponse(result, result.Message));
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(ApiResponse<VerifyOtpResponseDto>.FailureResponse(ex.Message));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error verifying OTP for {TargetType}={TargetValue}", dto.TargetType, dto.TargetValue);
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponse<VerifyOtpResponseDto>.FailureResponse("Failed to verify OTP."));
            }
        }

        [HttpGet("SmtpConfigs")]
        [Authorize]
        [ProducesResponseType(typeof(ApiResponse<IEnumerable<EmailSmtpConfigDto>>), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetSmtpConfigs(CancellationToken cancellationToken)
        {
            var configs = await _service.GetAllSmtpConfigsAsync(cancellationToken);
            return Ok(ApiResponse<IEnumerable<EmailSmtpConfigDto>>.SuccessResponse(configs, "SMTP configurations retrieved successfully."));
        }

        [HttpPost("SaveSmtpConfig")]
        [Authorize]
        [ProducesResponseType(typeof(ApiResponse<EmailSmtpConfigDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResponse<EmailSmtpConfigDto>), StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> SaveSmtpConfig([FromBody] SaveEmailSmtpConfigDto dto, CancellationToken cancellationToken)
        {
            if (!ModelState.IsValid)
            {
                var errors = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).ToList();
                return BadRequest(ApiResponse<EmailSmtpConfigDto>.FailureResponse("Validation failed.", errors));
            }

            var saved = await _service.SaveSmtpConfigAsync(dto, cancellationToken);
            return Ok(ApiResponse<EmailSmtpConfigDto>.SuccessResponse(saved!, "SMTP configuration saved successfully."));
        }

        [HttpPost("ToggleSmtpConfigStatus")]
        [Authorize]
        [ProducesResponseType(typeof(ApiResponse<bool>), StatusCodes.Status200OK)]
        public async Task<IActionResult> ToggleSmtpConfigStatus([FromBody] ToggleSmtpConfigStatusDto dto, CancellationToken cancellationToken)
        {
            bool updated = await _service.ToggleSmtpConfigStatusAsync(dto, cancellationToken);
            return Ok(ApiResponse<bool>.SuccessResponse(updated, updated ? "SMTP status updated." : "SMTP configuration not found."));
        }
    }
}
