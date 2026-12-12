using AuxiliumSoftware.AuxiliumServices.API.Common.Authorisation.Enumerators;
using AuxiliumSoftware.AuxiliumServices.API.Common.ControllerBases;
using AuxiliumSoftware.AuxiliumServices.API.Models;
using AuxiliumSoftware.AuxiliumServices.API.Models.Case;
using AuxiliumSoftware.AuxiliumServices.Common.EntityFramework;
using AuxiliumSoftware.AuxiliumServices.Common.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AuxiliumSoftware.AuxiliumServices.API.Controllers;

[ApiController]
[Route("/api/v3/cases/{caseId:guid}")]
[Tags("Cases")]
public class SingleCasePeopleController : LoggedInControllerBase
{
    private readonly ICaseDocumentService _caseDocService;

    public SingleCasePeopleController(
        ISystemSettingsService systemSettingsService,
        IConfiguration configuration,
        AuxiliumDbContext db,
        IWebApplicationFirewallService waf,
        ILogger<SingleCasePeopleController> logger,
        ITotpService totpService,

        ICaseDocumentService caseDocService
        )
        : base(systemSettingsService, configuration, db, waf, logger, totpService)
    {
        _caseDocService = caseDocService;
    }

    #region ========================= CLIENTS =========================
    [HttpPost("clients")]
    [ProducesResponseType(typeof(SuccessResponseModel), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(FailureResponseModel), StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<SuccessResponseModel>> AddClientToCase(
        Guid caseId,
        [FromBody] AddPersonRequestModel request
    )
    {
        try
        {
            var (user, _, error) = await RequireCaseCapabilityAsync(
                caseId,
                CaseCapabilityEnum.ManageClients,
                "You don't have permission to add clients to this case"
            );
            if (error != null) return error;

            var target = await Db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == request.UserID);
            if (target == null)
            {
                return StatusCode(StatusCodes.Status400BadRequest, new FailureResponseModel { Detail = "That user does not exist" });
            }

            if (AccessPolicy.IsEligibleCaseWorker(target))
            {
                this.Logger.LogWarning(
                    "User {UserId} tried to add staff account {TargetId} as a client of case {CaseId}",
                    user!.Id, target.Id, caseId
                );
                return StatusCode(StatusCodes.Status400BadRequest, new FailureResponseModel
                {
                    Detail = "Staff accounts can't be added as clients"
                });
            }

            if (!user!.IsAdministrator && !user.IsCaseWorkerManager)
            {
                var actorId = user.Id;
                var alreadyActorsClient = await Db.CaseClients.AnyAsync(cc =>
                    cc.UserId == target.Id &&
                    Db.CaseWorkers.Any(cw => cw.CaseId == cc.CaseId && cw.UserId == actorId));

                if (!alreadyActorsClient)
                {
                    this.Logger.LogWarning(
                        "User {UserId} tried to add unrelated user {TargetId} as a client of case {CaseId}",
                        actorId, target.Id, caseId
                    );
                    return StatusCode(StatusCodes.Status403Forbidden, new FailureResponseModel
                    {
                        Detail = "You can only add people who are already clients on one of your cases. Ask a case worker manager to add anyone else."
                    });
                }
            }

            var isAlreadyClient = await Db.CaseClients.AnyAsync(cc => cc.CaseId == caseId && cc.UserId == request.UserID);
            if (isAlreadyClient)
            {
                return StatusCode(StatusCodes.Status409Conflict, new FailureResponseModel
                {
                    Detail = "Client is already added to this case"
                });
            }

            await _caseDocService.AddClientAsync(
                caseId: caseId,
                userId: request.UserID,
                actorUserId: user!.Id
            );

            this.Logger.LogInformation(
                "Added client {ClientId} to case {CaseId} by user {UserId}",
                request.UserID, caseId, user.Id
            );

            return StatusCode(StatusCodes.Status201Created, new SuccessResponseModel());
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed to add client to case {CaseId}", caseId);
            return StatusCode(StatusCodes.Status500InternalServerError, new FailureResponseModel { Detail = "Failed to add client" });
        }
    }

    [HttpDelete("clients/{clientId:guid}")]
    [ProducesResponseType(typeof(SuccessResponseModel), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<SuccessResponseModel>> RemoveClientFromCase(
        Guid caseId,
        Guid clientId
    )
    {
        try
        {
            var (user, _, error) = await RequireCaseCapabilityAsync(
                caseId,
                CaseCapabilityEnum.ManageClients,
                "You don't have permission to remove clients from this case"
            );
            if (error != null) return error;

            var isClient = await Db.CaseClients.AnyAsync(cc => cc.CaseId == caseId && cc.UserId == clientId);
            if (!isClient)
            {
                return StatusCode(StatusCodes.Status404NotFound, new FailureResponseModel { Detail = "That user is not a client on this case" });
            }

            await _caseDocService.RemoveClientAsync(
                caseId: caseId,
                userId: clientId,
                actorUserId: user!.Id
            );

            this.Logger.LogInformation(
                "Removed client {ClientId} from case {CaseId} by user {UserId}",
                clientId, caseId, user.Id
            );

            return StatusCode(StatusCodes.Status200OK, new SuccessResponseModel());
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed to remove client from case {CaseId}", caseId);
            return StatusCode(StatusCodes.Status500InternalServerError, new FailureResponseModel { Detail = "Failed to remove client" });
        }
    }
    #endregion

    #region ========================= WORKERS =========================
    [HttpPost("workers")]
    [ProducesResponseType(typeof(SuccessResponseModel), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(FailureResponseModel), StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<SuccessResponseModel>> AddWorkerToCase(
        Guid caseId,
        [FromBody] AddPersonRequestModel request
    )
    {
        try
        {
            var (user, _, error) = await RequireCaseCapabilityAsync(
                caseId,
                CaseCapabilityEnum.ManageWorkers,
                "You don't have permission to add workers to this case"
            );
            if (error != null) return error;

            var target = await Db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == request.UserID);
            if (target == null)
            {
                return StatusCode(StatusCodes.Status400BadRequest, new FailureResponseModel { Detail = "That user does not exist" });
            }

            if (!AccessPolicy.IsEligibleCaseWorker(target))
            {
                return StatusCode(StatusCodes.Status400BadRequest, new FailureResponseModel
                {
                    Detail = "Only case workers, case worker managers, or administrators can be assigned as workers"
                });
            }

            var isAlreadyWorker = await Db.CaseWorkers.AnyAsync(cw => cw.CaseId == caseId && cw.UserId == request.UserID);
            if (isAlreadyWorker)
            {
                return StatusCode(StatusCodes.Status409Conflict, new FailureResponseModel
                {
                    Detail = "Worker is already added to this case"
                });
            }

            await _caseDocService.AddWorkerAsync(
                caseId: caseId,
                userId: request.UserID,
                actorUserId: user!.Id
            );

            this.Logger.LogInformation(
                "Added worker {WorkerId} to case {CaseId} by user {UserId}",
                request.UserID, caseId, user.Id
            );

            return StatusCode(StatusCodes.Status201Created, new SuccessResponseModel());
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed to add worker to case {CaseId}", caseId);
            return StatusCode(StatusCodes.Status500InternalServerError, new FailureResponseModel { Detail = "Failed to add worker" });
        }
    }

    [HttpDelete("workers/{workerId:guid}")]
    [ProducesResponseType(typeof(SuccessResponseModel), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<SuccessResponseModel>> RemoveWorkerFromCase(
        Guid caseId,
        Guid workerId
    )
    {
        try
        {
            var (user, _, error) = await RequireCaseCapabilityAsync(
                caseId,
                CaseCapabilityEnum.ManageWorkers,
                "You don't have permission to remove workers from this case"
            );
            if (error != null) return error;

            var isWorker = await Db.CaseWorkers.AnyAsync(cw => cw.CaseId == caseId && cw.UserId == workerId);
            if (!isWorker)
            {
                return StatusCode(StatusCodes.Status404NotFound, new FailureResponseModel { Detail = "That user is not a worker on this case" });
            }

            await _caseDocService.RemoveWorkerAsync(
                caseId: caseId,
                userId: workerId,
                actorUserId: user!.Id
            );

            this.Logger.LogInformation(
                "Removed worker {WorkerId} from case {CaseId} by user {UserId}",
                workerId, caseId, user.Id
            );

            return StatusCode(StatusCodes.Status200OK, new SuccessResponseModel());
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed to remove worker from case {CaseId}", caseId);
            return StatusCode(StatusCodes.Status500InternalServerError, new FailureResponseModel { Detail = "Failed to remove worker" });
        }
    }
    #endregion
}
