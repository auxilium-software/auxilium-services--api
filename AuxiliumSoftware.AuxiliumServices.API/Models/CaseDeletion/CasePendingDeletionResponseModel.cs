using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace AuxiliumSoftware.AuxiliumServices.API.Models.CaseDeletion
{
    public class CasePendingDeletionResponseModel
    {
        [Required]
        [JsonPropertyName("caseId")]
        public required Guid CaseId { get; init; }

        [Required]
        [JsonPropertyName("title")]
        public required string Title { get; init; }

        [JsonPropertyName("customReference")]
        public string? CustomReference { get; init; }



        [Required]
        [JsonPropertyName("requestedAtUtc")]
        public required DateTime RequestedAtUtc { get; init; }

        [JsonPropertyName("requestedByUserId")]
        public Guid? RequestedByUserId { get; init; }

        [Required]
        [JsonPropertyName("scheduledForUtc")]
        public required DateTime ScheduledForUtc { get; init; }

        [JsonPropertyName("justification")]
        public string? Justification { get; init; }
    }
}
