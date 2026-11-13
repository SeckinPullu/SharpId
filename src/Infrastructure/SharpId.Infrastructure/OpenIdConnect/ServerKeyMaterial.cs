using System.Security.Cryptography;
using Microsoft.IdentityModel.Tokens;
using SharpId.Domain.Entities;

namespace SharpId.Infrastructure.OpenIdConnect;

/// <summary>Creates server keys and turns stored ones back into OpenIddict credentials.</summary>
internal static class ServerKeyMaterial
{
    public const string SigningAlgorithm = SecurityAlgorithms.RsaSha256;
    public const string EncryptionAlgorithm = SecurityAlgorithms.Aes256KW;

    private const int RsaKeySize = 2048;
    private const int AesKeyBytes = 32;

    public const int FirstGeneration = 1;

    /// <summary>Creates the first generation key for a purpose.</summary>
    public static ServerKey Generate(ServerKeyPurpose purpose) => purpose switch
    {
        ServerKeyPurpose.Signing => ServerKey.Create(purpose, FirstGeneration, SigningAlgorithm, GenerateRsa()),
        ServerKeyPurpose.Encryption => ServerKey.Create(
            purpose, FirstGeneration, EncryptionAlgorithm, Convert.ToBase64String(RandomNumberGenerator.GetBytes(AesKeyBytes))),
        _ => throw new ArgumentOutOfRangeException(nameof(purpose), purpose, "Unknown key purpose."),
    };

    public static SigningCredentials ToSigningCredentials(ServerKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        Require(key, ServerKeyPurpose.Signing, SigningAlgorithm);

        // The RSA instance lives as long as the key ring that holds these credentials.
        var rsa = RSA.Create();
        rsa.ImportPkcs8PrivateKey(Convert.FromBase64String(key.Material), out _);

        return new SigningCredentials(new RsaSecurityKey(rsa) { KeyId = KeyId(key) }, SigningAlgorithm);
    }

    public static EncryptingCredentials ToEncryptingCredentials(ServerKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        Require(key, ServerKeyPurpose.Encryption, EncryptionAlgorithm);

        var secret = new SymmetricSecurityKey(Convert.FromBase64String(key.Material)) { KeyId = KeyId(key) };

        return new EncryptingCredentials(secret, EncryptionAlgorithm, SecurityAlgorithms.Aes256CbcHmacSha512);
    }

    // Every replica derives the same kid from the stored row, so JWKS and tokens agree across hosts.
    private static string KeyId(ServerKey key) => key.Id.ToString("N");

    private static string GenerateRsa()
    {
        using var rsa = RSA.Create(RsaKeySize);

        return Convert.ToBase64String(rsa.ExportPkcs8PrivateKey());
    }

    private static void Require(ServerKey key, ServerKeyPurpose purpose, string algorithm)
    {
        if (key.Purpose != purpose || key.Algorithm != algorithm)
        {
            throw new InvalidOperationException(
                $"Server key {key.Id} is a {key.Purpose} key for {key.Algorithm}, not a {purpose} key for {algorithm}.");
        }
    }
}
