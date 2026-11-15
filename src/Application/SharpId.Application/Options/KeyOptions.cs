using System.ComponentModel.DataAnnotations;

namespace SharpId.Application.Options;

public sealed class KeyOptions : IValidatableObject
{
    public const string SectionName = "Keys";

    /// <summary>Mounted certificates that replace the database signing keys; the first signs, the rest only verify.</summary>
    public IList<SigningCertificateOptions> SigningCertificates { get; } = [];

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        for (var index = 0; index < SigningCertificates.Count; index++)
        {
            if (SigningCertificates[index]?.ValidationError() is { } problem)
            {
                yield return new ValidationResult($"SigningCertificates:{index} {problem}", [nameof(SigningCertificates)]);
            }
        }
    }
}

/// <summary>A mounted certificate with its private key, as PEM files or one PKCS#12 file.</summary>
public sealed class SigningCertificateOptions
{
    public string? CertificatePath { get; set; }

    public string? KeyPath { get; set; }

    public string? PfxPath { get; set; }

    public string? PfxPassword { get; set; }

    public bool IsPem => !string.IsNullOrWhiteSpace(CertificatePath);

    /// <summary>What is wrong with the combination of settings, or null when it is usable.</summary>
    public string? ValidationError()
    {
        var hasPem = IsPem || !string.IsNullOrWhiteSpace(KeyPath);
        var hasPfx = !string.IsNullOrWhiteSpace(PfxPath);

        return (hasPem, hasPfx) switch
        {
            (true, true) => "sets both PEM and PFX paths; use CertificatePath with KeyPath or PfxPath alone.",
            (false, false) => "needs CertificatePath with KeyPath, or PfxPath.",
            (true, false) when string.IsNullOrWhiteSpace(CertificatePath) || string.IsNullOrWhiteSpace(KeyPath) =>
                "needs both CertificatePath and KeyPath.",
            _ => null,
        };
    }
}
