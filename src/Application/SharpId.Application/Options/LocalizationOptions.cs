using System.ComponentModel.DataAnnotations;
using System.Globalization;

namespace SharpId.Application.Options;

public sealed class LocalizationOptions : IValidatableObject
{
    public const string SectionName = "Localization";

    /// <summary>The cultures the login UI and the emails are written in, the first being the neutral one.</summary>
    public static IReadOnlyList<string> SupportedCultures { get; } = ["en", "tr"];

    /// <summary>The culture of browsers that match no supported culture, and of the Admin API.</summary>
    public string DefaultCulture { get; set; } = "en";

    /// <summary>The supported culture a culture name falls back to through its parents, or the default culture.</summary>
    public CultureInfo Resolve(string? cultureName)
    {
        if (!string.IsNullOrWhiteSpace(cultureName))
        {
            try
            {
                for (var culture = CultureInfo.GetCultureInfo(cultureName); culture.Name.Length > 0; culture = culture.Parent)
                {
                    if (SupportedCultures.Contains(culture.Name, StringComparer.Ordinal))
                    {
                        return CultureInfo.GetCultureInfo(culture.Name);
                    }
                }
            }
            catch (CultureNotFoundException)
            {
            }
        }

        return CultureInfo.GetCultureInfo(DefaultCulture);
    }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!SupportedCultures.Contains(DefaultCulture, StringComparer.Ordinal))
        {
            yield return new ValidationResult(
                $"DefaultCulture must be one of {string.Join(", ", SupportedCultures)}.", [nameof(DefaultCulture)]);
        }
    }
}
