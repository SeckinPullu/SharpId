using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.IdentityModel.Tokens;
using SharpId.Application.Options;

namespace SharpId.Infrastructure.UnitTests;

/// <summary>A self-signed certificate written to a temporary folder, as an operator would mount it.</summary>
internal sealed class TestCertificates : IDisposable
{
    public const string PfxPassword = "pfx-password-for-tests";

    private readonly string _folder;

    private TestCertificates(string folder, SigningCertificateOptions options, string keyId)
    {
        _folder = folder;
        Options = options;
        KeyId = keyId;
    }

    public SigningCertificateOptions Options { get; }

    /// <summary>The kid SharpId publishes for the certificate.</summary>
    public string KeyId { get; }

    public static TestCertificates Pem(DateTimeOffset now, int keySize = 2048, TimeSpan? validFor = null) =>
        Write(now, keySize, validFor, pfx: false);

    public static TestCertificates Pfx(DateTimeOffset now) => Write(now, 2048, null, pfx: true);

    /// <summary>A certificate with an ECDSA key, which cannot sign RS256 tokens.</summary>
    public static TestCertificates Ecdsa(DateTimeOffset now)
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var certificate = new CertificateRequest("CN=SharpId test", ecdsa, HashAlgorithmName.SHA256)
            .CreateSelfSigned(now.AddDays(-1), now.AddDays(30));
        var folder = NewFolder();
        var certificatePath = Path.Combine(folder, "tls.crt");
        var keyPath = Path.Combine(folder, "tls.key");
        File.WriteAllText(certificatePath, certificate.ExportCertificatePem());
        File.WriteAllText(keyPath, ecdsa.ExportPkcs8PrivateKeyPem());

        return new TestCertificates(folder, new SigningCertificateOptions { CertificatePath = certificatePath, KeyPath = keyPath }, string.Empty);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static TestCertificates Write(DateTimeOffset now, int keySize, TimeSpan? validFor, bool pfx)
    {
        using var rsa = RSA.Create(keySize);
        var notBefore = validFor is { } span && span < TimeSpan.Zero ? now + span - TimeSpan.FromDays(1) : now.AddDays(-1);
        var notAfter = validFor is { } length ? now + length : now.AddDays(30);
        using var certificate = new CertificateRequest("CN=SharpId test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(notBefore, notAfter);
        var folder = NewFolder();
        var keyId = Base64UrlEncoder.Encode(certificate.GetCertHash(HashAlgorithmName.SHA256));

        if (pfx)
        {
            var pfxPath = Path.Combine(folder, "signing.pfx");
            File.WriteAllBytes(pfxPath, certificate.Export(X509ContentType.Pkcs12, PfxPassword));

            return new TestCertificates(folder, new SigningCertificateOptions { PfxPath = pfxPath, PfxPassword = PfxPassword }, keyId);
        }

        var certificatePath = Path.Combine(folder, "tls.crt");
        var keyPath = Path.Combine(folder, "tls.key");
        File.WriteAllText(certificatePath, certificate.ExportCertificatePem());
        File.WriteAllText(keyPath, rsa.ExportPkcs8PrivateKeyPem());

        return new TestCertificates(folder, new SigningCertificateOptions { CertificatePath = certificatePath, KeyPath = keyPath }, keyId);
    }

    private static string NewFolder() => Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "sharpid-" + Guid.NewGuid().ToString("N"))).FullName;
}
