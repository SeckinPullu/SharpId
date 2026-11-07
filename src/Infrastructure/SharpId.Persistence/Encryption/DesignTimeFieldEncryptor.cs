using SharpId.Application.Abstractions.Security;

namespace SharpId.Persistence.Encryption;

/// <summary>Lets <c>dotnet ef</c> build the model; it never encrypts real data.</summary>
public sealed class DesignTimeFieldEncryptor : IFieldEncryptor
{
    public static DesignTimeFieldEncryptor Instance { get; } = new();

    public string Encrypt(string plaintext, string context) => throw NotSupported();

    public string Decrypt(string ciphertext, string context) => throw NotSupported();

    private static NotSupportedException NotSupported() => new("Field encryption is unavailable at design time.");
}
