using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace AuxiliumSoftware.AuxiliumServices.API.Models.UserLogin
{
    public class UserLoginRequestModel
    {
        [Required]
        [EmailAddress]
        [JsonPropertyName("emailAddress")]
        public required string EmailAddress { get; init; }

        /// <summary>
        /// The password as typed. Pre-hashed passwords are not accepted:
        /// a hash that logs you in is just another password, and would bypass the password policy.
        /// </summary>
        [Required]
        [JsonPropertyName("rawPassword")]
        public required string RawPassword { get; init; }

        [Required]
        [JsonPropertyName("recaptchaToken")]
        public required string RecaptchaToken { get; init; }
    }
}
