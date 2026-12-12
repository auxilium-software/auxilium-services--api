using AuxiliumSoftware.AuxiliumServices.API.Common.Utilities;
using AuxiliumSoftware.AuxiliumServices.API.Models;
using AuxiliumSoftware.AuxiliumServices.API.Models.Case;
using AuxiliumSoftware.AuxiliumServices.API.Models.UserLogin;
using AuxiliumSoftware.AuxiliumServices.API.Models.UserRefresh;
using AuxiliumSoftware.AuxiliumServices.API.Models.UserRegistration;
using AuxiliumSoftware.AuxiliumServices.Common.Configuration;
using AuxiliumSoftware.AuxiliumServices.Common.EntityFramework;
using AuxiliumSoftware.AuxiliumServices.Common.EntityFramework.EntityModels;
using AuxiliumSoftware.AuxiliumServices.Common.EntityFramework.Enumerators;
using AuxiliumSoftware.AuxiliumServices.Common.Enumerators;
using AuxiliumSoftware.AuxiliumServices.Common.Messaging.Interfaces;
using AuxiliumSoftware.AuxiliumServices.Common.Messaging.Models;
using AuxiliumSoftware.AuxiliumServices.Common.Messaging.Models.Enumerators;
using AuxiliumSoftware.AuxiliumServices.Common.Policies;
using AuxiliumSoftware.AuxiliumServices.Common.Services;
using AuxiliumSoftware.AuxiliumServices.Common.Utilities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace AuxiliumSoftware.AuxiliumServices.API.Controllers;

[AllowAnonymous]
[ApiController]
[Route("/api/v3/authentication")]
[Tags("Authentication")]
public class AuthenticationController : ControllerBase
{
    private readonly ConfigurationStructure _configuration;
    private readonly ISystemSettingsService _systemSettings;
    private readonly ILogger<AuthenticationController> _logger;
    private readonly AuxiliumDbContext _db;
    private readonly IWebApplicationFirewallService _wafService;
    private readonly ITotpService _totpService;

    private readonly ICaptchaService _captchaService;
    private readonly IPasswordService _passwordService;
    private readonly ITokenService _tokenService;

    private readonly IMessageQueueProducer _messageQueueProducer;

    public AuthenticationController(
        IConfiguration configuration,
        ISystemSettingsService systemSettingsService,
        AuxiliumDbContext db,
        ILogger<AuthenticationController> logger,
        IWebApplicationFirewallService wafService,
        ITotpService totpService,

        ICaptchaService captchaService,
        IPasswordService passwordService,
        ITokenService tokenService,

        IMessageQueueProducer messageQueueProducer
        )
    {
        _configuration = configuration.Get<ConfigurationStructure>();
        _systemSettings = systemSettingsService;
        _logger = logger;
        _db = db;
        _wafService = wafService;
        _totpService = totpService;

        _captchaService = captchaService;
        _passwordService = passwordService;
        _tokenService = tokenService;

        _messageQueueProducer = messageQueueProducer;
    }

