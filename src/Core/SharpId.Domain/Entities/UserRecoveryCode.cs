namespace SharpId.Domain.Entities;

/// <summary>A single-use code that replaces an authenticator code, stored only as a hash.</summary>
public sealed class UserRecoveryCode
{
    /// <summary>The length of a base64 SHA-256 hash.</summary>
    public const int CodeHashLength = 44;

    private UserRecoveryCode()
    {
    }

    internal UserRecoveryCode(string codeHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(codeHash);
        ArgumentOutOfRangeException.ThrowIfNotEqual(codeHash.Length, CodeHashLength, nameof(codeHash));

        CodeHash = codeHash;
    }

    public string CodeHash { get; private set; } = string.Empty;
}
