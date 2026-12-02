using AuxiliumSoftware.AuxiliumServices.API.Common.Authorisation.Enumerators;
using System.Text.Json.Serialization;

namespace AuxiliumSoftware.AuxiliumServices.API.Models.User
{
    public abstract class UserDetailsUpdateRequestModelBase
    {
        [JsonPropertyName("fullName")]
        public string? FullName { get; set; }

        [JsonPropertyName("languagePreference")]
        public string? LanguagePreference { get; set; }



        [JsonPropertyName("telephoneNumber")]
        public string? TelephoneNumber { get; set; }

        /// <summary>
        /// ISO 8601 date (yyyy-MM-dd).
        /// </summary>
        [JsonPropertyName("dateOfBirth")]
        public string? DateOfBirth { get; set; }



        [JsonPropertyName("addressLine1")]
        public string? AddressLine1 { get; set; }

        [JsonPropertyName("addressLine2")]
        public string? AddressLine2 { get; set; }

        [JsonPropertyName("town")]
        public string? Town { get; set; }

        [JsonPropertyName("county")]
        public string? County { get; set; }

        [JsonPropertyName("postcode")]
        public string? Postcode { get; set; }

        [JsonPropertyName("country")]
        public string? Country { get; set; }



        public IReadOnlySet<UserCapabilityEnum> RequiredCapabilities()
        {
            var required = new HashSet<UserCapabilityEnum>();

            if (LanguagePreference != null)
                required.Add(UserCapabilityEnum.EditPreferences);

            if (FullName != null
                || TelephoneNumber != null
                || DateOfBirth != null
                || AddressLine1 != null
                || AddressLine2 != null
                || Town != null
                || County != null
                || Postcode != null
                || Country != null)
                required.Add(UserCapabilityEnum.EditDetails);

            return required;
        }
    }
}
