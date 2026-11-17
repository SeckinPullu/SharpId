using SharpId.Application.Common;

namespace SharpId.Application.Roles;

public static class RoleErrors
{
    public const string InvalidCode = "role.invalid";

    public static Error NotFound { get; } = new("role.not_found", "The role does not exist.", Kind: ErrorKind.NotFound);

    public static Error Exists { get; } =
        new("role.exists", "A role with this name already exists.", nameof(RoleRequest.Name), ErrorKind.Conflict);

    public static Error NameChanged { get; } =
        new("role.name_immutable", "The role name cannot change; create a new role instead.", nameof(RoleRequest.Name));
}
