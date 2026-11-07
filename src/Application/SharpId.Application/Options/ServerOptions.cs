using System.ComponentModel.DataAnnotations;

namespace SharpId.Application.Options;

public sealed class ServerOptions : IValidatableObject
{
    public const string SectionName = "Server";

    [Required]
    public string? Issuer { get; set; }

    public bool RequireHttps { get; set; } = true;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!Uri.TryCreate(Issuer, UriKind.Absolute, out var issuer)
            || (issuer.Scheme != Uri.UriSchemeHttps && issuer.Scheme != Uri.UriSchemeHttp))
        {
            yield return new ValidationResult("Issuer must be an absolute HTTP or HTTPS URL.", [nameof(Issuer)]);
            yield break;
        }

        if (RequireHttps && issuer.Scheme != Uri.UriSchemeHttps)
        {
            yield return new ValidationResult("Issuer must use HTTPS while RequireHttps is on.", [nameof(Issuer)]);
        }

        if (issuer.Query.Length > 0 || issuer.Fragment.Length > 0)
        {
            yield return new ValidationResult("Issuer must not have a query or fragment.", [nameof(Issuer)]);
        }
    }
}
