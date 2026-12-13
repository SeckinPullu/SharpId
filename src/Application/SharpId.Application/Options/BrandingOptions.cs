using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;

namespace SharpId.Application.Options;

public sealed partial class BrandingOptions : IValidatableObject
{
    public const string SectionName = "Branding";
    public const int MaxNameLength = 64;

    private static readonly (string Extension, string ContentType)[] AssetTypes =
    [
        (".svg", "image/svg+xml"),
        (".png", "image/png"),
        (".webp", "image/webp"),
        (".ico", "image/x-icon"),
    ];

    /// <summary>The product name shown in the login UI.</summary>
    public string Name { get; set; } = "SharpId";

    /// <summary>A logo file shown above the page heading.</summary>
    public string? LogoPath { get; set; }

    public string? FaviconPath { get; set; }

    /// <summary>The accent color as <c>#rrggbb</c>, for the light color scheme.</summary>
    public string? AccentColor { get; set; }

    /// <summary>The accent color for the dark color scheme; <see cref="AccentColor"/> when not set.</summary>
    public string? AccentColorDark { get; set; }

    public string? EffectiveAccentColorDark => string.IsNullOrEmpty(AccentColorDark) ? AccentColor : AccentColorDark;

    /// <summary>Whether a value is a color in the form <c>#rrggbb</c>.</summary>
    public static bool IsHexColor(string? value) => value is not null && HexColor().IsMatch(value);

    /// <summary>The content type of a logo or favicon file by its extension, or null for an unsupported one.</summary>
    public static string? AssetContentType(string path)
    {
        var extension = Path.GetExtension(path);

        return AssetTypes.FirstOrDefault(type => string.Equals(type.Extension, extension, StringComparison.OrdinalIgnoreCase)).ContentType;
    }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (string.IsNullOrWhiteSpace(Name) || Name.Length > MaxNameLength)
        {
            yield return new ValidationResult($"Name must be 1 to {MaxNameLength} characters.", [nameof(Name)]);
        }
        else if (Name.Any(char.IsControl))
        {
            yield return new ValidationResult("Name must not contain control characters.", [nameof(Name)]);
        }

        foreach (var (name, value) in new[] { (nameof(AccentColor), AccentColor), (nameof(AccentColorDark), AccentColorDark) })
        {
            if (!string.IsNullOrEmpty(value) && !IsHexColor(value))
            {
                yield return new ValidationResult($"{name} must be a color in the form #rrggbb.", [name]);
            }
        }

        foreach (var (name, value) in new[] { (nameof(LogoPath), LogoPath), (nameof(FaviconPath), FaviconPath) })
        {
            if (!string.IsNullOrEmpty(value) && AssetContentType(value) is null)
            {
                yield return new ValidationResult($"{name} must end in {string.Join(", ", AssetTypes.Select(type => type.Extension))}.", [name]);
            }
        }
    }

    [GeneratedRegex(@"^#[0-9a-fA-F]{6}\z")]
    private static partial Regex HexColor();
}
