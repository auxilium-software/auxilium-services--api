using System.Text.Json.Serialization;

namespace AuxiliumSoftware.AuxiliumServices.API.Models.Case
{
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum CaseCreatorRoleEnum
    {
        [JsonPropertyName("Client")]
        Client,

        [JsonPropertyName("Worker")]
        Worker
    }
}
