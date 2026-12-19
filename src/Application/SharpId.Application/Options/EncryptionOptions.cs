using System.ComponentModel.DataAnnotations;
using System.Text;

namespace SharpId.Application.Options;

public sealed class EncryptionOptions : IValidatableObject
{
    public const string SectionName = "Encryption";
    public const int MinimumSecretBytes = 32;

    [Required]
    public string? MasterSecret { get; set; }

    /// <summary>Replaced secrets that still decrypt and find records until secret rotation re-encrypted them.</summary>
    public IList<string> PreviousSecrets { get; } = [];

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (MasterSecret is not null && Encoding.UTF8.GetByteCount(MasterSecret) < MinimumSecretBytes)
        {
            yield return new ValidationResult(
                $"MasterSecret must be at least {MinimumSecretBytes} bytes.", [nameof(MasterSecret)]);
        }

        // Messages name entries by position only, so no secret ends up in a log.
        for (var index = 0; index < PreviousSecrets.Count; index++)
        {
            var secret = PreviousSecrets[index];

            if (secret is null || Encoding.UTF8.GetByteCount(secret) < MinimumSecretBytes)
            {
                yield return Invalid(index, $"must be at least {MinimumSecretBytes} bytes.");
            }
            else if (string.Equals(secret, MasterSecret, StringComparison.Ordinal))
            {
                yield return Invalid(index, "equals MasterSecret.");
            }
            else if (PreviousSecrets.Take(index).Contains(secret, StringComparer.Ordinal))
            {
                yield return Invalid(index, "repeats an earlier entry.");
            }
        }
    }

    private static ValidationResult Invalid(int index, string problem) =>
        new($"PreviousSecrets:{index} {problem}", [nameof(PreviousSecrets)]);
}
