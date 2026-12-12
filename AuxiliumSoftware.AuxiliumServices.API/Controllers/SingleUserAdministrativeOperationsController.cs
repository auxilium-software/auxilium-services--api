using AuxiliumSoftware.AuxiliumServices.API.Common.Authorisation.Misc;
using AuxiliumSoftware.AuxiliumServices.API.Common.ControllerBases;
using AuxiliumSoftware.AuxiliumServices.API.Common.Utilities;
using AuxiliumSoftware.AuxiliumServices.API.Models;
using AuxiliumSoftware.AuxiliumServices.API.Models.User;
using AuxiliumSoftware.AuxiliumServices.Common.EntityFramework;
using AuxiliumSoftware.AuxiliumServices.Common.EntityFramework.EntityModels;
using AuxiliumSoftware.AuxiliumServices.Common.EntityFramework.Enumerators;
using AuxiliumSoftware.AuxiliumServices.Common.Enumerators;
using AuxiliumSoftware.AuxiliumServices.Common.Messaging.Interfaces;
using AuxiliumSoftware.AuxiliumServices.Common.Messaging.Models;
using AuxiliumSoftware.AuxiliumServices.Common.Messaging.Models.Enumerators;
using AuxiliumSoftware.AuxiliumServices.Common.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;

namespace AuxiliumSoftware.AuxiliumServices.API.Controllers
{
    [ApiController]
    [Route("/api/v3/users/{userId:guid}")]
    [Tags("Users")]
    public class SingleUserAdministrativeOperationsController : LoggedInControllerBase
    {
        private readonly IUserDocumentService _userDocService;
        private readonly IMessageQueueProducer _messageQueue;
        private readonly IMessageQueueProducer _messageQueueProducer;
        private readonly IPasswordService _passwordService;
        private readonly IFileDocumentService _fileService;

        public SingleUserAdministrativeOperationsController(
            ISystemSettingsService systemSettingsService,
            IConfiguration configuration,
            AuxiliumDbContext db,
            IWebApplicationFirewallService waf,
            ILogger<SingleUserAdministrativeOperationsController> logger,
            IMessageQueueProducer messageQueue,
            ITotpService totpService,

            IUserDocumentService userDocService,
            IMessageQueueProducer messageQueueProducer,
            IPasswordService passwordService,
            IFileDocumentService fileService
            )
            : base(systemSettingsService, configuration, db, waf, logger, totpService)
        {
            _userDocService = userDocService;
            _messageQueue = messageQueue;
            _messageQueueProducer = messageQueueProducer;
            _passwordService = passwordService;
            _fileService = fileService;
        }


