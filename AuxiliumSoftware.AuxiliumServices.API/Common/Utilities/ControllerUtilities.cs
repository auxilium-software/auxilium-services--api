using AuxiliumSoftware.AuxiliumServices.API.Common.Authorisation.Enumerators;
using AuxiliumSoftware.AuxiliumServices.API.Common.Authorisation.Misc;
using AuxiliumSoftware.AuxiliumServices.API.Mappers;
using AuxiliumSoftware.AuxiliumServices.API.Models.Case;
using AuxiliumSoftware.AuxiliumServices.API.Models.User;
using AuxiliumSoftware.AuxiliumServices.Common.DataTransferObjects;
using AuxiliumSoftware.AuxiliumServices.Common.EntityFramework;
using AuxiliumSoftware.AuxiliumServices.Common.EntityFramework.EntityModels;
using AuxiliumSoftware.AuxiliumServices.Common.EntityFramework.Enumerators;
using AuxiliumSoftware.AuxiliumServices.Common.Services;
using AuxiliumSoftware.AuxiliumServices.Common.Services.Implementations;
using Microsoft.EntityFrameworkCore;

namespace AuxiliumSoftware.AuxiliumServices.API.Common.Utilities
{
    public static class ControllerUtilities
    {
        public static IQueryable<UserEntityModel> ApplySortingForUsers(
            IQueryable<UserEntityModel> query,
            string? sortBy,
            string? sortOrder
        )
        {
            var descending = sortOrder?.ToLower() == "desc";

            return sortBy?.ToLower() switch
            {
                "createdat" => descending
                    ? query.OrderByDescending(u => u.CreatedAtUtc)
                    : query.OrderBy(u => u.CreatedAtUtc),
                "fullname" => descending
                    ? query.OrderByDescending(u => u.FullName)
                    : query.OrderBy(u => u.FullName),
                "email" => descending
                    ? query.OrderByDescending(u => u.EmailAddress)
                    : query.OrderBy(u => u.EmailAddress),
                _ => query.OrderByDescending(u => u.CreatedAtUtc)
            };
        }
        public static IQueryable<CaseEntityModel> ApplySortingForCases(
            IQueryable<CaseEntityModel> query,
            string? sortBy,
            string? sortOrder
        )
        {
            var descending = sortOrder?.ToLower() == "desc";

            return sortBy?.ToLower() switch
            {
                "createdat" => descending
                    ? query.OrderByDescending(c => c.CreatedAtUtc)
                    : query.OrderBy(c => c.CreatedAtUtc),
                "updatedat" => descending
                    ? query.OrderByDescending(c => c.LastUpdatedAtUtc)
                    : query.OrderBy(c => c.LastUpdatedAtUtc),
                "title" => descending
                    ? query.OrderByDescending(c => c.Title)
                    : query.OrderBy(c => c.Title),
                "status" => descending
                    ? query.OrderByDescending(c => c.Status)
                    : query.OrderBy(c => c.Status),
                _ => query.OrderByDescending(c => c.CreatedAtUtc)
            };
        }













