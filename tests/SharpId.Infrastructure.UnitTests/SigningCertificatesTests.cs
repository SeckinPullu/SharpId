using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using SharpId.Application.Options;
using SharpId.Infrastructure.OpenIdConnect;

namespace SharpId.Infrastructure.UnitTests;

public sealed class SigningCertificatesTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    [Fact]
    public void Pem_files_become_rs256_credentials_named_after_the_certificate()
    {
        using var files = TestCertificates.Pem(Now);

        var credentials = Assert.Single(Certificates(files.Options).Credentials);

        Assert.Equal(SecurityAlgorithms.RsaSha256, credentials.Algorithm);
        var key = Assert.IsType<RsaSecurityKey>(credentials.Key);
        Assert.Equal(PrivateKeyStatus.Exists, key.PrivateKeyStatus);
        Assert.Equal(files.KeyId, key.KeyId);
    }

    [Fact]
    public void A_pfx_file_with_its_password_is_read()
    {
        using var files = TestCertificates.Pfx(Now);

        Assert.Equal(files.KeyId, Assert.Single(Certificates(files.Options).Credentials).Key.KeyId);
    }

    [Fact]
    public void Certificates_keep_their_configured_order()
    {
        using var first = TestCertificates.Pem(Now, validFor: TimeSpan.FromDays(10));
        using var second = TestCertificates.Pem(Now, validFor: TimeSpan.FromDays(300));

        var credentials = Certificates(first.Options, second.Options).Credentials;

        Assert.Equal([first.KeyId, second.KeyId], credentials.Select(credential => credential.Key.KeyId));
    }

    [Fact]
    public void Without_certificates_nothing_is_configured() =>
        Assert.False(Certificates().IsConfigured);

    [Fact]
    public void A_missing_file_fails_validation_with_its_path()
    {
        var options = new SigningCertificateOptions { CertificatePath = "/missing/tls.crt", KeyPath = "/missing/tls.key" };

        var result = Validate(options);

        Assert.True(result.Failed);
        Assert.Contains("/missing/tls.crt", result.FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void A_wrong_pfx_password_fails_validation_without_repeating_it()
    {
        using var files = TestCertificates.Pfx(Now);
        files.Options.PfxPassword = "wrong-password-value";

        var result = Validate(files.Options);

        Assert.True(result.Failed);
        Assert.DoesNotContain("wrong-password-value", result.FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void An_expired_certificate_fails_validation()
    {
        using var files = TestCertificates.Pem(Now, validFor: TimeSpan.FromDays(-1));

        Assert.Contains("expired", Validate(files.Options).FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void A_certificate_without_an_rsa_key_fails_validation()
    {
        using var files = TestCertificates.Ecdsa(Now);

        Assert.Contains("no RSA private key", Validate(files.Options).FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void An_rsa_key_shorter_than_2048_bits_fails_validation()
    {
        using var files = TestCertificates.Pem(Now, keySize: 1024);

        Assert.Contains("shorter than 2048 bits", Validate(files.Options).FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void A_usable_certificate_passes_validation()
    {
        using var files = TestCertificates.Pem(Now);

        Assert.True(Validate(files.Options).Succeeded);
    }

    private static ValidateOptionsResult Validate(SigningCertificateOptions certificate)
    {
        var options = new KeyOptions();
        options.SigningCertificates.Add(certificate);

        return new SigningCertificateValidator(TimeProvider.System).Validate(Options.DefaultName, options);
    }

    private static SigningCertificates Certificates(params SigningCertificateOptions[] certificates)
    {
        var options = new KeyOptions();

        foreach (var certificate in certificates)
        {
            options.SigningCertificates.Add(certificate);
        }

        return new SigningCertificates(Options.Create(options), TimeProvider.System);
    }
}
