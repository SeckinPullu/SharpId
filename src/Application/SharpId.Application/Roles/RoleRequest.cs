namespace SharpId.Application.Roles;

/// <summary>A role to create, or the new description of one.</summary>
public sealed record RoleRequest
{
    public string? Name { get; init; }

    public string? Description { get; init; }
}
