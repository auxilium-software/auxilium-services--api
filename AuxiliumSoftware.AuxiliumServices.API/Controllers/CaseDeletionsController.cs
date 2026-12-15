using AuxiliumSoftware.AuxiliumServices.API.Common.ControllerBases;
using AuxiliumSoftware.AuxiliumServices.API.Models;
using AuxiliumSoftware.AuxiliumServices.API.Models.CaseDeletion;
using AuxiliumSoftware.AuxiliumServices.Common.DataTransferObjects;
using AuxiliumSoftware.AuxiliumServices.Common.EntityFramework;
using AuxiliumSoftware.AuxiliumServices.Common.Services;
using Microsoft.AspNetCore.Mvc;

namespace AuxiliumSoftware.AuxiliumServices.API.Controllers
{
    [ApiController]
    [Route("/api/v3/cases/pending_deletions")]
    [Tags("Cases")]
    public class CaseDeletionsController : LoggedInControllerBase
    {
        private readonly ICaseDeletionService _caseDeletionService;

        public CaseDeletionsController(
            ISystemSettingsService systemSettingsService,
            IConfiguration configuration,
            AuxiliumDbContext db,
            IWebApplicationFirewallService waf,
            ILogger<CaseDeletionsController> logger,
            ITotpService totpService,
            ICaseDeletionService caseDeletionService
            )
            : base(systemSettingsService, configuration, db, waf, logger, totpService)
        {
            _caseDeletionService = caseDeletionService;
        }

        [HttpGet("")]
        [ProducesResponseType(typeof(List<CasePendingDeletionResponseModel>), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<List<CasePendingDeletionResponseModel>>> ListPendingDeletions(CancellationToken ct)
        {
            try
            {
                var (user, error) = await GetCurrentUserAsync();
                if (error != null) return error;

                var adminError = await this.RequireAdminAsync();
                if (adminError != null) return adminError;

                List<CaseDeletionRequestDTO> pending = await _caseDeletionService.ListPendingAsync(ct);
                return StatusCode(StatusCodes.Status200OK, pending.Select(p => SingleCaseDeletionController.ToPendingResponseModel(p)).ToList());
            }
            catch (Exception ex)
            {
                this.Logger.LogError(ex, "Failed to list pending case deletions");
                return StatusCode(StatusCodes.Status500InternalServerError, new FailureResponseModel { Detail = "Failed to list pending case deletions" });
            }
        }
    }
}
