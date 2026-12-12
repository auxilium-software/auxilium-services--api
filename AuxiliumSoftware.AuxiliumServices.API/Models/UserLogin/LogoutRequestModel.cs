using System.Text.Json.Serialization;

namespace AuxiliumSoftware.AuxiliumServices.API.Models.UserLogin
{
    public class LogoutRequestModel
    {
        [JsonPropertyName("refreshToken")]
        public string? RefreshToken { get; init; }
    }
}
