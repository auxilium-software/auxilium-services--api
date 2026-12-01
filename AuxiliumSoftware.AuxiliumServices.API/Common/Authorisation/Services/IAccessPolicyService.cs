using AuxiliumSoftware.AuxiliumServices.API.Common.Authorisation.Enumerators;
using AuxiliumSoftware.AuxiliumServices.API.Common.Authorisation.Misc;
using AuxiliumSoftware.AuxiliumServices.Common.EntityFramework.EntityModels;

namespace AuxiliumSoftware.AuxiliumServices.API.Common.Authorisation.Services
{
    public interface IAccessPolicyService
    {
        #region Cases
        Task<CaseAccess?> GetCaseAccessAsync(UserEntityModel viewer, Guid caseId, CancellationToken ct = default);

        CaseAccess GetCaseAccess(UserEntityModel viewer, CaseEntityModel caseEntity);

        IQueryable<CaseEntityModel> WhereViewerHas(IQueryable<CaseEntityModel> query, UserEntityModel viewer, CaseCapabilityEnum capability);

        bool IsEligibleCaseWorker(UserEntityModel candidate);
        #endregion

        #region Users
        Task<UserAccess?> GetUserAccessAsync(UserEntityModel viewer, Guid targetUserId, CancellationToken ct = default);

        Task<IReadOnlyDictionary<Guid, UserAccess>> GetUserAccessManyAsync(UserEntityModel viewer, IEnumerable<Guid> targetUserIds, CancellationToken ct = default);

        IQueryable<UserEntityModel> WhereViewerHas(IQueryable<UserEntityModel> query, UserEntityModel viewer, UserCapabilityEnum capability);

        bool HasGlobalUserCapability(UserEntityModel viewer, UserCapabilityEnum capability);
        #endregion
    }
}