        [HttpPatch("permissions")]
        [ProducesResponseType(typeof(UserResponseModel), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<UserResponseModel>> UpdatePermissions(
        Guid userId,
        [FromBody] UpdatePermissionsRequestModel request
    )
        {
            try
            {
                var (user, error) = await GetCurrentUserAsync();
                if (error != null) return error;

                var adminError = await RequireAdminAsync();
                if (adminError != null) return adminError;

                var totpError = await RequireTotpAsync(user!.Id);
                if (totpError != null) return totpError;

                var userDoc = await Db.Users
                    .Include(u => u.AdditionalProperties)
                    .FirstOrDefaultAsync(u => u.Id == userId);

                if (userDoc == null)
                {
                    return StatusCode(StatusCodes.Status404NotFound, new FailureResponseModel { Detail = "User not found" });
                }

                // Prevent admins from removing their own admin rights
                if (userId == user!.Id && request.IsAdministrator == false && userDoc.IsAdministrator)
                {
                    return StatusCode(StatusCodes.Status400BadRequest, new FailureResponseModel
                    {
                        Detail = "You cannot remove your own administrator privileges"
                    });
                }

                var changes = new List<string>();

                if (request.IsAdministrator.HasValue && userDoc.IsAdministrator != request.IsAdministrator.Value)
                {
                    userDoc.IsAdministrator = request.IsAdministrator.Value;
                    changes.Add(request.IsAdministrator.Value ? "Granted admin" : "Revoked admin");
                }

                if (request.IsCaseWorkerManager.HasValue && userDoc.IsCaseWorkerManager != request.IsCaseWorkerManager.Value)
                {
                    userDoc.IsCaseWorkerManager = request.IsCaseWorkerManager.Value;
                    changes.Add(request.IsCaseWorkerManager.Value ? "Granted case worker manager" : "Revoked case worker manager");
                }

                if (request.IsCaseWorker.HasValue && userDoc.IsCaseWorker != request.IsCaseWorker.Value)
                {
                    userDoc.IsCaseWorker = request.IsCaseWorker.Value;
                    changes.Add(request.IsCaseWorker.Value ? "Granted case worker" : "Revoked case worker");
                }

                if (changes.Count > 0)
                {
                    userDoc.LastUpdatedAtUtc = DateTime.UtcNow;
                    userDoc.LastUpdatedByUserId = user.Id;

                    await Db.SaveChangesAsync();

                    Logger.LogWarning(
                        "Permissions updated for user {UserId} by admin {AdminId}: {Changes}",
                        userId, user.Id, string.Join(", ", changes)
                    );
                }

                var targetAccess = await AccessPolicy.GetUserAccessAsync(user!, userDoc.Id) ?? UserAccess.None;
                return StatusCode(StatusCodes.Status200OK, ControllerUtilities.UserMapToUserResponseModel(userDoc, targetAccess));
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Failed to update permissions for user {UserId}", userId);
                return StatusCode(StatusCodes.Status500InternalServerError, new FailureResponseModel
                {
                    Detail = "Failed to update permissions"
                });
            }
        }

        /*
        [HttpPost("block")]
        [ProducesResponseType(typeof(object), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult> SetUserBlocked(
            Guid userId,
            [FromBody] SetBlockedRequestModel request
        )
        {
            try
            {
                var (user, error) = await GetCurrentUserAsync();
                if (error != null) return error;


                var totpError = await RequireTotpAsync(user!.Id);
                if (totpError != null) return totpError;

                var userDoc = await Db.Users.FirstOrDefaultAsync(u => u.Id == userId);

                if (userDoc == null)
                {
                    return NotFound(new FailureResponseModel { Detail = "User not found" });
                }

                // Prevent admins from blocking themselves
                if (userId == user!.Id)
                {
                    return BadRequest(new FailureResponseModel
                    {
                        Detail = "You cannot block your own account"
                    });
                }

                userDoc.AllowLogin = !request.Blocked;
                userDoc.LastUpdatedAt = DateTime.UtcNow;
                userDoc.LastUpdatedBy = user.Id;

                await Db.SaveChangesAsync();

                var action = request.Blocked ? "user.blocked" : "user.unblocked";
                var desc = request.Blocked
                    ? "Login blocked - user can no longer sign in"
                    : "Login unblocked - user can sign in again";

                await WriteAuditLog(userId, user.Id, action, desc);

                Logger.LogInformation(
                    "User {UserId} {Action} by admin {AdminId}",
                    userId, request.Blocked ? "blocked" : "unblocked", user.Id
                );

                return Ok(new { blocked = request.Blocked, allowLogin = userDoc.AllowLogin });
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Failed to update block status for user {UserId}", userId);
                return StatusCode(500, new FailureResponseModel
                {
                    Detail = "Failed to update block status"
                });
            }
        }
        */

        /*
        [HttpGet("audit-log")]
        [ProducesResponseType(typeof(List<AuditLogEntryModel>), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<List<AuditLogEntryModel>>> GetAuditLog(
            Guid userId,
            [FromQuery] int limit = 50
        )
        {
            try
            {
                var (user, error) = await GetCurrentUserAsync();
                if (error != null) return error;
                var adminError = await this.RequireAdminAsync();
                if (adminError != null) return adminError;

                var entries = await Db.AuditLogs
                    .Where(a => a.TargetUserId == userId)
                    .OrderByDescending(a => a.Timestamp)
                    .Take(limit)
                    .Select(a => new AuditLogEntryModel
                    {
                        Id = a.Id,
                        Timestamp = a.Timestamp,
                        Action = a.Action,
                        Description = a.Description,
                        Actor = a.ActorName
                    })
                    .ToListAsync();

                return Ok(entries);
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Failed to fetch audit log for user {UserId}", userId);
                return StatusCode(500, new FailureResponseModel
                {
                    Detail = "Failed to fetch audit log"
                });
            }
        }
        */

        [HttpPost("force-password-reset")]
        [ProducesResponseType(typeof(object), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult> ForcePasswordReset(Guid userId)
        {
            try
            {
                var (user, error) = await GetCurrentUserAsync();
                if (error != null) return error;

                var adminError = await RequireAdminAsync();
                if (adminError != null) return adminError;

                var totpError = await RequireTotpAsync(user!.Id);
                if (totpError != null) return totpError;

                var userDoc = await Db.Users.FirstOrDefaultAsync(u => u.Id == userId);

                if (userDoc == null)
                {
                    return StatusCode(StatusCodes.Status404NotFound, new FailureResponseModel { Detail = "User not found" });
                }

                if (userDoc.MustChangePassword)
                {
                    return StatusCode(StatusCodes.Status409Conflict, new { success = true, message = "Password reset already pending" });
                }

                userDoc.MustChangePassword = true;
                userDoc.LastUpdatedAtUtc = DateTime.UtcNow;
                userDoc.LastUpdatedByUserId = user!.Id;

                await _messageQueueProducer.PublishAsync(new EmailQueueMessage
                {
                    TargetUserId = userDoc.Id,
                    Subject = "Password Change Required",
                    TemplateName = "ForcePasswordReset",
                    Priority = EmailPriorityEnum.High,
                    TemplateData = new Dictionary<string, string>
                        {
                            { "displayName", userDoc.FullName },
                            { "userId", userDoc.Id.ToString() }
                        }
                });

                await Db.SaveChangesAsync();

                Logger.LogInformation(
                    "Password reset forced for user {UserId} by admin {AdminId}",
                    userId, user.Id
                );

                return StatusCode(StatusCodes.Status200OK, new { success = true });
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Failed to force password reset for user {UserId}", userId);
                return StatusCode(StatusCodes.Status500InternalServerError, new FailureResponseModel
                {
                    Detail = "Failed to force password reset"
                });
            }
        }


        [HttpDelete("")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType(typeof(FailureResponseModel), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(typeof(FailureResponseModel), StatusCodes.Status409Conflict)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult> DeleteUser(Guid userId)
        {
            try
            {
                var (user, error) = await GetCurrentUserAsync();
                if (error != null) return error;

                var adminError = await RequireAdminAsync();
                if (adminError != null) return adminError;

                var totpError = await RequireTotpAsync(user!.Id);
                if (totpError != null) return totpError;

                // prevent self-deletion
                if (userId == user!.Id)
                {
                    return StatusCode(StatusCodes.Status400BadRequest, new FailureResponseModel
                    {
                        Detail = "You cannot delete your own account"
                    });
                }

                var targetExists = await Db.Users.AnyAsync(u => u.Id == userId);
                if (!targetExists)
                {
                    return StatusCode(StatusCodes.Status404NotFound, new FailureResponseModel { Detail = "Target User not found" });
                }

                var blockers = await GetUserDeletionBlockersAsync(userId);
                if (blockers.Count > 0)
                {
                    return StatusCode(StatusCodes.Status409Conflict, new FailureResponseModel
                    {
                        Detail = $"This user cannot be deleted because other records still depend on them: {string.Join("; ", blockers)}."
                    });
                }

                var actorUserId = user.Id;
                var strategy = Db.Database.CreateExecutionStrategy();

                await strategy.ExecuteAsync(async () =>
                {
                    Db.ChangeTracker.Clear();
                    await using var transaction = await Db.Database.BeginTransactionAsync();

                    await Db.Log_UserModificationEvents
                        .Where(e => e.UserId == userId)
                        .ExecuteDeleteAsync();
                    await Db.UserWemwbsAssessments
                        .Where(w => w.UserId == userId)
                        .ExecuteDeleteAsync();

                    var fileIds = await Db.UserFiles
                        .Where(f => f.UserId == userId)
                        .Select(f => f.Id)
                        .ToListAsync();
                    foreach (var fileId in fileIds)
                    {
                        await _fileService.DeleteUserFileAsync(fileId);
                    }

                    var userDoc = await Db.Users.FirstOrDefaultAsync(u => u.Id == userId);
                    if (userDoc != null)
                    {
                        Db.Users.Remove(userDoc);
                    }

                    await _userDocService.WriteToAuditLog(
                        actorUserId: actorUserId,
                        targetUserId: actorUserId,
                        entityType: UserEntityTypeEnum.User,
                        entityId: userId,
                        actionType: AuditLogActionTypeEnum.Deletion
                    );

                    await Db.SaveChangesAsync();
                    await transaction.CommitAsync();
                });

                Logger.LogWarning(
                    "User {UserId} deleted by admin {AdminId}",
                    userId, actorUserId
                );

                return StatusCode(StatusCodes.Status204NoContent);
            }
            catch (DbUpdateConcurrencyException)
            {
                return StatusCode(StatusCodes.Status409Conflict, new FailureResponseModel
                {
                    Detail = "This user was changed while they were being deleted. Please try again."
                });
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Failed to delete user {UserId}", userId);
                return StatusCode(StatusCodes.Status500InternalServerError, new FailureResponseModel
                {
                    Detail = "Failed to delete user"
                });
            }
        }


        [HttpPost("reset-password")]
        public async Task<IActionResult> ResetPassword(Guid userId)
        {
            var (user, error) = await GetCurrentUserAsync();
            if (error != null) return error;

            var adminError = await RequireAdminAsync();
            if (adminError != null) return adminError;

            var target = await Db.Users.FindAsync(userId);
            if (target == null) return StatusCode(StatusCodes.Status404NotFound);

            // invalidate any existing unused tokens for this user
            var oldTokens = await Db.UserPasswordSetTokens
                .Where(t => t.UserId == userId && !t.UsedAtUtc.HasValue)
                .ToListAsync();
            foreach (var t in oldTokens)
                t.UsedAtUtc = DateTime.UtcNow;

            // must come from PasswordService so it matches HashToken() in set-initial-password
            var (rawToken, tokenHash) = _passwordService.GeneratePasswordSetToken();

            var token = new PasswordSetTokenEntityModel
            {
                Id = Guid.NewGuid(),
                CreatedAtUtc = DateTime.UtcNow,
                CreatedByUserId = user!.Id,
                UserId = userId,
                TokenHash = tokenHash,
                ExpiresAtUtc = DateTime.UtcNow.AddHours(72),
                UsedAtUtc = null,
                Reason = PasswordSetTokenReasonEnum.PasswordReset,
            };

            Db.UserPasswordSetTokens.Add(token);
            await Db.SaveChangesAsync();

            // queue the email - keys must match the PasswordReset template in the task runner
            var portalBaseUrl = await SystemSettings.GetStringAsync(SystemSettingKeyEnum.Instance_Navigation_PortalBaseUrl);
            await _messageQueue.PublishAsync(new EmailQueueMessage
            {
                TargetUserId = target.Id,
                Subject = "Password Reset",
                TemplateName = "PasswordReset",
                Priority = EmailPriorityEnum.High,
                TemplateData = new Dictionary<string, string>
                {
                    ["reset_link"] = $"{portalBaseUrl}/set-initial-password?token={Uri.EscapeDataString(rawToken)}",
                    ["expiry_hours"] = "72",
                }
            });

            Logger.LogInformation(
                "Password reset token generated for user {UserId} by admin {AdminId}",
                userId, user.Id
            );

            return StatusCode(StatusCodes.Status200OK, new { success = true });
        }

        /*
        [HttpPost("expire-password")]
        public async Task<IActionResult> ExpirePassword(Guid userId)
        {
            var (user, error) = await GetCurrentUserAsync();
            if (error != null) return error;

            var adminError = await RequireAdminAsync();
            if (adminError != null) return adminError;

            var target = await Db.Users.FindAsync(userId);
            if (target == null) return NotFound();

            // lock them out immediately
            target.AllowLogin = false;

            // invalidate existing tokens
            var oldTokens = await Db.PasswordSetTokens
                .Where(t => t.UserId == userId && !t.UsedAt.HasValue)
                .ToListAsync();
            foreach (var t in oldTokens)
                t.UsedAt = DateTime.UtcNow;

            // must come from PasswordService so it matches HashToken() in set-initial-password
            var (rawToken, tokenHash) = _passwordService.GeneratePasswordSetToken();

            var token = new PasswordSetTokenEntityModel
            {
                Id = Guid.NewGuid(),
                CreatedAt = DateTime.UtcNow,
                CreatedBy = user!.Id,
                UserId = userId,
                TokenHash = tokenHash,
                ExpiresAt = DateTime.UtcNow.AddHours(72),
                UsedAt = null,
                Reason = PasswordSetTokenReasonEnum.PasswordExpired,
            };

            Db.PasswordSetTokens.Add(token);
            await Db.SaveChangesAsync();

            // TODO: also kill any active sessions for this user

            // queue the email
            await _messageQueue.PublishAsync(new EmailQueueMessage
            {
                TargetUserId = target.Id,
                Subject = "Password Expired",
                TemplateName = "PasswordExpired",
                Priority = EmailPriorityEnum.High,
                TemplateData = new Dictionary<string, string>
                {
                    ["fullName"] = target.FullName,
                    ["resetToken"] = rawToken,
                    ["expiryHours"] = "72",
                }
            });

            Logger.LogWarning(
                "Password expired for user {UserId} by admin {AdminId}",
                userId, user.Id
            );

            return Ok(new { success = true });
        }
        */

        [HttpGet("audit-log")]
        [ProducesResponseType(typeof(List<UserAuditLogEntryResponseModel>), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> AuditLog(Guid userId, [FromQuery] int limit = 50)
        {
            try
            {
                var (user, error) = await GetCurrentUserAsync();
                if (error != null) return error;

                var adminError = await RequireAdminAsync();
                if (adminError != null) return adminError;

                var targetExists = await Db.Users.AnyAsync(u => u.Id == userId);
                if (!targetExists)
                    return StatusCode(StatusCodes.Status404NotFound,
                        new FailureResponseModel { Detail = "User not found" });

                var entries = await Db.Log_UserModificationEvents
                    .Where(e => e.UserId == userId)
                    .Include(e => e.CreatedByUser)
                    .Include(e => e.User)
                    .OrderByDescending(e => e.CreatedAtUtc)
                    .Take(Math.Min(limit, 200))
                    .ToListAsync();

                var result = entries.Select(e => new UserAuditLogEntryResponseModel
                {
                    Id = e.Id,
                    CreatedAt = e.CreatedAtUtc,
                    CreatedBy = e.CreatedByUserId,
                    CreatedByName = e.CreatedByUser?.FullName,
                    TargetUserId = e.UserId,
                    TargetUserIdName = e.User?.FullName,
                    EntityType = e.EntityType,
                    EntityId = e.EntityId,
                    Action = e.Action,

                    PropertyName = e.PropertyName,
                    PreviousValue = e.PreviousValue,
                    NewValue = e.NewValue,

                    Description = BuildDescription(e.Action, e.EntityType, e.UserId, e.EntityId, e.PropertyName, e.PreviousValue, e.NewValue)
                }).ToList();

                return StatusCode(StatusCodes.Status200OK, result);
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Failed to fetch audit log for user {UserId}", userId);
                return StatusCode(StatusCodes.Status500InternalServerError,
                    new FailureResponseModel { Detail = "Failed to fetch audit log" });
            }
        }













        private async Task<List<string>> GetUserDeletionBlockersAsync(Guid userId)
        {
            var counts = new (string Description, int Count)[]
            {
                ("cases they are a client on",                      await Db.CaseClients.CountAsync(c => c.UserId == userId)),
                ("cases they are a worker on",                      await Db.CaseWorkers.CountAsync(w => w.UserId == userId)),
                ("case messages they sent",                         await Db.CaseMessages.CountAsync(m => m.SenderUserId == userId)),
                ("case audit log entries they made",                await Db.Log_CaseModificationEvents.CountAsync(e => e.CreatedByUserId == userId)),
                ("audit log entries they made about other users",   await Db.Log_UserModificationEvents.CountAsync(e => e.CreatedByUserId == userId && e.UserId != userId)),
                ("wellbeing assessments they made for other users", await Db.UserWemwbsAssessments.CountAsync(w => w.CreatedByUserId == userId && w.UserId != userId)),
                ("case merges they carried out",                    await Db.Log_CaseMergeEvents.CountAsync(e => e.CreatedByUserId == userId)),
                ("user merges they carried out or were part of",    await Db.Log_UserMergeEvents.CountAsync(e => e.CreatedByUserId == userId || e.SurvivorUserId == userId || e.TombstoneUserId == userId)),
                ("users merged into them",                          await Db.Users.CountAsync(u => u.MergedIntoUserId == userId)),
            };

            return counts
                .Where(c => c.Count > 0)
                .Select(c => $"{c.Description} ({c.Count})")
                .ToList();
        }

        private static string BuildDescription(
            AuditLogActionTypeEnum action,
            UserEntityTypeEnum entityType,
            Guid targetUserId,
            Guid? entityId,
            string? propertyName,
            string? oldValue,
            string? newValue
        )
        {
            var entity = entityType switch
            {
                UserEntityTypeEnum.User => "user account",
                UserEntityTypeEnum.User_AdditionalProperty => "additional property",
                UserEntityTypeEnum.User_File => "file",
                _ => entityType.ToString()
            };

            return action switch
            {
                AuditLogActionTypeEnum.Creation => $"Created {entity}",
                AuditLogActionTypeEnum.Deletion when entityType == UserEntityTypeEnum.User && entityId != null && entityId != targetUserId
                    => $"Deleted another {entity} ({entityId})",
                AuditLogActionTypeEnum.Deletion => $"Deleted {entity}",
                AuditLogActionTypeEnum.Upload => $"Uploaded {entity}",
                AuditLogActionTypeEnum.View => $"Viewed {entity}",
                AuditLogActionTypeEnum.Modification when propertyName != null
                    => $"Updated {entity}: {propertyName}" +
                       (oldValue != null && newValue != null ? $" ({oldValue} -> {newValue})" : ""),
                AuditLogActionTypeEnum.Modification => $"Modified {entity}",
                _ => action.ToString()
            };
        }
    }
}
