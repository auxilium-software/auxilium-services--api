using System.Text.Json.Serialization;

namespace AuxiliumSoftware.AuxiliumServices.API.Models.Me
{
    public class RequestMyAccountDeletionRequestModel
    {
        [JsonPropertyName("reason")]
        public string? Reason { get; init; }
    }
}
