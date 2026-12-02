using AuxiliumSoftware.AuxiliumServices.API.Common.Authorisation.Enumerators;

namespace AuxiliumSoftware.AuxiliumServices.API.Common.Authorisation.Misc
{
    public sealed class CaseAccess
    {
        public static readonly CaseAccess None = new(new HashSet<CaseRelationshipEnum>(), new HashSet<CaseCapabilityEnum>());

        public IReadOnlySet<CaseRelationshipEnum> Relationships { get; }
        public IReadOnlySet<CaseCapabilityEnum> Capabilities { get; }

        public CaseAccess(IReadOnlySet<CaseRelationshipEnum> relationships, IReadOnlySet<CaseCapabilityEnum> capabilities)
        {
            Relationships = relationships;
            Capabilities = capabilities;
        }

        public bool Has(CaseCapabilityEnum capability) => Capabilities.Contains(capability);
        public bool Is(CaseRelationshipEnum relationship) => Relationships.Contains(relationship);
    }

    public sealed class UserAccess
    {
        public static readonly UserAccess None = new(new HashSet<UserRelationshipEnum>(), new HashSet<UserCapabilityEnum>());

        public IReadOnlySet<UserRelationshipEnum> Relationships { get; }
        public IReadOnlySet<UserCapabilityEnum> Capabilities { get; }

        public UserAccess(IReadOnlySet<UserRelationshipEnum> relationships, IReadOnlySet<UserCapabilityEnum> capabilities)
        {
            Relationships = relationships;
            Capabilities = capabilities;
        }

        public bool Has(UserCapabilityEnum capability) => Capabilities.Contains(capability);
        public bool HasAll(IEnumerable<UserCapabilityEnum> capabilities) => capabilities.All(Capabilities.Contains);
        public bool Is(UserRelationshipEnum relationship) => Relationships.Contains(relationship);
    }
}
