using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using SharpId.Application.Options;

namespace SharpId.Infrastructure.OpenIdConnect;

/// <summary>The mounted signing certificates, read once at startup; they replace the database signing keys.</summary>
internal sealed class SigningCertificates(IOptions<KeyOptions> options, TimeProvider timeProvider)
{
    private const int MinimumRsaKeySize = 2048;

    private readonly Lazy<IReadOnlyList<SigningCredentials>> _credentials = new(() =>
        [.. options.Value.SigningCertificates.Select(certificate => ToCredentials(Load(certificate, timeProvider.GetUtcNow())))]);

    public bool IsConfigured => options.Value.SigningCertificates.Count > 0;

    /// <summary>One credential per certificate in configured order, so the first one signs.</summary>
    public IReadOnlyList<SigningCredentials> Credentials => _credentials.Value;

    /// <summary>Reads a certificate and checks it can sign RS256 tokens now; the message never repeats the password.</summary>
    public static X509Certificate2 Load(SigningCertificateOptions settings, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var source = settings.IsPem ? settings.CertificatePath! : settings.PfxPath!;
        X509Certificate2 certificate;

        try
        {
            certificate = settings.IsPem
                ? X509Certificate2.CreateFromPemFile(settings.CertificatePath!, settings.KeyPath)
                : X509CertificateLoader.LoadPkcs12FromFile(settings.PfxPath!, settings.PfxPassword, StorageFlags);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or CryptographicException or ArgumentException)
        {
            throw new InvalidOperationException($"The signing certificate {source} cannot be read: {exception.Message}", exception);
        }

        using var rsa = certificate.GetRSAPrivateKey();

        string? problem = rsa switch
        {
            null => "has no RSA private key",
            { KeySize: < MinimumRsaKeySize } => $"has an RSA key shorter than {MinimumRsaKeySize} bits",
            _ when certificate.NotBefore.ToUniversalTime() > now.UtcDateTime => $"is not valid before {certificate.NotBefore:u}",
            _ when certificate.NotAfter.ToUniversalTime() < now.UtcDateTime => $"expired on {certificate.NotAfter:u}",
            _ => null,
        };

        if (problem is not null)
        {
            certificate.Dispose();

            throw new InvalidOperationException($"The signing certificate {source} {problem}.");
        }

        return certificate;
    }

    // RsaSecurityKey instead of X509SecurityKey keeps the configured order: OpenIddict sorts X.509 keys by expiry.
    private static SigningCredentials ToCredentials(X509Certificate2 certificate) =>
        new(new RsaSecurityKey(certificate.GetRSAPrivateKey()!)
        {
            KeyId = Base64UrlEncoder.Encode(certificate.GetCertHash(HashAlgorithmName.SHA256)),
        }, ServerKeyMaterial.SigningAlgorithm);

    // macOS does not support ephemeral key sets; the image runs on Linux, where keys stay off the disk.
    private static X509KeyStorageFlags StorageFlags =>
        OperatingSystem.IsMacOS() ? X509KeyStorageFlags.DefaultKeySet : X509KeyStorageFlags.EphemeralKeySet;
}

/// <summary>Stops startup when a mounted signing certificate is missing, unreadable, not RSA or outside its validity.</summary>
internal sealed class SigningCertificateValidator(TimeProvider timeProvider) : IValidateOptions<KeyOptions>
{
    public ValidateOptionsResult Validate(string? name, KeyOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();

        // Incomplete entries are reported by the options' own validation.
        foreach (var settings in options.SigningCertificates.Where(settings => settings?.ValidationError() is null))
        {
            try
            {
                SigningCertificates.Load(settings, timeProvider.GetUtcNow()).Dispose();
            }
            catch (InvalidOperationException exception)
            {
                failures.Add(exception.Message);
            }
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
