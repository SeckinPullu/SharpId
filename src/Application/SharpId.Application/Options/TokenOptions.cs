using System.ComponentModel.DataAnnotations;

namespace SharpId.Application.Options;

public sealed class TokenOptions : IValidatableObject
{
    public const string SectionName = "Tokens";

    [Range(typeof(TimeSpan), "00:00:30", "00:10:00")]
    public TimeSpan AuthorizationCodeLifetime { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Also the id_token lifetime.</summary>
    [Range(typeof(TimeSpan), "00:01:00", "1.00:00:00")]
    public TimeSpan AccessTokenLifetime { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>Slides with every rotation; retired server keys are kept this long plus a day.</summary>
    [Range(typeof(TimeSpan), "01:00:00", "90.00:00:00")]
    public TimeSpan RefreshTokenLifetime { get; set; } = TimeSpan.FromDays(14);

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (RefreshTokenLifetime <= AccessTokenLifetime)
        {
            yield return new ValidationResult(
                "RefreshTokenLifetime must exceed AccessTokenLifetime.", [nameof(RefreshTokenLifetime), nameof(AccessTokenLifetime)]);
        }
    }
}
