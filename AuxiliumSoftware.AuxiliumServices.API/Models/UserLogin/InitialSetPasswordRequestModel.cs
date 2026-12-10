using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace AuxiliumSoftware.AuxiliumServices.API.Models.UserLogin
{
    public class InitialSetPasswordRequestModel
    {
        [Required]
        [JsonPropertyName("token")]
        public required string Token { get; set; }

        [Required]
        [JsonPropertyName("rawPassword")]
        public required string RawPassword { get; set; }
    }
}