        public static UserResponseModel UserMapToUserResponseModel(UserEntityModel userDoc, UserAccess access)
        {
            bool canSeeContact = access.Has(UserCapabilityEnum.ViewContact);
            bool canSeeAddress = access.Has(UserCapabilityEnum.ViewAddress);
            bool canSeeProperties = access.Has(UserCapabilityEnum.ViewProperties);
            bool canSeeFiles = access.Has(UserCapabilityEnum.ViewFiles);
            bool canSeeStatus = access.Has(UserCapabilityEnum.ViewAccountStatus);

            return new UserResponseModel
            {
                ID = userDoc.Id,
                CreatedAt = userDoc.CreatedAtUtc,
                CreatedBy = canSeeStatus ? userDoc.CreatedByUserId : null,
                LastUpdatedAt = canSeeStatus ? userDoc.LastUpdatedAtUtc : null,
                LastUpdatedBy = canSeeStatus ? userDoc.LastUpdatedByUserId : null,

                EmailAddress = canSeeContact ? userDoc.EmailAddress ?? string.Empty : "[REDACTED]",
                FullName = userDoc.FullName ?? string.Empty,
                LanguagePreference = canSeeContact ? userDoc.LanguagePreference ?? string.Empty : "[REDACTED]",

                TelephoneNumber = canSeeContact ? userDoc.TelephoneNumber ?? string.Empty : "[REDACTED]",
                DateOfBirth = canSeeContact ? userDoc.DateOfBirth : null,

                AddressLine1 = canSeeAddress ? userDoc.AddressLine1 ?? string.Empty : "[REDACTED]",
                AddressLine2 = canSeeAddress ? userDoc.AddressLine2 ?? string.Empty : "[REDACTED]",
                Town = canSeeAddress ? userDoc.Town ?? string.Empty : "[REDACTED]",
                County = canSeeAddress ? userDoc.County ?? string.Empty : "[REDACTED]",
                Postcode = canSeeAddress ? userDoc.Postcode ?? string.Empty : "[REDACTED]",
                Country = canSeeAddress ? userDoc.Country ?? string.Empty : "[REDACTED]",

                AdditionalProperties = canSeeProperties
                    ? AdditionalPropertyMapper.ToSubStructureDictionary(userDoc.AdditionalProperties)
                    : new Dictionary<string, AdditionalPropertySubStructureDTO>(),
                Files = canSeeFiles
                    ? userDoc.Files?.Select(f => $"auxlfs://localhost/user-file/{f.Id}").ToList() ?? new List<string>()
                    : new List<string>(),

                IsEmailVerified = canSeeStatus ? userDoc.HasEmailAddressBeenVerified : null,
                AllowLogin = canSeeStatus ? userDoc.AllowLogin : null,
                IsAdministrator = canSeeStatus ? userDoc.IsAdministrator : null,
                IsCaseWorkerManager = canSeeStatus ? userDoc.IsCaseWorkerManager : null,
                IsCaseWorker = canSeeStatus ? userDoc.IsCaseWorker : null,
                OnboardingCompletedAt = canSeeStatus ? userDoc.OnboardingCompletedAtUtc : null,
            };
        }

