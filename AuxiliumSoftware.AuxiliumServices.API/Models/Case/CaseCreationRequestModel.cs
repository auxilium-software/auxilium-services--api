using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace AuxiliumSoftware.AuxiliumServices.API.Models.Case
{
    public class CaseCreationRequestModel
    {
        [Required]
        [JsonPropertyName("title")]
        public required string Title { get; init; }

        [Required]
        [JsonPropertyName("description")]
        public required string Description { get; init; }

        [JsonPropertyName("createdAs")]
        public CaseCreatorRoleEnum CreatedAs { get; init; } = CaseCreatorRoleEnum.Client;
    }
}
