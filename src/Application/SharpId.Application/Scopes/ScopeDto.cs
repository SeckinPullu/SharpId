namespace SharpId.Application.Scopes;

public sealed record ScopeDto
{
    public string Name { get; init; } = string.Empty;

    public string? DisplayName { get; init; }

    public string? Description { get; init; }

    public IReadOnlyList<string> Resources { get; init; } = [];

    /// <summary>True when only a user can grant the scope, so client credentials cannot request it.</summary>
    public bool UserOnly { get; init; }

    /// <summary>True for the scopes SharpId defines itself, which cannot change.</summary>
    public bool BuiltIn { get; init; }
}
