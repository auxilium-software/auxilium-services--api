using AuxiliumSoftware.AuxiliumServices.API.Models.User;
using AuxiliumSoftware.AuxiliumServices.Common.EntityFramework.EntityModels;
using AuxiliumSoftware.AuxiliumServices.Common.EntityFramework.Enumerators;
using AuxiliumSoftware.AuxiliumServices.Common.Services;
using System.Globalization;
using System.Text.RegularExpressions;

namespace AuxiliumSoftware.AuxiliumServices.API.Common.Utilities
{
    public static partial class UserDetailsUtilities
    {
        public const string DateOfBirthFormat = "yyyy-MM-dd";

        private static readonly DateOnly EarliestDateOfBirth = new(1900, 1, 1);

        [GeneratedRegex(@"\s+")]
        private static partial Regex WhitespaceRunRegex();

        public const int MaximumFullNameLength = 200;
        public const int MaximumEmailAddressLength = 254;

        public const string FullNameRules =
            "Full name must be 1 to 200 characters and cannot contain < or > or control characters";

        [GeneratedRegex(@"[<>\p{Cc}\u202A-\u202E\u2066-\u2069]")]
        private static partial Regex UnsafeNameCharacterRegex();

        [GeneratedRegex(@"^[\p{L}\p{N}.!#$%&'*+/=?^_`{|}~-]+@[\p{L}\p{N}](?:[\p{L}\p{N}-]{0,61}[\p{L}\p{N}])?(?:\.[\p{L}\p{N}](?:[\p{L}\p{N}-]{0,61}[\p{L}\p{N}])?)+$")]
        private static partial Regex SafeEmailAddressRegex();



        public static bool IsSafeFullName(string? value)
        {
            var normalised = NormaliseText(value);
            if (normalised == null || normalised.Length > MaximumFullNameLength)
                return false;

            return !UnsafeNameCharacterRegex().IsMatch(normalised);
        }

        public static bool IsSafeEmailAddress(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return false;

            var trimmed = value.Trim();
            if (trimmed.Length > MaximumEmailAddressLength)
                return false;

            return SafeEmailAddressRegex().IsMatch(trimmed);
        }



        public static string? NormaliseText(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return null;

            return WhitespaceRunRegex().Replace(value.Trim(), " ");
        }

        public static string? NormalisePostcode(string? value)
        {
            return NormaliseText(value)?.ToUpperInvariant();
        }

        public static bool TryParseDateOfBirth(string? raw, out DateOnly? dateOfBirth, out string? error)
        {
            dateOfBirth = null;
            error = null;

            if (string.IsNullOrWhiteSpace(raw))
                return true;

            if (!DateOnly.TryParseExact(raw.Trim(), DateOfBirthFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            {
                error = "Date of birth is not a valid date";
                return false;
            }

            /*
            if (parsed < EarliestDateOfBirth || parsed > DateOnly.FromDateTime(DateTime.UtcNow))
            {
                error = "Date of birth is out of range";
                return false;
            }
            */

            dateOfBirth = parsed;
            return true;
        }



        public static async Task<(List<string> ChangedFields, string? Error)> ApplyDetailsAsync(
            UserEntityModel userDoc,
            UserDetailsUpdateRequestModelBase request,
            Guid actorUserId,
            IUserDocumentService userDocService,
            CancellationToken ct = default
        )
        {
            // validate everything up front so a bad field doesn't leave a half-applied update
            if (request.FullName != null && NormaliseText(request.FullName) == null)
                return (new List<string>(), "Full name cannot be empty");

            if (request.FullName != null && !IsSafeFullName(request.FullName))
                return (new List<string>(), FullNameRules);

            if (request.LanguagePreference != null && NormaliseText(request.LanguagePreference) == null)
                return (new List<string>(), "Language preference cannot be empty");

            DateOnly? dateOfBirth = null;
            if (request.DateOfBirth != null && !TryParseDateOfBirth(request.DateOfBirth, out dateOfBirth, out var dateError))
                return (new List<string>(), dateError);

            var changes = new List<(string PropertyName, string? OldValue, string? NewValue)>();

            void Apply(string? requested, Func<string?, string?> normalise, Func<string?> get, Action<string?> set, string propertyName)
            {
                if (requested == null)
                    return;

                var newValue = normalise(requested);
                var oldValue = get();
                if (string.Equals(oldValue, newValue, StringComparison.Ordinal))
                    return;

                set(newValue);
                changes.Add((propertyName, oldValue, newValue));
            }

            Apply(request.FullName,           NormaliseText,     () => userDoc.FullName,           v => userDoc.FullName = v!,           "full_name");
            Apply(request.LanguagePreference, NormaliseText,     () => userDoc.LanguagePreference, v => userDoc.LanguagePreference = v!, "language_preference");
            Apply(request.TelephoneNumber,    NormaliseText,     () => userDoc.TelephoneNumber,    v => userDoc.TelephoneNumber = v,     "telephone_number");
            Apply(request.AddressLine1,       NormaliseText,     () => userDoc.AddressLine1,       v => userDoc.AddressLine1 = v,        "address_line_1");
            Apply(request.AddressLine2,       NormaliseText,     () => userDoc.AddressLine2,       v => userDoc.AddressLine2 = v,        "address_line_2");
            Apply(request.Town,               NormaliseText,     () => userDoc.Town,               v => userDoc.Town = v,                "town");
            Apply(request.County,             NormaliseText,     () => userDoc.County,             v => userDoc.County = v,              "county");
            Apply(request.Postcode,           NormalisePostcode, () => userDoc.Postcode,           v => userDoc.Postcode = v,            "postcode");
            Apply(request.Country,            NormaliseText,     () => userDoc.Country,            v => userDoc.Country = v,             "country");

            if (request.DateOfBirth != null && userDoc.DateOfBirth != dateOfBirth)
            {
                changes.Add((
                    "date_of_birth",
                    userDoc.DateOfBirth?.ToString(DateOfBirthFormat, CultureInfo.InvariantCulture),
                    dateOfBirth?.ToString(DateOfBirthFormat, CultureInfo.InvariantCulture)
                ));
                userDoc.DateOfBirth = dateOfBirth;
            }

            if (changes.Count == 0)
                return (new List<string>(), null);

            userDoc.LastUpdatedAtUtc = DateTime.UtcNow;
            userDoc.LastUpdatedByUserId = actorUserId;

            foreach (var (propertyName, oldValue, newValue) in changes)
            {
                await userDocService.WriteToAuditLog(
                    actorUserId: actorUserId,
                    targetUserId: userDoc.Id,
                    actionType: AuditLogActionTypeEnum.Modification,
                    entityType: UserEntityTypeEnum.User,
                    entityId: userDoc.Id,
                    propertyName: propertyName,
                    oldValue: oldValue,
                    newValue: newValue,
                    ct: ct
                );
            }

            return (changes.Select(c => c.PropertyName).ToList(), null);
        }
    }
}
