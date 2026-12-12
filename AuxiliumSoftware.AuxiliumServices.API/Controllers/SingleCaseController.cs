using AuxiliumSoftware.AuxiliumServices.API.Common.Authorisation.Enumerators;
using AuxiliumSoftware.AuxiliumServices.API.Common.ControllerBases;
using AuxiliumSoftware.AuxiliumServices.API.Common.Utilities;
using AuxiliumSoftware.AuxiliumServices.API.Models;
using AuxiliumSoftware.AuxiliumServices.API.Models.Case;
using AuxiliumSoftware.AuxiliumServices.API.Models.File;
using AuxiliumSoftware.AuxiliumServices.Common.EntityFramework;
using AuxiliumSoftware.AuxiliumServices.Common.EntityFramework.Enumerators;
using AuxiliumSoftware.AuxiliumServices.Common.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AuxiliumSoftware.AuxiliumServices.API.Controllers
{
    [ApiController]
    [Route("/api/v3/cases/{caseId:guid}")]
    [Tags("Cases")]
    [Authorize]
    public class SingleCaseController : LoggedInControllerBase
    {
        private readonly ICaseDocumentService _caseDocService;
        private readonly IFileDocumentService _fileService;
        private readonly IDataEnumeratorService _dataEnumeratorService;

        public SingleCaseController(
            ISystemSettingsService systemSettingsService,
            IConfiguration configuration,
            AuxiliumDbContext db,
            IWebApplicationFirewallService waf,
            ILogger<SingleCaseController> logger,
            ITotpService totpService,

            ICaseDocumentService caseDocService,
            IFileDocumentService fileService,
            IDataEnumeratorService dataEnumeratorService
            )
            : base(systemSettingsService, configuration, db, waf, logger, totpService)
        {
            _caseDocService = caseDocService;
            _fileService = fileService;
            _dataEnumeratorService = dataEnumeratorService;
        }








        [HttpGet("")]
        [ProducesResponseType(typeof(CaseResponseModel), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<CaseResponseModel>> GetCaseById(Guid caseId)
        {
            try
            {
                var (user, access, error) = await RequireCaseCapabilityAsync(
                    caseId,
                    CaseCapabilityEnum.ViewSummary,
                    "You don't have permission to view this case"
                );
                if (error != null) return error;

                var caseEntity = await Db.Cases
                    .Include(c => c.Clients!)
                        .ThenInclude(cl => cl.User)
                    .Include(c => c.Workers)
                    .Include(c => c.Files)
                    .Include(c => c.Messages)
                    .Include(c => c.Todos)
                    .Include(c => c.TimelineEntries)
                    .Include(c => c.AdditionalProperties)
                    .AsSplitQuery()
                    .FirstOrDefaultAsync(c => c.Id == caseId);

                if (caseEntity == null)
                {
                    return StatusCode(StatusCodes.Status404NotFound, new FailureResponseModel { Detail = "Case not found" });
                }

                var auditLog = access!.Has(CaseCapabilityEnum.ViewInternalDetail)
                    ? await Db.Log_CaseModificationEvents
                        .Where(a => a.CaseId == caseEntity.Id
                            && (a.EntityType == CaseEntityTypeEnum.Case_Client || a.EntityType == CaseEntityTypeEnum.Case_Worker)
                            && (a.Action == AuditLogActionTypeEnum.Assignment || a.Action == AuditLogActionTypeEnum.Unassignment))
                        .ToListAsync()
                    : null;

                var response = ControllerUtilities.CaseMapToCaseResponseModel(caseEntity, access, auditLog);
                await ControllerUtilities.EnrichEnumPropertiesAsync(response.AdditionalProperties, _dataEnumeratorService, user!.LanguagePreference);
                return StatusCode(StatusCodes.Status200OK, response);
            }
            catch (Exception ex)
            {
                this.Logger.LogError(ex, "Failed to fetch case {CaseId}", caseId);
                return StatusCode(StatusCodes.Status500InternalServerError, new FailureResponseModel { Detail = "Failed to fetch case" });
            }
        }

        [HttpPatch("")]
        [ProducesResponseType(typeof(CaseResponseModel), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<CaseResponseModel>> UpdateCase(
            Guid caseId,
            [FromBody] CaseUpdateRequestModel request
        )
        {
            try
            {
                var (user, _, error) = await RequireCaseCapabilityAsync(
                    caseId,
                    CaseCapabilityEnum.EditCase,
                    "Only case workers can update cases"
                );
                if (error != null) return error;

                var caseEntity = await Db.Cases
                    .Include(c => c.Clients!)
                        .ThenInclude(cl => cl.User)
                    .Include(c => c.Workers)
                    .FirstOrDefaultAsync(c => c.Id == caseId);

                if (caseEntity == null)
                {
                    return StatusCode(StatusCodes.Status404NotFound, new FailureResponseModel { Detail = "Case not found" });
                }

                // apply updates
                if (request.CustomReference != null)
                    caseEntity.CustomReference = string.IsNullOrWhiteSpace(request.CustomReference) ? null : request.CustomReference.Trim();

                if (request.Title != null)
                    caseEntity.Title = request.Title;

                if (request.Description != null)
                    caseEntity.Description = request.Description;

                if (request.Status != null)
                    caseEntity.Status = request.Status ?? CaseStatusEnum.Open;

                if (request.Sensitivity != null)
                    caseEntity.Sensitivity = request.Sensitivity ?? CaseSensitivityEnum.Confidential;

                caseEntity.LastUpdatedAtUtc = DateTime.UtcNow;
                caseEntity.LastUpdatedByUserId = user!.Id;

                //TODO: don't use EF directly here
                await Db.SaveChangesAsync();

                this.Logger.LogInformation("Updated case {CaseId} by user {UserId}", caseId, user.Id);

                // reload relationships
                await Db.Entry(caseEntity).Collection(c => c.Files!).LoadAsync();
                await Db.Entry(caseEntity).Collection(c => c.Messages!).LoadAsync();
                await Db.Entry(caseEntity).Collection(c => c.Todos!).LoadAsync();
                await Db.Entry(caseEntity).Collection(c => c.AdditionalProperties!).LoadAsync();
                await Db.Entry(caseEntity).Collection(c => c.TimelineEntries!).LoadAsync();

                var updatedAccess = AccessPolicy.GetCaseAccess(user!, caseEntity);
                var response = ControllerUtilities.CaseMapToCaseResponseModel(caseEntity, updatedAccess);
                await ControllerUtilities.EnrichEnumPropertiesAsync(response.AdditionalProperties, _dataEnumeratorService, user!.LanguagePreference);
                return StatusCode(StatusCodes.Status200OK, response);
            }
            catch (Exception ex)
            {
                this.Logger.LogError(ex, "Failed to update case {CaseId}", caseId);
                return StatusCode(StatusCodes.Status500InternalServerError, new FailureResponseModel { Detail = "Failed to update case" });
            }
        }
    }
}
