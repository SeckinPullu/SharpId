namespace SharpId.Application.Roles;

public sealed record RoleDto
{
    public string Name { get; init; } = string.Empty;

    public string? Description { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }
}
