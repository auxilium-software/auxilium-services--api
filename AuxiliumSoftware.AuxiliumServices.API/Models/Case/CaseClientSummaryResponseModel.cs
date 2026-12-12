using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace AuxiliumSoftware.AuxiliumServices.API.Models.Case
{
    public class CaseClientSummaryResponseModel
    {
        [Required]
        [JsonPropertyName("id")]
        public required Guid ID { get; init; }

        [Required]
        [JsonPropertyName("fullName")]
        public required string? FullName { get; init; }
    }
}
