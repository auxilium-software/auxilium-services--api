using AuxiliumSoftware.AuxiliumServices.API.Common.Authorisation.Enumerators;
using AuxiliumSoftware.AuxiliumServices.API.Common.Authorisation.Misc;
using AuxiliumSoftware.AuxiliumServices.API.Common.Authorisation.Services;
using AuxiliumSoftware.AuxiliumServices.Common.EntityFramework;
using AuxiliumSoftware.AuxiliumServices.Common.EntityFramework.EntityModels;
using AuxiliumSoftware.AuxiliumServices.Common.EntityFramework.Enumerators;
using Microsoft.EntityFrameworkCore;
using System.Linq.Expressions;

namespace AuxiliumSoftware.AuxiliumServices.API.Common.Authorisation.Services.Implementations
{
    /// <inheritdoc />
    public sealed class AccessPolicyService : IAccessPolicyService
    {
        private readonly AuxiliumDbContext _db;
        private readonly AccessPolicyDefinition _policy;

        public AccessPolicyService(AuxiliumDbContext db, AccessPolicyDefinition policy)
        {
            _db = db;
            _policy = policy;
        }

        private static bool IsStaff(UserEntityModel user) =>
            user.IsAdministrator || user.IsCaseWorkerManager || user.IsCaseWorker;

        #region ========================= CASES =========================
        public async Task<CaseAccess?> GetCaseAccessAsync(UserEntityModel viewer, Guid caseId, CancellationToken ct = default)
        {
            var viewerId = viewer.Id;

            var facts = await _db.Cases
                .AsNoTracking()
                .Where(c => c.Id == caseId)
                .Select(c => new
                {
                    c.Sensitivity,
                    IsWorker = c.Workers!.Any(w => w.UserId == viewerId),
                    IsClient = c.Clients!.Any(cl => cl.UserId == viewerId),
                })
                .FirstOrDefaultAsync(ct);

            if (facts == null)
                return null;

            return Resolve(viewer, facts.Sensitivity, facts.IsWorker, facts.IsClient);
        }

        public CaseAccess GetCaseAccess(UserEntityModel viewer, CaseEntityModel caseEntity)
        {
            if (caseEntity.Workers == null || caseEntity.Clients == null)
                throw new InvalidOperationException("Case Workers and Clients must be loaded before resolving access.");

            return Resolve(
                viewer,
                caseEntity.Sensitivity,
                isWorker: caseEntity.Workers.Any(w => w.UserId == viewer.Id),
                isClient: caseEntity.Clients.Any(c => c.UserId == viewer.Id)
            );
        }

        private CaseAccess Resolve(UserEntityModel viewer, CaseSensitivityEnum sensitivity, bool isWorker, bool isClient)
        {
            var relationships = new HashSet<CaseRelationshipEnum>();

            if (viewer.IsAdministrator) relationships.Add(CaseRelationshipEnum.Administrator);
            if (viewer.IsCaseWorkerManager) relationships.Add(CaseRelationshipEnum.CaseWorkerManager);
            if (isWorker && IsStaff(viewer)) relationships.Add(CaseRelationshipEnum.AssignedWorker);
            if (isClient) relationships.Add(CaseRelationshipEnum.Client);

            var honoured = _policy.CaseSensitivityRelationships[sensitivity];
            var capabilities = new HashSet<CaseCapabilityEnum>();

            foreach (var relationship in relationships)
            {
                if (!honoured.Contains(relationship))
                    continue;

                capabilities.UnionWith(_policy.CaseCapabilities[relationship]);
            }

            return new CaseAccess(relationships, capabilities);
        }

