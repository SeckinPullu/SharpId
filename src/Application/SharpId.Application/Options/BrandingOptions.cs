using System.ComponentModel.DataAnnotations;

namespace SharpId.Application.Options;

public sealed class BrandingOptions : IValidatableObject
{
    public const string SectionName = "Branding";
    public const int MaxNameLength = 64;

    /// <summary>The product name shown in the login UI, without surrounding whitespace.</summary>
    public string Name { get; set => field = value?.Trim()!; } = "SharpId";

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Name is null || Name.Length is 0 or > MaxNameLength)
        {
            yield return new ValidationResult($"Name must be 1 to {MaxNameLength} characters.", [nameof(Name)]);
        }
        else if (Name.Any(char.IsControl))
        {
            yield return new ValidationResult("Name must not contain control characters.", [nameof(Name)]);
        }
    }
}
