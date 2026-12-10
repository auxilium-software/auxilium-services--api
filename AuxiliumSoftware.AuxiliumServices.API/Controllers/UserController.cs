using AuxiliumSoftware.AuxiliumServices.API.Common.ControllerBases;
using AuxiliumSoftware.AuxiliumServices.API.Common.Utilities;
using AuxiliumSoftware.AuxiliumServices.API.Models;
using AuxiliumSoftware.AuxiliumServices.API.Models.User;
using AuxiliumSoftware.AuxiliumServices.API.Models.UserStatistic;
using AuxiliumSoftware.AuxiliumServices.API.Mappers;
using AuxiliumSoftware.AuxiliumServices.Common.Configuration;
using AuxiliumSoftware.AuxiliumServices.Common.DataTransferObjects;
using AuxiliumSoftware.AuxiliumServices.Common.EntityFramework;
using AuxiliumSoftware.AuxiliumServices.Common.EntityFramework.EntityModels;
using AuxiliumSoftware.AuxiliumServices.Common.EntityFramework.Enumerators;
using AuxiliumSoftware.AuxiliumServices.Common.Enumerators;
using AuxiliumSoftware.AuxiliumServices.Common.Messaging.Interfaces;
using AuxiliumSoftware.AuxiliumServices.Common.Messaging.Models;
using AuxiliumSoftware.AuxiliumServices.Common.Messaging.Models.Enumerators;
using AuxiliumSoftware.AuxiliumServices.Common.Services;
using AuxiliumSoftware.AuxiliumServices.Common.Utilities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;
using AuxiliumSoftware.AuxiliumServices.API.Common.Authorisation.Enumerators;
using AuxiliumSoftware.AuxiliumServices.API.Common.Authorisation.Misc;

namespace AuxiliumSoftware.AuxiliumServices.API.Controllers;

[ApiController]
[Route("/api/v3/users")]
[Tags("Users")]
public class UserController : LoggedInControllerBase
{
    private const int MaxPageSize = 100;

    private readonly IUserDocumentService _userDocService;
    private readonly IMessageQueueProducer _messageQueue;
    private readonly IPasswordService _passwordService;

    public UserController(
        ISystemSettingsService systemSettingsService,
        IConfiguration configuration,
        AuxiliumDbContext db,
        IWebApplicationFirewallService waf,
        ILogger<UserController> logger,
        ITotpService totpService,

        IUserDocumentService userDocService,
        IMessageQueueProducer messageQueue,
        IPasswordService passwordService
        )
        : base(systemSettingsService, configuration, db, waf, logger, totpService)
    {
        _userDocService = userDocService;
        _messageQueue = messageQueue;
        _passwordService = passwordService;
    }