        public IQueryable<CaseEntityModel> WhereViewerHas(IQueryable<CaseEntityModel> query, UserEntityModel viewer, CaseCapabilityEnum capability)
        {
            var viewerId = viewer.Id;
            var isStaff = IsStaff(viewer);
            var parameter = Expression.Parameter(typeof(CaseEntityModel), "c");
            Expression? body = null;

            foreach (var level in Enum.GetValues<CaseSensitivityEnum>())
            {
                var thisLevel = level;

                var viaGlobalRole =
                    (viewer.IsAdministrator && _policy.Grants(CaseRelationshipEnum.Administrator, thisLevel, capability)) ||
                    (viewer.IsCaseWorkerManager && _policy.Grants(CaseRelationshipEnum.CaseWorkerManager, thisLevel, capability));
                var viaWorker = isStaff && _policy.Grants(CaseRelationshipEnum.AssignedWorker, thisLevel, capability);
                var viaClient = _policy.Grants(CaseRelationshipEnum.Client, thisLevel, capability);

                Expression<Func<CaseEntityModel, bool>> clause;

                if (viaGlobalRole)
                    clause = c => c.Sensitivity == thisLevel;
                else if (viaWorker && viaClient)
                    clause = c => c.Sensitivity == thisLevel && (c.Workers!.Any(w => w.UserId == viewerId) || c.Clients!.Any(cl => cl.UserId == viewerId));
                else if (viaWorker)
                    clause = c => c.Sensitivity == thisLevel && c.Workers!.Any(w => w.UserId == viewerId);
                else if (viaClient)
                    clause = c => c.Sensitivity == thisLevel && c.Clients!.Any(cl => cl.UserId == viewerId);
                else
                    continue;

                var rebound = new ParameterReplacer(clause.Parameters[0], parameter).Visit(clause.Body)!;
                body = body == null ? rebound : Expression.OrElse(body, rebound);
            }

            if (body == null)
                return query.Where(_ => false);

            return query.Where(Expression.Lambda<Func<CaseEntityModel, bool>>(body, parameter));
        }

        public bool IsEligibleCaseWorker(UserEntityModel candidate) => IsStaff(candidate);
        #endregion

        #region ========================= USERS =========================
        public async Task<UserAccess?> GetUserAccessAsync(UserEntityModel viewer, Guid targetUserId, CancellationToken ct = default)
        {
            if (targetUserId != viewer.Id && !await _db.Users.AnyAsync(u => u.Id == targetUserId, ct))
                return null;

            var many = await GetUserAccessManyAsync(viewer, [targetUserId], ct);
            return many[targetUserId];
        }

        public async Task<IReadOnlyDictionary<Guid, UserAccess>> GetUserAccessManyAsync(
            UserEntityModel viewer,
            IEnumerable<Guid> targetUserIds,
            CancellationToken ct = default
        )
        {
            var viewerId = viewer.Id;
            var targets = targetUserIds.Distinct().ToList();
            var result = new Dictionary<Guid, UserAccess>();
            if (targets.Count == 0)
                return result;

            var isStaff = IsStaff(viewer);
            var empty = new HashSet<Guid>();

            bool Useful(UserRelationshipEnum r) => _policy.UserCapabilities[r].Count > 0;

            var workerOfClient = isStaff && Useful(UserRelationshipEnum.WorkerOfClient)
                ? (await _db.CaseClients
                    .Where(cc => targets.Contains(cc.UserId)
                        && _db.CaseWorkers.Any(cw => cw.CaseId == cc.CaseId && cw.UserId == viewerId))
                    .Select(cc => cc.UserId).Distinct().ToListAsync(ct)).ToHashSet()
                : empty;

            var coWorker = isStaff && Useful(UserRelationshipEnum.CoWorker)
                ? (await _db.CaseWorkers
                    .Where(cw => targets.Contains(cw.UserId) && cw.UserId != viewerId
                        && _db.CaseWorkers.Any(cw2 => cw2.CaseId == cw.CaseId && cw2.UserId == viewerId))
                    .Select(cw => cw.UserId).Distinct().ToListAsync(ct)).ToHashSet()
                : empty;

            var clientOfWorker = Useful(UserRelationshipEnum.ClientOfWorker)
                ? (await _db.CaseWorkers
                    .Where(cw => targets.Contains(cw.UserId)
                        && _db.CaseClients.Any(cc => cc.CaseId == cw.CaseId && cc.UserId == viewerId))
                    .Select(cw => cw.UserId).Distinct().ToListAsync(ct)).ToHashSet()
                : empty;

            var coClient = Useful(UserRelationshipEnum.CoClient)
                ? (await _db.CaseClients
                    .Where(cc => targets.Contains(cc.UserId) && cc.UserId != viewerId
                        && _db.CaseClients.Any(cc2 => cc2.CaseId == cc.CaseId && cc2.UserId == viewerId))
                    .Select(cc => cc.UserId).Distinct().ToListAsync(ct)).ToHashSet()
                : empty;

            foreach (var targetId in targets)
            {
                var relationships = new HashSet<UserRelationshipEnum>();

                if (targetId == viewerId) relationships.Add(isStaff ? UserRelationshipEnum.Self : UserRelationshipEnum.SelfClient);
                if (viewer.IsAdministrator) relationships.Add(UserRelationshipEnum.Administrator);
                if (viewer.IsCaseWorkerManager) relationships.Add(UserRelationshipEnum.CaseWorkerManager);
                if (workerOfClient.Contains(targetId)) relationships.Add(UserRelationshipEnum.WorkerOfClient);
                if (coWorker.Contains(targetId)) relationships.Add(UserRelationshipEnum.CoWorker);
                if (clientOfWorker.Contains(targetId)) relationships.Add(UserRelationshipEnum.ClientOfWorker);
                if (coClient.Contains(targetId)) relationships.Add(UserRelationshipEnum.CoClient);

                var capabilities = new HashSet<UserCapabilityEnum>();
                foreach (var relationship in relationships)
                    capabilities.UnionWith(_policy.UserCapabilities[relationship]);

                result[targetId] = new UserAccess(relationships, capabilities);
            }

            return result;
        }

