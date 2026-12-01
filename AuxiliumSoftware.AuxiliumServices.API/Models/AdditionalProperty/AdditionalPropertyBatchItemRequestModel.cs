using AuxiliumSoftware.AuxiliumServices.Common.DataTransferObjects;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace AuxiliumSoftware.AuxiliumServices.API.Models.AdditionalProperty
{
    public class AdditionalPropertyBatchItemRequestModel
    {
        [Required]
        [JsonPropertyName("displayName")]
        public required string DisplayName { get; init; }

        [JsonPropertyName("canonicalName")]
        public string? CanonicalName { get; init; }

        [Required]
        [JsonPropertyName("content")]
        public required string Content { get; init; }

        [JsonPropertyName("contentType")]
        public string? ContentType { get; init; }

        public AdditionalPropertyBatchItemDTO ToDTO() => new()
        {
            DisplayName = DisplayName,
            CanonicalName = string.IsNullOrWhiteSpace(CanonicalName) ? null : CanonicalName,
            Content = Content,
            ContentType = string.IsNullOrWhiteSpace(ContentType) ? "text/plain" : ContentType,
        };
    }
}
