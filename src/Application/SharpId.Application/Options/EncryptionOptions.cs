using System.ComponentModel.DataAnnotations;
using System.Text;

namespace SharpId.Application.Options;

public sealed class EncryptionOptions : IValidatableObject
{
    public const string SectionName = "Encryption";
    public const int MinimumSecretBytes = 32;

    [Required]
    public string? MasterSecret { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (MasterSecret is not null && Encoding.UTF8.GetByteCount(MasterSecret) < MinimumSecretBytes)
        {
            yield return new ValidationResult(
                $"MasterSecret must be at least {MinimumSecretBytes} bytes.", [nameof(MasterSecret)]);
        }
    }
}
