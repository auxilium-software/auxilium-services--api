using AuxiliumSoftware.AuxiliumServices.Common.Enumerators;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace AuxiliumSoftware.AuxiliumServices.API.Models.CaseDeletion
{
    public class CaseDeletionRequestModel
    {
        [JsonPropertyName("justification")]
        public string? Justification { get; init; }

        [JsonPropertyName("mode")]
        public CaseDeletionModeEnum Mode { get; init; } = CaseDeletionModeEnum.Scheduled;
    }
}
