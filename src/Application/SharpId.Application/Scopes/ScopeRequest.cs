using SharpId.Application.Common;

namespace SharpId.Application.Scopes;

/// <summary>A scope to create, or the full replacement of one.</summary>
public sealed record ScopeRequest
{
    public string? Name { get; init; }

    public string? DisplayName { get; init; }

    public string? Description { get; init; }

    /// <summary>The audiences of access tokens that grant this scope: names, or the APIs' https URLs.</summary>
    public IReadOnlyList<string>? Resources { get; init; }

    /// <summary>True when only a user can grant the scope, so client credentials cannot request it; false when left out.</summary>
    public bool UserOnly { get; init; }

    internal ScopeDto ToDto() => new()
    {
        Name = Name!,
        DisplayName = Normalized.Text(DisplayName),
        Description = Normalized.Text(Description),
        Resources = Normalized.Names(Resources),
        UserOnly = UserOnly,
    };
}
