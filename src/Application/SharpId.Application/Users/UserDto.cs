namespace SharpId.Application.Users;

public sealed record UserDto
{
    public Guid Id { get; init; }

    public string Email { get; init; } = string.Empty;

    public string? FirstName { get; init; }

    public string? LastName { get; init; }

    public string? PhoneNumber { get; init; }

    public bool EmailConfirmed { get; init; }

    public bool IsActive { get; init; }

    public bool HasPassword { get; init; }

    public bool MfaEnabled { get; init; }

    /// <summary>The end of a lockout in force when the user was read, or null.</summary>
    public DateTimeOffset? LockedUntil { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }
}
