using System.Globalization;
using SharpId.Domain.Entities;

namespace SharpId.Application.Authorization;

/// <summary>Maps granted scopes to the personal data claims they release.</summary>
public static class UserClaims
{
    public const string Subject = "sub";
    public const string Email = "email";
    public const string EmailVerified = "email_verified";
    public const string GivenName = "given_name";
    public const string FamilyName = "family_name";
    public const string Name = "name";
    public const string UpdatedAt = "updated_at";
    public const string PhoneNumber = "phone_number";
    public const string PhoneNumberVerified = "phone_number_verified";

    /// <summary>Every claim type <see cref="For"/> can release, so an exchange can replace them all with fresh values.</summary>
    public static IReadOnlySet<string> ScopedTypes { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        Email, EmailVerified, GivenName, FamilyName, Name, UpdatedAt, PhoneNumber, PhoneNumberVerified,
    };

    /// <summary>The user's role names, which access tokens alone carry, whatever the scopes.</summary>
    public const string Role = "role";

    /// <summary>The names of the user's roles in name order; the user must be read with their roles.</summary>
    public static IReadOnlyList<string> RolesOf(User user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return [.. user.Roles.Select(role => role.Name).Order(StringComparer.Ordinal)];
    }

    /// <summary>The claims beyond <c>sub</c> that the scopes release, never meant for access tokens.</summary>
    public static IReadOnlyList<UserClaim> For(User user, IReadOnlyCollection<string> scopes)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(scopes);

        var claims = new List<UserClaim>();

        if (scopes.Contains(StandardScopes.Email))
        {
            claims.Add(new(Email, user.Email));
            claims.Add(new(EmailVerified, Bool(user.EmailConfirmed), UserClaimValueType.Boolean));
        }

        if (scopes.Contains(StandardScopes.Profile))
        {
            AddIfPresent(claims, GivenName, user.FirstName);
            AddIfPresent(claims, FamilyName, user.LastName);

            if (!string.IsNullOrWhiteSpace(user.FirstName) && !string.IsNullOrWhiteSpace(user.LastName))
            {
                claims.Add(new(Name, $"{user.FirstName} {user.LastName}"));
            }

            claims.Add(new(
                UpdatedAt,
                user.UpdatedAt.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
                UserClaimValueType.Integer));
        }

        if (scopes.Contains(StandardScopes.Phone) && !string.IsNullOrWhiteSpace(user.PhoneNumber))
        {
            claims.Add(new(PhoneNumber, user.PhoneNumber));

            // Phone numbers stay unverified in v1.
            claims.Add(new(PhoneNumberVerified, Bool(false), UserClaimValueType.Boolean));
        }

        return claims;
    }

    private static void AddIfPresent(List<UserClaim> claims, string type, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            claims.Add(new(type, value));
        }
    }

    private static string Bool(bool value) => value ? "true" : "false";
}
