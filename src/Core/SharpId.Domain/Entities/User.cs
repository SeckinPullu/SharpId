using System.Security.Cryptography;

namespace SharpId.Domain.Entities;

/// <summary>A person who signs in through SharpId.</summary>
public sealed class User : ITimestamped
{
    public const int SecurityStampMaxLength = 64;

    private readonly List<Role> _roles = [];
    private readonly List<UserToken> _tokens = [];

    private User()
    {
    }

    private User(string email, string? passwordHash)
    {
        Id = Guid.CreateVersion7();
        Email = email;
        PasswordHash = passwordHash;
        IsActive = true;
        SecurityStamp = NewSecurityStamp();
    }

    public Guid Id { get; private set; }

    public string Email { get; private set; } = string.Empty;

    public bool EmailConfirmed { get; private set; }

    /// <summary>Null for a user created without a password, who cannot sign in until one is set.</summary>
    public string? PasswordHash { get; private set; }

    public string? FirstName { get; private set; }

    public string? LastName { get; private set; }

    public string? PhoneNumber { get; private set; }

    public bool IsActive { get; private set; }

    /// <summary>Sessions carry it and end once it changes, which only setting a password does.</summary>
    public string SecurityStamp { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public IReadOnlyCollection<Role> Roles => _roles;

    /// <summary>At most one token per purpose.</summary>
    public IReadOnlyCollection<UserToken> Tokens => _tokens;

    /// <summary>The roles in the order tokens and the Admin API list them.</summary>
    public IEnumerable<Role> RolesByName() => _roles.OrderBy(role => role.Name, StringComparer.Ordinal);

    public bool HasPassword => PasswordHash is not null;

    /// <summary>A user who registered themselves, which always takes a password.</summary>
    public static User Register(string email, string passwordHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);

        return Create(email, passwordHash);
    }

    /// <summary>A user created for someone, with or without a password.</summary>
    public static User Create(string email, string? passwordHash)
    {
        if (passwordHash is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);
        }

        return new User(RequireEmail(email), passwordHash);
    }

    public void UpdateProfile(string? firstName, string? lastName, string? phoneNumber)
    {
        FirstName = Text.OrNull(firstName);
        LastName = Text.OrNull(lastName);
        PhoneNumber = Text.OrNull(phoneNumber);
    }

    /// <summary>A different address must be confirmed again and voids every link sent to the old one; a change of case keeps both.</summary>
    public void ChangeEmail(string email)
    {
        var changed = RequireEmail(email);

        if (EmailAddress.Normalize(changed) != EmailAddress.Normalize(Email))
        {
            EmailConfirmed = false;

            // The old inbox may no longer belong to the user, so its links must neither confirm nor reset anything.
            _tokens.Clear();
        }

        Email = changed;
    }

    public void ConfirmEmail() => EmailConfirmed = true;

    /// <summary>Sets a new password, which ends the user's sessions and voids an outstanding reset link.</summary>
    public void SetPassword(string passwordHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);

        PasswordHash = passwordHash;
        SecurityStamp = NewSecurityStamp();
        DropToken(UserTokenPurpose.PasswordReset);
    }

    /// <summary>Stores a stronger hash of the same password, so sessions stay.</summary>
    public void UpgradePasswordHash(string passwordHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);

        PasswordHash = passwordHash;
    }

    public void Activate() => IsActive = true;

    /// <summary>Stops the user from signing in and voids every link sent to them.</summary>
    public void Deactivate()
    {
        IsActive = false;
        _tokens.Clear();
    }

    /// <summary>Issues a token for the purpose, replacing the one issued before.</summary>
    public void IssueToken(UserTokenPurpose purpose, string tokenHash, DateTimeOffset now, TimeSpan lifetime)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(lifetime, TimeSpan.Zero);

        if (TokenFor(purpose) is { } existing)
        {
            existing.Replace(tokenHash, now, now + lifetime);

            return;
        }

        _tokens.Add(new UserToken(purpose, tokenHash, now, now + lifetime));
    }

    /// <summary>True when a token for the purpose was issued less than <paramref name="cooldown"/> ago.</summary>
    public bool IssuedTokenWithin(UserTokenPurpose purpose, DateTimeOffset now, TimeSpan cooldown) =>
        TokenFor(purpose) is { } token && now - token.CreatedAt < cooldown;

    /// <summary>Removes the token when it matches the purpose and has not expired; false otherwise.</summary>
    public bool ConsumeToken(UserTokenPurpose purpose, string tokenHash, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(tokenHash);

        if (TokenFor(purpose) is not { } token || token.TokenHash != tokenHash || token.IsExpired(now))
        {
            return false;
        }

        _tokens.Remove(token);

        return true;
    }

    /// <summary>False when the user already has the role.</summary>
    public bool AssignRole(Role role)
    {
        ArgumentNullException.ThrowIfNull(role);

        if (_roles.Any(held => held.Id == role.Id))
        {
            return false;
        }

        _roles.Add(role);

        return true;
    }

    /// <summary>False when the user does not have the role.</summary>
    public bool RemoveRole(Role role)
    {
        ArgumentNullException.ThrowIfNull(role);

        return _roles.RemoveAll(held => held.Id == role.Id) > 0;
    }

    private UserToken? TokenFor(UserTokenPurpose purpose) => _tokens.SingleOrDefault(token => token.Purpose == purpose);

    private void DropToken(UserTokenPurpose purpose) => _tokens.RemoveAll(token => token.Purpose == purpose);

    private static string NewSecurityStamp() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));

    /// <summary>The trimmed address, after checking it fits the column and has an '@'.</summary>
    private static string RequireEmail(string email)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);

        var trimmed = email.Trim();
        ArgumentOutOfRangeException.ThrowIfGreaterThan(trimmed.Length, EmailAddress.MaxLength, nameof(email));

        if (!trimmed.Contains('@', StringComparison.Ordinal))
        {
            throw new ArgumentException("An email address needs an '@'.", nameof(email));
        }

        return trimmed;
    }
}
