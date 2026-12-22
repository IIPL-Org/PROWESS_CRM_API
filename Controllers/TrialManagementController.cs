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
    [Authorize]
    public class TrialManagementController : ControllerBase
    {
        private readonly ITrialRegistrationService _trialService;
        private readonly ILogger<TrialManagementController> _logger;

        public TrialManagementController(
            ITrialRegistrationService trialService,
            ILogger<TrialManagementController> logger)
        {
            _trialService = trialService;
            _logger = logger;
        }

        private int ResolveActorUserId(int providedUserId)
        {
            var claim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (int.TryParse(claim, out int tokenUserId) && tokenUserId > 0)
            {
                return tokenUserId;
            }
            return providedUserId > 0 ? providedUserId : 1;
        }

        [HttpGet("Search")]
        [ProducesResponseType(typeof(ApiResponse<TrialManagementPagedResultDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Search([FromQuery] TrialManagementFilterDto filter, CancellationToken cancellationToken)
        {
            var result = await _trialService.SearchTrialsAsync(filter, cancellationToken);
            return Ok(ApiResponse<TrialManagementPagedResultDto>.SuccessResponse(result));
        }

        [HttpGet("GetById/{trialId:int}")]
        [ProducesResponseType(typeof(ApiResponse<TrialDetailDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResponse<TrialDetailDto>), StatusCodes.Status404NotFound)]
        public async Task<IActionResult> GetById(int trialId, CancellationToken cancellationToken)
        {
            var detail = await _trialService.GetTrialByIdAsync(trialId, cancellationToken);
            if (detail == null)
            {
                return NotFound(ApiResponse<TrialDetailDto>.FailureResponse($"Trial ID {trialId} not found."));
            }
            return Ok(ApiResponse<TrialDetailDto>.SuccessResponse(detail));
        }

        [HttpPost("Approve")]
        [ProducesResponseType(typeof(ApiResponse<bool>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Approve([FromBody] TrialActionRequestDto dto, CancellationToken cancellationToken)
        {
            dto.ActorUserId = ResolveActorUserId(dto.ActorUserId);
            try
            {
                var ok = await _trialService.ApproveTrialAsync(dto, cancellationToken);
                return Ok(ApiResponse<bool>.SuccessResponse(ok, "Trial approved successfully."));
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(ApiResponse<bool>.FailureResponse(ex.Message));
            }
        }

        [HttpPost("Reject")]
        [ProducesResponseType(typeof(ApiResponse<bool>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Reject([FromBody] TrialActionRequestDto dto, CancellationToken cancellationToken)
        {
            dto.ActorUserId = ResolveActorUserId(dto.ActorUserId);
            try
            {
                var ok = await _trialService.RejectTrialAsync(dto, cancellationToken);
                return Ok(ApiResponse<bool>.SuccessResponse(ok, "Trial rejected."));
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(ApiResponse<bool>.FailureResponse(ex.Message));
            }
        }

        [HttpPost("Activate")]
        [ProducesResponseType(typeof(ApiResponse<TrialManagementRowDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Activate([FromBody] TrialActionRequestDto dto, CancellationToken cancellationToken)
        {
            dto.ActorUserId = ResolveActorUserId(dto.ActorUserId);
            try
            {
                var updated = await _trialService.ActivateTrialAsync(dto, cancellationToken);
                return Ok(ApiResponse<TrialManagementRowDto>.SuccessResponse(updated, "Trial activated and mapped to dummy database."));
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(ApiResponse<TrialManagementRowDto>.FailureResponse(ex.Message));
            }
        }

        [HttpPost("Suspend")]
        [ProducesResponseType(typeof(ApiResponse<bool>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Suspend([FromBody] TrialActionRequestDto dto, [FromQuery] bool suspend = true, CancellationToken cancellationToken = default)
        {
            dto.ActorUserId = ResolveActorUserId(dto.ActorUserId);
            try
            {
                var ok = await _trialService.SuspendOrReactivateTrialAsync(dto, suspend, cancellationToken);
                return Ok(ApiResponse<bool>.SuccessResponse(ok, suspend ? "Trial suspended." : "Trial reactivated."));
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(ApiResponse<bool>.FailureResponse(ex.Message));
            }
        }

        [HttpPost("ConvertToPaid")]
        [ProducesResponseType(typeof(ApiResponse<ConvertTrialToPaidResponseDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> ConvertToPaid([FromBody] ConvertTrialToPaidRequestDto dto, CancellationToken cancellationToken)
        {
            if (!ModelState.IsValid)
            {
                var errors = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).ToList();
                return BadRequest(ApiResponse<ConvertTrialToPaidResponseDto>.FailureResponse("Validation failed.", errors));
            }

            dto.ActorUserId = ResolveActorUserId(dto.ActorUserId);
            try
            {
                var result = await _trialService.ConvertToPaidAsync(dto, cancellationToken);
                return Ok(ApiResponse<ConvertTrialToPaidResponseDto>.SuccessResponse(result, result.Message));
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(ApiResponse<ConvertTrialToPaidResponseDto>.FailureResponse(ex.Message));
            }
        }

        [HttpGet("GetAllProductDatabaseMappings")]
        [ProducesResponseType(typeof(ApiResponse<IEnumerable<ProductDatabaseConfigDto>>), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetAllProductDatabaseMappings(CancellationToken cancellationToken)
        {
            var mappings = await _trialService.GetAllProductDatabaseMappingsAsync(cancellationToken);
            return Ok(ApiResponse<IEnumerable<ProductDatabaseConfigDto>>.SuccessResponse(mappings));
        }

        [HttpGet("GetProductDatabaseMapping/{productId:int}")]
        [ProducesResponseType(typeof(ApiResponse<ProductDatabaseConfigDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetProductDatabaseMapping(int productId, CancellationToken cancellationToken)
        {
            var mapping = await _trialService.GetProductDatabaseMappingAsync(productId, cancellationToken);
            if (mapping == null)
            {
                return NotFound(ApiResponse<ProductDatabaseConfigDto>.FailureResponse($"Product ID {productId} not found."));
            }
            return Ok(ApiResponse<ProductDatabaseConfigDto>.SuccessResponse(mapping));
        }

        [HttpPost("UpdateProductDatabaseMapping")]
        [ProducesResponseType(typeof(ApiResponse<ProductDatabaseConfigDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> UpdateProductDatabaseMapping([FromBody] UpdateProductDatabaseConfigDto dto, CancellationToken cancellationToken)
        {
            if (!ModelState.IsValid)
            {
                var errors = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).ToList();
                return BadRequest(ApiResponse<ProductDatabaseConfigDto>.FailureResponse("Validation failed.", errors));
            }

            var updated = await _trialService.UpdateProductDatabaseMappingAsync(dto, cancellationToken);
            return Ok(ApiResponse<ProductDatabaseConfigDto>.SuccessResponse(updated, "Product trial database mapping updated."));
        }
    }
}
