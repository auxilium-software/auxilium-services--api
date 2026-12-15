using AuxiliumSoftware.AuxiliumServices.API.Common.ControllerBases;
using AuxiliumSoftware.AuxiliumServices.API.Models;
using AuxiliumSoftware.AuxiliumServices.API.Models.CaseDeletion;
using AuxiliumSoftware.AuxiliumServices.Common.DataTransferObjects;
using AuxiliumSoftware.AuxiliumServices.Common.EntityFramework;
using AuxiliumSoftware.AuxiliumServices.Common.Enumerators;
using AuxiliumSoftware.AuxiliumServices.Common.Exceptions;
using AuxiliumSoftware.AuxiliumServices.Common.Services;
using Microsoft.AspNetCore.Mvc;

namespace AuxiliumSoftware.AuxiliumServices.API.Controllers
{
    [ApiController]
    [Route("/api/v3/cases/{caseId:guid}")]
    [Tags("Cases")]
    public class SingleCaseDeletionController : LoggedInControllerBase
    {
        private readonly ICaseDeletionService _caseDeletionService;

        public SingleCaseDeletionController(
            ISystemSettingsService systemSettingsService,
            IConfiguration configuration,
            AuxiliumDbContext db,
            IWebApplicationFirewallService waf,
            ILogger<SingleCaseDeletionController> logger,
            ITotpService totpService,
            ICaseDeletionService caseDeletionService
            )
            : base(systemSettingsService, configuration, db, waf, logger, totpService)
        {
            _caseDeletionService = caseDeletionService;
        }





        [HttpDelete("")]
        [ProducesResponseType(typeof(CasePendingDeletionResponseModel), StatusCodes.Status202Accepted)]
        [ProducesResponseType(typeof(CaseDeletionSuccessResponseModel), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> DeleteCase(
            Guid caseId,
            [FromBody] CaseDeletionRequestModel request,
            CancellationToken ct
        )
        {
            try
            {
                var (user, error) = await GetCurrentUserAsync();
                if (error != null) return error;

                var adminError = await this.RequireAdminAsync();
                if (adminError != null) return adminError;

                var totpError = await RequireTotpAsync(user!.Id);
                if (totpError != null) return totpError;

                if (request.Mode == CaseDeletionModeEnum.Immediate)
                {
                    CaseDeletionResultDTO result = await _caseDeletionService.DeleteNowAsync(caseId, request.Justification, user.Id, ct);
                    return StatusCode(StatusCodes.Status200OK, ToDeletedResponseModel(result));
                }

                CaseDeletionRequestDTO pending = await _caseDeletionService.ScheduleAsync(caseId, request.Justification ?? string.Empty, user.Id, ct);
                return StatusCode(StatusCodes.Status202Accepted, ToPendingResponseModel(pending));
            }
            catch (CaseDeletionRejectedException ex)
            {
                return Rejected(ex);
            }
            catch (Exception ex)
            {
                this.Logger.LogError(ex, "Failed to delete case {CaseId}", caseId);
                return StatusCode(StatusCodes.Status500InternalServerError, new FailureResponseModel
                {
                    Detail = "Failed to delete the case. Nothing has been changed."
                });
            }
        }

        [HttpGet("deletion")]
        [ProducesResponseType(typeof(CasePendingDeletionResponseModel), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<CasePendingDeletionResponseModel>> GetPendingDeletion(
            Guid caseId,
            CancellationToken ct
        )
        {
            try
            {
                var (user, error) = await GetCurrentUserAsync();
                if (error != null) return error;

                var adminError = await this.RequireAdminAsync();
                if (adminError != null) return adminError;

                CaseDeletionRequestDTO? pending = await _caseDeletionService.GetPendingAsync(caseId, ct);
                if (pending == null)
                {
                    return StatusCode(StatusCodes.Status404NotFound, new FailureResponseModel { Detail = "This case isn't due to be deleted." });
                }

                return StatusCode(StatusCodes.Status200OK, ToPendingResponseModel(pending));
            }
            catch (Exception ex)
            {
                this.Logger.LogError(ex, "Failed to load pending deletion for case {CaseId}", caseId);
                return StatusCode(StatusCodes.Status500InternalServerError, new FailureResponseModel { Detail = "Failed to load the pending deletion" });
            }
        }

        [HttpDelete("deletion")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> RestoreCase(
            Guid caseId,
            CancellationToken ct
        )
        {
            try
            {
                var (user, error) = await GetCurrentUserAsync();
                if (error != null) return error;

                var adminError = await this.RequireAdminAsync();
                if (adminError != null) return adminError;

                await _caseDeletionService.CancelAsync(caseId, user!.Id, ct);
                return StatusCode(StatusCodes.Status204NoContent);
            }
            catch (CaseDeletionRejectedException ex)
            {
                return Rejected(ex);
            }
            catch (Exception ex)
            {
                this.Logger.LogError(ex, "Failed to restore case {CaseId}", caseId);
                return StatusCode(StatusCodes.Status500InternalServerError, new FailureResponseModel { Detail = "Failed to restore the case" });
            }
        }





        internal static CasePendingDeletionResponseModel ToPendingResponseModel(CaseDeletionRequestDTO pending) => new()
        {
            CaseId = pending.CaseId,
            Title = pending.Title,
            CustomReference = pending.CustomReference,
            RequestedAtUtc = pending.RequestedAtUtc,
            RequestedByUserId = pending.RequestedByUserId,
            ScheduledForUtc = pending.ScheduledForUtc,
            Justification = pending.Justification,
        };

        private static CaseDeletionSuccessResponseModel ToDeletedResponseModel(CaseDeletionResultDTO result) => new()
        {
            DeletionEventId = result.DeletionEventId,
            CaseId = result.CaseId,
            MergedCasesDeleted = result.MergedCasesDeleted,
            FilesDeleted = result.FilesDeleted,
            MessagesDeleted = result.MessagesDeleted,
            TodosDeleted = result.TodosDeleted,
            TimelineEntriesDeleted = result.TimelineEntriesDeleted,
            AdditionalPropertiesDeleted = result.AdditionalPropertiesDeleted,
            ClientsUnassigned = result.ClientsUnassigned,
            WorkersUnassigned = result.WorkersUnassigned,
            CalendarEventsDeleted = result.CalendarEventsDeleted,
            FileContentsNotRemoved = result.FileContentsNotRemoved,
        };

        private ObjectResult Rejected(CaseDeletionRejectedException ex)
        {
            var status = ex.Reason switch
            {
                CaseDeletionRejectionReasonEnum.NotFound => StatusCodes.Status404NotFound,
                CaseDeletionRejectionReasonEnum.Conflict => StatusCodes.Status409Conflict,
                _ => StatusCodes.Status400BadRequest,
            };

            return StatusCode(status, new FailureResponseModel { Detail = ex.Message });
        }
    }
}
