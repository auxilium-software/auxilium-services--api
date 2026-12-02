using AuxiliumSoftware.AuxiliumServices.API.Common.Authorisation.Enumerators;
using AuxiliumSoftware.AuxiliumServices.API.Common.ControllerBases;
using AuxiliumSoftware.AuxiliumServices.API.Common.Utilities;
using AuxiliumSoftware.AuxiliumServices.API.Models;
using AuxiliumSoftware.AuxiliumServices.API.Models.Me;
using AuxiliumSoftware.AuxiliumServices.API.Models.User;
using AuxiliumSoftware.AuxiliumServices.API.Mappers;
using AuxiliumSoftware.AuxiliumServices.Common.Configuration;
using AuxiliumSoftware.AuxiliumServices.Common.DataTransferObjects;
using AuxiliumSoftware.AuxiliumServices.Common.EntityFramework;
using AuxiliumSoftware.AuxiliumServices.Common.EntityFramework.EntityModels;
using AuxiliumSoftware.AuxiliumServices.Common.EntityFramework.Enumerators;
using AuxiliumSoftware.AuxiliumServices.Common.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AuxiliumSoftware.AuxiliumServices.API.Controllers;

[ApiController]
[Route("/api/v3/me")]
[Tags("Account Management")]
[Authorize]
public class MeController : LoggedInControllerBase
{
    private readonly IUserDocumentService _userDocService;
    private readonly ICaseDocumentService _caseDocService;
    private readonly IPasswordService _passwordService;

    public MeController(
        ISystemSettingsService systemSettingsService,
        IConfiguration configuration,
        AuxiliumDbContext db,
        IWebApplicationFirewallService waf,
        ILogger<MeController> logger,
        ITotpService totpService,

        IUserDocumentService userDocService,
        ICaseDocumentService caseDocService,
        IPasswordService passwordService
        )
        : base(systemSettingsService, configuration, db, waf, logger, totpService)
    {
        _userDocService = userDocService;
        _caseDocService = caseDocService;
        _passwordService = passwordService;
    }

