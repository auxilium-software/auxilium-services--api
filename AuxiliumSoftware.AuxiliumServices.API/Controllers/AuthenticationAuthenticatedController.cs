using AuxiliumSoftware.AuxiliumServices.API.Common.ControllerBases;
using AuxiliumSoftware.AuxiliumServices.API.Models;
using AuxiliumSoftware.AuxiliumServices.API.Models.UserLogin;
using AuxiliumSoftware.AuxiliumServices.Common.EntityFramework;
using AuxiliumSoftware.AuxiliumServices.Common.Services;
using AuxiliumSoftware.AuxiliumServices.Common.Utilities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using System.Security.Claims;

namespace AuxiliumSoftware.AuxiliumServices.API.Controllers
{
    [ApiController]
    [Route("/api/v3/authentication")]
    [Tags("Authentication")]
    public class AuthenticationAuthenticatedController : LoggedInControllerBase
    {
        public AuthenticationAuthenticatedController(
            ISystemSettingsService systemSettingsService,
            IConfiguration configuration,
            AuxiliumDbContext db,
            IWebApplicationFirewallService waf,
            ILogger<AuthenticationAuthenticatedController> logger,
            ITotpService totpService
            )
            : base(systemSettingsService, configuration, db, waf, logger, totpService)
        {
        }


        [AllowAnonymous]
        [HttpPost("logout")]
        [ProducesResponseType(typeof(SuccessResponseModel), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(FailureResponseModel), StatusCodes.Status500InternalServerError)]
        [ProducesDefaultResponseType]
        public async Task<ActionResult<SuccessResponseModel>> Logout(
            [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] LogoutRequestModel? request
        )
        {
            try
            {
                Guid? userId = null;

                var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? User.FindFirst("sub")?.Value;
                if (User.Identity?.IsAuthenticated == true && Guid.TryParse(userIdClaim, out var fromAccessToken))
                {
                    userId = fromAccessToken;
                }
                else if (!string.IsNullOrWhiteSpace(request?.RefreshToken))
                {
                    var tokenHash = HashingUtilities.SHA256Hash(request.RefreshToken);
                    userId = await this.Db.UserRefreshTokens
                        .Where(rt => rt.TokenHash == tokenHash)
                        .Select(rt => (Guid?)rt.CreatedByUserId)
                        .FirstOrDefaultAsync();
                }

                if (userId == null)
                {
                    return StatusCode(StatusCodes.Status200OK, new SuccessResponseModel());
                }

                var tokens = this.Db.UserRefreshTokens.Where(rt => rt.CreatedByUserId == userId.Value);
                this.Db.UserRefreshTokens.RemoveRange(tokens);

                await this.Db.SaveChangesAsync();

                this.Logger.LogInformation("User {UserId} logged out successfully", userId.Value);

                return StatusCode(StatusCodes.Status200OK, new SuccessResponseModel());
            }
            catch (Exception ex)
            {
                this.Logger.LogError(ex, "Error during logout");
                return StatusCode(StatusCodes.Status500InternalServerError, new FailureResponseModel
                {
                    Detail = "An error occurred during logout"
                });
            }
        }
    }
}