    [HttpGet("")]
    [ProducesResponseType(typeof(PaginatedUsersResponseModel), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<PaginatedUsersResponseModel>> SearchUsers(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? sortBy = "createdAt",
        [FromQuery] string? sortOrder = "desc",
        [FromQuery] string? search = null
        )
    {
        try
        {
            var (user, error) = await GetCurrentUserAsync();
            if (error != null) return error;

            page = Math.Max(1, page);
            pageSize = Math.Clamp(pageSize, 1, MaxPageSize);

            var query = AccessPolicy.WhereViewerHas(
                Db.Users.AsQueryable(),
                user!,
                UserCapabilityEnum.ViewBasic
            );

            if (!string.IsNullOrEmpty(search))
            {
                var canSearchContact = AccessPolicy.HasGlobalUserCapability(user!, UserCapabilityEnum.ViewContact);
                var canSearchAddress = AccessPolicy.HasGlobalUserCapability(user!, UserCapabilityEnum.ViewAddress);

                // postcodes are stored normalised (upper case, single spaces), so match on the same shape
                var postcodeSearch = UserDetailsUtilities.NormalisePostcode(search) ?? search;

                query = query.Where(u =>
                    (u.FullName != null && u.FullName.Contains(search))
                    || (canSearchContact && u.EmailAddress != null && u.EmailAddress.Contains(search))
                    || (canSearchContact && u.TelephoneNumber != null && u.TelephoneNumber.Contains(search))
                    || (canSearchAddress && u.Postcode != null && u.Postcode.Contains(postcodeSearch))
                );
            }

            if (string.Equals(sortBy, "email", StringComparison.OrdinalIgnoreCase)
                && !AccessPolicy.HasGlobalUserCapability(user!, UserCapabilityEnum.ViewContact))
            {
                sortBy = "fullName";
            }

            query = ControllerUtilities.ApplySortingForUsers(query, sortBy, sortOrder);

            var total = await query.CountAsync();
            var totalPages = (int)Math.Ceiling(total / (double)pageSize);

            var users = await query
                .Include(u => u.AdditionalProperties)
                .Include(u => u.Files)
                .AsSplitQuery()
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();

            var accessByUser = await AccessPolicy.GetUserAccessManyAsync(user!, users.Select(u => u.Id));
            var userResponses = users
                .Select(u => ControllerUtilities.UserMapToUserResponseModel(u, accessByUser[u.Id]))
                .ToList();

            var response = new PaginatedUsersResponseModel
            {
                Users = userResponses,
                Total = total,
                Page = page,
                PerPage = pageSize,
                TotalPages = totalPages,
                HasMore = page < totalPages
            };

            return StatusCode(StatusCodes.Status200OK, response);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed to search users");
            return StatusCode(StatusCodes.Status500InternalServerError, new FailureResponseModel
            {
                Detail = "Failed to fetch users"
            });
        }
    }

    [ApiExplorerSettings(IgnoreApi = true)]
    [HttpGet("statistics")]
    [ProducesResponseType(typeof(UserStatisticsResponseModel), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<UserStatisticsResponseModel>> GetUserStatistics(
        [FromQuery] string period = "week"
    )
    {
        try
        {
            var (user, error) = await GetCurrentUserAsync();
            if (error != null) return error;

            var adminError = await RequireAdminAsync();
            if (adminError != null) return adminError;

            var now = DateTime.UtcNow;
            var totalUsers = await Db.Users.CountAsync();

            // calculate growth percentage from last month
            var startOfThisMonth = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            var startOfLastMonth = startOfThisMonth.AddMonths(-1);

            var usersCreatedThisMonth = await Db.Users
                .CountAsync(u => u.CreatedAtUtc >= startOfThisMonth);
            var usersCreatedLastMonth = await Db.Users
                .CountAsync(u => u.CreatedAtUtc >= startOfLastMonth && u.CreatedAtUtc < startOfThisMonth);

            double growthPercentage = 0;
            if (usersCreatedLastMonth > 0)
            {
                growthPercentage = Math.Round(
                    ((double)(usersCreatedThisMonth - usersCreatedLastMonth) / usersCreatedLastMonth) * 100,
                    1
                );
            }


            var growthData = await UserStatisticsCalculationUtilities.GetUserGrowthData(this.Db, period, now);
            var languageDistribution = await UserStatisticsCalculationUtilities.GetLanguageDistributionData(this.Db);


            // additional stats
            var adminCount = await Db.Users.CountAsync(u => u.IsAdministrator);
            var caseWorkerCount = await Db.Users.CountAsync(u => u.IsCaseWorker);
            var caseWorkerManagerCount = await Db.Users.CountAsync(u => u.IsCaseWorkerManager);
            var regularUserCount = totalUsers - adminCount - caseWorkerCount;

            var response = new UserStatisticsResponseModel
            {
                TotalUsers = totalUsers,
                GrowthPercentage = growthPercentage,
                UsersCreatedThisMonth = usersCreatedThisMonth,
                UsersCreatedLastMonth = usersCreatedLastMonth,

                GrowthChart = growthData,
                LanguageDistribution = languageDistribution,

                UserTypeBreakdown = new UserTypeBreakdownModel
                {
                    Admins = adminCount,
                    CaseWorkers = caseWorkerCount,
                    CaseWorkerManagers = caseWorkerManagerCount,
                    RegularUsers = regularUserCount,
                },

                GeneratedAt = now
            };

            return StatusCode(StatusCodes.Status200OK, response);
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to fetch user statistics");
            return StatusCode(StatusCodes.Status500InternalServerError, new FailureResponseModel
            {
                Detail = "Failed to fetch user statistics"
            });
        }
    }









    [HttpPost("")]
    [ProducesResponseType(typeof(UserResponseModel), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<UserResponseModel>> CreateUser(
    [FromBody] AdminCreateUserRequestModel request)
    {
        try
        {
            var (user, error) = await GetCurrentUserAsync();
            if (error != null) return error;

            var adminError = await RequireAdminAsync();
            if (adminError != null) return adminError;

            var totpError = await RequireTotpAsync(user!.Id);
            if (totpError != null) return totpError;

            if (!UserDetailsUtilities.IsSafeEmailAddress(request.EmailAddress))
            {
                return StatusCode(StatusCodes.Status400BadRequest, new FailureResponseModel
                {
                    Detail = "Please enter a valid email address"
                });
            }

            if (!UserDetailsUtilities.IsSafeFullName(request.FullName))
            {
                return StatusCode(StatusCodes.Status400BadRequest, new FailureResponseModel
                {
                    Detail = UserDetailsUtilities.FullNameRules
                });
            }

            var emailAddress = request.EmailAddress.Trim();

            // check for existing email
            var emailExists = await Db.Users
                .AnyAsync(u => u.EmailAddress == emailAddress);

            if (emailExists)
            {
                return StatusCode(StatusCodes.Status409Conflict, new FailureResponseModel
                {
                    Detail = "A user with this email address already exists"
                });
            }

            var userId = UUIDUtilities.GenerateV5(DatabaseObjectTypeEnum.User);

            var newUser = new UserEntityModel
            {
                Id = userId,
                CreatedAtUtc = DateTime.UtcNow,
                CreatedByUserId = user.Id,
                EmailAddress = emailAddress,
                FullName = UserDetailsUtilities.NormaliseText(request.FullName)!,
                LanguagePreference = request.LanguagePreference,
                PasswordHash = string.Empty, // no password yet - set via token
                AllowLogin = false,          // locked until password is set
                MustChangePassword = true,
                HasEmailAddressBeenVerified = false,
                DeletionRequested = false,
                IsAdministrator = false,
                IsCaseWorker = false,
                IsCaseWorkerManager = false,
            };

            Db.Users.Add(newUser);

            // generate password-set token
            // must come from PasswordService so it matches HashToken() in set-initial-password
            var (rawToken, tokenHash) = _passwordService.GeneratePasswordSetToken();

            var passwordToken = new PasswordSetTokenEntityModel
            {
                Id = Guid.NewGuid(),
                CreatedAtUtc = DateTime.UtcNow,
                CreatedByUserId = user.Id,
                UserId = userId,
                TokenHash = tokenHash,
                ExpiresAtUtc = DateTime.UtcNow.AddHours(72),
                UsedAtUtc = null,
                Reason = PasswordSetTokenReasonEnum.NewAccount,
            };

            Db.UserPasswordSetTokens.Add(passwordToken);
            await Db.SaveChangesAsync();

            // send the welcome/password-set email
            var portalBaseUrl = await SystemSettings.GetStringAsync(SystemSettingKeyEnum.Instance_Navigation_PortalBaseUrl);
            await _messageQueue.PublishAsync(new EmailQueueMessage
            {
                TargetUserId = newUser.Id,
                Subject = "Your Account Has Been Created",
                TemplateName = "AccountCreated",
                Priority = EmailPriorityEnum.High,
                TemplateData = new Dictionary<string, string>
                {
                    ["reset_link"] = $"{portalBaseUrl}/set-initial-password?token={Uri.EscapeDataString(rawToken)}",
                    ["expiry_hours"] = "72",
                }
            });

            await _userDocService.WriteToAuditLog(
                actorUserId: user.Id,
                targetUserId: newUser.Id,
                entityType: UserEntityTypeEnum.User,
                entityId: newUser.Id,
                actionType: AuditLogActionTypeEnum.Creation
            );

            Logger.LogInformation(
                "User {NewUserId} ({Email}) created by admin {AdminId}",
                userId, newUser.EmailAddress, user.Id
            );

            var newUserAccess = await AccessPolicy.GetUserAccessAsync(user, newUser.Id) ?? UserAccess.None;
            return StatusCode(StatusCodes.Status201Created, ControllerUtilities.UserMapToUserResponseModel(newUser, newUserAccess));
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to create user");
            return StatusCode(StatusCodes.Status500InternalServerError, new FailureResponseModel
            {
                Detail = "Failed to create user"
            });
        }
    }
}

