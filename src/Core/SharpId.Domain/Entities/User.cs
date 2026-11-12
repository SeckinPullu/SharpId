using System.Text;

namespace SharpId.Domain.Entities;

/// <summary>A person who signs in through SharpId.</summary>
public sealed class User : ITimestamped
{
    public const int MaxEmailLength = 254;
    public const int MaxNameLength = 100;

    private User()
    {
    }

    private User(string email, string passwordHash)
    {
        Id = Guid.CreateVersion7();
        Email = email;
        PasswordHash = passwordHash;
        IsActive = true;
    }

    public Guid Id { get; private set; }

    public string Email { get; private set; } = string.Empty;

    public bool EmailConfirmed { get; private set; }

    public string PasswordHash { get; private set; } = string.Empty;

    public string? FirstName { get; private set; }

    public string? LastName { get; private set; }

    public string? PhoneNumber { get; private set; }

    public bool IsActive { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static User Register(string email, string passwordHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);

        var trimmed = email.Trim();
        ArgumentOutOfRangeException.ThrowIfGreaterThan(trimmed.Length, MaxEmailLength, nameof(email));

        if (!trimmed.Contains('@', StringComparison.Ordinal))
        {
            throw new ArgumentException("An email address needs an '@'.", nameof(email));
        }

        return new User(trimmed, passwordHash);
    }

    /// <summary>The form two email addresses share when they belong to the same user; changing it breaks every lookup.</summary>
    public static string NormalizeEmail(string email)
    {
        ArgumentNullException.ThrowIfNull(email);

        // Invariant casing leaves 'İ' alone, but Turkish keyboards produce it when they capitalize 'i'.
        return email.Trim().Normalize(NormalizationForm.FormC).ToLowerInvariant().Replace('İ', 'i');
    }

    public void ChangePasswordHash(string passwordHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);

        PasswordHash = passwordHash;
    }

    public void Activate() => IsActive = true;

    public void Deactivate() => IsActive = false;
}
