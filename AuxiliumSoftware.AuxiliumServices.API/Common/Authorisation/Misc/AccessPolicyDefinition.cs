using AuxiliumSoftware.AuxiliumServices.API.Common.Authorisation.Enumerators;
using AuxiliumSoftware.AuxiliumServices.Common.EntityFramework.Enumerators;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AuxiliumSoftware.AuxiliumServices.API.Common.Authorisation.Misc
{
    public sealed class AccessPolicyDefinition
    {
        private const string EmbeddedResourceSuffix = "Common.Authorisation.access-policy.jsonc";

        public IReadOnlyDictionary<CaseRelationshipEnum, IReadOnlySet<CaseCapabilityEnum>> CaseCapabilities { get; }
        public IReadOnlyDictionary<CaseSensitivityEnum, IReadOnlySet<CaseRelationshipEnum>> CaseSensitivityRelationships { get; }
        public IReadOnlyDictionary<UserRelationshipEnum, IReadOnlySet<UserCapabilityEnum>> UserCapabilities { get; }

        private AccessPolicyDefinition(
            IReadOnlyDictionary<CaseRelationshipEnum, IReadOnlySet<CaseCapabilityEnum>> caseCapabilities,
            IReadOnlyDictionary<CaseSensitivityEnum, IReadOnlySet<CaseRelationshipEnum>> caseSensitivityRelationships,
            IReadOnlyDictionary<UserRelationshipEnum, IReadOnlySet<UserCapabilityEnum>> userCapabilities
        )
        {
            CaseCapabilities = caseCapabilities;
            CaseSensitivityRelationships = caseSensitivityRelationships;
            UserCapabilities = userCapabilities;
        }

        public bool Grants(CaseRelationshipEnum relationship, CaseSensitivityEnum sensitivity, CaseCapabilityEnum capability)
        {
            return CaseSensitivityRelationships[sensitivity].Contains(relationship)
                && CaseCapabilities[relationship].Contains(capability);
        }

        public bool Grants(UserRelationshipEnum relationship, UserCapabilityEnum capability)
        {
            return UserCapabilities[relationship].Contains(capability);
        }

        public static AccessPolicyDefinition Load(string? overridePath = null)
        {
            string json;
            string source;

            if (!string.IsNullOrWhiteSpace(overridePath))
            {
                json = File.ReadAllText(overridePath);
                source = overridePath;
            }
            else
            {
                var assembly = Assembly.GetExecutingAssembly();
                var resourceName = assembly.GetManifestResourceNames()
                    .SingleOrDefault(n => n.EndsWith(EmbeddedResourceSuffix, StringComparison.Ordinal))
                    ?? throw new InvalidOperationException($"Embedded access policy ({EmbeddedResourceSuffix}) not found in {assembly.GetName().Name}.");

                using var stream = assembly.GetManifestResourceStream(resourceName)!;
                using var reader = new StreamReader(stream);
                json = reader.ReadToEnd();
                source = resourceName;
            }

            return Parse(json, source);
        }

        public static AccessPolicyDefinition Parse(string json, string source = "access-policy.json")
        {
            var raw = JsonSerializer.Deserialize<RawPolicy>(json, new JsonSerializerOptions
            {
                ReadCommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            }) ?? throw new InvalidOperationException($"Access policy {source} is empty.");

            if (raw.Cases?.Relationships == null || raw.Cases.Sensitivity == null || raw.Users?.Relationships == null)
                throw new InvalidOperationException($"Access policy {source} must define cases.relationships, cases.sensitivity and users.relationships.");

            var caseCapabilities = ParseMatrix<CaseRelationshipEnum, CaseCapabilityEnum>(raw.Cases.Relationships, source, "cases.relationships");
            var userCapabilities = ParseMatrix<UserRelationshipEnum, UserCapabilityEnum>(raw.Users.Relationships, source, "users.relationships");
            var sensitivity = ParseMatrix<CaseSensitivityEnum, CaseRelationshipEnum>(raw.Cases.Sensitivity, source, "cases.sensitivity");

            foreach (var level in Enum.GetValues<CaseSensitivityEnum>())
            {
                if (!raw.Cases.Sensitivity.ContainsKey(level.ToString()))
                    throw new InvalidOperationException($"Access policy {source}: cases.sensitivity has no entry for '{level}'.");
            }

            return new AccessPolicyDefinition(caseCapabilities, sensitivity, userCapabilities);
        }

        private static IReadOnlyDictionary<TKey, IReadOnlySet<TValue>> ParseMatrix<TKey, TValue>(
            Dictionary<string, List<string>> rawMatrix,
            string source,
            string section
        )
            where TKey : struct, Enum
            where TValue : struct, Enum
        {
            var result = Enum.GetValues<TKey>().ToDictionary(k => k, _ => (IReadOnlySet<TValue>)new HashSet<TValue>());

            foreach (var (rawKey, rawValues) in rawMatrix)
            {
                if (!Enum.TryParse<TKey>(rawKey, ignoreCase: false, out var key) || !Enum.IsDefined(key))
                    throw new InvalidOperationException($"Access policy {source}: unknown {typeof(TKey).Name} '{rawKey}' in {section}.");

                var values = new HashSet<TValue>();
                foreach (var rawValue in rawValues ?? [])
                {
                    if (!Enum.TryParse<TValue>(rawValue, ignoreCase: false, out var value) || !Enum.IsDefined(value))
                        throw new InvalidOperationException($"Access policy {source}: unknown {typeof(TValue).Name} '{rawValue}' under '{rawKey}' in {section}.");
                    values.Add(value);
                }

                result[key] = values;
            }

            return result;
        }

        #region Raw JSON shape
        private sealed class RawPolicy
        {
            [JsonPropertyName("cases")]
            public RawCasePolicy? Cases { get; set; }

            [JsonPropertyName("users")]
            public RawUserPolicy? Users { get; set; }
        }

        private sealed class RawCasePolicy
        {
            [JsonPropertyName("relationships")]
            public Dictionary<string, List<string>>? Relationships { get; set; }

            [JsonPropertyName("sensitivity")]
            public Dictionary<string, List<string>>? Sensitivity { get; set; }
        }

        private sealed class RawUserPolicy
        {
            [JsonPropertyName("relationships")]
            public Dictionary<string, List<string>>? Relationships { get; set; }
        }
        #endregion
    }
}
