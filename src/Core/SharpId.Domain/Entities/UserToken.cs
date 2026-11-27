namespace SharpId.Domain.Entities;

/// <summary>A single-use token a user receives by email, stored only as a hash.</summary>
public sealed class UserToken
{
    /// <summary>The length of a base64 SHA-256 hash.</summary>
    public const int TokenHashLength = 44;

    private UserToken()
    {
    }

    internal UserToken(UserTokenPurpose purpose, string tokenHash, DateTimeOffset createdAt, DateTimeOffset expiresAt)
    {
        Purpose = purpose;
        Replace(tokenHash, createdAt, expiresAt);
    }

    public UserTokenPurpose Purpose { get; private set; }

    public string TokenHash { get; private set; } = string.Empty;

    /// <summary>When the token was issued; the cooldown between emails counts from here.</summary>
    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public bool IsExpired(DateTimeOffset now) => now >= ExpiresAt;

    internal void Replace(string tokenHash, DateTimeOffset createdAt, DateTimeOffset expiresAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tokenHash);
        ArgumentOutOfRangeException.ThrowIfNotEqual(tokenHash.Length, TokenHashLength, nameof(tokenHash));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(expiresAt, createdAt, nameof(expiresAt));

        TokenHash = tokenHash;
        CreatedAt = createdAt;
        ExpiresAt = expiresAt;
    }
}

/// <summary>What a user token lets its holder do.</summary>
public enum UserTokenPurpose
{
    EmailConfirmation,
    PasswordReset,
}