    [HttpGet("")]
    [ProducesResponseType(typeof(UserResponseModel), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(FailureResponseModel), StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<UserResponseModel>> GetDetailsAboutMyself()
    {
        try
        {
            var (user, error) = await GetCurrentUserAsync();
            if (error != null) return error;

            // get user with additional properties
            var userDoc = await Db.Users
                .Include(u => u.AdditionalProperties)
                .FirstOrDefaultAsync(u => u.Id == user!.Id);

            if (userDoc == null)
            {
                return StatusCode(StatusCodes.Status404NotFound, new FailureResponseModel { Detail = "User profile not found" });
            }

            // get additional properties
            var additionalProperties = AdditionalPropertyMapper.ToSubStructureDictionary(userDoc.AdditionalProperties);

            // build response
            var response = new UserResponseModel
            {
                ID = userDoc.Id,
                CreatedAt = userDoc.CreatedAtUtc,
                CreatedBy = userDoc.CreatedByUserId,
                LastUpdatedAt = userDoc.LastUpdatedAtUtc,
                LastUpdatedBy = userDoc.LastUpdatedByUserId,

                EmailAddress = userDoc.EmailAddress,
                IsAdministrator = userDoc.IsAdministrator,
                IsCaseWorkerManager = userDoc.IsCaseWorkerManager,
                IsCaseWorker = userDoc.IsCaseWorker,
                AllowLogin = userDoc.AllowLogin,
                IsEmailVerified = userDoc.HasEmailAddressBeenVerified,
                OnboardingCompletedAt = userDoc.OnboardingCompletedAtUtc,

                TelephoneNumber = userDoc.TelephoneNumber ?? string.Empty,
                DateOfBirth = userDoc.DateOfBirth,

                AddressLine1 = userDoc.AddressLine1 ?? string.Empty,
                AddressLine2 = userDoc.AddressLine2 ?? string.Empty,
                Town = userDoc.Town ?? string.Empty,
                County = userDoc.County ?? string.Empty,
                Postcode = userDoc.Postcode ?? string.Empty,
                Country = userDoc.Country ?? string.Empty,

                FullName = userDoc.FullName ?? string.Empty,
                LanguagePreference = userDoc.LanguagePreference ?? string.Empty,

                AdditionalProperties = additionalProperties,
                Files = new List<string>() //TODO: sort this out
            };

            return StatusCode(StatusCodes.Status200OK, response);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed to fetch user details for current user");
            return StatusCode(StatusCodes.Status500InternalServerError, new FailureResponseModel
            {
                Detail = "Failed to fetch user details"
            });
        }
    }

    [HttpPatch("")]
    [ProducesResponseType(typeof(SuccessResponseModel), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(FailureResponseModel), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(FailureResponseModel), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(FailureResponseModel), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(FailureResponseModel), StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<SuccessResponseModel>> UpdateMyProfile(
        [FromBody] ProfileUpdateRequestModel request)
    {
        try
        {
            var (user, error) = await GetCurrentUserAsync();
            if (error != null) return error;

            // editing yourself goes through the same policy as editing anyone else:
            // standard clients (SelfClient) may change preferences but not their registration/onboarding details
            var access = await AccessPolicy.GetUserAccessAsync(user!, user!.Id);
            if (access == null || !access.HasAll(request.RequiredCapabilities()))
            {
                return StatusCode(StatusCodes.Status403Forbidden, new FailureResponseModel
                {
                    Detail = "Your details can't be changed here. Please contact your case worker to update them."
                });
            }

            var userDoc = await Db.Users.FirstOrDefaultAsync(u => u.Id == user.Id);
            if (userDoc == null)
            {
                return StatusCode(StatusCodes.Status404NotFound, new FailureResponseModel { Detail = "User not found" });
            }

            // update fields if provided
            var (changedFields, validationError) = await UserDetailsUtilities.ApplyDetailsAsync(userDoc, request, user!.Id, _userDocService);
            if (validationError != null)
            {
                return StatusCode(StatusCodes.Status400BadRequest, new FailureResponseModel { Detail = validationError });
            }

            if (changedFields.Count > 0)
            {
                await Db.SaveChangesAsync();
                this.Logger.LogInformation("User {UserId} updated their profile ({ChangedFields})", user.Id, string.Join(", ", changedFields));
            }

            return StatusCode(StatusCodes.Status200OK, new SuccessResponseModel());
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed to update user profile");
            return StatusCode(StatusCodes.Status500InternalServerError, new FailureResponseModel
            {
                Detail = "Failed to update profile"
            });
        }
    }

    [HttpPost("change-password")]
    [ProducesResponseType(typeof(SuccessResponseModel), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(FailureResponseModel), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(FailureResponseModel), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(FailureResponseModel), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(FailureResponseModel), StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<SuccessResponseModel>> ChangePassword(
        [FromBody] PasswordUpdateRequestModel request
    )
    {
        try
        {
            var (user, error) = await GetCurrentUserAsync();
            if (error != null) return error;

            var currentNormalized = this._passwordService.NormalisePassword(request.CurrentPasswordSha512, request.CurrentPasswordSha512);
            var newNormalized = this._passwordService.NormalisePassword(request.NewPasswordSha512, request.NewPasswordSha512);

            if (currentNormalized == newNormalized)
            {
                return StatusCode(StatusCodes.Status409Conflict, new FailureResponseModel
                {
                    Detail = "New password may not be the same as the old password"
                });
            }

            var userDoc = await Db.Users.FirstOrDefaultAsync(u => u.Id == user!.Id);
            if (userDoc == null)
            {
                return StatusCode(StatusCodes.Status404NotFound, new FailureResponseModel
                {
                    Detail = "User not found"
                });
            }

            if (!_passwordService.VerifyPassword(currentNormalized, userDoc.PasswordHash))
            {
                return StatusCode(StatusCodes.Status400BadRequest, new FailureResponseModel
                {
                    Detail = "Current password is incorrect"
                });
            }

            var newPasswordHash = _passwordService.HashPassword(newNormalized);

            userDoc.PasswordHash = newPasswordHash;
            userDoc.LastUpdatedAtUtc = DateTime.UtcNow;

            await Db.SaveChangesAsync();

            this.Logger.LogInformation("User {UserId} changed their password", user!.Id);

            return StatusCode(StatusCodes.Status200OK, new SuccessResponseModel());
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed to change password");
            return StatusCode(StatusCodes.Status500InternalServerError, new FailureResponseModel
            {
                Detail = "Error changing password"
            });
        }
    }

    [HttpPost("request-account-deletion")]
    [ProducesResponseType(typeof(SuccessResponseModel), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(FailureResponseModel), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(FailureResponseModel), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(FailureResponseModel), StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<SuccessResponseModel>> RequestAccountDeletion(
        [FromBody] RequestMyAccountDeletionRequestModel request
    )
    {
        try
        {
            var (user, error) = await GetCurrentUserAsync();
            if (error != null) return error;

            var currentNormalized = this._passwordService.NormalisePassword(request.CurrentPasswordSha512, request.CurrentPasswordSha512);

            var userDoc = await Db.Users.FirstOrDefaultAsync(u => u.Id == user!.Id);
            if (userDoc == null)
            {
                return StatusCode(StatusCodes.Status400BadRequest, new FailureResponseModel
                {
                    Detail = "User not found"
                });
            }

            if (!_passwordService.VerifyPassword(currentNormalized, userDoc.PasswordHash))
            {
                return StatusCode(StatusCodes.Status400BadRequest, new FailureResponseModel
                {
                    Detail = "Current password is incorrect"
                });
            }

            userDoc.DeletionRequested = true;
            userDoc.DeletionRequestReason = request.Reason;

            await Db.SaveChangesAsync();

            this.Logger.LogInformation("User {UserId} requested their account to be deleted", user!.Id);

            return StatusCode(StatusCodes.Status200OK, new SuccessResponseModel());
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed to request to delete account");
            return StatusCode(StatusCodes.Status500InternalServerError, new FailureResponseModel
            {
                Detail = "Error requesting account deletion"
            });
        }
    }

    [HttpPost("onboarding")]
    [ProducesResponseType(typeof(SuccessResponseModel), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(FailureResponseModel), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(FailureResponseModel), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(FailureResponseModel), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(FailureResponseModel), StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<SuccessResponseModel>> CompleteOnboarding(
        [FromBody] OnboardingCompletionRequestModel request
    )
    {
        try
        {
            var (user, error) = await GetCurrentUserAsync();
            if (error != null) return error;

            var userDoc = await Db.Users.FirstOrDefaultAsync(u => u.Id == user!.Id);
            if (userDoc == null)
            {
                return StatusCode(StatusCodes.Status404NotFound, new FailureResponseModel { Detail = "User not found" });
            }

            if (userDoc.OnboardingCompletedAtUtc != null)
            {
                return StatusCode(StatusCodes.Status409Conflict, new FailureResponseModel
                {
                    Detail = "Onboarding has already been completed"
                });
            }

            if (request.CaseProperties.Count > 0)
            {
                if (request.CaseId == null)
                {
                    return StatusCode(StatusCodes.Status400BadRequest, new FailureResponseModel
                    {
                        Detail = "A case ID is needed to save case properties"
                    });
                }

                var isClientOnCase = await Db.CaseClients.AnyAsync(c => c.CaseId == request.CaseId && c.UserId == userDoc.Id);
                if (!isClientOnCase)
                {
                    return StatusCode(StatusCodes.Status403Forbidden, new FailureResponseModel
                    {
                        Detail = "You can only add details to your own case"
                    });
                }
            }

            WemwbsAssessmentEntityModel? assessment = null;
            if (request.WemwbsResponses != null)
            {
                assessment = WemwbsAssessmentUtilities.TryBuildAssessment(
                    request.WemwbsResponses,
                    subjectUserId: userDoc.Id,
                    createdByUserId: userDoc.Id,
                    out var validationError
                );
                if (assessment == null)
                {
                    return StatusCode(StatusCodes.Status400BadRequest, new FailureResponseModel { Detail = validationError! });
                }
            }

            var userPropertyIds = await _userDocService.AddAdditionalPropertiesAsync(
                user!,
                userDoc.Id,
                request.UserProperties.Select(p => p.ToDTO()).ToList()
            );

            var casePropertyIds = new List<Guid>();
            if (request.CaseProperties.Count > 0)
            {
                casePropertyIds = await _caseDocService.AddAdditionalPropertiesAsync(
                    user!,
                    request.CaseId!.Value,
                    request.CaseProperties.Select(p => p.ToDTO()).ToList()
                );
            }

            if (assessment != null)
            {
                Db.UserWemwbsAssessments.Add(assessment);
            }

            var now = DateTime.UtcNow;
            userDoc.OnboardingCompletedAtUtc = now;
            userDoc.LastUpdatedAtUtc = now;
            userDoc.LastUpdatedByUserId = userDoc.Id;

            await _userDocService.WriteToAuditLog(
                actorUserId: userDoc.Id,
                targetUserId: userDoc.Id,
                actionType: AuditLogActionTypeEnum.Modification,
                entityType: UserEntityTypeEnum.User,
                entityId: userDoc.Id,
                propertyName: "onboarding_completed_at_utc",
                oldValue: null,
                newValue: now.ToString("O")
            );

            await Db.SaveChangesAsync();

            this.Logger.LogInformation(
                "User {UserId} completed onboarding ({UserPropertyCount} user properties, {CasePropertyCount} case properties, wellbeing assessment: {HasAssessment})",
                userDoc.Id, userPropertyIds.Count, casePropertyIds.Count, assessment != null
            );

            return StatusCode(StatusCodes.Status200OK, new SuccessResponseModel());
        }
        catch (DbUpdateConcurrencyException)
        {
            return StatusCode(StatusCodes.Status409Conflict, new FailureResponseModel
            {
                Detail = "Onboarding has already been completed"
            });
        }
        catch (KeyNotFoundException)
        {
            return StatusCode(StatusCodes.Status400BadRequest, new FailureResponseModel { Detail = "Additional property group not found" });
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed to complete onboarding");
            return StatusCode(StatusCodes.Status500InternalServerError, new FailureResponseModel
            {
                Detail = "Failed to save your details"
            });
        }
    }
}
