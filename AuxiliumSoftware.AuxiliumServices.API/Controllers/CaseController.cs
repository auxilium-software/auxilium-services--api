using AuxiliumSoftware.AuxiliumServices.API.Common.Authorisation.Enumerators;
using AuxiliumSoftware.AuxiliumServices.API.Common.ControllerBases;
using AuxiliumSoftware.AuxiliumServices.API.Common.Utilities;
using AuxiliumSoftware.AuxiliumServices.API.Models;
using AuxiliumSoftware.AuxiliumServices.API.Models.Case;
using AuxiliumSoftware.AuxiliumServices.Common.EntityFramework;
using AuxiliumSoftware.AuxiliumServices.Common.EntityFramework.EntityModels;
using AuxiliumSoftware.AuxiliumServices.Common.EntityFramework.Enumerators;
using AuxiliumSoftware.AuxiliumServices.Common.Enumerators;
using AuxiliumSoftware.AuxiliumServices.Common.Services;
using AuxiliumSoftware.AuxiliumServices.Common.Utilities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AuxiliumSoftware.AuxiliumServices.API.Controllers;

[ApiController]
[Route("/api/v3/cases")]
[Tags("Cases")]
[Authorize]
public class CaseController : LoggedInControllerBase
{
    private const int MaxPageSize = 100;

    private readonly ICaseDocumentService _caseDocService;

    public CaseController(
        ISystemSettingsService systemSettingsService,
        IConfiguration configuration,
        AuxiliumDbContext db,
        IWebApplicationFirewallService waf,
        ILogger<CaseController> logger,
        ITotpService totpService,

        ICaseDocumentService caseDocService
        )
        : base(systemSettingsService, configuration, db, waf, logger, totpService)
    {
        _caseDocService = caseDocService;
    }

