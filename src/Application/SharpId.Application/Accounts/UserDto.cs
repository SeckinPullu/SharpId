namespace SharpId.Application.Accounts;

public sealed record UserDto
{
    public Guid Id { get; init; }

    public string Email { get; init; } = string.Empty;

    public string? FirstName { get; init; }

    public string? LastName { get; init; }

    public bool EmailConfirmed { get; init; }

    public bool IsActive { get; init; }
}
