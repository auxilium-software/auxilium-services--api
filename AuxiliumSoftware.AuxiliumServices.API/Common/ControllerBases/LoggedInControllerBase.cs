using AuxiliumSoftware.AuxiliumServices.API.Common.Authorisation.Enumerators;
using AuxiliumSoftware.AuxiliumServices.API.Common.Authorisation.Misc;
using AuxiliumSoftware.AuxiliumServices.API.Common.Authorisation.Services;
using AuxiliumSoftware.AuxiliumServices.API.Models;
using AuxiliumSoftware.AuxiliumServices.Common.Configuration;
using AuxiliumSoftware.AuxiliumServices.Common.EntityFramework;
using AuxiliumSoftware.AuxiliumServices.Common.EntityFramework.EntityModels;
using AuxiliumSoftware.AuxiliumServices.Common.EntityFramework.Enumerators;
using AuxiliumSoftware.AuxiliumServices.Common.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace AuxiliumSoftware.AuxiliumServices.API.Common.ControllerBases
{
    /// <summary>
    /// This is an inheritable class for controllers that require the user to be logged in.
    /// </summary>
    [Authorize]
    public abstract class LoggedInControllerBase : ControllerBase
    {
        protected readonly ISystemSettingsService SystemSettings;
        protected readonly ConfigurationStructure Configuration;
        protected readonly AuxiliumDbContext Db;
        protected readonly IWebApplicationFirewallService Waf;
        protected readonly ILogger Logger;
        protected readonly ITotpService TotpService;

        protected IAccessPolicyService AccessPolicy => HttpContext.RequestServices.GetRequiredService<IAccessPolicyService>();

        /**
         * Constructor for LoggedInControllerBase
         * 
         * @param db The database context to use for data access.
         * @param logger The logger instance for logging.
         */
        protected LoggedInControllerBase(
            ISystemSettingsService systemSettingsService,
            IConfiguration configuration,
            AuxiliumDbContext db,
            IWebApplicationFirewallService waf,
            ILogger logger,
            ITotpService totpService
        )
        {
            this.SystemSettings = systemSettingsService;
            this.Configuration = configuration.Get<ConfigurationStructure>()!;
            this.Db = db;
            this.Waf = waf;
            this.Logger = logger;
            this.TotpService = totpService;
        }

        /**
         * Grabs the currently logged in user using the JWT provided in the Bearer auth,
         * makes sure that the ID is there and a valid UUID,
         * and whether it exists in the database
         * 
         * @return The user model of the currently logged in user, or an error ActionResult if something went wrong.
         */
        protected async Task<(UserEntityModel? user, ActionResult? error)> GetCurrentUserAsync()
        {
            var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;

            if (string.IsNullOrEmpty(userIdClaim))
            {
                Logger.LogWarning("User ID not found in JWT token");
                return (null, Unauthorized(new FailureResponseModel
                {
                    Detail = "User ID not found in token"
                }));
            }

            if (!Guid.TryParse(userIdClaim, out var userId))
            {
                Logger.LogWarning("Invalid user ID format in token: {UserId}", userIdClaim);
                return (null, BadRequest(new FailureResponseModel
                {
                    Detail = "Invalid user ID format"
                }));
            }

            var user = await Db.Users
                .AsNoTracking()  // read-only query for better performance
                .FirstOrDefaultAsync(u => u.Id == userId);

            if (user == null)
            {
                Logger.LogWarning("User {UserId} not found in database", userId);
                return (null, Unauthorized(new FailureResponseModel
                {
                    Detail = "User not found in database"
                }));
            }

            if (user.AllowLogin == false)
            {
                return (null, StatusCode(403, new FailureResponseModel
                {
                    Detail = "User is locked out of using Auxilium."
                }));
            }

            var userLockout = await Waf.IsUserBlacklistedAsync(user);
            if (userLockout != null)
            {
                return (null, StatusCode(403, new FailureResponseModel
                {
                    Detail = "User is locked out of using Auxilium by the Automatated Auxilium Firewall."
                }));
            }

            if (user.MustChangePassword == true)
            {
                return (null, StatusCode(403, new FailureResponseModel
                {
                    Detail = "User MUST change their password."
                }));
            }


            return (user, null);
        }

        /**
         * Ensures that the currently logged in user has admin privileges.
         * 
         * @return The user model of the currently logged in admin user, or an error ActionResult if something went wrong.
         */
        protected async Task<ActionResult?> RequireAdminAsync()
        {
            var (user, error) = await GetCurrentUserAsync();
            if (error != null) return error;

            if (!user!.IsAdministrator)
            {
                Logger.LogWarning("User {UserId} attempted admin action without permissions", user.Id);
                return StatusCode(403, new FailureResponseModel
                {
                    Detail = "Administrator privileges required, this incident has been reported."
                });
            }

            if (!user.TotpEnabled
                && await SystemSettings.GetBoolAsync(SystemSettingKeyEnum.Policies_Totp_RequireForAdministrators))
            {
                Logger.LogWarning("Administrator {UserId} attempted admin action without TOTP set up", user.Id);
                return StatusCode(403, new FailureResponseModel
                {
                    Detail = "Administrators must set up two-factor authentication (TOTP) before using admin functions."
                });
            }

            return null;
        }

        /**
         * Ensures that the currently logged in user has case worker or admin privileges.
         * 
         * @return The user model of the currently logged in case worker or admin user, or an error ActionResult if something went wrong.
         */
        protected async Task<(UserEntityModel? user, ActionResult? error)> RequireCaseWorkerAsync()
        {
            var (user, error) = await GetCurrentUserAsync();
            if (error != null) return (null, error);

            if (!user!.IsCaseWorker && !user.IsAdministrator)
            {
                Logger.LogWarning("User {UserId} attempted case worker action without permissions", user.Id);
                return (null, StatusCode(403, new FailureResponseModel
                {
                    Detail = "Case worker or administrator privileges required, this incident has been reported."
                }));
            }

            return (user, null);
        }




        protected async Task<(UserEntityModel? user, CaseAccess? access, ActionResult? error)> RequireCaseCapabilityAsync(
            Guid caseId,
            CaseCapabilityEnum capability,
            string forbiddenDetail
        )
        {
            var (user, error) = await GetCurrentUserAsync();
            if (error != null) return (null, null, error);

            var access = await AccessPolicy.GetCaseAccessAsync(user!, caseId);
            if (access == null || !access.Has(CaseCapabilityEnum.ViewSummary))
            {
                return (null, null, StatusCode(StatusCodes.Status404NotFound, new FailureResponseModel { Detail = "Case not found" }));
            }

            if (!access.Has(capability))
            {
                Logger.LogWarning("User {UserId} lacks {Capability} on case {CaseId}", user!.Id, capability, caseId);
                return (null, null, StatusCode(StatusCodes.Status403Forbidden, new FailureResponseModel { Detail = forbiddenDetail }));
            }

            return (user, access, null);
        }

        protected async Task<(UserEntityModel? user, UserAccess? access, ActionResult? error)> RequireUserCapabilityAsync(
            Guid targetUserId,
            UserCapabilityEnum capability,
            string forbiddenDetail
        )
        {
            var (user, error) = await GetCurrentUserAsync();
            if (error != null) return (null, null, error);

            var access = await AccessPolicy.GetUserAccessAsync(user!, targetUserId);
            if (access == null || !access.Has(UserCapabilityEnum.ViewBasic))
            {
                return (null, null, StatusCode(StatusCodes.Status404NotFound, new FailureResponseModel { Detail = "User not found" }));
            }

            if (!access.Has(capability))
            {
                Logger.LogWarning("User {UserId} lacks {Capability} on user {TargetUserId}", user!.Id, capability, targetUserId);
                return (null, null, StatusCode(StatusCodes.Status403Forbidden, new FailureResponseModel { Detail = forbiddenDetail }));
            }

            return (user, access, null);
        }




        /// <summary>
        /// Read the X-TOTP-Code header and verify it against the current User's enrolled TOTP secret.
        /// Returns a 403 ActionResult if verification fails, or null if the code is valid.
        /// </summary>
        protected async Task<ActionResult?> RequireTotpAsync(Guid adminUserId)
        {
            var code = Request.Headers["X-TOTP-Code"].FirstOrDefault();

            var hasTotp = await this.TotpService.IsTotpEnabledAsync(adminUserId);

            if (!hasTotp)
            {
                return StatusCode(403, new FailureResponseModel
                {
                    Detail = "You must enable TOTP on your account before performing this action. " +
                             "Go to your account settings to set up two-factor authentication."
                });
            }

            if (string.IsNullOrWhiteSpace(code))
            {
                return StatusCode(403, new FailureResponseModel
                {
                    Detail = "This action requires a TOTP verification code. " +
                             "Please provide your authenticator code in the X-TOTP-Code header."
                });
            }

            var isValid = await this.TotpService.ValidateUserTotpAsync(adminUserId, code);

            if (!isValid)
            {
                return StatusCode(403, new FailureResponseModel
                {
                    Detail = "Invalid TOTP code. Please check your authenticator app and try again."
                });
            }

            return null; // all good
        }
    }
}