    [HttpPost("")]
    [ProducesResponseType(typeof(CaseResponseModel), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<CaseResponseModel>> CreateCase(
        [FromBody] CaseCreationRequestModel request)
    {
        try
        {
            var (user, error) = await GetCurrentUserAsync();
            if (error != null) return error;

            var createdAsWorker = request.CreatedAs == CaseCreatorRoleEnum.Worker;

            if (createdAsWorker && !AccessPolicy.IsEligibleCaseWorker(user!))
            {
                this.Logger.LogWarning("User {UserId} attempted to create a case as a worker without being staff", user!.Id);
                return StatusCode(StatusCodes.Status403Forbidden, new FailureResponseModel
                {
                    Detail = "Only case workers, case worker managers, or administrators can create a case as its worker"
                });
            }

            var now = DateTime.UtcNow;

            var caseEntity = new CaseEntityModel
            {
                Id = Guid.NewGuid(),
                Title = request.Title,
                Description = request.Description ?? string.Empty,
                Status = CaseStatusEnum.Open,
                Sensitivity = CaseSensitivityEnum.Confidential,
                CreatedByUserId = user!.Id,
                CreatedAtUtc = now,
                LastUpdatedAtUtc = now,
                LastUpdatedByUserId = user.Id
            };

            //TODO: don't use EF directly here
            Db.Cases.Add(caseEntity);

            var clients = new List<CaseClientEntityModel>();
            var workers = new List<CaseWorkerEntityModel>();

            if (createdAsWorker)
            {
                var workerAssignment = new CaseWorkerEntityModel
                {
                    Id = UUIDUtilities.GenerateV5(DatabaseObjectTypeEnum.Case_Worker),
                    CaseId = caseEntity.Id,
                    UserId = user.Id,
                    CreatedByUserId = user.Id,
                    CreatedAtUtc = now
                };
                Db.CaseWorkers.Add(workerAssignment);
                workers.Add(workerAssignment);
            }
            else
            {
                var clientAssignment = new CaseClientEntityModel
                {
                    Id = UUIDUtilities.GenerateV5(DatabaseObjectTypeEnum.Case_Client),
                    CaseId = caseEntity.Id,
                    UserId = user.Id,
                    CreatedByUserId = user.Id,
                    CreatedAtUtc = now
                };
                Db.CaseClients.Add(clientAssignment);
                clients.Add(clientAssignment);
            }

            await this._caseDocService.WriteToAuditLog(
                actorUserId: user.Id,
                caseId: caseEntity.Id,
                entityType: CaseEntityTypeEnum.Case,
                actionType: AuditLogActionTypeEnum.Creation
            );
            await this._caseDocService.WriteToAuditLog(
                actorUserId: user.Id,
                caseId: caseEntity.Id,
                entityType: createdAsWorker ? CaseEntityTypeEnum.Case_Worker : CaseEntityTypeEnum.Case_Client,
                actionType: AuditLogActionTypeEnum.Assignment,
                entityId: user.Id
            );

            await Db.SaveChangesAsync();

            this.Logger.LogInformation("Created case {CaseId} by user {UserId}", caseEntity.Id, user.Id);

            caseEntity.Clients = clients;
            caseEntity.Workers = workers;

            var access = AccessPolicy.GetCaseAccess(user, caseEntity);
            var response = ControllerUtilities.CaseMapToCaseResponseModel(caseEntity, access);

            return StatusCode(StatusCodes.Status201Created, response);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed to create case");
            return StatusCode(StatusCodes.Status500InternalServerError, new FailureResponseModel { Detail = "Failed to create case" });
        }
    }

    [HttpGet("mine")]
    [ProducesResponseType(typeof(PaginatedCasesResponseModel), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<PaginatedCasesResponseModel>> GetMyCases(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? sortBy = "createdAt",
        [FromQuery] string? sortOrder = "desc")
    {
        try
        {
            var (user, error) = await GetCurrentUserAsync();
            if (error != null) return error;

            var query = Db.Cases.Where(c => c.Clients!.Any(cl => cl.UserId == user!.Id));

            return StatusCode(StatusCodes.Status200OK, await BuildPageAsync(query, user!, page, pageSize, sortBy, sortOrder));
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed to fetch my cases");
            return StatusCode(StatusCodes.Status500InternalServerError, new FailureResponseModel { Detail = "Failed to fetch cases" });
        }
    }

    [HttpGet("assigned")]
    [ProducesResponseType(typeof(PaginatedCasesResponseModel), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<PaginatedCasesResponseModel>> GetAssignedCases(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? sortBy = "createdAt",
        [FromQuery] string? sortOrder = "desc")
    {
        try
        {
            var (user, error) = await GetCurrentUserAsync();
            if (error != null) return error;

            var query = Db.Cases.Where(c => c.Workers!.Any(w => w.UserId == user!.Id));

            return StatusCode(StatusCodes.Status200OK, await BuildPageAsync(query, user!, page, pageSize, sortBy, sortOrder));
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed to fetch assigned cases");
            return StatusCode(StatusCodes.Status500InternalServerError, new FailureResponseModel { Detail = "Failed to fetch cases" });
        }
    }

    [HttpGet("")]
    [ProducesResponseType(typeof(PaginatedCasesResponseModel), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<PaginatedCasesResponseModel>> SearchCases(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? sortBy = "createdAt",
        [FromQuery] string? sortOrder = "desc",
        [FromQuery] string? status = null,
        [FromQuery] string? search = null,
        [FromQuery] Guid? clientId = null,
        [FromQuery] Guid? workerId = null
        )
    {
        try
        {
            var (user, error) = await GetCurrentUserAsync();
            if (error != null) return error;

            IQueryable<CaseEntityModel> query = Db.Cases;

            if (!string.IsNullOrEmpty(status)
                && Enum.TryParse<CaseStatusEnum>(status, ignoreCase: true, out var statusEnum))
            {
                query = query.Where(c => c.Status == statusEnum);
            }

            if (!string.IsNullOrEmpty(search))
            {
                query = query.Where(c =>
                    (c.CustomReference ?? "").Contains(search) ||
                    (c.Title ?? "").Contains(search) ||
                    (c.Description ?? "").Contains(search));
            }

            if (clientId.HasValue)
            {
                var clientIdValue = clientId.Value;
                query = query.Where(c => c.Clients!.Any(cl => cl.UserId == clientIdValue));
            }

            if (workerId.HasValue)
            {
                var workerIdValue = workerId.Value;
                query = query.Where(c => c.Workers!.Any(w => w.UserId == workerIdValue));
            }

            return StatusCode(StatusCodes.Status200OK, await BuildPageAsync(query, user!, page, pageSize, sortBy, sortOrder));
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed to search cases");
            return StatusCode(StatusCodes.Status500InternalServerError, new FailureResponseModel { Detail = "Failed to fetch cases" });
        }
    }

    private async Task<PaginatedCasesResponseModel> BuildPageAsync(
        IQueryable<CaseEntityModel> query,
        UserEntityModel user,
        int page,
        int pageSize,
        string? sortBy,
        string? sortOrder
    )
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);

        query = AccessPolicy.WhereViewerHas(query, user, CaseCapabilityEnum.ViewSummary);
        query = ControllerUtilities.ApplySortingForCases(query, sortBy, sortOrder);

        var total = await query.CountAsync();
        var totalPages = (int)Math.Ceiling(total / (double)pageSize);

        var cases = await query
            .Include(c => c.Clients!)
                .ThenInclude(cl => cl.User)
            .Include(c => c.Workers)
            .Include(c => c.Files)
            .Include(c => c.Messages)
            .Include(c => c.Todos)
            .Include(c => c.AdditionalProperties)
            .AsSplitQuery()
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        var accessByCase = cases.ToDictionary(c => c.Id, c => AccessPolicy.GetCaseAccess(user, c));

        var internalCaseIds = accessByCase
            .Where(kv => kv.Value.Has(CaseCapabilityEnum.ViewInternalDetail))
            .Select(kv => kv.Key)
            .ToList();

        var eventsByCase = (await Db.Log_CaseModificationEvents
                .Where(e => internalCaseIds.Contains(e.CaseId)
                    && (e.EntityType == CaseEntityTypeEnum.Case_Client || e.EntityType == CaseEntityTypeEnum.Case_Worker)
                    && (e.Action == AuditLogActionTypeEnum.Assignment || e.Action == AuditLogActionTypeEnum.Unassignment))
                .ToListAsync())
            .GroupBy(e => e.CaseId)
            .ToDictionary(g => g.Key, g => g.AsEnumerable());

        var caseResponses = cases
            .Select(c => ControllerUtilities.CaseMapToCaseResponseModel(
                c,
                accessByCase[c.Id],
                eventsByCase.TryGetValue(c.Id, out var evs) ? evs : null))
            .ToList();

        return new PaginatedCasesResponseModel
        {
            Cases = caseResponses,
            Total = total,
            Page = page,
            PerPage = pageSize,
            TotalPages = totalPages,
            HasMore = page < totalPages
        };
    }
}
