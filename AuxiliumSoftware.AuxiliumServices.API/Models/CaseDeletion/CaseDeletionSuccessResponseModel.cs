using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace AuxiliumSoftware.AuxiliumServices.API.Models.CaseDeletion
{
    public class CaseDeletionSuccessResponseModel
    {
        [Required]
        [JsonPropertyName("deletionEventId")]
        public required Guid DeletionEventId { get; init; }



        [Required]
        [JsonPropertyName("caseId")]
        public required Guid CaseId { get; init; }



        [Required]
        [JsonPropertyName("mergedCasesDeleted")]
        public required int MergedCasesDeleted { get; init; }

        [Required]
        [JsonPropertyName("filesDeleted")]
        public required int FilesDeleted { get; init; }

        [Required]
        [JsonPropertyName("messagesDeleted")]
        public required int MessagesDeleted { get; init; }

        [Required]
        [JsonPropertyName("todosDeleted")]
        public required int TodosDeleted { get; init; }

        [Required]
        [JsonPropertyName("timelineEntriesDeleted")]
        public required int TimelineEntriesDeleted { get; init; }

        [Required]
        [JsonPropertyName("additionalPropertiesDeleted")]
        public required int AdditionalPropertiesDeleted { get; init; }

        [Required]
        [JsonPropertyName("clientsUnassigned")]
        public required int ClientsUnassigned { get; init; }

        [Required]
        [JsonPropertyName("workersUnassigned")]
        public required int WorkersUnassigned { get; init; }

        [Required]
        [JsonPropertyName("calendarEventsDeleted")]
        public required int CalendarEventsDeleted { get; init; }



        /// <summary>
        /// Stored file contents that couldn't be removed from disk. The case is still fully deleted; these are logged for cleanup.
        /// </summary>
        [Required]
        [JsonPropertyName("fileContentsNotRemoved")]
        public required int FileContentsNotRemoved { get; init; }
    }
}
