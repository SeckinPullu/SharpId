using Microsoft.IdentityModel.Tokens;
using SharpId.Domain.Entities;
using SharpId.Infrastructure.OpenIdConnect;

namespace SharpId.Infrastructure.UnitTests;

public sealed class ServerKeyMaterialTests
{
    [Fact]
    public void A_signing_key_is_an_rs256_rsa_2048_key_named_after_its_row()
    {
        var key = ServerKeyMaterial.Generate(ServerKeyPurpose.Signing, 1);

        var credentials = ServerKeyMaterial.ToSigningCredentials(key);

        Assert.Equal(SecurityAlgorithms.RsaSha256, key.Algorithm);
        Assert.Equal(SecurityAlgorithms.RsaSha256, credentials.Algorithm);
        var rsa = Assert.IsType<RsaSecurityKey>(credentials.Key);
        Assert.Equal(2048, rsa.KeySize);
        Assert.Equal(PrivateKeyStatus.Exists, rsa.PrivateKeyStatus);
        Assert.Equal(key.Id.ToString("N"), rsa.KeyId);
    }

    [Fact]
    public void An_encryption_key_is_a_256_bit_aes_key_wrap_key_named_after_its_row()
    {
        var key = ServerKeyMaterial.Generate(ServerKeyPurpose.Encryption, 1);

        var credentials = ServerKeyMaterial.ToEncryptingCredentials(key);

        Assert.Equal(SecurityAlgorithms.Aes256KW, credentials.Alg);
        Assert.Equal(SecurityAlgorithms.Aes256CbcHmacSha512, credentials.Enc);
        Assert.Equal(256, credentials.Key.KeySize);
        Assert.Equal(key.Id.ToString("N"), credentials.Key.KeyId);
    }

    [Theory]
    [InlineData(ServerKeyPurpose.Signing)]
    [InlineData(ServerKeyPurpose.Encryption)]
    public void Every_generated_key_is_new(ServerKeyPurpose purpose) =>
        Assert.NotEqual(ServerKeyMaterial.Generate(purpose, 1).Material, ServerKeyMaterial.Generate(purpose, 1).Material);

    [Fact]
    public void A_key_is_refused_for_the_other_purpose()
    {
        Assert.Throws<InvalidOperationException>(
            () => ServerKeyMaterial.ToSigningCredentials(ServerKeyMaterial.Generate(ServerKeyPurpose.Encryption, 1)));
        Assert.Throws<InvalidOperationException>(
            () => ServerKeyMaterial.ToEncryptingCredentials(ServerKeyMaterial.Generate(ServerKeyPurpose.Signing, 1)));
    }
}
