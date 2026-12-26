using System.ComponentModel.DataAnnotations;

namespace SharpId.Application.Options;

/// <summary>Per-IP limits on the account forms, the token endpoint and the fetches for unknown metadata clients.</summary>
public sealed class RateLimitingOptions : IValidatableObject
{
    public const string SectionName = "RateLimiting";

    public bool Enabled { get; set; } = true;

    public RateLimitPolicyOptions Account { get; set; } = new() { PermitLimit = 20 };

    public RateLimitPolicyOptions Token { get; set; } = new() { PermitLimit = 120 };

    public RateLimitPolicyOptions ClientMetadata { get; set; } = new() { PermitLimit = 10 };

    // DataAnnotations stop at the first level, so the policies are checked here.
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        foreach (var (name, policy) in new[] { (nameof(Account), Account), (nameof(Token), Token), (nameof(ClientMetadata), ClientMetadata) })
        {
            var results = new List<ValidationResult>();
            Validator.TryValidateObject(policy, new ValidationContext(policy), results, validateAllProperties: true);

            foreach (var result in results)
            {
                yield return new ValidationResult($"{name}: {result.ErrorMessage}", [name]);
            }
        }
    }
}

/// <summary>How many requests one IP may send within a sliding window.</summary>
public sealed class RateLimitPolicyOptions
{
    [Range(1, 10_000)]
    public int PermitLimit { get; set; }

    [Range(typeof(TimeSpan), "00:00:01", "01:00:00")]
    public TimeSpan Window { get; set; } = TimeSpan.FromMinutes(1);
}
