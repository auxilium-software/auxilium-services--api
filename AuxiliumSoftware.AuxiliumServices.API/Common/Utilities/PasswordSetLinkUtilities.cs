using AuxiliumSoftware.AuxiliumServices.Common.EntityFramework;
using AuxiliumSoftware.AuxiliumServices.Common.EntityFramework.EntityModels;
using AuxiliumSoftware.AuxiliumServices.Common.EntityFramework.Enumerators;
using AuxiliumSoftware.AuxiliumServices.Common.Messaging.Interfaces;
using AuxiliumSoftware.AuxiliumServices.Common.Messaging.Models;
using AuxiliumSoftware.AuxiliumServices.Common.Messaging.Models.Enumerators;
using AuxiliumSoftware.AuxiliumServices.Common.Services;
using Microsoft.EntityFrameworkCore;
using System.Globalization;

namespace AuxiliumSoftware.AuxiliumServices.API.Common.Utilities
{
    public static class PasswordSetLinkUtilities
    {
        public sealed record LinkKind(
            int ExpiryHours,
            TimeSpan Cooldown,
            string EmailTemplate,
            string EmailSubject
        );

        public static readonly IReadOnlyDictionary<PasswordSetTokenReasonEnum, LinkKind> Kinds =
            new Dictionary<PasswordSetTokenReasonEnum, LinkKind>
            {
                [PasswordSetTokenReasonEnum.NewAccount]    = new(72, TimeSpan.FromMinutes(5), "AccountCreated", "Your Account Has Been Created"),
                [PasswordSetTokenReasonEnum.PasswordReset] = new(2,  TimeSpan.FromMinutes(5), "PasswordReset",  "Password Reset"),
            };

        public enum IssueResult
        {
            Sent,
            CoolingDown,
        }

        public static async Task<IssueResult> IssueAsync(
            AuxiliumDbContext db,
            IPasswordService passwordService,
            ISystemSettingsService systemSettings,
            IMessageQueueProducer messageQueue,
            UserEntityModel user,
            PasswordSetTokenReasonEnum reason,
            Guid actorUserId,
            CancellationToken ct = default
        )
        {
            if (!Kinds.TryGetValue(reason, out var kind))
                throw new ArgumentOutOfRangeException(nameof(reason), reason, "No link settings for this reason");

            var userId = user.Id;
            var cooldownStart = DateTime.UtcNow - kind.Cooldown;
            var recentlySent = await db.UserPasswordSetTokens.AnyAsync(t =>
                t.UserId == userId &&
                t.Reason == reason &&
                t.CreatedAtUtc > cooldownStart, ct);

            if (recentlySent)
                return IssueResult.CoolingDown;

            var oldTokens = await db.UserPasswordSetTokens
                .Where(t => t.UserId == userId && !t.UsedAtUtc.HasValue)
                .ToListAsync(ct);
            foreach (var t in oldTokens)
                t.UsedAtUtc = DateTime.UtcNow;

            var (rawToken, tokenHash) = passwordService.GeneratePasswordSetToken();

            db.UserPasswordSetTokens.Add(new PasswordSetTokenEntityModel
            {
                Id = Guid.NewGuid(),
                CreatedAtUtc = DateTime.UtcNow,
                CreatedByUserId = actorUserId,
                UserId = userId,
                TokenHash = tokenHash,
                ExpiresAtUtc = DateTime.UtcNow.AddHours(kind.ExpiryHours),
                UsedAtUtc = null,
                Reason = reason,
            });

            await db.SaveChangesAsync(ct);

            var portalBaseUrl = await systemSettings.GetStringAsync(SystemSettingKeyEnum.Instance_Navigation_PortalBaseUrl);
            await messageQueue.PublishAsync(new EmailQueueMessage
            {
                TargetUserId = userId,
                Subject = kind.EmailSubject,
                TemplateName = kind.EmailTemplate,
                Priority = EmailPriorityEnum.High,
                TemplateData = new Dictionary<string, string>
                {
                    ["reset_link"] = $"{portalBaseUrl}/set-initial-password?token={Uri.EscapeDataString(rawToken)}",
                    ["expiry_hours"] = kind.ExpiryHours.ToString(CultureInfo.InvariantCulture),
                }
            });

            return IssueResult.Sent;
        }
    }
}
