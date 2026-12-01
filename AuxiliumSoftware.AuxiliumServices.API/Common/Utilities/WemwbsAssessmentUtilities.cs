using AuxiliumSoftware.AuxiliumServices.API.Models.WEMWBS;
using AuxiliumSoftware.AuxiliumServices.Common.EntityFramework.EntityModels;

namespace AuxiliumSoftware.AuxiliumServices.API.Common.Utilities
{
    public static class WemwbsAssessmentUtilities
    {
        public static WemwbsAssessmentEntityModel? TryBuildAssessment(
            WemwbsAssessmentResponsesSubmodel responses,
            Guid subjectUserId,
            Guid createdByUserId,
            out string? error
        )
        {
            var scores = new[]
            {
                responses.OptimismScore,
                responses.UsefulnessScore,
                responses.RelaxedScore,
                responses.InterestedInPeopleScore,
                responses.SpareEnergyScore,
                responses.ProblemHandlingScore,
                responses.ClearThoughtScore,
                responses.FeelingGoodSelfScore,
                responses.FeelingCloseToPeopleScore,
                responses.ConfidenceScore,
                responses.MakingUpOwnMindScore,
                responses.FeelingLovedScore,
                responses.InterestedInNewThingsScore,
                responses.FeelingCheerfulScore
            };

            if (scores.Any(s => s is < 1 or > 5))
            {
                error = "All scores must be between 1 and 5";
                return null;
            }

            if (subjectUserId == Guid.Empty)
            {
                error = "A subject user must be specified";
                return null;
            }

            error = null;
            return new WemwbsAssessmentEntityModel
            {
                Id = Guid.NewGuid(),
                CreatedAtUtc = DateTime.UtcNow,
                CreatedByUserId = createdByUserId,
                UserId = subjectUserId,
                OptimismScore = responses.OptimismScore,
                UsefulnessScore = responses.UsefulnessScore,
                RelaxedScore = responses.RelaxedScore,
                InterestedInPeopleScore = responses.InterestedInPeopleScore,
                SpareEnergyScore = responses.SpareEnergyScore,
                ProblemHandlingScore = responses.ProblemHandlingScore,
                ClearThoughtScore = responses.ClearThoughtScore,
                FeelingGoodSelfScore = responses.FeelingGoodSelfScore,
                FeelingCloseToPeopleScore = responses.FeelingCloseToPeopleScore,
                ConfidenceScore = responses.ConfidenceScore,
                MakingUpOwnMindScore = responses.MakingUpOwnMindScore,
                FeelingLovedScore = responses.FeelingLovedScore,
                InterestedInNewThingsScore = responses.InterestedInNewThingsScore,
                FeelingCheerfulScore = responses.FeelingCheerfulScore
            };
        }
    }
}
