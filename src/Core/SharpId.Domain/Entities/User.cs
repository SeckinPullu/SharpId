namespace SharpId.Domain.Entities;

/// <summary>A person who signs in through SharpId.</summary>
public sealed class User : ITimestamped
{
    private readonly List<Role> _roles = [];

    private User()
    {
    }

    private User(string email, string? passwordHash)
    {
        Id = Guid.CreateVersion7();
        Email = email;
        PasswordHash = passwordHash;
        IsActive = true;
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

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public IReadOnlyCollection<Role> Roles => _roles;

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

    /// <summary>A different address must be confirmed again; one that differs only in case keeps its confirmation.</summary>
    public void ChangeEmail(string email)
    {
        var changed = RequireEmail(email);

        if (EmailAddress.Normalize(changed) != EmailAddress.Normalize(Email))
        {
            EmailConfirmed = false;
        }

        Email = changed;
    }

    public void ChangePasswordHash(string passwordHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);

        PasswordHash = passwordHash;
    }

    public void Activate() => IsActive = true;

    public void Deactivate() => IsActive = false;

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
