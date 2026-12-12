using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace AuxiliumSoftware.AuxiliumServices.API.Models.UserLogin
{
    public class ForcedPasswordChangeRequestModel
    {
        [Required]
        [JsonPropertyName("passwordChangeToken")]
        public string PasswordChangeToken { get; set; } = string.Empty;

        [Required]
        [JsonPropertyName("rawPassword")]
        public required string RawPassword { get; set; }
    }
}