    [AllowAnonymous]
    [HttpPost("register")]
    [ProducesResponseType(typeof(UserRegistrationResponseModel), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(FailureResponseModel), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(FailureResponseModel), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(FailureResponseModel), StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<UserRegistrationResponseModel>> Register(
        [FromBody] UserRegistrationRequestModel request
    )
    {
        try
        {
            // verify the reCAPTCHA token
            if (string.IsNullOrEmpty(request.RecaptchaToken))
            {
                return StatusCode(StatusCodes.Status400BadRequest, new FailureResponseModel
                {
                    Detail = "reCAPTCHA token is required"
                });
            }

            string? clientIp = HttpContext.Connection.RemoteIpAddress?.ToString();
            await _captchaService.VerifyRecaptchaAsync(request.RecaptchaToken, clientIp);

            if (request.DataProcessingConsent != Common.WellKnownUserAdditionalProperties.DataProcessingConsentGiven)
            {
                return StatusCode(StatusCodes.Status400BadRequest, new FailureResponseModel
                {
                    Detail = "Data processing consent is required to register"
                });
            }

            if (!Common.Utilities.UserDetailsUtilities.IsSafeEmailAddress(request.EmailAddress))
            {
                return StatusCode(StatusCodes.Status400BadRequest, new FailureResponseModel
                {
                    Detail = "Please enter a valid email address"
                });
            }

            if (!Common.Utilities.UserDetailsUtilities.IsSafeFullName(request.FullName))
            {
                return StatusCode(StatusCodes.Status400BadRequest, new FailureResponseModel
                {
                    Detail = Common.Utilities.UserDetailsUtilities.FullNameRules
                });
            }

            if (!Common.Utilities.UserDetailsUtilities.TryParseDateOfBirth(request.DateOfBirth, out var dateOfBirth, out var dateOfBirthError))
            {
                return StatusCode(StatusCodes.Status400BadRequest, new FailureResponseModel
                {
                    Detail = dateOfBirthError!
                });
            }

            var strategy = _db.Database.CreateExecutionStrategy();
            Guid? createdUserId = null;

            await strategy.ExecuteAsync(async () =>
            {
                // check if user already exists
                var emailAddress = request.EmailAddress.Trim();
                var existingUser = await _db.Users
                    .FirstOrDefaultAsync(u => u.EmailAddress == emailAddress);

                if (existingUser != null)
                {
                    throw new InvalidOperationException("Email address is already associated with an existing user account.");
                }

                // generate UUIDs
                var userId = UUIDUtilities.GenerateV5(DatabaseObjectTypeEnum.User);
                var caseId = UUIDUtilities.GenerateV5(DatabaseObjectTypeEnum.Case);
                var caseClientId = UUIDUtilities.GenerateV5(DatabaseObjectTypeEnum.Case_Client);

                // create the user entity
                var user = new UserEntityModel
                {
                    Id = userId,
                    EmailAddress = emailAddress,
                    PasswordHash = string.Empty,
                    FullName = request.FullName.Trim(),
                    LanguagePreference = request.LanguagePreference,
                    TelephoneNumber = Common.Utilities.UserDetailsUtilities.NormaliseText(request.TelephoneNumber),
                    DateOfBirth = dateOfBirth,
                    AddressLine1 = Common.Utilities.UserDetailsUtilities.NormaliseText(request.AddressLine1),
                    AddressLine2 = Common.Utilities.UserDetailsUtilities.NormaliseText(request.AddressLine2),
                    Town = Common.Utilities.UserDetailsUtilities.NormaliseText(request.Town),
                    County = Common.Utilities.UserDetailsUtilities.NormaliseText(request.County),
                    Postcode = Common.Utilities.UserDetailsUtilities.NormalisePostcode(request.Postcode),
                    Country = Common.Utilities.UserDetailsUtilities.NormaliseText(request.Country),
                    IsAdministrator = false,
                    IsCaseWorker = false,
                    IsCaseWorkerManager = false,
                    AllowLogin = false,          // unlocked when they set their password from the emailed link
                    MustChangePassword = false,
                    DeletionRequested = false,
                    HasEmailAddressBeenVerified = false,
                    CreatedAtUtc = DateTime.UtcNow,
                    CreatedByUserId = userId
                };

                // create the case entity
                var caseEntity = new CaseEntityModel
                {
                    Id = caseId,
                    Title = request.CaseTitle,
                    Description = request.CaseDescription,
                    Sensitivity = CaseSensitivityEnum.Confidential,
                    Status = CaseStatusEnum.Open,
                    CreatedAtUtc = DateTime.UtcNow,
                    CreatedByUserId = userId,
                    LastUpdatedAtUtc = DateTime.UtcNow,
                    LastUpdatedByUserId = userId
                };

                // add the user and the case to database
                _db.Users.Add(user);
                _db.Cases.Add(caseEntity);

                // add the user as a client of the case
                var caseClient = new CaseClientEntityModel
                {
                    Id = caseClientId,
                    CreatedAtUtc = DateTime.UtcNow,
                    CreatedByUserId = userId,
                    CaseId = caseId,
                    UserId = userId
                };
                _db.CaseClients.Add(caseClient);

                var signUpDetails = new (string CanonicalName, string? Content)[]
                {
                    (Common.WellKnownUserAdditionalProperties.Gender, request.Gender),
                    (Common.WellKnownUserAdditionalProperties.HowDidYouFindOutAboutOurService, request.HowDidYouFindOutAboutOurService),
                    (Common.WellKnownUserAdditionalProperties.EthnicGroup, request.EthnicGroup),
                    (Common.WellKnownUserAdditionalProperties.OnBehalfOf, request.OnBehalfOf),
                    (Common.WellKnownUserAdditionalProperties.DataProcessingConsent, request.DataProcessingConsent),
                };

                var canonicalNames = signUpDetails.Select(d => d.CanonicalName).ToList();
                var definitions = await _db.UserAdditionalProperty_Definitions
                    .Where(d => d.IsActive && canonicalNames.Contains(d.CanonicalName))
                    .ToDictionaryAsync(d => d.CanonicalName);

                foreach (var (canonicalName, content) in signUpDetails)
                {
                    if (string.IsNullOrWhiteSpace(content))
                        continue;

                    definitions.TryGetValue(canonicalName, out var definition);

                    _db.UserAdditionalProperties.Add(new UserAdditionalPropertyEntityModel
                    {
                        Id = UUIDUtilities.GenerateV5(DatabaseObjectTypeEnum.User_AdditionalProperty),
                        CreatedAtUtc = DateTime.UtcNow,
                        CreatedByUserId = userId,
                        UserId = userId,
                        GroupId = definition?.DefaultGroupId,
                        DefinitionId = definition?.Id,
                        DisplayName = BuiltInDisplayName(canonicalName),
                        ContentType = "text/plain",
                        Content = content.Trim(),
                    });
                }

                // save all changes
                await _db.SaveChangesAsync();

                await PasswordSetLinkUtilities.IssueAsync(
                    db: _db,
                    passwordService: _passwordService,
                    systemSettings: _systemSettings,
                    messageQueue: _messageQueueProducer,
                    user: user,
                    reason: PasswordSetTokenReasonEnum.NewAccount,
                    actorUserId: userId
                );

                var portalBaseUrl = await _systemSettings.GetStringAsync(SystemSettingKeyEnum.Instance_Navigation_PortalBaseUrl);
                foreach (var caseWorkerManagerUser in _db.Users.Where(u => u.IsCaseWorkerManager == true))
                {

                    await _messageQueueProducer.PublishAsync(new EmailQueueMessage
                    {
                        TargetUserId = caseWorkerManagerUser.Id,
                        Subject = "A new client has onboarded",
                        TemplateName = "AccountOnboarded",
                        Priority = EmailPriorityEnum.Normal,
                        TemplateData = new Dictionary<string, string>
                        {
                            ["client_user_id"] = user.Id.ToString(),
                            ["view_link"] = $"{portalBaseUrl}/users/{user.Id}",
                        }
                    });
                }

                createdUserId = userId;
                _logger.LogInformation("User {UserId} registered successfully", userId);
            });

            return StatusCode(StatusCodes.Status201Created, new UserRegistrationResponseModel
            {
                Id = createdUserId!.Value
            });
        }
        catch (InvalidOperationException ex)
        {
            return StatusCode(StatusCodes.Status409Conflict, new FailureResponseModel
            {
                Detail = ex.Message
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error during user registration");
            return StatusCode(StatusCodes.Status500InternalServerError, new FailureResponseModel
            {
                Detail = "An error occurred during registration"
            });
        }
    }


    [AllowAnonymous]
    [HttpPost("login")]
    [ProducesResponseType(typeof(UserLoginResponseModel), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(FailureResponseModel), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(FailureResponseModel), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(FailureResponseModel), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(FailureResponseModel), StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<UserLoginResponseModel>> Login(
        [FromBody] UserLoginRequestModel request)
    {
        try
        {
            if (string.IsNullOrEmpty(request.RecaptchaToken))
            {
                return StatusCode(StatusCodes.Status400BadRequest, new FailureResponseModel
                {
                    Detail = "reCAPTCHA token is required"
                });
            }

            var clientIp = HttpContext.Connection.RemoteIpAddress?.ToString();
            var captchaPassed = await _captchaService.VerifyRecaptchaAsync(request.RecaptchaToken, clientIp);
            if (!captchaPassed)
            {
                _logger.LogWarning("Login: reCAPTCHA verification failed - NOT enforced (IP {ClientIp})", clientIp);
            }

            var strategy = _db.Database.CreateExecutionStrategy();
            UserLoginResponseModel? response = null;

            var user = await _db.Users.FirstOrDefaultAsync(u => u.EmailAddress == request.EmailAddress);

            if (user == null)
            {
                _logger.LogWarning("Login failed: no user with the supplied email address (IP {ClientIp})", clientIp);
                await this._wafService.RecordFailedLoginAsync(
                    ipAddress: HttpContext.Connection.RemoteIpAddress,
                    attemptedEmail: request.EmailAddress,
                    user: null,
                    failureReason: LoginAttemptFailureReasonEnum.UserNotFound
                );
                return StatusCode(StatusCodes.Status401Unauthorized, new FailureResponseModel
                {
                    Detail = "Invalid credentials"
                });
            }

            if (string.IsNullOrEmpty(user.PasswordHash))
            {
                _logger.LogWarning("Login failed: user {UserId} has no password set", user.Id);
                await this._wafService.RecordFailedLoginAsync(
                    ipAddress: HttpContext.Connection.RemoteIpAddress,
                    attemptedEmail: request.EmailAddress,
                    user: user,
                    failureReason: LoginAttemptFailureReasonEnum.InvalidPassword
                );
                return StatusCode(StatusCodes.Status401Unauthorized, new FailureResponseModel
                {
                    Detail = "Invalid credentials"
                });
            }

            if (await this._wafService.IsUserBlacklistedAsync(user) != null)
            {
                _logger.LogWarning("Login refused: user {UserId} is locked out by the firewall (IP {ClientIp})", user.Id, clientIp);
                await this._wafService.RecordFailedLoginAsync(
                    ipAddress: HttpContext.Connection.RemoteIpAddress,
                    attemptedEmail: request.EmailAddress,
                    user: user,
                    failureReason: LoginAttemptFailureReasonEnum.AccountLocked
                );
                return StatusCode(StatusCodes.Status401Unauthorized, new FailureResponseModel
                {
                    Detail = "Invalid credentials"
                });
            }

            var normalised = this._passwordService.NormalisePassword(request.RawPassword, null);

            var isLegacyBCrypt =
                user.PasswordHash.StartsWith("$2a$") ||
                user.PasswordHash.StartsWith("$2b$") ||
                user.PasswordHash.StartsWith("$2y$");

            bool passwordValid;
            if (isLegacyBCrypt)
            {
                if (string.IsNullOrEmpty(request.RawPassword))
                {
                    _logger.LogWarning("Login failed: user {UserId} has a legacy BCrypt hash but no raw password was supplied", user.Id);
                    return StatusCode(StatusCodes.Status400BadRequest, new FailureResponseModel
                    {
                        Detail = "rawPassword is required for this account"
                    });
                }

                var aux1PreHashed = Convert.ToBase64String(
                    System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(request.RawPassword))
                );

                passwordValid = _passwordService.VerifyPassword(aux1PreHashed, user.PasswordHash);

                if (!passwordValid)
                {
                    _logger.LogWarning("Legacy BCrypt verification failed for user {UserId}", user.Id);
                }
                else
                {
                    user.PasswordHash = _passwordService.HashPassword(normalised);
                    user.LastUpdatedAtUtc = DateTime.UtcNow;
                    user.LastUpdatedByUserId = user.Id;
                    await _db.SaveChangesAsync();

                    _logger.LogInformation("Upgraded legacy BCrypt password hash to Argon2 for user {UserId}", user.Id);
                }
            }
            else
            {
                passwordValid = _passwordService.VerifyPassword(normalised, user.PasswordHash);
            }

            if (!passwordValid)
            {
                _logger.LogWarning("Login failed: incorrect password for user {UserId}", user.Id);
                await this._wafService.RecordFailedLoginAsync(
                    ipAddress: HttpContext.Connection.RemoteIpAddress,
                    attemptedEmail: request.EmailAddress,
                    user: user,
                    failureReason: LoginAttemptFailureReasonEnum.InvalidPassword
                );
                return StatusCode(StatusCodes.Status401Unauthorized, new FailureResponseModel
                {
                    Detail = "Invalid credentials"
                });
            }

            if (!user.AllowLogin)
            {
                _logger.LogWarning("Login failed: user {UserId} is not allowed to log in", user.Id);
                await this._wafService.RecordFailedLoginAsync(
                    ipAddress: HttpContext.Connection.RemoteIpAddress,
                    attemptedEmail: request.EmailAddress,
                    user: user,
                    failureReason: LoginAttemptFailureReasonEnum.AccountLocked
                );
                return StatusCode(StatusCodes.Status403Forbidden, new FailureResponseModel
                {
                    Detail = "Account blocked from logging in by the Auxilium IT department."
                });
            }

            // TOTP enabled => return MFA session token instead
            if (user.TotpEnabled)
            {
                var userData = new Dictionary<string, object>
                {
                    ["id"] = user.Id
                };

                _logger.LogInformation("MFA required for user {UserId}", user.Id);
                return StatusCode(StatusCodes.Status200OK, new UserLoginResponseModel
                {
                    MfaRequired = true,
                    MfaSessionToken = _tokenService.CreateMfaToken(userData),
                    MustChangePassword = false,
                });
            }

            // no TOTP for this account => issue tokens directly
            response = await IssueTokensForUserAsync(user);
            _logger.LogInformation("User {UserId} logged in successfully", user.Id);


            await this._wafService.RecordSuccessfulLoginAsync(
                ipAddress: HttpContext.Connection.RemoteIpAddress,
                email: request.EmailAddress,
                user: user
            );

            return StatusCode(
                StatusCodes.Status200OK,
                response
            );
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(StatusCodes.Status401Unauthorized, new FailureResponseModel
            {
                Detail = ex.Message
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error during user login");
            return StatusCode(StatusCodes.Status500InternalServerError, new FailureResponseModel
            {
                Detail = "An error occurred during login"
            });
        }
    }










    [AllowAnonymous]
    [HttpPost("verify-totp")]
    [ProducesResponseType(typeof(UserLoginResponseModel), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<UserLoginResponseModel>> VerifyTotp(
        [FromBody] VerifyTotpRequestModel request)
    {
        try
        {
            var userId = _tokenService.ValidateMfaToken(request.MfaSessionToken);
            if (userId == null)
            {
                return StatusCode(StatusCodes.Status401Unauthorized, new FailureResponseModel { Detail = "Invalid or expired MFA session" });
            }

            var strategy = _db.Database.CreateExecutionStrategy();
            UserLoginResponseModel? response = null;

            var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId);

            if (user == null)
            {
                throw new UnauthorizedAccessException("Invalid session");
            }

            if (!user.AllowLogin)
            {
                throw new UnauthorizedAccessException("Account blocked from logging in by the Auxilium IT department.");
            }

            if (string.IsNullOrEmpty(user.TotpSecret))
            {
                throw new UnauthorizedAccessException("TOTP not configured for this account");
            }

            await EnsureSecondFactorMayBeAttemptedAsync(user);

            if (!(await _totpService.ValidateUserTotpAsync(user.Id, request.TotpCode)))
            {
                await RecordSecondFactorFailureAsync(user);
                throw new UnauthorizedAccessException("Invalid TOTP code");
            }

            response = await IssueTokensForUserAsync(user);
            _logger.LogInformation("User {UserId} completed MFA login", user.Id);

            await this._wafService.RecordSuccessfulLoginAsync(
                ipAddress: HttpContext.Connection.RemoteIpAddress,
                email: user.EmailAddress,
                user: user
            );

            return StatusCode(StatusCodes.Status200OK, response);
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(StatusCodes.Status401Unauthorized, new FailureResponseModel { Detail = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error during TOTP verification");
            return StatusCode(StatusCodes.Status500InternalServerError, new FailureResponseModel
            {
                Detail = "An error occurred during verification"
            });
        }
    }


    [AllowAnonymous]
    [HttpPost("verify-recovery-code")]
    [ProducesResponseType(typeof(UserLoginResponseModel), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<UserLoginResponseModel>> VerifyRecoveryCode(
    [FromBody] VerifyRecoveryCodeRequestModel request)
    {
        try
        {
            var userId = _tokenService.ValidateMfaToken(request.MfaSessionToken);
            if (userId == null)
            {
                return StatusCode(StatusCodes.Status401Unauthorized, new FailureResponseModel { Detail = "Invalid or expired MFA session" });
            }

            var strategy = _db.Database.CreateExecutionStrategy();
            UserLoginResponseModel? response = null;

            await strategy.ExecuteAsync(async () =>
            {
                var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId);

                if (user == null)
                {
                    throw new UnauthorizedAccessException("Invalid session");
                }

                if (!user.AllowLogin)
                {
                    throw new UnauthorizedAccessException("Account blocked from logging in by the Auxilium IT department.");
                }

                await EnsureSecondFactorMayBeAttemptedAsync(user);

                // hash the provided recovery code and look for a match
                var codeHash = HashingUtilities.SHA256Hash(request.RecoveryCode);

                var recoveryCode = await _db.UserTotpRecoveryCodes
                    .FirstOrDefaultAsync(rc =>
                        rc.CreatedByUserId == userId &&
                        rc.CodeHash == codeHash &&
                        !rc.IsUsed);

                if (recoveryCode == null)
                {
                    await RecordSecondFactorFailureAsync(user);
                    throw new UnauthorizedAccessException("Invalid recovery code");
                }

                // mark the recovery code as used
                recoveryCode.IsUsed = true;
                recoveryCode.UsedAtUtc = DateTime.UtcNow;

                await _db.SaveChangesAsync();

                response = await IssueTokensForUserAsync(user);

                _logger.LogInformation(
                    "User {UserId} completed MFA login using recovery code {CodeId}",
                    user.Id,
                    recoveryCode.Id
                );

                await this._wafService.RecordSuccessfulLoginAsync(
                    ipAddress: HttpContext.Connection.RemoteIpAddress,
                    email: user.EmailAddress,
                    user: user
                );
            });

            return StatusCode(StatusCodes.Status200OK, response);
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(StatusCodes.Status401Unauthorized, new FailureResponseModel { Detail = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error during recovery code verification");
            return StatusCode(StatusCodes.Status500InternalServerError, new FailureResponseModel
            {
                Detail = "An error occurred during verification"
            });
        }
    }









    [AllowAnonymous]
    [HttpPost("forced-password-change")]
    [ProducesResponseType(typeof(object), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult> ForcedPasswordChange(
    [FromBody] ForcedPasswordChangeRequestModel request)
    {
        try
        {
            var userId = _tokenService.ValidateMfaToken(request.PasswordChangeToken);
            if (userId == null)
            {
                return StatusCode(StatusCodes.Status401Unauthorized, new FailureResponseModel
                {
                    Detail = "Invalid or expired password change session"
                });
            }

            var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId);

            if (user == null)
            {
                return StatusCode(StatusCodes.Status401Unauthorized, new FailureResponseModel { Detail = "Invalid session" });
            }

            if (!user.MustChangePassword)
            {
                return StatusCode(StatusCodes.Status400BadRequest, new FailureResponseModel
                {
                    Detail = "Password change is not required for this account"
                });
            }

            if (!user.AllowLogin || await this._wafService.IsUserBlacklistedAsync(user) != null)
            {
                return StatusCode(StatusCodes.Status401Unauthorized, new FailureResponseModel { Detail = "Invalid session" });
            }

            var passwordPolicyError = await CheckPasswordPolicyAsync(request.RawPassword);
            if (passwordPolicyError != null)
                return passwordPolicyError;

            // hash and set the new password
            var normalised = _passwordService.NormalisePassword(request.RawPassword, null);
            user.PasswordHash = _passwordService.HashPassword(normalised);
            user.MustChangePassword = false;
            user.LastUpdatedAtUtc = DateTime.UtcNow;
            user.LastUpdatedByUserId = user.Id;

            await _db.SaveChangesAsync();

            _logger.LogInformation("User {UserId} completed forced password change", user.Id);

            // don't issue tokens - make them log in fresh (goes through TOTP if enabled)
            return StatusCode(StatusCodes.Status200OK, new { success = true });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error during forced password change");
            return StatusCode(StatusCodes.Status500InternalServerError, new FailureResponseModel
            {
                Detail = "An error occurred during password change"
            });
        }
    }
















    [AllowAnonymous]
    [HttpPost("refresh")]
    [ProducesResponseType(typeof(UserLoginResponseModel), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<UserLoginResponseModel>> Refresh(
        [FromBody] UserRefreshTokenRequestModel request
    )
    {
        try
        {
            string? accessToken = null;
            string? newRefreshToken = null;
            int expiresIn = 0;

            // hash the provided refresh token
            var tokenHash = HashingUtilities.SHA256Hash(request.RefreshToken);

            // verify the refresh token and get user
            var refreshToken = await this._db.UserRefreshTokens
                .Include(rt => rt.CreatedByUser)
                .FirstOrDefaultAsync(rt =>
                    rt.TokenHash == tokenHash &&
                    rt.ExpiresAtUtc > DateTime.UtcNow
                );

            if (refreshToken == null || refreshToken.CreatedByUser == null)
            {
                throw new UnauthorizedAccessException("Invalid or expired refresh token");
            }

            var user = refreshToken.CreatedByUser;

            if (!user.AllowLogin || user.MustChangePassword || await this._wafService.IsUserBlacklistedAsync(user) != null)
            {
                this._db.UserRefreshTokens.Remove(refreshToken);
                await this._db.SaveChangesAsync();
                this._logger.LogWarning("Refresh refused for user {UserId}: account blocked, locked or must change password", user.Id);
                throw new UnauthorizedAccessException("Invalid or expired refresh token");
            }

            // create new access and refresh tokens
            var userData = new Dictionary<string, object>
            {
                ["id"] = user.Id
            };
            accessToken = _tokenService.CreateAccessToken(userData);
            newRefreshToken = _tokenService.CreateRefreshToken(userData);

            // update the refresh token
            var newTokenHash = HashingUtilities.SHA256Hash(newRefreshToken);
            var newExpiresAt = DateTime.UtcNow.AddDays(
                this._configuration.JWT.RefreshTokenExpirationInDays
            );

            refreshToken.TokenHash = newTokenHash;
            refreshToken.ExpiresAtUtc = newExpiresAt;

            await this._db.SaveChangesAsync();

            expiresIn = this._configuration.JWT.AccessTokenExpirationInMinutes * 60;

            this._logger.LogInformation("Refresh token renewed for user {UserId}", user.Id);

            return StatusCode(StatusCodes.Status200OK, new UserLoginResponseModel
            {
                AccessToken = accessToken!,
                RefreshToken = newRefreshToken!,
                ExpiresIn = expiresIn,
                MfaRequired = false,
                MustChangePassword = false
            });
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(StatusCodes.Status401Unauthorized, new FailureResponseModel { Detail = ex.Message });
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "Error during token refresh");
            return StatusCode(StatusCodes.Status500InternalServerError, new FailureResponseModel
            {
                Detail = "An error occurred during token refresh"
            });
        }
    }













    private async Task<UserLoginResponseModel> IssueTokensForUserAsync(UserEntityModel user)
    {
        var userData = new Dictionary<string, object>
        {
            ["id"] = user.Id
        };



        if (user.MustChangePassword)
        {
            _logger.LogInformation("User {UserId} must change password before login", user.Id);

            return new UserLoginResponseModel
            {
                MfaRequired = false,
                MustChangePassword = true,
                PasswordChangeToken = _tokenService.CreateMfaToken(userData)
            };
        }



        var accessToken = _tokenService.CreateAccessToken(userData);
        var refreshToken = _tokenService.CreateRefreshToken(userData);

        // remove expired refresh tokens
        var expiredTokens = _db.UserRefreshTokens
            .Where(rt => rt.CreatedByUserId == user.Id && rt.ExpiresAtUtc < DateTime.UtcNow);
        _db.UserRefreshTokens.RemoveRange(expiredTokens);

        // store the new refresh token
        var refreshTokenId = UUIDUtilities.GenerateV5(DatabaseObjectTypeEnum.User_RefreshToken);
        var tokenHash = HashingUtilities.SHA256Hash(refreshToken);
        var expiresAtTime = DateTime.UtcNow.AddDays(_configuration.JWT.RefreshTokenExpirationInDays);

        var refreshTokenEntity = new RefreshTokenEntityModel
        {
            Id = refreshTokenId,
            CreatedAtUtc = DateTime.UtcNow,
            CreatedByUserId = user.Id,
            TokenHash = tokenHash,
            ExpiresAtUtc = expiresAtTime
        };
        _db.UserRefreshTokens.Add(refreshTokenEntity);

        await _db.SaveChangesAsync();

        return new UserLoginResponseModel
        {
            AccessToken = accessToken,
            RefreshToken = refreshToken,
            ExpiresIn = _configuration.JWT.AccessTokenExpirationInMinutes * 60,
            MfaRequired = false,
            MustChangePassword = false
        };
    }






    [AllowAnonymous]
    [HttpPost("forgot-password")]
    [ProducesResponseType(typeof(object), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(FailureResponseModel), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(FailureResponseModel), StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult> ForgotPassword(
        [FromBody] ForgotPasswordRequestModel request)
    {
        // always the same response whether or not the address matches an account, so this can't be used to enumerate users
        var genericResponse = StatusCode(StatusCodes.Status200OK, new { success = true });

        try
        {
            if (string.IsNullOrEmpty(request.RecaptchaToken))
            {
                return StatusCode(StatusCodes.Status400BadRequest, new FailureResponseModel
                {
                    Detail = "reCAPTCHA token is required"
                });
            }

            var clientIp = HttpContext.Connection.RemoteIpAddress?.ToString();
            var captchaPassed = await _captchaService.VerifyRecaptchaAsync(request.RecaptchaToken, clientIp);
            if (!captchaPassed)
            {
                // matches login: logged, not enforced. the per-account cooldown below limits email spam
                _logger.LogWarning("Forgot password: reCAPTCHA verification failed - NOT enforced (IP {ClientIp})", clientIp);
            }

            var emailAddress = request.EmailAddress.Trim();
            var user = await _db.Users.FirstOrDefaultAsync(u => u.EmailAddress == emailAddress);

            if (user == null)
            {
                _logger.LogInformation("Forgot password: no user with the supplied email address (IP {ClientIp})", clientIp);
                return genericResponse;
            }

            // blocked accounts (and admin-created accounts still waiting on their welcome link) can't self-serve a reset,
            // otherwise setting the password would let them back in
            if (!user.AllowLogin)
            {
                _logger.LogWarning("Forgot password: user {UserId} is not allowed to log in, no reset sent", user.Id);
                return genericResponse;
            }

            if (user.DeletionRequested)
            {
                _logger.LogWarning("Forgot password: user {UserId} has requested deletion, no reset sent", user.Id);
                return genericResponse;
            }

            var result = await PasswordSetLinkUtilities.IssueAsync(
                db: _db,
                passwordService: _passwordService,
                systemSettings: _systemSettings,
                messageQueue: _messageQueueProducer,
                user: user,
                reason: PasswordSetTokenReasonEnum.PasswordReset,
                actorUserId: user.Id
            );

            if (result == PasswordSetLinkUtilities.IssueResult.CoolingDown)
            {
                _logger.LogInformation("Forgot password: reset for user {UserId} already sent recently, skipping", user.Id);
                return genericResponse;
            }

            _logger.LogInformation("Self-service password reset token generated for user {UserId} (IP {ClientIp})", user.Id, clientIp);

            return genericResponse;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error during forgot password request");
            return StatusCode(StatusCodes.Status500InternalServerError, new FailureResponseModel
            {
                Detail = "An error occurred while requesting a password reset"
            });
        }
    }


    [AllowAnonymous]
    [HttpPost("set-initial-password")]
    [ProducesResponseType(typeof(object), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult> SetPassword(
    [FromBody] InitialSetPasswordRequestModel request)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(request.RawPassword))
            {
                return StatusCode(StatusCodes.Status400BadRequest, new FailureResponseModel
                {
                    Detail = "A password must be provided"
                });
            }

            var passwordPolicyError = await CheckPasswordPolicyAsync(request.RawPassword);
            if (passwordPolicyError != null)
                return passwordPolicyError;

            // hash the incoming token to match against stored hash
            var tokenHash = _passwordService.HashToken(request.Token);

            var token = await _db.UserPasswordSetTokens
                .Include(t => t.User)
                .FirstOrDefaultAsync(t =>
                    t.TokenHash == tokenHash &&
                    !t.UsedAtUtc.HasValue &&
                    t.ExpiresAtUtc > DateTime.UtcNow);

            // 400 rather than 401 - the portal's BFF treats any 401 as an expired session and bounces to /login
            if (token == null)
            {
                return StatusCode(StatusCodes.Status400BadRequest, new FailureResponseModel
                {
                    Detail = "Invalid or expired token"
                });
            }

            var user = token.User;
            if (user == null)
            {
                return StatusCode(StatusCodes.Status400BadRequest, new FailureResponseModel
                {
                    Detail = "Invalid or expired token"
                });
            }

            // invalidate all unused tokens for this user (including this one)
            var allTokens = await _db.UserPasswordSetTokens
                .Where(t => t.UserId == user.Id && !t.UsedAtUtc.HasValue)
                .ToListAsync();

            foreach (var t in allTokens)
                t.UsedAtUtc = DateTime.UtcNow;

            // hash and set the new password
            var normalised = _passwordService.NormalisePassword(request.RawPassword, null);
            user.PasswordHash = _passwordService.HashPassword(normalised);
            user.MustChangePassword = false;

            user.HasEmailAddressBeenVerified = true;

            // only a new account's first password unlocks login - a reset must not undo an admin block
            if (token.Reason == PasswordSetTokenReasonEnum.NewAccount)
                user.AllowLogin = true;

            // sign out everywhere else - the old password may be why they're resetting
            var refreshTokens = _db.UserRefreshTokens.Where(rt => rt.CreatedByUserId == user.Id);
            _db.UserRefreshTokens.RemoveRange(refreshTokens);

            user.LastUpdatedAtUtc = DateTime.UtcNow;
            user.LastUpdatedByUserId = user.Id;

            await _db.SaveChangesAsync();

            _logger.LogInformation(
                "Password set for user {UserId} via token (reason: {Reason})",
                user.Id, token.Reason
            );

            return StatusCode(StatusCodes.Status200OK, new { success = true });
        }
        catch (FormatException)
        {
            return StatusCode(StatusCodes.Status400BadRequest, new FailureResponseModel
            {
                Detail = "Invalid token format"
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error during password set");
            return StatusCode(StatusCodes.Status500InternalServerError, new FailureResponseModel
            {
                Detail = "An error occurred while setting the password"
            });
        }
    }

    private const int MaximumSecondFactorFailuresPerWindow = 5;

    private async Task EnsureSecondFactorMayBeAttemptedAsync(UserEntityModel user)
    {
        if (await this._wafService.IsUserBlacklistedAsync(user) != null)
        {
            _logger.LogWarning("Second factor refused: user {UserId} is locked out by the firewall", user.Id);
            throw new UnauthorizedAccessException("Invalid or expired MFA session");
        }

        var windowStart = DateTime.UtcNow.AddSeconds(-this._configuration.JWT.MfaTokenExpirationInSeconds);
        var recentFailures = await _db.Log_LoginAttempts.CountAsync(a =>
            a.TargetUserId == user.Id &&
            !a.WasLoginSuccessful &&
            a.FailureReason == LoginAttemptFailureReasonEnum.InvalidPassword &&
            a.CreatedAtUtc >= windowStart);

        if (recentFailures >= MaximumSecondFactorFailuresPerWindow)
        {
            _logger.LogWarning("Second factor refused: too many wrong codes for user {UserId}", user.Id);
            throw new UnauthorizedAccessException("Too many incorrect codes, please log in again later");
        }
    }

    private async Task RecordSecondFactorFailureAsync(UserEntityModel user)
    {
        var clientIp = HttpContext.Connection.RemoteIpAddress;

        _db.Log_LoginAttempts.Add(new LogLoginAttemptEventEntityModel
        {
            Id = Guid.NewGuid(),
            CreatedAtUtc = DateTime.UtcNow,
            ClientIpAddress = clientIp != null ? this._wafService.NormaliseIpAddress(clientIp) : "unknown",
            AttemptedEmailAddress = user.EmailAddress,
            TargetUserId = user.Id,
            WasLoginSuccessful = false,
            WasBlockedByWaf = false,
            FailureReason = LoginAttemptFailureReasonEnum.InvalidPassword,
        });
        await _db.SaveChangesAsync();

        _logger.LogWarning("Wrong second-factor code for user {UserId} (IP {ClientIp})", user.Id, clientIp);

        await this._wafService.ApplyLockoutIfNeededAsync(user);
    }



    private async Task<ActionResult?> CheckPasswordPolicyAsync(string? rawPassword)
    {
        if (string.IsNullOrEmpty(rawPassword))
        {
            return StatusCode(StatusCodes.Status400BadRequest, new FailureResponseModel
            {
                Detail = "A password must be provided"
            });
        }

        var (isValid, errors) = await PasswordPolicy.Validate(_systemSettings, rawPassword);
        if (isValid)
            return null;

        return StatusCode(StatusCodes.Status400BadRequest, new FailureResponseModel
        {
            Detail = string.Join(". ", errors) + "."
        });
    }



    private static string BuiltInDisplayName(string canonicalName)
    {
        var entry = BuiltInAdditionalPropertyDefinitionCatalogue.User.FirstOrDefault(e => e.CanonicalName == canonicalName)
            ?? throw new InvalidOperationException($"{canonicalName} isn't a built-in user additional property definition");

        return entry.Translations.TryGetValue(Common.WellKnownUserAdditionalProperties.DisplayNameLanguageCode, out var label)
            ? label
            : canonicalName;
    }
}
