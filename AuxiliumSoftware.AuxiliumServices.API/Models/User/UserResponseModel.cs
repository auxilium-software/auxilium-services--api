using AuxiliumSoftware.AuxiliumServices.Common.DataTransferObjects;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace AuxiliumSoftware.AuxiliumServices.API.Models.User
{
    public class UserResponseModel
    {
        [Required]
        [JsonPropertyName("id")]
        public required Guid ID { get; set; }



        [Required]
        [JsonPropertyName("createdAt")]
        public required DateTime CreatedAt { get; set; }

        [Required]
        [JsonPropertyName("createdBy")]
        public required Guid? CreatedBy { get; set; }

        [Required]
        [JsonPropertyName("lastUpdatedAt")]
        public required DateTime? LastUpdatedAt { get; set; }

        [Required]
        [JsonPropertyName("lastUpdatedBy")]
        public required Guid? LastUpdatedBy { get; set; }




        [Required]
        [JsonPropertyName("emailAddress")]
        public required string EmailAddress { get; set; }

        [Required]
        [JsonPropertyName("fullName")]
        public required string FullName { get; set; }

        [Required]
        [JsonPropertyName("languagePreference")]
        public required string LanguagePreference { get; set; }



        [Required]
        [JsonPropertyName("telephoneNumber")]
        public required string TelephoneNumber { get; set; }

        /// <summary>
        /// ISO 8601 date (yyyy-MM-dd), or null if unknown or not visible to the viewer.
        /// </summary>
        [JsonPropertyName("dateOfBirth")]
        public required DateOnly? DateOfBirth { get; set; }



        [Required]
        [JsonPropertyName("addressLine1")]
        public required string AddressLine1 { get; set; }

        [Required]
        [JsonPropertyName("addressLine2")]
        public required string AddressLine2 { get; set; }

        [Required]
        [JsonPropertyName("town")]
        public required string Town { get; set; }

        [Required]
        [JsonPropertyName("county")]
        public required string County { get; set; }

        [Required]
        [JsonPropertyName("postcode")]
        public required string Postcode { get; set; }

        [Required]
        [JsonPropertyName("country")]
        public required string Country { get; set; }



        [Required]
        [JsonPropertyName("additionalProperties")]
        public required Dictionary<string, AdditionalPropertySubStructureDTO> AdditionalProperties { get; set; }

        [Required]
        [JsonPropertyName("files")]
        public required List<string> Files { get; set; }



        [Required]
        [JsonPropertyName("isAdministrator")]
        public required bool? IsAdministrator { get; set; }

        [Required]
        [JsonPropertyName("isCaseWorkerManager")]
        public required bool? IsCaseWorkerManager { get; set; }

        [Required]
        [JsonPropertyName("isCaseWorker")]
        public required bool? IsCaseWorker { get; set; }

        [Required]
        [JsonPropertyName("allowLogin")]
        public required bool? AllowLogin { get; set; }

        [Required]
        [JsonPropertyName("isEmailVerified")]
        public required bool? IsEmailVerified { get; set; }
        [JsonPropertyName("onboardingCompletedAt")]
        public DateTime? OnboardingCompletedAt { get; set; }
    }
}
