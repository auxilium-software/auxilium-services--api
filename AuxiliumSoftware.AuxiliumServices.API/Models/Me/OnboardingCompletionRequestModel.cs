using AuxiliumSoftware.AuxiliumServices.API.Models.AdditionalProperty;
using AuxiliumSoftware.AuxiliumServices.API.Models.WEMWBS;
using System.Text.Json.Serialization;

namespace AuxiliumSoftware.AuxiliumServices.API.Models.Me
{
    public class OnboardingCompletionRequestModel
    {
        [JsonPropertyName("caseId")]
        public Guid? CaseId { get; init; }

        [JsonPropertyName("userProperties")]
        public List<AdditionalPropertyBatchItemRequestModel> UserProperties { get; init; } = new();

        [JsonPropertyName("caseProperties")]
        public List<AdditionalPropertyBatchItemRequestModel> CaseProperties { get; init; } = new();

        [JsonPropertyName("wemwbsResponses")]
        public WemwbsAssessmentResponsesSubmodel? WemwbsResponses { get; init; }
    }
}
