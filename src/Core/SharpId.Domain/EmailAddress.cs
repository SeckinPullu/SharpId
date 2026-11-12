using System.Text;

namespace SharpId.Domain;

/// <summary>Rules shared by every email address SharpId stores or looks up.</summary>
public static class EmailAddress
{
    public const int MaxLength = 254;

    /// <summary>The form two addresses share when they belong to the same user; changing it breaks every lookup.</summary>
    public static string Normalize(string email)
    {
        ArgumentNullException.ThrowIfNull(email);

        // Invariant casing leaves 'İ' alone, but Turkish keyboards produce it when they capitalize 'i'.
        return email.Trim().Normalize(NormalizationForm.FormC).ToLowerInvariant().Replace('\u0130', 'i');
    }
}
