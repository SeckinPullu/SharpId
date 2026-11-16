using SharpId.Application.Common;

namespace SharpId.Application.Scopes;

public static class ScopeErrors
{
    public const string InvalidCode = "scope.invalid";

    public static Error NotFound { get; } = new("scope.not_found", "The scope does not exist.", Kind: ErrorKind.NotFound);

    public static Error Exists { get; } =
        new("scope.exists", "A scope with this name already exists.", nameof(ScopeRequest.Name), ErrorKind.Conflict);

    public static Error Reserved { get; } =
        new("scope.reserved", "Built-in scopes cannot be created, changed or deleted.", nameof(ScopeRequest.Name));

    public static Error NameChanged { get; } =
        new("scope.name_immutable", "The scope name cannot change.", nameof(ScopeRequest.Name));

    public static Error InUse(IEnumerable<string> clientIds) =>
        new("scope.in_use", $"Clients use this scope: {string.Join(", ", clientIds)}. Remove it from them first.", Kind: ErrorKind.Conflict);
}
