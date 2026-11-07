namespace SharpId.Application.Abstractions.Security;

/// <summary>Encrypts personal data for storage, bound to a stable per-field context.</summary>
public interface IFieldEncryptor
{
    string Encrypt(string plaintext, string context);

    string Decrypt(string ciphertext, string context);
}