        public static CaseResponseModel CaseMapToCaseResponseModel(
            CaseEntityModel caseEntity,
            CaseAccess access,
            IEnumerable<LogCaseModificationEventEntityModel>? caseModificationEvents = null
        )
        {
            bool canSeeInternal = access.Has(CaseCapabilityEnum.ViewInternalDetail);
            bool canSeeProperties = access.Has(CaseCapabilityEnum.ViewProperties);
            bool canSeeFiles = access.Has(CaseCapabilityEnum.ViewFiles);
            bool canSeeMessages = access.Has(CaseCapabilityEnum.ViewMessages);

            var timelineItems = new List<(DateTime OccurredAt, string Id, object Payload)>();

            if (canSeeInternal && caseEntity.TimelineEntries != null)
            {
                foreach (var t in caseEntity.TimelineEntries)
                {
                    timelineItems.Add((
                        t.OccurredAtUtc,
                        t.Id.ToString(),
                        new
                        {
                            id = t.Id,
                            entryType = t.EntryType,
                            title = t.Title,
                            occurredAtUtc = t.OccurredAtUtc,
                            description = t.Description,
                        }
                    ));
                }
            }

            if (canSeeInternal && caseModificationEvents != null)
            {
                foreach (var e in caseModificationEvents)
                {
                    // only client/worker assignment + unassignment events belong on the timeline
                    if (e.EntityType != CaseEntityTypeEnum.Case_Client && e.EntityType != CaseEntityTypeEnum.Case_Worker)
                        continue;
                    if (e.Action != AuditLogActionTypeEnum.Assignment && e.Action != AuditLogActionTypeEnum.Unassignment)
                        continue;

                    bool isWorker = e.EntityType == CaseEntityTypeEnum.Case_Worker;
                    bool isAssignment = e.Action == AuditLogActionTypeEnum.Assignment;

                    timelineItems.Add((
                        e.CreatedAtUtc,
                        e.Id.ToString(),
                        new
                        {
                            id = e.Id,
                            entryType = "note.system",
                            title = $"{(isWorker ? "Worker" : "Client")} {(isAssignment ? "added to" : "removed from")} case",
                            occurredAtUtc = e.CreatedAtUtc,
                            description = (string?)null,
                            action = isAssignment ? "added" : "removed",
                            affectedUserId = e.EntityId,
                            actorUserId = e.CreatedByUserId,
                        }
                    ));
                }
            }

            var timeline = timelineItems
                .OrderByDescending(x => x.OccurredAt)
                .ToDictionary(x => x.Id, x => x.Payload);

            return new CaseResponseModel
            {
                ID = caseEntity.Id,
                CreatedAt = caseEntity.CreatedAtUtc,
                CreatedBy = caseEntity.CreatedByUserId,
                LastUpdatedAt = caseEntity.LastUpdatedAtUtc,
                LastUpdatedBy = canSeeInternal ? caseEntity.LastUpdatedByUserId : null,

                CustomReference = canSeeInternal ? caseEntity.CustomReference : null,
                Title = caseEntity.Title,
                Description = caseEntity.Description,
                Status = caseEntity.Status,
                Sensitivity = canSeeInternal ? caseEntity.Sensitivity : null,

                Clients = caseEntity.Clients?.Select(c => c.UserId).ToList() ?? new List<Guid>(),
                ClientSummaries = canSeeInternal
                    ? caseEntity.Clients?
                        .Select(c => new CaseClientSummaryResponseModel
                        {
                            ID = c.UserId,
                            FullName = c.User?.FullName,
                        })
                        .ToList() ?? new List<CaseClientSummaryResponseModel>()
                    : new List<CaseClientSummaryResponseModel>(),
                Workers = caseEntity.Workers?.Select(w => w.UserId).ToList() ?? new List<Guid>(),

                Files = canSeeFiles
                    ? caseEntity.Files?.Select(f => $"auxlfs://localhost/case-file/{f.Id}").ToList() ?? new List<string>()
                    : new List<string>(),
                Messages = canSeeMessages
                    ? caseEntity.Messages?.Select(m => $"auxmsg://localhost/message/{m.Id}").ToList() ?? new List<string>()
                    : new List<string>(),

                Referrer = null,

                Todos = canSeeInternal
                    ? caseEntity.Todos?
                        .ToDictionary(
                            t => t.Id.ToString(),
                            t => (object)new
                            {
                                id = t.Id,
                                summary = t.Summary,
                                description = t.Description,
                                status = t.Status.ToString(),
                                priority = t.Priority.ToString(),
                                due_date = t.DueDate,
                                assigned_to = t.AssignedToUserId,
                                completed_at = t.CompletedAtUtc
                            }
                        ) ?? new Dictionary<string, object>()
                    : new Dictionary<string, object>(),

                Timeline = timeline,

                AdditionalProperties = canSeeProperties
                    ? caseEntity.AdditionalProperties?
                        .ToDictionary(
                            p => p.Id.ToString(),
                            p => new AdditionalPropertySubStructureDTO
                            {
                                Id = p.Id,
                                CreatedAt = p.CreatedAtUtc,
                                CreatedBy = p.CreatedByUserId,
                                UpdatedAt = p.LastUpdatedAtUtc,
                                LastUpdatedBy = p.LastUpdatedByUserId,
                                DisplayName = p.DisplayName,
                                Content = p.Content,
                                ContentType = p.ContentType,
                                GroupId = p.GroupId,
                            }
                        ) ?? new Dictionary<string, AdditionalPropertySubStructureDTO>()
                    : new Dictionary<string, AdditionalPropertySubStructureDTO>(),
            };
        }





















        public static string? SanitisePropertyName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;

            var sanitized = name
                .Trim()
                .ToLowerInvariant()
                .Replace(' ', '_');

            // only allow alphanumeric, underscore, hyphen
            if (!System.Text.RegularExpressions.Regex.IsMatch(sanitized, @"^[a-z0-9_-]+$"))
                return null;

            return sanitized.Length > 100 ? sanitized[..100] : sanitized;
        }



















        public static async Task EnrichEnumPropertiesAsync(
            IDictionary<string, AdditionalPropertySubStructureDTO> properties,
            IDataEnumeratorService dataEnumeratorService,
            string? locale,
            CancellationToken ct = default)
        {
            if (properties == null || properties.Count == 0) return;

            var valueIds = new List<Guid>();
            foreach (var p in properties.Values)
            {
                if (p.ContentType == Common.Constants.DataEnumeratorReferenceContentType
                    && Guid.TryParse(p.Content, out var vid)
                )
                {
                    valueIds.Add(vid);
                }
            }

            if (valueIds.Count == 0) return;

            var resolved = await dataEnumeratorService.ResolveValueDisplaysAsync(valueIds, locale, ct);

            foreach (var p in properties.Values)
            {
                if (p.ContentType == Common.Constants.DataEnumeratorReferenceContentType
                    && Guid.TryParse(p.Content, out var vid)
                    && resolved.TryGetValue(vid, out var r))
                {
                    p.DataEnumeratorId = r.EnumTypeId;
                    p.DisplayValue = r.ValueDisplay;
                    p.DataEnumeratorDisplayName = r.EnumDisplay;
                }
            }
        }
    }
}