        public IQueryable<UserEntityModel> WhereViewerHas(IQueryable<UserEntityModel> query, UserEntityModel viewer, UserCapabilityEnum capability)
        {
            if (HasGlobalUserCapability(viewer, capability))
                return query;

            var viewerId = viewer.Id;
            var isStaff = IsStaff(viewer);

            var viaSelf = _policy.Grants(isStaff ? UserRelationshipEnum.Self : UserRelationshipEnum.SelfClient, capability);
            var viaWorkerOfClient = isStaff && _policy.Grants(UserRelationshipEnum.WorkerOfClient, capability);
            var viaCoWorker = isStaff && _policy.Grants(UserRelationshipEnum.CoWorker, capability);
            var viaClientOfWorker = _policy.Grants(UserRelationshipEnum.ClientOfWorker, capability);
            var viaCoClient = _policy.Grants(UserRelationshipEnum.CoClient, capability);

            return query.Where(u =>
                (viaSelf && u.Id == viewerId)
                || (viaWorkerOfClient && _db.CaseClients.Any(cc => cc.UserId == u.Id
                        && _db.CaseWorkers.Any(cw => cw.CaseId == cc.CaseId && cw.UserId == viewerId)))
                || (viaCoWorker && u.Id != viewerId && _db.CaseWorkers.Any(cw => cw.UserId == u.Id
                        && _db.CaseWorkers.Any(cw2 => cw2.CaseId == cw.CaseId && cw2.UserId == viewerId)))
                || (viaClientOfWorker && _db.CaseWorkers.Any(cw => cw.UserId == u.Id
                        && _db.CaseClients.Any(cc => cc.CaseId == cw.CaseId && cc.UserId == viewerId)))
                || (viaCoClient && u.Id != viewerId && _db.CaseClients.Any(cc => cc.UserId == u.Id
                        && _db.CaseClients.Any(cc2 => cc2.CaseId == cc.CaseId && cc2.UserId == viewerId)))
            );
        }

        public bool HasGlobalUserCapability(UserEntityModel viewer, UserCapabilityEnum capability)
        {
            return (viewer.IsAdministrator && _policy.Grants(UserRelationshipEnum.Administrator, capability))
                || (viewer.IsCaseWorkerManager && _policy.Grants(UserRelationshipEnum.CaseWorkerManager, capability));
        }
        #endregion

        private sealed class ParameterReplacer : ExpressionVisitor
        {
            private readonly ParameterExpression _from;
            private readonly ParameterExpression _to;

            public ParameterReplacer(ParameterExpression from, ParameterExpression to)
            {
                _from = from;
                _to = to;
            }

            protected override Expression VisitParameter(ParameterExpression node) =>
                node == _from ? _to : base.VisitParameter(node);
        }
    }
}
